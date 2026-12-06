using Microsoft.EntityFrameworkCore;
using PartnerConfig.Data;

namespace PartnerConfig.Startup;

public static class Seeder
{
    /// <summary>Creates the schema and seeds three example partners. (No migrations in the demo.)</summary>
    public static async Task SeedAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PartnerConfigDb>();
        db.Database.EnsureCreated();   // no migrations in the demo: the schema is created if missing
        if (await db.PartnerConfigs.AnyAsync()) return;

        var now = DateTime.UtcNow;
        PartnerExclusion Ex(string c) => new() { Category = c };
        db.PartnerConfigs.AddRange(
            // The partner behind the bank's tokens: shows 3 at most and never cruises.
            new PartnerConfigRow { PartnerId = "partner-demo-bank", MaxRecommendations = 3, Version = 1, UpdatedAt = now, Exclusions = [Ex("cruise")] },
            // The partner behind the test issuer (local copy only): no cap, no exclusions.
            new PartnerConfigRow { PartnerId = "partner-test", MaxRecommendations = null, Version = 1, UpdatedAt = now },
            // A third shape (no issuer yet): bigger cap, two exclusions, written in THEIR words (not ours): the platform
            // translates "cruises" and "all inclusive" into its own vocabulary using its partner translation rows.
            new PartnerConfigRow { PartnerId = "partner-club", MaxRecommendations = 5, Version = 1, UpdatedAt = now, Exclusions = [Ex("cruises"), Ex("all inclusive")] });
        await db.SaveChangesAsync();
    }
}
