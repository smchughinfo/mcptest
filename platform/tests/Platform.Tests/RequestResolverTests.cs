using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>The model's free strings become our closed vocabulary, or an error that TEACHES what would have worked. Never a guess.</summary>
public class RequestResolverTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;
    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:"); await _conn.OpenAsync();
        _db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(_conn).Options);
        await _db.Database.EnsureCreatedAsync(); await _db.SeedVocabularyAsync(); await _db.SeedLocationsAsync();
    }
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    private Task<ResolvedRequest> Resolve(string[]? include = null, string[]? avoid = null, string[]? locations = null, int? max = null) =>
        new RequestResolver(_db).ResolveAsync(new RecommendationRequest(include ?? [], avoid ?? [], locations ?? [], max), default);

    [Fact]
    public async Task Terms_resolve_to_our_canonical_words_with_their_kinds_ignoring_case()
    {
        var r = await Resolve(include: ["HOTEL", "all-inclusive"], avoid: [" Flight "]);
        Assert.Equal([new CanonicalTerm("hotel", TermKinds.Component), new CanonicalTerm("all-inclusive", TermKinds.Tag)], r.Include);
        Assert.Equal([new CanonicalTerm("flight", TermKinds.Component)], r.Avoid);
    }

    [Fact]
    public async Task Repeated_values_collapse()
        => Assert.Single((await Resolve(include: ["hotel", "Hotel", "HOTEL"])).Include);

    [Fact]
    public async Task A_tier_word_is_not_a_filter_value()
        => await Assert.ThrowsAsync<RequestValueException>(() => Resolve(include: ["gold"]));   // tiers exist in Terms but are not things an offer contains

    [Fact]
    public async Task An_unknown_value_teaches_by_listing_every_valid_value_with_its_meaning()
    {
        var ex = await Assert.ThrowsAsync<RequestValueException>(() => Resolve(avoid: ["beach"]));
        Assert.Equal(RequestErrors.UnknownValue, ex.Code);
        foreach (var expected in new[] { "flight (air travel)", "hotel (accommodation)", "cruise (a sea or river voyage)", "car (rental car)", "all-inclusive (meals and drinks included)" })
            Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain("gold", ex.Message);
    }

    [Fact]
    public async Task A_region_means_everything_inside_it()
    {
        var r = await Resolve(locations: ["europe"]);
        Assert.Contains("Santorini", r.Locations!); Assert.Contains("Lisbon", r.Locations!); Assert.Contains("Europe", r.Locations!);
        Assert.DoesNotContain("Juneau", r.Locations!);
    }

    [Fact]
    public async Task A_town_means_just_that_town()
    {
        var r = await Resolve(locations: ["Santorini"]);
        Assert.True(r.Locations!.SetEquals(["Santorini"]));
    }

    [Fact]
    public async Task Several_places_are_alternatives_so_their_subtrees_are_joined()
    {
        var r = await Resolve(locations: ["Greece", "Alaska"]);
        Assert.Contains("Mykonos", r.Locations!); Assert.Contains("Juneau", r.Locations!); Assert.DoesNotContain("Italy", r.Locations!);
    }

    [Fact]
    public async Task An_unknown_location_lists_the_top_level_regions()
    {
        var ex = await Assert.ThrowsAsync<RequestValueException>(() => Resolve(locations: ["Greek islands"]));
        Assert.Equal(RequestErrors.UnknownLocation, ex.Code);
        Assert.Contains("Alaska, Asia, Canada, Caribbean, Europe, Mexico, USA", ex.Message);
        Assert.DoesNotContain("Did you mean", ex.Message);   // nothing close enough to suggest
    }

    [Fact]
    public async Task Every_unknown_location_is_named_at_once_and_known_ones_are_not()
    {
        var ex = await Assert.ThrowsAsync<RequestValueException>(() => Resolve(locations: ["Australia", "Greece", "Chile"]));
        Assert.StartsWith("Unknown locations 'Australia', 'Chile'.", ex.Message);
    }

    [Fact]
    public async Task A_near_miss_gets_a_did_you_mean()
    {
        var ex = await Assert.ThrowsAsync<RequestValueException>(() => Resolve(locations: ["Santorini island"]));
        Assert.Contains("Did you mean: Santorini?", ex.Message);
    }

    [Fact]
    public async Task No_preferences_means_no_narrowing()
    {
        var r = await Resolve(max: 500);
        Assert.Empty(r.Include); Assert.Empty(r.Avoid); Assert.Null(r.Locations); Assert.Equal(500, r.MaxPricePerPerson);
    }

    [Fact]
    public async Task A_very_long_bad_value_is_clipped_in_the_message()
    {
        var ex = await Assert.ThrowsAsync<RequestValueException>(() => Resolve(include: [new string('x', 40)]));
        Assert.True(ex.Message.Length < 600);
    }
}
