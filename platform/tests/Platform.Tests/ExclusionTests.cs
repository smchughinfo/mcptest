using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Auth;
using Platform.Data;
using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Platform.Services;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// Slice 2: apply the partner's banned terms to offers. An offer is out if any banned term is among its components or tags.
/// The catalog LABEL is never consulted. These run the whole chain on the real seeded catalog:
/// the partner's raw config -> intake (translation) -> the recommendation service.
/// </summary>
public class ExclusionTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(_conn).Options);
        await _db.Database.EnsureCreatedAsync();
        await _db.SeedVocabularyAsync();
        await _db.SeedLocationsAsync();
        await _db.SeedCatalogAsync();
    }
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    private sealed class FakeSource(RawPartnerConfig raw) : IPartnerConfigSource
    {
        public Task<RawPartnerConfig> GetAsync(string partnerId, CancellationToken ct) => Task.FromResult(raw);
    }

    /// <summary>The real path: partner words -> intake -> service -> ids of what the member would see.</summary>
    private async Task<List<string>> Ids(string partner, int? cap, string[] theirWords, string[]? include = null, string[]? avoid = null, string[]? locations = null, int? maxPrice = null)
    {
        var loader = new PartnerRulesLoader(new FakeSource(new RawPartnerConfig(partner, cap, theirWords.ToList(), 1, DateTime.UtcNow)), _db,
            NullLogger<PartnerRulesLoader>.Instance, Options.Create(new PartnerConfigOptions()));
        var rules = await loader.LoadAsync(partner, default);
        var service = new RecommendationService(_db, NullLogger<RecommendationService>.Instance);
        var request = await new RequestResolver(_db).ResolveAsync(new RecommendationRequest(include ?? [], avoid ?? [], locations ?? [], maxPrice), default);
        var result = await service.GetAsync(new CallerIdentity("https://x/", "member-1", partner), request, rules, null, default);
        return result.Recommendations.Select(r => r.Id).OrderBy(i => i).ToList();
    }

    /// <summary>Same chain, but in the order the member sees it (not sorted).</summary>
    private async Task<List<string>> Shown(string partner, int? cap, string[] theirWords)
    {
        var loader = new PartnerRulesLoader(new FakeSource(new RawPartnerConfig(partner, cap, theirWords.ToList(), 1, DateTime.UtcNow)), _db,
            NullLogger<PartnerRulesLoader>.Instance, Options.Create(new PartnerConfigOptions()));
        var service = new RecommendationService(_db, NullLogger<RecommendationService>.Instance);
        var result = await service.GetAsync(new CallerIdentity("https://x/", "member-1", partner), await new RequestResolver(_db).ResolveAsync(new RecommendationRequest([], [], [], null), default), await loader.LoadAsync(partner, default), null, default);
        return result.Recommendations.Select(r => r.Id).ToList();
    }

    [Fact]
    public async Task The_banks_partner_bans_cruises_and_caps_at_three_so_gets_the_three_cheapest_cruise_free_offers()
        => Assert.Equal(new[] { "ct-003", "ct-001", "ct-002" }, await Shown("partner-demo-bank", 3, ["cruise"]));   // 620, 640, 690

    [Fact]
    public async Task The_clubs_cap_of_five_applies_after_its_bans_so_the_five_cheapest_remaining_offers_show()
        => Assert.Equal(new[] { "ct-003", "ct-001", "ct-002", "ct-004", "tr-001" }, await Shown("partner-club", 5, ["cruises", "all inclusive"]));

    [Fact]
    public async Task A_partner_with_no_cap_and_no_bans_sees_everything_cheapest_first()
    {
        var shown = await Shown("partner-test", null, []);
        Assert.Equal(18, shown.Count);
        Assert.Equal("ct-003", shown[0]);   // 620, the cheapest offer in the catalog
    }

    private static readonly string[] CruiseBearing = ["cr-001", "cr-002", "cr-003", "cr-004", "cr-005", "cr-006", "cr-007", "cr-008", "pk-001", "rs-003"];

    [Fact]
    public async Task A_partner_with_no_bans_sees_the_whole_catalog()
        => Assert.Equal(18, (await Ids("partner-test", null, [])).Count);

    [Fact]
    public async Task Banning_cruise_removes_every_offer_that_contains_one_and_nothing_else()
        => Assert.Equal(new[] { "ct-001", "ct-002", "ct-003", "ct-004", "pk-002", "rs-001", "sk-001", "tr-001" }, await Ids("partner-demo-bank", null, ["cruise"]));   // no cap here: this test is only about the bans

    [Theory]
    [InlineData("cr-007", "label variant 'river-cruise'")]
    [InlineData("cr-008", "label variant 'cruises'")]
    [InlineData("pk-001", "bundle labeled 'package' that contains a cruise")]
    [InlineData("rs-003", "mislabeled: called a 'resort', actually includes a cruise")]
    public async Task The_awkward_offers_are_excluded_because_their_components_say_cruise(string offerId, string why)
        => Assert.DoesNotContain(offerId, await Ids("partner-demo-bank", null, ["cruise"]));

    [Fact]
    public async Task Offers_with_no_cruise_in_them_stay()
    {
        var ids = await Ids("partner-demo-bank", null, ["cruise"]);
        foreach (var control in new[] { "rs-001", "sk-001", "ct-001", "pk-002" }) Assert.Contains(control, ids);
    }

    [Fact]
    public async Task A_partner_in_its_own_words_gets_the_same_result_through_translation()
        => Assert.Equal(await Ids("partner-demo-bank", null, ["cruise"]), (await Ids("partner-club", null, ["cruises"])));

    [Fact]
    public async Task A_banned_tag_removes_offers_that_carry_it_in_addition_to_the_cruise_ban()
        => Assert.Equal(new[] { "ct-001", "ct-002", "ct-003", "ct-004", "pk-002", "sk-001", "tr-001" }, await Ids("partner-club", null, ["cruises", "all inclusive"]));   // no cap here, so the tag ban is the only thing that removes rs-001

    [Fact]
    public async Task A_preference_can_only_narrow_so_it_cannot_bring_a_banned_offer_back()
    {
        Assert.Empty(await Ids("partner-demo-bank", null, ["cruise"], include: ["cruise"]));         // asking for cruises
        Assert.Empty(await Ids("partner-demo-bank", null, ["cruise"], locations: ["Greece"]));        // every offer that stops in Greece contains a cruise
        Assert.Equal(new[] { "ct-001" }, await Ids("partner-demo-bank", null, ["cruise"], locations: ["Portugal", "Greece"]));
    }

    [Fact]
    public async Task A_preference_for_a_price_still_applies_after_exclusions()
        => Assert.Equal(new[] { "ct-001", "ct-002", "ct-003", "ct-004" }, await Ids("partner-demo-bank", null, ["cruise"], maxPrice: 1000));

    [Fact]
    public async Task A_valid_place_with_no_offers_returns_an_empty_list_not_an_error()
        => Assert.Empty(await Ids("partner-club", null, [], locations: ["Asia"]));   // a valid place that no offer visits

    // ---- the decision these tests pin down: the LABEL is never consulted ----
    [Fact]
    public async Task An_offer_labeled_cruise_with_no_cruise_in_it_is_kept_because_components_decide()
    {
        _db.Offers.Add(new Offer { Id = "x-001", Name = "Cruise-port hotel stay", Destination = "Miami", Category = "cruise", PricePerPerson = 300, Nights = 2,
                                   Components = [new OfferComponent { ComponentType = "hotel" }], Locations = [new OfferLocation { Location = "Miami" }] });
        await _db.SaveChangesAsync();
        Assert.Contains("x-001", await Ids("partner-demo-bank", null, ["cruise"]));
    }

    [Fact]
    public void Matching_is_by_kind_so_a_banned_component_does_not_match_a_tag_of_the_same_name()
    {
        var banned = new HashSet<CanonicalTerm> { new("cruise", TermKinds.Component) };
        Assert.False(OfferExclusions.IsBanned(new OfferTerms(new HashSet<string> { "hotel" }, new HashSet<string> { "cruise" }), banned));
        Assert.True(OfferExclusions.IsBanned(new OfferTerms(new HashSet<string> { "hotel", "cruise" }, new HashSet<string>()), banned));
    }
}
