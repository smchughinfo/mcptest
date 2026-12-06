namespace Platform.Domain;

/// <summary>What we return for an offer. Stops are the places it goes (a cruise has several). (The cap and the rules are enforced before this is built.)</summary>
public record Recommendation(string Id, string Name, string Destination, string Category, int PricePerPerson, int Nights, IReadOnlyList<string> Stops);

/// <summary>The member's preferences exactly as the model sent them: plain strings, NOT yet trusted. Everything here can only narrow the results.</summary>
public record RecommendationRequest(IReadOnlyList<string> Include, IReadOnlyList<string> Avoid, IReadOnlyList<string> Locations, int? MaxPricePerPerson);

/// <summary>Personalized = we used the member's tier and history. False means generic order (unknown member, or the member service was unavailable).</summary>
public record RecommendationResult(string Partner, bool Personalized, IReadOnlyList<Recommendation> Recommendations);

/// <summary>The platform's own record of a member, keyed by (issuer, subject) from the token: created empty the first time a valid member calls. Nothing reads it yet; it is where per-member platform state (saved preferences, say) would live.</summary>
public class MemberProfile
{
    public int Id { get; set; }
    public string Issuer { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
