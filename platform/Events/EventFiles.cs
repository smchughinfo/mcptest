using System.Text.Json;
using Azure.Identity;
using Azure.Storage.Blobs;

namespace Platform.Events;

/// <summary>One raw event as the search model wrote it. Everything is untrusted text (and may be missing), so every field is nullable until the import has checked it.</summary>
public record EventItem(string? Title, string? Kind, string? StartDate, string? EndDate, string? Schedule, string? Venue, string? Detail, string? SourceUrl, string? Confidence);

/// <summary>What one search run leaves behind: one file per (place, week, focus). Overwritten by the next refresh, never merged.</summary>
public record EventFile(string? Place, string? WeekStart, string? WeekEnd, string? Focus, string? Model, string? RetrievedAt, string? CoverageNotes, List<EventItem>? Events)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

/// <summary>Where the job's files live: a private Blob container in the cloud, a folder when developing. The platform only ever READS them.</summary>
public interface IEventFiles
{
    IAsyncEnumerable<(string Name, string Json)> ReadAllAsync(CancellationToken ct);
}

public class EmptyEventFiles : IEventFiles
{
    public async IAsyncEnumerable<(string Name, string Json)> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) { await Task.CompletedTask; yield break; }
}

public class FolderEventFiles(string folder) : IEventFiles
{
    public async IAsyncEnumerable<(string Name, string Json)> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)) yield return (Path.GetFileName(file), await File.ReadAllTextAsync(file, ct));
    }

    /// <summary>Writes one run's file (used by the job; the platform itself never writes).</summary>
    public static async Task WriteAsync(string folder, string name, EventFile file, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, name), JsonSerializer.Serialize(file, EventFile.Json), ct);
    }
}

/// <summary>No keys: the app signs in to Azure as itself (managed identity) and is allowed to READ this one container only.</summary>
public class BlobEventFiles(Uri container) : IEventFiles
{
    private readonly BlobContainerClient _container = new(container, new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));

    public async IAsyncEnumerable<(string Name, string Json)> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var blob in _container.GetBlobsAsync(cancellationToken: ct))
            if (blob.Name.EndsWith(".json", StringComparison.Ordinal))
                yield return (blob.Name, (await _container.GetBlobClient(blob.Name).DownloadContentAsync(ct)).Value.Content.ToString());
    }
}
