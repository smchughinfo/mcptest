using Microsoft.EntityFrameworkCore;
using Platform.Data;

namespace Platform.Startup;

/// <summary>
/// "/events/coverage": how far the loaded local-event data reaches, so a page can say so. Dates only, nothing else, and read-only. It changes by
/// itself each time the events job has run and the platform has loaded its files.
/// </summary>
public static class EventCoverageEndpoint
{
    public static void MapEventCoverage(this WebApplication app) => app.MapGet("/events/coverage", async (HttpContext c, PlatformDb db, CancellationToken ct) =>
    {
        c.Response.Headers.AccessControlAllowOrigin = "*";
        c.Response.Headers.CacheControl = "no-store";
        var runs = await db.EventRuns.AsNoTracking().ToListAsync(ct);
        if (runs.Count == 0) return Results.Json(new { from = (string?)null, to = (string?)null, refreshedAt = (DateTimeOffset?)null });
        return Results.Json(new
        {
            from = runs.Min(r => r.WeekStart).ToString("yyyy-MM-dd"),
            to = runs.Max(r => r.WeekEnd).ToString("yyyy-MM-dd"),
            refreshedAt = (DateTimeOffset?)runs.Max(r => r.RetrievedAt),
        });
    });
}
