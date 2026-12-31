using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Type-to-pick boxes find names that look like what you typed, not only exact spelling from the start.</summary>
public class NameMatchTests
{
    static readonly string[] Sources = ["Game Capture", "Webcam", "Camera Overlay", "Mic/Aux", "BRB Screen", "Starting Soon", "Alert Box", "Chat Box"];

    [Theory]
    [InlineData("game", "Game Capture")]       // the start
    [InlineData("capture", "Game Capture")]    // a later word
    [InlineData("cap", "Game Capture")]        // the start of a later word
    [InlineData("gc", "Game Capture")]         // the first letters
    [InlineData("camra", "Camera Overlay")]    // a typo
    [InlineData("overlya", "Camera Overlay")]  // two letters swapped
    [InlineData("box chat", "Chat Box")]       // words in any order
    [InlineData("aux", "Mic/Aux")]             // after a mark
    [InlineData("soon", "Starting Soon")]
    public void Finds_names_that_look_like_what_you_typed(string typed, string expected)
    {
        Assert.Equal(expected, NameMatch.Rank(Sources, typed).FirstOrDefault());
    }

    [Fact]
    public void The_closest_names_come_first_and_unrelated_ones_are_left_out()
    {
        var hits = NameMatch.Rank(Sources, "cam");
        Assert.Equal("Camera Overlay", hits[0]);      // starts with it
        Assert.Contains("Webcam", hits);               // inside a word
        Assert.DoesNotContain("Starting Soon", hits);
        Assert.Empty(NameMatch.Rank(Sources, "zzz"));
        Assert.Equal(Sources, NameMatch.Rank(Sources, "  "));
    }

    [Fact]
    public void Joined_names_split_into_words()
    {
        Assert.Equal(new[] { "game", "capture", "2" }, NameMatch.Words("GameCapture2"));
        Assert.True(NameMatch.Score("GameCapture", "capture") > 0);
    }
    // Bug: with a scene picked, typing in the box kept the pick, so the list never filtered and the
    // box kept jumping back to the picked name.
    [Fact]
    public void Typing_over_a_pick_drops_the_pick_and_filters_the_list()
    {
        var typed = TypedFilter.For(Sources, picked: "Webcam", typed: "start");
        Assert.True(typed.DropPick);
        Assert.Equal(new[] { "Starting Soon" }, typed.Shown);
    }

    [Fact]
    public void A_box_that_still_shows_its_pick_keeps_it_and_the_full_list()
    {
        var typed = TypedFilter.For(Sources, picked: "Webcam", typed: "Webcam");
        Assert.False(typed.DropPick);
        Assert.Null(typed.Shown);
    }

    [Fact]
    public void Emptying_the_box_drops_the_pick_and_shows_everything()
    {
        var typed = TypedFilter.For(Sources, picked: "Webcam", typed: "");
        Assert.True(typed.DropPick);
        Assert.Null(typed.Shown);
    }

    [Fact]
    public void Typing_with_nothing_picked_filters()
    {
        var typed = TypedFilter.For(Sources, picked: null, typed: "cam");
        Assert.False(typed.DropPick);
        Assert.Equal("Camera Overlay", typed.Shown![0]);
    }
}
