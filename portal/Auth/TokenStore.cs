using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Portal.Auth;

/// <summary>What we hold for one signed-in browser. The browser only ever gets a random session id (inside its encrypted cookie).</summary>
public class MemberSession
{
    public required string AccessToken { get; set; }
    public required string RefreshToken { get; set; }
    public required string IdToken { get; init; }
    public DateTimeOffset ExpiresAt { get; set; }
    public List<ChatTurn> History { get; } = [];
    public SemaphoreSlim Gate { get; } = new(1, 1);   // one message at a time per member: refresh tokens are single use
}

public record ChatTurn(string Role, string Content);

/// <summary>Server-side token storage, in memory: if the app sleeps or restarts, members simply sign in again.</summary>
public class TokenStore(HttpClient http, IOptions<PortalOptions> options)
{
    private readonly ConcurrentDictionary<string, MemberSession> _sessions = new();

    public string Add(MemberSession s)
    {
        var id = Guid.NewGuid().ToString("N");
        _sessions[id] = s;
        return id;
    }

    public MemberSession? Get(string? id) => id is not null && _sessions.TryGetValue(id, out var s) ? s : null;
    public void Remove(string? id) { if (id is not null) _sessions.TryRemove(id, out _); }

    /// <summary>An access token with at least two minutes left, refreshing if needed. Null = the member must sign in again.</summary>
    public async Task<string?> FreshAccessTokenAsync(MemberSession s, CancellationToken ct)
    {
        if (s.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return s.AccessToken;
        var o = options.Value;
        using var response = await http.PostAsync(new Uri(new Uri(o.BankIssuer), "connect/token"), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = s.RefreshToken, ["client_id"] = "travel-portal", ["client_secret"] = o.ClientSecret,
        }), ct);
        if (!response.IsSuccessStatusCode) return null;
        var t = await response.Content.ReadFromJsonAsync<TokenReply>(ct);
        if (t?.AccessToken is null) return null;
        s.AccessToken = t.AccessToken;
        s.RefreshToken = t.RefreshToken ?? s.RefreshToken;
        s.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(t.ExpiresIn);
        return s.AccessToken;
    }

    private record TokenReply(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
