using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Portal.Chat;

namespace Portal.Dev;

public record DevMessage(string? Member, string? Message);
public record DevRef(string? Member, int Turn);

/// <summary>The developer view: chat as Alice or Bob and see everything that happened. Every route asks IsDeveloper first.</summary>
public static class DevEndpoints
{
    private const string BrowserCookie = "devview";   // only keeps one browser's test conversations apart: it grants nothing

    // One developer request per member at a time, so the traces taken belong to this request and not a neighbour's.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> MemberGates = new();

    public static void MapDeveloperEndpoints(this WebApplication app)
    {
        var dev = app.MapGroup("/api/dev").AddEndpointFilter(async (context, next) =>
            Developer.IsDeveloper(context.HttpContext) ? await next(context) : Results.StatusCode(403));
        dev.MapGet("/conversation", Show);
        dev.MapPost("/chat", Chat);
        dev.MapPost("/why", Why);
        dev.MapPost("/clear", (HttpContext c, DevRef body, DevConversations all) =>
        {
            if (!Known(body.Member)) return Error(400, "Unknown test member.");
            all.Clear(Browser(c), body.Member!);
            return Results.Ok();
        });
    }

    private static IResult Show(HttpContext c, string? member, DevConversations all) =>
        Known(member) ? Results.Json(all.Get(Browser(c), member!).Turns.ToList()) : Error(400, "Unknown test member.");

    // JSON bodies only, as for the live chat: another website cannot send one with our cookie.
    private static async Task<IResult> Chat(HttpContext c, DevMessage body, DevConversations all, TestMemberTokens tokens, PlatformTraces traces,
        Concierge concierge, Limits limits, IOptions<PortalOptions> options, CancellationToken ct)
    {
        var o = options.Value;
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        var member = body.Member!;
        var message = body.Message?.Trim() ?? "";
        if (message.Length == 0 || message.Length > o.MaxMessageLength) return Error(400, $"Messages must be 1 to {o.MaxMessageLength} characters.");

        var conversation = all.Get(Browser(c), member);
        if (conversation.Turns.Count >= DevConversations.MaxTurns) return Error(400, "This conversation is full. Start a new one.");
        if (limits.TryTake(Visitor(c), developer: true) is { } refusal) return Error(429, refusal);

        var gate = MemberGates.GetOrAdd(member, _ => new SemaphoreSlim(1, 1));
        await conversation.Gate.WaitAsync(ct);
        try
        {
            await gate.WaitAsync(ct);
            try
            {
                var token = await tokens.GetAsync(member, ct);
                var at = DateTimeOffset.UtcNow;
                var input = Conversation.Input(conversation.History, message);
                var past = Math.Min(conversation.History.Count, Conversation.TurnsSent);
                await traces.TakeAsync(token, ct);                      // discard anything left from before
                var run = await concierge.AskAsync(input, token, withSummary: true, ct);
                var (steps, others) = TraceMatching.Attach(run.Steps, await traces.TakeAsync(token, ct));
                var turn = new DevTurn(conversation.Turns.Count + 1, at, message, run.Model, run.Ms, run.Usage, o.Cost(run.Usage), past,
                    steps, others, run.Instructions, run.ToolDefinitions);
                conversation.Turns.Add(turn);
                conversation.History.Add(new ChatTurn(message, run.ToolCalls, run.Text));
                return Results.Json(turn);
            }
            finally { gate.Release(); }
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
        finally { conversation.Gate.Release(); }
    }

    private static async Task<IResult> Why(HttpContext c, DevRef body, DevConversations all, Concierge concierge, Limits limits, CancellationToken ct)
    {
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        var conversation = all.Get(Browser(c), body.Member!);
        if (body.Turn < 1 || body.Turn > conversation.Turns.Count) return Error(404, "That turn is gone. Reload the page.");
        if (limits.TryTake(Visitor(c), developer: true) is { } refusal) return Error(429, refusal);
        try
        {
            var run = await concierge.WhyAsync(conversation.History.Take(body.Turn).ToList(), ct);
            conversation.Turns[body.Turn - 1].Why = run.Text;
            return Results.Json(new { why = run.Text });
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
    }

    private static bool Known(string? member) => member is not null && Developer.Members.Contains(member);
    private static string Visitor(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static string Browser(HttpContext c)
    {
        if (c.Request.Cookies[BrowserCookie] is { Length: 32 } id) return id;
        id = Guid.NewGuid().ToString("N");
        c.Response.Cookies.Append(BrowserCookie, id, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = c.Request.IsHttps });
        return id;
    }

    private static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);
}
