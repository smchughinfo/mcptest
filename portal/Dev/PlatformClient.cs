using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Portal.Chat;

namespace Portal.Dev;

/// <summary>What the developer view asks the platform for directly, always with the test member's own token.</summary>
public class PlatformClient(IHttpClientFactory clients, IOptions<PortalOptions> options)
{
    /// <summary>Fetches (and removes) the platform's traces for this member.</summary>
    public async Task<List<JsonElement>> TakeTracesAsync(string token, CancellationToken ct)
    {
        try
        {
            using var request = Request("trace/take", token);
            using var response = await clients.CreateClient().SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return [];
            return (await response.Content.ReadFromJsonAsync<List<JsonElement>>(ct)) ?? [];
        }
        catch (HttpRequestException) { return []; }   // the X-ray is extra: a missing trace never breaks the chat
    }

    /// <summary>Calls the tool ourselves, with no model: free, and shows what a code or data change does to the same search.</summary>
    public async Task<string> CallToolAsync(string arguments, string token, CancellationToken ct)
    {
        JsonElement args;
        try { using var parsed = JsonDocument.Parse(arguments); args = parsed.RootElement.Clone(); }
        catch (JsonException) { throw new ConciergeException("Those arguments are not valid JSON."); }

        using var request = Request("mcp", token);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "get_recommendations", arguments = args } });
        try
        {
            using var response = await clients.CreateClient().SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            var data = text.Split('\n').LastOrDefault(l => l.StartsWith("data:"))?[5..] ?? text;
            using var body = JsonDocument.Parse(data);
            var result = body.RootElement.GetProperty("result");
            return result.GetProperty("content")[0].GetProperty("text").GetString()!;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ConciergeException("The platform did not answer that search. It may still be waking up.");
        }
    }

    private HttpRequestMessage Request(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.Value.PlatformUrl), path));
        request.Headers.Authorization = new("Bearer", token);
        return request;
    }
}
