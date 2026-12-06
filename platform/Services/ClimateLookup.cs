using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Intake.Request;
using Platform.Startup;

namespace Platform.Services;

public record ClimateRow(string Place, double AvgHighC, double AvgLowC, double RainMm, int RainyDays);
public record ClimateResult(int Month, string MonthName, string Source, string Note, int Matched, string? More, IReadOnlyList<ClimateRow> Places);

/// <summary>
/// Typical weather NUMBERS for a town in a month, or which towns fit numbers the model chooses. Numbers only: it never says "cold" or "warm",
/// because what 4 degrees means for this member is the model's call. Like the events lookup it describes places, not offers, so partner
/// rules and member data do not apply, and a mistake TEACHES.
/// </summary>
public class ClimateLookup(PlatformDb db)
{
    public const int Limit = 50;

    public async Task<ClimateResult> LookupAsync(int? month, IReadOnlyList<string> places, double? avgHighMinC, double? avgHighMaxC, double? maxRainMm, CancellationToken ct)
    {
        if (month is null or < 1 or > 12)
            throw new RequestValueException(LocalKnowledgeErrors.MonthRequired, "month is required: a whole number from 1 (January) to 12 (December). Weather depends on the time of year, so give the month the member would travel, not today's.");
        foreach (var (name, v) in new[] { ("avgHighMinC", avgHighMinC), ("avgHighMaxC", avgHighMaxC), ("maxRainMm", maxRainMm) })
            if (v is not null && (double.IsNaN(v.Value) || v < -100 || v > 10_000)) throw new RequestValueException(LocalKnowledgeErrors.InvalidNumber, $"{name} must be a number between -100 and 10000.");

        var rows = await db.Climate.AsNoTracking().Where(c => c.Month == month).ToListAsync(ct);
        var withNumbers = rows.Select(r => r.Location).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (places.Count > 0)
        {
            var scope = PlaceScope.Resolve(places, await PlaceScope.LoadIndexAsync(db, ct), withNumbers);
            rows = rows.Where(r => scope.Contains(r.Location)).ToList();
        }
        var fits = rows.Where(r => (avgHighMinC is null || r.AvgHighC >= avgHighMinC) && (avgHighMaxC is null || r.AvgHighC <= avgHighMaxC) && (maxRainMm is null || r.RainMm <= maxRainMm))
            .OrderBy(r => r.Location, StringComparer.Ordinal).ToList();
        var shown = fits.Take(Limit).Select(r => new ClimateRow(r.Location, r.AvgHighC, r.AvgLowC, r.RainMm, r.RainyDays)).ToList();
        var note = "Averages over ten years, in degrees Celsius and millimetres per month; any single year differs. Numbers only: you decide what they mean for this member. Only towns have numbers"
                   + (places.Count > 0 && fits.Count == 0 ? $"; none of the places asked about matched (towns with numbers: {PlaceScope.NameList(withNumbers)})." : ".");
        return new ClimateResult(month.Value, CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month.Value), ClimateSeeder.Read().Source, note, fits.Count,
            fits.Count > shown.Count ? $"{fits.Count - shown.Count} more matched. Narrow by place or number to see them." : null, shown);
    }
}
