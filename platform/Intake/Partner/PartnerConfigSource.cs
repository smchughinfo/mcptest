using System.Net.Http.Json;
using System.Text.Json;

namespace Platform.Intake.Partner;

/// <summary>What the upstream partner-config service sends: the partner's rules in THEIR words. Every field is nullable so a missing one is detectable.</summary>
public record RawPartnerConfig(string? PartnerId, int? MaxRecommendations, List<string>? ExcludedCategories, int? Version, DateTime? UpdatedAt);

public class PartnerConfigOptions
{
    public string BaseUrl { get; set; } = "http://partnerconfig:8080/";
    public int TimeoutMs { get; set; } = 3000;
}

/// <summary>The only way the platform reaches partner config. Read-only by construction: there is no write method.</summary>
public interface IPartnerConfigSource
{
    Task<RawPartnerConfig> GetAsync(string partnerId, CancellationToken ct);
}

/// <summary>Could not reach it, or it answered with an error status (including 404 for an unknown partner).</summary>
public class PartnerConfigUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
/// <summary>It answered, but the body was not something we can read.</summary>
public class PartnerConfigMalformedException(string message, Exception? inner = null) : Exception(message, inner);

public class HttpPartnerConfigSource(HttpClient http) : IPartnerConfigSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RawPartnerConfig> GetAsync(string partnerId, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await http.GetAsync("partners/" + Uri.EscapeDataString(partnerId), ct); }
        catch (HttpRequestException e) { throw new PartnerConfigUnavailableException("could not connect: " + e.GetType().Name, e); }

        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new PartnerConfigUnavailableException($"upstream answered {(int)response.StatusCode}");
            try { return await response.Content.ReadFromJsonAsync<RawPartnerConfig>(Json, ct) ?? throw new PartnerConfigMalformedException("empty body"); }
            catch (JsonException e) { throw new PartnerConfigMalformedException("body is not valid JSON", e); }
        }
    }
}
