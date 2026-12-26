using System.Collections.Concurrent;
using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>An online voice service for tests: it says text, or fails when the text has "boom" in it.</summary>
sealed class FakeService : ISpeechEngine
{
    public string Id => "fakecloud";
    public string Title => "FakeCloud";
    public IReadOnlyList<EngineVoice> Voices() => [new("r1", "Rachel", "English"), new("a1", "Adam", "English")];
    public ConcurrentQueue<VoiceAlias> Used { get; } = new();

    public Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        if (text.Contains("boom", StringComparison.Ordinal)) throw new InvalidOperationException("Your key has no credits left.");
        Used.Enqueue(voice);
        return Task.FromResult(new SpeechAudio(Encoding.UTF8.GetBytes(text), 22050, 1, 16));
    }
}

/// <summary>Speech in recipes: Speak text's options, any service's voice for one line, the new Voice triggers and their filters.</summary>
public class VoiceRecipeTests
{
    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(10);
        }
    }

    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeService Cloud = new();
        public readonly FakeOutput Output = new();
        public readonly ConcurrentQueue<ShowEvent> Events = new();
        readonly IDisposable _sub;

        public Setup(bool autoFinish = false)
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.AddEngine(Cloud);
            Output.AutoFinish = autoFinish;
            Host.Speech.Output = Output;
            _sub = Host.Bus.Subscribe("test", (ev, _) => { if (ev.Source == "cuetra" && ev.Type.StartsWith("voice.")) Events.Enqueue(ev); return Task.CompletedTask; });
        }

        public int Count(string type) => Events.Count(e => e.Type == type);

        public async Task<(bool Ok, string Log)> Run(params Step[] steps)
        {
            Host.Runtime.Load([new Recipe { Id = "v", Name = "Voice", Steps = steps.ToList() }]);
            var result = await Host.Runtime.RunAsync("v", new() { ["user"] = "Mia", ["platform"] = "twitch" }, simulated: false);
            return (result.Success, string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message)));
        }

        public async ValueTask DisposeAsync()
        {
            _sub.Dispose();
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static Step Speak(string text, params (string K, string V)[] more)
    {
        var s = new Step { Kind = "tts.speak", Args = { ["text"] = text } };
        foreach (var (k, v) in more) s.Args[k] = v;
        return s;
    }

    [Fact]
    public async Task Go_next_jumps_the_line_and_interrupt_now_stops_what_is_speaking()
    {
        await using var s = new Setup();
        var q = s.Host.Speech;
        var first = q.Speak(new SpeechAsk("first"));
        await Until(() => s.Output.Played.Count == 1, "the first clip");
        q.Speak(new SpeechAsk("second"));
        q.Speak(new SpeechAsk("third"));
        q.Speak(new SpeechAsk("cut in", Priority: SpeechPriority.Next));
        s.Output.Last.Finish();
        await Until(() => s.Output.Played.Count == 2, "the next clip");
        Assert.Equal("cut in", s.Output.Last.Text);   // before second and third

        var urgent = q.Speak(new SpeechAsk("right now", Priority: SpeechPriority.Now));
        await Until(() => s.Output.Played.Count == 3, "the urgent clip");
        Assert.Equal("right now", s.Output.Last.Text);
        Assert.True(s.Output.Played.ElementAt(1).Stopped);   // "cut in" was cut off
        Assert.Equal(SpeechStatus.Done, first.Status);
        s.Output.AutoFinish = true;
        s.Output.Last.Finish();
        await Until(() => s.Output.Played.Count == 5, "the rest");
        Assert.Equal(["first", "cut in", "right now", "second", "third"], s.Output.Texts);
        await urgent.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Plays_on_picks_the_preview_output_or_a_device_and_pitch_adds_to_the_voice()
    {
        await using var s = new Setup(autoFinish: true);
        s.Host.Voices.SaveSettings(new VoiceSettings { OutputDevice = "Speakers", PreviewDevice = "Headphones" });
        var (ok, log) = await s.Run(
            Speak("to the stream", ("wait", "true")),
            Speak("in my ears", ("playOn", "Preview output"), ("pitch", "4"), ("wait", "true")),
            Speak("on the cable", ("playOn", "VB-Cable"), ("wait", "true")));
        Assert.True(ok, log);
        Assert.Equal(["Speakers", "Headphones", "VB-Cable"], s.Output.Played.Select(p => p.Device).ToArray());
        Assert.Equal(4, s.Engine.Made.Single(m => m.Text == "in my ears").Voice.Pitch);

        (ok, log) = await s.Run(Speak("nowhere", ("playOn", "Old Headset")));
        Assert.False(ok);
        Assert.Contains("there is no sound device called Old Headset", log);
    }

    [Fact]
    public async Task Any_service_voice_works_for_one_line_and_the_list_names_them_all()
    {
        await using var s = new Setup(autoFinish: true);
        s.Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        var names = s.Host.Speech.VoiceNames();
        Assert.Equal(SpeechQueue.DefaultVoiceName, names[0]);
        Assert.Equal(SpeechQueue.RandomVoiceName, names[1]);
        Assert.Equal("Plankton", names[2]);
        Assert.Contains("Windows \u00b7 Microsoft Zira Desktop", names);
        Assert.Contains("FakeCloud \u00b7 Rachel", names);
        Assert.True(names.ToList().IndexOf("Windows \u00b7 Microsoft David Desktop") < names.ToList().IndexOf("FakeCloud \u00b7 Adam"));   // Windows first

        var (ok, log) = await s.Run(Speak("hello", ("voice", "FakeCloud \u00b7 Rachel"), ("wait", "true")));
        Assert.True(ok, log);
        var used = Assert.Single(s.Cloud.Used);
        Assert.Equal("r1", used.EngineVoice);
        Assert.Empty(s.Host.Voices.All.Where(v => v.Name == "Rachel"));   // not saved as a voice

        (ok, log) = await s.Run(Speak("hello", ("voice", "Default voice"), ("wait", "true")));
        Assert.True(ok, log);
        (ok, log) = await s.Run(Speak("hello", ("voice", "FakeCloud \u00b7 Bella")));
        Assert.False(ok);
        Assert.Contains("FakeCloud has no voice called Bella.", log);
        (ok, log) = await s.Run(Speak("hello", ("voice", "Nowhere \u00b7 Joanna")));
        Assert.False(ok);
        Assert.Contains("Nowhere is not a voice service in Cuetra.", log);
    }

    [Fact]
    public async Task Skip_when_this_many_wait_does_not_queue_and_says_so()
    {
        await using var s = new Setup();
        s.Host.Speech.Speak(new SpeechAsk("one"));
        await Until(() => s.Output.Played.Count == 1, "the first clip");
        s.Host.Speech.Speak(new SpeechAsk("two"));
        s.Host.Speech.Speak(new SpeechAsk("three"));
        var (ok, log) = await s.Run(Speak("four", ("maxWaiting", "2")), new Step { Kind = "log", Args = { ["message"] = "skipped=%speechSkipped%" } });
        Assert.True(ok, log);
        Assert.Contains("skipped=True", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not queued, 2 already waiting", log);
        Assert.Equal(2, s.Host.Speech.Waiting);

        (ok, log) = await s.Run(Speak("four", ("priority", "shout")));
        Assert.False(ok);
        Assert.Contains("When should be one of wait in line, go next, interrupt now", log);
    }

    [Fact]
    public async Task Read_as_viewer_and_where_it_came_from_reach_the_queue_and_its_events()
    {
        await using var s = new Setup(autoFinish: true);
        var (ok, log) = await s.Run(Speak("hi", ("who", "Kai"), ("priority", "go next"), ("wait", "true")));
        Assert.True(ok, log);
        var m = Assert.Single(s.Host.Speech.Messages);
        Assert.Equal("Kai", m.Who);
        Assert.Equal(SpeechFrom.Recipe, m.From);
        await Until(() => s.Count(SpeechQueue.FinishedType) == 1, "finished");
        var started = s.Events.Single(e => e.Type == SpeechQueue.StartedType);
        Assert.Equal("Kai", started.Data["speechUser"]);
        Assert.Equal("recipe", started.Data["speechFrom"]);
    }

    [Fact]
    public async Task Queue_emptied_fires_once_when_the_last_message_ends()
    {
        await using var s = new Setup();
        s.Host.Speech.Speak(new SpeechAsk("one"));
        var b = s.Host.Speech.Speak(new SpeechAsk("two"));
        await Until(() => s.Output.Played.Count == 1, "one");
        Assert.Equal(0, s.Count(SpeechQueue.EmptiedType));   // two still waits
        s.Output.Last.Finish();
        await Until(() => s.Output.Played.Count == 2, "two");
        s.Output.Last.Finish();
        await b.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        await Until(() => s.Count(SpeechQueue.EmptiedType) == 1, "emptied");
        await Task.Delay(50);
        Assert.Equal(1, s.Count(SpeechQueue.EmptiedType));

        // Clearing what waits empties it too.
        s.Host.Speech.Speak(new SpeechAsk("three"));
        await Until(() => s.Output.Played.Count == 3, "three");
        s.Host.Speech.Speak(new SpeechAsk("four"));
        s.Host.Speech.ClearWaiting();
        s.Output.Last.Finish();
        await Until(() => s.Count(SpeechQueue.EmptiedType) == 2, "emptied again");
    }

    [Fact]
    public async Task Pause_and_resume_fire_their_triggers()
    {
        await using var s = new Setup(autoFinish: true);
        s.Host.Speech.Pause();
        s.Host.Speech.Resume();
        await Until(() => s.Count(SpeechQueue.PausedType) == 1 && s.Count(SpeechQueue.ResumedType) == 1, "paused and resumed");
        var paused = s.Events.Single(e => e.Type == SpeechQueue.PausedType);
        Assert.Equal(true, paused.Data["speechPaused"]);
    }

    [Fact]
    public async Task An_online_voice_that_fails_fires_voice_service_problem_but_Windows_does_not()
    {
        await using var s = new Setup(autoFinish: true);
        var bad = s.Host.Speech.Speak(new SpeechAsk("this goes boom", "FakeCloud \u00b7 Adam"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => bad.Spoken.WaitAsync(TimeSpan.FromSeconds(5)));
        await Until(() => s.Count(SpeechQueue.ServiceProblemType) == 1, "service problem");
        var problem = s.Events.Single(e => e.Type == SpeechQueue.ServiceProblemType);
        Assert.Equal("FakeCloud", problem.Data["voiceService"]);
        Assert.Equal("Your key has no credits left.", problem.Data["speechError"]);

        var windows = s.Host.Speech.Speak(new SpeechAsk("windows boom"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => windows.Spoken.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.Delay(50);
        Assert.Equal(1, s.Count(SpeechQueue.ServiceProblemType));
    }

    static ShowEvent SpeechEvent(string voice = "Plankton", string from = "recipe", string user = "Mia", string text = "hello there") => new()
    {
        Source = SpeechQueue.Source, Type = SpeechQueue.StartedType,
        Data = new Dictionary<string, object?> { ["speechVoice"] = voice, ["speechFrom"] = from, ["speechUser"] = user, ["speechText"] = text },
    };

    [Fact]
    public void Voice_triggers_filter_by_voice_source_viewer_and_words()
    {
        var bots = new HashSet<string>();
        TriggerMatcher.Verdict V(Trigger t, ShowEvent ev) => TriggerMatcher.Match(t, ev, bots).Verdict;
        Trigger T() => new() { Kind = TriggerKind.Event, Type = SpeechQueue.StartedType, Source = SpeechQueue.Source };

        Assert.Equal(TriggerMatcher.Verdict.Match, V(T(), SpeechEvent()));
        var voice = T(); voice.Voice = "plankton";
        Assert.Equal(TriggerMatcher.Verdict.Match, V(voice, SpeechEvent("Spongebob + Plankton")));
        Assert.Equal(TriggerMatcher.Verdict.Filtered, V(voice, SpeechEvent("Spongebob")));
        var from = T(); from.SpeechFrom = "ai reply, speak page";
        Assert.Equal(TriggerMatcher.Verdict.Match, V(from, SpeechEvent(from: "ai reply")));
        Assert.Equal(TriggerMatcher.Verdict.Filtered, V(from, SpeechEvent(from: "recipe")));
        var viewer = T(); viewer.Viewer = "@mia";
        Assert.Equal(TriggerMatcher.Verdict.Match, V(viewer, SpeechEvent()));
        Assert.Equal(TriggerMatcher.Verdict.Filtered, V(viewer, SpeechEvent(user: "Kai")));
        var words = T(); words.TextContains = "THERE";
        Assert.Equal(TriggerMatcher.Verdict.Match, V(words, SpeechEvent()));
        Assert.Equal(TriggerMatcher.Verdict.Filtered, V(words, SpeechEvent(text: "bye")));
    }

    [Fact]
    public void The_new_Voice_triggers_are_in_the_catalog_with_their_variables()
    {
        foreach (var type in new[] { SpeechQueue.SkippedType, SpeechQueue.EmptiedType, SpeechQueue.PausedType, SpeechQueue.ResumedType, SpeechQueue.ServiceProblemType })
        {
            var info = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = type, Source = SpeechQueue.Source });
            Assert.NotNull(info);
            Assert.Equal("Voice", info!.Group);
        }
        var skipped = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = SpeechQueue.SkippedType, Source = SpeechQueue.Source })!;
        Assert.Contains("speechRule", skipped.AllVariables);
        var problem = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = SpeechQueue.ServiceProblemType, Source = SpeechQueue.Source })!;
        Assert.Contains("voiceService", problem.AllVariables);
    }

    [Fact]
    public void Trigger_editor_shows_and_saves_the_voice_filters()
    {
        var choices = new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), MyVoices: ["Plankton", "Spongebob"]);
        var trigger = new Trigger { Kind = TriggerKind.Event, Type = SpeechQueue.FinishedType, Source = SpeechQueue.Source };
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), choices, isNew: true);
        Assert.True(editor.IsSpeechMessage);
        Assert.False(editor.HasViewer);   // no chat roles for speech
        Assert.True(editor.HasText);
        Assert.Equal(["Any voice", "Plankton", "Spongebob"], editor.SpeechVoices);
        editor.SpeechVoice = "Plankton";
        editor.SpeechFromName = "AI replies";
        editor.Viewer = "@Kai";
        editor.TextContains = "hello";
        editor.Ok.Execute(null);
        Assert.True(editor.Accepted, editor.Error);
        var saved = editor.Result!;
        Assert.Equal("Plankton", saved.Voice);
        Assert.Equal(SpeechFrom.Ai, saved.SpeechFrom);
        Assert.Equal("Kai", saved.Viewer);
        Assert.Equal("hello", saved.TextContains);

        var again = new TriggerEditorDialog(saved, Catalog.TriggerFor(saved), choices, isNew: false);
        Assert.Equal("Plankton", again.SpeechVoice);
        Assert.Equal("AI replies", again.SpeechFromName);

        var emptied = new Trigger { Kind = TriggerKind.Event, Type = SpeechQueue.EmptiedType, Source = SpeechQueue.Source };
        Assert.False(new TriggerEditorDialog(emptied, Catalog.TriggerFor(emptied), choices, isNew: true).IsSpeechMessage);
    }

    [Fact]
    public void Speak_text_picks_its_voice_and_output_from_lists()
    {
        var choices = new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
            Voices: ["Default voice", "Plankton", "Windows \u00b7 Microsoft Zira Desktop"], Devices: ["Stream output", "Preview output", "VB-Cable"]);
        var dlg = new StepEditorDialog(Catalog.Step("tts.speak")!, new Step { Kind = "tts.speak", Args = { ["voice"] = "Gone voice" } }, choices,
            Cuetra.Core.Recipes.Steps.StepRegistry.CreateDefault(), isNew: true);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);
        Assert.True(F("voice").IsPickList);
        Assert.False(F("voice").IsPlain);
        Assert.Contains("Gone voice", F("voice").Choices);   // a voice since removed still shows
        Assert.Equal("Gone voice", F("voice").PickedChoice);
        F("voice").PickedChoice = "Default voice";
        Assert.Equal("", F("voice").Value);   // the first item saves as empty
        F("voice").PickedChoice = "Plankton";
        Assert.Equal("Plankton", F("voice").Value);
        Assert.Equal("Stream output", F("playOn").PickedChoice);
        Assert.Equal(["Stream output", "Preview output", "VB-Cable"], F("playOn").Choices);
        Assert.Equal("Voice", Catalog.Step("tts.speak")!.Category);
    }
}
