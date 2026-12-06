using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Auth;
using Platform.Data;
using Platform.Domain;
using Platform.Intake.Partner;
using System.Text.RegularExpressions;

namespace Platform.Intake.Member;

/// <summary>
/// Looks up the calling member (by the token's subject, never by anything a caller can type) and turns their record into a MemberContext.
/// Two failure policies, deliberately different:
///   * the record belongs to ANOTHER PARTNER -> fail closed (this is the wrong-partner check, a safety signal);
///   * anything else that goes wrong (unknown member, service down or slow, garbled answer) -> null, meaning "generic order":
///     the member still gets rule-compliant recommendations, only unpersonalized. Personalization is never worth blocking a member over.
/// </summary>
public partial class MemberContextLoader(IMemberSource source, PlatformDb db, ILogger<MemberContextLoader> log, IOptions<MemberDataOptions> options)
{
    private const int MaxBookings = 5;

    public async Task<MemberContext?> LoadAsync(CallerIdentity caller, CancellationToken ct)
    {
        if (!IdPattern().IsMatch(caller.Subject)) return Generic(caller, "the subject is not a plain id, so it was not sent upstream");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.TimeoutMs);
        RawMember? raw;
        try { raw = await source.GetAsync(caller.Subject, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Generic(caller, $"timed out after {options.Value.TimeoutMs} ms"); }
        catch (MemberSourceUnavailableException e) { return Generic(caller, e.Message); }
        catch (MemberSourceMalformedException e) { return Generic(caller, e.Message); }

        if (raw is null) return Generic(caller, "unknown to the member service (treated as a new member)", warn: false);
        if (raw.MemberId != caller.Subject) return Generic(caller, "the answer is about a different member, so it was not used");
        if (string.IsNullOrWhiteSpace(raw.PartnerId)) return Generic(caller, "the answer carries no partner id, so it cannot be verified");

        // THE WRONG-PARTNER CHECK: the member's own record must belong to the partner the token's issuer maps to.
        if (raw.PartnerId != caller.PartnerId)
        {
            var detail = $"the token's issuer maps to '{caller.PartnerId}' but the member record belongs to '{raw.PartnerId}'";
            log.LogWarning("member REFUSED partner={Partner} detail={Detail}", caller.PartnerId, detail);
            throw new PartnerRulesException(PartnerRulesErrors.MemberPartnerMismatch,
                "This member could not be matched to the partner, so no recommendations can be returned.", detail);
        }

        var tier = await TranslateTierAsync(caller.PartnerId, raw.Tier, ct);
        var recent = (raw.Bookings ?? []).Where(b => !string.IsNullOrWhiteSpace(b.Destination) && !string.IsNullOrWhiteSpace(b.BookingType))
            .Take(MaxBookings).Select(b => new RecentBooking(b.Destination!.Trim().ToLowerInvariant(), b.BookingType!.Trim().ToLowerInvariant())).ToList();

        log.LogInformation("member context loaded partner={Partner} tier={Tier} recentBookings={Count}", caller.PartnerId, tier ?? "unknown", recent.Count);   // counts only: never the history itself
        return new MemberContext(tier, recent);
    }

    /// <summary>Best effort, unlike banned words: a tier we cannot translate only affects ordering, so it is ignored rather than refused.</summary>
    private async Task<string?> TranslateTierAsync(string partnerId, string? theirWord, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(theirWord)) return null;
        return await db.PartnerTermMaps.AsNoTracking().Where(m => m.PartnerId == partnerId && m.PartnerTerm == theirWord)
            .Join(db.Terms.Where(t => t.Kind == TermKinds.Tier), m => m.CanonicalTerm, t => t.Term, (m, t) => t.Term).FirstOrDefaultAsync(ct);
    }

    private MemberContext? Generic(CallerIdentity caller, string why, bool warn = true)
    {
        if (warn) log.LogWarning("member data not used partner={Partner} reason={Reason}", caller.PartnerId, why);
        else log.LogInformation("member data not used partner={Partner} reason={Reason}", caller.PartnerId, why);
        return null;
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")]
    private static partial Regex IdPattern();
}
