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

/// <summary>STUB: a fixed catalog narrowed by the caller's preferences. Partner rules (exclusions, cap) come later.</summary>
public class StubRecommendationService(PlatformDb db, ILogger<StubRecommendationService> log) : IRecommendationService
{
    private static readonly Recommendation[] Catalog =
    [
        new("cr-001", "Alaska Inside Passage", "Alaska", 1450, 7),
        new("cr-002", "Glacier Bay Explorer", "Alaska", 2100, 10),
        new("cr-003", "Eastern Caribbean Getaway", "Caribbean", 899, 7),
        new("cr-004", "Western Caribbean Sampler", "Caribbean", 749, 5),
        new("cr-005", "Mediterranean Highlights", "Mediterranean", 1899, 10),
        new("cr-006", "Norwegian Fjords", "Europe", 1650, 8),
    ];

    public async Task<RecommendationResult> GetAsync(CallerIdentity caller, RecommendationRequest request, CancellationToken ct)
    {
        await EnsureProfileAsync(caller, ct);

        IEnumerable<Recommendation> q = Catalog;
        if (request.Categories.Count > 0)
            q = q.Where(c => request.Categories.Contains(c.Category, StringComparer.OrdinalIgnoreCase));
        if (request.MaxPricePerPerson is { } max)
            q = q.Where(c => c.PricePerPerson <= max);
        var result = q.OrderBy(c => c.PricePerPerson).ToList();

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
