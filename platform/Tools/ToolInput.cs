using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Platform.Tools;

/// <summary>What every tool does with the model's arguments and its own answer. The model may itself have been fed untrusted text, so the arguments get a structural check here; vocabulary mistakes are the services' job and TEACH.</summary>
public static partial class ToolInput
{
    public const int MaxValues = 10;

    /// <summary>A list of short words: at most 10, each 1-40 letters, digits, spaces, '&amp;', '-' or apostrophes. Anything else is refused outright (an MCP error, not an answer).</summary>
    public static void CheckList(string name, string[] list)
    {
        if (list.Length > MaxValues) throw new McpException($"At most {MaxValues} values in {name}.");
        if (list.Any(v => v is null || !ValuePattern().IsMatch(v))) throw new McpException($"Each value in {name} must be 1-40 letters, digits, spaces, '&', '-' or apostrophes.");
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The tool's answer: the body as JSON text, flagged as an error when the call could not be answered.</summary>
    public static CallToolResult Reply(object body, bool isError) =>
        new() { IsError = isError, Content = [new TextContentBlock { Text = JsonSerializer.Serialize(body, Json) }] };

    [GeneratedRegex(@"^[A-Za-z0-9 &'\-]{1,40}$")]
    private static partial Regex ValuePattern();
}
