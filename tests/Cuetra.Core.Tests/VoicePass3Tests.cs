using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Save speech to file, Wait for speech, random voices, all of Control speech, and the ready-made speech recipes.</summary>
public class VoicePass3Tests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeOutput Output = new();

        public Setup(bool autoFinish = true)
        {
            Output.AutoFinish = autoFinish;
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.Output = Output;
            Plankton = Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
            Squidward = Host.Voices.Save(new VoiceAlias { Name = "Squidward", EngineVoice = "david" });
        }

        public VoiceAlias Plankton { get; }
        public VoiceAlias Squidward { get; }

        /// <summary>Runs the steps, then logs the asked variables as VARS name=value|...</summary>
        public async Task<(bool Ok, string Log, string Vars)> Run(Dictionary<string, object?>? vars, string[] show, params Step[] steps)
        {
            var tag = Guid.NewGuid().ToString("N")[..6];
            var all = steps.Append(new Step { Kind = "log", Args = { ["message"] = $"VARS{tag} " + string.Join("|", show.Select(v => $"{v}=%{v}%")) } }).ToList();
            Host.Runtime.Load([new Recipe { Id = "v", Name = "Voice", Steps = all }]);
            var result = await Host.Runtime.RunAsync("v", vars ?? new(), simulated: false);
            var messages = Host.Activity.Snapshot().Select(e => e.Message).ToList();
            return (result.Success, string.Join("\n", messages), messages.LastOrDefault(m => m.StartsWith("VARS" + tag))?[(11)..] ?? "");
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static Step S(string kind, params (string K, string V)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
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
    public void Clips_in_different_formats_join_into_one_16_bit_clip()
    {
        // 0.1 s of 8-bit stereo at 11025 and 0.1 s of 16-bit mono at 22050.
        var eight = new SpeechAudio(Enumerable.Repeat((byte)200, 1102 * 2).ToArray(), 11025, 2, 8);
        var sixteen = new SpeechAudio(new byte[2205 * 2], 22050, 1, 16);
        var joined = SpeechAudio.Join([sixteen, eight]);
        Assert.Equal((22050, 1, 16), (joined.SampleRate, joined.Channels, joined.BitsPerSample));
        Assert.InRange(joined.Duration.TotalSeconds, 0.19, 0.21);
        var loud = BitConverter.ToInt16(joined.Pcm, joined.Pcm.Length - 2);
        Assert.InRange(loud, 18000, 20000);   // (200-128)/128 of full scale, kept through the change
        Assert.Equal(loud / 2, BitConverter.ToInt16(joined.WithVolume(50).Pcm, joined.Pcm.Length - 2));
        Assert.Throws<InvalidOperationException>(() => SpeechAudio.Join([]));
    }

    [Fact]
    public async Task Save_speech_to_file_makes_a_wav_with_voices_and_sounds_and_plays_nothing()
    {
        await using var s = new Setup();
        var pop = Path.Combine(s.Temp.Paths.Root, "pop.wav");
        File.WriteAllBytes(pop, new SpeechAudio(Encoding.ASCII.GetBytes("POPPOP"), 22050, 1, 16).ToWav());
        s.Host.Voices.SaveSound(new VoiceSound { Name = "pop", Files = [pop] });

        var (ok, log, vars) = await s.Run(null, ["speechFile", "speechSeconds"],
            S("tts.save", ("text", "[Squidward] hi there [pop] bye"), ("path", @"clips\hello")));
        Assert.True(ok, log);
        var file = Path.Combine(s.Temp.Paths.Files, "clips", "hello.wav");
        Assert.Contains($"speechFile={file}|", vars);
        var bytes = File.ReadAllBytes(file);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("hi therePOPPOPbye", Encoding.ASCII.GetString(bytes, 44, bytes.Length - 44));
        Assert.Empty(s.Output.Played);   // nothing was read aloud
        Assert.Empty(s.Host.Speech.Messages);
        Assert.All(s.Engine.Made, m => Assert.Equal("Squidward", m.Voice.Name));
        Assert.Contains(@"Saved speech to Files\clips\hello.wav", log);

        (ok, log, _) = await s.Run(null, [], S("tts.save", ("text", "hi"), ("path", Path.Combine(s.Temp.Paths.Root, "Voice", "x.wav"))));
        Assert.False(ok);
        Assert.Contains("recipes can only write to the Files and Overlays folders", log);
    }

    [Fact]
    public async Task Wait_for_speech_holds_until_said_or_gives_up()
    {
        await using var s = new Setup(autoFinish: false);
        var (ok, log, vars) = await s.Run(null, ["speechStatus", "speechTimedOut"],
            S("tts.speak", ("text", "first")), S("tts.wait", ("timeout", "1")));
        Assert.True(ok, log);
        Assert.Equal("speechStatus=timed out|speechTimedOut=true", vars);
        Assert.Contains("gave up after 1 s", log);

        var first = s.Host.Speech.Messages.Single();
        var waiting = s.Run(new() { ["speechId"] = first.Id }, ["speechStatus", "speechTimedOut"], S("tts.wait", ("timeout", "10")));
        await Until(() => s.Output.Played.Count == 1, "first plays");
        s.Output.Last.Finish();
        (ok, log, vars) = await waiting;
        Assert.True(ok, log);
        Assert.Equal("speechStatus=done|speechTimedOut=false", vars);

        s.Host.Speech.Speak(new SpeechAsk("second"));
        s.Host.Speech.Speak(new SpeechAsk("third"));
        waiting = s.Run(null, ["speechStatus"], S("tts.wait", ("until", "the queue is empty"), ("timeout", "10")));
        await Until(() => s.Output.Played.Count == 2, "second plays");
        s.Output.Last.Finish();
        await Until(() => s.Output.Played.Count == 3, "third plays");
        Assert.False(waiting.IsCompleted);
        s.Output.Last.Finish();
        (ok, log, vars) = await waiting;
        Assert.True(ok, log);
        Assert.Equal("speechStatus=done", vars);

        (ok, log, _) = await s.Run(null, [], S("tts.wait", ("message", "s999")));
        Assert.False(ok);
        Assert.Contains("message s999 is not in the speech queue", log);
    }

    [Fact]
    public async Task Control_speech_toggles_removes_replays_and_sets_the_volume()
    {
        await using var s = new Setup(autoFinish: false);
        var (ok, log, vars) = await s.Run(null, ["speechPaused"], S("tts.control", ("action", "toggle pause")));
        Assert.True(ok, log);
        Assert.Equal("speechPaused=true", vars);
        var one = s.Host.Speech.Speak(new SpeechAsk("one"));
        var two = s.Host.Speech.Speak(new SpeechAsk("two"));
        (ok, log, _) = await s.Run(new() { ["speechId"] = two.Id }, [], S("tts.control", ("action", "remove")));
        Assert.True(ok, log);
        Assert.Equal(SpeechStatus.Cleared, two.Status);
        (ok, log, vars) = await s.Run(null, ["speechPaused"], S("tts.control", ("action", "toggle pause")));
        Assert.Equal("speechPaused=false", vars);
        await Until(() => s.Output.Played.Count == 1, "one plays");
        s.Output.Last.Finish();
        await one.Spoken.WaitAsync(TimeSpan.FromSeconds(5));

        (ok, log, vars) = await s.Run(null, ["speechId"], S("tts.control", ("action", "replay last")));
        Assert.True(ok, log);
        var again = s.Host.Speech.Messages.First();
        Assert.Equal(one.Id, again.ReplayOf);
        Assert.Equal($"speechId={again.Id}", vars);

        (ok, log, _) = await s.Run(null, [], S("tts.control", ("action", "set volume"), ("level", "40")));
        Assert.True(ok, log);
        Assert.Equal(40, new VoiceStore(Path.Combine(s.Temp.Paths.Root, "Voice"), new Activity.ActivityLog()).Settings.Volume);   // saved
        (ok, log, _) = await s.Run(null, [], S("tts.control", ("action", "set volume"), ("level", "150")));
        Assert.False(ok);
        Assert.Contains("Speech volume goes from 0 to 100", log);
        (ok, log, _) = await s.Run(null, [], S("tts.control", ("action", "replay"), ("message", "nope")));
        Assert.False(ok);
        Assert.Contains("no longer in the history", log);
    }

    [Fact]
    public async Task Random_voice_picks_one_of_yours_that_is_on()
    {
        await using var s = new Setup();
        s.Plankton.Enabled = false;
        s.Host.Voices.Save(s.Plankton);
        Assert.Contains(SpeechQueue.RandomVoiceName, s.Host.Speech.VoiceNames());
        var m = s.Host.Speech.Speak(new SpeechAsk("hello", SpeechQueue.RandomVoiceName));
        Assert.Equal(("Squidward", "a random voice"), (m.Parts[0].Voice.Name, m.Parts[0].Why));
        s.Squidward.Enabled = false;
        s.Host.Voices.Save(s.Squidward);
        var ex = Assert.Throws<InvalidOperationException>(() => s.Host.Speech.Speak(new SpeechAsk("hello", "random")));
        Assert.Contains("no voices that are on", ex.Message);
    }

    [Fact]
    public async Task A_voice_a_viewer_typed_wrong_does_not_break_the_recipe()
    {
        await using var s = new Setup();
        var (ok, log, vars) = await s.Run(new() { ["userName"] = "mia", ["input0"] = "Gary" }, ["viewerVoiceOk", "viewerVoiceProblem"],
            S("tts.viewer-voice", ("action", "set"), ("voice", "%input0%")));
        Assert.True(ok, log);
        Assert.Equal("viewerVoiceOk=false|viewerVoiceProblem=There is no voice called Gary. Your voices: Plankton, Squidward.", vars);
        Assert.Contains("mia asked for Gary", log);
    }

    [Fact]
    public async Task Ready_made_recipes_add_once_load_cleanly_and_run()
    {
        await using var s = new Setup();
        var ui = new FakeShell();
        var speak = new VoiceSpeakPage(s.Host, ui);
        var starters = Cuetra.Core.Hosting.StarterRecipes.For(Cuetra.Core.Hosting.StarterRecipes.Voice);
        Assert.Equal(starters.Count, speak.Starters.Rows.Count);
        foreach (var row in speak.Starters.Rows)
        {
            Assert.True(row.Add.CanExecute(null));
            row.Add.Execute(null);
            Assert.Equal("Added", row.AddText);
            Assert.False(row.Add.CanExecute(null));
        }
        Assert.Contains("in Voice", speak.Starters.Message);
        var report = s.Host.ReloadRecipes();
        Assert.Empty(report.Problems);
        foreach (var ready in starters)
        {
            var recipe = Assert.Single(s.Host.Runtime.Recipes, r => r.Id == ready.Id);
            Assert.Equal("Voice", recipe.Group);
            Assert.Null(recipe.Icon);
            Assert.Null(recipe.Color);
        }
        Assert.All(new VoiceSpeakPage(s.Host, ui).Starters.Rows, r => Assert.True(r.IsAdded));   // a later visit shows them added
        Assert.False(Cuetra.Core.Hosting.StarterRecipes.Add(s.Host, "voice-tts"));   // never twice

        // The !voice recipe sets the voice and the swap recipe changes everyone's.
        _ = await s.Host.Runtime.RunAsync("voice-pick", new() { ["userName"] = "mia", ["user"] = "Mia", ["input0"] = "Squidward", ["rawInput"] = "Squidward" }, simulated: false);
        Assert.Equal("Squidward", s.Host.Voices.ViewerVoiceFor("mia")?.Name);
        var swap = await s.Host.Runtime.RunAsync("voice-swap", new() { ["userName"] = "mod" }, simulated: true);
        Assert.True(swap.Success, swap.Error);
        var read = await s.Host.Runtime.RunAsync("voice-read-chat", new() { ["userName"] = "mia", ["user"] = "Mia", ["message"] = "hi chat" }, simulated: false);
        Assert.True(read.Success, read.Error);
        await Until(() => s.Output.Texts.Contains("hi chat"), "chat read aloud");
        Assert.Equal("Squidward", s.Host.Speech.Messages.First(m => m.Text == "hi chat").Parts[0].Voice.Name);
    }
}
