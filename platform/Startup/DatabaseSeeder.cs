using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class DatabaseSeeder
{
    // Alice's id matches the bank's fixed id, so the demo data lines up with the bank's tokens.
    private const string AliceSubject = "11111111-1111-1111-1111-111111111111";

    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDb>();
        db.Database.EnsureCreated();   // no migrations in the demo: the schema is created if missing
        await db.SeedVocabularyAsync();   // before the catalog: offers reference these words
        await db.SeedLocationsAsync();    // before the catalog: offers stop at these places
        await db.SeedClimateAsync();      // numbers for every place (needs the locations)
        await db.SeedCatalogAsync();

        // Alice exists under every trusted issuer (the bank, and the test issuer where there is one), keyed by (issuer, subject).
        foreach (var issuer in app.Configuration.GetSection("Auth").Get<AuthOptions>()!.Issuers.Select(i => i.Issuer))
            if (!await db.MemberProfiles.AnyAsync(m => m.Issuer == issuer && m.Subject == AliceSubject))
                db.MemberProfiles.Add(new MemberProfile { Issuer = issuer, Subject = AliceSubject, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }
}
