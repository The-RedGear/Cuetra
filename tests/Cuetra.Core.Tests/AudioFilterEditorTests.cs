using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Filters section, the sounds-in-a-folder list, and Voice > Audio filters, as a streamer uses
/// them: in Edit sound, Edit voice and the Play sound and Speak step windows.
/// </summary>
public sealed class AudioFilterEditorTests
{
    static SpeechAudio Tone(double seconds = 0.2)
    {
        var frames = (int)(22050 * seconds);
        var pcm = new byte[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = (short)(Math.Sin(2 * Math.PI * 440 * i / 22050) * 0.3 * 32767);
            pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return new SpeechAudio(pcm, 22050, 1, 16);
    }

    static string Folder(TempUserData d, params string[] names)
    {
        var folder = Path.Combine(d.Paths.Root, "stingers");
        Directory.CreateDirectory(folder);
        foreach (var n in names) File.WriteAllBytes(Path.Combine(folder, n), Tone().ToWav());
        return folder;
    }

    static FilterPick Pick(FiltersEditor e, string name) => e.PickGroups.SelectMany(g => g.Items).Single(i => i.Name == name);

    [Fact]
    public void Play_sound_shows_a_Filters_section_that_writes_the_step()
    {
        var step = new Step { Kind = "sound.play" };
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, step, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        var field = dlg.Fields.Single(f => f.Spec.Name == "filters");
        Assert.Contains(dlg.Rows, r => r is FieldEditorRow e && e.Field == field);
        var filters = field.Filters!;
        Assert.True(filters.IsEmpty);
        Assert.Equal(new[] { "Pitch and speed", "Space", "Tone", "Character" }, filters.PickGroups.Select(g => g.Title));

        Pick(filters, "Echo").Pick.Execute(null);
        var echo = filters.Rows.Single();
        var delay = echo.Settings.Single(r => r.Spec.Key == "delay");
        delay.UseVariable = true;
        delay.Value = "%echoDelay%";
        Assert.Contains("%echoDelay%", field.Value);

        // Search narrows the picker; the echo is grayed once added.
        filters.Search = "robot";
        Assert.Equal("Robot", filters.PickGroups.Single().Items.Single().Name);
        filters.Search = "";
        Assert.False(Pick(filters, "Echo").CanPick);

        Pick(filters, "Reverb").Pick.Execute(null);
        // Right-click: move the reverb above the echo.
        filters.Rows[1].BuildMenu().Single(m => m.Header == "Move up").Command!.Execute(null);
        Assert.Equal(new[] { "reverb", "echo" }, AudioFilter.Parse(field.Value, "Test").Select(f => f.Type));
        filters.Rows[1].On = false;
        Assert.Equal("false", AudioFilter.Parse(field.Value, "Test")[1].On);
        Assert.True(filters.Rows[1].Dim);
    }

    [Fact]
    public async Task Play_sound_from_a_folder_lists_every_sound_with_its_own_volume_and_weight()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var folder = Folder(d, "a.wav", "b.wav", "c.wav");
        var step = new Step { Kind = "sound.play", Args = { ["source"] = SoundStep.AFolder, ["folder"] = folder } };
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, step, new EditorChoices([], [], []), host.Steps, isNew: false);
        var field = dlg.Fields.Single(f => f.Spec.Name == "folderSounds");
        var list = field.FolderList!;
        Assert.Equal(new[] { "a.wav", "b.wav", "c.wav" }, list.Rows.Select(r => r.File));
        Assert.All(list.Rows, r => Assert.Equal("33%", r.Chance));

        list.Rows[0].More.Execute(null);            // a: weight 2
        list.Rows[1].WeightNumber = 0;              // b: never
        list.Rows[2].VolumeSlider = 60;
        Assert.Equal(new[] { "67%", "never", "33%" }, list.Rows.Select(r => r.Chance));
        Assert.True(list.Rows[1].Off);
        list.Rows[2].VolumeVariable = true;
        list.Rows[2].Volume = "%stingerVolume%";

        dlg.Ok.Execute(null);
        Assert.True(dlg.Accepted, dlg.Error);
        step = dlg.Result!;
        var saved = FolderSounds.Parse(step.Arg("folderSounds"), "Test");
        Assert.Equal(new[] { ("a.wav", "100", "2"), ("b.wav", "100", "0"), ("c.wav", "%stingerVolume%", "1") }, saved.Select(s => (s.File, s.Volume, s.Weight)));

        // A file goes, another arrives: opening the step again keeps the rest and says what left.
        File.Delete(Path.Combine(folder, "b.wav"));
        File.WriteAllBytes(Path.Combine(folder, "d.wav"), Tone().ToWav());
        var again = new StepEditorDialog(Catalog.Step("sound.play")!, step, new EditorChoices([], [], []), host.Steps, isNew: false);
        var list2 = again.Fields.Single(f => f.Spec.Name == "folderSounds").FolderList!;
        Assert.Equal(new[] { "a.wav", "c.wav", "d.wav" }, list2.Rows.Select(r => r.File));
        Assert.Equal("2", list2.Rows[0].Weight);
        Assert.Contains("b.wav", list2.Note);
        list2.DismissNote.Execute(null);
        Assert.Null(list2.Note);
    }

    [Fact]
    public async Task Edit_sound_opens_a_folder_to_its_sounds_and_saves_their_settings()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var folder = Folder(d, "one.wav", "two.wav");
        var ui = new PresentationTests.FakeShell { NextFolderPath = folder };
        var add = new SoundEditorDialog(host, null, ui) { Name = "Stinger" };
        add.AddFolder.Execute(null);
        var row = add.Files.Single();
        Assert.True(row.Expanded);                  // a new folder opens to its sounds
        Assert.Equal(new[] { "one.wav", "two.wav" }, row.FolderList!.Rows.Select(r => r.File));
        Assert.False(row.FolderList.AllowsVariables);
        row.FolderList.Rows[1].WeightNumber = 3;
        row.FolderList.Rows[0].VolumeSlider = 150;
        add.Ok.Execute(null);
        Assert.True(add.Accepted, add.Error);

        var file = host.Voices.FindSound("Stinger")!.Files.Single();
        Assert.Equal(new[] { ("one.wav", "150", "1"), ("two.wav", "100", "3") }, file.Sounds.Select(s => (s.File, s.Volume, s.Weight)));
        var reopened = new SoundEditorDialog(host, host.Voices.FindSound("Stinger"), ui).Files.Single();
        Assert.False(reopened.Expanded);
        Assert.Equal("150%", reopened.FolderList!.Rows[0].VolumeText);
    }

    [Fact]
    public async Task Audio_filters_page_makes_a_preset_that_sounds_and_voices_pick_by_id()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var ui = new PresentationTests.FakeShell();
        var page = new AudioFiltersPage(host, ui);
        Assert.True(page.HasNone);
        Assert.Equal(AudioFilterKinds.All.Count, page.BuiltIns.Count);

        page.New.Execute(null);
        Assert.Equal("New preset", page.Name);
        page.Name = "Cave";
        Assert.DoesNotContain(page.Editor!.PickGroups, g => g.Title == "Your presets");   // no preset in a preset
        Pick(page.Editor, "Reverb").Pick.Execute(null);
        Pick(page.Editor, "Low-pass").Pick.Execute(null);
        var cave = host.FilterPresets.Find("Cave")!;
        Assert.Equal(new[] { "reverb", "lowpass" }, cave.Filters.Select(f => f.Type));
        Assert.Equal(new[] { "Reverb", "Low-pass" }, page.Presets.Single().Chips);

        // A name that cannot be used says why and saves nothing.
        page.Name = "Echo";
        Assert.Contains("built-in", page.Message);
        Assert.Equal("Cave", host.FilterPresets.Find(cave.Id)!.Name);
        page.Name = "Cave";

        // Edit sound offers it under Your presets; picking it saves the id.
        File.WriteAllBytes(Path.Combine(d.Paths.Root, "boom.wav"), Tone().ToWav());
        var sound = new SoundEditorDialog(host, null, ui) { Name = "Boom" };
        sound.Files.Add(new SoundFileRow(new SoundFile { Path = Path.Combine(d.Paths.Root, "boom.wav") }));
        Assert.Equal("Your presets", sound.Filters.PickGroups[0].Title);
        Pick(sound.Filters, "Cave").Pick.Execute(null);
        Assert.Equal("Your preset: Reverb, Low-pass", sound.Filters.Rows.Single().Summary);
        sound.Ok.Execute(null);
        Assert.True(sound.Accepted, sound.Error);
        Assert.Equal(cave.Id, host.Voices.FindSound("Boom")!.Filters.Single().Settings["preset"]);

        // Renamed on the page: the sound still finds it, and the page counts it.
        var fresh = new AudioFiltersPage(host, ui);
        Assert.Equal("Used by 1 sound", fresh.Presets.Single().Used);
        fresh.Name = "Deep cave";
        Assert.Equal("Deep cave", new SoundEditorDialog(host, host.Voices.FindSound("Boom"), ui).Filters.Rows.Single().Name);
        Assert.NotNull(AudioFilterChain.Prepare(host.Voices.FindSound("Boom")!.Filters, null, host.FilterPresets, new Random(1), "Boom"));

        // Duplicate, then delete the copy after a yes.
        fresh.Duplicate.Execute(null);
        Assert.Equal(2, host.FilterPresets.All.Count);
        Assert.Equal("Deep cave copy", fresh.Name);
        ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
        fresh.Delete.Execute(null);
        Assert.Single(host.FilterPresets.All);
        Assert.True(File.Exists(Path.Combine(d.Paths.Voice, AudioFilterPresets.FileName)));
    }

    [Fact]
    public async Task Adding_a_filter_to_a_preset_keeps_it_open_so_its_sliders_can_be_used()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new AudioFiltersPage(host, new PresentationTests.FakeShell());
        // Like the list on screen: when the row it shows as picked leaves the list, it picks nothing.
        page.Presets.CollectionChanged += (_, e) =>
        {
            if (page.Selected is { } s && !page.Presets.Contains(s)) page.Selected = null;
        };
        page.New.Execute(null);
        var row = page.Selected;
        var editor = page.Editor!;

        Pick(editor, "Reverb").Pick.Execute(null);
        Assert.Same(editor, page.Editor);
        Assert.Same(row, page.Selected);
        var reverb = Assert.Single(editor.Rows);
        Assert.True(reverb.Expanded);
        Assert.Equal(new[] { "Reverb" }, page.Selected!.Chips);   // the row still shows what it has now

        // Renaming keeps it open too.
        page.Name = "Cave";
        Assert.Same(editor, page.Editor);
        Assert.Equal("Cave", page.Selected!.Name);
    }

    [Fact]
    public async Task Edit_voice_and_the_Speak_step_have_Filters_too()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var ui = new PresentationTests.FakeShell();
        var voice = new VoiceEditorDialog(host, null, ui) { Name = "Bot" };
        Assert.True(voice.Filters.IsEmpty);
        Pick(voice.Filters, "Robot").Pick.Execute(null);
        voice.Ok.Execute(null);
        if (voice.Accepted) Assert.Equal("robot", host.Voices.All.Single(v => v.Name == "Bot").Filters.Single().Type);

        var step = new Step { Kind = "tts.speak" };
        var speak = new StepEditorDialog(Catalog.Step("tts.speak")!, step, new EditorChoices([], [], []), host.Steps, isNew: true, presets: host.FilterPresets);
        var filters = speak.Fields.Single(f => f.Spec.Name == "filters").Filters!;
        Pick(filters, "Telephone").Pick.Execute(null);
        Assert.Equal("telephone", AudioFilter.Parse(speak.Fields.Single(f => f.Spec.Name == "filters").Value, "Test").Single().Type);
    }

    [Fact]
    public void A_filter_weight_is_off_until_turned_on_and_shows_each_ones_chance()
    {
        var editor = new FiltersEditor([new AudioFilter { Type = "echo" }, new AudioFilter { Type = "reverb" }, new AudioFilter { Type = "lowpass" }], null, variables: true);
        var (echo, reverb, low) = (editor.Rows[0], editor.Rows[1], editor.Rows[2]);
        Assert.False(echo.HasWeight);
        Assert.False(editor.HasWeights);
        Assert.Equal("", echo.Chance);
        Assert.All(editor.ToList(), f => Assert.Null(f.Weight));

        echo.HasWeight = true;
        reverb.HasWeight = true;
        reverb.WeightNumber = 3;
        Assert.True(editor.HasWeights);
        Assert.Equal(("25%", "75%", ""), (echo.Chance, reverb.Chance, low.Chance));
        Assert.Equal("weight 3, 75%", reverb.WeightChip);
        Assert.Equal(new[] { "1", "3", null }, editor.ToList().Select(f => f.Weight));

        // Off filters do not take a turn; a %variable% weight cannot be counted ahead.
        reverb.On = false;
        Assert.Equal("100%", echo.Chance);
        reverb.On = true;
        reverb.WeightVariable = true;
        reverb.Weight = "%often%";
        Assert.Equal("?", echo.Chance);

        // Off again: the weight is gone, not kept at 1.
        reverb.HasWeight = false;
        Assert.Null(editor.ToList()[1].Weight);
        Assert.False(reverb.WeightVariable);
        // A preset folds open too, for its weight.
        Assert.True(new FiltersEditor([AudioFilter.Preset("x")], null, variables: false).Rows[0].CanExpand);
    }

    [Fact]
    public void Original_sound_gets_a_weight_beside_the_weighted_filters()
    {
        var editor = new FiltersEditor([new AudioFilter { Type = "echo", Weight = "1" }, AudioFilter.Original("2")], null, variables: true);
        Assert.Single(editor.Rows);   // the original is not a filter row
        Assert.Equal(2, editor.OriginalNumber);
        Assert.Equal(("33%", "67%"), (editor.Rows[0].Chance, editor.OriginalChance));
        Assert.Equal(new[] { "echo", "original" }, editor.ToList().Select(f => f.Type));

        editor.OriginalLess.Execute(null);
        editor.OriginalLess.Execute(null);
        Assert.Equal(("100%", "never"), (editor.Rows[0].Chance, editor.OriginalChance));
        Assert.Equal(new[] { "echo" }, editor.ToList().Select(f => f.Type));   // 0 is not saved

        editor.OriginalVariable = true;
        editor.OriginalWeight = "%clean%";
        Assert.Equal("?", editor.OriginalChance);
        Assert.Equal("%clean%", editor.ToList()[1].Weight);
        // No weighted filters left: the original weight has nothing to take turns with, so it is not saved.
        editor.Rows[0].HasWeight = false;
        Assert.Equal("", editor.OriginalChance);
        Assert.Equal(new[] { "echo" }, editor.ToList().Select(f => f.Type));
    }
}

