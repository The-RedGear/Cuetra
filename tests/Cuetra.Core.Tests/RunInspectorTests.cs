using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Inspect variables in Run History: every variable a run had, its type, and what the run changed.</summary>
public class RunInspectorTests
{
    [Fact]
    public void Capture_keeps_every_variable_with_a_type_and_hides_only_secrets()
    {
        var vars = new Dictionary<string, object?>
        {
            ["user"] = "sam", ["bits"] = 100, ["share"] = 2.5, ["isSub"] = true, ["nothing"] = null,
            ["clip"] = "https://clips.twitch.tv/Funny", ["message"] = "@redgear hello", ["contact"] = "sam@example.com",
            ["hook"] = "https://example.com/x?token=abc", ["apiKey"] = "never", ["list"] = new[] { 1, 2 },
            ["long"] = new string('a', 5000),
        };
        for (var i = 0; i < 150; i++) vars[$"v{i}"] = i;
        var got = RunHistory.Capture(vars).ToDictionary(v => v.Name);

        Assert.Equal(vars.Count, got.Count); // no 64 limit any more
        Assert.Equal(("text", "sam"), (got["user"].Type, got["user"].Value));
        Assert.Equal("whole number", got["bits"].Type);
        Assert.Equal("2.5", got["share"].Value);
        Assert.Equal("yes or no", got["isSub"].Type);
        Assert.Equal("empty", got["nothing"].Type);
        Assert.Equal("[1,2]", got["list"].Value);
        Assert.False(got["clip"].Hidden);
        Assert.False(got["message"].Hidden);
        foreach (var secret in new[] { "contact", "hook", "apiKey" })
        {
            Assert.True(got[secret].Hidden, secret);
            Assert.Empty(got[secret].Value);
        }
        Assert.Contains("1000 more characters", got["long"].Value);
    }

    [Fact]
    public void The_inspector_shows_what_the_run_added_changed_and_removed_and_filters()
    {
        var ui = new FakeShell();
        var run = new RunRecord("r1", "x", "Thank raiders", "default", RunState.Completed, "sam", false,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMilliseconds(40), 2, null)
        {
            Queued = new[] { new RunVariable("user", "text", "sam"), new RunVariable("viewers", "whole number", "12"), new RunVariable("temp", "text", "x"), new RunVariable("token", "text", "", true) },
            Final = new[] { new RunVariable("user", "text", "sam"), new RunVariable("viewers", "whole number", "13"), new RunVariable("greeting", "text", "hi sam"), new RunVariable("token", "text", "", true) },
        };
        var dialog = new RunVariableDialog(run, ui);

        Assert.Equal("Inspect variables: Thank raiders", dialog.Title);
        Assert.Equal(5, dialog.Rows.Count);
        Assert.Equal(3, dialog.Changed);
        var rows = dialog.Rows.ToDictionary(r => r.Name);
        Assert.Equal(("Changed", "12", "13"), (rows["viewers"].Change, rows["viewers"].Before, rows["viewers"].Value));
        Assert.Equal("New", rows["greeting"].Change);
        Assert.Equal(("Removed", "x"), (rows["temp"].Change, rows["temp"].Value));
        Assert.Equal("", rows["user"].Change);
        Assert.True(rows["token"].Hidden);
        Assert.False(rows["token"].BuildMenu().Find("Copy value")!.Command!.CanExecute(null));

        dialog.OnlyChanged = true;
        Assert.Equal(new[] { "viewers", "greeting", "temp" }, dialog.Rows.Select(r => r.Name).OrderBy(n => n == "viewers" ? 0 : n == "greeting" ? 1 : 2));
        dialog.OnlyChanged = false;
        dialog.Filter = "%gree";
        Assert.Equal("greeting", Assert.Single(dialog.Rows).Name);
        dialog.Filter = "hi sam";
        Assert.Single(dialog.Rows);
        dialog.Filter = "nope";
        Assert.False(dialog.HasRows);

        rows["greeting"].BuildMenu().Click("Copy %greeting%");
        Assert.Equal("%greeting%", ui.Clipboard);
        rows["viewers"].BuildMenu().Click("Copy value when queued");
        Assert.Equal("12", ui.Clipboard);
    }

    [Fact]
    public async Task Run_History_opens_the_inspector_on_double_click_with_the_runs_variables()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = (RunHistoryViewModel)shell.Find("Run History").Page;
            await session.Host.Runtime.RunAsync("hello", new Dictionary<string, object?> { ["userName"] = "alice", ["rawInput"] = "hi" });
            await session.Host.Runtime.DrainAsync();
            await Until(() => page.Items.Any(r => r.CompletedAt.Length > 0));
            var row = page.Items.First(r => r.CompletedAt.Length > 0);
            Assert.True(row.Variables >= 2);

            page.InspectCommand.Execute(row);
            var dialog = Assert.IsType<RunVariableDialog>(ui.Dialogs.Last());
            Assert.Contains(dialog.Rows, r => r.Name == "userName" && r.Value == "alice");
            page.MenuFor(row)!.Click("Inspect variables");
            Assert.IsType<RunVariableDialog>(ui.Dialogs.Last());
        }
    }
}
