using System.Text.Json;
using Portal.Chat;

namespace Portal.Dev;

public record DevStep(string Kind, string? Text = null, ToolCall? Call = null, JsonElement? Trace = null);

/// <summary>One exchange with everything recorded about it. Id says "this very turn" across copies; Run says which sitting produced it.</summary>
public record DevTurn(string Id, string Run, DateTimeOffset At, string Message, string Model, string Settings, long Ms, Usage Usage, decimal CostUsd,
    int PastTurnsSent, IReadOnlyList<DevStep> Steps, IReadOnlyList<JsonElement> OtherTraces, string Instructions, JsonElement? ToolDefinitions)
{
    public string? Why { get; init; }

    /// <summary>The part of this turn that goes back to the model on later turns.</summary>
    public ChatTurn ForModel() => new(Message, Steps.Where(s => s.Call is not null).Select(s => s.Call!).ToList(),
        string.Join("\n", Steps.Where(s => s.Kind == "reply").Select(s => s.Text)));
}
