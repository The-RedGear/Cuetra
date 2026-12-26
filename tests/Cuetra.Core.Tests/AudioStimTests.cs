using System.Collections.Concurrent;
using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Voice > Sounds as Yaploq's Audio Stims: files with their own volume and odds, pauses, a device per
/// sound, words a sound replaces, Sound played triggers, and Play voice sound steps from before Play sound took them over.
/// </summary>
public class AudioStimTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly ConcurrentQueue<ShowEvent> Events = new();
        readonly IDisposable _sub;

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.Output = Output;
            _sub = Host.Bus.Subscribe("test", (ev, _) => { if (ev.Type.StartsWith("voice.sound")) Events.Enqueue(ev); return Task.CompletedTask; });
            Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        }

        /// <summary>A WAV whose samples spell the text, so the fake output shows which file played.</summary>
        public string Wav(string name, string text)
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            File.WriteAllBytes(path, new SpeechAudio(Encoding.ASCII.GetBytes(text), 22050, 1, 16).ToWav());
            return path;
        }

        public async Task<SpeechMessage> Say(string text, string? who = null)
        {
            var m = Host.Speech.Speak(new SpeechAsk(text, Who: who));
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
            return m;
        }

        public async ValueTask DisposeAsync()
        {
            _sub.Dispose();
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(10);
        }
    }

    [Fact]
    public void Sounds_saved_as_plain_paths_still_load_and_save_with_their_settings()
    {
        using var temp = new TempUserData();
        var folder = Path.Combine(temp.Paths.Root, "Voice");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "voices.json"), """{ "Voices": [], "Sounds": [ { "Id": "s1", "Name": "boom", "Files": [ "C:\\Sounds\\boom.wav" ] } ] }""");
        var store = new VoiceStore(folder, new Activity.ActivityLog());
        var boom = Assert.Single(store.Sounds);
        Assert.Equal(@"C:\Sounds\boom.wav", boom.Files.Single().Path);
        Assert.Equal((100, 1, true), (boom.Files[0].Volume, boom.Files[0].Weight, boom.Files[0].Enabled));
        boom.Files[0].Weight = 3;
        store.SaveSound(boom);
        Assert.Equal(3, new VoiceStore(folder, new Activity.ActivityLog()).Sounds.Single().Files[0].Weight);
    }

    [Fact]
    public void Sound_settings_that_cannot_work_are_refused_with_the_reason()
    {
        using var temp = new TempUserData();
        var store = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        store.SaveSound(new VoiceSound { Name = "quack", Files = ["a.wav"], CensorWords = ["darn"] });
        string Why(VoiceSound s) => Assert.Throws<InvalidOperationException>(() => store.SaveSound(s)).Message;
        Assert.Contains("The sound quack already replaces \"DARN\"", Why(new VoiceSound { Name = "honk", Files = ["b.wav"], CensorWords = ["DARN"] }));
        Assert.Contains("how often goes from 1 to 100", Why(new VoiceSound { Name = "honk", Files = [new SoundFile { Path = "b.wav", Weight = 0 }] }));
        Assert.Contains("A pause goes from 0.1 to 60 seconds", Why(new VoiceSound { Name = "honk", Mode = SoundMode.Pause, PauseSeconds = 90 }));
        Assert.Contains("Turn on at least one file", Why(new VoiceSound { Name = "honk", Files = [new SoundFile { Path = "b.wav", Enabled = false }] }));
        store.SaveSound(new VoiceSound { Name = "hush", Mode = SoundMode.Pause, PauseSeconds = 0.5 });   // a pause needs no file
    }

    [Fact]
    public async Task Files_are_picked_by_weight_and_off_ones_never_play()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound
        {
            Name = "boom",
            Files = [new SoundFile { Path = s.Wav("a.wav", "AA"), Weight = 1 }, new SoundFile { Path = s.Wav("b.wav", "BB"), Weight = 3 }, new SoundFile { Path = s.Wav("c.wav", "CC"), Enabled = false }],
        });
        var sound = s.Host.Voices.FindSound("boom")!;
        var picks = Enumerable.Range(0, 800).Select(_ => Path.GetFileName(s.Host.Speech.LoadSound(sound, forViewer: false).File)).ToList();
        Assert.DoesNotContain("c.wav", picks);
        Assert.InRange(picks.Count(p => p == "b.wav"), 520, 680);   // about three in four
    }

    [Fact]
    public async Task A_pause_keeps_quiet_and_the_viewer_modes_depend_on_who_is_read()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "hush", Mode = SoundMode.Pause, PauseSeconds = 0.5 });
        s.Host.Voices.SaveSound(new VoiceSound { Name = "ding", Files = [s.Wav("ding.wav", "DING")], Mode = SoundMode.PauseWithoutViewer, PauseSeconds = 0.2 });
        var m = await s.Say("wait [hush] go");
        Assert.True(m.Parts[1].IsPause);
        Assert.Equal(0.5, m.Parts[1].Recording!.Duration.TotalSeconds, 2);
        Assert.Equal("", m.Parts[1].SoundFile);

        var alert = await s.Say("new follower [ding]");
        Assert.True(alert.Parts[1].IsPause);   // no viewer: a pause
        var chat = await s.Say("hello [ding]", who: "Mia");
        Assert.False(chat.Parts[1].IsPause);   // a viewer's message: the sound
        Assert.Contains("DING", s.Output.Texts);
    }

    [Fact]
    public async Task Words_a_sound_replaces_play_it_in_anything_read_aloud()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "quack", Files = [s.Wav("q.wav", "QUAK")], CensorWords = ["darn", "dang it"] });
        var m = await s.Say("oh Darn, that is dang it [Plankton] darnation");
        Assert.Equal(["oh", "QUAK", ", that is", "QUAK", "darnation"], s.Output.Texts);   // whole words only
        Assert.DoesNotContain("darn", m.Text.Replace("darnation", ""), StringComparison.OrdinalIgnoreCase);   // the queue never shows the word
    }

    [Fact]
    public async Task A_sound_with_its_own_device_plays_there()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "horn", Files = [s.Wav("h.wav", "HORN")], Device = "VB-Cable" });
        await s.Say("hi [horn]");
        Assert.Null(s.Output.Played.First().Device);
        Assert.Equal("VB-Cable", s.Output.Played.Last().Device);
    }

    [Fact]
    public async Task Sounds_fire_their_triggers_and_replays_are_left_out_unless_asked()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "boom", Files = [s.Wav("boom.wav", "BOOM")] });
        var lost = s.Wav("lost.wav", "LOST");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "gone", Files = [lost] });
        File.Delete(lost);
        var m = await s.Say("nice [boom] and [gone]", who: "Mia");
        Assert.Equal(SpeechStatus.Done, m.Status);   // the missing one did not stop the message
        await Until(() => s.Events.Count >= 3, "sound events");
        var started = s.Events.Single(e => e.Type == SpeechQueue.SoundStartedType);
        Assert.Equal(("boom", "Mia"), (started.Data["soundName"], started.Data["speechUser"]));
        Assert.EndsWith("boom.wav", (string)started.Data["soundFile"]!);
        Assert.Contains(s.Events, e => e.Type == SpeechQueue.SoundFinishedType);
        var failed = s.Events.Single(e => e.Type == SpeechQueue.SoundFailedType);
        Assert.Contains("could not find its file (lost.wav)", (string)failed.Data["soundError"]!);

        var onlyBoom = new Trigger { Kind = TriggerKind.Event, Source = SpeechQueue.Source, Type = SpeechQueue.SoundStartedType, Voice = "[boom]" };
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(onlyBoom, started, new HashSet<string>()).Verdict);
        var other = started with { Data = new Dictionary<string, object?>(started.Data) { ["soundName"] = "honk" } };
        Assert.Equal("not the [boom] sound", TriggerMatcher.Match(onlyBoom, other, new HashSet<string>()).Reason);
        var replay = started with { Data = new Dictionary<string, object?>(started.Data) { ["speechFrom"] = SpeechFrom.Replay } };
        Assert.Equal("a replay", TriggerMatcher.Match(onlyBoom, replay, new HashSet<string>()).Reason);
        onlyBoom.SpeechFrom = SpeechFrom.Replay;
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(onlyBoom, replay, new HashSet<string>()).Verdict);
        Assert.NotNull(Catalog.TriggerFor(onlyBoom));
    }

    [Fact]
    public async Task Play_voice_sound_queues_it_or_plays_it_right_away()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "boom", Files = [s.Wav("boom.wav", "BOOM")] });
        async Task<(bool Ok, string Log)> Run(params (string K, string V)[] args)
        {
            var step = new Step { Kind = "tts.sound" };
            foreach (var (k, v) in args) step.Args[k] = v;
            s.Host.Runtime.Load([new Recipe { Id = "p", Name = "Boom", Steps = { step, new Step { Kind = "log", Args = { ["message"] = "FILE %soundPath% ID %speechId%" } } } }]);
            var r = await s.Host.Runtime.RunAsync("p", new() { ["user"] = "Mia" }, simulated: false);
            return (r.Success, string.Join("\n", s.Host.Activity.Snapshot().Select(e => e.Message)));
        }
        var (ok, log) = await Run(("sound", "[boom]"), ("wait", "true"));
        Assert.True(ok, log);
        var queued = s.Host.Speech.Messages.First();
        Assert.Equal("boom", queued.Parts.Single().Sound!.Name);
        Assert.Contains($"ID {queued.Id}", log);

        (ok, log) = await Run(("sound", "boom"), ("when", "right now"), ("wait", "true"), ("playOn", "Headphones"));
        Assert.True(ok, log);
        Assert.Contains(Path.Combine(s.Temp.Paths.Root, "boom.wav"), log);
        Assert.Equal("Headphones", s.Output.Last.Device);
        Assert.Single(s.Host.Speech.Messages);   // not queued

        (ok, log) = await Run(("sound", "bang"));
        Assert.False(ok);
        Assert.Contains("there is no sound called bang. Your sounds: boom.", log);
    }

    [Fact]
    public async Task The_sound_editor_saves_files_odds_modes_devices_and_words_and_trigger_editors_list_sounds()
    {
        await using var s = new Setup();
        var ui = new FakeShell();
        var page = new VoiceSoundsPage(s.Host, ui);
        ui.NextOpenPath = s.Wav("boom.wav", "BOOM");
        ui.Answers.Enqueue(d =>
        {
            var e = (SoundEditorDialog)d;
            e.AddFile.Execute(null);
            e.Files[0].Weight = 4;
            e.Files[0].Volume = 70;
            e.ModeIndex = 2;
            e.PauseSeconds = "abc";
            e.Ok.Execute(null);
            Assert.Contains("how long the pause is", e.Error);
            e.PauseSeconds = "0.5";
            e.Device = "VB-Cable";
            e.Words = "darn, heck\nshoot";
            e.Ok.Execute(null);
        });
        page.Add.Execute(null);
        var saved = s.Host.Voices.FindSound("boom")!;
        Assert.Equal((4, 70), (saved.Files[0].Weight, saved.Files[0].Volume));
        Assert.Equal((SoundMode.PauseWithoutViewer, 0.5, "VB-Cable"), (saved.Mode, saved.PauseSeconds, saved.Device));
        Assert.Equal(["darn", "heck", "shoot"], saved.CensorWords);
        Assert.Equal("boom.wav · replaces 3 words", page.Rows.Single().FilesText);

        var choices = new EditorChoices([], [], [], MyVoices: ["Plankton"], Sounds: ["boom"]);
        var editor = new TriggerEditorDialog(new Trigger { Kind = TriggerKind.Event, Source = SpeechQueue.Source, Type = SpeechQueue.SoundStartedType }, null, choices, isNew: true);
        Assert.Equal(("Sound", "Any sound"), (editor.SpeechVoiceLabel, editor.SpeechVoice));
        Assert.Equal(["Any sound", "boom"], editor.SpeechVoices);
        editor.Type = SpeechQueue.StartedType;
        Assert.Equal(["Any voice", "Plankton"], editor.SpeechVoices);
    }
}
