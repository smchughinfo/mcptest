using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Auth;
using Platform.Data;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Startup;
using Xunit;

namespace Platform.Tests;

/// <summary>
/// Member data intake. Two different failure policies, on purpose:
///  - a record that belongs to ANOTHER PARTNER fails closed (it is a safety signal);
///  - everything else that goes wrong only costs personalization, so the member still gets rule-compliant recommendations (generic order).
/// </summary>
public class MemberContextTests : IAsyncLifetime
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

    private sealed class FakeMembers(Func<string, CancellationToken, Task<RawMember?>> answer) : IMemberSource
    {
        public int Calls;
        public Task<RawMember?> GetAsync(string memberId, CancellationToken ct) { Calls++; return answer(memberId, ct); }
    }
    private MemberContextLoader Loader(IMemberSource source, int timeoutMs = 2000) =>
        new(source, _db, NullLogger<MemberContextLoader>.Instance, Options.Create(new MemberDataOptions { TimeoutMs = timeoutMs }));
    private static CallerIdentity Caller(string partner, string sub = "m-1") => new("https://issuer.test/", sub, partner);
    private static RawMember Member(string id, string partner, string? tier, params (string Dest, string Type)[] bookings) =>
        new(id, partner, tier, bookings.Select((b, i) => new RawBooking(b.Dest, new DateOnly(2026, 1, 1).AddDays(-30 * i), new DateOnly(2026, 1, 5).AddDays(-30 * i), b.Type)).ToList());

    // ---------- the happy path ----------
    [Fact]
    public async Task A_member_of_the_callers_partner_becomes_a_canonical_context()
    {
        var ctx = await Loader(new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-demo-bank", "Gold", ("Alaska", "Cruise"), ("Portugal", "city-break"))))).LoadAsync(Caller("partner-demo-bank"), default);
        Assert.NotNull(ctx);
        Assert.Equal("gold", ctx!.Tier);
        Assert.Equal([new RecentBooking("alaska", "cruise"), new RecentBooking("portugal", "city-break")], ctx.Recent);   // normalized: lower-case
    }

    [Fact]
    public async Task The_member_id_asked_for_is_the_subject_from_the_token_and_nothing_else()
    {
        string? asked = null;
        await Loader(new FakeMembers((id, _) => { asked = id; return Task.FromResult<RawMember?>(Member(id, "partner-test", "Platinum")); })).LoadAsync(Caller("partner-test", "dddddddd-1"), default);
        Assert.Equal("dddddddd-1", asked);
    }

    [Fact]
    public async Task A_partners_own_tier_word_is_translated_into_ours()
    {
        var ctx = await Loader(new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-club", "Elite")))).LoadAsync(Caller("partner-club"), default);
        Assert.Equal("gold", ctx!.Tier);   // the club's "Elite" means our gold
    }

    [Fact]
    public async Task Translation_is_per_partner_so_another_partners_word_is_not_understood()
    {
        var ctx = await Loader(new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-demo-bank", "Elite", ("Mexico", "resort"))))).LoadAsync(Caller("partner-demo-bank"), default);
        Assert.NotNull(ctx);
        Assert.Null(ctx!.Tier);               // unmapped tier: ignored (it only affects ordering) ...
        Assert.Single(ctx.Recent);            // ... but the history is still used
    }

    [Fact]
    public async Task At_most_five_bookings_are_ever_used()
    {
        var many = Enumerable.Range(0, 9).Select(i => ($"Place{i}", "resort")).ToArray();
        var ctx = await Loader(new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-test", "Gold", many)))).LoadAsync(Caller("partner-test"), default);
        Assert.Equal(5, ctx!.Recent.Count);
    }

    // ---------- fail CLOSED: the record belongs to someone else's partner ----------
    [Fact]
    public async Task A_member_record_from_another_partner_is_refused_and_the_message_says_nothing_about_either_partner()
    {
        var ex = await Assert.ThrowsAsync<PartnerRulesException>(() =>
            Loader(new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-demo-bank", "Gold")))).LoadAsync(Caller("partner-test"), default));
        Assert.Equal(PartnerRulesErrors.MemberPartnerMismatch, ex.Code);
        Assert.Contains("partner-test", ex.Detail);
        Assert.Contains("partner-demo-bank", ex.Detail);
        Assert.DoesNotContain("partner", ex.Message.Replace("the partner", ""));   // the public message names neither partner
    }

    // ---------- fail SOFT: personalization is lost, nothing else ----------
    [Fact]
    public async Task An_unknown_member_is_treated_as_new_and_gets_generic_recommendations()
        => Assert.Null(await Loader(new FakeMembers((_, _) => Task.FromResult<RawMember?>(null))).LoadAsync(Caller("partner-test"), default));

    [Fact]
    public async Task The_member_service_being_down_costs_only_personalization()
        => Assert.Null(await Loader(new FakeMembers((_, _) => throw new MemberSourceUnavailableException("refused"))).LoadAsync(Caller("partner-test"), default));

    [Fact]
    public async Task A_garbled_member_answer_is_not_used()
        => Assert.Null(await Loader(new FakeMembers((_, _) => throw new MemberSourceMalformedException("not json"))).LoadAsync(Caller("partner-test"), default));

    [Fact]
    public async Task A_slow_member_service_times_out_without_failing_the_request()
    {
        var slow = new FakeMembers(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(10), ct); return Member("m-1", "partner-test", "Gold"); });
        Assert.Null(await Loader(slow, timeoutMs: 100).LoadAsync(Caller("partner-test"), default));
    }

    [Fact]
    public async Task An_answer_about_a_different_member_is_not_used()
        => Assert.Null(await Loader(new FakeMembers((_, _) => Task.FromResult<RawMember?>(Member("someone-else", "partner-test", "Gold", ("Alaska", "cruise"))))).LoadAsync(Caller("partner-test", "m-1"), default));

    [Fact]
    public async Task A_subject_that_is_not_a_plain_id_is_never_sent_upstream()
    {
        var source = new FakeMembers((id, _) => Task.FromResult<RawMember?>(Member(id, "partner-test", "Gold")));
        Assert.Null(await Loader(source).LoadAsync(Caller("partner-test", "../../etc?x=1"), default));
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task A_caller_who_cancels_is_not_reported_as_a_member_service_problem()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var slow = new FakeMembers(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(10), ct); return Member("m-1", "partner-test", "Gold"); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Loader(slow).LoadAsync(Caller("partner-test"), cts.Token));
    }
}
