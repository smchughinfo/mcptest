using Platform.Domain;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;

namespace Platform.Decisions;

/// <summary>What the pipeline decided: the offers to show, and how many each rule removed (for the logs).</summary>
public record PipelineResult(IReadOnlyList<Offer> Offers, int Banned, int Capped);

/// <summary>
/// The partner-rules pipeline, as plain code with no database: catalog in, offers to show out. The order is the design:
/// bans first, then the member's preferences (which can only narrow), then ranking, then the cap, then a final safety check.
/// The service loads offers and calls this.
/// </summary>
public static class RecommendationPipeline
{
    public static PipelineResult Run(IEnumerable<Offer> catalog, ResolvedRequest request, PartnerRules rules, MemberContext? member = null)
    {
        var all = catalog.ToList();

        // 1. The partner's bans: out if anything the offer contains is banned (components and tags; never the label).
        var allowed = all.Where(o => !OfferExclusions.IsBanned(TermsOf(o), rules.BannedTerms)).ToList();

        // 2. The member's own preferences can only NARROW what is left (they never touch the partner's bans):
        //    avoid = out if it contains ANY of these; include = must contain ALL of these; locations = some stop inside; price = at most.
        IEnumerable<Offer> narrowed = allowed;
        if (request.Avoid.Count > 0) { var avoid = request.Avoid.ToHashSet(); narrowed = narrowed.Where(o => !OfferExclusions.IsBanned(TermsOf(o), avoid)); }
        foreach (var wanted in request.Include) { var one = new HashSet<CanonicalTerm> { wanted }; narrowed = narrowed.Where(o => OfferExclusions.IsBanned(TermsOf(o), one)); }   // "contains it" is the same test as "is banned by it"
        if (request.Locations is { } places) narrowed = narrowed.Where(o => o.Locations.Any(l => places.Contains(l.Location)));
        if (request.MaxPricePerPerson is { } max) narrowed = narrowed.Where(o => o.PricePerPerson <= max);

        // 3. Rank for this member (generic cheapest-first if we know nothing about them). Ranking only orders: it cannot add or resurrect offers.
        var ordered = OfferRanking.Order(narrowed, member, request.Index).ToList();

        // 4. The cap, LAST, so banned offers (already gone) never use up slots and a short list is never padded. No cap means unlimited.
        //    DECISION: a "session" is ONE call. The model may call again with different preferences (that is its job), and each call is capped
        //    on its own. A cap across a whole conversation would need server-side memory of what was shown, which the stateless design avoids;
        //    the concierge owns the conversation and can enforce its own limit. See README A (trade-offs).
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
