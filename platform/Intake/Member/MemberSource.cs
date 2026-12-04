using System.Net.Http.Json;
using System.Text.Json;

namespace Platform.Intake.Member;

/// <summary>What the upstream member-data service sends, in the PARTNER's own words. Every field is nullable so a missing one is detectable.</summary>
public record RawMember(string? MemberId, string? PartnerId, string? Tier, List<RawBooking>? Bookings);
public record RawBooking(string? Destination, DateOnly? StartDate, DateOnly? EndDate, string? BookingType);

public class MemberDataOptions
{
    public string BaseUrl { get; set; } = "http://memberdata:8080/";
    public int TimeoutMs { get; set; } = 2000;
}

/// <summary>The only way the platform reaches member data. Read-only by construction. Null means the service does not know this member.</summary>
public interface IMemberSource
{
    Task<RawMember?> GetAsync(string memberId, CancellationToken ct);
}

public class MemberSourceUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
public class MemberSourceMalformedException(string message, Exception? inner = null) : Exception(message, inner);

public class HttpMemberSource(HttpClient http) : IMemberSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RawMember?> GetAsync(string memberId, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await http.GetAsync("members/" + Uri.EscapeDataString(memberId), ct); }
        catch (HttpRequestException e) { throw new MemberSourceUnavailableException("could not connect: " + e.GetType().Name, e); }

        using (response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw new MemberSourceUnavailableException($"upstream answered {(int)response.StatusCode}");
            try { return await response.Content.ReadFromJsonAsync<RawMember>(Json, ct) ?? throw new MemberSourceMalformedException("empty body"); }
            catch (JsonException e) { throw new MemberSourceMalformedException("body is not valid JSON", e); }
        }
    }
}
