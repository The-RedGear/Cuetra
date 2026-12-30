using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Step windows lay their settings out compactly, weights only show where they matter, and the Variables panel finds any variable.</summary>
public sealed class CompactStepsTests
{
    [Fact]
    public void Speak_text_pairs_short_settings_puts_sliders_on_one_line_and_switches_in_chips()
    {
        var dlg = new StepEditorDialog(Catalog.Step("tts.speak")!, new Step { Kind = "tts.speak" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        string Show(object row) => row switch
        {
            FieldSectionRow s => "## " + s.Title,
            FieldPairRow p => string.Join(" | ", p.Fields.Select(f => f.Spec.Name)),
            FieldSliderRow s => "slider " + s.Field.Spec.Name,
            FieldChipRow c => "chips " + string.Join(" ", c.Fields.Select(f => f.Spec.Name)),
            FieldEditorRow e => "editor " + e.Field.Spec.Name,
            _ => "?",
        };
        Assert.Equal(new[]
        {
            "text", "voice | playOn", "priority | who",
            "## Sound", "slider rate", "slider pitch", "slider volume", "editor filters",
            "## Queue", "chips filter wait waitAll", "slider maxWaiting",
        }, dlg.Rows.Select(Show));

        // Every setting is still there, once.
        Assert.Equal(dlg.Fields.Count, dlg.Rows.OfType<FieldRow>().Where(r => r is not FieldSectionRow).Sum(r => r.Fields.Count));
        // Outside a random group the weight stays hidden; On sits in the title bar.
        Assert.False(dlg.ShowWeight);
        Assert.IsType<StepHeader>(dlg.HeaderExtra);
    }

    [Fact]
    public void A_row_hides_when_all_its_settings_are_hidden()
    {
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        var folderRow = dlg.Rows.OfType<FieldRow>().First(r => r.Fields.Any(f => f.Spec.Name == "folder"));
        Assert.False(folderRow.IsShown);   // Play starts on Your sound
        dlg.Fields.Single(f => f.Spec.Name == "source").SegmentIndex = 2;
        Assert.True(folderRow.IsShown);
    }

    [Fact]
    public async Task A_random_group_runs_one_of_its_steps_by_weight()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var group = new Step { Kind = "group", Args = { [GroupStep.RandomArg] = "true" }, Steps = new() { Make.Step("log", ("message", "said-A")), Make.Step("log", ("message", "said-B")), Make.Step("log", ("message", "said-C")) } };
        group.Steps[1].Weight = 50;
        host.Runtime.Load(new[] { new Recipe { Id = "pick", Name = "pick", Steps = { group, Make.Step("log", ("message", "after")) } } });
        host.Runtime.Rng = new Random(3);

        var result = await host.Runtime.RunAsync("pick");
        Assert.True(result.Success, result.Error);
        Assert.Equal(1, new[] { "said-A", "said-B", "said-C" }.Count(m => Make.HasActivity(host.Activity, m)));
        Assert.True(Make.HasActivity(host.Activity, "group picked step"));
        Assert.True(Make.HasActivity(host.Activity, "after"));

        // Random off: every step in the group runs.
        group.Args.Remove(GroupStep.RandomArg);
        host.Runtime.Load(new[] { new Recipe { Id = "all", Name = "all", Steps = { group } } });
        Assert.Equal(4, (await host.Runtime.RunAsync("all")).StepsRun);
        Assert.Contains("Random should be true or false", string.Join(" ", new GroupStep().Validate(new Step { Kind = "group", Args = { ["random"] = "maybe" } })));
    }

    [Fact]
    public async Task Weight_shows_only_in_a_random_group_and_is_set_from_the_right_click_menu()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "coins");
            page.ChangeSelected(r => r.Steps.Add(new Step { Kind = "group", Steps = new() { Make.Step("log", ("message", "a")), Make.Step("log", ("message", "b")) } }));
            StepItem Group() => page.Steps.Single(s => s.Kind == "group");
            StepItem Inside() => page.Steps.First(s => s.Kind == "log" && s.Depth == 1);
            StepItem Top() => page.Steps.First(s => s.IsStep && s.Depth == 0);

            Assert.False(Group().BuildMenu().Find("Random")!.IsChecked);
            Assert.Null(Inside().BuildMenu().Find("Weight (1)..."));

            Group().BuildMenu().Find("Random")!.Command!.Execute(null);
            Assert.True(GroupStep.IsRandom(session.Host.Runtime.Find("coins")!.Steps.Single(s => s.Kind == "group")));
            Assert.NotNull(Inside().BuildMenu().Find("Weight (1)..."));
            Assert.Null(Top().BuildMenu().Find("Weight (1)..."));   // the recipe itself is not random

            // A bad weight is refused in the box; a good one saves.
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "0"; dlg.Ok.Execute(null); Assert.NotNull(dlg.Error); });
            Inside().BuildMenu().Find("Weight (1)...")!.Command!.Execute(null);
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "4"; dlg.Ok.Execute(null); });
            Inside().BuildMenu().Find("Weight (1)...")!.Command!.Execute(null);
            Assert.Equal(4, session.Host.Runtime.Find("coins")!.Steps.Single(s => s.Kind == "group").Steps![0].Weight);

            // The step window shows the weight only inside the random group.
            bool? shown = null;
            ui.Answers.Enqueue(dlg => shown = ((StepEditorDialog)dlg).ShowWeight);
            Inside().BuildMenu().Find("Edit...")!.Command!.Execute(null);
            Assert.True(shown);
            ui.Answers.Enqueue(dlg => shown = dlg is StepEditorDialog s ? s.ShowWeight : null);
            Top().BuildMenu().Find("Edit...")!.Command!.Execute(null);
            Assert.False(shown ?? false);
        }
    }

    [Fact]
    public async Task Variables_panel_says_which_variable_works_for_every_trigger_and_finds_any_by_platform_or_meaning()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var twitch = Catalog.Triggers.First(t => t.Category == "Twitch" && t.Kind == TriggerKind.Event && t.AllVariables.Contains("user") && t.Variables.Count > 0);
            var youtube = Catalog.Triggers.First(t => t.Category == "YouTube" && t.Kind == TriggerKind.Event && t.AllVariables.Contains("user"));
            var twitchOnly = twitch.AllVariables.First(v => !youtube.AllVariables.Contains(v, StringComparer.OrdinalIgnoreCase));
            var recipe = new Recipe { Id = "both", Name = "Both", Triggers = { twitch.Create(), youtube.Create() }, Steps = { Make.Step("tts.speak", ("text", "hi")) } };
            session.Host.Variables.SetGlobal("deaths", "7");

            var panel = new VariablesPanel(session.Host, recipe, ui);
            VariableEntry Get(string usage) => panel.Groups.SelectMany(g => g.Items).Single(e => e.Usage == usage);

            var user = Get("%user%");
            Assert.Equal("trigger", user.Kind);
            Assert.True(user.NoteIsGood);
            Assert.Contains("Use this one", user.Note);
            Assert.Equal("Display name of the viewer", user.Description);
            var only = Get($"%{twitchOnly}%");
            Assert.False(only.NoteIsGood);
            Assert.Contains("Empty when " + youtube.Path, only.Note);
            Assert.Equal("Set by the Speak text step", Get("%speechId%").Description);
            Assert.Equal("7", Get("%global.deaths%").Value);
            Assert.Equal(("Alice", true, "e.g. Alice"), (user.Value, user.IsSample, user.ValueText));   // no run yet: an example

            // Other triggers' variables only show while searching, found by words in their name or trigger.
            Assert.DoesNotContain(panel.Groups, g => g.Title == "Set by other triggers");
            panel.Search = "ad length";
            Assert.Contains(panel.Groups.SelectMany(g => g.Items), e => e.Name == "adLengthMs" && e.Platforms.Contains("Twitch"));
            panel.Search = "zzznothing";
            Assert.True(panel.IsEmpty);
            panel.Search = "";
            panel.Filter = "Yours";
            Assert.Equal(new[] { "%global.deaths%" }, panel.Groups.SelectMany(g => g.Items).Select(e => e.Usage));
            panel.Filter = "YouTube";
            Assert.DoesNotContain(panel.Groups.SelectMany(g => g.Items), e => e.Usage == $"%{twitchOnly}%");

            // Click: into the box with the cursor, or copied when there is none.
            panel.Filter = "All";
            Get("%user%").Pick.Execute(null);
            Assert.Equal("%user%", ui.Clipboard);
            Assert.Contains("Copied %user%", panel.Note);
            string? put = null;
            panel.InsertAtCursor = t => { put = t; return true; };
            Get("%global.deaths%").Pick.Execute(null);
            Assert.Equal("%global.deaths%", put);
            Assert.Equal("Added %global.deaths%.", panel.Note);
        }
    }
}
