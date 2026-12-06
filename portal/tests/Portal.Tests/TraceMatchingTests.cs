using System.Text.Json;
using Portal.Chat;
using Portal.Dev;
using Xunit;

namespace Portal.Tests;

public class TraceMatchingTests
{
    private static JsonElement Trace(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static Step Tool(string name, string args) => new("tool", Call: new ToolCall(name, args, "{}", null));
    private static readonly string EmptyRecommendationsTrace = """{"request":{"include":[],"avoid":[],"locations":[],"maxPricePerPerson":null}}""";

    [Fact]
    public void A_recommendations_call_gets_its_trace()
    {
        var (steps, unmatched) = TraceMatching.Attach([Tool("get_recommendations", "{}")], [Trace(EmptyRecommendationsTrace)]);
        Assert.NotNull(steps[0].Trace); Assert.Empty(unmatched);
    }

    [Fact]
    public void The_other_tools_never_take_a_recommendations_trace_even_when_their_arguments_look_empty()
    {
        var (steps, unmatched) = TraceMatching.Attach([Tool("search_local_events", "{}"), Tool("get_climate", """{"month":12}"""), Tool("get_recommendations", "{}")], [Trace(EmptyRecommendationsTrace)]);
        Assert.Null(steps[0].Trace); Assert.Null(steps[1].Trace); Assert.NotNull(steps[2].Trace); Assert.Empty(unmatched);
    }
}
