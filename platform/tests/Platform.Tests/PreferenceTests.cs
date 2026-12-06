using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Xunit;

namespace Platform.Tests;

/// <summary>The member's own preferences, applied by the pure pipeline. They only ever NARROW: they run after the partner's bans and cannot undo them.</summary>
public class PreferenceTests
{
    private static Offer O(string id, int price, string[] comps, string[]? tags = null, params string[] stops) => new()
    {
        Id = id, Name = id, Destination = stops.FirstOrDefault() ?? "x", Category = "x", PricePerPerson = price, Nights = 5,
        Components = comps.Select(c => new OfferComponent { OfferId = id, ComponentType = c }).ToList(),
        Tags = (tags ?? []).Select(t => new OfferTag { OfferId = id, Tag = t }).ToList(),
        Locations = stops.Select(s => new OfferLocation { OfferId = id, Location = s }).ToList(),
    };
    private static CanonicalTerm C(string t) => new(t, TermKinds.Component);
    private static PartnerRules Rules(params string[] banned) => new("p", null, banned.Select(C).ToHashSet(), 1);
    private static string[] Ids(IEnumerable<Offer> catalog, ResolvedRequest request, PartnerRules? rules = null) =>
        RecommendationPipeline.Run(catalog, request, rules ?? Rules(), null).Offers.Select(o => o.Id).ToArray();
    private static ResolvedRequest Req(CanonicalTerm[]? include = null, CanonicalTerm[]? avoid = null, string[]? places = null, LocationIndex? index = null) =>
        ResolvedRequest.None(index) with { Include = include ?? [], Avoid = avoid ?? [], Locations = places?.ToHashSet(StringComparer.OrdinalIgnoreCase) };

    private static readonly Offer[] Catalog = [O("h", 100, ["hotel"]), O("ha", 200, ["hotel", "activity"]), O("fha", 300, ["flight", "hotel", "activity"]), O("c", 400, ["cruise"])];

    [Fact] public void Include_means_the_offer_must_contain_ALL_of_them()
        => Assert.Equal(["ha", "fha"], Ids(Catalog, Req(include: [C("hotel"), C("activity")])));

    [Fact] public void Avoid_means_out_if_the_offer_contains_ANY_of_them()
        => Assert.Equal(["h", "ha", "c"], Ids(Catalog, Req(avoid: [C("flight")])));

    [Fact] public void Avoiding_several_things_removes_offers_with_any_of_them()
        => Assert.Equal(["h"], Ids(Catalog, Req(avoid: [C("flight"), C("activity"), C("cruise")])));

    [Fact] public void A_tag_can_be_included_or_avoided_like_a_component()
    {
        var offers = new[] { O("ai", 100, ["hotel"], ["all-inclusive"]), O("plain", 200, ["hotel"]) };
        Assert.Equal(["ai"], Ids(offers, Req(include: [new("all-inclusive", TermKinds.Tag)])));
        Assert.Equal(["plain"], Ids(offers, Req(avoid: [new("all-inclusive", TermKinds.Tag)])));
    }

    [Fact] public void Contradictory_preferences_give_an_empty_list_not_an_error()
        => Assert.Empty(Ids(Catalog, Req(include: [C("hotel")], avoid: [C("hotel")])));

    [Fact] public void A_member_cannot_include_their_way_past_a_partner_ban()
        => Assert.Empty(Ids(Catalog, Req(include: [C("cruise")]), Rules("cruise")));

    [Fact] public void A_member_avoid_adds_to_the_partner_bans_instead_of_replacing_them()
        => Assert.Equal(["h", "ha"], Ids(Catalog, Req(avoid: [C("flight")]), Rules("cruise")));

    [Fact] public void Avoiding_nothing_the_partner_banned_leaves_the_ban_in_force()
        => Assert.DoesNotContain("c", Ids(Catalog, Req(avoid: [C("car")]), Rules("cruise")));

    // ---- locations ----
    private static readonly LocationIndex Tree = new([("Europe", null), ("Greece", "Europe"), ("Santorini", "Greece"), ("Italy", "Europe"), ("Alaska", null), ("Juneau", "Alaska")]);

    [Fact]
    public void An_offer_matches_a_place_if_ANY_of_its_stops_is_inside_it()
    {
        var offers = new[] { O("med", 100, ["cruise"], null, "Italy", "Santorini"), O("alaska", 200, ["cruise"], null, "Juneau"), O("greek", 300, ["hotel"], null, "Santorini") };
        Assert.Equal(["med", "greek"], Ids(offers, Req(places: Tree.Subtree("Greece").ToArray(), index: Tree)));     // the cruise matches through its Santorini stop
        Assert.Equal(["med", "greek"], Ids(offers, Req(places: Tree.Subtree("Europe").ToArray(), index: Tree)));
        Assert.Equal(["alaska"], Ids(offers, Req(places: Tree.Subtree("Alaska").ToArray(), index: Tree)));
    }

    [Fact]
    public void Place_matching_ignores_case()
        => Assert.Equal(["a"], Ids([O("a", 1, ["hotel"], null, "Santorini")], Req(places: ["santorini"])));

    [Fact]
    public void A_place_no_offer_visits_gives_an_empty_list()
        => Assert.Empty(Ids(Catalog, Req(places: ["Nowhere"])));
}
