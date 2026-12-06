using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Data;
using Platform.Domain;
using Platform.Intake.Partner;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// Slice 1: partner-config intake. Their words in, OUR canonical rules out, or a fail-closed error.
/// These run against the real vocabulary and translation rows (the same seed the platform uses), in an in-memory SQLite.
/// </summary>
public class PartnerRulesLoaderTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private PlatformDb _db = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _db = new PlatformDb(new DbContextOptionsBuilder<PlatformDb>().UseSqlite(_conn).Options);
        await _db.Database.EnsureCreatedAsync();
        await _db.SeedVocabularyAsync();
    }
    public async Task DisposeAsync() { await _db.DisposeAsync(); await _conn.DisposeAsync(); }

    // A stand-in for the upstream service that answers with whatever the test says.
    private sealed class FakeSource(Func<string, CancellationToken, Task<RawPartnerConfig>> answer) : IPartnerConfigSource
    {
        public Task<RawPartnerConfig> GetAsync(string partnerId, CancellationToken ct) => answer(partnerId, ct);
    }
    private PartnerRulesLoader Loader(IPartnerConfigSource source, int timeoutMs = 3000) =>
        new(source, _db, NullLogger<PartnerRulesLoader>.Instance, Options.Create(new PartnerConfigOptions { TimeoutMs = timeoutMs }));
    private PartnerRulesLoader Loader(RawPartnerConfig raw) => Loader(new FakeSource((_, _) => Task.FromResult(raw)));
    private static RawPartnerConfig Raw(string partner, int? cap, params string[] words) => new(partner, cap, words.ToList(), 1, DateTime.UtcNow);

    // ---------- happy path: translation ----------
    [Fact]
    public async Task Club_words_become_our_canonical_terms()
    {
        var rules = await Loader(Raw("partner-club", 5, "cruises", "all inclusive")).LoadAsync("partner-club", default);
        Assert.Equal(5, rules.MaxRecommendations);
        Assert.Equal(new[] { new CanonicalTerm("all-inclusive", TermKinds.Tag), new CanonicalTerm("cruise", TermKinds.Component) }.OrderBy(t => t.Term),
                     rules.BannedTerms.OrderBy(t => t.Term));
    }

    [Fact]
    public async Task Bank_word_cruise_maps_to_cruise()
    {
        var rules = await Loader(Raw("partner-demo-bank", 3, "cruise")).LoadAsync("partner-demo-bank", default);
        Assert.Equal(3, rules.MaxRecommendations);
        Assert.Equal(new[] { new CanonicalTerm("cruise", TermKinds.Component) }, rules.BannedTerms);
    }

    [Fact]
    public async Task No_cap_and_no_bans_is_valid()
    {
        var rules = await Loader(Raw("partner-test", null)).LoadAsync("partner-test", default);
        Assert.Null(rules.MaxRecommendations);
        Assert.Empty(rules.BannedTerms);
    }

    [Fact]
    public async Task Repeated_words_and_different_words_for_the_same_term_collapse_to_one()
    {
        _db.PartnerTermMaps.Add(new PartnerTermMap { PartnerId = "partner-club", PartnerTerm = "sea voyage", CanonicalTerm = "cruise" });
        await _db.SaveChangesAsync();
        var rules = await Loader(Raw("partner-club", null, "cruises", "cruises", "sea voyage")).LoadAsync("partner-club", default);
        Assert.Single(rules.BannedTerms);
    }

    // ---------- fail closed: a word we cannot translate ----------
    [Fact]
    public async Task A_word_with_no_translation_fails_closed_and_the_word_stays_out_of_the_public_message()
    {
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(Raw("partner-club", 5, "cruises", "sea voyages")).LoadAsync("partner-club", default));
        Assert.Equal(PartnerRulesErrors.Unmapped, ex.Code);
        Assert.Contains("sea voyages", ex.Detail);        // for the on-call engineer's logs
        Assert.DoesNotContain("sea voyages", ex.Message); // not for the member or the model
    }

    [Fact]
    public async Task Translations_belong_to_one_partner_so_the_banks_config_cannot_use_the_clubs_word()
    {
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(Raw("partner-demo-bank", 3, "cruises")).LoadAsync("partner-demo-bank", default));
        Assert.Equal(PartnerRulesErrors.Unmapped, ex.Code);
    }

    [Fact]
    public async Task Matching_is_exact_so_a_different_case_is_unmapped_not_guessed()
    {
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(Raw("partner-club", 5, "Cruises")).LoadAsync("partner-club", default));
        Assert.Equal(PartnerRulesErrors.Unmapped, ex.Code);
    }

    [Fact]
    public async Task A_term_of_a_kind_the_rules_cannot_apply_is_refused_not_skipped()
    {
        var t = await _db.Terms.FindAsync("cruise"); t!.Kind = "mystery"; await _db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(Raw("partner-demo-bank", 3, "cruise")).LoadAsync("partner-demo-bank", default));
        Assert.Equal(PartnerRulesErrors.Invalid, ex.Code);
    }

    // ---------- fail closed: we cannot get the rules ----------
    [Fact]
    public async Task Upstream_down_fails_closed_as_unavailable()
    {
        var down = new FakeSource((_, _) => throw new PartnerConfigUnavailableException("connection refused"));
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(down).LoadAsync("partner-club", default));
        Assert.Equal(PartnerRulesErrors.Unavailable, ex.Code);
    }

    [Fact]
    public async Task Unknown_partner_upstream_fails_closed_as_unavailable()
    {
        var unknown = new FakeSource((_, _) => throw new PartnerConfigUnavailableException("404"));
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(unknown).LoadAsync("partner-nobody", default));
        Assert.Equal(PartnerRulesErrors.Unavailable, ex.Code);
    }

    [Fact]
    public async Task A_slow_upstream_times_out_and_fails_closed()
    {
        var slow = new FakeSource(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(10), ct); return Raw("partner-club", 5); });
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(slow, timeoutMs: 100).LoadAsync("partner-club", default));
        Assert.Equal(PartnerRulesErrors.Unavailable, ex.Code);
    }

    [Fact]
    public async Task A_caller_who_cancels_is_not_reported_as_an_upstream_failure()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var slow = new FakeSource(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(10), ct); return Raw("partner-club", 5); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Loader(slow).LoadAsync("partner-club", cts.Token));
    }

    // ---------- fail closed: we got something we cannot trust ----------
    [Fact]
    public async Task A_garbled_body_fails_closed_as_invalid()
    {
        var garbled = new FakeSource((_, _) => throw new PartnerConfigMalformedException("not json"));
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(garbled).LoadAsync("partner-club", default));
        Assert.Equal(PartnerRulesErrors.Invalid, ex.Code);
    }

    [Theory]
    [MemberData(nameof(BadConfigs))]
    public async Task Untrustworthy_config_fails_closed_as_invalid(string why, RawPartnerConfig raw)
    {
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() => Loader(raw).LoadAsync("partner-club", default));
        Assert.True(ex.Code == PartnerRulesErrors.Invalid, $"{why}: expected INVALID, got {ex.Code}");
    }

    public static TheoryData<string, RawPartnerConfig> BadConfigs() => new()
    {
        { "cap of zero is ambiguous",             new("partner-club", 0, ["cruises"], 1, null) },
        { "negative cap",                         new("partner-club", -3, ["cruises"], 1, null) },
        { "missing exclusion list",               new("partner-club", 5, null, 1, null) },
        { "blank banned word",                    new("partner-club", 5, ["  "], 1, null) },
        { "a null word in the list",              new("partner-club", 5, [null!], 1, null) },
        { "missing version",                      new("partner-club", 5, ["cruises"], null, null) },
        { "version zero",                         new("partner-club", 5, ["cruises"], 0, null) },
        { "missing partner id",                   new(null, 5, ["cruises"], 1, null) },
        { "WRONG PARTNER: answer is for another partner", new("partner-demo-bank", 3, ["cruise"], 1, null) },
        { "absurdly long list",                   new("partner-club", 5, Enumerable.Range(0, 101).Select(i => $"w{i}").ToList(), 1, null) },
        { "absurdly long word",                   new("partner-club", 5, [new string('x', 200)], 1, null) },
    };
}
