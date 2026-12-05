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
public record DevTurn(int Number, DateTimeOffset At, string Message, string Model, long Ms, Usage Usage, decimal CostUsd,
    int PastTurnsSent, IReadOnlyList<DevStep> Steps, IReadOnlyList<JsonElement> OtherTraces, string Instructions, JsonElement? ToolDefinitions)
{
    public string? Why { get; set; }
}

public class DevConversation
{
    public List<DevTurn> Turns { get; } = [];
    public List<ChatTurn> History { get; } = [];
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public DateTimeOffset Used { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Developer conversations, one per browser and member, in memory. Bounded; gone when the app sleeps (saving is a later step).</summary>
public class DevConversations
{
    private const int MaxConversations = 200;
    public const int MaxTurns = 30;
    private readonly ConcurrentDictionary<(string Browser, string Member), DevConversation> _all = new();

    public DevConversation Get(string browser, string member)
    {
        var found = _all.GetOrAdd((browser, member), _ => new DevConversation());
        found.Used = DateTimeOffset.UtcNow;
        foreach (var old in _all.OrderByDescending(p => p.Value.Used).Skip(MaxConversations).ToList()) _all.TryRemove(old.Key, out _);
        return found;
    }

    public void Clear(string browser, string member) => _all.TryRemove((browser, member), out _);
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

/// <summary>Fetches (and removes) the platform's traces for one member, using that member's own token.</summary>
public class PlatformTraces(IHttpClientFactory clients, IOptions<PortalOptions> options)
{
    public async Task<List<JsonElement>> TakeAsync(string token, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.Value.PlatformUrl), "trace/take"));
            request.Headers.Authorization = new("Bearer", token);
            using var response = await clients.CreateClient().SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return [];
            return (await response.Content.ReadFromJsonAsync<List<JsonElement>>(ct)) ?? [];
        }
        catch (HttpRequestException) { return []; }   // the X-ray is extra: a missing trace never breaks the chat
    }
}
