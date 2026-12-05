using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Portal.Auth;

namespace Portal.Chat;

public record ToolCall(string Name, string Arguments, string? Result, string? Error);
public record ConciergeReply(string Text, IReadOnlyList<ToolCall> ToolCalls);
public class ConciergeException(string message) : Exception(message);

/// <summary>
/// A stand-in for the real concierge. One request to OpenAI: the conversation, plus the address of our MCP server and the member's
/// access token. OpenAI's servers call the platform themselves. The model gets exactly one tool and no rules about filtering:
/// the platform enforces those, whatever the model is told or asked.
/// </summary>
public class Concierge(HttpClient http, IOptions<PortalOptions> options, ILogger<Concierge> log)
{
    private const string Instructions =
        "You are the travel concierge on a bank's member website. Use get_recommendations to find trips; call it again with different " +
        "preferences if that helps the member. Only offer trips that appear in its results, with their real prices. If it returns none, " +
        "say so plainly and suggest what to relax. If it returns an error, say recommendations are unavailable and do not guess. " +
        "You can only see this signed-in member's results. Stay on travel. Keep answers short, in plain text without markdown tables.";

    public async Task<ConciergeReply> AskAsync(IReadOnlyList<ChatTurn> conversation, string accessToken, CancellationToken ct)
    {
        var o = options.Value;
        // Wake the platform first: it may be asleep, and OpenAI will not wait long for it.
        try
        {
            using var ready = await http.GetAsync(new Uri(new Uri(o.PlatformUrl), "ready"), ct);
            if (!ready.IsSuccessStatusCode) throw new ConciergeException("The travel platform is still starting. Try again in a moment.");
        }
        catch (HttpRequestException) { throw new ConciergeException("The travel platform is not reachable right now."); }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.OpenAiApiKey);
        request.Content = JsonContent.Create(new
        {
            model = o.Model,
            instructions = Instructions,
            input = conversation.Select(t => new { role = t.Role, content = t.Content }),
            store = false,                    // OpenAI does not keep the conversation
            max_output_tokens = 1500,
            max_tool_calls = 4,
            reasoning = new { effort = "low" },
            tools = new[]
            {
                new
                {
                    type = "mcp", server_label = "travel", server_url = new Uri(new Uri(o.PlatformUrl), "mcp").ToString(),
                    authorization = accessToken, require_approval = "never", allowed_tools = new[] { "get_recommendations" },
                },
            },
        });

        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var response = await http.SendAsync(request, ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!response.IsSuccessStatusCode)
        {
            var code = body.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("code", out var c) ? c.ToString() : null;
            log.LogWarning("OpenAI call failed: {Status} {Code}", (int)response.StatusCode, code);   // never the request: it holds the token
            throw new ConciergeException(code == "insufficient_quota" ? "The demo is out of OpenAI credit." : "The concierge is unavailable right now.");
        }
        LogUsage(body.RootElement, clock.ElapsedMilliseconds);
        return Parse(body.RootElement);
    }

    /// <summary>What a call cost, in numbers only: never what was said.</summary>
    private void LogUsage(JsonElement root, long ms)
    {
        long Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
        JsonElement Child(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
        var usage = Child(root, "usage");
        log.LogInformation("xray model={Model} ms={Ms} inputTokens={Input} cachedTokens={Cached} outputTokens={Output} reasoningTokens={Reasoning}",
            Str(root, "model"), ms, Number(usage, "input_tokens"), Number(Child(usage, "input_tokens_details"), "cached_tokens"),
            Number(usage, "output_tokens"), Number(Child(usage, "output_tokens_details"), "reasoning_tokens"));
    }

    private ConciergeReply Parse(JsonElement root)
    {
        var text = new List<string>();
        var calls = new List<ToolCall>();
        foreach (var item in root.GetProperty("output").EnumerateArray())
        {
            switch (item.GetProperty("type").GetString())
            {
                case "mcp_call":
                    calls.Add(new ToolCall(Str(item, "name") ?? "?", Str(item, "arguments") ?? "{}", Str(item, "output"), Str(item, "error")));
                    break;
                case "mcp_list_tools" when Str(item, "error") is { } listError:
                    log.LogWarning("OpenAI could not list our tools: {Error}", listError);
                    throw new ConciergeException("The concierge could not reach the travel platform. Try again in a moment.");
                case "message":
                    foreach (var part in item.GetProperty("content").EnumerateArray())
                        if (Str(part, "text") is { } t) text.Add(t);
                    break;
            }
        }
        log.LogInformation("Concierge answered with {Calls} tool call(s)", calls.Count);
        return new ConciergeReply(text.Count > 0 ? string.Join("\n", text) : "Sorry, I could not finish that. Please try rephrasing.", calls);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
}
