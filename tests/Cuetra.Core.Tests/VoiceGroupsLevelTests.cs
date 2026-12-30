using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Voices in categories and folders, Random from a category, volume over 100% and Even out
/// loudness (measured on real Windows voice recordings), pronunciation rules, %voices% and
/// %sounds%, Refresh voices, the Voices and Sounds lists on Speak, and the shorter hand-overs.
/// </summary>
public class VoiceGroupsLevelTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly FakeShell Ui = new();

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.Output = Output;
        }

        public VoiceAlias Voice(string name, string? group = null, string? folder = null, bool enabled = true) =>
            Host.Voices.Save(new VoiceAlias { Name = name, EngineVoice = "david", Group = group, Folder = folder, Enabled = enabled });

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static SpeechAudio Sample(string file) =>
        AudioFormats.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Audio", file)), null, file);

    // ---- Loudness, on real speech

    [Fact]
    public void Even_out_loudness_brings_a_quiet_and_a_loud_voice_to_the_same_level_without_clipping()
    {
        var loud = Sample("loud-voice.wav");
        var quiet = Sample("quiet-voice.wav");
        var (l, q) = (AudioLevel.Loudness(loud), AudioLevel.Loudness(quiet));
        Assert.True(l - q > 12, $"The samples should differ a lot: loud {l:0.0} dB, quiet {q:0.0} dB.");

        var a = AudioLevel.Level(loud, 100, normalize: true);
        var b = AudioLevel.Level(quiet, 100, normalize: true);
        Assert.InRange(Math.Abs(AudioLevel.Loudness(a) - AudioLevel.Loudness(b)), 0, 1.5);
        Assert.InRange(AudioLevel.Loudness(b), AudioLevel.TargetDb - 2, AudioLevel.TargetDb + 1);
        Assert.True(AudioLevel.PeakDb(a) <= AudioLevel.CeilingDb + 0.1);
        Assert.True(AudioLevel.PeakDb(b) <= AudioLevel.CeilingDb + 0.1);
        Assert.Equal(loud.Duration, a.Duration);   // the limiter changes level, never length
    }

    [Fact]
    public void Volume_over_100_makes_a_voice_louder_and_the_limiter_keeps_it_under_full_scale()
    {
        var loud = Sample("loud-voice.wav");
        Assert.Same(loud, AudioLevel.Level(loud, 100, normalize: false));   // 100% and no Normalize: left alone
        var boosted = AudioLevel.Level(loud, 200, normalize: false);
        Assert.True(AudioLevel.Loudness(boosted) > AudioLevel.Loudness(loud) + 3);
        Assert.True(AudioLevel.PeakDb(boosted) <= AudioLevel.CeilingDb + 0.1, $"Peak {AudioLevel.PeakDb(boosted):0.00} dB clips.");

        var quiet = Sample("quiet-voice.wav");
        var twice = AudioLevel.Level(quiet, 200, normalize: false);
        Assert.InRange(AudioLevel.Loudness(twice) - AudioLevel.Loudness(quiet), 5.5, 6.5);   // 200% is +6 dB where nothing peaks
    }

    [Fact]
    public void The_silence_windows_voices_put_around_a_clip_is_trimmed_to_40_ms()
    {
        var loud = Sample("loud-voice.wav");
        var (lead, tail) = AudioLevel.Silence(loud);
        Assert.True(lead + tail > TimeSpan.FromMilliseconds(200), $"lead {lead.TotalMilliseconds} ms, tail {tail.TotalMilliseconds} ms");
        var trimmed = AudioLevel.TrimSilence(loud, SpeechQueue.EdgeSilence);
        var (l2, t2) = AudioLevel.Silence(trimmed);
        Assert.InRange(l2.TotalMilliseconds, 0, 41);
        Assert.InRange(t2.TotalMilliseconds, 0, 41);
        Assert.InRange(((loud.Duration - trimmed.Duration) - ((lead - l2) + (tail - t2))).Duration().TotalMilliseconds, 0, 1);
        var silent = new SpeechAudio(new byte[4410], 22050, 1, 16);
        Assert.Same(silent, AudioLevel.TrimSilence(silent, SpeechQueue.EdgeSilence));
    }

    [Fact]
    public async Task The_queue_trims_boosts_and_plays_a_boosted_voice_at_full_player_volume()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Quiet", EngineVoice = "david", Volume = 150, Normalize = true });
        Assert.Contains("0 to 200", s.Host.Voices.Problem(new VoiceAlias { Name = "Loud", EngineVoice = "david", Volume = 201 }));
        // Speech with silence around it: 200 ms, 0.1 s of tone, 500 ms.
        var pcm = new byte[(4410 + 2205 + 11025) * 2];
        for (var i = 4410; i < 4410 + 2205; i++) { var v = (short)(Math.Sin(i * 0.2) * 3000); pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8); }
        var clip = new SpeechAudio(pcm, 22050, 1, 16);
        var ready = SpeechQueue.Ready(clip, s.Host.Voices.Find("Quiet")!);
        Assert.InRange(ready.Duration.TotalMilliseconds, 100, 185);
        Assert.True(AudioLevel.Loudness(ready) > AudioLevel.Loudness(clip) + 6);

        var m = s.Host.Speech.Speak(new SpeechAsk("hello there", "Quiet"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(100, s.Output.Last.Volume);   // the boost is in the audio; the player never goes over 100
    }

    // ---- Categories and Random from

    [Fact]
    public async Task Random_from_a_category_or_folder_picks_only_its_voices_that_are_on()
    {
        await using var s = new Setup();
        s.Voice("Chief", "Halo");
        s.Voice("Arbiter", "Halo", "Elites");
        s.Voice("Grunt", "Halo", "Elites", enabled: false);
        s.Voice("Spongebob", "Bikini Bottom");
        s.Voice("Narrator");
        Assert.Equal(["Random from Halo", "Random from Halo / Elites", "Random from Bikini Bottom"], VoiceGroups.Names(s.Host.Voices.All));
        Assert.Contains("Random from Halo / Elites", s.Host.Speech.VoiceNames());

        var picked = new HashSet<string>();
        for (var i = 0; i < 40; i++)
        {
            var m = s.Host.Speech.Speak(new SpeechAsk("hi", "Random from halo"));
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
            picked.Add(m.Voices);
        }
        Assert.Equal(["Arbiter", "Chief"], picked.Order());
        var elite = s.Host.Speech.Speak(new SpeechAsk("hi", "Random from Halo / Elites"));
        Assert.Equal("Arbiter", elite.Voices);
        Assert.Contains("a random voice from Halo / Elites", elite.Parts[0].Why);
        var ex = Assert.Throws<InvalidOperationException>(() => s.Host.Speech.Speak(new SpeechAsk("hi", "Random from Simpsons")));
        Assert.Contains("Your categories: Halo, Bikini Bottom", ex.Message);
        // A viewer can get one too: picked once, then kept.
        Assert.Equal("Spongebob", s.Host.Speech.SetViewerVoice("mia", "Random from Bikini Bottom", "test")!.Name);
    }

    [Fact]
    public async Task Voices_page_lists_categories_and_folders_moves_voices_and_keeps_the_drag_order()
    {
        await using var s = new Setup();
        s.Voice("A", "Halo");
        s.Voice("B", "Halo", "Elites");
        s.Voice("C");
        var page = new VoicesPage(s.Host, s.Ui);
        Assert.Contains(page.List.Rows, r => r is ListHeaderRow { Key: "Halo" });
        Assert.Contains(page.List.Rows, r => r is ListFolderRow { Name: "Elites" });
        VoiceRow R(string n) => page.List.Rows.OfType<VoiceRow>().Single(r => r.Name == n);
        page.Drop(R("C"), R("A"), DropPlace.Before);
        var c = s.Host.Voices.Find("C")!;
        Assert.Equal("Halo", c.Group);
        Assert.Equal(["C", "A", "B"], s.Host.Voices.All.Select(v => v.Name));
        Assert.Contains(page.MenuFor(R("A"))!, e => e.Header == "Category");
        // Saved and read back.
        var again = new VoiceStore(s.Host.Paths.Voice, s.Host.Activity);
        Assert.Equal(("Halo", "Elites"), (again.Find("B")!.Group, again.Find("B")!.Folder));
        // The editor saves a boost and Even out loudness.
        s.Ui.Answers.Enqueue(d => { var e = (VoiceEditorDialog)d; e.Volume = 260; e.Normalize = true; e.Ok.Execute(null); });
        page.Edit(s.Host.Voices.Find("A"));
        Assert.Equal((200, true), (s.Host.Voices.Find("A")!.Volume, s.Host.Voices.Find("A")!.Normalize));
        Assert.Equal("200%, even", R("A").VolumeText);
    }

    // ---- Pronunciation

    [Fact]
    public void Pronunciation_changes_whole_words_in_any_case_and_a_rule_for_one_voice_wins()
    {
        var bob = new VoiceAlias { Id = "bob", Name = "Bob" };
        var ann = new VoiceAlias { Id = "ann", Name = "Ann" };
        var rules = new[]
        {
            new Pronunciation { Written = "RG", Spoken = "Red Gear" },
            new Pronunciation { Written = "rg", Spoken = "Our Gear", VoiceId = "bob" },
            new Pronunciation { Written = "gg", Spoken = "good game", Enabled = false },
            new Pronunciation { Written = "lol", Spoken = "ha, heh" },
        };
        var rng = new Random(1);
        Assert.Equal("Red Gear and Red Gear but not RGB gg", Pronouncer.Apply("RG and rg but not RGB gg", ann, rules, rng));
        Assert.Equal("Our Gear wins", Pronouncer.Apply("RG wins", bob, rules, rng));
        var said = Enumerable.Range(0, 30).Select(_ => Pronouncer.Apply("lol", ann, rules, rng)).ToHashSet();
        Assert.Equal(["ha", "heh"], said.Order());
    }

    [Fact]
    public async Task Pronunciation_changes_what_the_voice_says_while_captions_keep_what_was_written()
    {
        await using var s = new Setup();
        var ann = s.Voice("Ann");
        s.Host.Voices.SavePronunciation(new Pronunciation { Written = "RG", Spoken = "Red Gear" });
        Assert.Contains("already a rule", s.Host.Voices.Problem(new Pronunciation { Written = "rg", Spoken = "x" }));
        Assert.Contains("how to say it", s.Host.Voices.Problem(new Pronunciation { Written = "x", Spoken = " , " }));
        s.Host.Voices.SavePronunciation(new Pronunciation { Written = "hi", Spoken = "hello", VoiceId = ann.Id, Hidden = true });

        var m = s.Host.Speech.Speak(new SpeechAsk("hi from RG", "Ann"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("hello from Red Gear", s.Output.Texts.Last());
        Assert.Equal("hi from RG", m.Text);
        Assert.Equal("hi from RG", m.Parts[0].Text);

        // The page hides a hidden word, and deleting the voice takes its own rules with it.
        var page = new VoicePronunciationPage(s.Host, s.Ui);
        Assert.Equal(["RG", "\u2022\u2022\u2022"], page.Rows.Select(r => r.Written));
        Assert.Equal(["All voices", "Ann"], page.Rows.Select(r => r.Voice));
        s.Ui.Answers.Enqueue(d => { var e = (PronunciationDialog)d; e.Written = "brb"; e.Spoken = "be right back"; e.Voice = "Ann"; e.Ok.Execute(null); });
        page.Add.Execute(null);
        Assert.Equal(3, page.Rows.Count);
        var store = new VoiceStore(s.Host.Paths.Voice, s.Host.Activity);
        Assert.Equal(3, store.Pronunciations.Count);
        s.Host.Voices.Delete(ann.Id);
        Assert.Equal(["RG"], s.Host.Voices.Pronunciations.Select(p => p.Written));
    }

    // ---- Variables and Refresh voices

    [Fact]
    public async Task Voices_and_sounds_variables_list_the_ones_that_are_on_in_any_recipe()
    {
        await using var s = new Setup();
        s.Voice("Plankton");
        s.Voice("Hidden", enabled: false);
        s.Voice("Spongebob");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "boom" });
        Assert.Equal("Plankton, Spongebob", s.Host.Runtime.HostValues!("voices"));
        Assert.Equal("[Plankton], [Spongebob]", s.Host.Runtime.HostValues!("voiceTags"));
        Assert.Equal(2, s.Host.Runtime.HostValues!("voiceCount"));
        Assert.Equal("boom", s.Host.Runtime.HostValues!("SOUNDS"));
        Assert.Equal(1, s.Host.Runtime.HostValues!("soundCount"));
        Assert.Null(s.Host.Runtime.HostValues!("nope"));
        s.Host.FilterPresets.Save(new AudioFilterPreset { Name = "Cave" });
        Assert.StartsWith("Cave, Pitch, Speed, ", (string)s.Host.Runtime.HostValues!("filters")!);
        Assert.StartsWith("[Cave], [Pitch]", (string)s.Host.Runtime.HostValues!("filterTags")!);
        Assert.Equal(AudioFilterKinds.All.Count + 1, s.Host.Runtime.HostValues!("filterCount"));

        var steps = new List<Cuetra.Core.Recipes.Step> { new() { Kind = "global.set", Args = new() { ["name"] = "said", ["value"] = "Voices (%voiceCount%): %voices%" } } };
        var run = await s.Host.Runtime.RunStepsAsync("Voice list", steps, null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Equal("Voices (2): Plankton, Spongebob", s.Host.Variables.GetGlobal("said")?.Value);
    }

    sealed class Reloading : ISpeechEngine
    {
        public int Reloads;
        public List<EngineVoice> List = [new("a", "A", "English")];
        public string Id => VoiceAlias.WindowsEngineId;
        public string Title => "Windows";
        public IReadOnlyList<EngineVoice> Voices() => List;
        public Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct) => throw new NotSupportedException();
        public void ReloadVoices() { Reloads++; List = [.. List, new("b", "B", "English")]; }
    }

    [Fact]
    public async Task Refresh_voices_looks_again_in_windows_and_says_what_it_found()
    {
        await using var s = new Setup();
        var engine = new Reloading();
        s.Host.Speech.AddEngine(engine);   // takes the Windows slot from the fake
        var page = new VoicesPage(s.Host, s.Ui);
        page.RefreshVoices.Execute(null);
        await Until(() => page.Message == "Voices found: 2 in Windows.");
        Assert.Equal(1, engine.Reloads);
        Assert.Contains(s.Host.Activity.Snapshot(), e => e.Message == "Voices found: 2 in Windows.");
    }

    // ---- Speak page lists

    [Fact]
    public async Task Speak_has_voices_and_sounds_lists_by_category_and_a_pick_adds_its_tag()
    {
        await using var s = new Setup();
        s.Voice("Narrator");
        s.Voice("Chief", "Halo");
        s.Voice("Arbiter", "Halo", "Elites");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "boom", Group = "Hype" });
        var speak = new VoiceSpeakPage(s.Host, s.Ui);
        Assert.Equal(["[Narrator]", "Halo", "[Chief]", "Halo / Elites", "[Arbiter]"], speak.VoiceTags.Select(t => t.Header ?? t.Tag));
        Assert.Equal(["Hype", "[boom]"], speak.SoundTags.Select(t => t.Header ?? t.Tag));
        speak.Text = "hi";
        speak.PickedTag = speak.VoiceTags[1];   // a title: nothing happens
        Assert.Equal("hi", speak.Text);
        speak.PickedTag = speak.VoiceTags[4];
        speak.PickedTag = speak.SoundTags[1];
        Assert.Equal("hi [Arbiter] [boom] ", speak.Text);
        Assert.Null(speak.PickedTag);
    }

    // ---- Hand-overs

    [Fact]
    public void Timed_output_splits_each_hand_over_into_where_the_time_went()
    {
        var clips = new[]
        {
            new TimedOutput.Clip { Asked = 0, Started = 10, Length = 1000, Lead = 5, Tail = 40 },
            new TimedOutput.Clip { Asked = 1030, Started = 1042, Length = 500, Lead = 40, Tail = 0 },
            new TimedOutput.Clip { Asked = 1300, Started = 1301, Length = 100 },   // overlapped: not a hand-over
        };
        clips[0].GetType().GetProperty("Finished")!.SetValue(clips[0], 1020.0);
        clips[1].GetType().GetProperty("Finished")!.SetValue(clips[1], 1550.0);
        var gap = Assert.Single(TimedOutput.Gaps(clips));
        Assert.Equal(new TimedOutput.Gap(40, 10, 10, 12, 40), gap);
        Assert.Equal(112, gap.Total);
        Assert.Contains("average 112 ms", TimedOutput.Report("t", [gap]));
    }

    [Fact]
    public async Task Timed_output_records_real_queue_hand_overs()
    {
        await using var s = new Setup();
        s.Voice("Ann");
        s.Voice("Bob");
        var timed = new TimedOutput(s.Output);
        s.Host.Speech.Output = timed;
        var m = s.Host.Speech.Speak(new SpeechAsk("[Ann] one [Bob] two [Ann] three"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, timed.Clips.Count);
        Assert.All(timed.Clips, c => Assert.False(double.IsNaN(c.Finished)));
    }
}
