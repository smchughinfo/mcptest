using Platform.Data;

namespace Platform.Events;

public static class EventStartup
{
    /// <summary>Which files to read: a private Blob container (cloud), a folder (local), or none. None is fine: the tools then say no events are loaded.</summary>
    public static void AddEventFiles(this WebApplicationBuilder builder)
    {
        var blob = builder.Configuration["Events:BlobContainerUri"];
        var folder = builder.Configuration["Events:Folder"];
        builder.Services.AddSingleton<IEventFiles>(!string.IsNullOrWhiteSpace(blob) ? new BlobEventFiles(new Uri(blob))
            : !string.IsNullOrWhiteSpace(folder) ? new FolderEventFiles(folder) : new EmptyEventFiles());
    }

    /// <summary>Loads the events once, after the database is seeded, waiting at most 10 seconds for storage. Fails SOFT on purpose: whatever goes wrong here, recommendations and /ready are untouched (the tools then say no events are loaded).</summary>
    public static async Task ImportEventsAsync(this WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDb>();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await EventImport.ImportAsync(db, app.Services.GetRequiredService<IEventFiles>(), DateOnly.FromDateTime(DateTime.UtcNow), app.Logger, limit.Token);
        }
        catch (Exception e)
        {
            app.Logger.LogWarning("events: not loaded ({Error})", e.GetType().Name);
        }
    }
}
