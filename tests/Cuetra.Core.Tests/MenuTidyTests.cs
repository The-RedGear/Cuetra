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
            Assert.Equal("Chat Sound Voice Overlays AI", groups[0]);
            Assert.StartsWith("Twitch OBS Studio", groups[1]);
            Assert.Equal("Files and web This PC Code", groups[^1]);

            var triggers = page.TriggerListMenu().Find("Add")!.Children!.Where(m => m.Children is not null).ToList();
            Assert.Contains(triggers, m => m.Header == "AI");
            foreach (var area in triggers)
                Assert.False(string.IsNullOrWhiteSpace(area.Glyph), $"{area.Header} in Add trigger has no icon");
            Assert.Equal("Ko-fi", triggers.Single(m => m.Header == "Integrations").Children!.Single(m => m.Header == "Ko-fi").Logo);
        }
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
