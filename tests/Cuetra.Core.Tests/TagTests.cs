using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Tags are plain labels on rewards and commands. A stream mode turns off everything with a tag it ticks.</summary>
public class TagTests
{
    [Fact]
    public async Task The_command_editor_puts_tags_on_a_command_and_a_mode_turns_off_everything_with_the_tag()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = (CommandsViewModel)shell.Find("Commands").Page!;
            await host.Rewards.SaveAsync(new Reward { Name = "Airhorn", TwitchCost = 100, Tags = { "Spammy" } });

            var hi = page.Items.Single(r => r.Command == "!hello");
            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Contains("Spammy", e.TagPicker.Choices);   // the same list rewards use
                Assert.False(e.HasOffInLine);
                e.TagPicker.Choice = "Spammy";
                e.TagPicker.Typed = "Greeting";   // typed but not added: Save keeps it
                e.Ok.Execute(null);
                Assert.Null(e.Error);
            });
            page.Edit.Execute(hi);
            Trigger Hi() => host.Runtime.Recipes.SelectMany(r => r.Triggers).Single(t => t.Command == "!hello");
            await PresentationTests.Until(() => Hi().Options?.Tags.Count == 2);
            Assert.Equal(new[] { "Spammy", "Greeting" }, Hi().Options!.Tags);
            Assert.Contains("Greeting", host.Rewards.TagsInUse());
            Assert.Equal(new[] { "Airhorn" }, host.Rewards.TagUse("spammy").Rewards);
            Assert.Equal(new[] { "!hello" }, host.Rewards.TagUse("spammy").Commands);

            // The Commands search finds it by tag.
            page.Filter = "greet";
            Assert.Equal("!hello", Assert.Single(page.Items).Command);
            page.Filter = "";

            var shared = host.Modes.Get("Shared chat")!;
            shared.Tags.Add("Spammy");
            host.Modes.Update(shared);
            Assert.Equal(new[] { "Shared chat" }, host.Modes.ModesTurningOff(Hi()));
            Assert.Contains("anything tagged Spammy", host.Modes.Summary("Shared chat"));
            Assert.Null(host.Modes.CommandOff(Hi()));   // Normal turns nothing off
            await host.Modes.SetCurrentAsync("Shared chat");
            Assert.Equal("!hello is off in Shared chat mode, which turns off anything tagged Spammy.", host.Modes.CommandOff(Hi()));
            Assert.Equal("Airhorn is off in Shared chat mode, which turns off anything tagged Spammy.", host.Rewards.HoldReason(host.Rewards.Find("Airhorn")!));

            // The editor says which modes turn it off.
            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Equal("Off in Shared chat mode. Change that on Modes.", e.OffInLine);
                e.Cancel.Execute(null);
            });
            page.Edit.Execute(page.Items.Single(r => r.Command == "!hello"));

            // Modes > Tags lists what has each tag and the modes that turn it off, and a rename follows everywhere.
            var tags = Assert.IsType<TagsPage>(shell.Find("Tags").Page);
            await PresentationTests.Until(() => ui.Read(() => tags.Rows.Any(t => t.Name == "Spammy" && t.HasOffIn)));
            var row = ui.Read(() => tags.Rows.Single(t => t.Name == "Spammy"));
            Assert.Equal("On the reward Airhorn; the command !hello.", row.Use);
            Assert.Equal("Off in Shared chat", row.OffIn);
            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "Noisy"; p.Ok.Execute(null); });
            row.Rename.Execute(null);
            await PresentationTests.Until(() => Hi().Options!.Tags.Contains("Noisy"));
            Assert.Contains("Noisy", host.Rewards.Find("Airhorn")!.Tags);
            Assert.Contains("Noisy", host.Modes.Get("Shared chat")!.Tags);
            Assert.NotNull(host.Modes.CommandOff(Hi()));

            // A tag still on a command cannot be removed.
            var used = Assert.Throws<RewardException>(() => host.Rewards.RemoveTag("Greeting"));
            Assert.Contains("!hello", used.Message);
        }
    }

    [Fact]
    public async Task Old_tag_switches_move_once_a_tag_that_was_off_pauses_its_rewards()
    {
        using var data = new TempUserData();
        AtomicFile.WriteJson(Path.Combine(data.Paths.Rewards, "rewards.json"), new RewardsFile
        {
            Rewards =
            {
                new Reward { Id = "horn", Name = "Airhorn", TwitchCost = 100, Tags = { "Sound Effect" } },
                new Reward { Id = "tts", Name = "Speak", TwitchCost = 100, Tags = { "TTS" } },
                new Reward { Id = "quiet", Name = "Quiet hour", TwitchCost = 100, TagsOff = { "TTS" } },
            },
        });
        var rules = new RewardRulesFile();
        rules.Tags["Sound Effect"] = "off";
        rules.Tags["TTS"] = "on";
        AtomicFile.WriteJson(Path.Combine(data.Paths.Rewards, "rules.json"), rules);

        await using (var host = new ShowHost(data.Paths, writeLogFiles: false))
        {
            Assert.True(host.Rewards.Find("horn")!.Paused);
            Assert.False(host.Rewards.Find("tts")!.Paused);
            Assert.Empty(host.Rewards.Find("quiet")!.TagsOff);
            Assert.Empty(host.Rewards.Rules.Tags);
            var note = host.Activity.Snapshot().Single(e => e.Message.StartsWith("Tags are plain labels now")).Message;
            Assert.Contains("The Sound Effect tag was switched Off, so its 1 reward(s) are paused now (Airhorn).", note);
            Assert.Contains("The TTS tag was switched On", note);
            Assert.Contains("Quiet hour was off while the TTS tag was on.", note);
            Assert.Null(host.Rewards.HoldReason(host.Rewards.Find("quiet")!));
            Assert.DoesNotContain("TagsOff\": [\"", File.ReadAllText(Path.Combine(data.Paths.Rewards, "rewards.json")).Replace(" ", ""));
        }
        await using (var again = new ShowHost(data.Paths, writeLogFiles: false))
            Assert.DoesNotContain(again.Activity.Snapshot(), e => e.Message.StartsWith("Tags are plain labels now"));
    }

    [Fact]
    public async Task Steps_saved_with_tag_switches_open_as_pause_or_resume_and_run()
    {
        var recipe = new Recipe
        {
            Id = "old", Name = "old",
            Steps =
            {
                Make.Step("rewards.tag-switch", ("tag", "Sound Effect"), ("state", "off")),
                Make.Step("rewards.tag", ("tag", "Sound Effect"), ("change", "tag auto")),
                new Step { Kind = "if", Then = new() { Make.Step("rewards.tag-switch", ("tag", "TTS"), ("state", "on")) } },
                Make.Step("rewards.tag", ("tag", "TTS"), ("change", "tag off")),
            },
        };
        Assert.True(RecipeStore.Upgrade(recipe));
        Assert.Equal(("rewards.tag", "pause"), (recipe.Steps[0].Kind, recipe.Steps[0].Args["change"]));
        Assert.False(recipe.Steps[0].Args.ContainsKey("state"));
        Assert.Equal("resume", recipe.Steps[1].Args["change"]);
        Assert.Equal(("rewards.tag", "resume"), (recipe.Steps[2].Then[0].Kind, recipe.Steps[2].Then[0].Args["change"]));
        Assert.Equal("pause", recipe.Steps[3].Args["change"]);
        Assert.False(RecipeStore.Upgrade(recipe));
        Assert.Null(Catalog.Step("rewards.tag-switch"));

        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        host.Points.UpsertCurrency(new Cuetra.Core.Points.Currency { Id = "gears", Name = "Gear", PluralName = "Gears" });
        await host.Rewards.SaveAsync(new Reward { Name = "Airhorn", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" } });
        var run = new Recipe { Id = "run", Name = "run", Steps = { Make.Step("rewards.tag-switch", ("tag", "sound effect"), ("state", "off")) } };
        RecipeStore.Upgrade(run);
        host.Runtime.Load(new[] { run });
        var result = await host.Runtime.RunAsync("run");
        Assert.True(result.Success, result.Error);
        Assert.True(host.Rewards.Find("Airhorn")!.Paused);
        Assert.True(host.Rewards.TaggedPaused("Sound Effect"));
        Assert.Equal(1, await host.Rewards.PauseTaggedAsync("Sound Effect", false));
        Assert.False(host.Rewards.TaggedPaused("Sound Effect"));
        Assert.Contains("No rewards have the tag", (await Assert.ThrowsAsync<RewardException>(() => host.Rewards.PauseTaggedAsync("Nope", true))).Message);
    }
}
