using System.Collections.Concurrent;
using System.Text.Json;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;

namespace Portal.Cases;

/// <summary>Where case documents live: a private Blob container in the cloud, a folder for local development.</summary>
public interface ICaseFiles
{
    IAsyncEnumerable<string> ReadAllAsync(CancellationToken ct);
    Task WriteAsync(string id, string json, CancellationToken ct);
}

public class FolderCaseFiles(string folder) : ICaseFiles
{
    public async IAsyncEnumerable<string> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.GetFiles(folder, "*.json")) yield return await File.ReadAllTextAsync(file, ct);
    }

    public async Task WriteAsync(string id, string json, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, id + ".json"), json, ct);
    }
}

/// <summary>No keys: the app signs in to Azure as itself (managed identity), and is allowed into this one container only.</summary>
public class BlobCaseFiles(Uri container) : ICaseFiles
{
    private readonly BlobContainerClient _container = new(container, new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));

    public async IAsyncEnumerable<string> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var blob in _container.GetBlobsAsync(cancellationToken: ct))
            yield return (await _container.GetBlobClient(blob.Name).DownloadContentAsync(ct)).Value.Content.ToString();
    }

    public Task WriteAsync(string id, string json, CancellationToken ct) =>
        _container.GetBlobClient(id + ".json").UploadAsync(BinaryData.FromString(json), overwrite: true, ct);
}

/// <summary>
/// All cases, read once and then kept in memory (the portal runs as at most one copy). Changes are written through, one at a time.
/// Nothing is ever deleted from storage: "delete" only marks a case hidden.
/// </summary>
public class CaseStore(ICaseFiles files, ILogger<CaseStore> log)
{
    public const int MaxCases = 500;   // the developer view is open to anyone with the link, and storage has a free allowance to stay inside
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ConcurrentDictionary<string, SavedCase>? _cache;

    public async Task<IReadOnlyDictionary<string, SavedCase>> AllAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { return new Dictionary<string, SavedCase>(await LoadAsync(ct)); }
        finally { _gate.Release(); }
    }

    /// <summary>Decide what to write from the current cases, and write it, without anyone else changing them in between.</summary>
    public async Task<List<SavedCase>> ChangeAsync(Func<IReadOnlyDictionary<string, SavedCase>, List<SavedCase>> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var cache = await LoadAsync(ct);
            var write = change(cache);
            if (cache.Count + write.Count(c => !cache.ContainsKey(c.Id)) > MaxCases) throw new CaseRuleException("The case list is full.");
            foreach (var c in write)
            {
                await files.WriteAsync(c.Id, JsonSerializer.Serialize(c, Json), CancellationToken.None);   // finish once started
                cache[c.Id] = c;
            }
            return write;
        }
        finally { _gate.Release(); }
    }

    private async Task<ConcurrentDictionary<string, SavedCase>> LoadAsync(CancellationToken ct)
    {
        if (_cache is not null) return _cache;
        var loaded = new ConcurrentDictionary<string, SavedCase>();
        await foreach (var text in files.ReadAllAsync(ct))
        {
            try
            {
                if (JsonSerializer.Deserialize<SavedCase>(text, Json) is { } c) loaded[c.Id] = c;
            }
            catch (JsonException e) { log.LogWarning("A saved case could not be read: {Error}", e.GetType().Name); }
        }
        return _cache = loaded;
    }
}
