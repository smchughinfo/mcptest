using Platform.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>The seeded places, climate numbers, event kinds and extra offer tags (step 1 of the local-knowledge work).</summary>
public class LocalKnowledgeSeedTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;
    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:"); await _conn.OpenAsync();
        _db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(_conn).Options);
        await _db.Database.EnsureCreatedAsync(); await _db.SeedVocabularyAsync(); await _db.SeedLocationsAsync(); await _db.SeedClimateAsync(); await _db.SeedCatalogAsync();
    }
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    [Fact]
    public async Task Every_place_has_coordinates_and_twelve_months_and_nothing_else_has_climate()
    {
        var places = await _db.Locations.Where(l => l.Kind == LocationKinds.Place).ToListAsync();
        Assert.Equal(13, places.Count);
        foreach (var p in places)
        {
            Assert.NotNull(p.Latitude); Assert.NotNull(p.Longitude);
            Assert.Equal(Enumerable.Range(1, 12), (await _db.Climate.Where(c => c.Location == p.Name).Select(c => c.Month).ToListAsync()).Order());
        }
        var withClimate = await _db.Climate.Select(c => c.Location).Distinct().ToListAsync();
        Assert.Equal(places.Select(p => p.Name).Order(), withClimate.Order());
    }

    [Fact]
    public async Task Every_stop_an_offer_makes_that_is_a_place_has_numbers_so_a_member_can_ask_about_the_weather_there()
    {
        var stops = await _db.OfferLocations.Select(o => o.Location).Distinct().ToListAsync();
        var kinds = await _db.Locations.ToDictionaryAsync(l => l.Name, l => l.Kind);
        Assert.All(stops, s => Assert.Contains(kinds[s], new[] { LocationKinds.Place, LocationKinds.Country }));   // regions are never a stop
    }

    [Fact]
    public async Task The_climate_numbers_are_sensible_and_the_seasons_run_the_right_way_round()
    {
        Assert.All(await _db.Climate.ToListAsync(), c => { Assert.InRange(c.AvgHighC, -30, 50); Assert.True(c.AvgLowC < c.AvgHighC); Assert.InRange(c.RainMm, 0, 1000); Assert.InRange(c.RainyDays, 0, 31); });
        double High(string place, int month) => _db.Climate.Single(c => c.Location == place && c.Month == month).AvgHighC;
        Assert.True(High("Zermatt", 1) < 5 && High("Zermatt", 7) > 15);             // northern winter / summer
        Assert.True(High("Miami", 1) > 20);
        Assert.True(High("Lisbon", 7) > High("Lisbon", 1));
    }

    [Fact]
    public async Task The_numbers_carry_no_words_like_cold_or_warm()
    {
        var text = ClimateSeeder.Read().Source + string.Join(" ", ClimateSeeder.Read().Places.Keys);
        foreach (var word in new[] { "cold", "warm", "hot", "mild", "chilly" }) Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Event_kinds_are_terms_of_their_own_kind_and_no_offer_uses_them()
    {
        var kinds = await _db.Terms.Where(t => t.Kind == TermKinds.Event).Select(t => t.Term).ToListAsync();
        Assert.Equal(11, kinds.Count);
        Assert.Contains("convention", kinds);
        var used = (await _db.OfferComponents.Select(c => c.ComponentType).ToListAsync()).Concat(await _db.OfferTags.Select(t => t.Tag).ToListAsync());
        Assert.Empty(used.Intersect(kinds));
        // every offer word is a component or tag term (an offer can never carry a tier or an event kind)
        var allowed = (await _db.Terms.Where(t => t.Kind == TermKinds.Component || t.Kind == TermKinds.Tag).Select(t => t.Term).ToListAsync()).ToHashSet();
        Assert.All(used, w => Assert.Contains(w, allowed));
    }

    [Fact]
    public async Task Offer_tags_are_stable_attributes_never_weather_or_season()
    {
        var tags = await _db.OfferTags.Select(t => t.Tag).Distinct().ToListAsync();
        Assert.Equal(new[] { "adults-only", "all-inclusive", "free-cancellation", "kids-club" }, tags.Order());
        foreach (var banned in new[] { "cold", "warm", "summer", "winter", "beach", "snow" }) Assert.DoesNotContain(tags, t => t.Contains(banned));
    }

    [Fact]
    public async Task Seeding_twice_changes_nothing()
    {
        var before = (await _db.Climate.CountAsync(), await _db.Locations.CountAsync(), await _db.Terms.CountAsync());
        await _db.SeedVocabularyAsync(); await _db.SeedLocationsAsync(); await _db.SeedClimateAsync();
        Assert.Equal(before, (await _db.Climate.CountAsync(), await _db.Locations.CountAsync(), await _db.Terms.CountAsync()));
    }
}
