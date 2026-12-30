using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Active window changed and Get active window, with a pretend window in front.</summary>
public class ActiveWindowTests
{
    [Fact]
    public async Task Fires_when_the_program_in_front_changes_not_its_title_and_can_pick_one_program()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, new ManualTime(), writeLogFiles: false);
        (string, string)? front = ("chrome.exe", "Twitch");
        host.Window.Read = () => front;
        var game = new Recipe { Id = "game", Name = "game" };
        game.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = ActiveWindow.Source, Type = ActiveWindow.ChangedType, EventName = "Game" });
        game.Steps.Add(Make.Step("global.set", ("name", "was"), ("value", "%previousWindowProgram% %windowTitle%")));
        host.Runtime.Load([game]);
        Assert.True(host.Window.Wanted);
        var fired = new List<ShowEvent>();
        host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == ActiveWindow.ChangedType) lock (fired) fired.Add(ev); return Task.CompletedTask; });

        host.Window.Look();                       // the first look only learns what is in front
        front = ("chrome.exe", "YouTube");        // same program, new title
        host.Window.Look();
        Assert.Empty(fired);
        front = ("Discord.exe", "Discord");
        host.Window.Look();
        front = ("game.exe", "My Game");
        host.Window.Look();
        Assert.Equal(["Discord.exe", "game.exe"], fired.Select(e => e.Data[ActiveWindow.ProgramKey]));
        for (var i = 0; i < 100 && host.Variables.GetGlobal("was") is null; i++) await Task.Delay(20);
        Assert.Equal("Discord.exe My Game", host.Variables.GetGlobal("was")!.Value);   // only the game trigger ran
        Assert.Contains("game.exe", host.Window.Seen());

        front = null;   // nothing in front, like the desktop: no event
        host.Window.Look();
        Assert.Equal(2, fired.Count);
    }

    [Fact]
    public async Task Get_active_window_sets_variables_and_says_when_windows_cannot_be_read()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var step = Make.Step(ActiveWindow.GetStep);
        var send = Make.Step("global.set", ("name", "w"), ("value", "%windowName%|%windowTitle%"));
        Assert.Contains("works in the Cuetra app on Windows", (await host.Runtime.RunStepsAsync("t", [step], null, simulated: false)).Error);
        host.Window.Read = () => ("obs64.exe", "OBS 31");
        Assert.True((await host.Runtime.RunStepsAsync("t", [step, send], null, simulated: false)).Success);
        Assert.Equal("obs64|OBS 31", host.Variables.GetGlobal("w")!.Value);
    }

    [Fact]
    public void Simulating_matches_the_program_it_picks_and_the_editor_lists_programs()
    {
        var t = new Trigger { Kind = TriggerKind.Event, Source = ActiveWindow.Source, Type = ActiveWindow.ChangedType, EventName = "obs64" };
        var ev = Simulation.EventFor(t);
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(t, ev, new HashSet<string>()).Verdict);
        Assert.Equal(TriggerMatcher.Verdict.NoMatch, TriggerMatcher.Match(new Trigger { Kind = t.Kind, Source = t.Source, Type = t.Type, EventName = "game.exe" }, ev, new HashSet<string>()).Verdict);

        var editor = new TriggerEditorDialog(t, Catalog.TriggerFor(t), new EditorChoices([], [], []), isNew: false)
            { Names = list => list == NameList.WindowProgram ? ["obs64.exe", "game.exe"] : [] };
        Assert.True(editor.IsCustomEvent && !editor.HasViewer);
        Assert.Equal(["obs64.exe", "game.exe"], editor.EventNameChoices);
        Assert.Equal("obs64", editor.EventName);
    }
}
