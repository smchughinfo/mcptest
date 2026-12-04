using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Data;
using Platform.Domain;
using Platform.Rules;

namespace Platform.Services;

public interface IRecommendationService
{
    Task<RecommendationResult> GetAsync(CallerIdentity caller, RecommendationRequest request, PartnerRules rules, CancellationToken ct);
}

/// <summary>
/// Reads the catalog, drops every offer the partner bans (by what it contains, never by its label), then narrows by the caller's
/// preferences. Still a stub for the cap, the final safety check and ranking (later slices).
/// </summary>
public class StubRecommendationService(PlatformDb db, ILogger<StubRecommendationService> log) : IRecommendationService
{
    public async Task<RecommendationResult> GetAsync(CallerIdentity caller, RecommendationRequest request, PartnerRules rules, CancellationToken ct)
    {
        await EnsureProfileAsync(caller, ct);

        IQueryable<Offer> q = db.Offers.AsNoTracking().Include(o => o.Components).Include(o => o.Tags);
        if (request.Categories.Count > 0)
        {
            var wanted = request.Categories.Select(c => c.ToLowerInvariant()).ToList();   // a preference matches an offer's destination or category
            q = q.Where(o => wanted.Contains(o.Destination.ToLower()) || wanted.Contains(o.Category.ToLower()));
        }
        if (request.MaxPricePerPerson is { } max) q = q.Where(o => o.PricePerPerson <= max);
        var candidates = await q.ToListAsync(ct);

        // The partner's bans: an offer is out if anything it contains is banned. (In memory: fine at this catalog size; at scale this
        // becomes a join against the offer's component and tag rows.)
        var allowed = candidates.Where(o => !OfferExclusions.IsBanned(
            new OfferTerms(o.Components.Select(c => c.ComponentType).ToHashSet(), o.Tags.Select(t => t.Tag).ToHashSet()), rules.BannedTerms)).ToList();
        var result = allowed.OrderBy(o => o.PricePerPerson).ThenBy(o => o.Id)
            .Select(o => new Recommendation(o.Id, o.Name, o.Destination, o.Category, o.PricePerPerson, o.Nights)).ToList();

        // Logged: who (partner + a short hash of the member, never the raw token), how many shown and how many the partner's rules removed.
        log.LogInformation("get_recommendations partner={Partner} member={Member} results={Count} excluded={Excluded}", caller.PartnerId, MemberRef(caller), result.Count, candidates.Count - allowed.Count);
        return new RecommendationResult(caller.PartnerId, Stub: true, result);
    }

    /// <summary>A valid member we haven't seen before gets an empty profile the first time they call.</summary>
    private async Task EnsureProfileAsync(CallerIdentity c, CancellationToken ct)
    {
        if (await db.MemberProfiles.AnyAsync(m => m.Issuer == c.Issuer && m.Subject == c.Subject, ct)) return;
        db.MemberProfiles.Add(new MemberProfile { Issuer = c.Issuer, Subject = c.Subject, CreatedAt = DateTime.UtcNow });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { /* created concurrently by another request: fine */ }
    }

    private static string MemberRef(CallerIdentity c) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c.Issuer + "|" + c.Subject)))[..8].ToLowerInvariant();
}
