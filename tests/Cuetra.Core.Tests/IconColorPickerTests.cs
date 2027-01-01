using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// The one Icon and color picker, and the rule that new recipes, commands, voices and sounds start
/// with no icon and no color: the look is left to the streamer.
/// </summary>
public class IconColorPickerTests
{
    [Fact]
    public async Task New_and_starter_recipes_commands_voices_and_sounds_have_no_icon_or_color()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            // Starter recipes, and the commands on them.
            var all = session.Host.Store.LoadAll().Recipes;
            Assert.NotEmpty(all);
            Assert.All(all, r => Assert.Equal((null, null), (r.Icon, r.Color)));
            Assert.All(all.SelectMany(r => r.Triggers), t => Assert.Equal((null, null), (t.Icon, t.Color)));
            // Ready-made recipes a page offers, once added.
            var added = 0;
            foreach (var starter in StarterRecipes.All)
                try { if (StarterRecipes.Add(session.Host, starter.Id)) added++; }
                catch (InvalidOperationException) { } // needs something set up first
            Assert.True(added > 0);
            Assert.All(session.Host.Store.LoadAll().Recipes, r => Assert.Equal((null, null), (r.Icon, r.Color)));

            // A recipe made from New recipe, and how its row and its commands' rows look.
            var made = session.Host.Store.Create("Shout out");
            Assert.Equal((null, null), (made.Icon, made.Color));
            session.Host.ReloadRecipes();
            var row = shell.Recipes.Rows.OfType<RecipeRow>().Single(r => r.Id == made.Id);
            Assert.True(row.Image.IsNone);
            var commands = (CommandsViewModel)shell.Find("Commands").Page!;
            Assert.All(commands.Items, c => Assert.True(c.Image.IsNone));

            // Voices and sounds.
            Assert.Equal((null, null), (new VoiceAlias().Icon, new VoiceAlias().Color));
            Assert.Equal((null, null), (new VoiceSound().Icon, new VoiceSound().Color));
            var voice = new VoiceAlias { Name = "Robot", EngineVoice = "Microsoft David Desktop" };
            Assert.Null(session.Host.Voices.Problem(voice));
            voice.Color = "orange";
            Assert.NotNull(session.Host.Voices.Problem(voice));
        }
    }

    [Fact]
    public async Task Existing_saved_looks_stay_as_they_are()
    {
        var (session, _, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var r = session.Host.Store.LoadAll().Recipes.First();
            (r.Icon, r.Color) = ("star", "#3BA7FF");
            session.Host.Store.Save(r);
            var again = session.Host.Store.LoadAll().Recipes.Single(x => x.Id == r.Id);
            Assert.Equal(("star", "#3BA7FF"), (again.Icon, again.Color));
        }
    }

    [Fact]
    public async Task The_picker_searches_icons_rings_the_picked_color_and_clears_both()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var look = new LookDialog("Icon and color: Hydrate", "Hydrate", "heart", "#FF5FA2", "", session.Host.Icons, session.Host.Iconify, ui);
            Assert.Equal("Hydrate", look.PreviewName);
            Assert.Equal("heart", look.SelectedIcon!.Id);
            Assert.True(look.ColorChoices.Single(c => c.Name == "Pink").IsSelected);
            Assert.Equal("Heart icon, Pink", look.LookSummary);

            // No icon is the first choice while nothing is typed.
            Assert.Equal(("", "No icon"), (look.ShownIcons[0].Id, look.ShownIcons[0].Name));

            // Search narrows the grid, and says so when nothing matches.
            look.IconSearch = "tro";
            Assert.Contains(look.ShownIcons, i => i.Id == "trophy");
            Assert.All(look.ShownIcons, i => Assert.Contains("tro", i.Name, StringComparison.OrdinalIgnoreCase));
            Assert.False(look.NoIconsMatch);
            look.IconSearch = "nothing-is-called-this";
            Assert.True(look.NoIconsMatch);
            look.IconSearch = "";

            // Picking a preset rings it and only it.
            look.PickColor.Execute("#3BA7FF");
            Assert.Equal(new[] { "Blue" }, look.ColorChoices.Where(c => c.IsSelected).Select(c => c.Name));
            Assert.True(look.ColorChoices.Single(c => c.Name == "Blue").ShowCheck);
            look.PickIcon.Execute("trophy");
            Assert.Equal(("trophy", "#3BA7FF"), (look.Icon, look.Color));

            // Clear: no icon, no color, and No color is the ringed one.
            look.Clear.Execute(null);
            Assert.True(look.IconImage.IsNone);
            Assert.False(look.HasColor);
            Assert.True(look.ColorChoices.Single(c => c.IsNone).IsSelected);
            Assert.False(look.ColorChoices.Single(c => c.IsNone).ShowCheck);
            Assert.Equal("No icon, no color", look.LookSummary);
            look.Ok.Execute(null);
            Assert.True(look.Accepted);
            Assert.Equal((null, null), look.Result);
        }
    }

    [Fact]
    public async Task Import_takes_over_the_search_row_and_closing_it_drops_what_was_typed()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var look = new LookDialog("Icon and color: Hydrate", "Hydrate", null, null, "", session.Host.Icons, session.Host.Iconify, ui);
            look.IconSearch = "tro";
            look.ToggleImport.Execute(null);
            Assert.True(look.ShowImport);
            look.ImportInput = "not a code";
            await look.ImportIcon.ExecuteAsync(null);
            Assert.NotNull(look.ImportError);
            look.ToggleImport.Execute(null);
            Assert.False(look.ShowImport);
            Assert.Equal(("", (string?)null), (look.ImportInput, look.ImportError));
            Assert.Equal("tro", look.IconSearch);                               // the search comes back as it was
        }
    }

    [Fact]
    public async Task A_recipe_gets_and_loses_its_icon_and_color_from_its_one_menu_line()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeRow Row() => page.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate");

            var menu = Row().BuildMenu();
            Assert.Null(menu.Find("Color"));
            var line = menu.Find("Icon and color...")!;
            Assert.True(line.IsLook);
            Assert.True(line.LookIcon!.IsNone);
            Assert.Null(line.LookColor);

            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PickIcon.Execute("heart"); l.PickColor.Execute("#2EC4C4"); dlg.Ok.Execute(null); });
            line.Command!.Execute(null);
            Assert.Equal(("heart", "#2EC4C4"), (session.Host.Runtime.Find("hydrate")!.Icon, session.Host.Runtime.Find("hydrate")!.Color));
            line = Row().BuildMenu().Find("Icon and color...")!;
            Assert.Equal(("heart", "#2EC4C4"), (line.LookIcon!.Id, line.LookColor));

            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.Clear.Execute(null); dlg.Ok.Execute(null); });
            line.Command!.Execute(null);
            var saved = session.Host.Store.LoadAll().Recipes.Single(r => r.Id == "hydrate");
            Assert.Equal((null, null), (saved.Icon, saved.Color));
            Assert.True(Row().Image.IsNone);
        }
    }

    [Fact]
    public async Task Copy_icon_and_color_from_one_recipe_and_paste_it_on_another_folder_or_category()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            LookClipboard.Forget();
            var page = shell.Recipes;
            RecipeRow Row(string id) => page.Rows.OfType<RecipeRow>().Single(r => r.Id == id);
            var other = page.Rows.OfType<RecipeRow>().First(r => r.Id != "hydrate").Id;

            // Nothing to copy from a recipe without a look, and nothing to paste before a copy.
            Assert.False(Row("hydrate").BuildMenu().Find("Copy icon and color")!.Command!.CanExecute(null));
            Assert.False(Row(other).BuildMenu().Find("Paste icon and color")!.Command!.CanExecute(null));

            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PickIcon.Execute("heart"); l.PickColor.Execute("#2EC4C4"); dlg.Ok.Execute(null); });
            Row("hydrate").BuildMenu().Find("Icon and color...")!.Command!.Execute(null);
            Row("hydrate").BuildMenu().Find("Copy icon and color")!.Command!.Execute(null);
            Row(other).BuildMenu().Find("Paste icon and color")!.Command!.Execute(null);
            var saved = session.Host.Store.LoadAll().Recipes.Single(r => r.Id == other);
            Assert.Equal(("heart", "#2EC4C4"), (saved.Icon, saved.Color));

            // The same copy pastes on a category.
            var header = page.Rows.OfType<RecipeGroupRow>().First(h => h.Key.Length > 0);
            page.GroupMenu(header).Find("Paste icon and color")!.Command!.Execute(null);
            Assert.Equal("#2EC4C4", page.Rows.OfType<RecipeGroupRow>().Single(h => h.Key == header.Key).Color);
        }
    }

    [Fact]
    public async Task A_category_keeps_its_usual_tag_after_clear_and_a_reward_keeps_an_icon()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            // Categories and folders fall back to their own glyph, called Default in the picker.
            var look = new LookDialog("Icon and color: Points", "Points", "coin", null, Glyphs.Category, session.Host.Icons, session.Host.Iconify, ui);
            look.Clear.Execute(null);
            Assert.Equal(Glyphs.Category, look.IconImage.Glyph);
            Assert.Equal("Default", look.ShownIcons[0].Name);
            Assert.Equal("Usual icon, no color", look.LookSummary);

            // A reward on Twitch always has an icon: Clear puts the star back, and there is no No icon choice.
            var reward = new RewardEditorDialog(session.Host, null, ui);
            reward.PickIcon.Execute("heart");
            reward.Clear.Execute(null);
            Assert.Equal("star", reward.Icon);
            Assert.DoesNotContain(reward.ShownIcons, i => i.Id.Length == 0);
        }
    }

    // Every test that copies a look lives in this class, so none runs at the same time as another:
    // the copied look is one for the whole app.

    [Fact]
    public async Task A_look_copied_on_Recipes_pastes_on_a_sound_a_sound_category_and_a_command_row()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            LookClipboard.Forget();
            var hydrate = shell.Recipes.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate");
            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PickIcon.Execute("heart"); l.PickColor.Execute("#2EC4C4"); dlg.Ok.Execute(null); });
            hydrate.BuildMenu().Find(MenuEntry.LookHeader)!.Command!.Execute(null);
            shell.Recipes.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate").BuildMenu().Find(MenuEntry.CopyLookHeader)!.Command!.Execute(null);
            Assert.Equal(("heart", "#2EC4C4"), LookClipboard.Copied);

            // A sound on another page, and its category bar.
            var wav = Path.Combine(session.Host.Paths.Root, "boom.wav");
            File.WriteAllBytes(wav, new Cuetra.Core.Voice.SpeechAudio(System.Text.Encoding.ASCII.GetBytes("AAAA"), 22050, 1, 16).ToWav());
            session.Host.Voices.SaveSound(new VoiceSound { Name = "boom", Group = "Hype", Files = [wav] });
            var sounds = new VoiceSoundsPage(session.Host, ui);
            sounds.MenuFor(sounds.Rows.Single())!.Find(MenuEntry.PasteLookHeader)!.Command!.Execute(null);
            Assert.Equal(("heart", "#2EC4C4"), (session.Host.Voices.FindSound("boom")!.Icon, session.Host.Voices.FindSound("boom")!.Color));
            sounds.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Hype").BuildMenu().Find(MenuEntry.PasteLookHeader)!.Command!.Execute(null);
            Assert.Equal("#2EC4C4", sounds.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Hype").Color);

            // Commands, Timers and Queues rows share one set of lines.
            ListLook? saved = null;
            var lines = ListLooks.Entries("!hello", ListLook.Of(null, null, null), [], "", session.Host, ui, l => saved = l, _ => { }).ToList();
            lines.Find(MenuEntry.PasteLookHeader)!.Command!.Execute(null);
            Assert.Equal(("heart", "#2EC4C4"), (saved!.Icon, saved.Color));
            // And copying from one of those rows replaces the copy.
            ListLooks.Entries("!bye", ListLook.Of(null, "star", null), [], "", session.Host, ui, _ => { }, _ => { }).ToList().Find(MenuEntry.CopyLookHeader)!.Command!.Execute(null);
            Assert.Equal(("star", null), LookClipboard.Copied);
        }
    }

    [Fact]
    public async Task The_Icon_and_color_window_copies_and_pastes_so_editors_in_other_windows_share_a_look()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            LookClipboard.Forget();
            var first = new LookDialog("Icon and color: Hydrate", "Hydrate", null, null, "", session.Host.Icons, session.Host.Iconify, ui);
            Assert.False(first.CopyLook.CanExecute(null));   // nothing picked yet
            Assert.False(first.PasteLook.CanExecute(null));  // nothing copied yet
            first.PickIcon.Execute("trophy");
            first.PickColor.Execute("#f2c14e");
            first.CopyLook.Execute(null);
            Assert.Equal(("trophy", "#F2C14E"), LookClipboard.Copied);
            Assert.NotNull(first.LookNote);

            // A reward editor opens the same window from its Change button: Paste there keeps the copy.
            var reward = new RewardEditorDialog(session.Host, null, ui);
            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; Assert.True(l.PasteLook.CanExecute(null)); l.PasteLook.Execute(null); dlg.Ok.Execute(null); });
            reward.ChangeLook.Execute(null);
            Assert.Equal(("trophy", "#F2C14E"), (reward.Icon, reward.Color));

            // The window's copy pastes from a right-click menu on Recipes.
            var hydrate = shell.Recipes.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate");
            hydrate.BuildMenu().Find(MenuEntry.PasteLookHeader)!.Command!.Execute(null);
            var saved = session.Host.Store.LoadAll().Recipes.Single(r => r.Id == "hydrate");
            Assert.Equal(("trophy", "#F2C14E"), (saved.Icon, saved.Color));

            // A color-only window takes just the color, and copies just its color.
            var glow = new LookDialog("Glow color", "Glow", null, null, "", session.Host.Icons, session.Host.Iconify, ui) { OnlyColor = true };
            glow.PasteLook.Execute(null);
            Assert.Equal(("", "#F2C14E"), (glow.Icon, glow.Color));
            glow.PickColor.Execute("#3BA7FF");
            glow.CopyLook.Execute(null);
            Assert.Equal((null, "#3BA7FF"), LookClipboard.Copied);

            // A reward always needs an icon: pasting a look with no icon puts the star back.
            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PasteLook.Execute(null); dlg.Ok.Execute(null); });
            reward.ChangeLook.Execute(null);
            Assert.Equal(("star", "#3BA7FF"), (reward.Icon, reward.Color));
        }
    }
}
