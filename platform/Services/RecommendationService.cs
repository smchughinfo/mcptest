using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Data;
using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Platform.Tracing;
using System.Security.Cryptography;
using System.Text;

namespace Platform.Services;

public interface IRecommendationService
{
    Task<RecommendationResult> GetAsync(CallerIdentity caller, ResolvedRequest request, PartnerRules rules, MemberContext? member, CancellationToken ct, RequestTrace? trace = null);
}

/// <summary>
/// Loads the catalog and hands it, with the partner's rules and what we know about the member, to the rules pipeline (Decisions/RecommendationPipeline.cs), which decides what the member may see.
/// This class only does the database work, the logging and the response; the decisions are not made here.
/// </summary>
public class RecommendationService(PlatformDb db, ILogger<RecommendationService> log) : IRecommendationService
{
    public async Task<RecommendationResult> GetAsync(CallerIdentity caller, ResolvedRequest request, PartnerRules rules, MemberContext? member, CancellationToken ct, RequestTrace? trace = null)
    {
        await EnsureProfileAsync(caller, ct);

        // At this catalog size we load everything and let the pipeline decide; at scale the cheap filters would move into the query.
        var catalog = await db.Offers.AsNoTracking().Include(o => o.Components).Include(o => o.Tags).Include(o => o.Locations).ToListAsync(ct);
        PipelineResult outcome;
        try { outcome = RecommendationPipeline.Run(catalog, request, rules, member); }
        catch (PartnerRulesException e) when (e.Code == PartnerRulesErrors.SafetyCheckFailed)
        {
            log.LogError("SAFETY CHECK FAILED partner={Partner} detail={Detail}", caller.PartnerId, e.Detail);   // a bug: page someone
            throw;
        }

        trace?.Decided(outcome.Trace);

        // Logged: who (partner + a short hash of the member, never the raw token), how many shown, how many the partner's bans removed, how many the cap cut.
        log.LogInformation("get_recommendations partner={Partner} member={Member} results={Count} banned={Banned} capped={Capped} personalized={Personalized}", caller.PartnerId, MemberRef(caller), outcome.Offers.Count, outcome.Banned, outcome.Capped, member is not null);
        return new RecommendationResult(caller.PartnerId, Personalized: member is not null,
            outcome.Offers.Select(o => new Recommendation(o.Id, o.Name, o.Destination, o.Category, o.PricePerPerson, o.Nights, o.Locations.Select(l => l.Location).OrderBy(x => x, StringComparer.Ordinal).ToList())).ToList());
    }

    /// <summary>A valid member we haven't seen before gets an empty profile the first time they call.</summary>
    private async Task EnsureProfileAsync(CallerIdentity c, CancellationToken ct)
    {
        if (await db.MemberProfiles.AnyAsync(m => m.Issuer == c.Issuer && m.Subject == c.Subject, ct)) return;
        db.MemberProfiles.Add(new MemberProfile { Issuer = c.Issuer, Subject = c.Subject, CreatedAt = DateTime.UtcNow });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { /* created concurrently by another request: fine */ }
    }

    public static string MemberRef(CallerIdentity c) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c.Issuer + "|" + c.Subject)))[..8].ToLowerInvariant();
}
