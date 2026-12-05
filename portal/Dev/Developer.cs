using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Portal.Chat;

namespace Portal.Dev;

public static class Developer
{
    /// <summary>
    /// Would check a role. This is a test environment, so everyone is a developer: the developer view is open on purpose.
    /// Real life needs this to check a developer role on a signed-in user.
    /// </summary>
    public static bool IsDeveloper(HttpContext _) => true;

    public static readonly string[] Members = ["alice", "bob"];   // the only two the bank will issue test tokens for
}

public record DevStep(string Kind, string? Text = null, ToolCall? Call = null, JsonElement? Trace = null);

/// <summary>One exchange with everything recorded about it. Id says "this very turn" across copies; Run says which sitting produced it.</summary>
public record DevTurn(string Id, string Run, DateTimeOffset At, string Message, string Model, string Settings, long Ms, Usage Usage, decimal CostUsd,
    int PastTurnsSent, IReadOnlyList<DevStep> Steps, IReadOnlyList<JsonElement> OtherTraces, string Instructions, JsonElement? ToolDefinitions)
{
    public string? Why { get; init; }

    /// <summary>The part of this turn that goes back to the model on later turns.</summary>
    public ChatTurn ForModel() => new(Message, Steps.Where(s => s.Call is not null).Select(s => s.Call!).ToList(),
        string.Join("\n", Steps.Where(s => s.Kind == "reply").Select(s => s.Text)));
}

public class DevConversation
{
    public string Run { get; private set; } = NewId();
    public List<DevTurn> Turns { get; } = [];
    public string? CaseId { get; set; }          // the saved case this was opened from or saved as
    public string? ReplayOfId { get; set; }      // set while replaying a case's messages on another model
    public string? StubId { get; set; }          // set while rerunning a "needs rerun" entry
    public int Attempt { get; set; }
    public bool Unsaved { get; set; }
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public DateTimeOffset Used { get; set; } = DateTimeOffset.UtcNow;

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>Developer conversations, one per browser and member, in memory. Bounded; gone when the app sleeps unless saved (Cases/).</summary>
public class DevConversations
{
    private const int MaxConversations = 200;
    public const int MaxTurns = 30;
    private readonly ConcurrentDictionary<(string Browser, string Member), DevConversation> _all = new();
    private readonly ConcurrentDictionary<(string Browser, string CaseId), int> _replays = new();

    public DevConversation Get(string browser, string member)
    {
        var found = _all.GetOrAdd((browser, member), _ => new DevConversation());
        found.Used = DateTimeOffset.UtcNow;
        foreach (var old in _all.OrderByDescending(p => p.Value.Used).Skip(MaxConversations).ToList()) _all.TryRemove(old.Key, out _);
        return found;
    }

    public DevConversation Replace(string browser, string member, DevConversation conversation)
    {
        _all[(browser, member)] = conversation;
        return Get(browser, member);
    }

    public int Attempts(string browser, string caseId) => _replays.GetValueOrDefault((browser, caseId));

    /// <summary>How many times this browser has replayed this case, counting this one: for "kept attempt n of m".</summary>
    public int NextAttempt(string browser, string caseId) => _replays.AddOrUpdate((browser, caseId), 1, (_, n) => n + 1);
}

/// <summary>Access tokens for the two test members, without their passwords: the bank's test-only grant, which only the portal may use.</summary>
public class TestMemberTokens(IHttpClientFactory clients, IOptions<PortalOptions> options, ILogger<TestMemberTokens> log)
{
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> _cache = new();

    public async Task<string> GetAsync(string member, CancellationToken ct)
    {
        if (_cache.TryGetValue(member, out var held) && held.Expires > DateTimeOffset.UtcNow.AddMinutes(3)) return held.Token;
        var o = options.Value;
        using var response = await clients.CreateClient().PostAsync(new Uri(new Uri(o.BankIssuer), "connect/token"), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:travel:test-member", ["member"] = member, ["scope"] = "recommendations:read",
            ["client_id"] = "travel-portal", ["client_secret"] = o.ClientSecret,
        }), ct);
        if (!response.IsSuccessStatusCode)
        {
            log.LogWarning("Test member token refused by the bank: {Status}", (int)response.StatusCode);
            throw new ConciergeException("The bank did not issue a test token. Is the test-member setting on?");
        }
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var token = body.GetProperty("access_token").GetString()!;
        _cache[member] = (token, DateTimeOffset.UtcNow.AddSeconds(body.GetProperty("expires_in").GetInt32()));
        return token;
    }
}
