using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Voice > Sounds as a list like Recipes: categories, folders, icons and colors, drag to reorder;
/// Test sound that can be pressed again at once; and Make it a sound on a Play sound step.
/// </summary>
public class SoundEffectListTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeOutput Output = new();
        public readonly FakeShell Ui = new();

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.Output = Output;
        }

        public string Wav(string name, string text = "AAAA")
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new SpeechAudio(Encoding.ASCII.GetBytes(text), 22050, 1, 16).ToWav());
            return path;
        }

        public VoiceSound Sound(string name) => Host.Voices.SaveSound(new VoiceSound { Name = name, Files = [Wav(name + ".wav", name)] });

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task Test_sound_can_be_pressed_again_while_it_plays_and_starts_over()
    {
        await using var s = new Setup();
        s.Sound("boom");
        var page = new VoiceSoundsPage(s.Host, s.Ui);
        page.Selected = page.Rows.Single();

        page.Play.Execute(null);
        await Until(() => s.Output.Played.Count == 1);
        Assert.True(page.Play.CanExecute(null));   // not greyed out while the sound plays
        page.Play.Execute(null);
        await Until(() => s.Output.Played.Count == 2);
        var plays = s.Output.Played.ToList();
        Assert.True(plays[0].Stopped);             // the first press stops, the second starts over
        Assert.False(plays[1].Stopped);
        plays[1].Finish();

        // The same in the sound's editor.
        var editor = new SoundEditorDialog(s.Host, s.Host.Voices.FindSound("boom"), s.Ui);
        editor.Preview.Execute(null);
        await Until(() => s.Output.Played.Count == 3);
        Assert.True(editor.Preview.CanExecute(null));
        editor.Preview.Execute(null);
        await Until(() => s.Output.Played.Count == 4);
        Assert.True(s.Output.Played.ToList()[2].Stopped);
        s.Output.Last.Finish();
    }

    [Fact]
    public void Restartable_is_off_unless_asked_for()
    {
        var gate = new TaskCompletionSource();
        var plain = new AsyncCommand(() => gate.Task, _ => { });
        var again = new AsyncCommand(() => gate.Task, _ => { }) { Restartable = true };
        plain.Execute(null);
        again.Execute(null);
        Assert.False(plain.CanExecute(null));
        Assert.True(again.CanExecute(null));
        gate.SetResult();
    }

    [Fact]
    public async Task Sounds_start_with_no_icon_or_color_and_get_categories_folders_icons_and_colors()
    {
        await using var s = new Setup();
        var boom = s.Sound("boom");
        Assert.Null(boom.Color);
        Assert.Null(boom.Icon);
        var page = new VoiceSoundsPage(s.Host, s.Ui);
        SoundRow Row() => page.Rows.Single();

        // No category first, like Recipes.
        Assert.Equal("No category", Assert.IsType<ListHeaderRow>(page.List.Rows[0]).Name);

        s.Ui.Answers.Enqueue(d => { ((PromptDialog)d).Text = "Hype"; d.Ok.Execute(null); });
        page.MenuFor(Row())!.Find("Category", "New category...")!.Command!.Execute(null);
        Assert.Equal("Hype", s.Host.Voices.FindSound("boom")!.Group);

        s.Ui.Answers.Enqueue(d => { ((PromptDialog)d).Text = "Horns"; d.Ok.Execute(null); });
        page.MenuFor(Row())!.Find("Folder", "New folder...")!.Command!.Execute(null);
        Assert.Equal(("Hype", "Horns"), (s.Host.Voices.FindSound("boom")!.Group, s.Host.Voices.FindSound("boom")!.Folder));
        Assert.Contains(page.List.Rows, r => r is ListFolderRow { Name: "Horns" });
        Assert.Equal(40, Row().Indent);   // sits under its folder

        var green = NamedColor.Presets.First();
        s.Ui.Answers.Enqueue(d => { var l = (LookDialog)d; l.PickColor.Execute(green.Hex); d.Ok.Execute(null); });
        page.MenuFor(Row())!.Find(MenuEntry.LookHeader)!.Command!.Execute(null);
        Assert.Equal(green.Hex, s.Host.Voices.FindSound("boom")!.Color);
        s.Ui.Answers.Enqueue(d => { var l = (LookDialog)d; l.Clear.Execute(null); d.Ok.Execute(null); });
        page.MenuFor(Row())!.Find(MenuEntry.LookHeader)!.Command!.Execute(null);
        Assert.Null(s.Host.Voices.FindSound("boom")!.Color);

        // The category bar has the Recipes menus: a color for the category itself.
        var bar = page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Hype");
        s.Ui.Answers.Enqueue(d => { var l = (LookDialog)d; l.PickColor.Execute(green.Hex); d.Ok.Execute(null); });
        bar.BuildMenu().Find(MenuEntry.LookHeader)!.Command!.Execute(null);
        Assert.Equal(green.Hex, page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Hype").Color);

        // All of it survives a restart: the sound in voices.json, the categories in their own file.
        Assert.True(File.Exists(Path.Combine(s.Temp.Paths.Voice, VoiceSoundsPage.GroupsFile)));
        var again = new VoiceSoundsPage(s.Host, s.Ui);
        Assert.Equal(green.Hex, again.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Hype").Color);
        Assert.Equal(("Hype", "Horns"), (again.Rows.Single().Group, again.Rows.Single().Folder));
        Assert.Equal(("Hype", "Horns"), (new VoiceStore(s.Temp.Paths.Voice, new Activity.ActivityLog()).FindSound("boom")!.Group, new VoiceStore(s.Temp.Paths.Voice, new Activity.ActivityLog()).FindSound("boom")!.Folder));

        // Add a sound here, from the folder's menu, lands in it.
        s.Ui.Answers.Enqueue(d =>
        {
            var e = (SoundEditorDialog)d;
            Assert.Equal("Add sound", e.Title);
            e.Name = "honk";
            e.Files.Add(new SoundFileRow(new SoundFile { Path = s.Wav("honk.wav") }));
            e.Ok.Execute(null);
        });
        page.List.Rows.OfType<ListFolderRow>().Single().BuildMenu().Find("Add a sound here")!.Command!.Execute(null);
        Assert.Equal(("Hype", "Horns"), (s.Host.Voices.FindSound("honk")!.Group, s.Host.Voices.FindSound("honk")!.Folder));
    }

    [Fact]
    public async Task Dragging_a_sound_reorders_it_and_moves_it_into_the_sound_it_lands_on()
    {
        await using var s = new Setup();
        s.Sound("a");
        s.Sound("b");
        var c = s.Sound("c");
        c.Group = "Hype";
        s.Host.Voices.SaveSound(c);
        var page = new VoiceSoundsPage(s.Host, s.Ui);
        SoundRow R(string n) => page.Rows.Single(r => r.Name == n);
        Assert.Equal(["a", "b", "c"], s.Host.Voices.Sounds.Select(x => x.Name));

        Assert.True(page.CanDrag(R("b")));
        Assert.Equal(DropPlace.Before, page.DropAt(R("b"), R("a"), DropPlace.Before));
        page.Drop(R("b"), R("a"), DropPlace.Before);
        Assert.Equal(["b", "a", "c"], s.Host.Voices.Sounds.Select(x => x.Name));
        Assert.Equal(["b", "a"], page.List.Rows.OfType<SoundRow>().Where(r => r.Group.Length == 0).Select(r => r.Name));   // No category lists last

        // Landing on a sound in another category puts it there, after that sound.
        page.Drop(R("a"), R("c"), DropPlace.After);
        Assert.Equal("Hype", s.Host.Voices.FindSound("a")!.Group);
        Assert.Equal(["b", "c", "a"], s.Host.Voices.Sounds.Select(x => x.Name));

        // A sound dropped on a category bar joins it.
        var noCategory = page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key.Length == 0);
        page.Drop(R("a"), noCategory, DropPlace.Into);
        Assert.Null(s.Host.Voices.FindSound("a")!.Group);
    }

    [Fact]
    public async Task Sounds_saved_with_the_old_default_color_load_with_no_color()
    {
        await using var s = new Setup();
        var folder = Path.Combine(s.Temp.Paths.Root, "OldVoice");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, VoiceStore.FileName),
            """{ "Sounds": [ { "Id": "a1", "Name": "boom", "Color": "#B6A3FF" }, { "Id": "b2", "Name": "honk", "Color": "#3FA36B" } ] }""");
        var store = new VoiceStore(folder, new Activity.ActivityLog());
        Assert.Null(store.FindSound("boom")!.Color);
        Assert.Equal("#3FA36B", store.FindSound("honk")!.Color);
        Assert.Contains("color must look like", store.Problem(new VoiceSound { Name = "x", Color = "green" }));
    }

    [Fact]
    public void A_file_or_folder_step_can_become_a_sound_and_keeps_how_it_picks()
    {
        Step Play(params (string K, string V)[] args) { var st = new Step { Kind = "sound.play" }; foreach (var (k, v) in args) st.Args[k] = v; return st; }
        var file = Play(("source", "a file"), ("path", @"C:\Sounds\Air horn.wav"), ("volume", "60"));
        Assert.True(PlaySound.CanBecomeSound(file));
        Assert.Equal("Air horn", PlaySound.SuggestedName(file));
        Assert.False(PlaySound.CanBecomeSound(Play(("source", "your sound"), ("sound", "boom"))));
        Assert.False(PlaySound.CanBecomeSound(Play(("source", "a file"), ("path", "%file%"))));
        Assert.False(PlaySound.CanBecomeSound(new Step { Kind = "sound.stop" }));

        var folder = Play(("source", "a folder"), ("folder", @"C:\Sounds\Hype\"), ("order", "in order"), ("subfolders", "true"));
        var sound = PlaySound.ToSound(folder, "Hype");
        var f = sound.Files.Single();
        Assert.Equal((@"C:\Sounds\Hype", true, "in order", true), (f.Path, f.Folder, f.Order, f.Subfolders));
        Assert.Null(sound.Color);

        PlaySound.UseSound(file, "Air horn");
        Assert.Equal(("your sound", "Air horn", null, "60"), (file.Arg("source"), file.Arg("sound"), file.Arg("path"), file.Arg("volume")));
    }

    [Fact]
    public async Task Right_click_a_Play_sound_step_to_make_it_a_sound_on_the_Sounds_page()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var wav = Path.Combine(d.Paths.Root, "airhorn.wav");
            File.WriteAllBytes(wav, new SpeechAudio(Encoding.ASCII.GetBytes("AAAA"), 22050, 1, 16).ToWav());
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "coins");
            page.ChangeSelected(r => r.Steps.Add(new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = wav, ["volume"] = "70" } }));
            StepItem Sound() => page.Steps.Single(st => st.Kind == "sound.play");

            ui.Answers.Enqueue(dlg =>
            {
                var ask = (PromptDialog)dlg;
                Assert.Equal("airhorn", ask.Text);
                ask.Text = "horn";
                dlg.Ok.Execute(null);
            });
            Sound().BuildMenu().Find(SoundFromStep.MenuText)!.Command!.Execute(null);

            var made = session.Host.Voices.FindSound("horn")!;
            Assert.Equal(wav, made.Files.Single().Path);
            var step = session.Host.Runtime.Find("coins")!.Steps.Single(st => st.Kind == "sound.play");
            Assert.Equal(("your sound", "horn", null, "70"), (step.Arg("source"), step.Arg("sound"), step.Arg("path"), step.Arg("volume")));
            Assert.Contains(new VoiceSoundsPage(session.Host, ui).Rows, r => r.Name == "horn");
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("Made the sound horn"));

            // Now it plays one of your sounds, so the option is gone.
            Assert.Null(Sound().BuildMenu().Find(SoundFromStep.MenuText));

            // A name already taken is refused in the box, and a new name is offered.
            page.ChangeSelected(r => r.Steps.Add(new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = Path.Combine(d.Paths.Root, "horn.wav") } }));
            ui.Answers.Enqueue(dlg =>
            {
                var ask = (PromptDialog)dlg;
                Assert.Equal("horn 2", ask.Text);
                ask.Text = "horn";
                dlg.Ok.Execute(null);
                Assert.Contains("already a sound called horn", dlg.Error);
                dlg.Cancel.Execute(null);
            });
            page.Steps.Last(st => st.Kind == "sound.play").BuildMenu().Find(SoundFromStep.MenuText)!.Command!.Execute(null);
            Assert.Null(session.Host.Voices.FindSound("horn 2"));
        }
    }

    [Fact]
    public async Task The_step_editor_offers_Make_it_a_sound_under_a_file_and_switches_to_it()
    {
        await using var s = new Setup();
        var wav = s.Wav("airhorn.wav");
        var made = new List<string>();
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, new EditorChoices([], [], [], Sounds: []),
            StepRegistry.CreateDefault(), isNew: true, s.Ui, _ => { }, step =>
            {
                var sound = s.Host.Voices.SaveSound(PlaySound.ToSound(step, "airhorn"));
                made.Add(sound.Files.Single().Path);
                return sound.Name;
            });
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);

        F("source").SegmentIndex = 1;
        Assert.Null(F("path").EditText);               // nothing picked yet
        F("path").Value = "%myFile%";
        Assert.Null(F("path").EditText);               // a variable can't be a sound
        F("path").Value = wav;
        Assert.Equal(SoundFromStep.MenuText, F("path").EditText);
        F("path").Edit.Execute(null);

        Assert.Equal([wav], made);
        Assert.Equal(("your sound", "airhorn"), (F("source").Value, F("sound").Value));
        Assert.Contains("airhorn", F("sound").Choices);
        dlg.Ok.Execute(null);
        Assert.True(dlg.Accepted, dlg.Error);
        Assert.Equal(("your sound", "airhorn", null), (dlg.Result!.Arg("source"), dlg.Result.Arg("sound"), dlg.Result.Arg("path")));
    }
}
