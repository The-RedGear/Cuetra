using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Add menus and the step list, made easier to read: each streaming app is its own area, areas
/// sit in groups split by a line with a service's logo where Cuetra has one, popups are titled with
/// only the action's name, and the text beside a step's name shows plain values, not setting names.
/// </summary>
public class MenuTidyTests
{
    [Fact]
    public async Task Apps_are_their_own_areas_in_groups_with_logos_and_every_trigger_area_has_an_icon()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");

            var add = page.StepListMenu().Find("Add")!.Children!;
            Assert.NotNull(add.Find("OBS Studio", "Switch scene"));
            Assert.Null(add.Find("Streaming apps"));
            Assert.Equal("OBS Studio", add.Find("OBS Studio")!.Logo);
            Assert.Equal("Twitch", add.Find("Twitch")!.Logo);

            // A line before each group: Chat and sound, then platforms and apps, and so on.
            var lines = add.Select(m => m.IsSeparator ? "|" : m.Children is not null ? m.Header : null).OfType<string>().ToList();
            var groups = string.Join(" ", lines).Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Chat Sound Voice Overlays PNG Tuber AI", groups[0]);
            Assert.StartsWith("Twitch OBS Studio", groups[1]);
            Assert.Equal("Files and web This PC Code", groups[^1]);   // Lumia Stream sits with the apps

            var triggers = page.TriggerListMenu().Find("Add")!.Children!.Where(m => m.Children is not null).ToList();
            Assert.Contains(triggers, m => m.Header == "AI");
            foreach (var area in triggers)
                Assert.False(string.IsNullOrWhiteSpace(area.Glyph), $"{area.Header} in Add trigger has no icon");
            Assert.Equal("Streamlabs", triggers.Single(m => m.Header == "Integrations").Children!.Single(m => m.Header == "Streamlabs").Logo);
        }
    }

    [Fact]
    public async Task Settings_reorders_and_hides_Add_menu_areas_and_keeps_them_after_a_restart()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            var rows = shell.Settings.AddMenus;
            Assert.Equal(new[] { "Add step menu", "Add trigger menu" }, rows.Select(r => r.Name));
            Assert.Equal("Cuetra's order, every area shown", rows[0].Summary);

            // Change: Voice moves above Sound, Code is hidden. Cancel first changes nothing.
            ui.Answers.Enqueue(dlg =>
            {
                var m = (MenuLayoutDialog)dlg;
                m.Rows.Single(r => r.Name == "Voice").Up.Execute(null);
                m.Cancel.Execute(null);
            });
            rows[0].Change.Execute(null);
            Assert.Equal("Cuetra's order, every area shown", rows[0].Summary);

            ui.Answers.Enqueue(dlg =>
            {
                var m = (MenuLayoutDialog)dlg;
                // Up is off on the first area of a group, so areas stay in their group.
                Assert.False(m.Rows.Single(r => r.Name == "Chat").Up.CanExecute(null));
                Assert.False(m.Rows.Single(r => r.Name == "Twitch").Up.CanExecute(null));
                Assert.True(m.Rows.Single(r => r.Name == "Twitch").GroupStart);
                m.Rows.Single(r => r.Name == "Voice").Up.Execute(null);
                m.Rows.Single(r => r.Name == "Code").Shown = false;
                m.Ok.Execute(null);
            });
            rows[0].Change.Execute(null);
            Assert.Equal("Your order, 1 area hidden", rows[0].Summary);

            var areas = page.StepListMenu().Find("Add")!.Children!.Where(m => m.Children is not null).Select(m => m.Header).ToList();
            Assert.Equal(new[] { "Chat", "Voice", "Sound" }, areas.Take(3));
            Assert.DoesNotContain("Code", areas);
            // A hidden area still shows when you search.
            page.StepSearch = "run python";
            Assert.Contains(page.StepMatches, h => h.Kind == "code.python");

            var prefs = File.ReadAllText(Path.Combine(session.Host.Paths.Root, "preferences.json"));
            Assert.Contains("stepMenuHidden", prefs);

            // Saved: a new layout loaded from what was saved reads the same.
            var again = new MenuLayout("Add step menu", MenuLayout.StepGroups);
            var json = System.Text.Json.JsonDocument.Parse(prefs).RootElement;
            again.Load(json.GetProperty("stepMenuOrder").EnumerateArray().Select(e => e.GetString()!), json.GetProperty("stepMenuHidden").EnumerateArray().Select(e => e.GetString()!), (_, _) => { });
            Assert.True(again.IsHidden("Code"));
            Assert.Equal(new[] { "Chat", "Voice", "Sound", "Overlays", "PNG Tuber", "AI" }, again.Groups[0]);

            // Reset in the popup brings back Cuetra's order.
            ui.Answers.Enqueue(dlg => { var m = (MenuLayoutDialog)dlg; m.Reset.Execute(null); m.Ok.Execute(null); });
            rows[0].Change.Execute(null);
            Assert.Equal("Cuetra's order, every area shown", rows[0].Summary);
            Assert.Contains("Code", page.StepListMenu().Find("Add")!.Children!.Select(m => m.Header));

            // The trigger menu has its own layout.
            ui.Answers.Enqueue(dlg => { var m = (MenuLayoutDialog)dlg; m.Rows.Single(r => r.Name == "Custom").Shown = false; m.Ok.Execute(null); });
            rows[1].Change.Execute(null);
            Assert.DoesNotContain("Custom", page.TriggerListMenu().Find("Add")!.Children!.Select(m => m.Header));
            Assert.Contains("Code", page.StepListMenu().Find("Add")!.Children!.Select(m => m.Header));
        }
    }

    [Fact]
    public void A_layout_keeps_areas_in_their_group_and_puts_new_areas_last()
    {
        var layout = new MenuLayout("Add step menu", MenuLayout.StepGroups);
        layout.Load(["Points and timers", "Viewers"], ["Kick"], (_, _) => { });
        Assert.Equal(new[] { "Points and timers", "Viewers", "Giveaways and lists" }, layout.Groups[2]);
        var arranged = layout.Arrange(new[] { "Chat", "Kick", "Twitch", "Viewers", "Points and timers", "My mod" }, a => a);
        Assert.Equal(new[] { "Chat" }, arranged[0]);
        Assert.Equal(new[] { "Twitch" }, arranged[1]);
        Assert.Equal(new[] { "Points and timers", "Viewers" }, arranged[2]);
        Assert.Equal(new[] { "My mod" }, arranged[^1]);
    }

    [Fact]
    public void Popups_are_titled_with_only_the_action_name()
    {
        var info = Catalog.Step("obs.filter")!;
        var editor = new StepEditorDialog(info, new Step { Kind = "obs.filter" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        Assert.Equal("Control filter", editor.Title);
        Assert.DoesNotContain(">", editor.Title);
    }

    [Fact]
    public void The_text_beside_a_step_shows_plain_values_not_setting_names()
    {
        static string Line(params (string, string)[] args) => RecipesViewModel.Summarize(Make.Step(args[0].Item2, args[1..]));

        // Play sound: the sound, not "source=your sound, sound=..., playOn=...".
        Assert.Equal("GTA 6 Ringtone", Line(("kind", "sound.play"), ("source", "your sound"), ("sound", "GTA 6 Ringtone"), ("playOn", Cuetra.Core.Voice.SpeechFrom.StreamOutput)));
        // A file shows only its name; settings that only fit a folder stay out.
        Assert.Equal("ringtone.mp3", Line(("kind", "sound.play"), ("source", "a file"), ("sound", "Old pick"), ("path", @"R:\Sounds\ringtone.mp3"), ("order", "shuffle")));
        // A number keeps its name, a switch that is on shows its name.
        Assert.Equal("GTA 6 Ringtone, volume 80, wait until it ends", Line(("kind", "sound.play"), ("sound", "GTA 6 Ringtone"), ("volume", "80"), ("wait", "true")));

        var speak = Line(("kind", "tts.speak"), ("text", "%rawInput%"), ("voice", "Jason"));
        Assert.StartsWith("what they typed", speak);
        Assert.Contains("Jason", speak);
        Assert.DoesNotContain("=", speak);

        Assert.Equal("1 second", Line(("kind", "wait"), ("amount", "1"), ("unit", "seconds")));
        Assert.DoesNotContain("=", Line(("kind", "obs.filter"), ("on", "scene"), ("scene", "Main"), ("source", "Cam"), ("filter", "Shake")));
        Assert.Equal("Main, Shake", Line(("kind", "obs.filter"), ("on", "scene"), ("scene", "Main"), ("source", "Cam"), ("filter", "Shake")));
    }
}
