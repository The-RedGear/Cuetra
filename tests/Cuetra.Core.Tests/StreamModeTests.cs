using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Modes;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Stream modes: one mode at a time turns off the rewards and commands it lists. Normal turns nothing off.</summary>
public class StreamModeTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _clock = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;
    StreamModeService Modes => _host.Modes;

    public Task InitializeAsync()
    {
        Start();
        return Task.CompletedTask;
    }

    void Start(bool clock = false)
    {
        _host = clock ? new ShowHost(_data.Paths, _clock, writeLogFiles: false) : new ShowHost(_data.Paths, writeLogFiles: false);
        _twitch = new FakeConnection();
        _host.Chat.Register(_twitch);
        if (_host.Points.GetCurrency("gears") is null)
            _host.Points.UpsertCurrency(new Currency { Id = "gears", Name = "Gear", PluralName = "Gears" });
    }

    async Task Restart(bool clock = false)
    {
        await _host.DisposeAsync();
        Start(clock);
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    Task Chat(string login, string text) =>
        _host.Chat.IngestAsync(new Chat.ChatMessage(Guid.NewGuid().ToString("n"), "twitch", "chan", new Actor("twitch", "id-" + login, login, login, Array.Empty<string>()), text, DateTimeOffset.UtcNow));

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
        Assert.True(done(), string.Join("\n", _host.Activity.Snapshot().TakeLast(15).Select(e => e.Category + ": " + e.Message)));
    }

    async Task Settle()
    {
        for (var i = 0; i < 5; i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
    }

    bool Logged(string message) => _host.Activity.Snapshot().Any(e => e.Message == message);
    int Count(string message) => _host.Activity.Snapshot().Count(e => e.Message == message);

    static Recipe Command(string id, string command, string optionsId)
    {
        var r = Make.Command(id, command, Make.Step("log", ("message", $"INFO {id} ran")));
        r.Triggers[0].Options = new CommandOptions { Id = optionsId };
        return r;
    }

    void Change(string mode, Action<StreamMode> change)
    {
        var m = Modes.Get(mode)!;
        change(m);
        Modes.Update(m);
    }

    [Fact]
    public async Task A_new_show_starts_in_Normal_with_two_empty_starter_modes_and_keeps_changes_after_a_restart()
    {
        Assert.Equal(new[] { "Normal", "Shared chat", "Sponsored" }, Modes.Names);
        Assert.Equal("Normal", Modes.Current);
        Assert.True(Modes.IsNormal);
        Assert.Contains("turns nothing off yet", Modes.Summary("Shared chat"));

        Assert.Contains("Normal is the mode", Assert.Throws<ModeException>(() => Modes.Add("normal")).Message);
        Assert.Contains("already a mode", Assert.Throws<ModeException>(() => Modes.Add("shared CHAT")).Message);
        Modes.Add("Raid train");
        Change("Raid train", m => m.AllCommands = true);
        await Modes.SetCurrentAsync("raid train");
        Assert.Equal("Raid train", Modes.Current);
        await Modes.RemoveAsync("Sponsored");

        await Restart();
        Assert.Equal(new[] { "Normal", "Shared chat", "Raid train" }, Modes.Names);
        Assert.Equal("Raid train", Modes.Current);
        Assert.True(Modes.Get("Raid train")!.AllCommands);
        Assert.Equal("It turns off every command.", Modes.Summary("Raid train"));

        await Modes.RemoveAsync("Raid train");
        Assert.Equal("Normal", Modes.Current);
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message == "Removed the mode Raid train. The stream is back in Normal mode.");
    }

    [Fact]
    public async Task A_mode_turns_off_the_commands_it_lists_and_Activity_says_why()
    {
        var hug = Command("hug", "!hug", "hug-id");
        _host.Runtime.Load(new[] { hug, Command("lurk", "!lurk", "lurk-id") });
        Change("Shared chat", m => m.Commands.Add(StreamModeService.CommandKey(hug.Triggers[0])));
        Assert.Equal("hug-id", StreamModeService.CommandKey(hug.Triggers[0]));

        // Normal turns nothing off, even with the mode set up.
        await Chat("ana", "!hug");
        await Until(() => Logged("INFO hug ran"));

        await Modes.SetCurrentAsync("Shared chat");
        await Chat("ana", "!hug");
        await Chat("ana", "!lurk");
        await Until(() => Logged("INFO lurk ran"));
        await Settle();
        Assert.Equal(1, Count("INFO hug ran"));
        Assert.True(Logged("hug: skipped for ana. !hug is off in Shared chat mode."));
        Assert.Empty(_twitch.Sent);   // no reply set: a shared chat hears nothing

        await Modes.SetCurrentAsync("Normal");
        await Chat("ana", "!hug");
        await Until(() => Count("INFO hug ran") == 2);
    }

    [Fact]
    public async Task A_mode_turns_off_whole_recipes_by_hand_or_by_tag_whatever_starts_them()
    {
        var hug = Command("hug", "!hug", "hug-id");
        var raid = new Recipe
        {
            Id = "raid", Name = "Thank raiders", Tags = ["Loud"],
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid" } },
            Steps = { Make.Step("log", ("message", "INFO raid ran")) },
        };
        var lurk = Command("lurk", "!lurk", "lurk-id");
        _host.Runtime.Load(new[] { hug, raid, lurk });
        Modes.SetRecipeOff("Shared chat", "hug", true);
        Change("Shared chat", m => m.Tags.Add("Loud"));
        Change("Shared chat", m => m.Reply = "Not in shared chat, sorry");   // an Update from the Modes page keeps the recipes
        Assert.Equal(["hug"], Modes.Get("Shared chat")!.Recipes);
        Assert.Equal(["Shared chat"], Modes.ModesTurningOff(hug));
        Assert.Equal(["Shared chat"], Modes.ModesTurningOff(raid));
        Assert.Equal(["Shared chat"], Modes.ModesListing(hug));
        Assert.Empty(Modes.ModesListing(raid));
        Assert.Contains("1 recipe", Modes.Summary("Shared chat"));

        await Modes.SetCurrentAsync("Shared chat");
        await Chat("ana", "!hug");
        await _host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["viewers"] = 3 } });
        await Chat("ana", "!lurk");
        await Until(() => Logged("INFO lurk ran"));
        await Settle();
        Assert.False(Logged("INFO hug ran"));
        Assert.False(Logged("INFO raid ran"));
        Assert.True(Logged("hug: skipped for ana. hug is off in Shared chat mode."));
        Assert.True(Logged("Thank raiders: skipped for bo. Thank raiders is off in Shared chat mode, which turns off anything tagged Loud."));
        await Until(() => _twitch.Sent.Any(m => m.Text == "Not in shared chat, sorry"));   // a command hears the reply

        Modes.SetRecipeOff("Shared chat", "hug", false);
        await Chat("ana", "!hug");
        await Until(() => Logged("INFO hug ran"));
        await Modes.SetCurrentAsync("Normal");
        await _host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["viewers"] = 3 } });
        await Until(() => Logged("INFO raid ran"));
    }

    [Fact]
    public async Task Every_command_can_be_turned_off_and_the_reply_is_said_at_most_every_30_seconds()
    {
        await Restart(clock: true);
        _host.Runtime.Load(new[] { Command("hug", "!hug", "hug-id") });
        Change("Sponsored", m => { m.AllCommands = true; m.Reply = "Commands are resting for this stream."; });
        await Modes.SetCurrentAsync("Sponsored");

        await Chat("ana", "!hug");
        await Until(() => _twitch.Sent.Count == 1);
        Assert.Equal("Commands are resting for this stream.", _twitch.Sent[0].Text);
        Assert.True(Logged("hug: skipped for ana. !hug is off in Sponsored mode, which turns off every command."));

        await Chat("bo", "!hug");
        await Settle();
        Assert.Single(_twitch.Sent);

        _clock.Advance(TimeSpan.FromSeconds(31));
        await Chat("bo", "!hug");
        await Until(() => _twitch.Sent.Count == 2);
        Assert.False(Logged("INFO hug ran"));
    }

    [Fact]
    public async Task A_mode_turns_off_rewards_by_hand_by_tag_or_all_and_Twitch_pauses_them_until_Normal()
    {
        var fake = new FakeTwitchRewards();
        _host.Rewards.Twitch.Api = fake;
        await _host.Rewards.SaveAsync(new Reward { Name = "Scream", TwitchCost = 500 });
        await _host.Rewards.SaveAsync(new Reward { Name = "Airhorn", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" } });
        await _host.Rewards.SaveAsync(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears" });
        var scream = _host.Rewards.Find("Scream")!;
        var airhorn = _host.Rewards.Find("Airhorn")!;
        var hydrate = _host.Rewards.Find("Hydrate")!;
        Assert.False(fake.OnTwitch[scream.TwitchId!].Paused);

        Modes.SetRewardOff("Shared chat", scream.Id, true);
        Change("Shared chat", m => m.Tags.Add("sound effect"));
        Assert.Equal(new[] { "Shared chat" }, Modes.ModesTurningOff(airhorn));
        Assert.Empty(Modes.ModesListing(airhorn));
        Assert.Equal(new[] { "Shared chat" }, Modes.ModesListing(scream));

        await Modes.SetCurrentAsync("Shared chat");
        await Until(() => fake.OnTwitch[scream.TwitchId!].Paused);
        Assert.Equal("Scream is off in Shared chat mode.", _host.Rewards.HoldReason(_host.Rewards.Find(scream.Id)!));
        Assert.Equal("Airhorn is off in Shared chat mode, which turns off anything tagged Sound Effect.", _host.Rewards.HoldReason(_host.Rewards.Find(airhorn.Id)!));
        Assert.Null(_host.Rewards.HoldReason(_host.Rewards.Find(hydrate.Id)!));
        // The mode never changes the reward itself, so leaving it puts everything back.
        Assert.False(_host.Rewards.Find(scream.Id)!.Paused);

        _host.Points.Add(new ViewerKey("twitch", "id-ana"), "gears", 100, "test", "ana");
        await Chat("ana", "!redeem Airhorn");
        await Until(() => _twitch.Sent.Any(s => s.Text.Contains("Airhorn is off in Shared chat mode")));

        await Modes.SetCurrentAsync("Normal");
        await Until(() => !fake.OnTwitch[scream.TwitchId!].Paused);
        Assert.Null(_host.Rewards.HoldReason(_host.Rewards.Find(airhorn.Id)!));

        Change("Sponsored", m => m.AllRewards = true);
        await Modes.SetCurrentAsync("Sponsored");
        Assert.Equal("Hydrate is off in Sponsored mode, which turns off every reward.", _host.Rewards.HoldReason(_host.Rewards.Find(hydrate.Id)!));
        await Until(() => fake.OnTwitch[scream.TwitchId!].Paused);

        // A tag renamed on Rewards > Tags stays on the mode.
        await _host.Rewards.RenameTagAsync("Sound Effect", "SFX");
        Assert.Contains("SFX", Modes.Get("Shared chat")!.Tags);
    }

    [Fact]
    public async Task Old_reward_modes_move_to_stream_modes_once()
    {
        await _host.DisposeAsync();
        var data = new TempUserData();
        try
        {
            AtomicFile.WriteJson(Path.Combine(data.Paths.Rewards, "rewards.json"), new RewardsFile
            {
                Rewards =
                {
                    new Reward { Id = "shout", Name = "Shout", PointsCost = 5, Currency = "gears", ModesOff = { "Shared Chat", "Default" } },
                    new Reward { Id = "duel", Name = "1v1", PointsCost = 5, Currency = "gears", Modes = { "Ranked" } },
                    new Reward { Id = "hat", Name = "Hat", PointsCost = 5, Currency = "gears" },
                },
            });
            AtomicFile.WriteJson(Path.Combine(data.Paths.Rewards, "rules.json"), new RewardRulesFile { Mode = "Ranked", KnownModes = new() { "Default", "Ranked", "Shared Chat", "Lobby" } });

            _host = new ShowHost(data.Paths, writeLogFiles: false);
            Assert.Equal(new[] { "Normal", "Ranked", "Shared Chat", "Lobby" }, Modes.Names);
            Assert.Equal("Ranked", Modes.Current);
            Assert.Equal(new[] { "shout" }, Modes.Get("Shared Chat")!.Rewards.Where(id => id == "shout"));
            // Only for Ranked: off in every other mode, and Normal turns nothing off, so Activity says so.
            Assert.Contains("duel", Modes.Get("Shared Chat")!.Rewards);
            Assert.Contains("duel", Modes.Get("Lobby")!.Rewards);
            Assert.DoesNotContain("duel", Modes.Get("Ranked")!.Rewards);
            Assert.Contains(_host.Activity.Snapshot(), e => e.Message.StartsWith("1v1 was only for Ranked mode.") && e.Message.Contains("works in Normal mode"));
            Assert.Contains(_host.Activity.Snapshot(), e => e.Message.StartsWith("Modes moved out of Rewards"));
            Assert.All(_host.Rewards.Rewards, r => { Assert.Empty(r.Modes); Assert.Empty(r.ModesOff); });
            Assert.Null(_host.Rewards.HoldReason(_host.Rewards.Find("hat")!));
            Assert.DoesNotContain("\"Ranked\"", File.ReadAllText(Path.Combine(data.Paths.Rewards, "rewards.json")));

            await _host.DisposeAsync();
            _host = new ShowHost(data.Paths, writeLogFiles: false);
            Assert.Equal(new[] { "Normal", "Ranked", "Shared Chat", "Lobby" }, Modes.Names);
            Assert.DoesNotContain(_host.Activity.Snapshot(), e => e.Message.StartsWith("Modes moved out of Rewards"));
        }
        finally
        {
            await _host.DisposeAsync();
            data.Dispose();
            Start();
        }
    }

    [Fact]
    public async Task An_untouched_starter_set_of_old_reward_modes_is_not_moved()
    {
        await _host.DisposeAsync();
        var data = new TempUserData();
        try
        {
            AtomicFile.WriteJson(Path.Combine(data.Paths.Rewards, "rules.json"), new RewardRulesFile { KnownModes = RewardRules.BuiltInModes.ToList() });
            _host = new ShowHost(data.Paths, writeLogFiles: false);
            Assert.Equal(new[] { "Normal", "Shared chat", "Sponsored" }, Modes.Names);
        }
        finally
        {
            await _host.DisposeAsync();
            data.Dispose();
            Start();
        }
    }

    [Fact]
    public async Task A_broken_modes_file_says_so_in_Activity_and_starts_in_Normal()
    {
        await _host.DisposeAsync();
        File.WriteAllText(Path.Combine(_data.Paths.Services, "stream-modes.json"), "{ not json");
        Start();
        Assert.Equal(new[] { "Normal" }, Modes.Names);
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message.StartsWith("Could not read your stream modes (stream-modes.json)"));
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_data.Paths.Services, "stream-modes.json")));
    }

    [Fact]
    public async Task The_step_trigger_and_rename_follow_stream_modes()
    {
        _host.Runtime.Load(new[]
        {
            new Recipe { Id = "go", Name = "go", Steps = { Make.Step("rewards.mode", ("mode", "shared chat")), Make.Step("log", ("message", "INFO now %streamMode%")) } },
            new Recipe { Id = "back", Name = "back", Steps = { Make.Step("rewards.mode", ("mode", "Default")) } },
            new Recipe
            {
                Id = "note", Name = "note",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = StreamModeService.ChangedType, Source = StreamModeService.Source } },
                Steps = { Make.Step("log", ("message", "INFO %previousStreamMode% to %streamMode%")) },
            },
        });
        Assert.NotNull(Catalog.Triggers.SingleOrDefault(t => t.Type == StreamModeService.ChangedType));

        var sim = await _host.Runtime.RunAsync("go", simulated: true);
        Assert.True(sim.Success, sim.Error);
        Assert.Equal("Normal", Modes.Current);

        var go = await _host.Runtime.RunAsync("go");
        Assert.True(go.Success, go.Error);
        Assert.Equal("Shared chat", Modes.Current);
        await Until(() => Logged("INFO Normal to Shared chat"));
        Assert.True(Logged("INFO now Shared chat"));

        // "Default" was Normal before stream modes, so old recipes still go back.
        Assert.True((await _host.Runtime.RunAsync("back")).Success);
        Assert.Equal("Normal", Modes.Current);

        Modes.Rename("Shared chat", "Collab");
        Assert.Equal("Collab", _host.Runtime.Recipes.Single(r => r.Id == "go").Steps[0].Args["mode"]);
    }

    [Fact]
    public async Task The_Modes_page_adds_a_mode_picks_what_it_turns_off_and_switches_to_it()
    {
        await _host.Rewards.SaveAsync(new Reward { Name = "Airhorn", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" } });
        var hug = Command("hug", "!hug", "hug-id");
        _host.Runtime.Load(new[] { hug });
        var ui = new PresentationTests.FakeShell();
        var page = new StreamModesPage(_host, ui);
        Assert.Equal("Modes", page.Title);
        Assert.True(page.IsNormalPicked);
        Assert.Equal(new[] { "Normal", "Shared chat", "Sponsored" }, page.Rows.Select(r => r.Name));
        Assert.True(page.Rows[0].IsCurrent);
        Assert.False(page.Rows[0].Rename.CanExecute(null));

        page.NewModeText = "Raid train";
        page.AddTyped.Execute(null);
        Assert.Equal("", page.NewModeText);
        var editor = Assert.IsType<StreamModeEditor>(page.Editor);
        Assert.Equal("Raid train", editor.Name);
        Assert.Equal("Airhorn", Assert.Single(editor.Rewards).Label);
        Assert.Equal("!hug", Assert.Single(editor.Commands).Label);
        Assert.Contains(editor.Tags, t => t.Label == "Sound Effect");

        Assert.Equal("hug", Assert.Single(editor.Recipes).Label);
        editor.Recipes[0].On = true;
        Assert.Equal(new[] { "hug" }, Modes.Get("Raid train")!.Recipes);
        Assert.Equal("Recipes it turns off (1 of 1)", editor.RecipesTitle);
        editor.Recipes[0].On = false;
        editor.Commands[0].On = true;
        editor.Tags.Single(t => t.Label == "Sound Effect").On = true;
        editor.Reply = "Not during the raid train.";
        Assert.Same(editor, page.Editor);   // ticking keeps your place
        var saved = Modes.Get("Raid train")!;
        Assert.Equal(new[] { "hug-id" }, saved.Commands);
        Assert.Equal(new[] { "Sound Effect" }, saved.Tags);
        Assert.Equal("Not during the raid train.", saved.Reply);
        Assert.Equal("Commands it turns off (1 of 1)", editor.CommandsTitle);

        editor.AllRewards = true;
        Assert.False(editor.ShowRewardList);
        Assert.True(Modes.Get("Raid train")!.AllRewards);

        page.Rows.Single(r => r.Name == "Raid train").SwitchTo.Execute(null);
        await Until(() => Modes.Current == "Raid train");
        await Until(() => ui.Read(() => page.Rows.Single(r => r.Name == "Raid train").IsCurrent));
        Assert.Contains("Raid train mode", page.CurrentLine);

        page.Pick(page.Rows.Single(r => r.Name == "Normal"));
        Assert.True(page.IsNormalPicked);

        // Rename and remove ask first, then keep the list in step.
        ui.Answers.Enqueue(d => { var p = Assert.IsType<PromptDialog>(d); p.Text = "Raid"; p.Ok.Execute(null); });
        page.Rename(page.Rows.Single(r => r.Name == "Raid train"));
        Assert.Equal("Raid", Modes.Current);
        ui.Answers.Enqueue(d => { Assert.Contains("goes back to Normal", Assert.IsType<ConfirmDialog>(d).Message); d.Ok.Execute(null); });
        page.Remove(page.Rows.Single(r => r.Name == "Raid"));
        await Until(() => Modes.Current == "Normal");
        await Until(() => ui.Read(() => page.Rows.All(r => r.Name != "Raid")));
    }

    [Fact]
    public async Task The_reward_editor_turns_a_reward_off_in_the_modes_picked_there()
    {
        await _host.Rewards.SaveAsync(new Reward { Name = "Airhorn", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" } });
        var airhorn = _host.Rewards.Find("Airhorn")!;
        Change("Sponsored", m => m.AllRewards = true);
        Modes.SetRewardOff("Shared chat", airhorn.Id, true);

        var ui = new PresentationTests.FakeShell();
        var editor = new RewardEditorDialog(_host, airhorn, ui);
        Assert.Equal(new[] { "Shared chat" }, editor.OffInPicker.Names());
        Assert.Contains("Also off in Sponsored", editor.OffInNote);
        editor.OffInPicker.Picked.Single().Remove.Execute(null);
        editor.Ok.Execute(null);
        Assert.True(editor.Accepted, editor.Error);
        Assert.Empty(Modes.Get("Shared chat")!.Rewards);
    }
}
