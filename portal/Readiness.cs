using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Portal;

/// <summary>
/// "/ready" says a visitor could sign in and chat right now: the bank's sign-in metadata loads, the platform is ready, and OpenAI
/// accepts our key and knows the model. It costs no model tokens, so it cannot tell whether the account has run out of credit.
/// </summary>
public class Readiness(IHttpClientFactory clients, IOptions<PortalOptions> options, IOptionsMonitor<OpenIdConnectOptions> oidc)
{
    private DateTimeOffset _modelOkAt;

    public async Task<IResult> CheckAsync(HttpContext c, CancellationToken ct)
    {
        c.Response.Headers.AccessControlAllowOrigin = "*";
        c.Response.Headers.CacheControl = "no-store";
        var signIn = Try(async () => await oidc.Get(OpenIdConnectDefaults.AuthenticationScheme).ConfigurationManager!.GetConfigurationAsync(ct) is not null);
        var platform = Try(async () => (await Client().GetAsync(new Uri(new Uri(options.Value.PlatformUrl), "ready"), ct)).IsSuccessStatusCode);
        var model = Try(() => ModelAsync(ct));
        var parts = new Dictionary<string, bool> { ["bankSignIn"] = await signIn, ["platform"] = await platform, ["model"] = await model };
        var ready = parts.Values.All(v => v);
        return Results.Json(new { ready, parts }, statusCode: ready ? 200 : 503);
    }

    private async Task<bool> ModelAsync(CancellationToken ct)
    {
        if (DateTimeOffset.UtcNow - _modelOkAt < TimeSpan.FromMinutes(5)) return true;   // this page is public: do not call out on every hit
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models/" + options.Value.Model);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.OpenAiApiKey);
        using var response = await Client().SendAsync(request, ct);
        if (response.IsSuccessStatusCode) _modelOkAt = DateTimeOffset.UtcNow;
        return response.IsSuccessStatusCode;
    }

    private HttpClient Client()
    {
        var http = clients.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(40);
        return http;
    }

    private static async Task<bool> Try(Func<Task<bool>> check)
    {
        try { return await check(); }
        catch (Exception) { return false; }
    }
}
