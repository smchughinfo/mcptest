namespace Portal.Chat;

public record ToolCall(string Name, string Arguments, string? Result, string? Error);

/// <summary>One finished exchange: what the member said, the searches the model made and what came back, and its reply.</summary>
public record ChatTurn(string User, IReadOnlyList<ToolCall> ToolCalls, string Reply);

public static class Conversation
{
    public const int TurnsSent = 6;   // how much of the past goes back to the model

    /// <summary>
    /// The input for the next model request. Past searches go back too, so the model remembers what it found instead of only what it said.
    /// They are sent as function call + output pairs: OpenAI silently ignores its own "mcp_call" items when they are sent back (tested).
    /// </summary>
    public static List<object> Input(IReadOnlyList<ChatTurn> past, string message)
    {
        var input = new List<object>();
        var recent = past.TakeLast(TurnsSent).ToList();
        for (var t = 0; t < recent.Count; t++)
        {
            input.Add(new { role = "user", content = recent[t].User });
            for (var i = 0; i < recent[t].ToolCalls.Count; i++)
            {
                var call = recent[t].ToolCalls[i];
                var id = $"call_{t}_{i}";
                input.Add(new { type = "function_call", call_id = id, name = call.Name, arguments = call.Arguments });
                input.Add(new { type = "function_call_output", call_id = id, output = call.Result ?? call.Error ?? "" });
            }
            input.Add(new { role = "assistant", content = recent[t].Reply });
        }
        input.Add(new { role = "user", content = message });
        return input;
    }
}
