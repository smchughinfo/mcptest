using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// Slice 3: the cap and the final safety check, on the pure pipeline (no database). Includes a property test:
/// a thousand random catalogs and rule sets, and on every one the output must obey every rule.
/// </summary>
public class PipelineTests
{
    private static Offer O(string id, int price, string[] components, string[]? tags = null, string dest = "Dest", string cat = "cat") => new()
    {
        Id = id, Name = id, Destination = dest, Category = cat, PricePerPerson = price, Nights = 5,
        Locations = [new OfferLocation { OfferId = id, Location = dest }],
        Components = components.Select(c => new OfferComponent { OfferId = id, ComponentType = c }).ToList(),
        Tags = (tags ?? []).Select(t => new OfferTag { OfferId = id, Tag = t }).ToList(),
    };
    private static PartnerRules Rules(int? cap, params string[] bannedComponents) =>
        new("p", cap, bannedComponents.Select(t => new CanonicalTerm(t, TermKinds.Component)).ToHashSet(), 1);
    private static ResolvedRequest Req(int? maxPrice = null) => ResolvedRequest.None() with { MaxPricePerPerson = maxPrice };
    private static string[] Ids(PipelineResult r) => r.Offers.Select(o => o.Id).ToArray();

    // ---------- the pipeline's own account of itself ----------
    [Fact]
    public void The_trace_says_what_each_step_dropped_and_why_and_what_the_cap_cut()
    {
        var catalog = new[] { O("boat", 100, ["cruise"]), O("dear", 900, ["hotel"]), O("a", 200, ["hotel"]), O("b", 300, ["hotel"]) };
        var trace = RecommendationPipeline.Run(catalog, Req(maxPrice: 500), Rules(1, "cruise")).Trace;
        Assert.Equal(["partner-bans", "max-price", "cap"], trace.Steps.Select(s => s.Name));
        Assert.Equal(["boat", "dear", "b"], trace.Steps.Select(s => s.Dropped.Single().Id));
        Assert.Contains("cruise", trace.Steps[0].Dropped.Single().Why);
        Assert.Equal(["a", "b"], trace.Ranking.Select(r => r.Id));
        Assert.Equal(["a"], trace.Shown);
    }

    // ---------- the cap ----------
    [Fact]
    public void The_cap_keeps_the_cheapest_N_of_what_is_allowed()
    {
        var catalog = new[] { O("a", 500, ["hotel"]), O("b", 300, ["hotel"]), O("c", 400, ["hotel"]), O("d", 100, ["hotel"]) };
        Assert.Equal(["d", "b"], Ids(RecommendationPipeline.Run(catalog, Req(), Rules(2))));
    }

    [Fact]
    public void No_cap_means_unlimited()
        => Assert.Equal(4, RecommendationPipeline.Run(new[] { O("a", 1, ["hotel"]), O("b", 2, ["hotel"]), O("c", 3, ["hotel"]), O("d", 4, ["hotel"]) }, Req(), Rules(null)).Offers.Count);

    [Fact]
    public void A_cap_larger_than_the_list_returns_everything_not_an_error()
        => Assert.Equal(2, RecommendationPipeline.Run(new[] { O("a", 1, ["hotel"]), O("b", 2, ["hotel"]) }, Req(), Rules(50)).Offers.Count);

    [Fact]
    public void A_cap_of_one_returns_exactly_one()
        => Assert.Equal(["a"], Ids(RecommendationPipeline.Run(new[] { O("b", 9, ["hotel"]), O("a", 1, ["hotel"]) }, Req(), Rules(1))));

    [Fact]
    public void Banned_offers_do_not_use_up_cap_slots()
    {
        // the three cheapest are cruises. With a cap of 2 the member must still get 2 offers: the two cheapest NON-cruise ones.
        var catalog = new[] { O("cr1", 100, ["cruise"]), O("cr2", 200, ["cruise"]), O("cr3", 300, ["cruise"]), O("h1", 400, ["hotel"]), O("h2", 500, ["hotel"]), O("h3", 600, ["hotel"]) };
        var result = RecommendationPipeline.Run(catalog, Req(), Rules(2, "cruise"));
        Assert.Equal(["h1", "h2"], Ids(result));
        Assert.Equal(3, result.Banned);
    }

    [Fact]
    public void The_cap_applies_after_preferences()
    {
        var catalog = new[] { O("a", 100, ["hotel"]), O("b", 200, ["hotel"]), O("c", 900, ["hotel"]), O("d", 950, ["hotel"]) };
        Assert.Equal(["a", "b"], Ids(RecommendationPipeline.Run(catalog, Req(maxPrice: 500), Rules(3))));   // only 2 pass the price preference; cap 3 changes nothing
    }

    [Fact]
    public void Equal_prices_are_ordered_by_id_so_a_cap_in_the_middle_of_a_tie_is_deterministic()
    {
        var catalog = new[] { O("z", 100, ["hotel"]), O("m", 100, ["hotel"]), O("a", 100, ["hotel"]) };
        Assert.Equal(["a", "m"], Ids(RecommendationPipeline.Run(catalog, Req(), Rules(2))));
    }

    [Fact]
    public void The_result_says_how_many_each_rule_removed()
    {
        var catalog = new[] { O("cr", 100, ["cruise"]), O("h1", 200, ["hotel"]), O("h2", 300, ["hotel"]), O("h3", 400, ["hotel"]) };
        var r = RecommendationPipeline.Run(catalog, Req(), Rules(2, "cruise"));
        Assert.Equal(1, r.Banned);
        Assert.Equal(1, r.Capped);   // h3 was allowed but cut by the cap
    }

    [Fact]
    public void An_empty_catalog_gives_an_empty_list()
        => Assert.Empty(RecommendationPipeline.Run([], Req(), Rules(3, "cruise")).Offers);

    // ---------- the final safety check ----------
    [Fact]
    public void The_safety_check_passes_a_correct_result()
        => RecommendationPipeline.Verify([O("h", 100, ["hotel"])], Rules(3, "cruise"));

    [Fact]
    public void The_safety_check_refuses_a_result_that_contains_a_banned_offer()
    {
        var ex = Assert.Throws<PartnerRulesException>(() => RecommendationPipeline.Verify([O("h", 100, ["hotel"]), O("cr", 200, ["cruise"])], Rules(3, "cruise")));
        Assert.Equal(PartnerRulesErrors.SafetyCheckFailed, ex.Code);
        Assert.Contains("cr", ex.Detail);
        Assert.DoesNotContain("cruise", ex.Message);   // the public message reveals nothing about the partner's rules
    }

    [Fact]
    public void The_safety_check_refuses_a_result_longer_than_the_cap()
    {
        var ex = Assert.Throws<PartnerRulesException>(() => RecommendationPipeline.Verify([O("a", 1, ["hotel"]), O("b", 2, ["hotel"]), O("c", 3, ["hotel"])], Rules(2)));
        Assert.Equal(PartnerRulesErrors.SafetyCheckFailed, ex.Code);
    }

    [Fact]
    public void The_safety_check_refuses_a_result_with_the_same_offer_twice()
    {
        var ex = Assert.Throws<PartnerRulesException>(() => RecommendationPipeline.Verify([O("a", 1, ["hotel"]), O("a", 1, ["hotel"])], Rules(null)));
        Assert.Equal(PartnerRulesErrors.SafetyCheckFailed, ex.Code);
    }

    // ---------- the property test ----------
    [Fact]
    public void A_thousand_random_catalogs_and_rule_sets_never_break_the_rules()
    {
        var rng = new Random(20261203);   // fixed seed: the same scenarios on every run, so a failure is reproducible
        string[] components = ["flight", "hotel", "cruise", "car", "activity"], places = ["Alaska", "Greece", "Santorini", "Maui", "Rome"];
        var tree = new (string Name, string? Parent)[] { ("Europe", null), ("Greece", "Europe"), ("Santorini", "Greece"), ("Rome", "Europe"), ("Alaska", null), ("Maui", null) };
        var index = new LocationIndex(tree);
        var parentOf = tree.ToDictionary(t => t.Name, t => t.Parent, StringComparer.OrdinalIgnoreCase);
        bool Inside(string stop, string region) { for (string? n = stop; n is not null; n = parentOf.GetValueOrDefault(n)) if (string.Equals(n, region, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        string[] askable = ["Europe", "Greece", "Alaska", "Maui", "Rome", "Santorini"];

        for (var i = 0; i < 1000; i++)
        {
            var catalog = Enumerable.Range(0, rng.Next(0, 31)).Select(n =>
            {
                var o = O($"o{n:D2}", rng.Next(1, 6) * 100,   // few distinct prices: plenty of ties
                    components.Where(_ => rng.Next(3) == 0).ToArray(), rng.Next(4) == 0 ? ["all-inclusive"] : null, places[rng.Next(5)]);
                if (rng.Next(3) == 0) o.Locations.Add(new OfferLocation { OfferId = o.Id, Location = places[rng.Next(5)] });   // some offers make a second stop
                o.Locations = o.Locations.GroupBy(l => l.Location).Select(g => g.First()).ToList();
                return o;
            }).ToList();
            var banned = new HashSet<CanonicalTerm>(components.Where(_ => rng.Next(4) == 0).Select(c => new CanonicalTerm(c, TermKinds.Component)));
            if (rng.Next(5) == 0) banned.Add(new CanonicalTerm("all-inclusive", TermKinds.Tag));
            int? cap = rng.Next(3) == 0 ? null : rng.Next(1, 8);
            var wantedPlaces = askable.Where(_ => rng.Next(6) == 0).ToArray();
            int? maxPrice = rng.Next(2) == 0 ? null : rng.Next(1, 6) * 100;
            var rules = new PartnerRules("p", cap, banned, 1);
            var request = ResolvedRequest.None(index) with
            {
                MaxPricePerPerson = maxPrice,
                Locations = wantedPlaces.Length == 0 ? null : wantedPlaces.SelectMany(w => index.Subtree(w)).ToHashSet(StringComparer.OrdinalIgnoreCase),
            };

            var result = RecommendationPipeline.Run(catalog, request, rules);
            var shown = result.Offers;
            var where = $"scenario {i} (seed 20261203)";

            // an independent oracle, written with plain loops: what SHOULD be shown
            bool Banned(Offer o) => banned.Any(t => t.Kind == "component" ? o.Components.Any(c => c.ComponentType == t.Term) : o.Tags.Any(x => x.Tag == t.Term));
            bool Wanted(Offer o) => wantedPlaces.Length == 0 || o.Locations.Any(l => wantedPlaces.Any(w => Inside(l.Location, w)));
            var allowedSorted = catalog.Where(o => !Banned(o) && Wanted(o) && (maxPrice is null || o.PricePerPerson <= maxPrice)).OrderBy(o => o.PricePerPerson).ThenBy(o => o.Id).ToList();
            var expected = allowedSorted.Take(cap ?? int.MaxValue).Select(o => o.Id).ToList();

            Assert.True(shown.All(o => !Banned(o)), $"a banned offer was shown in {where}");
            Assert.True(cap is null || shown.Count <= cap, $"cap exceeded in {where}");
            Assert.Equal(shown.Count, shown.Select(o => o.Id).Distinct().Count());
            Assert.Equal(expected, Ids(result).ToList());                        // exactly the cheapest allowed, up to the cap: nothing better left out
            Assert.Equal(Ids(result), Ids(RecommendationPipeline.Run(catalog, request, rules)));   // same input, same answer
            RecommendationPipeline.Verify(shown, rules);                          // the final check agrees
            Assert.Equal(catalog.Count - catalog.Count(o => !Banned(o)), result.Banned);
        }
    }
}
