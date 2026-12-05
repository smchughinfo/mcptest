using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Portal.Chat;

/// <summary>One thing the model did, in the order it did it: "reasoning" (its own summary), "tool", or "reply".</summary>
public record Step(string Kind, string? Text = null, ToolCall? Call = null);
public record Usage(long Input, long Cached, long Output, long Reasoning);
/// <summary>Everything about one model request. The live chat shows only the reply and the tool calls; the developer view shows the rest.</summary>
public record ConciergeRun(string Model, long Ms, Usage Usage, IReadOnlyList<Step> Steps, string Instructions, JsonElement? ToolDefinitions)
{
    public string Settings { get; init; } = "";
    public string Text => string.Join("\n", Steps.Where(s => s.Kind == "reply").Select(s => s.Text)) is { Length: > 0 } t ? t : "Sorry, I could not finish that. Please try rephrasing.";
    public IReadOnlyList<ToolCall> ToolCalls => Steps.Where(s => s.Call is not null).Select(s => s.Call!).ToList();
}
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
        "preferences if that helps the member. Only offer trips that appear in its results, with their real prices. If a search comes back " +
        "empty, say that it did, and suggest what to relax. Do not name kinds of trips, or claim things about an offer, that you have not " +
        "seen in results. If it returns an error, say recommendations are unavailable and do not guess. " +
        "You can only see this signed-in member's results. Stay on travel. Keep answers short, in plain text without markdown tables.";

    /// <param name="withSummary">Ask the model to summarize its reasoning. Developer view only: live mode never asks it to explain itself.</param>
    public async Task<ConciergeRun> AskAsync(IReadOnlyList<object> input, string accessToken, bool withSummary, CancellationToken ct, string? model = null)
    {
        var o = options.Value;
        model ??= o.Model;
        // Wake the platform first: it may be asleep, and OpenAI will not wait long for it.
        try
        {
            using var ready = await http.GetAsync(new Uri(new Uri(o.PlatformUrl), "ready"), ct);
            if (!ready.IsSuccessStatusCode) throw new ConciergeException("The travel platform is still starting. Try again in a moment.");
        }
        catch (HttpRequestException) { throw new ConciergeException("The travel platform is not reachable right now."); }

        var tool = new
        {
            type = "mcp", server_label = "travel", server_url = new Uri(new Uri(o.PlatformUrl), "mcp").ToString(),
            authorization = accessToken, require_approval = "never", allowed_tools = new[] { "get_recommendations" },
        };
        var run = await SendAsync(new
        {
            model,
            instructions = Instructions,
            input,
            store = false,                    // OpenAI does not keep the conversation
            max_output_tokens = 1500,
            max_tool_calls = 4,
            reasoning = withSummary ? (object)new { effort = "low", summary = "auto" } : new { effort = "low" },
            tools = new[] { tool },
        }, ct);
        return run with { Settings = "reasoning effort low" + (withSummary ? " with summary" : "") + ", at most 1500 output tokens and 4 tool calls, store=false" };
    }

    /// <summary>Asks the model about its own last answer, with no tools. What it says is its account of itself, not a record.</summary>
    public Task<ConciergeRun> WhyAsync(IReadOnlyList<ChatTurn> upToThatTurn, string model, CancellationToken ct) => SendAsync(new
    {
        model,
        instructions = Instructions,
        input = Conversation.Input(upToThatTurn, "(Developer question, not from the member.) Why did you answer your last message that way? " +
            "Which parts came from search results, and which did not?"),
        store = false,
        max_output_tokens = 1500,
        reasoning = new { effort = "low" },
    }, ct);

    private async Task<ConciergeRun> SendAsync(object payload, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.OpenAiApiKey);
        request.Content = JsonContent.Create(payload);

        var clock = Stopwatch.StartNew();
        using var response = await http.SendAsync(request, ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!response.IsSuccessStatusCode)
        {
            var code = Str(Child(body.RootElement, "error"), "code");
            log.LogWarning("OpenAI call failed: {Status} {Code}", (int)response.StatusCode, code);   // never the request: it holds the token
            throw new ConciergeException(code == "insufficient_quota" ? "The demo is out of OpenAI credit." : "The concierge is unavailable right now.");
        }
        var run = Parse(body.RootElement, clock.ElapsedMilliseconds);
        // What it cost, in numbers only: never what was said.
        log.LogInformation("xray model={Model} ms={Ms} toolCalls={Calls} inputTokens={Input} cachedTokens={Cached} outputTokens={Output} reasoningTokens={Reasoning}",
            run.Model, run.Ms, run.ToolCalls.Count, run.Usage.Input, run.Usage.Cached, run.Usage.Output, run.Usage.Reasoning);
        return run;
    }

    private ConciergeRun Parse(JsonElement root, long ms)
    {
        var steps = new List<Step>();
        JsonElement? tools = null;
        foreach (var item in root.GetProperty("output").EnumerateArray())
        {
            switch (Str(item, "type"))
            {
                case "reasoning":
                    var summary = string.Join("\n\n", Items(item, "summary").Select(p => Str(p, "text")).Where(t => t is not null));
                    if (summary.Length > 0) steps.Add(new Step("reasoning", summary));
                    break;
                case "mcp_call":
                    steps.Add(new Step("tool", Call: new ToolCall(Str(item, "name") ?? "?", Str(item, "arguments") ?? "{}", Str(item, "output"), Str(item, "error"))));
                    break;
                case "mcp_list_tools" when Str(item, "error") is { } listError:
                    log.LogWarning("OpenAI could not list our tools: {Error}", listError);
                    throw new ConciergeException("The concierge could not reach the travel platform. Try again in a moment.");
                case "mcp_list_tools":
                    tools = Child(item, "tools").Clone();
                    break;
                case "message":
                    foreach (var part in Items(item, "content"))
                        if (Str(part, "text") is { } t) steps.Add(new Step("reply", t));
                    break;
            }
        }
        var usage = Child(root, "usage");
        return new ConciergeRun(Str(root, "model") ?? options.Value.Model, ms,
            new Usage(Number(usage, "input_tokens"), Number(Child(usage, "input_tokens_details"), "cached_tokens"),
                Number(usage, "output_tokens"), Number(Child(usage, "output_tokens_details"), "reasoning_tokens")),
            steps, Instructions, tools);
    }

    private static JsonElement Child(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
    private static IEnumerable<JsonElement> Items(JsonElement e, string name) => Child(e, name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
    private static long Number(JsonElement e, string name) => Child(e, name) is { ValueKind: JsonValueKind.Number } v ? v.GetInt64() : 0;
    private static string? Str(JsonElement e, string name) =>
        Child(e, name) is var v && v.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
}
