using Portal.Chat;
using Xunit;

namespace Portal.Tests;

public class ConciergeModeTests
{
    [Fact]
    public void Normal_mode_offers_all_three_tools_and_says_so()
    {
        Assert.Equal(["get_recommendations", "search_local_events", "get_climate"], Concierge.ToolsFor(true));
        var text = Concierge.InstructionsFor(true);
        foreach (var tool in Concierge.Tools) Assert.Contains(tool, text);
    }

    [Fact]
    public void Turning_event_data_off_hides_climate_and_events_from_the_model_and_from_its_instructions()
    {
        Assert.Equal(["get_recommendations"], Concierge.ToolsFor(false));
        var text = Concierge.InstructionsFor(false);
        Assert.Contains("get_recommendations", text);
        Assert.DoesNotContain("search_local_events", text);
        Assert.DoesNotContain("get_climate", text);
        // The model is not told that weather or events could be looked up at all: this is the "without our extra tools" comparison, so it just does its best.
        Assert.DoesNotContain("weather", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("event", text, StringComparison.OrdinalIgnoreCase);
    }
}
