using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Portal.Cases;
using Portal.Chat;

namespace Portal.Dev;

public record DevMessage(string? Member, string? Message, string? Model, bool UseEventData = true);
public record DevRef(string? Member, string? TurnId);
public record DevRewind(string? Member, int Keep);
public record DevRerun(string? Member, string? Arguments);

/// <summary>The developer view: chat as Alice or Bob and see everything that happened. Every route asks IsDeveloper first.</summary>
public static class DevEndpoints
{
    private const string BrowserCookie = "devview";   // only keeps one browser's test conversations apart: it grants nothing

    // One developer request per member at a time, so the traces taken belong to this request and not a neighbour's.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> MemberGates = new();

    public static void MapDeveloperEndpoints(this WebApplication app)
    {
        // JSON bodies only, as for the live chat: another website cannot send one with our cookie.
        var dev = app.MapGroup("/api/dev").AddEndpointFilter(async (context, next) =>
            Developer.IsDeveloper(context.HttpContext) ? await next(context) : Results.StatusCode(403));
        dev.MapGet("/models", (IOptions<PortalOptions> o) => Results.Json(new { models = PortalOptions.Models.Select(m => m.Id), @default = o.Value.Model }));
        dev.MapGet("/conversation", Show);
        dev.MapPost("/chat", Chat);
        dev.MapPost("/why", Why);
        dev.MapPost("/rewind", Rewind);
        dev.MapPost("/clear", (HttpContext c, DevRef body, DevConversations all, CaseStore cases, CancellationToken ct) =>
        {
            if (!Known(body.Member)) return Task.FromResult(Error(400, "Unknown test member."));
            return ViewAsync(all.Replace(Browser(c), body.Member!, new DevConversation()), cases, ct);
        });
        dev.MapPost("/rerun", Rerun);
        dev.MapCaseEndpoints();                       // Cases/CaseEndpoints.cs: save, list, open, hide, replay
    }

    private static Task<IResult> Show(HttpContext c, string? member, DevConversations all, CaseStore cases, CancellationToken ct) =>
        Known(member) ? ViewAsync(all.Get(Browser(c), member!), cases, ct) : Task.FromResult(Error(400, "Unknown test member."));

    /// <summary>The conversation, plus how it relates to saved cases: what it came from, and where its family branches.</summary>
    public static async Task<IResult> ViewAsync(DevConversation conversation, CaseStore store, CancellationToken ct)
    {
        IReadOnlyDictionary<string, SavedCase> all = new Dictionary<string, SavedCase>();
        string? storageProblem = null;
        if (conversation.CaseId is not null || conversation.ReplayOfId is not null || conversation.StubId is not null)
        {
            try { all = await store.AllAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { storageProblem = "Saved cases cannot be read right now."; }
        }
        SavedCase? Find(string? id) => id is not null && all.TryGetValue(id, out var c) ? c : null;
        var source = Find(conversation.CaseId);
        var replay = Find(conversation.ReplayOfId);
        var stub = Find(conversation.StubId);

        // Where the family splits, in terms of this case's turns: its own fork point, and where each of its branches left it.
        var splits = source is null ? [] : CaseFamilies.Family(all, source.Id)
            .Where(c => !c.Hidden && (c.ParentId == source.Id || (c.Id == source.Id && c.ParentId is not null)))
            .Select(c => c.ForkTurn).Distinct().Order().ToList();

        return Results.Json(new
        {
            turns = conversation.Turns.ToList(),
            caseId = conversation.CaseId,
            caseTitle = stub?.Title ?? source?.Title,
            unsaved = conversation.Unsaved,
            splits,
            replayOf = replay is null ? null : new { replay.Id, replay.Title, replay.Model, replay.Turns, attempt = conversation.Attempt },
            stub = stub is null ? null : new { stub.Id, stub.Title, stub.Description, stub.SendMessage, stub.ForkTurn },
            storageProblem,
        });
    }

    private static async Task<IResult> Chat(HttpContext c, DevMessage body, DevConversations all, TestMemberTokens tokens, PlatformClient platform,
        Concierge concierge, Limits limits, IOptions<PortalOptions> options, CancellationToken ct)
    {
        var o = options.Value;
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        var member = body.Member!;
        var message = body.Message?.Trim() ?? "";
        if (message.Length == 0 || message.Length > o.MaxMessageLength) return Error(400, $"Messages must be 1 to {o.MaxMessageLength} characters.");
        var model = body.Model ?? o.Model;
        if (PortalOptions.Price(model) is null) return Error(400, "Unknown model.");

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
                var history = conversation.Turns.Select(t => t.ForModel()).ToList();
                await platform.TakeTracesAsync(token, ct);                      // discard anything left from before
                var run = await concierge.AskAsync(Conversation.Input(history, message), token, withSummary: true, ct, model, body.UseEventData);
                var (steps, others) = TraceMatching.Attach(run.Steps, await platform.TakeTracesAsync(token, ct));
                var turn = new DevTurn(DevConversation.NewId(), conversation.Run, at, message, run.Model, run.Settings, run.Ms, run.Usage,
                    PortalOptions.Cost(model, run.Usage), Math.Min(history.Count, Conversation.TurnsSent), steps, others, run.Instructions, run.ToolDefinitions);
                conversation.Turns.Add(turn);
                conversation.Unsaved = true;
                return Results.Json(turn);
            }
            finally { gate.Release(); }
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
        finally { conversation.Gate.Release(); }
    }

    /// <summary>Go back to just after turn N, to resend or to try something else. Saving afterwards makes a branch.</summary>
    private static async Task<IResult> Rewind(HttpContext c, DevRewind body, DevConversations all, CaseStore cases, CancellationToken ct)
    {
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        var current = all.Get(Browser(c), body.Member!);
        if (body.Keep < 0 || body.Keep > current.Turns.Count) return Error(404, "That turn is gone. Reload the page.");
        var rewound = new DevConversation { CaseId = current.CaseId, StubId = current.StubId, ReplayOfId = current.ReplayOfId, Attempt = current.Attempt };
        rewound.Turns.AddRange(current.Turns.Take(body.Keep));
        return await ViewAsync(all.Replace(Browser(c), body.Member!, rewound), cases, ct);
    }

    private static async Task<IResult> Why(HttpContext c, DevRef body, DevConversations all, Concierge concierge, Limits limits, CancellationToken ct)
    {
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        var conversation = all.Get(Browser(c), body.Member!);
        var index = conversation.Turns.FindIndex(t => t.Id == body.TurnId);
        if (index < 0) return Error(404, "That turn is gone. Reload the page.");
        if (limits.TryTake(Visitor(c), developer: true) is { } refusal) return Error(429, refusal);
        try
        {
            var model = conversation.Turns[index].Model;
            var run = await concierge.WhyAsync(conversation.Turns.Take(index + 1).Select(t => t.ForModel()).ToList(), model, conversation.Turns[index].Instructions, ct);
            conversation.Turns[index] = conversation.Turns[index] with { Why = run.Text };
            return Results.Json(new { why = run.Text });
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
    }

    private static async Task<IResult> Rerun(HttpContext c, DevRerun body, TestMemberTokens tokens, PlatformClient platform, Limits limits, CancellationToken ct)
    {
        if (!Known(body.Member)) return Error(400, "Unknown test member.");
        if (body.Arguments is not { Length: > 0 and < 2000 }) return Error(400, "No arguments to rerun.");
        var gate = MemberGates.GetOrAdd(body.Member!, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var token = await tokens.GetAsync(body.Member!, ct);
            await platform.TakeTracesAsync(token, ct);
            var result = await platform.CallToolAsync(body.Arguments, token, ct);
            return Results.Json(new { result, trace = (await platform.TakeTracesAsync(token, ct)).LastOrDefault() is { ValueKind: System.Text.Json.JsonValueKind.Object } t ? (object)t : null });
        }
        catch (ConciergeException e) { return Error(502, e.Message); }
        finally { gate.Release(); }
    }

    public static bool Known(string? member) => member is not null && Developer.Members.Contains(member);
    private static string Visitor(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    public static string Browser(HttpContext c)
    {
        if (c.Request.Cookies[BrowserCookie] is { Length: 32 } id) return id;
        if (c.Items[BrowserCookie] is string made) return made;
        id = Guid.NewGuid().ToString("N");
        c.Items[BrowserCookie] = id;
        c.Response.Cookies.Append(BrowserCookie, id, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = c.Request.IsHttps });
        return id;
    }

    public static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);
}
