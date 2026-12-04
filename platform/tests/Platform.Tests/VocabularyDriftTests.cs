using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Intake.Request;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// The words the model is shown (ModelVocabulary, compile-time text) must match the real vocabulary and location tree, and the seeded catalog
/// must be well-formed. If someone adds a term or a region and forgets the description text, these fail.
/// </summary>
public class VocabularyDriftTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;
    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:"); await _conn.OpenAsync();
        _db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(_conn).Options);
        await _db.Database.EnsureCreatedAsync(); await _db.SeedVocabularyAsync(); await _db.SeedLocationsAsync(); await _db.SeedCatalogAsync();
    }
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    [Fact]
    public async Task The_terms_shown_to_the_model_are_exactly_the_component_and_tag_terms_with_their_meanings()
    {
        var terms = await _db.Terms.Where(t => t.Kind == "component" || t.Kind == "tag").ToListAsync();
        foreach (var t in terms) Assert.Contains($"{t.Term} ({t.Description.ToLowerInvariant()})", ModelVocabulary.Terms);
        Assert.Equal(terms.Count, ModelVocabulary.Terms.Split("), ").Length);   // nothing extra is advertised
    }

    [Fact]
    public async Task The_regions_shown_to_the_model_are_exactly_the_top_level_places()
    {
        var top = await _db.Locations.Where(l => l.Parent == null).Select(l => l.Name).ToListAsync();
        Assert.Equal(top.OrderBy(n => n, StringComparer.Ordinal), ModelVocabulary.Regions.Split(", "));
    }

    [Fact]
    public async Task Every_seeded_offer_stops_somewhere_and_every_stop_is_a_real_place()
    {
        var offers = await _db.Offers.Include(o => o.Locations).ToListAsync();
        var names = (await _db.Locations.Select(l => l.Name).ToListAsync()).ToHashSet();
        Assert.All(offers, o => { Assert.NotEmpty(o.Locations); Assert.All(o.Locations, l => Assert.Contains(l.Location, names)); });
    }

    [Fact]
    public async Task The_location_tree_has_no_missing_parents_and_no_cycles()
    {
        var all = await _db.Locations.ToListAsync();
        var names = all.Select(l => l.Name).ToHashSet();
        Assert.All(all, l => Assert.True(l.Parent is null || names.Contains(l.Parent), $"{l.Name} has a missing parent"));
        foreach (var l in all)
        {
            var seen = new HashSet<string>(); string? n = l.Name;
            while (n is not null) { Assert.True(seen.Add(n), $"cycle through {l.Name}"); n = all.First(x => x.Name == n).Parent; }
        }
    }

    [Fact]
    public async Task A_cruise_has_several_stops_in_the_seed()
        => Assert.True((await _db.Offers.Include(o => o.Locations).FirstAsync(o => o.Id == "cr-001")).Locations.Count > 1);
}
