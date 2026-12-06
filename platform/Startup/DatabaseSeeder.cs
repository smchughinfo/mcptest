using Platform.Data;

namespace Platform.Startup;

public static class DatabaseSeeder
{
    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDb>();
        db.Database.EnsureCreated();   // no migrations in the demo: the schema is created if missing
        await db.SeedVocabularyAsync();   // before the catalog: offers reference these words
        await db.SeedLocationsAsync();    // before the catalog: offers stop at these places
        await db.SeedClimateAsync();      // numbers for every place (needs the locations)
        await db.SeedCatalogAsync();
    }
}
