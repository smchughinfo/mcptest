using Platform.Domain;

namespace Platform.Rules;

/// <summary>What the pipeline decided: the offers to show, and how many each rule removed (for the logs).</summary>
public record PipelineResult(IReadOnlyList<Offer> Offers, int Banned, int Capped);

/// <summary>
/// The partner-rules pipeline, as plain code with no database: catalog in, offers to show out. The order is the design:
/// bans first, then the member's preferences (which can only narrow), then ranking, then the cap, then a final safety check.
/// The service loads offers and calls this.
/// </summary>
public static class RecommendationPipeline
{
    public static PipelineResult Run(IEnumerable<Offer> catalog, RecommendationRequest request, PartnerRules rules, MemberContext? member = null)
    {
        var all = catalog.ToList();

        // 1. The partner's bans: out if anything the offer contains is banned (components and tags; never the label).
        var allowed = all.Where(o => !OfferExclusions.IsBanned(TermsOf(o), rules.BannedTerms)).ToList();

        // 2. The member's preferences can only narrow what is left.
        IEnumerable<Offer> narrowed = allowed;
        if (request.Categories.Count > 0)
        {
            var wanted = request.Categories.Select(c => c.ToLowerInvariant()).ToHashSet();   // matches an offer's destination OR category
            narrowed = narrowed.Where(o => wanted.Contains(o.Destination.ToLowerInvariant()) || wanted.Contains(o.Category.ToLowerInvariant()));
        }
        if (request.MaxPricePerPerson is { } max) narrowed = narrowed.Where(o => o.PricePerPerson <= max);

        // 3. Rank for this member (generic cheapest-first if we know nothing about them). Ranking only orders: it cannot add or resurrect offers.
        var ordered = OfferRanking.Order(narrowed, member).ToList();

        // 4. The cap, LAST, so banned offers (already gone) never use up slots and a short list is never padded. No cap means unlimited.
        var shown = rules.MaxRecommendations is { } cap ? ordered.Take(cap).ToList() : ordered;

        // 5. A final, independent check of the answer itself. If we ever got here by a bug, nothing is shown.
        Verify(shown, rules);

        return new PipelineResult(shown, all.Count - allowed.Count, ordered.Count - shown.Count);
    }

    /// <summary>
    /// The last line of defense: whatever the steps above did, the result must contain no banned offer, respect the cap, and have no
    /// duplicates. This is what would turn a bug in the pipeline into "no recommendations" instead of a forbidden offer on a member's screen.
    /// The public message deliberately says nothing about the partner's rules.
    /// </summary>
    public static void Verify(IReadOnlyList<Offer> offers, PartnerRules rules)
    {
        var banned = offers.FirstOrDefault(o => OfferExclusions.IsBanned(TermsOf(o), rules.BannedTerms));
        if (banned is not null) throw Refused($"offer {banned.Id} contains a banned term");
        if (rules.MaxRecommendations is { } cap && offers.Count > cap) throw Refused($"{offers.Count} offers exceed the cap of {cap}");
        var duplicate = offers.GroupBy(o => o.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw Refused($"offer {duplicate.Key} appears more than once");
    }

    private static PartnerRulesException Refused(string detail) =>
        new(PartnerRulesErrors.SafetyCheckFailed, "Recommendations could not be verified against the partner's rules, so none can be returned.", detail);

    public static OfferTerms TermsOf(Offer o) =>
        new(o.Components.Select(c => c.ComponentType).ToHashSet(), o.Tags.Select(t => t.Tag).ToHashSet());
}
