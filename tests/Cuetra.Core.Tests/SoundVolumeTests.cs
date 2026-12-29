using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Sound effects go to 200%, the same ceiling as voices. Over 100% boosts the audio with the
/// limiter. A sound at 100% or under plays as it did. 201% is refused with the range.
/// </summary>
public class SoundVolumeTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly FakeShell Ui = new();

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(new FakeVoices());
            Host.Speech.Output = Output;
        }

        public string CopyQuiet(string name = "quiet.wav")
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Audio", "quiet-voice.wav"), path);
            return path;
        }

        public async Task<(bool Ok, string Log)> RunPlay(params (string K, string V)[] args)
        {
            var step = new Step { Kind = "sound.play" };
            foreach (var (k, v) in args) step.Args[k] = v;
            Host.Runtime.Load([new Recipe { Id = "p", Name = "Sounds", Steps = { step } }]);
            var r = await Host.Runtime.RunAsync("p", new(), simulated: false);
            return (r.Success, string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message)));
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static SpeechAudio Quiet() =>
        AudioFormats.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Audio", "quiet-voice.wav")), null, "quiet-voice.wav");

    static SpeechAudio Loud() =>
        AudioFormats.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Audio", "loud-voice.wav")), null, "loud-voice.wav");

    [Fact]
    public void A_sound_saved_at_150_loads_and_is_kept()
    {
        using var temp = new TempUserData();
        var folder = Path.Combine(temp.Paths.Root, "Voice");
        var log = new Activity.ActivityLog();
        var store = new VoiceStore(folder, log);
        store.SaveSound(new VoiceSound { Name = "boom", Files = [new SoundFile { Path = "a.wav", Volume = 150 }], Volume = 150 });
        var again = new VoiceStore(folder, log);
        var boom = Assert.Single(again.Sounds);
        Assert.Equal((150, 150), (boom.Volume, boom.Files[0].Volume));
    }

    [Fact]
    public void A_sound_or_file_at_201_is_refused_with_the_range()
    {
        using var temp = new TempUserData();
        var log = new Activity.ActivityLog();
        var store = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), log);
        store.SaveSound(new VoiceSound { Name = "ok", Files = ["a.wav"] });
        var sound = Assert.Throws<InvalidOperationException>(() => store.SaveSound(new VoiceSound { Name = "loud", Files = ["a.wav"], Volume = 201 })).Message;
        Assert.Contains("0 to 200", sound);
        var file = Assert.Throws<InvalidOperationException>(() => store.SaveSound(new VoiceSound { Name = "file", Files = [new SoundFile { Path = "b.wav", Volume = 201 }] })).Message;
        Assert.Contains("0 to 200", file);
        Assert.Contains("b.wav", file);
        var activity = string.Join("\n", log.Snapshot().Select(e => e.Message));
        Assert.Contains("The sound loud was not saved", activity);
        Assert.Contains("The sound file was not saved", activity);
        Assert.Contains("0 to 200", activity);
    }

    [Fact]
    public async Task Play_sound_at_150_is_accepted_and_201_fails_with_the_range()
    {
        await using var s = new Setup();
        var path = s.CopyQuiet();
        Assert.Empty(StepRegistry.CreateDefault().Validate([new Step { Kind = "sound.play",
            Args = { ["source"] = "a file", ["path"] = path, ["volume"] = "150" } }]));
        var bad = StepRegistry.CreateDefault().Validate([new Step { Kind = "sound.play",
            Args = { ["source"] = "a file", ["path"] = path, ["volume"] = "201" } }]).ToList();
        Assert.Contains(bad, p => p.Contains("0 to 200"));

        var (ok, log) = await s.RunPlay(("source", "a file"), ("path", path), ("volume", "150"), ("wait", "true"));
        Assert.True(ok, log);

        (ok, log) = await s.RunPlay(("source", "a file"), ("path", path), ("volume", "201"), ("wait", "true"));
        Assert.False(ok);
        Assert.Contains("0 to 200", log);
        Assert.Contains("Sounds failed", log);
    }

    [Fact]
    public void Boosting_a_quiet_clip_above_100_makes_it_louder_and_the_limiter_keeps_the_peak_from_clipping()
    {
        var quiet = Quiet();
        var loud = Loud();
        Assert.Same(quiet, SpeechQueue.AtVolume(quiet, 100, 100));   // 100% is left alone
        var boosted = SpeechQueue.AtVolume(quiet, 100, 150);
        Assert.True(AudioLevel.Loudness(boosted) > AudioLevel.Loudness(quiet) + 2);
        Assert.True(AudioLevel.PeakDb(boosted) <= AudioLevel.CeilingDb + 0.1, $"Peak {AudioLevel.PeakDb(boosted):0.00} dB clips.");

        var twice = AudioLevel.Level(quiet, 200, normalize: false);
        Assert.InRange(AudioLevel.Loudness(twice) - AudioLevel.Loudness(quiet), 5.5, 6.5);
        var limited = AudioLevel.Level(loud, 200, normalize: false);
        Assert.True(AudioLevel.Loudness(limited) > AudioLevel.Loudness(loud) + 3);
        Assert.True(AudioLevel.PeakDb(limited) <= AudioLevel.CeilingDb + 0.1, $"Peak {AudioLevel.PeakDb(limited):0.00} dB clips.");

        var wav = AudioLevel.BoostedWav(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Audio", "quiet-voice.wav")), 150, null, "quiet-voice.wav");
        var fromFile = AudioFormats.Read(wav, null, "boosted");
        Assert.True(AudioLevel.Loudness(fromFile) > AudioLevel.Loudness(quiet) + 2);
        Assert.True(AudioLevel.PeakDb(fromFile) <= AudioLevel.CeilingDb + 0.1);
    }

    [Fact]
    public async Task A_sound_at_100_plays_as_recorded_and_150_plays_louder()
    {
        await using var s = new Setup();
        var path = s.CopyQuiet();
        var recorded = Quiet();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "plain", Files = [path], Volume = 100 });
        var at100 = s.Host.Speech.LoadSound(s.Host.Voices.FindSound("plain")!, false);
        Assert.Equal(recorded.Pcm, at100.Audio.Pcm);

        s.Host.Voices.SaveSound(new VoiceSound { Name = "loud", Files = [path], Volume = 150 });
        var at150 = s.Host.Speech.LoadSound(s.Host.Voices.FindSound("loud")!, false);
        Assert.True(AudioLevel.Loudness(at150.Audio) > AudioLevel.Loudness(at100.Audio) + 2);
        Assert.True(AudioLevel.PeakDb(at150.Audio) <= AudioLevel.CeilingDb + 0.1);

        await s.Host.Speech.PreviewSoundAsync(s.Host.Voices.FindSound("loud")!);
        Assert.Equal(100, s.Output.Last.Volume);   // the boost is in the audio; the player never goes over 100
        Assert.True(AudioLevel.Loudness(s.Output.Audio.Last()) > AudioLevel.Loudness(recorded) + 2);
    }

    [Fact]
    public async Task Test_sound_in_the_play_sound_editor_uses_a_volume_over_100()
    {
        await using var s = new Setup();
        var path = s.CopyQuiet();
        var recorded = Quiet();
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, new EditorChoices([], [], []),
            StepRegistry.CreateDefault(), isNew: true, s.Ui, previewSound: sound => s.Host.Speech.PreviewSoundAsync(sound), voices: s.Host.Voices);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);
        F("source").SegmentIndex = 1;
        F("path").Value = path;
        F("volume").Value = "150";
        Assert.Null(F("volume").RangeProblem);
        await dlg.TestSound!.ExecuteAsync();
        Assert.Null(dlg.Error);
        Assert.True(AudioLevel.Loudness(s.Output.Audio.Last()) > AudioLevel.Loudness(recorded) + 2);

        var preview = PlaySound.ForPreview(new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = path, ["volume"] = "150" } }, s.Host.Voices);
        Assert.Equal(150, preview.Volume);
        var refused = Assert.Throws<InvalidOperationException>(() => PlaySound.ForPreview(
            new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = path, ["volume"] = "201" } }, s.Host.Voices)).Message;
        Assert.Contains("0 to 200", refused);
    }

    [Fact]
    public async Task The_sound_editor_and_the_file_row_allow_150_and_stop_at_the_maximum()
    {
        await using var s = new Setup();
        var path = s.CopyQuiet("horn.wav");
        s.Ui.NextOpenPath = path;
        var page = new VoiceSoundsPage(s.Host, s.Ui);
        s.Ui.Answers.Enqueue(d =>
        {
            var e = (SoundEditorDialog)d;
            Assert.Equal(VoiceAlias.MaxVolume, e.MaxVolume);
            e.AddFile.Execute(null);
            e.Volume = 150;
            Assert.Equal(150, e.Volume);
            Assert.True(e.Boosted);
            Assert.Equal("150%, boosted", e.VolumeText);
            e.Files[0].Volume = 150;
            Assert.Equal(150, e.Files[0].Volume);
            Assert.True(e.Files[0].Boosted);
            Assert.Equal("150%, boosted", e.Files[0].VolumeText);
            e.Volume = 260;
            e.Files[0].Volume = 260;
            Assert.Equal(VoiceAlias.MaxVolume, e.Volume);
            Assert.Equal(VoiceAlias.MaxVolume, e.Files[0].Volume);
            e.Volume = 150;
            e.Files[0].Volume = 150;
            e.Ok.Execute(null);
        });
        page.Add.Execute(null);
        var saved = s.Host.Voices.FindSound("horn")!;
        Assert.Equal((150, 150), (saved.Volume, saved.Files[0].Volume));
        Assert.Equal("150%, boosted", page.Rows.Single().VolumeText);
        Assert.True(page.Rows.Single().Boosted);
    }

    [Fact]
    public void Overall_speech_volume_stays_0_to_100()
    {
        using var temp = new TempUserData();
        var store = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        var ex = Assert.Throws<InvalidOperationException>(() => store.SaveSettings(new VoiceSettings { Volume = 150 })).Message;
        Assert.Contains("0 to 100", ex);
    }
}
