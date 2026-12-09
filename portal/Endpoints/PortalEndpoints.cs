using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Portal.Auth;
using Portal.Chat;
using Portal.Dev;

namespace Portal.Endpoints;

public record ChatRequest(string? Message);

public static class PortalEndpoints
{
    public static void MapPortalEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/login", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [OpenIdConnectDefaults.AuthenticationScheme]));
        app.MapGet("/me", Me);
        app.MapGet("/api/events-coverage", EventsCoverage);   // public: only dates, for the small note at the bottom of the page
        app.MapPost("/api/chat", Chat).RequireAuthorization();
        app.MapPost("/logout", Logout);
    }

    private static (DateTimeOffset At, string Json)? _coverage;

    /// <summary>How far the event data reaches, read from the platform (cached a few minutes). Says nothing if the platform cannot answer: the note is simply not shown.</summary>
    private static async Task<IResult> EventsCoverage(IHttpClientFactory clients, IOptions<PortalOptions> options, CancellationToken ct)
    {
        if (_coverage is { } have && DateTimeOffset.UtcNow - have.At < TimeSpan.FromMinutes(5)) return Results.Text(have.Json, "application/json");
        try
        {
            var http = clients.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(45);
            var json = await http.GetStringAsync(new Uri(new Uri(options.Value.PlatformUrl), "events/coverage"), ct);
            _coverage = (DateTimeOffset.UtcNow, json);
            return Results.Text(json, "application/json");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return Results.NoContent(); }
    }

    private static IResult Me(HttpContext c, TokenStore store) =>
        store.Get(c.User.FindFirst(SignIn.SessionClaim)?.Value) is null
            ? Results.Json(new { signedIn = false, developer = Developer.IsDeveloper(c) })
            : Results.Json(new { signedIn = true, email = c.User.Identity!.Name, developer = Developer.IsDeveloper(c) });

    // JSON body only: another website cannot send that with our cookie without a CORS permission we never give.
    private static async Task<IResult> Chat(HttpContext c, ChatRequest body, TokenStore store, Concierge concierge, Limits limits, IOptions<PortalOptions> options, CancellationToken ct)
    {
        var session = store.Get(c.User.FindFirst(SignIn.SessionClaim)?.Value);
        if (session is null) return Error(401, "Please sign in again.");
        var message = body.Message?.Trim() ?? "";
        if (message.Length == 0 || message.Length > options.Value.MaxMessageLength) return Error(400, $"Messages must be 1 to {options.Value.MaxMessageLength} characters.");
        if (limits.TryTake(c.Connection.RemoteIpAddress?.ToString() ?? "unknown") is { } refusal) return Error(429, refusal);

        await session.Gate.WaitAsync(ct);
        try
        {
            var token = await store.FreshAccessTokenAsync(session, ct);
            if (token is null) return Error(401, "Please sign in again.");
            var run = await concierge.AskAsync(Conversation.Input(session.History, message), token, withSummary: false, ct);
            session.History.Add(new ChatTurn(message, run.ToolCalls, run.Text));
            return Results.Json(new { text = run.Text, toolCalls = run.ToolCalls });
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
        finally { session.Gate.Release(); }
    }

    private static async Task<IResult> Logout(HttpContext c, TokenStore store)
    {
        // Only from our own page.
        if (c.Request.Headers.Origin.ToString() != $"{c.Request.Scheme}://{c.Request.Host}") return Results.StatusCode(403);
        var id = c.User.FindFirst(SignIn.SessionClaim)?.Value;
        var properties = new AuthenticationProperties { RedirectUri = "/" };
        if (store.Get(id) is { } session) properties.Items["id_token"] = session.IdToken;
        store.Remove(id);
        await c.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.SignOut(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    private static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);
}
