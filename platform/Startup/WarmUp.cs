using Microsoft.Extensions.Options;
using Platform.Intake.Member;
using Platform.Intake.Partner;

namespace Platform.Startup;

/// <summary>
/// After the app wakes, ask each upstream service one throwaway question so that a member's first request does not pay for their
/// cold start. Best effort only: it changes nothing about how a real request is handled.
/// </summary>
public static class WarmUp
{
    public static void WarmUpstreamsOnStart(this WebApplication app)
    {
        var urls = new[]
        {
            new Uri(new Uri(app.Services.GetRequiredService<IOptions<PartnerConfigOptions>>().Value.BaseUrl), "partners/warm-up"),
            new Uri(new Uri(app.Services.GetRequiredService<IOptions<MemberDataOptions>>().Value.BaseUrl), "members/warm-up"),
        };
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.WhenAll(urls.Select(PingAsync)));
    }

    private static async Task PingAsync(Uri url)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { using var _ = await http.GetAsync(url); return; }                      // any answer, even 404, means it is awake
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { await Task.Delay(1000); }
        }
    }
}
