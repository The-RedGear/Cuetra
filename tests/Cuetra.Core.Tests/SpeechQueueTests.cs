using System.Collections.Concurrent;
using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>A speech engine that "says" text by putting its letters in the audio, and can be held or made to fail.</summary>
sealed class FakeVoices : ISpeechEngine
{
    readonly ConcurrentDictionary<string, TaskCompletionSource> _holds = new();
    int _running;

    public string Id => VoiceAlias.WindowsEngineId;
    public string Title => "Windows";
    public List<EngineVoice> Installed { get; } = [new("david", "Microsoft David Desktop", "English"), new("zira", "Microsoft Zira Desktop", "English")];
    public ConcurrentQueue<(string Text, VoiceAlias Voice)> Made { get; } = new();
    /// <summary>Texts whose audio has started being made, even if that is still held.</summary>
    public ConcurrentQueue<string> Started { get; } = new();
    public int MostAtOnce;

    public IReadOnlyList<EngineVoice> Voices() => Installed;

    /// <summary>Holds making audio for text containing this until Release.</summary>
    public void Hold(string text) => _holds[text] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Release(string text) { if (_holds.TryRemove(text, out var t)) t.TrySetResult(); }

    public async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var now = Interlocked.Increment(ref _running);
        lock (Made) MostAtOnce = Math.Max(MostAtOnce, now);
        Started.Enqueue(text);
        try
        {
            foreach (var (key, hold) in _holds)
                if (text.Contains(key, StringComparison.Ordinal)) await hold.Task.WaitAsync(ct);
            if (text.Contains("boom", StringComparison.Ordinal)) throw new InvalidOperationException("The voice service is down.");
            Made.Enqueue((text, voice));
            return new SpeechAudio(Encoding.UTF8.GetBytes(text), 22050, 1, 16);
        }
        finally { Interlocked.Decrement(ref _running); }
    }
}

/// <summary>An audio output that records what it played. Each clip waits until Finish (or AutoFinish).</summary>
sealed class FakeOutput : IAudioOutput
{
    public bool AutoFinish { get; set; }
    /// <summary>Stop wakes the player on the same thread, the way some audio devices report the end.</summary>
    public bool StopWakesAtOnce { get; set; }
    public ConcurrentQueue<FakePlay> Played { get; } = new();
    /// <summary>The audio itself, in the order it played.</summary>
    public ConcurrentQueue<SpeechAudio> Audio { get; } = new();
    public List<string> DeviceNames { get; } = ["Speakers", "Headphones", "VB-Cable"];

    public IReadOnlyList<string> Devices() => DeviceNames;

    public IPlayback Play(SpeechAudio audio, string? device, int volume)
    {
        var p = new FakePlay(Encoding.UTF8.GetString(audio.Pcm), device, volume, StopWakesAtOnce);
        Audio.Enqueue(audio);
        Played.Enqueue(p);
        if (AutoFinish) p.Finish();
        return p;
    }

    public FakePlay Last => Played.Last();
    public IReadOnlyList<string> Texts => Played.Select(p => p.Text).ToList();
}

sealed class FakePlay(string text, string? device, int volume, bool wakesAtOnce = false) : IPlayback
{
    readonly TaskCompletionSource _done = new(wakesAtOnce ? TaskCreationOptions.None : TaskCreationOptions.RunContinuationsAsynchronously);
    public string Text { get; } = text;
    public string? Device { get; } = device;
    public int Volume { get; } = volume;
    public bool Paused { get; private set; }
    public bool Stopped { get; private set; }
    public Task Finished => _done.Task;
    public void Finish() => _done.TrySetResult();
    public void Pause() => Paused = true;
    public void Resume() => Paused = false;
    public void Stop() { Stopped = true; _done.TrySetResult(); }
    public void Dispose() { }
}

/// <summary>The speech queue on the Voice page: order, voices and tags, controls, failures, replay, preview and outputs.</summary>
public class SpeechQueueTests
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

    /// <summary>A text file as OBS would read it; null while it is missing or being swapped.</summary>
    static (ShowHost Host, FakeVoices Engine, FakeOutput Output) Make(TempUserData temp)
    {
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var engine = new FakeVoices();
        var output = new FakeOutput();
        host.Speech.AddEngine(engine);
        host.Speech.Output = output;
        return (host, engine, output);
    }

    static VoiceAlias Voice(string name, string engineVoice = "david", bool enabled = true) =>
        new() { Name = name, EngineVoice = engineVoice, Enabled = enabled, Color = "#3FA36B" };

    [Fact]
    public async Task Messages_play_one_at_a_time_in_order_while_audio_is_made_ahead_two_at_a_time()
    {
        using var temp = new TempUserData();
        var (host, engine, output) = Make(temp);
        await using var _ = host;
        var a = host.Speech.Speak(new SpeechAsk("first", Who: "Mia", Platform: "twitch"));
        var b = host.Speech.Speak(new SpeechAsk("second"));
        var c = host.Speech.Speak(new SpeechAsk("third"));
        var d = host.Speech.Speak(new SpeechAsk("fourth"));
        await Until(() => output.Played.Count == 1, "the first clip to play");
        await Until(() => engine.Made.Count == 4, "all audio to be made ahead");
        Assert.True(engine.MostAtOnce <= 2, $"made {engine.MostAtOnce} at once");
        Assert.Equal(SpeechStatus.Speaking, a.Status);
        Assert.Equal(3, host.Speech.Waiting);
        Assert.Equal(["first"], output.Texts);   // nothing talks over the first
        for (var n = 1; n <= 4; n++)
        {
            await Until(() => output.Played.Count == n, $"clip {n}");
            output.Last.Finish();
        }
        await d.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["first", "second", "third", "fourth"], output.Texts);
        Assert.All(new[] { a, b, c, d }, m => Assert.Equal(SpeechStatus.Done, m.Status));
        Assert.Equal(d.Id, host.Speech.Messages[0].Id);   // newest first
        Assert.Equal("Microsoft David Desktop", a.Parts[0].Voice.Name);   // no voices saved: the first Windows voice
        Assert.Equal("the Windows default voice", a.Parts[0].Why);
    }

    [Fact]
    public async Task Voice_tags_switch_voices_and_unknown_or_off_ones_stay_in_the_text()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = true;
        host.Voices.Save(Voice("Narrator"));
        host.Voices.Save(Voice("Plankton", "zira"));
        host.Voices.Save(Voice("Spongebob", "zira"));
        host.Voices.Save(Voice("Secret", "zira", enabled: false));
        var m = host.Speech.Speak(new SpeechAsk("Hi [Plank] I am tiny [Spongebob] hello [Nobody] there [Secret] shh [ ] [Sp] ok"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Collection(m.Parts,
            p => { Assert.Equal("Narrator", p.Voice.Name); Assert.Equal("Hi", p.Text); Assert.Equal("the default voice", p.Why); },
            p => { Assert.Equal("Plankton", p.Voice.Name); Assert.Equal("I am tiny", p.Text); Assert.Equal("the [Plank] tag", p.Why); },
            p => { Assert.Equal("Spongebob", p.Voice.Name); Assert.Equal("hello [Nobody] there [Secret] shh [ ] [Sp] ok", p.Text); });
        Assert.Equal("Narrator + Plankton + Spongebob", m.Voices);
        Assert.Equal(["Hi", "I am tiny", "hello [Nobody] there [Secret] shh [ ] [Sp] ok"], output.Texts);

        // A tag on its own says nothing; a message with only tags is refused.
        var ex = Assert.Throws<InvalidOperationException>(() => host.Speech.Speak(new SpeechAsk("[Plankton]")));
        Assert.Contains("nothing to say", ex.Message);
        // A voice that is off for chat can still be asked for by a step.
        var secret = host.Speech.Speak(new SpeechAsk("quiet one", Voice: "secret"));
        Assert.Equal("Secret", secret.Parts[0].Voice.Name);
    }

    [Fact]
    public void Tags_split_into_at_most_fifty_parts()
    {
        var a = new VoiceAlias { Id = "a", Name = "Ann" };
        var b = new VoiceAlias { Id = "b", Name = "Bob" };
        var text = string.Concat(Enumerable.Range(0, 80).Select(i => (i % 2 == 0 ? "[Ann] " : "[Bob] ") + "w" + i + " "));
        var parts = VoiceTags.Split(text, a, "start", [a, b]);
        Assert.Equal(VoiceTags.MaxParts, parts.Count);
        Assert.EndsWith("w79", parts[^1].Text);   // the rest stays in the last part, nothing dropped
        Assert.Null(VoiceTags.Match("an", [a, b]));   // two letters is too short to guess
        Assert.Equal(a, VoiceTags.Match("ANN", [a, b]));
    }

    [Fact]
    public async Task Skip_is_a_skip_even_when_the_sound_reports_its_end_at_once()
    {
        // Skip stopped the sound before it cancelled the message, so a player woken by the stop saw a
        // sound that ended by itself: the message counted as done and its next part played.
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.StopWakesAtOnce = true;
        var q = host.Speech;
        var one = q.Speak(new SpeechAsk("one"));
        await Until(() => output.Played.Count == 1, "one to play");
        await Task.Delay(200);   // the player is now waiting for the sound to end
        Assert.True(q.Skip());
        await one.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SpeechStatus.Skipped, one.Status);
        Assert.Single(output.Played);
    }

    [Fact]
    public async Task Pause_resume_pause_after_this_skip_clear_and_stop_all()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        var q = host.Speech;
        var one = q.Speak(new SpeechAsk("one"));
        var two = q.Speak(new SpeechAsk("two"));
        await Until(() => output.Played.Count == 1, "one to play");

        q.Pause();
        Assert.True(output.Last.Paused);
        Assert.True(q.IsPaused);
        q.Resume();
        Assert.False(output.Last.Paused);   // goes on from the same spot, the same clip

        q.PauseAfterCurrent();
        output.Last.Finish();
        await one.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        await Until(() => q.IsPaused, "the pause after one");
        await Task.Delay(50);
        Assert.Single(output.Played);   // two waits
        q.Resume();
        await Until(() => output.Played.Count == 2, "two to play");

        Assert.True(q.Skip());
        await two.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SpeechStatus.Skipped, two.Status);
        Assert.True(output.Last.Stopped);

        q.Pause();
        var three = q.Speak(new SpeechAsk("three"));
        var four = q.Speak(new SpeechAsk("four"));
        Assert.Equal(2, q.ClearWaiting());
        Assert.Equal(SpeechStatus.Cleared, three.Status);
        Assert.Equal(SpeechStatus.Cleared, four.Status);
        q.Resume();
        var five = q.Speak(new SpeechAsk("five"));
        q.Speak(new SpeechAsk("six"));
        await Until(() => output.Played.Count == 3, "five to play");
        q.StopAll();
        await five.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.Equal(["one", "two", "five"], output.Texts);
        Assert.Equal(0, q.Waiting);
    }

    [Fact]
    public async Task A_failure_says_why_fires_its_trigger_and_the_queue_carries_on()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = true;
        var events = new ConcurrentQueue<ShowEvent>();
        using var sub = host.Bus.Subscribe("test", (ev, _) => { if (ev.Source == "cuetra" && ev.Type.StartsWith("voice.")) events.Enqueue(ev); return Task.CompletedTask; });
        var bad = host.Speech.Speak(new SpeechAsk("this goes boom", Who: "Mia"));
        var good = host.Speech.Speak(new SpeechAsk("still here"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => bad.Spoken.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("The voice service is down.", ex.Message);
        await good.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SpeechStatus.Failed, bad.Status);
        Assert.Equal("The voice service is down.", bad.Error);
        Assert.Equal(["still here"], output.Texts);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Could not say \"this goes boom\": The voice service is down."));
        await Until(() => events.Any(e => e.Type == SpeechQueue.FinishedType), "the finished event");
        var failed = Assert.Single(events, e => e.Type == SpeechQueue.FailedType);
        Assert.Equal("Mia", failed.Data["speechUser"]);
        Assert.Equal("The voice service is down.", failed.Data["speechError"]);
        Assert.Equal(2, events.Count(e => e.Type == SpeechQueue.QueuedType));
        Assert.Single(events, e => e.Type == SpeechQueue.StartedType && (string?)e.Data["speechText"] == "still here");
    }

    [Fact]
    public async Task Replay_uses_the_recording_and_save_writes_a_wave_file()
    {
        using var temp = new TempUserData();
        var (host, engine, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = true;
        host.Voices.Save(Voice("Ann"));
        host.Voices.Save(Voice("Bob", "zira"));
        var m = host.Speech.Speak(new SpeechAsk("[Ann] hello [Bob] there"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(m.CanReplay);
        var again = host.Speech.Replay(m.Id);
        await again.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, engine.Made.Count);   // not made again
        Assert.Equal(["hello", "there", "hello", "there"], output.Texts);
        Assert.Equal(m.Id, again.ReplayOf);
        for (var i = 0; i < 100 && host.Speech.Messages.Count > 1; i++) await Task.Delay(20);
        Assert.Equal(m.Id, Assert.Single(host.Speech.Messages).Id);   // no second copy in the history
        Assert.True(m.CanReplay);

        var path = Path.Combine(temp.Paths.Root, "out", "saved.wav");
        host.Speech.SaveAudio(m.Id, path);
        var wav = File.ReadAllBytes(path);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("hellothere", Encoding.UTF8.GetString(wav, 44, wav.Length - 44));

        host.Speech.Pause();
        var waiting = host.Speech.Speak(new SpeechAsk("not yet"));
        Assert.Contains("audio is gone", Assert.Throws<InvalidOperationException>(() => host.Speech.Replay(waiting.Id)).Message);
    }

    [Fact]
    public async Task Preview_plays_on_the_preview_device_and_never_joins_the_queue()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = true;
        host.Voices.SaveSettings(new VoiceSettings { OutputDevice = "VB-Cable", PreviewDevice = "Headphones", Volume = 50 });
        var v = host.Voices.Save(Voice("Ann"));
        await host.Speech.PreviewAsync(v, "testing");
        Assert.Equal("Headphones", output.Last.Device);
        Assert.Equal(50, output.Last.Volume);
        Assert.Empty(host.Speech.Messages);

        var loud = v.Copy(); loud.Volume = 80; loud.Output = "Speakers";
        host.Voices.Save(loud);
        var m = host.Speech.Speak(new SpeechAsk("live"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Speakers", output.Last.Device);   // the voice's own device wins
        Assert.Equal(40, output.Last.Volume);           // 80% of 50%
    }

    [Fact]
    public async Task Captions_data_events_and_text_files_follow_what_is_said()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        var text = Path.Combine(temp.Paths.Overlays, "Text");
        var m = host.Speech.Speak(new SpeechAsk("good game everyone", Who: "Mia"));
        await Until(() => output.Played.Count == 1, "it to play");
        await Until(() => LiveFile.Read(Path.Combine(text, SpeechOutputs.NowSpeakingFile)) == "good game everyone", "now-speaking.txt");
        await Until(() => LiveFile.Read(Path.Combine(text, SpeechOutputs.SpeakerFile)) == "Mia", "speaker.txt");
        var json = Encoding.UTF8.GetString(host.Overlay.Route("GET /voice.json HTTP/1.1").Body);
        Assert.Contains("\"speaking\":true", json);
        Assert.Contains("\"user\":\"Mia\"", json);
        Assert.Contains("Cuetra captions", Encoding.UTF8.GetString(host.Overlay.Route("GET /voice/captions HTTP/1.1").Body));
        Assert.Contains("\"speech\"", Encoding.UTF8.GetString(host.Overlay.Route("GET /events?after=0 HTTP/1.1").Body));

        output.Last.Finish();
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        await Until(() => LiveFile.Read(Path.Combine(text, SpeechOutputs.NowSpeakingFile)) == "", "the file to empty");
        await Until(() => LiveFile.Read(Path.Combine(text, SpeechOutputs.SpeakerFile)) == "", "speaker.txt to empty");
    }

    [Fact]
    public async Task Voices_are_checked_saved_and_read_back_and_a_broken_file_is_never_written_over()
    {
        using var temp = new TempUserData();
        await using (var host = new ShowHost(temp.Paths, writeLogFiles: false))
        {
            var a = host.Voices.Save(Voice(" Plankton "));
            Assert.Equal("Plankton", a.Name);
            Assert.Equal(a.Id, host.Voices.Default!.Id);   // the first voice becomes the default
            Assert.Contains("already a voice called Plankton", Assert.Throws<InvalidOperationException>(() => host.Voices.Save(Voice("plankton"))).Message);
            Assert.Contains("[ or ]", Assert.Throws<InvalidOperationException>(() => host.Voices.Save(Voice("Pl[an]k"))).Message);
            Assert.Contains("Pick which voice", Assert.Throws<InvalidOperationException>(() => host.Voices.Save(Voice("Empty", ""))).Message);
            var b = host.Voices.Save(Voice("Bob", "zira"));
            host.Voices.SetDefault(b.Id);
        }
        await using (var host = new ShowHost(temp.Paths, writeLogFiles: false))
        {
            Assert.Equal(["Plankton", "Bob"], host.Voices.All.Select(v => v.Name));
            Assert.Equal("Bob", host.Voices.Default!.Name);
        }
        var file = Path.Combine(temp.Paths.Voice, VoiceStore.FileName);
        File.WriteAllText(file, "{ not json");
        await using (var host = new ShowHost(temp.Paths, writeLogFiles: false))
        {
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Voice/voices.json could not be read"));
            Assert.Contains("not saved over it", Assert.Throws<InvalidOperationException>(() => host.Voices.Save(Voice("New"))).Message);
            Assert.Equal("{ not json", File.ReadAllText(file));
        }
    }

    [Fact]
    public async Task Speech_triggers_start_recipes_with_the_message()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = true;
        host.Runtime.Load([new Recipe
        {
            Id = "after", Name = "After speech",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = SpeechQueue.FinishedType } },
            Steps = { new Step { Kind = "log", Args = { ["message"] = "said %speechText% for %speechUser%" } } },
        }]);
        var m = host.Speech.Speak(new SpeechAsk("thanks for the raid", Who: "Mia"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("said thanks for the raid for Mia")), "the trigger to run");
        Assert.Contains(Catalog.Triggers, t => t.Type == SpeechQueue.StartedType && t.Group == "Voice");
    }
}
