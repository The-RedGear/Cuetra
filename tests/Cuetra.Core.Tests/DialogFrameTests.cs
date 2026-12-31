using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Dialogs get one size when they open and never grow, shrink or move after; the Variables panel sits beside them.</summary>
public class DialogFrameTests
{
    [Fact]
    public void A_dialog_opens_as_tall_as_its_contents_when_they_fit()
    {
        Assert.Equal(500, DialogFrame.Height(500, 0, 1040));
        Assert.Equal(501, DialogFrame.Height(500.4, 0, 1040));   // never a fraction too short, which shows a scroll bar for nothing
    }

    [Fact]
    public void A_dialog_never_opens_taller_than_its_screen()
    {
        // The filter settings that used to push the window off the bottom of a 1080p screen.
        Assert.Equal(1040 - DialogFrame.ScreenMargin, DialogFrame.Height(1400, 0, 1040));
        Assert.Equal(1040 - DialogFrame.ScreenMargin, DialogFrame.Height(300, DialogFrame.RoomyHeight * 2, 1040));
    }

    [Fact]
    public void A_dialog_whose_sections_open_up_starts_roomy()
    {
        Assert.Equal(DialogFrame.RoomyHeight, DialogFrame.Height(420, DialogFrame.RoomyHeight, 1400));
    }

    [Fact]
    public void A_tiny_screen_still_gets_a_usable_dialog()
    {
        Assert.Equal(200, DialogFrame.Height(600, 0, 150));
    }

    [Fact]
    public void A_step_with_filters_asks_for_room_and_a_plain_step_does_not()
    {
        var speak = new StepEditorDialog(Catalog.Step("tts.speak")!, new Step { Kind = "tts.speak" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        var chat = new StepEditorDialog(Catalog.Step("chat.send")!, new Step { Kind = "chat.send" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        Assert.Equal(DialogFrame.RoomyHeight, speak.MinHeight);
        Assert.Equal(0, chat.MinHeight);
    }

    [Fact]
    public void The_variables_panel_goes_on_the_right_when_there_is_room()
    {
        var (left, onRight) = DialogFrame.SidePanel(dialogLeft: 400, dialogWidth: 560, panelWidth: 360, screenLeft: 0, screenRight: 1920);
        Assert.True(onRight);
        Assert.Equal(400 + 560 + DialogFrame.SidePanelGap, left);
    }

    [Fact]
    public void The_variables_panel_goes_on_the_left_near_the_right_edge_of_the_screen()
    {
        var (left, onRight) = DialogFrame.SidePanel(dialogLeft: 1300, dialogWidth: 560, panelWidth: 360, screenLeft: 0, screenRight: 1920);
        Assert.False(onRight);
        Assert.Equal(1300 - DialogFrame.SidePanelGap - 360, left);
    }

    [Fact]
    public void The_variables_panel_stays_on_a_second_screen_to_the_left()
    {
        // A screen at -1920..0: the panel lands on that screen, never on the main one.
        var (left, onRight) = DialogFrame.SidePanel(dialogLeft: -500, dialogWidth: 560, panelWidth: 360, screenLeft: -1920, screenRight: 0);
        Assert.False(onRight);
        Assert.True(left >= -1920 && left + 360 <= 0);
    }

    [Fact]
    public void On_a_screen_too_small_for_either_side_the_panel_lies_over_the_dialog_inside_the_screen()
    {
        var (left, _) = DialogFrame.SidePanel(dialogLeft: 100, dialogWidth: 800, panelWidth: 360, screenLeft: 0, screenRight: 1000);
        Assert.Equal(900 - 360, left);
        Assert.True(left >= 0 && left + 360 <= 1000);
    }
}
