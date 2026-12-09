using Platform.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using Platform.Data;
using Platform.Intake.Request;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// The words the model is shown are filled from the vocabulary and location tables (ModelVocabulary), and the seeded catalog and
/// location tree must be well-formed.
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

    private static Tool Placeholders() => new() { Name = "t", Description = $"Values: {ModelVocabulary.Terms}. Regions: {ModelVocabulary.Regions}." };

    [Fact]
    public async Task The_model_is_shown_every_component_and_tag_term_and_every_top_level_place()
    {
        var shown = (await ModelVocabulary.FillAsync(Placeholders(), _db, default)).Description!;
        foreach (var t in await _db.Terms.Where(t => t.Kind == TermKinds.Component || t.Kind == TermKinds.Tag).ToListAsync())
            Assert.Contains($"{t.Term} ({t.Description.ToLowerInvariant()})", shown);
        Assert.EndsWith("Regions: Alaska, Asia, Canada, Caribbean, Europe, Mexico, USA.", shown);
        Assert.DoesNotContain("{", shown);
    }

    [Fact]
    public async Task A_region_added_as_a_row_is_shown_at_once_and_the_shared_tool_is_left_alone()
    {
        var tool = Placeholders();
        _db.Locations.Add(new Platform.Domain.Location { Name = "Oceania" }); await _db.SaveChangesAsync();
        Assert.Contains("Oceania", (await ModelVocabulary.FillAsync(tool, _db, default)).Description);
        Assert.Contains(ModelVocabulary.Regions, tool.Description);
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
