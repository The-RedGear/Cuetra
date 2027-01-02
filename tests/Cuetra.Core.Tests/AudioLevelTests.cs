using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Audio level trigger and If audio level step: OBS's meters turned into dB, holds and re-arming.</summary>
public class AudioLevelTests
{
    static Recipe Loud(string id, string input, double level, int hold, bool below = false, params Step[] steps)
    {
        var r = new Recipe { Id = id, Name = id };
        r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = AudioLevels.Source, Type = AudioLevels.Type, EventName = input, Level = level, HoldMs = hold, LevelBelow = below });
        r.Steps.AddRange(steps.Length > 0 ? steps : [Make.Step("global.set", ("name", id), ("value", "%audioLevel%"))]);
        return r;
    }

    static Task Until(Func<bool> done, string what) => Wait.Until(done, what: what);

    static float Mul(double db) => (float)Math.Pow(10, db / 20);

    [Fact]
    public void Levels_turn_into_dB_and_silence_is_minus_100()
    {
        Assert.Equal(0, AudioLevels.ToDb(1f));
        Assert.Equal(-6, AudioLevels.ToDb(0.5f), 0);
        Assert.Equal(-20, AudioLevels.ToDb(0.1f));
        Assert.Equal(AudioLevels.Silence, AudioLevels.ToDb(0f));
    }

    [Fact]
    public async Task Fires_once_after_the_hold_then_again_only_after_the_level_crosses_back()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var fired = 0;
        host.Bus.Subscribe("count", (ev, _) => { if (ev.Type == AudioLevels.Type) Interlocked.Increment(ref fired); return Task.CompletedTask; });
        host.Runtime.Load([Loud("yell", "Mic/Aux", -10, 300)]);
        Assert.True(host.AudioLevels.Wanted);

        void Feed(double db, string input = "Mic/Aux") { host.AudioLevels.Feed("OBS", input, Mul(db), 0); time.Advance(TimeSpan.FromMilliseconds(50)); }

        for (var i = 0; i < 5; i++) Feed(-5);      // 200 ms loud: not long enough yet
        Feed(-30);                                  // a dip starts the hold over
        for (var i = 0; i < 6; i++) Feed(-5);       // 250 ms
        Assert.Equal(0, fired);
        for (var i = 0; i < 20; i++) Feed(-4);      // well past 300 ms, and still loud
        Assert.Equal(-4, host.AudioLevels.Db("mic/aux"));
        await Until(() => host.Variables.GetGlobal("yell") is not null, "the recipe ran");
        Assert.Equal("-4", host.Variables.GetGlobal("yell")!.Value);   // the level when the hold was met
        Assert.Equal(1, fired);

        for (var i = 0; i < 20; i++) Feed(-5, "Desktop Audio");   // another input never fires this trigger
        Assert.Equal(1, fired);

        Feed(-40);                                  // quiet: ready again
        for (var i = 0; i < 8; i++) Feed(-2);
        await Until(() => fired == 2, "fired again after crossing back");

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(host.AudioLevels.Db("Mic/Aux"));   // OBS stopped sending
    }

    [Fact]
    public async Task Goes_below_watches_for_quiet_and_each_trigger_runs_only_its_own_rule()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        host.Runtime.Load([Loud("quiet", "Mic/Aux", -50, 1000, below: true), Loud("loud", "Mic/Aux", -10, 0)]);

        for (var i = 0; i < 25; i++) { host.AudioLevels.Feed("OBS", "Mic/Aux", Mul(-60), Mul(-70)); time.Advance(TimeSpan.FromMilliseconds(50)); }
        await Until(() => host.Variables.GetGlobal("quiet") is not null, "the quiet recipe ran");
        Assert.Null(host.Variables.GetGlobal("loud"));
        host.AudioLevels.Feed("OBS", "Mic/Aux", Mul(-3), 0);   // no hold: fires on the first loud reading
        await Until(() => host.Variables.GetGlobal("loud") is not null, "the loud recipe ran");
    }

    [Fact]
    public async Task Meters_are_wanted_only_while_an_enabled_recipe_uses_audio_levels()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var changes = 0;
        host.AudioLevels.WantedChanged += () => changes++;
        Assert.False(host.AudioLevels.Wanted);

        var step = new Recipe { Id = "check", Name = "check" };
        step.Steps.Add(new Step { Kind = "if", Then = [Make.Step(AudioLevels.IfStep, ("input", "Mic/Aux"))] });
        host.Runtime.Load([step]);
        Assert.True(host.AudioLevels.Wanted);   // a step nested in an If counts
        step.Enabled = false;
        host.Runtime.Load([step]);
        Assert.False(host.AudioLevels.Wanted);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task If_audio_level_runs_True_or_False_and_sets_audioLevel()
    {
        using var d = new TempUserData();
        // A level is old after a second on the clock. The test's clock stands still, so a busy PC cannot age it.
        await using var host = new ShowHost(d.Paths, new ManualTime(), writeLogFiles: false);
        Step Check(string compare) => new()
        {
            Kind = AudioLevels.IfStep,
            Args = new(StringComparer.OrdinalIgnoreCase) { ["input"] = "%mic%", ["compare"] = compare, ["level"] = "-20" },
            Then = [Make.Step("global.set", ("name", "branch"), ("value", "true %audioLevel%"))],
            Else = [Make.Step("global.set", ("name", "branch"), ("value", "false %audioLevel%"))],
        };
        var vars = new Dictionary<string, object?> { ["mic"] = "Mic/Aux" };

        var missing = await host.Runtime.RunStepsAsync("t", [Check("louder than")], vars, simulated: false);
        Assert.Contains("OBS is not sending a level for \"Mic/Aux\"", missing.Error);
        var practice = await host.Runtime.RunStepsAsync("t", [Check("louder than")], vars, simulated: true);
        Assert.True(practice.Success);   // a practice run counts it as silent and says so
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("counts it as silent"));

        host.AudioLevels.Feed("OBS", "Mic/Aux", 0.5f, 0.2f);   // about -6 dB
        Assert.True((await host.Runtime.RunStepsAsync("t", [Check("louder than")], vars, simulated: false)).Success);
        Assert.Equal("true -6", host.Variables.GetGlobal("branch")!.Value);
        await host.Runtime.RunStepsAsync("t", [Check("quieter than")], vars, simulated: false);
        Assert.StartsWith("false", host.Variables.GetGlobal("branch")!.Value);

        var bad = Check("louder than");
        bad.Args["level"] = "loud";
        Assert.Contains("Level should be a number of dB", (await host.Runtime.RunStepsAsync("t", [bad], vars, simulated: false)).Error);
    }

    [Fact]
    public async Task Get_audio_level_the_variable_the_overlay_data_and_the_text_file()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        Assert.False(host.AudioLevels.Wanted);

        // A step setting with %audioLevel.name% needs levels, like the steps do.
        var said = new Recipe { Id = "say", Name = "say" };
        said.Steps.Add(Make.Step("global.set", ("name", "mic"), ("value", "%audioLevel.Mic-Aux%")));
        host.Runtime.Load([said]);
        Assert.True(host.AudioLevels.Wanted);

        host.AudioLevels.Feed("OBS", "Mic/Aux", 0.1f, 0f);       // -20 dB
        host.AudioLevels.Feed("OBS", "Desktop Audio", 0.5f, 0.5f);
        await host.Runtime.RunAsync("say");
        Assert.Equal("-20", host.Variables.GetGlobal("mic")!.Value);
        Assert.Equal(-20.0, host.AudioLevels.Variable("audioLevel.mic-aux"));
        Assert.Equal(AudioLevels.Silence, host.AudioLevels.Variable("audioLevel.Nope"));
        Assert.Null(host.AudioLevels.Variable("somethingElse"));

        var get = await host.Runtime.RunStepsAsync("t", [Make.Step(AudioLevels.GetStep, ("input", "Desktop Audio")), Make.Step("global.set", ("name", "desk"), ("value", "%audioLevel% %audioInput%"))], null, simulated: false);
        Assert.True(get.Success);
        Assert.Equal("-6 Desktop Audio", host.Variables.GetGlobal("desk")!.Value);

        var json = System.Text.Json.JsonSerializer.Serialize(host.AudioLevels.Payload());
        Assert.Contains("\"name\":\"Mic/Aux\"", json);
        Assert.Contains("\"variable\":\"audioLevel.Mic-Aux\"", json);
        Assert.Contains("\"db\":-20", json);

        var text = host.AudioLevels.TextPath!;
        Assert.Contains("Mic/Aux: -20 dB", File.ReadAllText(text));
        time.Advance(TimeSpan.FromSeconds(2));
        host.AudioLevels.Feed("OBS", "Mic/Aux", 1f, 1f);
        Assert.Contains("Mic/Aux: 0 dB", File.ReadAllText(text));
        Assert.DoesNotContain("Desktop Audio", File.ReadAllText(text));   // OBS stopped sending it

        // A browser source reading /audio.json keeps levels coming for a minute, with no recipe.
        host.Runtime.Load([]);
        Assert.False(host.AudioLevels.Wanted);
        var changes = 0;
        host.AudioLevels.WantedChanged += () => changes++;
        Assert.Contains("\"variable\":\"audioLevel.Mic-Aux\"", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /audio.json HTTP/1.1").Body));
        Assert.True(host.AudioLevels.Wanted);
        time.Advance(TimeSpan.FromMinutes(2));
        host.AudioLevels.Feed("OBS", "Mic/Aux", 1f, 1f);
        Assert.False(host.AudioLevels.Wanted);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void The_trigger_editor_saves_the_input_direction_level_and_hold()
    {
        var trigger = new Trigger { Kind = TriggerKind.Event, Source = AudioLevels.Source, Type = AudioLevels.Type };
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), new EditorChoices([], [], []), isNew: true)
            { Names = list => list == NameList.AudioInput ? ["Mic/Aux", "Desktop Audio"] : [] };
        Assert.True(editor.IsAudioLevel && editor.IsCustomEvent);
        Assert.False(editor.HasViewer);
        Assert.Equal(["Mic/Aux", "Desktop Audio"], editor.EventNameChoices);
        Assert.Equal(("Goes above", "-20", "300"), (editor.AudioDirection, editor.AudioLevel, editor.AudioHold));

        editor.EventName = "Mic/Aux";
        editor.AudioDirection = "Goes below";
        editor.AudioLevel = "5";
        editor.Ok.Execute(null);
        Assert.Null(editor.Result);
        Assert.Contains("from -100 to 0", editor.Error);
        editor.AudioLevel = "-45.5";
        editor.AudioHold = "2000";
        editor.Ok.Execute(null);
        var t = editor.Result!;
        Assert.Equal(("Mic/Aux", -45.5, true, 2000), (t.EventName, t.Level, t.LevelBelow, t.HoldMs));

        var again = new TriggerEditorDialog(t, Catalog.TriggerFor(t), new EditorChoices([], [], []), isNew: false);
        Assert.Equal(("Goes below", "-45.5", "2000"), (again.AudioDirection, again.AudioLevel, again.AudioHold));
    }

    [Fact]
    public void Simulating_the_trigger_matches_it_and_not_another_rule()
    {
        var a = Loud("a", "Mic/Aux", -10, 300).Triggers[0];
        var b = Loud("b", "Mic/Aux", -30, 300).Triggers[0];
        var ev = Simulation.EventFor(a);
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(a, ev, new HashSet<string>()).Verdict);
        Assert.Equal(TriggerMatcher.Verdict.NoMatch, TriggerMatcher.Match(b, ev, new HashSet<string>()).Verdict);
        Assert.Equal("Mic/Aux", ev.Data["audioInput"]);
    }

    [Fact]
    public async Task A_pretend_OBS_sends_levels_while_a_recipe_watches_and_the_trigger_runs_it()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            await using var obs = new BusyObs(scenes: 2, audio: 3, other: 1);
            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Pretend", Port = obs.Port, RetrySeconds = 1 }, null);
            link.Start();
            await PresentationTests.Until(() => link.Audio.Count == 3);
            Assert.Equal(0, obs.Subscriptions & (1 << 16));   // nothing needs levels yet

            session.Host.Runtime.Load([Loud("clap", "Audio 02", -12, 0)]);
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) != 0);

            // The step's input box lists OBS's audio inputs.
            var editor = shell.Recipes.EditorFor(Make.Step(AudioLevels.IfStep, ("input", "")));
            var input = editor.Fields.Single(f => f.Spec.Name == "input");
            Assert.Contains("Audio 02", input.Choices);

            await obs.Meters(name => name == "Audio 02" ? 0.1 : 0.9);   // Audio 02 at -20 dB: quieter than -12
            await PresentationTests.Until(() => session.Host.AudioLevels.Db("Audio 02") is not null);
            Assert.Null(session.Host.Variables.GetGlobal("clap"));
            await obs.Meters(name => name == "Audio 02" ? 0.5 : 0.0);   // -6 dB
            await PresentationTests.Until(() => session.Host.Variables.GetGlobal("clap") is not null);

            session.Host.Runtime.Load([]);
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) == 0);   // nothing needs them any more
            await link.StopAsync();
        }
    }
}
