using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Startup;

namespace Platform.Events.Harvest;

/// <summary>
/// Finds events with OpenAI's Responses API and its web_search tool, answering in a strict JSON format. The prompt holds ONLY a place, its
/// region, two dates and (optionally) a focus. No member data exists in this program; there is no way for any to get in.
/// The key comes from the environment at run time and is never logged or stored.
/// </summary>
public class OpenAiEventSearcher(HttpClient http, HarvestOptions options) : IEventSearcher
{
    // dollars per million tokens: input, cached input, output (list prices; the model is a setting, but its price must be known)
    private static readonly Dictionary<string, (decimal In, decimal Cached, decimal Out)> Prices = new()
    {
        ["gpt-5.4-mini"] = (0.75m, 0.075m, 4.50m), ["gpt-5.4"] = (2.50m, 0.25m, 15.00m), ["gpt-5.4-nano"] = (0.20m, 0.02m, 1.25m),
    };

    public static string BuildPrompt(HarvestRun run)
    {
        var what = run.Focus is null ? "concerts, conventions, attractions, markets, festivals, sports, theatre and anything else a visitor might plan a trip around" : $"ONLY {run.Focus}";
        return $"See if you can find all the interesting things to do in {run.Place}, {run.Region} between {run.WeekStart:yyyy-MM-dd} and {run.WeekEnd:yyyy-MM-dd}. Include {what}. Don't miss even one. "
             + "Say plainly if a listing looks stale or unconfirmed. Write each detail as neutral facts about the event, with no advice and no second person. "
             + "Be thorough about detail. When a listing is thin (a calendar line with only a name and a time), open the event's own page or search its name to learn what it actually is, and report it: what happens, who it is for, who performs, speaks or plays, what is on offer, prices, ticket and booking information, times, and any caveat. "
             + "Whenever a page names performers, artists, bands, speakers, exhibitors, teams or genres, put those names in the detail; never write just \"live music\" or \"conference\" when the page says more. "
             + "Return the result in the required JSON format; keep every detail you find.";
    }

    public static JsonObject Schema()
    {
        var kinds = new JsonArray(VocabularySeeder.EventKinds.Select(k => (JsonNode)JsonValue.Create(k.Term)!).ToArray());
        JsonObject S(string type, string? description = null) { var o = new JsonObject { ["type"] = type }; if (description is not null) o["description"] = description; return o; }
        var item = new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["required"] = new JsonArray("title", "kind", "startDate", "endDate", "schedule", "venue", "detail", "sourceUrl", "confidence"),
            ["properties"] = new JsonObject
            {
                ["title"] = S("string"), ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = kinds },
                ["startDate"] = S("string", "YYYY-MM-DD"), ["endDate"] = S("string", "YYYY-MM-DD, same as start for one day"),
                ["schedule"] = S("string", "Times or recurrence, e.g. 'daily 10:00-21:00' or '19:30'. Empty if unknown."), ["venue"] = S("string"),
                ["detail"] = S("string", "Everything useful you found: who/what, prices, ticket info, caveats. Do not shorten."), ["sourceUrl"] = S("string"),
                ["confidence"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("high", "medium", "low") },
            },
        };
        return new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray("events", "coverageNotes"),
            ["properties"] = new JsonObject
            {
                ["coverageNotes"] = S("string", "What you could not confirm or find, and how complete you think this is."),
                ["events"] = new JsonObject { ["type"] = "array", ["items"] = item },
            },
        };
    }

    public JsonObject Body(HarvestRun run) => new()
    {
        ["model"] = options.Model,
        ["input"] = BuildPrompt(run),
        ["tools"] = new JsonArray(new JsonObject { ["type"] = "web_search", ["search_context_size"] = options.SearchContextSize }),
        ["max_tool_calls"] = options.MaxToolCalls,
        ["reasoning"] = new JsonObject { ["effort"] = options.Effort },
        ["text"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "events", ["schema"] = Schema(), ["strict"] = true } },
        ["store"] = false,
        ["max_output_tokens"] = options.MaxOutputTokens,
    };

    public async Task<SearchOutcome> SearchAsync(HarvestRun run, CancellationToken ct)
    {
        if (!Prices.TryGetValue(options.Model, out var price)) throw new SearchFailedException($"no price known for model '{options.Model}': add it to OpenAiEventSearcher.Prices", transient: false);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.BaseUrl), "v1/responses")) { Content = new StringContent(Body(run).ToJsonString(), Encoding.UTF8, "application/json") };
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw new SearchFailedException("network error or timeout", transient: true); }
        using var _ = response;
        if (!response.IsSuccessStatusCode)
        {
            var transient = response.StatusCode is HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            throw new SearchFailedException($"OpenAI answered {(int)response.StatusCode}", transient);   // the body is not logged: it can echo the request
        }

        JsonNode? root;
        try { root = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)); }
        catch (JsonException) { throw new SearchFailedException("the answer was not JSON", transient: true); }
        var usage = root?["usage"];
        int input = usage?["input_tokens"]?.GetValue<int>() ?? 0, output = usage?["output_tokens"]?.GetValue<int>() ?? 0, cached = usage?["input_tokens_details"]?["cached_tokens"]?.GetValue<int>() ?? 0;
        var outputItems = root?["output"]?.AsArray() ?? [];
        var searches = outputItems.Count(o => o?["type"]?.GetValue<string>() == "web_search_call");
        var cost = (input - cached) / 1e6m * price.In + cached / 1e6m * price.Cached + output / 1e6m * price.Out + searches * options.SearchUsd;

        var text = outputItems.Where(o => o?["type"]?.GetValue<string>() == "message").SelectMany(o => o!["content"]?.AsArray() ?? [])
            .Where(c => c?["type"]?.GetValue<string>() == "output_text").Select(c => c!["text"]?.GetValue<string>()).FirstOrDefault();
        if (root?["status"]?.GetValue<string>() != "completed" || text is null)
            throw new SearchFailedException("the answer was incomplete", transient: false, cost);   // charged, but nothing usable (the pilot saw this when the output limit was too low)
        EventFile? parsed;
        try { parsed = JsonSerializer.Deserialize<EventFile>(text, EventFile.Json); }
        catch (JsonException) { throw new SearchFailedException("the answer was not in the required format", transient: false, cost); }
        if (parsed is null) throw new SearchFailedException("the answer was empty", transient: false, cost);
        var file = new EventFile(run.Place, run.WeekStart.ToString("yyyy-MM-dd"), run.WeekEnd.ToString("yyyy-MM-dd"), run.Focus, options.Model, DateTimeOffset.UtcNow.ToString("o"), parsed.CoverageNotes, parsed.Events ?? []);
        return new SearchOutcome(file, input, output, searches, cost);
    }
}
