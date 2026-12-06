using System.Globalization;
using Platform.Events;

namespace Platform.Events.Harvest;

/// <summary>One search to run: a place, a window of days, and optionally a narrower focus ("conventions, trade shows and expos"). Nothing else ever goes into a prompt.</summary>
public record HarvestRun(string Place, string Region, DateOnly WeekStart, DateOnly WeekEnd, string? Focus)
{
    public string FileName => $"{Slug(Place)}__{WeekStart:yyyy-MM-dd}__{(Focus is null ? "broad" : Slug(Focus))}.json";
    public string Label => $"{Place} {WeekStart:MM-dd}..{WeekEnd:MM-dd} {(Focus is null ? "broad" : Slug(Focus))}";
    private static string Slug(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length <= 40 ? slug : slug[..40].TrimEnd('-');
    }
}

public record SearchOutcome(EventFile File, int InputTokens, int OutputTokens, int Searches, decimal CostUsd);

/// <summary>The search failed. A transient failure (rate limit, timeout, server error) is tried again; the cost of a call that was charged but unusable still counts.</summary>
public class SearchFailedException(string message, bool transient, decimal costUsd = 0) : Exception(message)
{
    public bool Transient { get; } = transient;
    public decimal CostUsd { get; } = costUsd;
}

/// <summary>Finds events for one place and window by web search. The real one asks OpenAI; tests use a fake so nothing touches the network.</summary>
public interface IEventSearcher
{
    Task<SearchOutcome> SearchAsync(HarvestRun run, CancellationToken ct);
}

public class HarvestOptions
{
    public string Model { get; set; } = "gpt-5.4-mini";
    public string Effort { get; set; } = "low";
    public string SearchContextSize { get; set; } = "medium";
    /// <summary>Caps the web searches inside one run; the searches are about half of what a run costs.</summary>
    public int MaxToolCalls { get; set; } = 12;
    public int MaxOutputTokens { get; set; } = 32000;
    public int WeeksAhead { get; set; } = 2;
    /// <summary>Extra searches, each a narrower focus; null means the broad pass. Configuration, never logic.</summary>
    public List<string?> Passes { get; set; } = [null];
    public int Parallelism { get; set; } = 8;
    public int Retries { get; set; } = 2;
    /// <summary>The job stops STARTING new runs when what it has spent plus what is in flight would pass this.</summary>
    public decimal MaxUsdPerRun { get; set; } = 4.00m;
    /// <summary>A cautious cost for one run (the pilot measured 0.09 to 0.23). The guard sets this much aside for every run in flight.</summary>
    public decimal EstimateUsdPerRun { get; set; } = 0.18m;
    /// <summary>What a run typically cost in the pilot; only used to tell the human what to expect.</summary>
    public decimal ExpectedUsdPerRun { get; set; } = 0.13m;
    /// <summary>The per-search charge. An assumption (list price), not read from a bill.</summary>
    public decimal SearchUsd { get; set; } = 0.01m;
    public string OutFolder { get; set; } = "events-out";
    public string BaseUrl { get; set; } = "https://api.openai.com/";
}

public record HarvestReport(int Planned, int Succeeded, int Failed, int SkippedForSpend, decimal SpentUsd, int EventsFound, bool GuardTripped);

/// <summary>
/// The weekly job: for every place and week and pass, ask the searcher, and write each answer to its own file. It stops starting new runs when the
/// spend limit would be passed, retries transient failures, skips a failed run (never fails the batch) and logs counts only, never what was fetched.
/// It never deletes anything; a later refresh overwrites files of the same name.
/// </summary>
public class HarvestJob(IEventSearcher searcher, HarvestOptions options, ILogger log)
{
    public static List<HarvestRun> Plan(IEnumerable<(string Place, string Region)> places, DateOnly today, HarvestOptions options)
    {
        var runs = new List<HarvestRun>();
        foreach (var (place, region) in places)
            for (var w = 0; w < options.WeeksAhead; w++)
                foreach (var focus in options.Passes)
                    runs.Add(new HarvestRun(place, region, today.AddDays(7 * w), today.AddDays(7 * w + 6), string.IsNullOrWhiteSpace(focus) ? null : focus.Trim()));
        return runs;
    }

    public async Task<HarvestReport> RunAsync(IReadOnlyList<HarvestRun> runs, string outFolder, Action<string>? progress, CancellationToken ct)
    {
        var gate = new object(); decimal spent = 0, reserved = 0; int ok = 0, failed = 0, skipped = 0, found = 0; var tripped = false;
        using var slots = new SemaphoreSlim(Math.Max(1, options.Parallelism));
        await Task.WhenAll(runs.Select(async run =>
        {
            await slots.WaitAsync(ct);
            try
            {
                lock (gate)
                {
                    if (spent + reserved + options.EstimateUsdPerRun > options.MaxUsdPerRun) { skipped++; tripped = true; return; }
                    reserved += options.EstimateUsdPerRun;
                }
                decimal cost = 0; SearchOutcome? outcome = null; string? why = null;
                for (var attempt = 0; attempt <= options.Retries && outcome is null; attempt++)
                {
                    try { outcome = await searcher.SearchAsync(run, ct); cost += outcome.CostUsd; }
                    catch (SearchFailedException e)
                    {
                        cost += e.CostUsd; why = e.Message;
                        if (!e.Transient) break;
                        await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)), ct);
                    }
                }
                lock (gate) { reserved -= options.EstimateUsdPerRun; spent += cost; }
                if (outcome is null)
                {
                    lock (gate) failed++;
                    log.LogWarning("harvest: {Run} failed and was skipped ({Why})", run.Label, why);
                    progress?.Invoke($"FAILED  {run.Label}  ({why})");
                    return;
                }
                await FolderEventFiles.WriteAsync(outFolder, run.FileName, outcome.File, ct);
                var n = outcome.File.Events?.Count ?? 0;
                lock (gate) { ok++; found += n; }
                log.LogInformation("harvest: {Run} events={Events} searches={Searches} usd={Usd}", run.Label, n, outcome.Searches, cost.ToString("0.000", CultureInfo.InvariantCulture));
                progress?.Invoke($"ok      {run.Label}  events={n} searches={outcome.Searches} ${cost:0.000}");
            }
            finally { slots.Release(); }
        }));
        if (tripped) log.LogWarning("harvest: spend guard stopped new runs at about {Usd} of {Max}", spent.ToString("0.00", CultureInfo.InvariantCulture), options.MaxUsdPerRun);
        return new HarvestReport(runs.Count, ok, failed, skipped, spent, found, tripped);
    }
}
