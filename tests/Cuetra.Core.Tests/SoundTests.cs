using System.Collections.Concurrent;
using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Play sound: your sound, a file or a folder, right now or after the speech queue; Stop sound; old
/// sound steps opening as Play sound; and folders inside Voice > Sounds.
/// </summary>
public class SoundTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly ConcurrentQueue<ShowEvent> Events = new();
        readonly IDisposable _sub;

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(new FakeVoices());
            Host.Speech.Output = Output;
            _sub = Host.Bus.Subscribe("test", (ev, _) => { if (ev.Type.StartsWith("voice.sound")) Events.Enqueue(ev); return Task.CompletedTask; });
        }

        /// <summary>A WAV whose samples spell the text, so the fake output shows which file played.</summary>
        public string Wav(string name, string text)
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new SpeechAudio(Encoding.ASCII.GetBytes(text), 22050, 1, 16).ToWav());
            return path;
        }

        public async Task<(bool Ok, string Log)> Run(params (string K, string V)[] args) => await Run("sound.play", null, args);

        public async Task<(bool Ok, string Log)> Run(string kind, Dictionary<string, object?>? vars, params (string K, string V)[] args)
        {
            var step = new Step { Kind = kind };
            foreach (var (k, v) in args) step.Args[k] = v;
            Host.Runtime.Load([new Recipe { Id = "p", Name = "Sounds", Steps = { step,
                new Step { Kind = "log", Args = { ["message"] = "NAME %soundName% FILE %soundFile% PATH %soundPath%" } } } }]);
            var r = await Host.Runtime.RunAsync("p", vars ?? new(), simulated: false);
            return (r.Success, string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message)));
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

    [Theory]
    [InlineData("https://example.org/test.wav", "10")]
    [InlineData(@"\\server\music\test.wav", "10")]
    [InlineData(@"C:\audio\{message}.wav", "10")]
    [InlineData(@"C:\audio\ok.wav", "101")]
    [InlineData(@"C:\audio\notes.txt", "50")]
    [InlineData("test.wav", "50")]
    public void Rejects_files_that_are_not_sounds_on_this_PC(string path, string volume)
    {
        Assert.NotEmpty(StepRegistry.CreateDefault().Validate([new Step { Kind = "sound.play",
            Args = { ["source"] = "a file", ["path"] = path, ["volume"] = volume } }]));
    }

    [Fact]
    public void Old_sound_steps_open_as_Play_sound_with_their_settings()
    {
        var recipe = new Recipe { Id = "old", Steps = {
            new Step { Kind = "sound.folder", Args = { ["folder"] = @"C:\Sounds", ["order"] = "in order", ["volume"] = "40" } },
            new Step { Kind = "if", Then = [new Step { Kind = "tts.sound", Args = { ["sound"] = "boom", ["wait"] = "true" } }],
                Else = [new Step { Kind = "tts.sound", Args = { ["sound"] = "boom", ["when"] = "right now" } }] },
            new Step { Kind = "sound.play", Args = { ["path"] = @"C:\Sounds\a.wav" } } } };
        Assert.True(RecipeStore.Upgrade(recipe));
        var folder = recipe.Steps[0];
        Assert.Equal(("sound.play", "a folder", "in order", "40"), (folder.Kind, folder.Arg("source"), folder.Arg("order"), folder.Arg("volume")));
        var queued = recipe.Steps[1].Then![0];
        Assert.Equal(("sound.play", "your sound", "after the speech queue", "true"), (queued.Kind, queued.Arg("source"), queued.Arg("when"), queued.Arg("wait")));
        Assert.Equal("right now", recipe.Steps[1].Else![0].Arg("when"));
        Assert.Equal("a file", recipe.Steps[2].Arg("source"));
        Assert.False(RecipeStore.Upgrade(recipe));
        Assert.Null(Catalog.Step("sound.folder"));
        Assert.Equal("Sound > Play sound", Catalog.Step("sound.play")!.Path);
    }

    [Fact]
    public async Task A_file_plays_right_now_from_a_variable_and_a_far_away_path_is_refused()
    {
        await using var s = new Setup();
        var file = s.Wav("horn.wav", "HORN");
        var (ok, log) = await s.Run("sound.play", new() { ["clip"] = file },
            ("source", "a file"), ("path", "%clip%"), ("wait", "true"), ("playOn", "Headphones"));
        Assert.True(ok, log);
        Assert.Equal(("HORN", "Headphones"), (s.Output.Last.Text, s.Output.Last.Device));
        Assert.Contains($"NAME horn FILE horn.wav PATH {file}", log);
        await Until(() => s.Events.Any(e => e.Type == SpeechQueue.SoundFinishedType), "sound finished");

        (ok, log) = await s.Run("sound.play", new() { ["clip"] = @"\\server\share\horn.wav" }, ("source", "a file"), ("path", "%clip%"));
        Assert.False(ok);
        Assert.Contains(@"\\server\share\horn.wav is not a file on this PC", log);
        Assert.Single(s.Output.Played);
    }

    [Fact]
    public async Task A_folder_shuffles_every_file_once_and_in_order_goes_round()
    {
        await using var s = new Setup();
        foreach (var (n, t) in new[] { ("a.wav", "AAAA"), ("b.wav", "BBBB"), ("c.wav", "CCCC") }) s.Wav(Path.Combine("Hype", n), t);
        s.Wav(Path.Combine("Hype", "deep", "d.wav"), "DDDD");
        File.WriteAllText(Path.Combine(s.Temp.Paths.Root, "Hype", "notes.txt"), "not a sound");
        var dir = Path.Combine(s.Temp.Paths.Root, "Hype");
        for (var i = 0; i < 3; i++) Assert.True((await s.Run(("source", "a folder"), ("folder", dir), ("wait", "true"))).Ok);
        Assert.Equal(["AAAA", "BBBB", "CCCC"], s.Output.Texts.Order().ToArray());
        Assert.True((await s.Run(("source", "a folder"), ("folder", dir), ("subfolders", "true"), ("order", "in order"), ("wait", "true"))).Ok);
        Assert.True((await s.Run(("source", "a folder"), ("folder", dir + "\\"), ("subfolders", "true"), ("order", "in order"), ("wait", "true"))).Ok);
        Assert.Equal(["AAAA", "BBBB"], s.Output.Texts.Skip(3).ToArray());

        Directory.CreateDirectory(Path.Combine(s.Temp.Paths.Root, "Empty"));
        var (ok, log) = await s.Run(("source", "a folder"), ("folder", Path.Combine(s.Temp.Paths.Root, "Empty")), ("wait", "true"));
        Assert.True(ok, log);   // nothing to play is a warning and a Sound failed event, like in a message
        Assert.Contains("has no WAV, MP3, FLAC, OGG, M4A or WMA files", log);
        await Until(() => s.Events.Any(e => e.Type == SpeechQueue.SoundFailedType), "sound failed");
    }

    [Theory]
    [InlineData("right now")]
    [InlineData("after the speech queue")]
    public async Task A_voice_after_a_waited_sound_is_made_while_the_sound_plays_and_starts_when_it_ends(string when)
    {
        await using var s = new Setup();
        s.Output.AutoFinish = false;
        var engine = (FakeVoices)s.Host.Speech.Engine(VoiceAlias.WindowsEngineId)!;
        engine.Hold("hello there");
        var file = s.Wav("ring.wav", "RING");
        s.Host.Runtime.Load([new Recipe { Id = "reward", Name = "Reward voice", Steps = {
            new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = file, ["when"] = when, ["wait"] = "true" } },
            new Step { Kind = "tts.speak", Args = { ["text"] = "hello there", ["wait"] = "true" } },
        } }]);
        var run = s.Host.Runtime.RunAsync("reward", new(), simulated: false);
        await Until(() => s.Output.Texts.Contains("RING"), "the sound to start");
        await Until(() => engine.Started.Contains("hello there"), "the voice to start generating while the sound plays");
        Assert.DoesNotContain("hello there", s.Output.Texts);
        Assert.False(run.IsCompleted);
        s.Output.Played.First(p => p.Text == "RING").Finish();
        engine.Release("hello there");
        await Until(() => s.Output.Texts.Contains("hello there"), "the voice to play as soon as the sound ends");
        Assert.Equal(["RING", "hello there"], s.Output.Texts);
        s.Output.Played.First(p => p.Text == "hello there").Finish();
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.Success, string.Join("\n", s.Host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task A_sound_after_the_queue_waits_its_turn_and_Stop_sound_stops_the_one_playing_now()
    {
        await using var s = new Setup();
        var file = s.Wav("horn.wav", "HORN");
        var (ok, log) = await s.Run(("source", "a file"), ("path", file), ("when", "after the speech queue"), ("wait", "true"));
        Assert.True(ok, log);
        var queued = s.Host.Speech.Messages.Single();
        Assert.Equal(("horn", file), (queued.Parts.Single().Sound!.Name, queued.Parts.Single().SoundFile));
        Assert.Contains($"PATH {file}", log);

        s.Output.AutoFinish = false;
        Assert.True((await s.Run(("source", "a file"), ("path", file))).Ok);
        await Until(() => s.Output.Played.Count == 2, "first sound");
        var first = s.Output.Last;
        Assert.True((await s.Run(("source", "a file"), ("path", file))).Ok);
        await Until(() => s.Output.Played.Count == 3, "second sound");
        Assert.True(first.Stopped);      // a new sound takes over, like Play sound always did
        var second = s.Output.Last;
        Assert.True((await s.Run("sound.stop", null)).Ok);
        Assert.True(second.Stopped);
        await Until(() => s.Events.Count(e => e.Type == SpeechQueue.SoundCancelledType) == 2, "two cut off");
        Assert.Single(s.Host.Speech.Messages);   // right now never joins the queue
    }

    [Fact]
    public async Task Your_sound_can_hold_a_folder_for_chat_tags_and_the_step()
    {
        await using var s = new Setup();
        s.Wav(Path.Combine("Hype", "a.wav"), "AAAA");
        var dir = Path.Combine(s.Temp.Paths.Root, "Hype");
        Assert.Contains("folder on this PC", Assert.Throws<InvalidOperationException>(() =>
            s.Host.Voices.SaveSound(new VoiceSound { Name = "hype", Files = [new SoundFile { Path = @"\\server\Hype", Folder = true }] })).Message);
        s.Host.Voices.SaveSound(new VoiceSound { Name = "hype", Files = [new SoundFile { Path = dir, Folder = true, Order = "in order" }] });

        var m = s.Host.Speech.Speak(new SpeechAsk("Go [hype]"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Path.Combine(dir, "a.wav"), m.Parts.Last().SoundFile);
        Assert.Contains("AAAA", s.Output.Texts);

        var (ok, log) = await s.Run(("sound", "hype"), ("wait", "true"));
        Assert.True(ok, log);
        Assert.Contains("NAME hype FILE a.wav", log);

        Directory.Delete(dir, recursive: true);
        (ok, log) = await s.Run(("sound", "hype"), ("wait", "true"));
        Assert.Contains("could not find its file (Hype)", log);
    }

    [Fact]
    public async Task The_step_editor_switches_source_with_Browse_a_live_count_and_an_Edit_link()
    {
        await using var s = new Setup();
        s.Wav(Path.Combine("Hype", "a.wav"), "AAAA");
        s.Wav(Path.Combine("Hype", "b.wav"), "BBBB");
        s.Wav(Path.Combine("Hype", "deep", "c.wav"), "CCCC");
        var dir = Path.Combine(s.Temp.Paths.Root, "Hype");
        var ui = new FakeShell { NextFolderPath = dir };
        var edited = new List<string>();
        var choices = new EditorChoices([], [], [], Sounds: ["airhorn"]);
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, choices, StepRegistry.CreateDefault(), isNew: true, ui, edited.Add);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);

        Assert.Equal(["Your sound", "A file", "A folder"], F("source").SegmentLabels);
        Assert.Equal(0, F("source").SegmentIndex);
        Assert.True(F("source").IsSegmented && !F("source").IsChoice);
        Assert.True(F("sound").IsShown);
        Assert.False(F("folder").IsShown);
        Assert.Null(F("sound").EditText);
        F("sound").Value = "airhorn";
        Assert.Equal("Edit airhorn", F("sound").EditText);
        F("sound").Edit.Execute(null);
        Assert.Equal(["airhorn"], edited);
        Assert.Equal("Sets %soundName% %soundFile% %soundPitch% %soundSpeed%", dlg.SetsText);

        F("source").SegmentIndex = 2;
        Assert.Equal("a folder", F("source").Value);
        Assert.True(F("folder").IsShown && F("order").IsShown);
        Assert.False(F("sound").IsShown);
        Assert.True(F("folder").HasBrowse);
        F("folder").Browse.Execute(null);
        Assert.Equal(dir, F("folder").Value);
        Assert.Equal("2 sounds · read again each time it plays", F("folder").HelpText);
        F("subfolders").BoolValue = true;
        Assert.Equal("3 sounds · read again each time it plays", F("folder").HelpText);
        F("when").SegmentIndex = 1;
        Assert.Equal("Sets %soundFile% %soundPath% %soundPitch% %soundSpeed% %speechId%", dlg.SetsText);

        dlg.Ok.Execute(null);
        Assert.True(dlg.Accepted, dlg.Error);
        Assert.Equal(("a folder", dir, "after the speech queue"), (dlg.Result!.Arg("source"), dlg.Result.Arg("folder"), dlg.Result.Arg("when")));
    }

    [Fact]
    public async Task The_sound_editor_adds_a_folder_with_how_it_picks()
    {
        await using var s = new Setup();
        s.Wav(Path.Combine("Hype", "a.wav"), "AAAA");
        var dir = Path.Combine(s.Temp.Paths.Root, "Hype");
        var ui = new FakeShell { NextFolderPath = dir };
        var page = new VoiceSoundsPage(s.Host, ui);
        ui.Answers.Enqueue(d =>
        {
            var e = (SoundEditorDialog)d;
            Assert.False(e.HasFolders);
            e.AddFolder.Execute(null);
            Assert.True(e.HasFolders);
            Assert.Equal("Hype", e.Name);
            var row = e.Files.Single();
            Assert.Equal("Hype folder · 1 sound", row.Name);
            row.Order = 2;
            row.Subfolders = true;
            e.Ok.Execute(null);
        });
        page.Add.Execute(null);
        var saved = s.Host.Voices.FindSound("Hype")!.Files.Single();
        Assert.Equal((true, "in order", true), (saved.Folder, saved.Order, saved.Subfolders));
        Assert.Equal("Hype folder", page.Rows.Single().FilesText);
    }

    [Fact]
    public async Task Test_sound_in_the_play_sound_editor_plays_and_a_missing_file_says_so()
    {
        await using var s = new Setup();
        var path = s.Wav("air.wav", "HORN");
        var ui = new FakeShell();
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, new EditorChoices([], [], []),
            StepRegistry.CreateDefault(), isNew: true, ui, previewSound: sound => s.Host.Speech.PreviewSoundAsync(sound), voices: s.Host.Voices);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);

        Assert.True(dlg.CanTestSound);
        F("source").SegmentIndex = 1;
        F("path").Value = path;
        await dlg.TestSound!.ExecuteAsync();
        Assert.Null(dlg.Error);
        Assert.Contains("HORN", s.Output.Texts);

        F("path").Value = Path.Combine(s.Temp.Paths.Root, "gone.wav");
        await dlg.TestSound.ExecuteAsync();
        Assert.Contains("cannot find", dlg.Error);
        Assert.Contains("gone.wav", dlg.Error);

        // Simulate on Recipes plays the sound, because it stays on this PC.
        var before = s.Output.Played.Count;
        s.Host.Runtime.Load([new Recipe { Id = "p", Name = "Sounds", Steps = { new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = path } } } }]);
        var sim = await s.Host.Runtime.SimulateAsync("p", new SimScenario());
        Assert.True(sim.Success, sim.Error);
        await PresentationTests.Until(() => s.Output.Played.Count > before);
        Assert.Contains("HORN", s.Output.Texts);
        Assert.False(Make.HasActivity(s.Host.Activity, "would play"));
    }
}
