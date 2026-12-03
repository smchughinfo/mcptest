using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Data;
using Platform.Domain;

namespace Platform.Services;

public interface IRecommendationService
{
    Task<RecommendationResult> GetAsync(CallerIdentity caller, RecommendationRequest request, CancellationToken ct);
}

/// <summary>STUB for the rules: reads the catalog from the database and narrows by the caller's preferences, but applies no partner rules yet.</summary>
public class StubRecommendationService(PlatformDb db, ILogger<StubRecommendationService> log) : IRecommendationService
{
    public async Task<RecommendationResult> GetAsync(CallerIdentity caller, RecommendationRequest request, CancellationToken ct)
    {
        await EnsureProfileAsync(caller, ct);

        IQueryable<Offer> q = db.Offers.AsNoTracking();
        if (request.Categories.Count > 0)
        {
            var wanted = request.Categories.Select(c => c.ToLowerInvariant()).ToList();   // a preference matches an offer's destination or category
            q = q.Where(o => wanted.Contains(o.Destination.ToLower()) || wanted.Contains(o.Category.ToLower()));
        }
        if (request.MaxPricePerPerson is { } max) q = q.Where(o => o.PricePerPerson <= max);
        var result = await q.OrderBy(o => o.PricePerPerson).ThenBy(o => o.Id)
            .Select(o => new Recommendation(o.Id, o.Name, o.Destination, o.Category, o.PricePerPerson, o.Nights)).ToListAsync(ct);

        // Logged: who (partner + a short hash of the member, never the raw token) and how many. No request detail, no history.
        log.LogInformation("get_recommendations partner={Partner} member={Member} results={Count}", caller.PartnerId, MemberRef(caller), result.Count);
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
