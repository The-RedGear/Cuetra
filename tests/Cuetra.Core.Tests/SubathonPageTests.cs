using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The Subathon window from the Timers page: start, add time, rules that save as you type, happy hour, where to show it.</summary>
public class SubathonPageTests
{
    [Fact]
    public async Task The_subathon_page_starts_adds_time_and_saves_rules()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            // No tab of its own: New timer > Subathon makes a row, and Edit opens its own window.
            Assert.DoesNotContain(shell.Nav.SelectMany(n => n.Children), n => n.Title == "Subathon");
            ui.Answers.Enqueue(dlg =>
            {
                var editor = (TimerEditorDialog)dlg;
                Assert.True(editor.IsSubathon);
                editor.Name = "Weekend subathon";
                editor.Group = "Events";
                editor.Folder = "Big ones";
                editor.Ok.Execute(null);
            });
            var id = shell.Timers.NewTimer(TimerMode.Subathon)!;
            var row = shell.Timers.Items.Single(r => r.Id == id);
            Assert.Equal("Subathon", row.Type);
            Assert.Equal(("Events", "Big ones"), (row.Group, row.Folder));
            shell.Timers.Edit.Execute(row);
            Assert.Contains("Subathon: Weekend subathon", ui.Windows);
            var page = shell.Timers.OpenSubathon(id);
            Assert.Equal("Start subathon", page.StartText);
            Assert.Equal("4:00:00", page.Display);
            Assert.Contains("Not started", page.StateText);

            page.Rules.Single(r => r.Label == "Tier 1 sub").Text = "7:00";
            Assert.Equal(420, session.Host.Subathon.Settings(id).Tier1);
            page.Rules.Single(r => r.Label == "Follow").Text = "soon";
            Assert.Equal("Follow: \"soon\" is not a length of time. Try 5:00, 90s or 10m.", page.Error);
            page.Rules.Single(r => r.Label == "Follow").Text = "";
            Assert.Null(page.Error);

            page.StartOrResume.Execute(null);
            Assert.True(page.IsRunning);
            page.AddFive.Execute(null);
            Assert.InRange(session.Host.Subathon.Timer(id)!.Remaining!.Value.TotalMinutes, 244.9, 245);
            page.AddAmount = "1h";
            page.TakeTyped.Execute(null);
            Assert.InRange(session.Host.Subathon.Timer(id)!.Remaining!.Value.TotalMinutes, 184.9, 185);
            Assert.Contains(page.Recent, line => line.Contains("Took away by hand  -1:00:00"));

            page.Pause.Execute(null);
            Assert.Equal("Resume", page.StartText);
            page.HappyHour.Execute(null);
            Assert.True(page.IsHappy);
            Assert.Contains("happy hour x2", page.StateText);

            Assert.EndsWith("/timer?id=" + id, page.TimerUrl);
            Assert.EndsWith(Path.Combine("Overlays", "Text", id + ".txt"), page.TextPath);
        }
    }
}

public class SubathonTriggerEditorTests
{
    [Fact]
    public void A_subathon_trigger_picks_which_subathon_and_any_is_the_default()
    {
        var trigger = Catalog.Triggers.Single(t => t.Id == Subathon.StartedType).Create();
        var choices = new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Subathons: new[] { "weekend", "charity" });
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), choices, isNew: true);
        Assert.True(editor.IsSubathon);
        Assert.Equal(new[] { "*", "weekend", "charity" }, editor.Subathons);
        Assert.Equal("*", editor.Subathon);
        editor.Ok.Execute(null);
        Assert.Null(editor.Result!.Timer);

        editor = new TriggerEditorDialog(editor.Result, Catalog.TriggerFor(editor.Result), choices, isNew: false) { Subathon = "charity" };
        editor.Ok.Execute(null);
        Assert.Equal("charity", editor.Result!.Timer);
    }

    [Fact]
    public void A_subathon_time_trigger_asks_for_its_time_and_not_for_viewer_filters()
    {
        var trigger = Catalog.Triggers.Single(t => t.Id == Subathon.TimeLeftType).Create();
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: true);
        Assert.True(editor.HasAt);
        Assert.False(editor.HasViewer);
        Assert.Equal("When the time left reaches", editor.AtLabel);
        editor.Ok.Execute(null);
        Assert.Equal("When the time left reaches: type a time like 1:00:00, 30m or 1h30m.", editor.Error);
        editor.At = "1h30m";
        editor.Ok.Execute(null);
        Assert.Equal("1h30m", editor.Result!.At);
        Assert.Equal(Subathon.Source, editor.Result.Source);
    }
}

public class SliderBoxTests
{
    static ArgField Field(string kind, string name)
    {
        var dlg = new StepEditorDialog(Catalog.Step(kind)!, new Step { Kind = kind }, new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), Cuetra.Core.Recipes.Steps.StepRegistry.CreateDefault(), isNew: true);
        return dlg.Fields.Single(f => f.Spec.Name == name);
    }

    [Fact]
    public void The_box_takes_numbers_past_the_slider_and_says_when_one_is_out_of_range()
    {
        var minutes = Field("subathon.happy", "minutes");
        Assert.True(minutes.IsSlider);
        Assert.Equal(120, minutes.SliderMax);                   // the slider's usual range
        minutes.Value = "300";                                  // typed past it: fine
        Assert.Equal(120, minutes.SliderValue);
        Assert.Null(minutes.RangeProblem);
        minutes.Value = "2000";
        Assert.Equal("Use 0 to 1440.", minutes.RangeProblem);
        minutes.Value = "lots";
        Assert.Equal("\"lots\" is not a number. Use 0 to 1440.", minutes.RangeProblem);
        minutes.SliderValue = 45;
        Assert.Equal("45", minutes.Value);

        var volume = Field("sound.play", "volume");
        Assert.True(volume.IsSlider);
        Assert.Equal(200, volume.SliderMax);
        volume.Value = "150";
        Assert.Null(volume.RangeProblem);
        volume.Value = "201";
        Assert.Equal("Use 0 to 200.", volume.RangeProblem);
    }
}
