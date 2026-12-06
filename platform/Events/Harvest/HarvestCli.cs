using System.Globalization;
using System.Net.Http.Headers;
using Platform.Domain;
using Platform.Startup;

namespace Platform.Events.Harvest;

/// <summary>
/// `dotnet Platform.dll refresh-events [options]`: the weekly job. In production this exact command would run as a scheduled container job;
/// in the demo it is run by hand (tools/refresh_events.sh) so nothing bills while the project sits idle. It needs no database: the places
/// come from the location tree in code. Settings come from appsettings.json, then environment variables (Events__MaxUsdPerRun, ...), then the options below.
///   --places Lisbon,Zermatt   only these towns (default: every town)        --weeks 2     how many weeks ahead, from today
///   --focus "conventions"     a narrower search (repeat for several; replaces the broad pass unless --broad is also given)
///   --out folder              where the files go                            --max-usd 4   stop starting runs past this
///   --model / --effort        search model settings                         --dry-run     print the plan and the estimated cost, call nothing
///   --skip-existing           do not repeat a run whose file is already in the output folder (resume after the spend limit stopped a run)
/// The OpenAI key is read from the OPENAI_API_KEY environment variable and is never printed or stored.
/// </summary>
public static class HarvestCli
{
    public static async Task<int> RunAsync(string[] args, TextWriter output, HttpMessageHandler? handler = null, DateOnly? today = null)
    {
        var config = new ConfigurationBuilder().AddJsonFile("appsettings.json", optional: true).AddEnvironmentVariables().Build();
        var options = config.GetSection("Events:Harvest").Get<HarvestOptions>() ?? new HarvestOptions();
        List<string> places = [], focuses = []; var dryRun = false; var broad = false; var skipExisting = false;
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--places": places.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                    case "--weeks": options.WeeksAhead = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--focus": focuses.Add(Next()); break;
                    case "--broad": broad = true; break;
                    case "--out": options.OutFolder = Next(); break;
                    case "--max-usd": options.MaxUsdPerRun = decimal.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--model": options.Model = Next(); break;
                    case "--effort": options.Effort = Next(); break;
                    case "--skip-existing": skipExisting = true; break;
                    case "--dry-run": dryRun = true; break;
                    default: throw new ArgumentException($"unknown option {args[i]}");
                }
            }
            if (options.WeeksAhead is < 1 or > 13) throw new ArgumentException("--weeks must be 1 to 13");
            if (focuses.Count > 0) options.Passes = (broad ? new List<string?> { null } : []).Concat(focuses.Select(f => (string?)f)).ToList();
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
        {
            await output.WriteLineAsync("refresh-events: " + e.Message);
            return 2;
        }

        // every town, with the place it sits in (this is all the prompt ever says about it)
        var all = LocationSeeder.Tree.Where(n => n.Kind == LocationKinds.Place).Select(n => (n.Name, Region: n.Parent ?? "")).ToList();
        var chosen = places.Count == 0 ? all : places.Select(p => all.FirstOrDefault(a => string.Equals(a.Name, p, StringComparison.OrdinalIgnoreCase))).ToList();
        if (chosen.Any(c => c.Name is null))
        {
            await output.WriteLineAsync($"refresh-events: unknown place '{places[chosen.FindIndex(c => c.Name is null)]}'. Towns: {string.Join(", ", all.Select(a => a.Name).Order())}");
            return 2;
        }

        var day = today ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var runs = HarvestJob.Plan(chosen, day, options);
        if (skipExisting)   // resume: a run whose file is already in the output folder (same place, same window, same pass) is not paid for again
        {
            var have = runs.Where(r => File.Exists(Path.Combine(options.OutFolder, r.FileName))).ToList();
            runs = runs.Except(have).ToList();
            if (have.Count > 0) await output.WriteLineAsync($"{have.Count} runs already have a file and are skipped (--skip-existing)");
        }
        await output.WriteLineAsync($"{runs.Count} runs: {chosen.Count} places x {options.WeeksAhead} weeks x {options.Passes.Count} passes ({string.Join("; ", options.Passes.Select(p => p ?? "broad"))}), model {options.Model}, from {day:yyyy-MM-dd}");
        await output.WriteLineAsync($"expected cost about ${runs.Count * options.ExpectedUsdPerRun:0.00} (the pilot averaged ${options.ExpectedUsdPerRun:0.00} a run; worst case about ${runs.Count * options.EstimateUsdPerRun:0.00}); the job stops starting runs past ${options.MaxUsdPerRun:0.00}; output folder {options.OutFolder}");
        if (dryRun) { await output.WriteLineAsync("dry run: nothing was searched."); return 0; }

        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) { await output.WriteLineAsync("refresh-events: set OPENAI_API_KEY (tools/refresh_events.sh does this)."); return 2; }
        using var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(10);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var loggers = LoggerFactory.Create(b => b.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; }).SetMinimumLevel(LogLevel.Warning));
        var report = await new HarvestJob(new OpenAiEventSearcher(http, options), options, loggers.CreateLogger("harvest"))
            .RunAsync(runs, options.OutFolder, line => output.WriteLine(line), CancellationToken.None);

        await output.WriteLineAsync($"done: {report.Succeeded} ok, {report.Failed} failed, {report.SkippedForSpend} skipped by the spend limit; {report.EventsFound} events found; spent about ${report.SpentUsd:0.00}");
        if (report.GuardTripped) await output.WriteLineAsync("the spend limit stopped some runs; raise --max-usd (and mind the cost) to finish them.");
        return report.Failed == 0 && report.SkippedForSpend == 0 ? 0 : 1;
    }
}
