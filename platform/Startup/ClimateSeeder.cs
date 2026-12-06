using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

/// <summary>
/// Fills the monthly climate numbers from the committed file Startup/climate-normals.json (made once by tools/make_climate.py from ten years of
/// Open-Meteo archive data). The file is part of the build, so nothing here touches the network. Safe to run again: it only adds what is missing.
/// </summary>
public static class ClimateSeeder
{
    public record Coordinates(double Latitude, double Longitude);
    public record Row(string Place, int Month, double AvgHighC, double AvgLowC, double RainMm, int RainyDays);
    public record Normals(string Source, Dictionary<string, Coordinates> Places, List<Row> Months);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<Normals> Loaded = new(Load);

    /// <summary>The numbers file, read once (it is part of the build and never changes while the app runs).</summary>
    public static Normals Read() => Loaded.Value;

    private static Normals Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("climate-normals.json")
                           ?? throw new InvalidOperationException("climate-normals.json is missing from the build");
        return JsonSerializer.Deserialize<Normals>(stream, Options) ?? throw new InvalidOperationException("climate-normals.json is empty");
    }

    public static async Task SeedClimateAsync(this PlatformDb db)
    {
        var have = (await db.Climate.Select(c => new { c.Location, c.Month }).ToListAsync()).Select(c => (c.Location, c.Month)).ToHashSet();
        db.Climate.AddRange(Read().Months.Where(r => !have.Contains((r.Place, r.Month)))
            .Select(r => new LocationClimate { Location = r.Place, Month = r.Month, AvgHighC = r.AvgHighC, AvgLowC = r.AvgLowC, RainMm = r.RainMm, RainyDays = r.RainyDays }));
        await db.SaveChangesAsync();
    }
}
