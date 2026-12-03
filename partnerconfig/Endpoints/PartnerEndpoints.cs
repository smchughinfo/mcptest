using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PartnerConfig.Data;

namespace PartnerConfig.Endpoints;

/// <summary>What a consumer sees: one partner's rules. There are no write endpoints: this service is read-only to everyone.</summary>
public record PartnerRules(string PartnerId, int? MaxRecommendations, IReadOnlyList<string> ExcludedCategories, int Version, DateTime UpdatedAt);

public static partial class PartnerEndpoints
{
    public static void MapPartnerEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/partners/{partnerId}", GetPartner);
    }

    private static async Task<IResult> GetPartner(string partnerId, PartnerConfigDb db, CancellationToken ct)
    {
        if (!PartnerIdPattern().IsMatch(partnerId)) return Results.BadRequest(new { error = "partnerId must be 1-40 lower-case letters, digits or '-'." });
        var row = await db.PartnerConfigs.AsNoTracking().Include(p => p.Exclusions).FirstOrDefaultAsync(p => p.PartnerId == partnerId, ct);
        if (row is null) return Results.NotFound(new { error = "unknown partner" });
        return Results.Ok(new PartnerRules(row.PartnerId, row.MaxRecommendations,
            row.Exclusions.Select(e => e.Category).OrderBy(c => c, StringComparer.Ordinal).ToList(), row.Version,
            DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc)));   // SQLite drops the time zone: say it's UTC so consumers (and staleness checks) can't misread it
    }

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex PartnerIdPattern();
}
