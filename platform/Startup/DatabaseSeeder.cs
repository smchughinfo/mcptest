using Microsoft.EntityFrameworkCore;
using Platform.Auth;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class DatabaseSeeder
{
    // Alice's id matches the bank's fixed id, so the demo data lines up once the bank issues the tokens.
    private const string AliceSubject = "11111111-1111-1111-1111-111111111111";

    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDb>();
        db.Database.EnsureCreated();   // demo shortcut: no migrations
        await db.SeedVocabularyAsync();   // before the catalog: offers reference these words
        await db.SeedLocationsAsync();    // before the catalog: offers stop at these places
        await db.SeedClimateAsync();      // numbers for every place (needs the locations)
        await db.SeedCatalogAsync();

        // Alice exists under every trusted issuer (dev and bank), keyed by (issuer, subject).
        foreach (var issuer in app.Configuration.GetSection("Auth").Get<AuthOptions>()!.Issuers.Select(i => i.Issuer))
            if (!await db.MemberProfiles.AnyAsync(m => m.Issuer == issuer && m.Subject == AliceSubject))
                db.MemberProfiles.Add(new MemberProfile { Issuer = issuer, Subject = AliceSubject, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }
}
