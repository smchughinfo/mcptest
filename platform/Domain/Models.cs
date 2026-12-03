namespace Platform.Domain;

/// <summary>What we return for an offer. (Partner rules come in a later phase.)</summary>
public record Recommendation(string Id, string Name, string Destination, string Category, int PricePerPerson, int Nights);

/// <summary>What the caller asked for. Preferences can only narrow results, never widen them.</summary>
public record RecommendationRequest(IReadOnlyList<string> Categories, int? MaxPricePerPerson);

public record RecommendationResult(string Partner, bool Stub, IReadOnlyList<Recommendation> Recommendations);

/// <summary>The platform's own record of a member, keyed by (issuer, subject) from the token.</summary>
public class MemberProfile
{
    public int Id { get; set; }
    public string Issuer { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
