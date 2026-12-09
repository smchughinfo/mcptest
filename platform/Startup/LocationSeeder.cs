using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;
using static Platform.Domain.LocationKinds;

namespace Platform.Startup;

public static class LocationSeeder
{
    /// <summary>(name, the place it sits inside, kind). Top-level regions have no parent. Must run before the catalog: offers stop at these places.
    /// Only a <c>place</c> gets climate numbers and local events; a country is too big to say what is on this week. Jamaica is an island stop used as a port, so it counts as a place.</summary>
    public static readonly (string Name, string? Parent, string Kind)[] Tree =
    [
        ("Europe", null, Region), ("Mediterranean", "Europe", Region), ("Greece", "Mediterranean", Country), ("Santorini", "Greece", Place), ("Mykonos", "Greece", Place), ("Italy", "Mediterranean", Country),
        ("Norway", "Europe", Country), ("Germany", "Europe", Country), ("Portugal", "Europe", Country), ("Lisbon", "Portugal", Place), ("Switzerland", "Europe", Country), ("Zermatt", "Switzerland", Place),
        ("Alaska", null, Region), ("Juneau", "Alaska", Place), ("Ketchikan", "Alaska", Place), ("Glacier Bay", "Alaska", Place),
        ("Caribbean", null, Region), ("Bahamas", "Caribbean", Country), ("Nassau", "Bahamas", Place), ("Jamaica", "Caribbean", Place),
        ("Mexico", null, Region), ("Riviera Maya", "Mexico", Place), ("Cozumel", "Mexico", Place),
        ("USA", null, Region), ("Florida", "USA", Region), ("Miami", "Florida", Place), ("Hawaii", "USA", Region), ("Maui", "Hawaii", Place),
        ("Canada", null, Region), ("Ontario", "Canada", Region), ("Niagara Falls", "Ontario", Place),
        ("Alberta", "Canada", Region), ("Banff", "Alberta", Place), ("British Columbia", "Canada", Region), ("Vancouver", "British Columbia", Place),
        ("Quebec", "Canada", Region), ("Quebec City", "Quebec", Place),
        ("Asia", null, Region), ("Japan", "Asia", Country),
    ];

    public static async Task SeedLocationsAsync(this PlatformDb db)
    {
        var coordinates = ClimateSeeder.Read().Places;
        var have = (await db.Locations.Select(l => l.Name).ToListAsync()).ToHashSet();
        var pending = Tree.Where(n => !have.Contains(n.Name)).ToList();
        while (pending.Count > 0)                       // parents before children, so every foreign key is satisfied
        {
            var ready = pending.Where(n => n.Parent is null || have.Contains(n.Parent)).ToList();
            if (ready.Count == 0) throw new InvalidOperationException("the location tree has a missing parent or a cycle");
            db.Locations.AddRange(ready.Select(n => new Location
            {
                Name = n.Name, Parent = n.Parent, Kind = n.Kind,
                Latitude = coordinates.TryGetValue(n.Name, out var c) ? c.Latitude : null,
                Longitude = coordinates.TryGetValue(n.Name, out c) ? c.Longitude : null,
            }));
            await db.SaveChangesAsync();
            foreach (var n in ready) { have.Add(n.Name); pending.Remove(n); }
        }
    }
}
