using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Events;

/// <summary>What an import did, in counts only (never the fetched text).</summary>
public record ImportReport(int Files, int FilesUsed, int Events, int Dropped, int Duplicates, string? Problem = null)
{
    public static ImportReport Nothing(string problem) => new(0, 0, 0, 0, 0, problem);
}

/// <summary>
/// Reads the job's files and fills LocalEvents (plus the full-text index) from scratch. The files are web text written by a model, so
/// NOTHING is trusted: the place must be one of ours, the kind one of our event kinds, dates must parse and fall inside the searched week,
/// links must be https, text is length-capped and stripped of control characters, and near-identical events are collapsed.
/// A bad event is dropped, a bad file is skipped; neither stops the rest. Failing to read storage at all leaves the tables empty
/// (the tools then say "no local events loaded"); it must never stop the platform from serving recommendations.
/// </summary>
public static class EventImport
{
    public const int MaxTitle = 200, MaxShort = 200, MaxDetail = 4000, MaxUrl = 500, MaxEventsPerFile = 300;

    public static async Task<ImportReport> ImportAsync(PlatformDb db, IEventFiles files, DateOnly today, ILogger log, CancellationToken ct)
    {
        await EnsureIndexAsync(db, ct);
        var places = (await db.Locations.Where(l => l.Kind == LocationKinds.Place).Select(l => l.Name).ToListAsync(ct)).ToDictionary(n => n, StringComparer.OrdinalIgnoreCase);
        var kinds = (await db.Terms.Where(t => t.Kind == TermKinds.Event).Select(t => t.Term).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var runs = new List<EventRun>();
        var kept = new Dictionary<string, LocalEvent>();
        int fileCount = 0, used = 0, dropped = 0, dupes = 0;
        try
        {
            await foreach (var (name, json) in files.ReadAllAsync(ct))
            {
                fileCount++;
                EventFile? file;
                try { file = JsonSerializer.Deserialize<EventFile>(json, EventFile.Json); }
                catch (JsonException) { log.LogWarning("events: a file could not be read ({File})", Safe(name)); continue; }
                if (file is null || !places.TryGetValue(Clean(file.Place, 100), out var place)
                    || !TryDate(file.WeekStart, out var weekStart) || !TryDate(file.WeekEnd, out var weekEnd) || weekEnd < weekStart
                    || !DateTimeOffset.TryParse(file.RetrievedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var retrieved))
                { log.LogWarning("events: a file has a bad header and was skipped ({File})", Safe(name)); continue; }
                if (weekEnd < today) continue;                                      // a window that has passed says nothing about the future

                var imported = 0;
                foreach (var item in (file.Events ?? []).Take(MaxEventsPerFile))
                {
                    var e = Validate(item, place, kinds, weekStart, weekEnd, today, retrieved);
                    if (e is null) { dropped++; continue; }
                    var key = place + "|" + Normalise(e.Title) + "|" + e.StartDate.ToString("yyyy-MM-dd");
                    if (kept.TryGetValue(key, out var have))
                    {
                        dupes++;
                        if (Better(e, have)) kept[key] = e;                          // same event seen twice: keep the fuller one
                        continue;
                    }
                    kept[key] = e; imported++;
                }
                runs.Add(new EventRun { Location = place, WeekStart = weekStart, WeekEnd = weekEnd, Focus = Clean(file.Focus, 200), RetrievedAt = retrieved, Imported = imported });
                used++;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("events: storage could not be read ({Error}); no local events loaded", e.GetType().Name);
            await ReplaceAsync(db, [], [], ct);
            return ImportReport.Nothing("storage unreadable");
        }

        await ReplaceAsync(db, kept.Values.ToList(), runs, ct);
        var report = new ImportReport(fileCount, used, kept.Count, dropped, dupes);
        log.LogInformation("events: imported {Events} events from {Used}/{Files} files (dropped {Dropped}, duplicates {Dupes})", report.Events, used, fileCount, dropped, dupes);
        return report;
    }

    internal static LocalEvent? Validate(EventItem item, string place, HashSet<string> kinds, DateOnly weekStart, DateOnly weekEnd, DateOnly today, DateTimeOffset retrieved)
    {
        var title = Clean(item.Title, MaxTitle);
        var kind = (item.Kind ?? "").Trim();
        if (title.Length == 0 || !kinds.Contains(kind)) return null;
        if (!TryDate(item.StartDate, out var start) || !TryDate(item.EndDate, out var end) || end < start) return null;
        if (end < weekStart || start > weekEnd) return null;                        // the pilot saw events from other weeks come back
        if (end < today) return null;
        if (!Uri.TryCreate((item.SourceUrl ?? "").Trim(), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.OriginalString.Length > MaxUrl) return null;
        var confidence = (item.Confidence ?? "").Trim().ToLowerInvariant() is "high" or "medium" or "low" ? item.Confidence!.Trim().ToLowerInvariant() : "low";
        return new LocalEvent
        {
            Location = place, Kind = kind, Title = title, StartDate = start, EndDate = end, Schedule = Clean(item.Schedule, MaxShort), Venue = Clean(item.Venue, MaxShort),
            Detail = Clean(item.Detail, MaxDetail), SourceUrl = url.AbsoluteUri, Confidence = confidence, RetrievedAt = retrieved,
        };
    }

    private static bool Better(LocalEvent a, LocalEvent b) => Rank(a.Confidence) != Rank(b.Confidence) ? Rank(a.Confidence) > Rank(b.Confidence) : a.Detail.Length > b.Detail.Length;
    private static int Rank(string c) => c switch { "high" => 2, "medium" => 1, _ => 0 };

    private static bool TryDate(string? s, out DateOnly d) => DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// <summary>Lower-case letters and digits only, so "Wonderland Lisboa '26!" and "wonderland lisboa 26" are the same event.</summary>
    internal static string Normalise(string title) => new(title.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Control characters (including newlines inside a short field) become spaces, runs of spaces collapse, and the text is cut to its cap. Long details keep their line breaks.</summary>
    internal static string Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max));
        var keepLines = max >= MaxDetail;
        foreach (var ch in text)
        {
            if (sb.Length >= max) break;
            if (ch == '\n' && keepLines) sb.Append('\n');
            else if (char.IsControl(ch) || ch is (char)0x200B or (char)0x2028 or (char)0x2029 or (char)0xFEFF) sb.Append(' ');
            else sb.Append(ch);
        }
        var s = sb.ToString();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Trim();
    }

    private static string Safe(string name) => new(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').Take(80).ToArray());

    private static async Task ReplaceAsync(PlatformDb db, List<LocalEvent> events, List<EventRun> runs, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM LocalEventsFts", ct);
        await db.Events.ExecuteDeleteAsync(ct);
        await db.EventRuns.ExecuteDeleteAsync(ct);
        db.Events.AddRange(events);
        db.EventRuns.AddRange(runs);
        await db.SaveChangesAsync(ct);
        foreach (var e in events)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO LocalEventsFts(rowid, title, venue, detail) VALUES ({e.Id}, {e.Title}, {e.Venue}, {e.Detail})", ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The full-text index. SQLite's FTS5 is built into Microsoft.Data.Sqlite; diacritics are folded so "sao paulo" finds "São Paulo".</summary>
    public static Task EnsureIndexAsync(PlatformDb db, CancellationToken ct) => db.Database.ExecuteSqlRawAsync(
        "CREATE VIRTUAL TABLE IF NOT EXISTS LocalEventsFts USING fts5(title, venue, detail, tokenize = 'unicode61 remove_diacritics 2')", ct);
}
