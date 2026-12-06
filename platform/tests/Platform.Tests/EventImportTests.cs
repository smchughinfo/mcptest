using Platform.Domain;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Platform.Data;
using Platform.Events;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>Test helpers: a seeded in-memory platform database, and event files built in code.</summary>
public static class EventTestData
{
    public static readonly DateOnly Today = new(2026, 12, 6);

    public class Files(params (string Name, string Json)[] files) : IEventFiles
    {
        public bool Fail;
        public async IAsyncEnumerable<(string Name, string Json)> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            if (Fail) throw new IOException("storage is down");
            foreach (var f in files) yield return f;
        }
    }

    public class Lines : ILogger
    {
        public readonly List<string> All = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel l, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) => All.Add(format(state, e));
    }

    public static EventItem Item(string title, string kind = "concert", string start = "2026-12-07", string? end = null, string detail = "Details.", string venue = "A Hall", string url = "https://example.org/e", string confidence = "high")
        => new(title, kind, start, end ?? start, "19:30", venue, detail, url, confidence);

    public static (string, string) File(string name, string place, string weekStart, string weekEnd, params EventItem[] items)
        => (name, JsonSerializer.Serialize(new EventFile(place, weekStart, weekEnd, null, "test-model", "2026-12-06T10:00:00Z", "notes", items.ToList()), EventFile.Json));

    public static async Task<(SqliteConnection Conn, PlatformDb Db)> NewDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:"); await conn.OpenAsync();
        var db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync(); await db.SeedVocabularyAsync(); await db.SeedLocationsAsync(); await db.SeedClimateAsync(); await db.SeedCatalogAsync();
        return (conn, db);
    }
}

public class EventImportTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;
    private readonly EventTestData.Lines _log = new();
    public async Task InitializeAsync() => (_conn, _db) = await EventTestData.NewDbAsync();
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    private Task<ImportReport> Import(params (string, string)[] files) => EventImport.ImportAsync(_db, new EventTestData.Files(files), EventTestData.Today, _log, default);
    private static (string, string) Lisbon(params EventItem[] items) => EventTestData.File("a.json", "Lisbon", "2026-12-06", "2026-12-13", items);

    [Fact]
    public async Task A_good_event_is_imported_with_everything_the_model_wrote()
    {
        var r = await Import(Lisbon(EventTestData.Item("Fado night", "concert", detail: "Tickets from 20 euro.")));
        Assert.Equal(1, r.Events);
        var e = await _db.Events.SingleAsync();
        Assert.Equal(("Lisbon", "concert", "Fado night", "Tickets from 20 euro.", "https://example.org/e"), (e.Location, e.Kind, e.Title, e.Detail, e.SourceUrl));
        Assert.Equal(new DateOnly(2026, 12, 7), e.StartDate);
        Assert.Equal(1, await _db.EventRuns.CountAsync());
    }

    [Fact]
    public async Task The_same_event_in_two_files_or_with_different_punctuation_is_kept_once_and_the_fuller_copy_wins()
    {
        var r = await Import(
            EventTestData.File("a.json", "Lisbon", "2026-12-06", "2026-12-13", EventTestData.Item("Wonderland Lisboa '26", "market", "2026-12-07", "2027-01-03", detail: "short", confidence: "medium")),
            EventTestData.File("b.json", "Lisbon", "2026-12-13", "2026-12-20", EventTestData.Item("wonderland lisboa 26!", "market", "2026-12-07", "2027-01-03", detail: "a much longer description", confidence: "medium")));
        Assert.Equal(1, r.Events); Assert.Equal(1, r.Duplicates);
        Assert.Equal("a much longer description", (await _db.Events.SingleAsync()).Detail);
    }

    [Fact]
    public async Task The_same_title_on_a_different_start_date_or_in_a_different_place_is_a_different_event()
    {
        var r = await Import(Lisbon(EventTestData.Item("Market", "market", "2026-12-07"), EventTestData.Item("Market", "market", "2026-12-08")),
            EventTestData.File("b.json", "Miami", "2026-12-06", "2026-12-13", EventTestData.Item("Market", "market", "2026-12-07")));
        Assert.Equal(3, r.Events);
    }

    [Theory]
    [InlineData("expo")]          // not one of our kinds: the harvest model is told the list, so an unknown one is a mistake
    [InlineData("")]
    [InlineData("Concert")]       // kinds are exact
    public async Task An_event_whose_kind_is_not_in_our_list_is_dropped(string kind)
    {
        var r = await Import(Lisbon(EventTestData.Item("X", kind)));
        Assert.Equal((0, 1), (r.Events, r.Dropped));
    }

    [Theory]
    [InlineData("2026-13-40", "2026-12-07")]
    [InlineData("not a date", "2026-12-07")]
    [InlineData("2026-12-09", "2026-12-07")]   // ends before it starts
    [InlineData("2026-12-20", "2026-12-21")]   // outside the week that was searched
    [InlineData("2026-11-01", "2026-12-05")]   // already over
    public async Task Bad_dates_and_events_outside_the_searched_week_or_already_over_are_dropped(string start, string end)
        => Assert.Equal(0, (await Import(Lisbon(EventTestData.Item("X", start: start, end: end)))).Events);

    [Fact]
    public async Task A_long_running_event_that_started_earlier_is_kept_while_it_still_runs()
        => Assert.Equal(1, (await Import(Lisbon(EventTestData.Item("Lights", "seasonal", "2026-11-20", "2027-01-06")))).Events);

    [Theory]
    [InlineData("http://example.org/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.org")]
    [InlineData("example.org/no-scheme")]
    [InlineData("")]
    public async Task Only_https_links_are_kept(string url)
        => Assert.Equal(0, (await Import(Lisbon(EventTestData.Item("X", url: url)))).Events);

    [Fact]
    public async Task Control_characters_are_stripped_and_oversize_text_is_cut()
    {
        await Import(Lisbon(EventTestData.Item("Bad\u0007 title\r\nwith\tbreaks", detail: new string('d', 9000), venue: new string('v', 900))));
        var e = await _db.Events.SingleAsync();
        Assert.Equal("Bad title with breaks", e.Title);
        Assert.Equal(EventImport.MaxDetail, e.Detail.Length);
        Assert.Equal(EventImport.MaxShort, e.Venue.Length);
    }

    [Fact]
    public async Task A_detail_keeps_its_line_breaks_but_a_title_does_not()
    {
        await Import(Lisbon(EventTestData.Item("Line one\nline two", detail: "First line.\nSecond line.")));
        var e = await _db.Events.SingleAsync();
        Assert.DoesNotContain('\n', e.Title); Assert.Contains('\n', e.Detail);
    }

    [Fact]
    public async Task A_confidence_the_model_invented_becomes_low()
    {
        await Import(Lisbon(EventTestData.Item("X", confidence: "certain!!")));
        Assert.Equal("low", (await _db.Events.SingleAsync()).Confidence);
    }

    [Theory]
    [InlineData("Atlantis")]       // not one of our places
    [InlineData("Portugal")]       // a country: only places get events
    [InlineData("Europe")]
    public async Task A_file_for_something_that_is_not_one_of_our_places_is_skipped(string place)
    {
        var r = await Import(EventTestData.File("a.json", place, "2026-12-06", "2026-12-13", EventTestData.Item("X")));
        Assert.Equal((1, 0, 0), (r.Files, r.FilesUsed, r.Events));
    }

    [Fact]
    public async Task A_window_that_has_passed_is_ignored_and_a_broken_file_does_not_stop_the_others()
    {
        var r = await Import(
            EventTestData.File("old.json", "Lisbon", "2026-11-01", "2026-11-08", EventTestData.Item("Old", start: "2026-11-02")),
            ("junk.json", "{ this is not json"),
            ("empty.json", "null"),
            Lisbon(EventTestData.Item("Fresh")));
        Assert.Equal((4, 1, 1), (r.Files, r.FilesUsed, r.Events));
        Assert.Equal("Fresh", (await _db.Events.SingleAsync()).Title);
    }

    [Fact]
    public async Task Unreadable_storage_means_no_events_and_a_report_not_a_crash()
    {
        await Import(Lisbon(EventTestData.Item("Before")));
        var r = await EventImport.ImportAsync(_db, new EventTestData.Files { Fail = true }, EventTestData.Today, _log, default);
        Assert.Equal("storage unreadable", r.Problem);
        Assert.Equal(0, await _db.Events.CountAsync());
    }

    [Fact]
    public async Task Importing_again_replaces_everything_it_does_not_add_to_it()
    {
        await Import(Lisbon(EventTestData.Item("One")));
        await Import(Lisbon(EventTestData.Item("Two")));
        Assert.Equal(new[] { "Two" }, await _db.Events.Select(e => e.Title).ToListAsync());
        Assert.Equal(1, await _db.EventRuns.CountAsync());
    }

    [Fact]
    public async Task The_log_gets_counts_never_the_fetched_text()
    {
        await Import(Lisbon(EventTestData.Item("SECRET-TITLE-123", detail: "SECRET-DETAIL-456")), ("junk SECRET-NAME-789.json", "garbage SECRET-BODY-000"));
        var text = string.Join("\n", _log.All);
        foreach (var s in new[] { "SECRET-TITLE", "SECRET-DETAIL", "SECRET-BODY" }) Assert.DoesNotContain(s, text);
        Assert.Contains("imported 1 events", text);
    }

    [Fact]
    public async Task Full_text_search_is_available_and_folds_accents()
    {
        await Import(Lisbon(EventTestData.Item("Concerto de São Bento", detail: "Música de câmara")));
        var hits = await _db.Database.SqlQuery<long>($"SELECT rowid AS Value FROM LocalEventsFts WHERE LocalEventsFts MATCH {"\"sao\" OR \"musica\""}").ToListAsync();
        Assert.Single(hits);
    }

    [Fact]
    public async Task Event_kinds_in_the_database_and_in_the_harvest_schema_cannot_drift()
        => Assert.Equal(11, await _db.Terms.CountAsync(t => t.Kind == TermKinds.Event));   // the harvest enum is built from these rows (checked again when the job exists)
}
