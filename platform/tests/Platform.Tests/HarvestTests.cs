using Platform.Domain;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Platform.Events;
using Platform.Events.Harvest;
using Platform.Startup;
using Xunit;
using static Platform.Tests.EventTestData;

namespace Platform.Tests;

/// <summary>The weekly search job, with no network: a fake searcher for the batch logic and a fake HTTP handler for the OpenAI request.</summary>
public class HarvestTests : IDisposable
{
    private readonly string _out = Path.Combine(Path.GetTempPath(), "harvest-test-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_out)) Directory.Delete(_out, true); }

    private static readonly (string, string)[] TwoPlaces = [("Lisbon", "Portugal"), ("Zermatt", "Switzerland")];

    private class Fake(Func<HarvestRun, int, SearchOutcome> answer) : IEventSearcher
    {
        public readonly List<HarvestRun> Asked = [];
        private readonly Dictionary<string, int> _tries = [];
        public Task<SearchOutcome> SearchAsync(HarvestRun run, CancellationToken ct)
        {
            int n; lock (Asked) { Asked.Add(run); _tries[run.Label] = n = _tries.GetValueOrDefault(run.Label) + 1; }
            return Task.FromResult(answer(run, n));
        }
    }
    private static SearchOutcome Ok(HarvestRun r, decimal cost = 0.10m, int events = 2) => new(
        new EventFile(r.Place, r.WeekStart.ToString("yyyy-MM-dd"), r.WeekEnd.ToString("yyyy-MM-dd"), r.Focus, "fake", DateTimeOffset.UtcNow.ToString("o"), "n",
            Enumerable.Range(1, events).Select(i => Item($"{r.Place} event {i}", start: r.WeekStart.ToString("yyyy-MM-dd"))).ToList()), 100, 50, 3, cost);

    private HarvestJob Job(IEventSearcher s, HarvestOptions? o = null) => new(s, o ?? new HarvestOptions { Retries = 1 }, new Lines());

    [Fact]
    public void The_plan_is_every_place_times_every_week_times_every_pass_in_seven_day_windows()
    {
        var o = new HarvestOptions { WeeksAhead = 2, Passes = [null, "conventions and expos"] };
        var runs = HarvestJob.Plan(TwoPlaces, Today, o);
        Assert.Equal(8, runs.Count);
        var lisbon = runs.Where(r => r.Place == "Lisbon" && r.Focus is null).ToList();
        Assert.Equal([(Today, Today.AddDays(6)), (Today.AddDays(7), Today.AddDays(13))], lisbon.Select(r => (r.WeekStart, r.WeekEnd)));
        Assert.Equal(8, runs.Select(r => r.FileName).Distinct().Count());                    // every run has its own file, so a refresh overwrites the same names
        Assert.Contains("lisbon__2026-12-06__conventions-and-expos.json", runs.Select(r => r.FileName));
    }

    [Fact]
    public void A_blank_pass_is_the_broad_pass()
        => Assert.All(HarvestJob.Plan(TwoPlaces, Today, new HarvestOptions { Passes = ["  ", ""] }), r => Assert.Null(r.Focus));

    [Fact]
    public async Task Every_run_is_written_to_its_own_file_and_the_files_import_cleanly()
    {
        var fake = new Fake((r, _) => Ok(r));
        var report = await Job(fake).RunAsync(HarvestJob.Plan(TwoPlaces, Today, new HarvestOptions { WeeksAhead = 2 }), _out, null, default);
        Assert.Equal((4, 4, 0, 0, 8), (report.Planned, report.Succeeded, report.Failed, report.SkippedForSpend, report.EventsFound));
        Assert.Equal(0.40m, report.SpentUsd);
        Assert.Equal(4, Directory.GetFiles(_out, "*.json").Length);

        var (conn, db) = await NewDbAsync();
        using (conn) await using (db)
        {
            var import = await EventImport.ImportAsync(db, new FolderEventFiles(_out), Today, new Lines(), default);
            Assert.Equal(4, import.FilesUsed);
            Assert.True(import.Events >= 4);
        }
    }

    [Fact]
    public async Task The_spend_guard_stops_starting_runs_when_the_limit_would_be_passed()
    {
        var o = new HarvestOptions { MaxUsdPerRun = 0.50m, EstimateUsdPerRun = 0.18m, Parallelism = 1 };
        var fake = new Fake((r, _) => Ok(r, 0.18m));
        var report = await Job(fake, o).RunAsync(HarvestJob.Plan(TwoPlaces, Today, new HarvestOptions { WeeksAhead = 3 }), _out, null, default);
        Assert.Equal(2, report.Succeeded);                                                 // 0.18 + 0.18 = 0.36; a third would reserve past 0.50
        Assert.Equal(4, report.SkippedForSpend); Assert.True(report.GuardTripped);
        Assert.Equal(2, fake.Asked.Count);
        Assert.True(report.SpentUsd <= 0.50m);
    }

    [Fact]
    public async Task Runs_in_flight_count_against_the_limit_too_so_parallel_runs_cannot_overshoot()
    {
        var o = new HarvestOptions { MaxUsdPerRun = 0.40m, EstimateUsdPerRun = 0.18m, Parallelism = 8 };
        var fake = new Fake((r, _) => Ok(r, 0.18m));
        var report = await Job(fake, o).RunAsync(HarvestJob.Plan(TwoPlaces, Today, new HarvestOptions { WeeksAhead = 3 }), _out, null, default);
        Assert.True(report.Succeeded <= 2); Assert.True(report.SpentUsd <= 0.40m);
    }

    [Fact]
    public async Task A_failed_run_is_skipped_and_the_rest_still_run_and_a_charged_failure_still_counts()
    {
        var fake = new Fake((r, _) => r.Place == "Zermatt" ? throw new SearchFailedException("the answer was incomplete", transient: false, costUsd: 0.07m) : Ok(r));
        var report = await Job(fake).RunAsync(HarvestJob.Plan(TwoPlaces, Today, new HarvestOptions { WeeksAhead = 1 }), _out, null, default);
        Assert.Equal((1, 1), (report.Succeeded, report.Failed));
        Assert.Equal(0.17m, report.SpentUsd);
        Assert.Equal(["lisbon__2026-12-06__broad.json"], Directory.GetFiles(_out).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_transient_failure_is_retried_and_a_permanent_one_is_not()
    {
        var flaky = new Fake((r, n) => n < 2 ? throw new SearchFailedException("rate limited", transient: true) : Ok(r));
        var report = await Job(flaky, new HarvestOptions { Retries = 2 }).RunAsync(HarvestJob.Plan([("Lisbon", "Portugal")], Today, new HarvestOptions { WeeksAhead = 1 }), _out, null, default);
        Assert.Equal((1, 0), (report.Succeeded, report.Failed)); Assert.Equal(2, flaky.Asked.Count);

        var broken = new Fake((r, n) => throw new SearchFailedException("bad request", transient: false));
        var again = await Job(broken, new HarvestOptions { Retries = 2 }).RunAsync(HarvestJob.Plan([("Lisbon", "Portugal")], Today, new HarvestOptions { WeeksAhead = 1 }), _out, null, default);
        Assert.Equal((0, 1), (again.Succeeded, again.Failed)); Assert.Single(broken.Asked);

        var hopeless = new Fake((r, n) => throw new SearchFailedException("down", transient: true));
        await Job(hopeless, new HarvestOptions { Retries = 2 }).RunAsync(HarvestJob.Plan([("Lisbon", "Portugal")], Today, new HarvestOptions { WeeksAhead = 1 }), _out, null, default);
        Assert.Equal(3, hopeless.Asked.Count);                                             // the first try and two retries, then it gives up
    }

    [Fact]
    public async Task The_log_gets_counts_never_what_was_fetched()
    {
        var log = new Lines();
        var fake = new Fake((r, _) => new SearchOutcome(new EventFile(r.Place, "2026-12-06", "2026-12-12", null, "fake", "2026-12-06T10:00:00Z", "SECRET-NOTES", [Item("SECRET-TITLE")]), 1, 1, 1, 0.1m));
        await new HarvestJob(fake, new HarvestOptions(), log).RunAsync(HarvestJob.Plan([("Lisbon", "Portugal")], Today, new HarvestOptions { WeeksAhead = 1 }), _out, null, default);
        Assert.DoesNotContain("SECRET", string.Join("\n", log.All)); Assert.Contains("events=1", string.Join("\n", log.All));
    }

    // ---- the OpenAI request and answer ----------------------------------------------------------------------------------------------------

    private class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public readonly List<(HttpRequestMessage Request, string Body)> Seen = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body)); return respond(request, body);
        }
    }

    private static string Answer(string status = "completed", int searches = 4, string? text = null, int input = 30000, int output = 6000, int cached = 0)
    {
        var message = new JsonObject { ["type"] = "message", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = text ?? JsonSerializer.Serialize(new { coverageNotes = "ok", events = new[] { Item("From the model") } }, EventFile.Json) }) };
        var items = new JsonArray(Enumerable.Range(0, searches).Select(_ => (JsonNode)new JsonObject { ["type"] = "web_search_call" }).Append(message).ToArray());
        return new JsonObject { ["status"] = status, ["output"] = items, ["usage"] = new JsonObject { ["input_tokens"] = input, ["output_tokens"] = output, ["input_tokens_details"] = new JsonObject { ["cached_tokens"] = cached } } }.ToJsonString();
    }
    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static readonly HarvestRun Run = new("Lisbon", "Portugal", Today, Today.AddDays(6), null);

    [Fact]
    public async Task The_prompt_holds_only_a_place_its_region_two_dates_and_the_focus()
    {
        Assert.Equal("See if you can find all the interesting things to do in Lisbon, Portugal between 2026-12-06 and 2026-12-12. Include concerts, conventions, attractions, markets, festivals, sports, theatre and anything else a visitor might plan a trip around. Don't miss even one. Say plainly if a listing looks stale or unconfirmed. Write each detail as neutral facts about the event, with no advice and no second person. Be thorough about detail. When a listing is thin (a calendar line with only a name and a time), open the event's own page or search its name to learn what it actually is, and report it: what happens, who it is for, who performs, speaks or plays, what is on offer, prices, ticket and booking information, times, and any caveat. Whenever a page names performers, artists, bands, speakers, exhibitors, teams or genres, put those names in the detail; never write just \"live music\" or \"conference\" when the page says more. Return the result in the required JSON format; keep every detail you find.",
            OpenAiEventSearcher.BuildPrompt(Run));
        Assert.Contains("Include ONLY conventions and expos.", OpenAiEventSearcher.BuildPrompt(Run with { Focus = "conventions and expos" }));
        var handler = new Handler((_, _) => Json(Answer()));
        await new OpenAiEventSearcher(new HttpClient(handler), new HarvestOptions()).SearchAsync(Run, default);
        var body = JsonNode.Parse(handler.Seen.Single().Body)!;
        Assert.Equal(OpenAiEventSearcher.BuildPrompt(Run), body["input"]!.GetValue<string>());
        foreach (var word in new[] { "member", "alice", "bob", "token", "partner", "bank", "@" }) Assert.DoesNotContain(word, body["input"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_request_asks_for_web_search_a_search_limit_and_a_strict_format_whose_kinds_are_ours()
    {
        var handler = new Handler((_, _) => Json(Answer()));
        var options = new HarvestOptions { MaxToolCalls = 6, Effort = "low" };
        await new OpenAiEventSearcher(new HttpClient(handler), options).SearchAsync(Run, default);
        var (request, text) = handler.Seen.Single(); var body = JsonNode.Parse(text)!;
        Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri!.ToString());
        Assert.Equal(("gpt-5.4-mini", 6, "low", false), (body["model"]!.GetValue<string>(), body["max_tool_calls"]!.GetValue<int>(), body["reasoning"]!["effort"]!.GetValue<string>(), body["store"]!.GetValue<bool>()));
        Assert.Equal("web_search", body["tools"]![0]!["type"]!.GetValue<string>());
        var format = body["text"]!["format"]!;
        Assert.True(format["strict"]!.GetValue<bool>());
        var kinds = format["schema"]!["properties"]!["events"]!["items"]!["properties"]!["kind"]!["enum"]!.AsArray().Select(k => k!.GetValue<string>()).ToList();
        var (conn, db) = await NewDbAsync();
        using (conn) await using (db) Assert.Equal((await db.Terms.Where(t => t.Kind == TermKinds.Event).Select(t => t.Term).ToListAsync()).Order(), kinds.Order());   // cannot drift from the tool's kinds
    }

    [Fact]
    public async Task The_answer_becomes_a_file_with_our_place_and_dates_and_a_cost_from_tokens_and_searches()
    {
        var handler = new Handler((_, _) => Json(Answer(searches: 4, input: 30000, output: 6000, cached: 10000)));
        var outcome = await new OpenAiEventSearcher(new HttpClient(handler), new HarvestOptions()).SearchAsync(Run, default);
        Assert.Equal(("Lisbon", "2026-12-06", "2026-12-12", "gpt-5.4-mini"), (outcome.File.Place, outcome.File.WeekStart, outcome.File.WeekEnd, outcome.File.Model));   // never the model's claim of place or dates
        Assert.Equal("From the model", outcome.File.Events![0].Title);
        // 20000 uncached in at 0.75, 10000 cached at 0.075, 6000 out at 4.50, 4 searches at 0.01 = 0.015 + 0.00075 + 0.027 + 0.04
        Assert.Equal(0.08275m, outcome.CostUsd); Assert.Equal(4, outcome.Searches);
    }

    [Theory]
    [InlineData(429, true)] [InlineData(500, true)] [InlineData(503, true)] [InlineData(400, false)] [InlineData(401, false)]
    public async Task HTTP_errors_are_transient_only_when_trying_again_can_help(int status, bool transient)
    {
        var handler = new Handler((_, _) => Json("{\"error\":{\"message\":\"SECRET-ECHO of the request\"}}", (HttpStatusCode)status));
        var e = await Assert.ThrowsAsync<SearchFailedException>(() => new OpenAiEventSearcher(new HttpClient(handler), new HarvestOptions()).SearchAsync(Run, default));
        Assert.Equal(transient, e.Transient); Assert.DoesNotContain("SECRET", e.Message);
    }

    [Fact]
    public async Task An_incomplete_or_garbled_answer_fails_but_its_cost_is_still_counted()
    {
        foreach (var body in new[] { Answer(status: "incomplete"), Answer(text: "not json at all {"), Answer(text: "null") })
        {
            var handler = new Handler((_, _) => Json(body));
            var e = await Assert.ThrowsAsync<SearchFailedException>(() => new OpenAiEventSearcher(new HttpClient(handler), new HarvestOptions()).SearchAsync(Run, default));
            Assert.False(e.Transient); Assert.True(e.CostUsd > 0);
        }
    }

    [Fact]
    public async Task A_model_whose_price_is_not_known_is_refused_before_anything_is_sent()
    {
        var handler = new Handler((_, _) => Json(Answer()));
        await Assert.ThrowsAsync<SearchFailedException>(() => new OpenAiEventSearcher(new HttpClient(handler), new HarvestOptions { Model = "mystery-model" }).SearchAsync(Run, default));
        Assert.Empty(handler.Seen);
    }

    // ---- the command line -----------------------------------------------------------------------------------------------------------

    private static async Task<(int Code, string Text)> Cli(params string[] args) { var w = new StringWriter(); var code = await HarvestCli.RunAsync(args, w, null, Today); return (code, w.ToString()); }

    [Fact]
    public async Task A_dry_run_prints_the_plan_and_cost_and_calls_nothing()
    {
        var (code, text) = await Cli("--dry-run");
        Assert.Equal(0, code);
        Assert.Contains("34 runs: 17 places x 2 weeks x 1 passes (broad)", text); Assert.Contains("expected cost about $4.42", text); Assert.Contains("worst case about $6.12", text); Assert.Contains("past $4.00", text); Assert.Contains("dry run", text);
        var (_, focused) = await Cli("--dry-run", "--places", "lisbon, Zermatt", "--weeks", "1", "--focus", "conventions and expos", "--focus", "sports");
        Assert.Contains("4 runs: 2 places x 1 weeks x 2 passes (conventions and expos; sports)", focused);
        var (_, both) = await Cli("--dry-run", "--places", "Lisbon", "--weeks", "1", "--focus", "sports", "--broad");
        Assert.Contains("2 passes (broad; sports)", both);
    }

    [Fact]
    public async Task Skip_existing_does_not_repeat_a_run_that_already_has_its_file()
    {
        var runs = HarvestJob.Plan([("Lisbon", "Portugal")], Today, new HarvestOptions { WeeksAhead = 2 });
        Directory.CreateDirectory(_out); System.IO.File.WriteAllText(Path.Combine(_out, runs[0].FileName), "{}");
        var w = new StringWriter();
        var code = await HarvestCli.RunAsync(["--dry-run", "--places", "Lisbon", "--skip-existing", "--out", _out], w, null, Today);
        Assert.Equal(0, code); Assert.Contains("1 runs already have a file", w.ToString()); Assert.Contains("1 runs: 1 places", w.ToString());
    }

    [Theory]
    [InlineData("--places", "Atlantis")] [InlineData("--weeks", "0")] [InlineData("--weeks", "x")] [InlineData("--nope")] [InlineData("--focus")]
    public async Task A_bad_option_is_explained_and_nothing_runs(params string[] args)
    {
        var (code, text) = await Cli(args.Prepend("--dry-run").ToArray());
        Assert.Equal(2, code); Assert.StartsWith("refresh-events:", text); Assert.DoesNotContain("runs:", text);
    }

    [Fact]
    public void The_towns_the_job_searches_are_exactly_the_towns_that_have_climate_numbers()
        => Assert.Equal(ClimateSeeder.Read().Places.Keys.Order(), LocationSeeder.Tree.Where(n => n.Kind == LocationKinds.Place).Select(n => n.Name).Order());
}
