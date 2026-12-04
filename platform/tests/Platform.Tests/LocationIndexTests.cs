using Platform.Decisions;
using Xunit;

namespace Platform.Tests;

public class LocationIndexTests
{
    private static LocationIndex Tree() => new([("Europe", null), ("Mediterranean", "Europe"), ("Greece", "Mediterranean"), ("Santorini", "Greece"), ("Italy", "Mediterranean"), ("Norway", "Europe"), ("Alaska", null), ("Juneau", "Alaska")]);

    [Fact] public void Top_level_regions_are_the_places_with_no_parent_in_a_stable_order() => Assert.Equal(["Alaska", "Europe"], Tree().TopLevel);

    [Fact]
    public void A_places_subtree_is_itself_and_everything_inside_it_and_nothing_else()
    {
        var greece = Tree().Subtree("Greece");
        Assert.True(greece.SetEquals(["Greece", "Santorini"]));
        Assert.True(Tree().Subtree("Europe").SetEquals(["Europe", "Mediterranean", "Greece", "Santorini", "Italy", "Norway"]));
        Assert.DoesNotContain("Juneau", Tree().Subtree("Europe"));
    }

    [Fact]
    public void Lookup_ignores_case_and_surrounding_spaces_but_nothing_else()
    {
        Assert.True(Tree().TryFind("  gReEcE ", out var canonical)); Assert.Equal("Greece", canonical);
        Assert.False(Tree().TryFind("Greek", out _));
        Assert.False(Tree().TryFind("Gree", out _));
    }

    [Fact]
    public void Expanding_stops_adds_every_place_that_contains_them_and_keeps_unknown_stops_as_written()
    {
        var set = Tree().ExpandStops(["Santorini", "Narnia"]);
        Assert.True(set.SetEquals(["Santorini", "Greece", "Mediterranean", "Europe", "Narnia"]));
    }

    [Fact]
    public void A_cycle_in_the_data_cannot_hang_anything()
    {
        var broken = new LocationIndex([("A", "B"), ("B", "A")]);
        Assert.NotEmpty(broken.Subtree("A"));
        Assert.NotEmpty(broken.ExpandStops(["A"]));
    }

    [Fact]
    public void Suggestions_are_names_that_contain_the_input_or_that_the_input_contains()
    {
        Assert.Equal(["Greece"], Tree().Suggest("Gree"));
        Assert.Equal(["Santorini"], Tree().Suggest("Santorini island"));
        Assert.Empty(Tree().Suggest("beach"));
        Assert.Empty(Tree().Suggest("x"));
    }

    [Fact]
    public void An_empty_index_still_answers_without_failing()
    {
        Assert.Empty(LocationIndex.Empty.TopLevel);
        Assert.True(LocationIndex.Empty.ExpandStops(["Anywhere"]).SetEquals(["Anywhere"]));
    }
}
