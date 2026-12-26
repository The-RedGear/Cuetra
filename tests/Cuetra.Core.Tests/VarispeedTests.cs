using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>
/// Vary pitch and speed: tape-style varispeed on sounds, a random point in a range each play, on
/// Voice > Sounds and as a Play sound setting that takes variables.
/// </summary>
public class VarispeedTests
{
    const int Rate = 22050;

    /// <summary>One second of a 441 Hz tone, 16-bit mono.</summary>
    static SpeechAudio Tone(double seconds = 1)
    {
        var frames = (int)(Rate * seconds);
        var pcm = new byte[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = (short)(Math.Sin(2 * Math.PI * 441 * i / Rate) * 12000);
            pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return new SpeechAudio(pcm, Rate, 1, 16);
    }

    /// <summary>Times the wave crosses zero going up: the tone's pitch, per clip.</summary>
    static int Rises(SpeechAudio a)
    {
        var n = 0;
        for (var i = 2; i + 1 < a.Pcm.Length; i += 2)
            if (BitConverter.ToInt16(a.Pcm, i - 2) < 0 && BitConverter.ToInt16(a.Pcm, i) >= 0) n++;
        return n;
    }

    static double Seconds(SpeechAudio a) => a.Duration.TotalSeconds;

    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeOutput Output = new() { AutoFinish = true };

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(new FakeVoices());
            Host.Speech.Output = Output;
        }

        public string Wav(string name, double seconds = 1)
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            File.WriteAllBytes(path, Tone(seconds).ToWav());
            return path;
        }

        public async Task<(bool Ok, string Log)> Run(Dictionary<string, object?> vars, params (string K, string V)[] args)
        {
            var step = new Step { Kind = "sound.play" };
            foreach (var (k, v) in args) step.Args[k] = v;
            Host.Runtime.Load([new Recipe { Id = "p", Name = "Boom alert", Steps = { step,
                new Step { Kind = "log", Args = { ["message"] = "PITCH %soundPitch%" } } } }]);
            var r = await Host.Runtime.RunAsync("p", vars, simulated: false);
            return (r.Success, string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message)));
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    [Fact]
    public void Twelve_semitones_is_twice_as_fast_and_an_octave_up()
    {
        Assert.Equal(2, Varispeed.Factor(12), 6);
        Assert.Equal(0.5, Varispeed.Factor(-12), 6);
        Assert.Equal(1, Varispeed.Factor(0));
        Assert.Equal(1.1225, Varispeed.Factor(2), 3);

        var tone = Tone();
        Assert.Same(tone, tone.Varispeed(0));
        var up = tone.Varispeed(12);
        var down = tone.Varispeed(-12);
        Assert.Equal(Rate, up.SampleRate);
        Assert.Equal(0.5, Seconds(up), 2);
        Assert.Equal(2, Seconds(down), 2);
        // The same number of waves in half the time: twice the pitch.
        Assert.InRange(Rises(up), Rises(tone) - 2, Rises(tone) + 2);
        Assert.InRange(Rises(down), Rises(tone) - 2, Rises(tone) + 2);
        Assert.Equal(1 / Varispeed.Factor(3), Seconds(tone.Varispeed(3)), 2);
    }

    [Fact]
    public void A_range_picks_the_same_points_from_the_same_seed_and_stays_inside()
    {
        var a = new Random(42);
        var b = new Random(42);
        var picks = Enumerable.Range(0, 200).Select(_ => Varispeed.Pick(-3, 3, a)).ToList();
        Assert.Equal(picks, Enumerable.Range(0, 200).Select(_ => Varispeed.Pick(-3, 3, b)));
        Assert.All(picks, p => Assert.InRange(p, -3, 3));
        Assert.All(picks, p => Assert.Equal(p, Math.Round(p, 1)));
        Assert.True(picks.Distinct().Count() > 20, "a range should not keep picking the same point");
        Assert.Equal(2, Varispeed.Pick(2, 2, a));
        Assert.Equal(0, Varispeed.Pick(0, 0, a));
        Assert.InRange(Varispeed.Pick(3, -3, a), -3, 3);
    }

    [Theory]
    [InlineData("2", 2, 2)]
    [InlineData("+2", 2, 2)]
    [InlineData("-1.5", -1.5, -1.5)]
    [InlineData("-3 to 3", -3, 3)]
    [InlineData("-3 to +3", -3, 3)]
    [InlineData("3 to -3", -3, 3)]
    [InlineData("0", 0, 0)]
    public void Ranges_read_as_semitones(string text, double low, double high) =>
        Assert.Equal((low, high), Varispeed.Parse(text, "Play sound"));

    [Theory]
    [InlineData("loud", "should be semitones")]
    [InlineData("-3 to", "should be semitones")]
    [InlineData("20", "-12 to +12")]
    [InlineData("-13 to 0", "-12 to +12")]
    public void A_bad_range_says_what_to_type(string text, string says)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Varispeed.Parse(text, "The sound Boom"));
        Assert.StartsWith("The sound Boom: pitch and speed", ex.Message);
        Assert.Contains(says, ex.Message);
        Assert.Null(Varispeed.Parse("  ", "x"));
        Assert.Equal("-3 to +3", Varispeed.Label(-3, 3));
        Assert.Equal("off", Varispeed.Label(0, 0));
        Assert.Equal("+2", Varispeed.Label(2, 2));
    }

    [Fact]
    public async Task A_sound_on_Voice_Sounds_plays_at_its_pitch_in_tags_and_the_step()
    {
        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Boom", Files = [file], PitchLow = 12, PitchHigh = 12 });

        // [Boom] in something read aloud.
        var m = s.Host.Speech.Speak(new SpeechAsk("Here it comes [Boom]"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(12, m.Parts.Last().SoundPitch);
        Assert.Equal(0.5, Seconds(s.Output.Audio.Last()), 2);

        // Play sound with your sound, right now.
        var (ok, log) = await s.Run(new(), ("source", "your sound"), ("sound", "Boom"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Contains("Played Boom at +12 pitch.", log);
        Assert.Contains("PITCH 12", log);
        Assert.Equal(0.5, Seconds(s.Output.Audio.Last()), 2);

        // After the speech queue too.
        (ok, log) = await s.Run(new(), ("source", "your sound"), ("sound", "Boom"), ("when", "after the speech queue"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Equal(0.5, Seconds(s.Output.Audio.Last()), 2);
    }

    [Fact]
    public async Task A_range_on_a_sound_picks_from_the_seeded_random_each_play()
    {
        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Boom", Files = [file], PitchLow = -3, PitchHigh = 3 });
        var sound = s.Host.Voices.FindSound("Boom")!;

        s.Host.Speech.Rng = new Random(7);
        var first = Enumerable.Range(0, 10).Select(_ => s.Host.Speech.LoadSound(sound, false)).ToList();
        s.Host.Speech.Rng = new Random(7);
        var again = Enumerable.Range(0, 10).Select(_ => s.Host.Speech.LoadSound(sound, false)).ToList();

        Assert.Equal(first.Select(p => p.Pitch), again.Select(p => p.Pitch));
        Assert.All(first, p => Assert.InRange(p.Pitch, -3, 3));
        Assert.True(first.Select(p => p.Pitch).Distinct().Count() > 1);
        Assert.All(first, p => Assert.Equal(1 / Varispeed.Factor(p.Pitch), Seconds(p.Audio), 2));
    }

    [Fact]
    public async Task The_step_setting_takes_variables_and_works_on_files_too()
    {
        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Boom", Files = [file], PitchLow = 12, PitchHigh = 12 });

        // The step's setting wins over the sound's own range.
        var (ok, log) = await s.Run(new() { ["drop"] = "-12" }, ("source", "your sound"), ("sound", "Boom"), ("vary", "true"), ("pitch", "%drop%"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Contains("Played Boom at -12 pitch.", log);
        Assert.Equal(2, Seconds(s.Output.Audio.Last()), 2);

        // A raw file plays with the same option.
        (ok, log) = await s.Run(new() { ["lo"] = "12", ["hi"] = "12" }, ("source", "a file"), ("path", file), ("vary", "true"), ("pitch", "%lo% to %hi%"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Contains("Played boom at +12 pitch.", log);
        Assert.Equal(0.5, Seconds(s.Output.Audio.Last()), 2);

        // 0 plays it as recorded, even when the sound has its own range.
        (ok, log) = await s.Run(new(), ("source", "your sound"), ("sound", "Boom"), ("vary", "true"), ("pitch", "0"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Equal(1, Seconds(s.Output.Audio.Last()), 2);
        Assert.Contains("PITCH 0", log);
    }

    [Fact]
    public async Task Pitch_is_an_option_that_starts_off()
    {
        // The step: off by default, and a pitch typed while it is off does nothing.
        var spec = Assert.Single(Cuetra.Core.Recipes.Steps.SoundStep.Definitions[0].Args, a => a.Name == "vary");
        Assert.Equal("false", spec.Default);
        Assert.Equal("vary", Assert.Single(Cuetra.Core.Recipes.Steps.SoundStep.Definitions[0].Args, a => a.Name == "pitch").ShownWhen);

        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        var (ok, log) = await s.Run(new(), ("source", "a file"), ("path", file), ("pitch", "12"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Equal(1, Seconds(s.Output.Audio.Last()), 2);
        Assert.DoesNotContain("pitch.", log);

        // Sound played and the other sound triggers offer soundPitch.
        Assert.Contains("soundPitch", Catalog.Triggers.First(t => t.Type == SpeechQueue.SoundStartedType).Variables);

        // A new sound plays as recorded.
        Assert.Equal((0, 0), (new VoiceSound().PitchLow, new VoiceSound().PitchHigh));
    }

    [Fact]
    public async Task The_Sounds_editor_has_the_switch_off_until_you_turn_it_on()
    {
        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        var ui = new PresentationTests.FakeShell();

        var add = new Cuetra.Presentation.SoundEditorDialog(s.Host, null, ui) { Name = "Boom" };
        add.Files.Add(new Cuetra.Presentation.SoundFileRow(new SoundFile { Path = file }));
        Assert.False(add.VaryPitch);
        add.PitchLow = 5;                       // moved while off: still plays as recorded
        add.Ok.Execute(null);
        Assert.True(add.Accepted, add.Error);
        Assert.Equal((0, 0), (s.Host.Voices.FindSound("Boom")!.PitchLow, s.Host.Voices.FindSound("Boom")!.PitchHigh));

        var edit = new Cuetra.Presentation.SoundEditorDialog(s.Host, s.Host.Voices.FindSound("Boom"), ui);
        Assert.False(edit.VaryPitch);
        edit.VaryPitch = true;
        edit.PitchLow = -3;
        edit.PitchHigh = 4;
        Assert.Equal("-3 to +4", edit.PitchText);
        edit.PitchHigh = -5;                    // past Lowest: Lowest moves along
        Assert.Equal((-5.0, -5.0), (edit.PitchLow, edit.PitchHigh));
        edit.PitchHigh = 3;
        edit.Ok.Execute(null);
        Assert.True(edit.Accepted, edit.Error);
        Assert.Equal((-5.0, 3.0), (s.Host.Voices.FindSound("Boom")!.PitchLow, s.Host.Voices.FindSound("Boom")!.PitchHigh));

        // Opening it again shows it on, and turning it off saves plain playback.
        var again = new Cuetra.Presentation.SoundEditorDialog(s.Host, s.Host.Voices.FindSound("Boom"), ui);
        Assert.True(again.VaryPitch);
        again.VaryPitch = false;
        again.Ok.Execute(null);
        Assert.Equal((0, 0), (s.Host.Voices.FindSound("Boom")!.PitchLow, s.Host.Voices.FindSound("Boom")!.PitchHigh));
    }

    [Fact]
    public async Task A_bad_range_names_the_recipe_or_the_sound()
    {
        await using var s = new Setup();
        var file = s.Wav("boom.wav");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Boom", Files = [file] });

        // From a variable: the run fails and says which recipe.
        var (ok, log) = await s.Run(new() { ["p"] = "loud" }, ("source", "your sound"), ("sound", "Boom"), ("vary", "true"), ("pitch", "%p%"));
        Assert.False(ok);
        Assert.Contains("Boom alert failed: Play sound: pitch and speed should be semitones like 2 or -3 to 3, not \"loud\".", log);
        Assert.Empty(s.Output.Audio);

        // Typed in the step: the editor says so before it runs.
        var handler = s.Host.Steps.Find("sound.play")!;
        var step = new Step { Kind = "sound.play", Args = { ["source"] = "your sound", ["sound"] = "Boom", ["vary"] = "true", ["pitch"] = "40" } };
        Assert.Contains(handler.Validate(step), e => e.Contains("-12 to +12"));
        step.Args["pitch"] = "%p%";
        Assert.DoesNotContain(handler.Validate(step), e => e.Contains("pitch"));
        step.Args["pitch"] = "";
        Assert.Contains(handler.Validate(step), e => e.Contains("type a pitch like 2 or -3 to 3"));
        step.Args["vary"] = "false";
        Assert.DoesNotContain(handler.Validate(step), e => e.Contains("pitch"));

        // Voice > Sounds will not save one.
        Assert.Contains("-12 to +12", Assert.Throws<InvalidOperationException>(() =>
            s.Host.Voices.SaveSound(new VoiceSound { Name = "Loud", Files = [file], PitchLow = -20, PitchHigh = 0 })).Message);
        Assert.Contains("lower number first", Assert.Throws<InvalidOperationException>(() =>
            s.Host.Voices.SaveSound(new VoiceSound { Name = "Loud", Files = [file], PitchLow = 3, PitchHigh = -3 })).Message);

        // One that got in by hand keeps quiet and says which sound.
        var pick = s.Host.Speech.LoadSound(new VoiceSound { Name = "Boom", Files = [file], PitchLow = 30, PitchHigh = 30 }, false);
        Assert.Contains("The sound Boom: pitch and speed go from -12 to +12", pick.Problem);
    }
}
