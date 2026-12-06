using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// Ranking: a small, explainable rule. Score = +2 if the offer's category matches a booking type the member has had, +1 if its destination
/// is not one they recently visited. Equal scores: Platinum members see pricier offers first, everyone else cheaper first, then by id.
/// Ranking only ORDERS; it never adds an offer and never lets a banned one back in.
/// </summary>
public class RankingTests
{
    private static Offer O(string id, string dest, string cat, int price, string[]? comps = null) => new()
    {
        Id = id, Name = id, Destination = dest, Category = cat, PricePerPerson = price, Nights = 5,
        Locations = [new OfferLocation { OfferId = id, Location = dest }],
        Components = (comps ?? ["hotel"]).Select(c => new OfferComponent { OfferId = id, ComponentType = c }).ToList(),
    };
    private static MemberContext Ctx(string? tier, params (string Dest, string Type)[] recent) =>
        new(tier, recent.Select(r => new RecentBooking(r.Dest.ToLowerInvariant(), r.Type.ToLowerInvariant())).ToList());
    private static PartnerRules NoRules => new("p", null, new HashSet<CanonicalTerm>(), 1);
    private static string[] Order(IEnumerable<Offer> catalog, MemberContext? member, PartnerRules? rules = null, LocationIndex? index = null) =>
        RecommendationPipeline.Run(catalog, ResolvedRequest.None(index), rules ?? NoRules, member).Offers.Select(o => o.Id).ToArray();

    // the four cruise-free offers in the real catalog
    private static readonly Offer[] Four = [O("rs-001", "Mexico", "resort", 1180), O("sk-001", "Switzerland", "ski", 2300), O("ct-001", "Portugal", "city-break", 640), O("pk-002", "USA", "package", 1750)];

    [Fact]
    public void Alice_Gold_who_has_booked_resort_ski_and_city_breaks_sees_those_first_cheapest_first()
        => Assert.Equal(["ct-001", "rs-001", "sk-001", "pk-002"],
            Order(Four, Ctx("gold", ("Alaska", "cruise"), ("Portugal", "city-break"), ("Switzerland", "ski"), ("Mexico", "resort"), ("Bahamas", "cruise"))));

    [Fact]
    public void Bob_Silver_gets_a_different_order_from_Alice_because_his_history_is_different()
        => Assert.Equal(["ct-001", "pk-002", "rs-001", "sk-001"],
            Order(Four, Ctx("silver", ("Japan", "city-break"), ("Hawaii", "package"), ("Mexico", "resort"))));

    [Fact]
    public void A_new_destination_beats_a_repeat_when_the_member_likes_neither()
        => Assert.Equal(["b", "a"], Order([O("a", "Seen", "x", 100), O("b", "Fresh", "y", 900)], Ctx("gold", ("Seen", "other"))));

    [Fact]
    public void Liking_a_type_outweighs_novelty()
        => Assert.Equal(["liked-but-seen", "new-but-unliked"], Order([O("new-but-unliked", "Fresh", "y", 100), O("liked-but-seen", "Seen", "ski", 900)], Ctx("gold", ("Seen", "ski"))));

    [Fact]
    public void Platinum_sees_the_pricier_of_two_equal_offers_first_and_everyone_else_the_cheaper()
    {
        var tie = new[] { O("cheap", "A", "x", 100), O("dear", "B", "x", 900) };
        Assert.Equal(["dear", "cheap"], Order(tie, Ctx("platinum")));
        Assert.Equal(["cheap", "dear"], Order(tie, Ctx("gold")));
        Assert.Equal(["cheap", "dear"], Order(tie, Ctx("silver")));
        Assert.Equal(["cheap", "dear"], Order(tie, Ctx(null)));   // unknown tier: treated like everyone else
    }

    [Fact]
    public void A_stop_inside_a_place_the_member_just_booked_counts_as_a_repeat()
    {
        var index = new LocationIndex([("Greece", null), ("Santorini", "Greece"), ("Fresh", null)]);
        var offers = new[] { O("a", "Santorini", "x", 100), O("b", "Fresh", "x", 900) };
        Assert.Equal(["b", "a"], Order(offers, Ctx("gold", ("Greece", "other")), index: index));   // Santorini sits inside Greece, which they booked
        Assert.Equal(["a", "b"], Order(offers, Ctx("gold", ("Fresh2", "other")), index: index));   // an unrelated booking changes nothing
    }

    [Fact]
    public void Without_a_member_context_the_order_is_the_generic_cheapest_first()
        => Assert.Equal(["ct-001", "rs-001", "pk-002", "sk-001"], Order(Four, null));

    [Fact]
    public void Equal_everything_is_ordered_by_id_so_the_answer_never_wobbles()
        => Assert.Equal(["a", "b", "c"], Order([O("c", "D", "x", 100), O("a", "D", "x", 100), O("b", "D", "x", 100)], Ctx("gold")));

    [Fact]
    public void A_member_who_loves_cruises_still_never_sees_one_when_the_partner_bans_them()
    {
        var catalog = new[] { O("cr-1", "Alaska", "cruise", 500, ["cruise"]), O("h-1", "Mexico", "resort", 900) };
        var cruiseLover = Ctx("platinum", ("Alaska", "cruise"), ("Greece", "cruise"), ("Bahamas", "cruise"));
        var banned = new PartnerRules("p", null, new HashSet<CanonicalTerm> { new("cruise", TermKinds.Component) }, 1);
        Assert.Equal(["h-1"], Order(catalog, cruiseLover, banned));
    }

    [Fact]
    public void Ranking_changes_the_order_not_the_set_and_the_cap_keeps_the_top_of_the_ranked_list()
    {
        var capped = new PartnerRules("p", 2, new HashSet<CanonicalTerm>(), 1);
        Assert.Equal(["ct-001", "rs-001"], Order(Four, Ctx("gold", ("Mexico", "resort"), ("Portugal", "city-break")), capped));
        Assert.Equal(4, Order(Four, Ctx("gold", ("Mexico", "resort"))).Length);
    }

    [Fact]
    public void A_thousand_random_members_never_break_a_rule()
    {
        var rng = new Random(20261204);
        string[] components = ["flight", "hotel", "cruise", "car", "activity"], places = ["Alaska", "Greece", "Maui", "Rome"], labels = ["cruise", "resort", "ski", "package"], tiers = ["silver", "gold", "platinum"];
        for (var i = 0; i < 1000; i++)
        {
            var catalog = Enumerable.Range(0, rng.Next(0, 26)).Select(n => O($"o{n:D2}", places[rng.Next(4)], labels[rng.Next(4)], rng.Next(1, 6) * 100, components.Where(_ => rng.Next(3) == 0).ToArray())).ToList();
            var banned = new HashSet<CanonicalTerm>(components.Where(_ => rng.Next(4) == 0).Select(c => new CanonicalTerm(c, TermKinds.Component)));
            var rules = new PartnerRules("p", rng.Next(3) == 0 ? null : rng.Next(1, 7), banned, 1);
            var member = rng.Next(4) == 0 ? null : new MemberContext(rng.Next(3) == 0 ? null : tiers[rng.Next(3)],
                Enumerable.Range(0, rng.Next(0, 6)).Select(_ => new RecentBooking(places[rng.Next(4)].ToLowerInvariant(), labels[rng.Next(4)])).ToList());
            var request = ResolvedRequest.None();

            var result = RecommendationPipeline.Run(catalog, request, rules, member);
            var uncapped = RecommendationPipeline.Run(catalog, request, rules with { MaxRecommendations = null }, member);
            var allowedIds = catalog.Where(o => !banned.Any(t => o.Components.Any(c => c.ComponentType == t.Term))).Select(o => o.Id).ToHashSet();
            var where = $"scenario {i} (seed 20261204)";

            Assert.True(result.Offers.All(o => allowedIds.Contains(o.Id)), $"banned offer shown in {where}");
            Assert.True(rules.MaxRecommendations is null || result.Offers.Count <= rules.MaxRecommendations, $"cap exceeded in {where}");
            Assert.Equal(allowedIds.OrderBy(x => x), uncapped.Offers.Select(o => o.Id).OrderBy(x => x));                    // ranking is a permutation of the allowed set
            Assert.Equal(uncapped.Offers.Take(result.Offers.Count).Select(o => o.Id), result.Offers.Select(o => o.Id));    // the cap keeps the TOP of the ranked list
            Assert.Equal(result.Offers.Select(o => o.Id), RecommendationPipeline.Run(catalog, request, rules, member).Offers.Select(o => o.Id));   // deterministic
        }
    }
}
