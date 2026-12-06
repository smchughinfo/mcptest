using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Portal.Chat;

namespace Portal.Dev;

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
