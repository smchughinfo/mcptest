using Platform.Domain;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;

namespace Platform.Decisions;

/// <summary>What the pipeline decided: the offers to show, and how many each rule removed (for the logs).</summary>
public record PipelineResult(IReadOnlyList<Offer> Offers, int Banned, int Capped, PipelineTrace Trace);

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
        var steps = new List<PipelineStep>();

        // Every filter goes through here: keep what has no objection, and note what was dropped and why (the developer X-ray).
        List<Offer> Filter(string name, List<Offer> input, Func<Offer, string?> objection)
        {
            var kept = new List<Offer>();
            var dropped = new List<DroppedOffer>();
            foreach (var o in input)
                if (objection(o) is { } why) dropped.Add(new DroppedOffer(o.Id, why)); else kept.Add(o);
            steps.Add(new PipelineStep(name, input.Count, kept.Count, dropped));
            return kept;
        }

        // 1. The partner's bans: out if anything the offer contains is banned (components and tags; never the label).
        var allowed = Filter("partner-bans", all, o => Contained(o, rules.BannedTerms) is { Length: > 0 } hit ? $"contains {hit}, banned by the partner" : null);

        // 2. The member's own preferences can only NARROW what is left (they never touch the partner's bans):
        //    avoid = out if it contains ANY of these; include = must contain ALL of these; locations = some stop inside; price = at most.
        var narrowed = allowed;
        if (request.Avoid.Count > 0)
        {
            var avoid = request.Avoid.ToHashSet();
            narrowed = Filter("avoid", narrowed, o => Contained(o, avoid) is { Length: > 0 } hit ? $"contains {hit}" : null);
        }
        if (request.Include.Count > 0)
            narrowed = Filter("include", narrowed, o => string.Join(", ", request.Include.Where(w => !OfferExclusions.IsBanned(TermsOf(o), new HashSet<CanonicalTerm> { w })).Select(w => w.Term))   // "contains it" is the same test as "is banned by it"
                is { Length: > 0 } missing ? $"does not contain {missing}" : null);
        if (request.Locations is { } places)
            narrowed = Filter("locations", narrowed, o => o.Locations.Any(l => places.Contains(l.Location)) ? null : "no stop in the places asked for");
        if (request.MaxPricePerPerson is { } max)
            narrowed = Filter("max-price", narrowed, o => o.PricePerPerson <= max ? null : $"costs {o.PricePerPerson}, over {max}");

        // 3. Rank for this member (generic cheapest-first if we know nothing about them). Ranking only orders: it cannot add or resurrect offers.
        var ordered = OfferRanking.Order(narrowed, member, request.Index).ToList();

        // 4. The cap, LAST, so banned offers (already gone) never use up slots and a short list is never padded. No cap means unlimited.
        //    DECISION: a "session" is ONE call. The model may call again with different preferences (that is its job), and each call is capped
        //    on its own. A cap across a whole conversation would need server-side memory of what was shown, which the stateless design avoids;
        //    the concierge owns the conversation and can enforce its own limit. See README A (trade-offs).
        var shown = rules.MaxRecommendations is { } cap ? ordered.Take(cap).ToList() : ordered;
        steps.Add(new PipelineStep("cap", ordered.Count, shown.Count, ordered.Skip(shown.Count).Select(o => new DroppedOffer(o.Id, $"over the partner's limit of {rules.MaxRecommendations}")).ToList()));

        // 5. A final, independent check of the answer itself. If we ever got here by a bug, nothing is shown.
        Verify(shown, rules);

        var ranking = ordered.Select(o => OfferRanking.Explain(o, member, request.Index)).ToList();
        var trace = new PipelineTrace(all.Select(o => o.Id).ToList(), steps, ranking, shown.Select(o => o.Id).ToList()) { Names = all.ToDictionary(o => o.Id, o => $"{o.Name} (${o.PricePerPerson})") };
        return new PipelineResult(shown, all.Count - allowed.Count, ordered.Count - shown.Count, trace);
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

    /// <summary>Which of these terms the offer contains, for the explanation. Uses the same test as the decision itself.</summary>
    private static string Contained(Offer o, IReadOnlySet<CanonicalTerm> terms) =>
        string.Join(", ", terms.Where(t => OfferExclusions.IsBanned(TermsOf(o), new HashSet<CanonicalTerm> { t })).Select(t => t.Term).Order(StringComparer.Ordinal));

    public static OfferTerms TermsOf(Offer o) =>
        new(o.Components.Select(c => c.ComponentType).ToHashSet(), o.Tags.Select(t => t.Tag).ToHashSet());
}
