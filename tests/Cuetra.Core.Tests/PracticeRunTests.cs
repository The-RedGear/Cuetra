using System.Collections.Concurrent;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Tests;

/// <summary>
/// Quick actions on simulated chat: overlays, sounds, voices and scenes really happen on this PC, everything
/// that would reach outside or change saved data is a note in chat, and turning Simulate chat off ends it all.
/// </summary>
public class PracticeRunTests
{
    sealed class App : IAsyncDisposable
    {
        readonly TempUserData _data = new();
        public ShowHost Host { get; }
        public FakeVoices Voices { get; } = new();
        public FakeOutput Output { get; } = new();
        /// <summary>What reached a platform. Must stay empty.</summary>
        public ConcurrentQueue<string> Outside { get; } = new();
        /// <summary>What reached OBS, Meld or Streamlabs Desktop.</summary>
        public ConcurrentQueue<string> Apps { get; } = new();

        public App(bool statsLive = true)
        {
            Host = new ShowHost(_data.Paths, writeLogFiles: false);
            Host.Runtime.SimulationsAffectStats = statsLive;
            Host.Speech.AddEngine(Voices);
            Host.Speech.Output = Output;
            foreach (var (name, control) in new[] { ("twitch", Host.Twitch), ("youtube", Host.YouTube), ("kick", Host.Kick) })
                control.Execute = (kind, _, _) =>
                {
                    Outside.Enqueue($"{name}: {kind}");
                    return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
                };
            foreach (var control in new[] { Host.Obs, Host.Meld, Host.Streamlabs })
                control.Execute = (kind, args, _) => { Apps.Enqueue($"{kind} {string.Join(",", args.Values)}"); return Task.CompletedTask; };
            Host.FakeChat.Set(true);
        }

        public void Add(Recipe recipe)
        {
            Host.Store.Save(recipe);
            Host.ReloadRecipes();
        }

        /// <summary>Clicks a quick action with these steps on a simulated line.</summary>
        public Task<RunResult> Click(ChatMessage line, params Step[] steps)
        {
            Add(new Recipe
            {
                Id = "act", Name = "Act", Steps = steps.ToList(),
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Act" } },
            });
            return QuickActions.RunAsync(Host.Runtime, QuickActions.For(Host.Runtime, QuickActions.Message).Single(q => q.RecipeId == "act"), line);
        }

        public Task<RunResult> Click(params Step[] steps) => Click(Host.FakeChat.Play()!, steps);

        public IReadOnlyList<string> Notes => Host.Chat.Lines.Where(l => l.Message is { Note: true }).Select(l => l.Message!.Text).ToList();

        public JsonElement[] OverlayEvents() =>
            JsonDocument.Parse(Host.Overlay.Route("GET /events?after=0 HTTP/1.1").Body).RootElement.GetProperty("events").EnumerateArray().ToArray();

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            _data.Dispose();
        }
    }

    static Task Until(Func<bool> condition) => PresentationTests.Until(condition);

    // ---- The rules

    [Fact]
    public void Every_step_there_is_has_a_rule_and_an_unknown_one_is_left_out()
    {
        PracticeRule Rule(string kind) => PracticeSteps.For(new Step { Kind = kind });
        var leftOut = Catalog.Steps.Select(s => s.Kind).Where(k => Rule(k) == PracticeRule.LeftOut).ToList();
        Assert.All(leftOut, k => Assert.StartsWith("code.", k));   // only your own code
        Assert.Contains("code.csharp", leftOut);
        Assert.Equal(PracticeRule.LeftOut, Rule("brand.new-step"));

        // Nothing that leaves this PC, touches files or presses keys is ever done for real.
        string[] never = ["twitch.", "youtube.", "kick.", "discord.", "web.", "websocket", "udp.", "midi.", "streamdeck.", "keys.", "file.", "code.", "ai.", "points.", "goals.", "global.", "group.", "score."];
        Assert.All(Catalog.Steps.Where(s => never.Any(n => s.Kind.StartsWith(n))), s => Assert.NotEqual(PracticeRule.ForReal, Rule(s.Kind)));
    }

    [Theory]
    [InlineData("obs.stream", null), InlineData("meld.stream", null), InlineData("slobs.stream", null)]
    [InlineData("obs.record", null), InlineData("meld.record", null), InlineData("slobs.record", null)]
    [InlineData("obs.raw", "StartStream"), InlineData("obs.raw", "ToggleStream"), InlineData("obs.raw", "StartOutput"), InlineData("obs.raw", "TriggerHotkeyByName")]
    [InlineData("obs.raw", "CallVendorRequest"), InlineData("obs.raw", "%request%"), InlineData("obs.raw", null)]
    public void Going_live_and_off_air_is_never_for_real(string kind, string? request)
    {
        var step = new Step { Kind = kind };
        if (request is not null) step.Args["request"] = request;
        if (kind == "obs.raw" && request is null) step.Args["request"] = "stopstream";
        Assert.Equal(PracticeRule.Note, PracticeSteps.For(step));
        step.Args["request"] = "SetCurrentProgramScene";
        if (kind == "obs.raw") Assert.Equal(PracticeRule.ForReal, PracticeSteps.For(step));
    }

    // ---- What really happens, and what is only told

    [Theory, InlineData(false), InlineData(true)]
    public async Task Overlay_sound_voice_and_scene_happen_here_and_the_rest_is_a_note(bool statsLive)
    {
        await using var app = new App(statsLive);
        var host = app.Host;
        app.Output.AutoFinish = true;
        var goal = host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
        host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        var file = Path.Combine(host.Paths.Files, "horn.wav");
        Directory.CreateDirectory(host.Paths.Files);
        File.WriteAllBytes(file, new Voice.SpeechAudio("HONK"u8.ToArray(), 22050, 1, 16).ToWav());
        host.Voices.SaveSound(new Voice.VoiceSound { Name = "horn", Files = [file] });
        var line = host.FakeChat.Play()!;

        var r = await app.Click(line,
            Make.Step("overlay.alert", ("message", "Look at %user%")),
            Make.Step("overlay.send", ("event", "wheel"), ("data", "who: %user%")),
            Make.Step("sound.play", ("source", "your sound"), ("sound", "horn"), ("wait", "true")),
            Make.Step("tts.speak", ("text", "hello there"), ("wait", "true")),
            Make.Step("obs.scene", ("scene", "Party")),
            Make.Step("chat.send", ("text", "Hi %user%")),
            Make.Step("twitch.shoutout", ("channel", "%targetUserName%")),
            Make.Step("points.add", ("currency", "coins"), ("amount", "5")),
            Make.Step("goals.add", ("goal", goal), ("amount", "1")),
            Make.Step("global.add", ("name", "clicks"), ("amount", "1")));
        Assert.True(r.Success, r.Error);

        Assert.Contains("Look at " + line.Author.DisplayName, System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /alert HTTP/1.1").Body));
        Assert.Contains(app.OverlayEvents(), e => e.ToString().Contains("wheel") && e.ToString().Contains(line.Author.DisplayName));
        Assert.Contains("HONK", app.Output.Texts);
        Assert.Contains("hello there", app.Output.Texts);
        Assert.Contains("Party", Assert.Single(app.Apps));

        // The line it would have sent shows as a simulated one, and each thing it did not do is said once.
        Assert.Contains(host.Chat.Lines, l => l is { Simulated: true, Message: { Note: false, IsSelf: true } m } && m.Text == "Hi " + line.Author.DisplayName);
        Assert.Collection(app.Notes,
            n => { Assert.StartsWith("Act would do this for real: ", n); Assert.Contains(line.Author.Login, n); Assert.EndsWith("Nothing was sent to Twitch.", n); },
            n => Assert.EndsWith("Your real points did not change.", n),
            n => Assert.EndsWith("Your real goals did not change.", n),
            n => Assert.EndsWith("Your real variables did not change.", n));
        Assert.Empty(app.Outside);
        Assert.Equal(0, host.Goals.Get(goal)!.Value);
        Assert.Null(host.Variables.GetGlobal("clicks"));
        Assert.Equal(0, host.Points.Get(new ViewerKey(line.Platform, line.Author.UserId), "coins"));
    }

    [Fact]
    public async Task Notes_are_for_you_not_for_viewers_and_are_never_saved()
    {
        await using var app = new App();
        await app.Click(Make.Step("twitch.shoutout", ("channel", "bo")));
        var note = Assert.Single(app.Host.Chat.Lines, l => l.Message is { Note: true });
        Assert.True(note.Simulated);
        Assert.DoesNotContain(app.Host.ChatOverlay.Lines, l => l.Id == note.Id);
        await app.Host.ChatLogs.FlushAsync();
        Assert.Empty(app.Host.ChatLogs.Days());
        app.Host.FakeChat.Set(false);
        Assert.Empty(app.Notes);
    }

    [Fact]
    public async Task A_loop_does_not_fill_chat_with_notes()
    {
        await using var app = new App();
        var loop = Make.Step("repeat", ("times", "30"));
        loop.Steps = [Make.Step("twitch.shoutout", ("channel", "bo")), Make.Step("twitch.shoutout", ("channel", "viewer%loopIndex%"))];
        var r = await app.Click(loop);
        Assert.True(r.Success, r.Error);
        Assert.InRange(app.Notes.Count, 1, 12);
        Assert.Equal(app.Notes.Count, app.Notes.Distinct().Count());
        Assert.Empty(app.Outside);
    }

    [Fact]
    public async Task Your_own_code_and_going_live_are_left_out_and_the_recipe_goes_on()
    {
        await using var app = new App();
        var r = await app.Click(
            Make.Step("code.python", ("code", "import urllib.request; SECRETCODE")),
            Make.Step("obs.stream", ("action", "start")),
            Make.Step("obs.scene", ("scene", "After")));
        Assert.True(r.Success, r.Error);
        Assert.Collection(app.Notes,
            n => { Assert.StartsWith("Act would do this for real: Run Python. Your own code does not run from simulated chat", n); Assert.DoesNotContain("SECRETCODE", n); },
            n => Assert.Contains("never starts or stops a stream", n));
        Assert.StartsWith("obs.scene", Assert.Single(app.Apps));
    }

    [Fact]
    public async Task Moderating_a_simulated_viewer_takes_their_simulated_lines_away_and_no_real_ones()
    {
        await using var app = new App();
        var host = app.Host;
        await host.Chat.IngestAsync(Make.Chat("mia", "the real mia"));
        await host.SimulateChatAsync("mia", "fake one");
        await host.SimulateChatAsync("mia", "fake two");
        ChatMessage Fake(string text) => host.Chat.Lines.Single(l => l.Simulated && l.Message?.Text == text).Message!;

        await app.Click(Fake("fake one"), Make.Step("twitch.delete-message", ("message", "%msgId%")));
        Assert.DoesNotContain(host.Chat.Lines, l => l.Message?.Text == "fake one");
        Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Parts.Any(p => p.Text == "fake one"));
        await app.Click(Fake("fake two"), Make.Step("twitch.timeout", ("user", "%targetUserName%"), ("seconds", "60")));
        Assert.DoesNotContain(host.Chat.Lines, l => l.Message?.Text == "fake two");
        Assert.Contains(host.Chat.Lines, l => l.Message?.Text == "the real mia");
        Assert.Contains(host.ChatOverlay.Lines, l => l.Parts.Any(p => p.Text == "the real mia"));
        Assert.Empty(app.Outside);
    }

    // ---- What it sets off

    [Fact]
    public async Task A_recipe_set_off_by_the_scene_a_click_changed_is_practice_too()
    {
        await using var app = new App();
        app.Add(new Recipe
        {
            Id = "scene", Name = "Scene", Steps = { Make.Step("twitch.shoutout", ("channel", "bo")), Make.Step("log", ("message", "SCENE simulated %simulated%")) },
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "obs", Type = "scene-changed" } },
        });
        await app.Click(Make.Step("obs.scene", ("scene", "Party")));
        // OBS reports it a moment later, on its own connection, so nothing ties it to the run.
        await app.Host.Bus.PublishAsync(new ShowEvent { Source = "obs", Type = "scene-changed" });
        await Until(() => app.Host.Activity.Snapshot().Any(e => e.Message == "SCENE simulated true"));
        Assert.Empty(app.Outside);
    }

    [Fact]
    public async Task A_recipe_set_off_by_the_voice_a_click_started_is_practice_too_but_a_real_voice_is_not()
    {
        await using var app = new App(statsLive: false);
        app.Output.AutoFinish = true;
        app.Add(new Recipe
        {
            Id = "spoke", Name = "Spoke", Steps = { Make.Step("twitch.shoutout", ("channel", "bo")), Make.Step("log", ("message", "SPOKE simulated %simulated%")) },
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = Voice.SpeechQueue.FinishedType } },
        });
        await app.Click(Make.Step("tts.speak", ("text", "from a click")));
        await Until(() => app.Host.Activity.Snapshot().Any(e => e.Message == "SPOKE simulated true"));
        Assert.Empty(app.Outside);

        app.Host.Speech.Speak(new Voice.SpeechAsk("from you"));
        await Until(() => app.Host.Activity.Snapshot().Any(e => e.Message == "SPOKE simulated false"));
        Assert.Single(app.Outside);
    }

    // ---- Turning it off

    [Fact]
    public async Task Turning_it_off_ends_what_clicks_started_and_leaves_the_rest()
    {
        await using var app = new App();
        var host = app.Host;
        // Yours: a voice that is waiting its turn behind the simulated one.
        var click = app.Click(
            Make.Step("vote.open", ("vote", "snack"), ("options", "Pizza, Tacos")),
            Make.Step("overlay.alert", ("message", "STILLHERE")),
            Make.Step("tts.speak", ("text", "simulated voice")),
            Make.Step("wait", ("amount", "30")),
            Make.Step("obs.scene", ("scene", "TooLate")));
        await Until(() => app.Output.Texts.Contains("simulated voice"));
        host.Speech.Speak(new Voice.SpeechAsk("your voice"));
        Assert.Contains("STILLHERE", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /alert HTTP/1.1").Body));

        host.FakeChat.Set(false);

        await click.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(app.Output.Played.First().Stopped);
        await Until(() => app.Output.Texts.Contains("your voice"));
        Assert.DoesNotContain("STILLHERE", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /alert HTTP/1.1").Body));
        Assert.Empty(app.Apps);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Act stopped because Simulate chat was turned off.");
        Assert.DoesNotContain(host.Chat.Lines, l => l.Simulated);
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Level == Activity.ActivityLevel.Error);
    }

    [Fact]
    public async Task A_quick_action_from_the_bar_still_runs_for_real_while_Simulate_chat_is_on()
    {
        await using var app = new App();
        app.Add(new Recipe
        {
            Id = "bar", Name = "Bar", Steps = { Make.Step("twitch.shoutout", ("channel", "bo")) },
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "Bar" } },
        });
        var r = await QuickActions.RunAsync(app.Host.Runtime, QuickActions.For(app.Host.Runtime, QuickActions.Global).Single());
        Assert.True(r.Success, r.Error);
        Assert.Single(app.Outside);
        Assert.Empty(app.Notes);
    }
}
