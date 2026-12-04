using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class LocationSeeder
{
    /// <summary>(place, the place it sits inside). Top-level regions have no parent. Must run before the catalog: offers stop at these places.</summary>
    public static readonly (string Name, string? Parent)[] Tree =
    [
        ("Europe", null), ("Mediterranean", "Europe"), ("Greece", "Mediterranean"), ("Santorini", "Greece"), ("Mykonos", "Greece"), ("Italy", "Mediterranean"),
        ("Norway", "Europe"), ("Germany", "Europe"), ("Portugal", "Europe"), ("Lisbon", "Portugal"), ("Switzerland", "Europe"), ("Zermatt", "Switzerland"),
        ("Alaska", null), ("Juneau", "Alaska"), ("Ketchikan", "Alaska"), ("Glacier Bay", "Alaska"),
        ("Caribbean", null), ("Bahamas", "Caribbean"), ("Nassau", "Bahamas"), ("Jamaica", "Caribbean"),
        ("Mexico", null), ("Riviera Maya", "Mexico"), ("Cozumel", "Mexico"),
        ("USA", null), ("Florida", "USA"), ("Miami", "Florida"), ("Hawaii", "USA"), ("Maui", "Hawaii"),
        ("Asia", null), ("Japan", "Asia"),
    ];

    public static async Task SeedLocationsAsync(this PlatformDb db)
    {
        var have = (await db.Locations.Select(l => l.Name).ToListAsync()).ToHashSet();
        var pending = Tree.Where(n => !have.Contains(n.Name)).ToList();
        while (pending.Count > 0)                       // parents before children, so every foreign key is satisfied
        {
            var ready = pending.Where(n => n.Parent is null || have.Contains(n.Parent)).ToList();
            if (ready.Count == 0) throw new InvalidOperationException("the location tree has a missing parent or a cycle");
            db.Locations.AddRange(ready.Select(n => new Location { Name = n.Name, Parent = n.Parent }));
            await db.SaveChangesAsync();
            foreach (var n in ready) { have.Add(n.Name); pending.Remove(n); }
        }
    }
}
