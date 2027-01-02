using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Audio filters (each one measured on a known signal), filter presets, filters on sounds, voices,
/// Play sound and Speak, and the sounds inside a folder with their own volume and weight.
/// </summary>
public class AudioFilterTests
{
    const int Rate = 22050;

    static SpeechAudio Tone(double hz, double seconds = 1, double level = 0.4)
    {
        var frames = (int)(Rate * seconds);
        var pcm = new byte[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = (short)(Math.Sin(2 * Math.PI * hz * i / Rate) * level * 32767);
            pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return new SpeechAudio(pcm, Rate, 1, 16);
    }

    /// <summary>A short burst of tone, then silence: shows where an echo or a reverb tail lands.</summary>
    static SpeechAudio Burst(double seconds = 1)
    {
        var a = Tone(1000, seconds);
        var burst = (int)(Rate * 0.02) * 2;
        Array.Clear(a.Pcm, burst, a.Pcm.Length - burst);
        return a;
    }

    static float[] Samples(SpeechAudio a) => Signal.From(a).Channels[0];

    static double Rms(float[] x, int from = 0, int to = -1)
    {
        to = to < 0 ? x.Length : Math.Min(to, x.Length);
        double sum = 0;
        for (var i = from; i < to; i++) sum += x[i] * x[i];
        return Math.Sqrt(sum / Math.Max(1, to - from));
    }

    static SpeechAudio Run(SpeechAudio a, string type, params (string K, string V)[] settings)
    {
        var f = new AudioFilter { Type = type };
        foreach (var (k, v) in settings) f.Settings[k] = v;
        return AudioFilterChain.Run(a, AudioFilterChain.Prepare([f], null, null, new Random(1), "Test"));
    }

    [Fact]
    public void Low_pass_cuts_a_high_tone_and_keeps_a_low_one()
    {
        var high = Samples(Run(Tone(6000), "lowpass", ("cutoff", "1000")));
        var low = Samples(Run(Tone(200), "lowpass", ("cutoff", "1000")));
        Assert.True(Rms(high, Rate / 10) < 0.01, $"6 kHz left at {Rms(high, Rate / 10):0.000}");
        Assert.True(Rms(low, Rate / 10) > 0.25, $"200 Hz left at {Rms(low, Rate / 10):0.000}");
    }

    [Fact]
    public void High_pass_and_telephone_cut_the_bass()
    {
        var bass = Samples(Run(Tone(80), "highpass", ("cutoff", "800")));
        var treble = Samples(Run(Tone(4000), "highpass", ("cutoff", "800")));
        Assert.True(Rms(bass, Rate / 10) < 0.01);
        Assert.True(Rms(treble, Rate / 10) > 0.25);
        var phoneBass = Samples(Run(Tone(80), "telephone"));
        var phoneVoice = Samples(Run(Tone(1000), "telephone"));
        Assert.True(Rms(phoneBass, Rate / 10) < 0.02);
        Assert.True(Rms(phoneVoice, Rate / 10) > 0.2);
    }

    [Fact]
    public void Echo_puts_the_sound_again_one_delay_later()
    {
        var input = Burst();
        var output = Samples(Run(input, "echo", ("delay", "300"), ("repeats", "0"), ("mix", "100")));
        var d = Rate * 300 / 1000;
        var burst = (int)(Rate * 0.02);
        Assert.True(Rms(Samples(input), d, d + burst) < 0.001);
        Assert.True(Rms(output, d, d + burst) > 0.2, "nothing came back 300 ms later");
        Assert.True(Rms(output, burst + 200, d - 200) < 0.001, "something came back before the delay");

        // With repeats it comes back again, quieter each time, and the clip grows to fit them.
        var repeats = Samples(Run(input, "echo", ("delay", "300"), ("repeats", "50"), ("mix", "100")));
        var second = Rms(repeats, 2 * d, 2 * d + burst);
        Assert.InRange(second, 0.08, Rms(repeats, d, d + burst) * 0.6);
        var shortClip = Samples(Run(Burst(0.1), "echo", ("delay", "300"), ("repeats", "50")));
        Assert.True(shortClip.Length > Rate * 0.6, "the echo tail was cut off at the end of the sound");
    }

    [Fact]
    public void Reverb_leaves_a_tail_after_the_sound_stops()
    {
        var input = Burst(0.2);
        var output = Samples(Run(input, "reverb", ("room", "80"), ("mix", "50")));
        Assert.True(output.Length > input.Pcm.Length / 2, "no tail was added");
        Assert.True(Rms(output, (int)(Rate * 0.1), (int)(Rate * 0.3)) > 0.003, "the room is silent after the burst");
        Assert.True(Rms(Samples(Run(input, "reverb", ("room", "80"), ("mix", "0"))), (int)(Rate * 0.1), (int)(Rate * 0.2)) < 0.001);
    }

    [Fact]
    public void Distortion_squares_the_wave_robot_and_lofi_change_it()
    {
        var clean = Samples(Tone(300));
        var crunched = Samples(Run(Tone(300), "distortion", ("drive", "100")));
        // A squarer wave carries more power for the same peak.
        Assert.True(Rms(crunched) / crunched.Max() > Rms(clean) / clean.Max() * 1.25);

        // Robot multiplies by a tone, so it no longer lines up with the original.
        var robot = Samples(Run(Tone(1000), "robot", ("tone", "100")));
        double dot = 0;
        for (var i = 0; i < clean.Length; i++) dot += robot[i] * Samples(Tone(1000))[i];
        Assert.True(Math.Abs(dot) / clean.Length < 0.01);

        // Lo-fi with 2 bits leaves only a few levels.
        var lofi = Samples(Run(Tone(300), "lofi", ("bits", "2"), ("rate", "22050")));
        Assert.True(lofi.Select(v => Math.Round(v, 3)).Distinct().Count() <= 5);
    }

    [Fact]
    public void Pitch_and_speed_filters_do_what_the_old_settings_did()
    {
        var up = Run(Tone(441), "pitch", ("semitones", "12"));
        Assert.Equal(1, up.Duration.TotalSeconds, 1);
        var fast = Run(Tone(441), "speed", ("percent", "200"));
        Assert.Equal(0.5, fast.Duration.TotalSeconds, 1);
        var ready = AudioFilterChain.Prepare([new AudioFilter { Type = "pitch", Settings = { ["semitones"] = "-3 to 3" } }, new AudioFilter { Type = "speed", Settings = { ["percent"] = "150" } }], null, null, new Random(4), "Test");
        var (pitch, speed) = AudioFilterChain.PitchAndSpeed(ready);
        Assert.InRange(pitch, -3, 3);
        Assert.Equal(150, speed);
    }

    [Fact]
    public void Values_take_variables_and_say_what_is_wrong()
    {
        var vars = new Dictionary<string, string> { ["%d%"] = "500", ["%on%"] = "false", ["%bad%"] = "loud" };
        string Render(string t) => vars.Aggregate(t, (s, kv) => s.Replace(kv.Key, kv.Value));
        var echo = new AudioFilter { Type = "echo", Settings = { ["delay"] = "%d%" } };
        Assert.Equal(500, Assert.Single(AudioFilterChain.Prepare([echo], Render, null, new Random(1), "Test")).Values["delay"]);
        // Off, even from a variable, leaves it out.
        echo.On = "%on%";
        Assert.Empty(AudioFilterChain.Prepare([echo], Render, null, new Random(1), "Test"));
        echo.On = "true";
        echo.Settings["delay"] = "%bad%";
        Assert.Equal("Play sound: Echo delay should be a number, not \"loud\".",
            Assert.Throws<InvalidOperationException>(() => AudioFilterChain.Prepare([echo], Render, null, new Random(1), "Play sound")).Message);
        echo.Settings["delay"] = "5000";
        Assert.Contains("Echo delay goes from 20 ms to 1500 ms", Assert.Throws<InvalidOperationException>(() => AudioFilterChain.Prepare([echo], Render, null, new Random(1), "Play sound")).Message);
        Assert.Contains("there is no audio filter called \"wobble\"", Assert.Throws<InvalidOperationException>(() =>
            AudioFilterChain.Prepare([new AudioFilter { Type = "wobble" }], Render, null, new Random(1), "Play sound")).Message);
        Assert.Contains("takes one number, not a range", Assert.Single(AudioFilterChain.Check([new AudioFilter { Type = "echo", Settings = { ["delay"] = "100 to 200" } }], null, "Play sound")));
    }

    [Fact]
    public void Presets_are_saved_loaded_and_opened_where_they_are_picked()
    {
        using var temp = new TempUserData();
        var log = new ActivityLog(null);
        var presets = new AudioFilterPresets(temp.Paths.Voice, log);
        var cave = new AudioFilterPreset { Name = "Cave", Filters = [new AudioFilter { Type = "reverb", Settings = { ["room"] = "80" } }, new AudioFilter { Type = "lowpass", Settings = { ["cutoff"] = "1800" } }] };
        presets.Save(cave);
        Assert.Contains("already a preset called", Assert.Throws<InvalidOperationException>(() => presets.Save(new AudioFilterPreset { Name = "cave" })).Message);
        Assert.Contains("built-in filter", Assert.Throws<InvalidOperationException>(() => presets.Save(new AudioFilterPreset { Name = "Echo" })).Message);
        Assert.Contains("cannot hold another preset", Assert.Throws<InvalidOperationException>(() => presets.Save(new AudioFilterPreset { Name = "Deep", Filters = [AudioFilter.Preset("Cave")] })).Message);

        // A new store reads it back from Voice/filter-presets.json.
        var again = new AudioFilterPresets(temp.Paths.Voice, log);
        var loaded = Assert.Single(again.All);
        Assert.Equal(("Cave", 2, "1800"), (loaded.Name, loaded.Filters.Count, loaded.Filters[1].Settings["cutoff"]));

        // Picked in a chain, it opens to its filters, after the ones before it.
        var ready = AudioFilterChain.Prepare([new AudioFilter { Type = "echo" }, AudioFilter.Preset("cave")], null, again, new Random(1), "Test");
        Assert.Equal(["echo", "reverb", "lowpass"], ready.Select(r => r.Kind.Id));
        Assert.Equal("Cave", ready[2].Preset);
        Assert.Contains("Your presets: Cave", Assert.Throws<InvalidOperationException>(() => AudioFilterChain.Prepare([AudioFilter.Preset("Hall")], null, again, new Random(1), "Play sound")).Message);
        Assert.True(again.Delete(loaded.Id));
        Assert.Empty(new AudioFilterPresets(temp.Paths.Voice, log).All);
    }

    [Fact]
    public void Old_pitch_and_speed_on_sounds_open_as_filters()
    {
        using var temp = new TempUserData();
        Directory.CreateDirectory(temp.Paths.Voice);
        File.WriteAllText(Path.Combine(temp.Paths.Voice, VoiceStore.FileName),
            """{"sounds":[{"id":"a1","name":"Boom","files":["C:\\Sounds\\boom.wav"],"pitchLow":-3,"pitchHigh":3,"speedLow":90,"speedHigh":110}]}""");
        var store = new VoiceStore(temp.Paths.Voice, new ActivityLog(null));
        var sound = store.FindSound("Boom")!;
        Assert.Equal((0, 0, 100, 100), (sound.PitchLow, sound.PitchHigh, sound.SpeedLow, sound.SpeedHigh));
        Assert.Equal(["pitch", "speed"], sound.Filters.Select(f => f.Type));
        Assert.Equal("-3 to 3", sound.Filters[0].Settings["semitones"]);
        Assert.Equal("90 to 110", sound.Filters[1].Settings["percent"]);
    }

    [Fact]
    public void A_step_Pitch_takes_the_place_of_the_sounds_and_the_rest_stack()
    {
        var sound = new List<AudioFilter> { new() { Type = "pitch", Settings = { ["semitones"] = "5" } }, new() { Type = "reverb" } };
        var step = new List<AudioFilter> { new() { Type = "pitch", Settings = { ["semitones"] = "-2" } }, new() { Type = "echo" } };
        var stacked = AudioFilterChain.Stack(sound, step);
        Assert.Equal(["reverb", "pitch", "echo"], stacked.Select(f => f.Type));
        Assert.Equal("-2", stacked[1].Settings["semitones"]);
    }

    // ---- folders

    [Fact]
    public void The_folder_list_keeps_settings_adds_new_files_and_drops_gone_ones()
    {
        var folder = @"C:\Sounds\Hype";
        var saved = new[] { new FolderSound { File = "airhorn.wav", Volume = "80", Weight = "3" }, new FolderSound { File = "old.wav", Weight = "2" } };
        var (list, added, gone) = FolderSounds.Sync(saved, folder, [@"C:\Sounds\Hype\airhorn.wav", @"C:\Sounds\Hype\new.mp3", @"C:\Sounds\Hype\Big\drop.wav"]);
        Assert.Equal(["airhorn.wav", "new.mp3", @"Big\drop.wav"], list.Select(s => s.File));
        Assert.Equal(("80", "3"), (list[0].Volume, list[0].Weight));
        Assert.Equal(("100", "1"), (list[1].Volume, list[1].Weight));
        Assert.Equal(["new.mp3", @"Big\drop.wav"], added);
        Assert.Equal(["old.wav"], gone);
        Assert.Equal([60, 20, 20], FolderSounds.Chances(list).Select(c => c!.Value));
    }

    [Fact]
    public void Random_picks_by_weight_and_weight_0_never_plays()
    {
        using var temp = new TempUserData();
        var folder = Path.Combine(temp.Paths.Root, "Hype");
        Directory.CreateDirectory(folder);
        foreach (var n in new[] { "a.wav", "b.wav", "c.wav" }) File.WriteAllBytes(Path.Combine(folder, n), Tone(441, 0.05).ToWav());
        var picker = new SoundFolders();
        var weights = new Dictionary<string, int> { ["a.wav"] = 3, ["b.wav"] = 1, ["c.wav"] = 0 };
        var rng = new Random(7);
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < 4000; i++)
        {
            var name = Path.GetFileName(picker.Pick(folder, "random", false, weights, rng).File!);
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        Assert.False(counts.ContainsKey("c.wav"));
        Assert.InRange(counts["a.wav"] / (double)counts["b.wav"], 2.6, 3.4);
        // Shuffle and in order skip weight 0 too.
        for (var i = 0; i < 10; i++) Assert.NotEqual("c.wav", Path.GetFileName(picker.Pick(folder, "in order", false, weights, rng).File!));
        Assert.Contains("weight 0", picker.Pick(folder, "random", false, new Dictionary<string, int> { ["a.wav"] = 0, ["b.wav"] = 0, ["c.wav"] = 0 }, rng).Problem);
    }

    [Fact]
    public async Task Speak_page_lists_recent_messages_to_copy_or_use_again_and_up_brings_back_what_you_typed()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Robo", Engine = "tone", EngineVoice = "t" });
        s.Host.Voices.Save(new VoiceAlias { Name = "Beep", Engine = "tone", EngineVoice = "t" });
        var ui = new PresentationTests.FakeShell();
        var speak = new VoiceSpeakPage(s.Host, ui);
        speak.Voice = speak.VoiceChoices.First(c => c.Name == "Beep");
        foreach (var said in new[] { "first one", "second [Robo] one" })
        {
            speak.Text = said;
            speak.Speak.Execute(null);
            await s.Host.Speech.Messages.First().Spoken;
        }
        await s.Host.Speech.Speak(new SpeechAsk("from a recipe", "Robo")).Spoken;
        await Until(() => speak.Recent.Count == 3);
        Assert.Equal(new[] { "from a recipe", "second [Robo] one", "first one" }, speak.Recent.Select(r => r.Text));

        // Copy and Use again, from the buttons or a right-click.
        speak.CopyText.Execute(speak.Recent[1]);
        Assert.Equal("second [Robo] one", ui.Clipboard);
        speak.Voice = speak.VoiceChoices.First(c => c.Name == "Robo");
        speak.UseAgain.Execute(speak.Recent[2]);
        Assert.Equal(("first one", "Beep"), (speak.Text, speak.Voice!.Name));

        // Play again and Save audio, for messages that still have their recording.
        Assert.True(speak.Recent[2].CanReplay);
        Assert.Equal(new[] { "Copy text", "Use again", "Play again", "Save audio" }, speak.MenuFor(speak.Recent[2])!.Select(m => m.Header));
        ui.NextSavePath = Path.Combine(s.Temp.Paths.Root, "first.wav");
        speak.SaveAudio.Execute(speak.Recent[2]);
        Assert.True(File.Exists(ui.NextSavePath));
        var played = s.Output.Audio.Count;
        speak.PlayAgain.Execute(speak.Recent[2]);
        // The page rebuilds Recent on its own when the replay ends, so wait for that and read it the way the window does.
        await Until(() => s.Output.Audio.Count == played + 1 && s.Host.Speech.Messages.All(m => !m.IsOpen));
        Assert.Equal(3, ui.Read(() => speak.Recent.Count));   // a replay is not a new message in Recent

        // Up and Down: only what was typed here, newest first, back to what you were writing.
        speak.Text = "";
        Assert.False(speak.NextInput.CanExecute(null));
        speak.PreviousInput.Execute(null);
        Assert.Equal("second [Robo] one", speak.Text);
        speak.PreviousInput.Execute(null);
        Assert.Equal("first one", speak.Text);
        Assert.False(speak.PreviousInput.CanExecute(null));
        speak.NextInput.Execute(null);
        speak.NextInput.Execute(null);
        Assert.Equal("", speak.Text);
        // Your own text: the arrows move the caret instead.
        speak.Text = "half wri";
        Assert.False(speak.PreviousInput.CanExecute(null));

        // The Queue page: right-click a message to copy it or play it again.
        var queue = new VoiceQueuePage(s.Host, ui);
        var row = queue.Rows.First(r => r.Text == "first one");
        Assert.Equal(new[] { "Copy text", "Play again", "Save audio" }, queue.MenuFor(row)!.Select(m => m.Header));
        ui.Clipboard = null;
        queue.MenuFor(row)![0].Command!.Execute(null);
        Assert.Equal("first one", ui.Clipboard);
    }

    [Fact]
    public void A_filter_put_just_before_a_voice_applies_to_that_voice()
    {
        var a = new VoiceAlias { Id = "a", Name = "Ann" };
        var w = new VoiceAlias { Id = "w", Name = "Wallace" };
        var boom = new VoiceSound { Name = "boom" };
        var tags = FilterTag.All(null);
        string Show(IReadOnlyList<SpeechSegment> parts) => string.Join(" | ", parts.Select(x => x.Voice.Name + ":" + x.Text + ":" + string.Join("+", x.Filters.Select(f => f.Type))));

        // Before the voice, with nothing said between: it carries over.
        Assert.Equal("Wallace:hi:echo", Show(VoiceTags.Split("[echo] [Wallace] hi", a, "", [a, w], [boom], tags)));
        // Already used by the voice before: a new voice still starts plain.
        Assert.Equal("Ann:one:echo | Wallace:two:", Show(VoiceTags.Split("[echo] one [Wallace] two", a, "", [a, w], [boom], tags)));
        Assert.Equal("Ann:one:echo | Wallace:two:pitch", Show(VoiceTags.Split("[echo] one [pitch] [Wallace] two", a, "", [a, w], [boom], tags)));
        // A sound played with it counts as using it.
        Assert.Equal("Ann:[boom]:echo | Wallace:two:", Show(VoiceTags.Split("[echo] [boom] [Wallace] two", a, "", [a, w], [boom], tags)));
        // Turned off again before the voice: nothing carries.
        Assert.Equal("Wallace:hi:", Show(VoiceTags.Split("[echo] [/echo] [Wallace] hi", a, "", [a, w], [boom], tags)));

        // Read agrees: [echo] after the voice turns the carried echo off.
        var pieces = VoiceTags.Read("[echo] [Wallace] hi [echo] bye", [a, w], [boom], tags);
        Assert.Equal(new[] { TagPieceKind.Filter, TagPieceKind.Voice, TagPieceKind.Words, TagPieceKind.FilterOff, TagPieceKind.Words }, pieces.Select(x => x.Kind));
        Assert.Equal("Wallace:hi:echo | Wallace:bye:", Show(VoiceTags.Split("[echo] [Wallace] hi [echo] bye", a, "", [a, w], [boom], tags)));
    }

    [Fact]
    public void Filter_tags_take_a_number_named_values_or_a_range_and_clamp_what_is_out_of_range()
    {
        var a = new VoiceAlias { Id = "a", Name = "Ann" };
        var tags = FilterTag.All(null).Append(new FilterTag("Big cave", AudioFilter.Preset("c1"))).ToList();
        var notes = new List<string>();
        string Values(SpeechSegment x) => x.Text + "|" + string.Join("+", x.Filters.Select(f => f.Type + "(" + string.Join(",", f.Settings.Select(kv => kv.Key + "=" + kv.Value)) + ")"));

        var parts = VoiceTags.Split("a [echo 50] b [echo 20] c [echo] d [pitch -3 to 3] e [pitch 40] f [echo delay=300 mix=40] g [/echo] h", a, "start", [a], null, tags, note: notes.Add);
        Assert.Equal(new[]
        {
            "a|",
            "b|echo(delay=300,repeats=40,mix=50)",
            "c|echo(delay=300,repeats=40,mix=20)",          // a new number changes it, it stays on
            "d|",                                           // [echo] alone turns it off
            "e|pitch(semitones=-3 to 3)",
            "f|pitch(semitones=12)",                        // 40 is out of range: the nearest end
            "g|pitch(semitones=12)+echo(delay=300,repeats=40,mix=40)",
            "h|pitch(semitones=12)",
        }, parts.Select(Values));
        Assert.Equal(new[] { "[pitch 40]: Pitch goes from -12 to +12, so it used 12." }, notes);

        // Mistakes say what happened and use the default; a preset takes no numbers.
        notes.Clear();
        parts = VoiceTags.Split("[echo loud] a [reverb size=9] b [Big cave 5] c", a, "start", [a], null, tags, note: notes.Add);
        Assert.Equal("Echo delay", AudioFilterKinds.Find("echo")!.Settings[0].Named(AudioFilterKinds.Find("echo")!));
        Assert.Equal(new[]
        {
            "[echo loud]: Echo mix should be a number, not \"loud\", so it used 50.",
            "[reverb size=9]: Reverb has no setting called size. It has room, mix.",
            "[Big cave 5]: a preset takes no numbers, so Big cave played as it is saved.",
        }, notes);
        Assert.Equal("preset", parts[^1].Filters[^1].Type);

        // Without values allowed (a viewer), [pitch 12] works as plain [pitch].
        parts = VoiceTags.Split("[pitch 12] hi", a, "start", [a], null, tags, filterValues: false);
        Assert.Equal("0", parts.Single().Filters.Single().Settings["semitones"]);
    }

    [Fact]
    public async Task Viewers_use_filter_tags_only_when_allowed_and_never_with_numbers()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Robo", Engine = "tone", EngineVoice = "t" });
        var off = s.Host.Speech.Speak(new SpeechAsk("hi [echo] there", "Robo", Who: "gear"));
        await off.Spoken;
        Assert.All(off.Parts, p => Assert.Empty(p.TagFilters));
        Assert.Contains("[echo]", off.Parts.Single().Text);   // read as written, like any unknown tag

        var page = new VoiceViewersPage(s.Host, new PresentationTests.FakeShell());
        Assert.False(page.ViewerFilterTags);
        page.ViewerFilterTags = true;
        Assert.True(s.Host.Voices.Settings.ViewerFilterTags);
        var on = s.Host.Speech.Speak(new SpeechAsk("hi [pitch 12] there", "Robo", Who: "gear"));
        await on.Spoken;
        Assert.Equal("0", on.Parts[1].TagFilters.Single().Settings["semitones"]);   // the tag works, the number does not
        var mine = s.Host.Speech.Speak(new SpeechAsk("hi [pitch 12] there", "Robo"));
        await mine.Spoken;
        Assert.Equal("12", mine.Parts[1].TagFilters.Single().Settings["semitones"]);
    }

    [Fact]
    public async Task Speak_lines_write_tags_read_them_back_and_speak_each_line_in_its_voice()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Sgt Johnson", Engine = "tone", EngineVoice = "t" });
        s.Host.Voices.Save(new VoiceAlias { Name = "Wallace", Engine = "tone", EngineVoice = "t" });
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Fart", Files = { new SoundFile { Path = Path.Combine(s.Folder("f.wav"), "f.wav") } } });
        s.Host.Voices.SaveSettings(new VoiceSettings { PreviewDevice = "Headphones" });
        var ui = new PresentationTests.FakeShell();
        var speak = new VoiceSpeakPage(s.Host, ui);
        speak.ModeIndex = 1;   // Lines
        Assert.True(speak.UseLines);
        var lines = speak.Lines;
        Assert.Single(lines.Lines);

        // Build: Sgt Johnson then Wallace with a half-strength echo and a sound after.
        var one = lines.Lines[0];
        one.Voice = lines.Voices.First(v => v.Name == "Sgt Johnson");
        one.Words = "We're all miserable failures!";
        lines.AddLine.Execute(null);
        var two = lines.Lines[1];
        Assert.Equal("Sgt Johnson", two.Voice!.Name);   // a new line starts in the voice before it
        two.Voice = lines.Voices.First(v => v.Name == "Wallace");
        two.Words = "HELP ME LAD";
        two.Sound = lines.Sounds.First(x => x.Name == "Fart");
        two.Filters.Rows.Clear();
        var echo = AudioFilter.New(AudioFilterKinds.Find("echo")!);
        echo.Settings["mix"] = "70";
        Assert.False(two.Filters.AllowsWeights);
        speak.MenuFor(lines.Lines[0]);   // lines have their own right-click menu
        var withEcho = new FiltersEditor([echo], null, variables: false, weights: false);
        Assert.False(withEcho.Rows[0].CanWeigh);
        Assert.DoesNotContain(withEcho.Rows[0].BuildMenu(), m => m.Header.Contains("weight"));
        two.Filters.Rows.Add(withEcho.Rows[0]);
        Assert.Equal("Echo 70", two.FiltersText);
        const string tags = "[Sgt Johnson] We're all miserable failures! [Wallace] [echo 70] HELP ME LAD [Fart]";
        Assert.Equal(tags, speak.Text);
        Assert.Equal(tags, lines.TagText);
        Assert.Equal("Sgt Johnson", speak.Voice!.Name);

        // Tag text back into lines: the sound joins Wallace's line, the echo stays on it.
        speak.UseLines = false;
        speak.Text = "";
        speak.Text = tags;
        speak.UseLines = true;
        Assert.Equal(2, lines.Lines.Count);
        Assert.Equal(("Wallace", "HELP ME LAD", "Fart", "Echo 70"), (lines.Lines[1].Voice!.Name, lines.Lines[1].Words, lines.Lines[1].Sound!.Name, lines.Lines[1].FiltersText));
        Assert.Equal(tags, lines.ToText());
        // Named values and defaults round trip too.
        speak.Text = "[Wallace] [echo delay=500 mix=40] [pitch] hey";
        Assert.Equal("Echo delay=500 mix=40, Pitch", lines.Lines.Single().FiltersText);
        Assert.Equal("[Wallace] [echo delay=500 mix=40] [pitch] hey", lines.ToText());

        // Preview plays the whole message on the preview device, outside the queue.
        speak.Text = tags;
        await speak.Preview.ExecuteAsync();
        Assert.Equal("Headphones", s.Output.Last.Device);
        Assert.Empty(s.Host.Speech.Messages);

        // Speak: each line in its own voice, the echo on Wallace and his sound only.
        speak.Speak.Execute(null);
        var said = s.Host.Speech.Messages.Single();
        await said.Spoken;
        Assert.Equal(new[] { "Sgt Johnson", "Wallace", "Wallace" }, said.Parts.Select(p => p.Voice.Name));
        Assert.Equal(new[] { 0, 1, 1 }, said.Parts.Select(p => p.TagFilters.Count));
        Assert.Equal("Fart", said.Parts[2].Sound!.Name);
        Assert.Single(lines.Lines);   // the box is cleared for the next message
        Assert.Equal("", lines.Lines[0].Words);

        // Use again puts it back as lines; Copy gives the tags.
        await Until(() => speak.Recent.Count == 1);
        speak.UseAgain.Execute(speak.Recent[0]);
        Assert.Equal(2, lines.Lines.Count);
        lines.CopyTags!.Execute(null);
        Assert.Equal(tags, ui.Clipboard);
        ui.Clipboard = "[Wallace] pasted";
        lines.PasteTags!.Execute(null);
        Assert.Equal("pasted", lines.Lines.Single().Words);
    }

    [Fact]
    public void Read_gives_the_message_piece_by_piece_in_order()
    {
        var a = new VoiceAlias { Id = "a", Name = "Ann" };
        var w = new VoiceAlias { Id = "w", Name = "Wallace" };
        var fart = new VoiceSound { Name = "Fart" };
        var parts = VoiceTags.Read("[Fart] [echo 70] Hi [echo] there [Wallace] [nope] lad [/pitch]", [a, w], [fart], FilterTag.All(null));
        Assert.Equal(new[] { "Sound:Fart", "Filter:Echo", "Words:Hi", "FilterOff:Echo", "Words:there", "Voice:Wallace", "Words:[nope] lad", "FilterOff:Pitch" },
            parts.Select(p => p.Kind + ":" + p.Text));
        Assert.Equal("70", parts[1].Filter!.Filter.Settings["mix"]);
    }

    [Fact]
    public async Task Speak_pieces_go_in_any_order_write_tags_read_them_back_and_speak()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Sgt Johnson", Engine = "tone", EngineVoice = "t" });
        s.Host.Voices.Save(new VoiceAlias { Name = "Wallace", Engine = "tone", EngineVoice = "t" });
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Fart", Files = { new SoundFile { Path = Path.Combine(s.Folder("f.wav"), "f.wav") } } });
        s.Host.Voices.SaveSettings(new VoiceSettings { PreviewDevice = "Headphones" });
        var ui = new PresentationTests.FakeShell();
        var speak = new VoiceSpeakPage(s.Host, ui);
        speak.Voice = speak.VoiceChoices.First(v => v.Name == "Sgt Johnson");   // picked on Lines or Advanced
        Assert.True(speak.UsePieces);   // Simple, the pieces, is the default
        Assert.Equal(0, speak.ModeIndex);
        Assert.Equal(new[] { "Simple", "Lines", "Advanced" }, speak.Modes);
        Assert.False(speak.ShowVoice);   // Simple picks voices with pieces
        var b = speak.Pieces;
        Assert.Empty(b.Pieces);   // starts blank

        // A sound and a filter can come before anything is said.
        b.AddPiece.Execute("Sound");
        b.AddPiece.Execute("Filter");
        var echo = b.Pieces[1];
        echo.FilterPick = b.Filters.First(f => f.Name == "Echo");
        Assert.False(echo.Settings!.CanWeigh);
        Assert.DoesNotContain(echo.Settings.BuildMenu(), m => m.Header.Contains("weight"));
        echo.Settings.Settings.First(x => x.Spec.Key == "mix").Value = "70";
        Assert.Equal("70", echo.Summary);
        b.AddPiece.Execute("Words");
        b.Pieces[2].Words = "We're all miserable failures!";
        b.AddPiece.Execute("Voice");
        b.Pieces[3].Voice = b.Voices.First(v => v.Name == "Wallace");
        b.AddPiece.Execute("Filter");
        b.Pieces[4].FilterPick = b.Filters.First(f => f.Name == "Echo");
        b.AddPiece.Execute("Words");
        b.Pieces[5].Words = "HELP ME LAD";
        b.AddPiece.Execute("FilterOff");
        Assert.Equal("Echo", b.Pieces[6].FilterPick!.Name);   // stops the filter turned on before it
        const string tags = "[Fart] [echo 70] We're all miserable failures! [Wallace] [echo] HELP ME LAD [/echo]";
        Assert.Equal(tags, speak.Text);
        Assert.Equal("Sgt Johnson", speak.Voice!.Name);   // pieces never change the voice picked elsewhere

        // Echo twice in a row: the second is written with its value, so it changes echo instead of turning it off.
        b.Duplicate(echo);
        Assert.StartsWith("[Fart] [echo 70] [echo 70] We're", b.ToText());
        b.Remove(b.Pieces[2]);

        // Drag: the sound moves after the words.
        b.Drop(b.Pieces[0], b.Pieces[2], DropPlace.After);
        Assert.Equal("[echo 70] We're all miserable failures! [Fart] [Wallace] [echo] HELP ME LAD [/echo]", b.ToText());
        b.Drop(b.Pieces[2], b.Pieces[0], DropPlace.Before);
        Assert.Equal(tags, b.ToText());

        // Tag text reads back into the same pieces.
        speak.ModeIndex = 2;
        Assert.True(speak.UseText);
        speak.Text = "";
        speak.Text = tags;
        speak.ModeIndex = 0;
        Assert.Equal(new[] { SpeakPieceKind.Sound, SpeakPieceKind.Filter, SpeakPieceKind.Words, SpeakPieceKind.Voice, SpeakPieceKind.Filter, SpeakPieceKind.Words, SpeakPieceKind.FilterOff },
            b.Pieces.Select(p => p.Kind));
        Assert.Equal("70", b.Pieces[1].Summary);
        Assert.Equal(tags, b.ToText());
        speak.Text = "[Wallace] [echo delay=500 mix=40] [pitch] hey";
        Assert.Equal("delay=500 mix=40", b.Pieces[1].Summary);
        Assert.Equal("[Wallace] [echo delay=500 mix=40] [pitch] hey", b.ToText());
        // A filter before a voice applies to it, so a second Echo after the voice changes it instead of turning it off.
        speak.Text = "[echo] [Wallace] hi [echo] bye";
        Assert.Equal(SpeakPieceKind.FilterOff, b.Pieces[3].Kind);
        Assert.Equal("[echo] [Wallace] hi [/echo] bye", b.ToText());
        speak.Text = "[echo] [Wallace] hi";
        b.AddPiece.Execute("Filter");
        b.Pieces[^1].FilterPick = b.Filters.First(f => f.Name == "Echo");
        Assert.StartsWith("[echo] [Wallace] hi [echo ", b.ToText());

        // Preview plays the whole message on the preview device, outside the queue.
        speak.Text = tags;
        await speak.Preview.ExecuteAsync();
        Assert.Equal("Headphones", s.Output.Last.Device);
        Assert.Empty(s.Host.Speech.Messages);

        // Speak: the sound and first words in Sgt Johnson with echo, then Wallace.
        speak.Speak.Execute(null);
        var said = s.Host.Speech.Messages.Single();
        await said.Spoken;
        Assert.Equal(new[] { "Sgt Johnson", "Sgt Johnson", "Wallace" }, said.Parts.Select(p => p.Voice.Name));
        Assert.Equal("Fart", said.Parts[0].Sound!.Name);
        Assert.Equal(new[] { 0, 1, 1 }, said.Parts.Select(p => p.TagFilters.Count));
        Assert.Empty(b.Pieces);   // cleared for the next message

        // Use again puts it back as pieces; Copy gives the tags; Paste reads them in.
        await Until(() => speak.Recent.Count == 1);
        speak.UseAgain.Execute(speak.Recent[0]);
        Assert.Equal(7, b.Pieces.Count);
        b.CopyTags!.Execute(null);
        Assert.Equal(tags, ui.Clipboard);
        ui.Clipboard = "[Wallace] pasted";
        b.PasteTags!.Execute(null);
        Assert.Equal(new[] { "Wallace", "pasted" }, b.Pieces.Select(p => p.IsVoice ? p.Voice!.Name : p.Words));
        Assert.Contains(speak.MenuFor(b.Pieces[0])!, m => m.Header == "Duplicate");
    }

    [Fact]
    public async Task Sound_effects_play_on_their_own_device_so_a_talking_avatar_only_hears_voices()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Ann", Engine = "tone", EngineVoice = "t" });
        var fart = s.Host.Voices.SaveSound(new VoiceSound { Name = "Fart", Files = { new SoundFile { Path = Path.Combine(s.Folder("f.wav"), "f.wav") } } });
        s.Host.Voices.SaveSettings(new VoiceSettings { OutputDevice = "VB-Cable", SoundDevice = "Speakers" });

        var m = s.Host.Speech.Speak(new SpeechAsk("hi [Fart] bye"));
        await m.Spoken;
        Assert.Equal(new[] { "VB-Cable", "Speakers", "VB-Cable" }, s.Output.Played.Select(p => p.Device));
        await s.Host.Speech.PlaySoundNowAsync(fart, null, false, null);
        Assert.Equal("Speakers", s.Output.Last.Device);
        // A step that names a device still wins.
        await s.Host.Speech.PlaySoundNowAsync(fart, "Headphones", false, null);
        Assert.Equal("Headphones", s.Output.Last.Device);

        // The Windows default device, then back with the voices.
        s.Host.Voices.SaveSettings(new VoiceSettings { OutputDevice = "VB-Cable", SoundDevice = VoiceSettings.WindowsDefault });
        await s.Host.Speech.PlaySoundNowAsync(fart, null, false, null);
        Assert.Null(s.Output.Last.Device);
        s.Host.Voices.SaveSettings(new VoiceSettings { OutputDevice = "VB-Cable" });
        await s.Host.Speech.PlaySoundNowAsync(fart, null, false, null);
        Assert.Equal("VB-Cable", s.Output.Last.Device);
    }

    static Task Until(Func<bool> done) => Wait.Until(done);

    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeOutput Output = new() { AutoFinish = true };

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(new FakeVoices());
            Host.Speech.AddEngine(new ToneVoice());
            Host.Speech.Output = Output;
        }

        public string Folder(params string[] names)
        {
            var folder = Path.Combine(Temp.Paths.Root, "Hype");
            Directory.CreateDirectory(folder);
            foreach (var n in names) File.WriteAllBytes(Path.Combine(folder, n), Tone(441, 0.5).ToWav());
            return folder;
        }

        public async Task<(bool Ok, string Log)> Run(Dictionary<string, object?> vars, string kind, params (string K, string V)[] args)
        {
            var step = new Step { Kind = kind };
            foreach (var (k, v) in args) step.Args[k] = v;
            Host.Runtime.Load([new Recipe { Id = "p", Name = "Hype train", Steps = { step } }]);
            var r = await Host.Runtime.RunAsync("p", vars, simulated: false);
            return (r.Success, string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message)));
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    /// <summary>A voice engine that reads everything as half a second of a 441 Hz tone.</summary>
    sealed class ToneVoice : ISpeechEngine
    {
        public string Id => "tone";
        public string Title => "Tone";
        public IReadOnlyList<EngineVoice> Voices() => [new("t", "Tone", "English")];
        public Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct) => Task.FromResult(Tone(441, 0.5));
    }

    static double Peak(SpeechAudio a) => Samples(a).Max(Math.Abs);

    [Fact]
    public async Task Play_sound_from_a_folder_uses_each_sounds_volume_and_weight_with_variables()
    {
        await using var s = new Setup();
        var folder = s.Folder("a.wav", "b.wav");
        var list = FolderSounds.ToJson([new FolderSound { File = "a.wav", Volume = "%vol%", Weight = "1" }, new FolderSound { File = "b.wav", Weight = "%wb%" }]);
        var (ok, log) = await s.Run(new() { ["vol"] = "50", ["wb"] = "0" }, "sound.play",
            ("source", "a folder"), ("folder", folder), ("order", "random"), ("folderSounds", list), ("wait", "true"));
        Assert.True(ok, log);
        // b has weight 0, so a plays, at half its volume.
        Assert.Equal(0.2, Peak(s.Output.Audio.Last()), 2);

        // A bad value from a variable names the file and the setting.
        (ok, log) = await s.Run(new() { ["vol"] = "900", ["wb"] = "1" }, "sound.play",
            ("source", "a folder"), ("folder", folder), ("order", "random"), ("folderSounds", list), ("wait", "true"));
        Assert.False(ok);
        Assert.Contains("a.wav volume should be a whole number from 0 to 200, not \"900\"", log);

        // A file in the list that left the folder is noted once and skipped.
        File.Delete(Path.Combine(folder, "b.wav"));
        (ok, log) = await s.Run(new() { ["vol"] = "100", ["wb"] = "1" }, "sound.play",
            ("source", "a folder"), ("folder", folder), ("folderSounds", list), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Contains("b.wav is no longer in Hype, so it was skipped.", log);
    }

    [Fact]
    public async Task A_sound_on_Voice_Sounds_keeps_its_folder_list_and_filters()
    {
        await using var s = new Setup();
        var folder = s.Folder("a.wav");
        s.Host.Voices.SaveSound(new VoiceSound
        {
            Name = "Hype",
            Files = [new SoundFile { Path = folder, Folder = true, Sounds = [new FolderSound { File = "a.wav", Volume = "50" }] }],
            Filters = [new AudioFilter { Type = "echo", Settings = { ["delay"] = "400", ["repeats"] = "0" } }],
        });
        var (ok, log) = await s.Run(new(), "sound.play", ("source", "your sound"), ("sound", "Hype"), ("wait", "true"));
        Assert.True(ok, log);
        var played = s.Output.Audio.Last();
        Assert.True(played.Duration.TotalSeconds > 0.85, $"no echo tail: {played.Duration.TotalSeconds:0.00} s");
        Assert.InRange(Peak(played), 0.15, 0.25);

        // Saved values out of range are refused when saving.
        Assert.Contains("Echo delay goes from", Assert.Throws<InvalidOperationException>(() => s.Host.Voices.SaveSound(new VoiceSound
            { Name = "Bad", Files = [Path.Combine(folder, "a.wav")], Filters = [new AudioFilter { Type = "echo", Settings = { ["delay"] = "9000" } }] })).Message);
    }

    [Fact]
    public async Task Play_sound_filters_take_variables_and_a_missing_preset_fails_with_its_name()
    {
        await using var s = new Setup();
        var folder = s.Folder("a.wav");
        var file = Path.Combine(folder, "a.wav");
        var filters = AudioFilter.ToJson([new AudioFilter { Type = "speed", Settings = { ["percent"] = "%fast%" } }]);
        var (ok, log) = await s.Run(new() { ["fast"] = "200" }, "sound.play", ("source", "a file"), ("path", file), ("filters", filters), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Equal(0.25, s.Output.Audio.Last().Duration.TotalSeconds, 1);
        Assert.Contains("Played a at 200% speed.", log);

        (ok, log) = await s.Run(new(), "sound.play", ("source", "a file"), ("path", file), ("filters", AudioFilter.ToJson([AudioFilter.Preset("Cave")])), ("wait", "true"));
        Assert.False(ok);
        Assert.Contains("there is no filter preset called Cave", log);

        s.Host.FilterPresets.Save(new AudioFilterPreset { Name = "Cave", Filters = [new AudioFilter { Type = "echo", Settings = { ["delay"] = "500" } }] });
        (ok, log) = await s.Run(new(), "sound.play", ("source", "a file"), ("path", file), ("filters", AudioFilter.ToJson([AudioFilter.Preset("Cave")])), ("wait", "true"));
        Assert.True(ok, log);
        Assert.True(s.Output.Audio.Last().Duration.TotalSeconds > 0.95);
    }

    [Fact]
    public async Task Voices_and_the_Speak_step_run_their_filters()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Robo", Engine = "tone", EngineVoice = "t", Filters = [new AudioFilter { Type = "speed", Settings = { ["percent"] = "200" } }] });
        var (ok, log) = await s.Run(new(), "tts.speak", ("text", "hello"), ("voice", "Robo"), ("wait", "true"));
        Assert.True(ok, log);
        var plain = s.Output.Audio.Last().Duration.TotalSeconds;
        Assert.InRange(plain, 0.15, 0.3);

        // The Speak step's echo comes after the voice's own speed.
        var echo = AudioFilter.ToJson([new AudioFilter { Type = "echo", Settings = { ["delay"] = "%d%", ["repeats"] = "0" } }]);
        (ok, log) = await s.Run(new() { ["d"] = "500" }, "tts.speak", ("text", "hello again"), ("voice", "Robo"), ("filters", echo), ("wait", "true"));
        Assert.True(ok, log);
        Assert.True(s.Output.Audio.Last().Duration.TotalSeconds > plain + 0.4, log);

        // The editor catches a bad typed value.
        var handler = s.Host.Steps.Find("tts.speak")!;
        Assert.Contains(handler.Validate(new Step { Kind = "tts.speak", Args = { ["text"] = "hi", ["filters"] = AudioFilter.ToJson([new AudioFilter { Type = "echo", Settings = { ["delay"] = "9" } }]) } }),
            e => e.Contains("Echo delay goes from 20 ms"));
    }

    [Fact]
    public async Task Audio_filters_page_hears_a_preset_on_a_voice_and_Voices_lists_each_voices_filters()
    {
        await using var s = new Setup();
        var cave = new AudioFilterPreset { Name = "Cave", Filters = [new AudioFilter { Type = "echo", Settings = { ["delay"] = "500", ["repeats"] = "0" } }] };
        s.Host.FilterPresets.Save(cave);
        s.Host.Voices.Save(new VoiceAlias
        {
            Name = "Robo", Engine = "tone", EngineVoice = "t",
            Filters = [new AudioFilter { Type = "speed", Settings = { ["percent"] = "200" } }, new AudioFilter { Type = AudioFilter.PresetType, Settings = { ["preset"] = cave.Id } },
                       new AudioFilter { Type = "reverb", On = "false" }],
        });
        var ui = new PresentationTests.FakeShell();

        // With no sounds, the voice is there to hear the preset on, with a line it reads.
        var page = new Cuetra.Presentation.AudioFiltersPage(s.Host, ui);
        Assert.Equal(new[] { "Voices", "Robo" }, page.TrySources.Select(t => t.Header ?? t.Name));
        var robo = page.TrySources[1];
        Assert.True(robo.IsVoice);
        Assert.Equal(robo, page.TrySource);   // a list rebuilt after a save still matches the pick
        Assert.True(page.TriesVoice);
        Assert.Equal("Hi, I am Robo.", page.TryTextHint);

        // It hears the preset alone: the echo, without the voice's own double speed.
        page.TryText = "testing";
        await page.Hear.ExecuteAsync();
        Assert.True(string.IsNullOrEmpty(page.Message), page.Message);
        Assert.InRange(s.Output.Audio.Last().Duration.TotalSeconds, 0.9, 1.2);

        // Sounds come after voices, under their title and by category; picking one hides the line.
        File.WriteAllBytes(Path.Combine(s.Temp.Paths.Root, "boom.wav"), Tone(441, 0.5).ToWav());
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Boom", Group = "Hype", Files = { new SoundFile { Path = Path.Combine(s.Temp.Paths.Root, "boom.wav") } } });
        Assert.Equal(new[] { "Voices", "Robo", "Sounds", "Hype", "Boom" }, page.TrySources.Select(t => t.Header ?? t.Name));
        Assert.Equal("Robo", page.TrySource!.Name);   // the pick stays when the list changes
        page.TrySource = page.TrySources[3];          // a title is not a pick
        Assert.Equal("Robo", page.TrySource!.Name);
        page.TrySource = page.TrySources[4];
        Assert.False(page.TriesVoice);

        // Voices names its filters that are on, the preset by name, and follows a rename.
        var voices = new Cuetra.Presentation.VoicesPage(s.Host, ui);
        Assert.Equal("Speed, Cave", voices.Rows.Single().FiltersText);
        cave.Name = "Deep cave";
        s.Host.FilterPresets.Save(cave);
        Assert.Equal("Speed, Deep cave", new Cuetra.Presentation.VoicesPage(s.Host, ui).Rows.Single().FiltersText);
    }

    [Fact]
    public void A_weight_is_off_by_default_and_weighted_filters_take_turns_by_weight()
    {
        // No weight: always runs. Weights: one of them each time, by weight; 0 never.
        var chain = new List<AudioFilter>
        {
            new() { Type = "reverb" },
            new() { Type = "echo", Weight = "1" },
            new() { Type = "lowpass", Weight = "0" },
            new() { Type = "pitch", Weight = "%w%", Settings = { ["semitones"] = "2" } },
        };
        Assert.Null(new AudioFilter { Type = "echo" }.Weight);
        Assert.DoesNotContain("weight", AudioFilter.ToJson([new AudioFilter { Type = "echo" }]), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("2", AudioFilter.Parse(AudioFilter.ToJson([new AudioFilter { Type = "echo", Weight = "2" }]), "t").Single().Weight);

        var rng = new Random(7);
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < 2000; i++)
        {
            var ready = AudioFilterChain.Prepare(chain, t => t.Replace("%w%", "3"), null, rng, "Test");
            Assert.Equal("reverb", ready[0].Kind.Id);
            Assert.Equal(2, ready.Count);
            counts[ready[1].Kind.Id] = counts.GetValueOrDefault(ready[1].Kind.Id) + 1;
        }
        Assert.False(counts.ContainsKey("lowpass"));
        Assert.InRange(counts["pitch"] / (double)counts["echo"], 2.6, 3.4);

        // Every weight 0: none of the weighted ones runs, the rest still do.
        var none = AudioFilterChain.Prepare([new AudioFilter { Type = "reverb" }, new AudioFilter { Type = "echo", Weight = "0" }], null, null, rng, "Test");
        Assert.Equal(new[] { "reverb" }, none.Select(r => r.Kind.Id));

        // A bad weight names the filter and the step.
        var ex = Assert.Throws<InvalidOperationException>(() => AudioFilterChain.Prepare([new AudioFilter { Type = "echo", Weight = "lots" }], null, null, rng, "Speak step"));
        Assert.Equal("Speak step: Echo weight should be a number from 0 to 1000, not \"lots\".", ex.Message);
    }

    [Fact]
    public void Filter_tags_turn_a_filter_on_for_what_follows_until_the_same_tag_or_a_new_voice()
    {
        var a = new VoiceAlias { Id = "a", Name = "Ann" };
        var b = new VoiceAlias { Id = "b", Name = "Echo Chamber" };
        var boom = new VoiceSound { Name = "Boom" };
        var cave = new FilterTag("Cave", AudioFilter.Preset("cave01"));
        var tags = FilterTag.All(null).Append(cave).ToList();
        string Show(SpeechSegment x) => x.Text + "|" + string.Join("+", x.Filters.Select(f => f.Type == AudioFilter.PresetType ? f.Settings["preset"] : f.Type));

        var parts = VoiceTags.Split("hi [echo] there [boom] [Cave] deep [echo] still [/cave] plain [Ann] fresh [nope] stays", a, "start", [a, b], [boom], tags);
        Assert.Equal(new[] { "hi|", "there|echo", "[Boom]|echo", "deep|echo+cave01", "still|cave01", "plain fresh [nope] stays|" }, parts.Select(Show));

        // A voice switch starts plain; a filter's full name beats the start of a voice's name.
        parts = VoiceTags.Split("[echo] one [Echo Chamber] two", a, "start", [a, b], null, tags);
        Assert.Equal(new[] { ("Ann", "one|echo"), ("Echo Chamber", "two|") }, parts.Select(x => (x.Voice.Name, Show(x))));
        // Without filters to look at, [echo] is left as it is.
        Assert.Equal("[echo] one", VoiceTags.Split("[echo] one", a, "start", [a]).Single().Text);
    }

    [Fact]
    public async Task Speak_runs_the_filters_its_tags_turn_on()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Robo", Engine = "tone", EngineVoice = "t" });
        var (ok, log) = await s.Run(new(), "tts.speak", ("text", "plain words [echo] with an echo"), ("voice", "Robo"), ("wait", "true"));
        Assert.True(ok, log);
        var played = s.Output.Audio.ToList();
        Assert.Equal(2, played.Count);
        Assert.True(played[1].Duration.TotalSeconds > played[0].Duration.TotalSeconds + 0.2, log);   // the echo's tail
        var said = s.Host.Speech.Messages.Single();
        Assert.Empty(said.Parts[0].TagFilters);
        Assert.Equal("echo", said.Parts[1].TagFilters.Single().Type);
        Assert.Equal("plain words with an echo", said.Text.Replace("[echo] ", ""));
    }

    [Fact]
    public void The_original_sound_can_take_turns_with_weighted_filters()
    {
        // Original 2, Echo 1: clean about two times in three. Unweighted filters still always run.
        var chain = new List<AudioFilter> { new() { Type = "reverb" }, new() { Type = "echo", Weight = "1" }, AudioFilter.Original("%clean%") };
        var rng = new Random(3);
        var clean = 0;
        for (var i = 0; i < 3000; i++)
        {
            var ready = AudioFilterChain.Prepare(chain, t => t.Replace("%clean%", "2"), null, rng, "Test");
            Assert.Equal("reverb", ready[0].Kind.Id);
            if (ready.Count == 1) clean++;
        }
        Assert.InRange(clean / 3000.0, 0.62, 0.71);
        // Without a weight, or with no weighted filters, it changes nothing and never fails.
        Assert.Equal(new[] { "echo" }, AudioFilterChain.Prepare([new AudioFilter { Type = "echo" }, new AudioFilter { Type = AudioFilter.OriginalType }], null, null, rng, "Test").Select(r => r.Kind.Id));
        Assert.Empty(AudioFilterChain.Check(chain, null, "Test"));
        Assert.Equal("Reverb, Echo", AudioFilterChain.Names(chain));
        var json = AudioFilter.ToJson([AudioFilter.Original("2")]);
        Assert.DoesNotContain("isOriginal", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("2", AudioFilter.Parse(json, "t").Single(f => f.IsOriginal).Weight);
    }
}

