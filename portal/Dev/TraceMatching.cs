using System.Text.Json;
using Portal.Chat;

namespace Portal.Dev;

/// <summary>
/// Puts each platform trace beside the model's tool call it belongs to. OpenAI gives no id we could pass through, so they are matched
/// on content: the same filter words, or the same error code. Anything that does not match is shown separately rather than guessed.
/// Only get_recommendations has a platform trace; the other tools are never matched (an empty search_local_events must not take an empty recommendations trace).
/// </summary>
public static class TraceMatching
{
    public static (List<DevStep> Steps, List<JsonElement> Unmatched) Attach(IReadOnlyList<Step> steps, List<JsonElement> traces)
    {
        var left = traces.ToList();
        var result = new List<DevStep>();
        foreach (var step in steps)
        {
            JsonElement? mine = null;
            if (step.Call is { Name: "get_recommendations" } call && left.FindIndex(t => Matches(t, call)) is var i && i >= 0) { mine = left[i]; left.RemoveAt(i); }
            result.Add(new DevStep(step.Kind, step.Text, step.Call, mine));
        }
        return (result, left);
    }

    private static bool Matches(JsonElement trace, ToolCall call)
    {
        if (Prop(trace, "request") is not { ValueKind: JsonValueKind.Object } asked)   // refused before the words were accepted
            return Prop(trace, "errorCode") is { ValueKind: JsonValueKind.String } code && $"{call.Result}{call.Error}".Contains(code.GetString()!);
        JsonDocument args;
        try { args = JsonDocument.Parse(call.Arguments); } catch (JsonException) { return false; }
        using (args)
            return Same(asked, args.RootElement, "include") && Same(asked, args.RootElement, "avoid") && Same(asked, args.RootElement, "locations")
                && Price(asked) == Price(args.RootElement);
    }

    private static bool Same(JsonElement a, JsonElement b, string name) => Words(a, name).SetEquals(Words(b, name));
    private static HashSet<string> Words(JsonElement e, string name) =>
        Prop(e, name) is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Select(x => x.ToString().Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static long? Price(JsonElement e) => Prop(e, "maxPricePerPerson") is { ValueKind: JsonValueKind.Number } n ? n.GetInt64() : null;
    private static JsonElement? Prop(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;
}
