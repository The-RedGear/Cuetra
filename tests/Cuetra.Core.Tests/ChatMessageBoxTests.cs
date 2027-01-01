using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The message box: the speech player's buttons under it, and its animation, in the Chat window, Chat settings and the OBS dock.</summary>
public class ChatMessageBoxTests
{
    [Fact]
    public void Animation_styles_and_speeds_are_checked_and_speed_scales_every_moment()
    {
        var s = new ChatLookSettings();
        Assert.Equal((ChatInputMotion.Glow, ChatInputMotion.Normal), (s.InputMotion, s.InputMotionSpeed));   // on out of the box, and subtle
        s.InputMotion = "<b>bounce</b>";
        s.InputMotionSpeed = "warp";
        var n = s.Normalized();
        Assert.Equal((ChatInputMotion.Glow, ChatInputMotion.Normal), (n.InputMotion, n.InputMotionSpeed));

        var normal = ChatInputMotion.For(ChatInputMotion.Normal);
        var slow = ChatInputMotion.For(ChatInputMotion.Slow);
        var fast = ChatInputMotion.For(ChatInputMotion.Fast);
        Assert.True(slow.FocusMs > normal.FocusMs && normal.FocusMs > fast.FocusMs);
        Assert.True(slow.SendMs > normal.SendMs && normal.SendMs > fast.SendMs);
        Assert.True(slow.TypeMs > normal.TypeMs && normal.TypeMs > fast.TypeMs);
        Assert.Equal(normal, ChatInputMotion.For(null));
        Assert.True(normal.SendMs <= 400, "send stays quick");

        // Off reacts to nothing; each style reacts to send, and only glow to each key.
        Assert.False(ChatInputMotion.ReactsToSend(ChatInputMotion.Off) || ChatInputMotion.GlowsOnFocus(ChatInputMotion.Off) || ChatInputMotion.LiftsOnFocus(ChatInputMotion.Off));
        Assert.All(new[] { ChatInputMotion.Glow, ChatInputMotion.Lift, ChatInputMotion.Pulse }, m => Assert.True(ChatInputMotion.ReactsToSend(m)));
        Assert.Equal(new[] { ChatInputMotion.Glow }, ChatInputMotion.Styles.Where(ChatInputMotion.ReactsToTyping));
    }

    [Fact]
    public async Task Chat_settings_set_the_player_buttons_and_the_animation_in_the_Chat_window()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            Assert.NotNull(chat.Player);
            Assert.True(settings.ShowPlayer);
            Assert.True(chat.PlayerVisible);   // always there, even with nothing playing
            Assert.False(chat.Player!.Active);

            settings.ShowPlayer = false;
            await PresentationTests.Until(() => !chat.PlayerVisible);
            Assert.False(session.Host.Look.Settings.ShowPlayer);
            settings.ShowPlayer = true;
            await PresentationTests.Until(() => chat.PlayerVisible);

            Assert.True(settings.MotionGlow && settings.SpeedNormal && settings.MotionOn);
            settings.MotionPulse = true;
            settings.SpeedFast = true;
            await PresentationTests.Until(() => chat.InputMotion == ChatInputMotion.Pulse && chat.InputMotionTiming == ChatInputMotion.For(ChatInputMotion.Fast));
            Assert.True(chat.InputReactsToSend);
            Assert.False(chat.InputReactsToTyping);
            Assert.True(settings.MotionPulse && settings.SpeedFast);
            Assert.False(settings.MotionGlow);

            settings.MotionOff = true;
            await PresentationTests.Until(() => chat.InputMotion == ChatInputMotion.Off);
            Assert.False(settings.MotionOn);   // speed is greyed out while it is off
            Assert.False(chat.InputReactsToSend || chat.InputGlows || chat.InputLifts);
            Assert.Equal(ChatInputMotion.Off, session.Host.Look.Settings.InputMotion);
        }
    }

    [Fact]
    public async Task The_send_animation_plays_only_when_a_message_leaves_the_box()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var sent = new List<int>();
            chat.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChatViewModel.Sent)) sent.Add(chat.Sent); };

            chat.Draft = "   ";
            chat.Send.Execute(null);
            chat.Draft = "nobody hears this";   // not connected anywhere: an error, and the text stays
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Error is not null);
            Assert.Equal("nobody hears this", chat.Draft);
            Assert.Equal(0, chat.Sent);

            chat.Simulate = true;
            chat.Draft = "hello from the box";
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Sent == 1);
            Assert.Equal("", chat.Draft);
            Assert.Equal(new[] { 1 }, sent);
        }
    }

    [Fact]
    public async Task The_OBS_dock_has_the_same_player_buttons_and_animation()
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var _ = host;
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
        async Task<JsonElement> Get(string path) => JsonDocument.Parse(await http.GetStringAsync("dock/" + path)).RootElement;
        async Task<JsonElement> Post(string path, object body) =>
            JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/" + path, body)).Content.ReadAsStringAsync()).RootElement;

        var state = await Get("state");
        var look = state.GetProperty("look");
        Assert.True(look.GetProperty("showPlayer").GetBoolean());
        Assert.Equal("glow", look.GetProperty("inputMotion").GetString());
        Assert.Equal(ChatInputMotion.For("normal").SendMs, look.GetProperty("inputTiming").GetProperty("sendMs").GetInt32());
        var player = state.GetProperty("player");
        Assert.False(player.GetProperty("speaking").GetBoolean());
        Assert.False(player.GetProperty("canBack").GetBoolean());

        // Pause and resume from the dock, and the dock hears about it.
        Assert.True((await Post("player", new { action = "pause" })).GetProperty("ok").GetBoolean());
        Assert.True(host.Speech.IsPaused);
        var feed = await Get("feed?after=0");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "player" && i.GetProperty("player").GetProperty("paused").GetBoolean());
        Assert.True((await Post("player", new { action = "pause" })).GetProperty("ok").GetBoolean());
        Assert.False(host.Speech.IsPaused);
        Assert.Contains("Nothing has played", (await Post("player", new { action = "back" })).GetProperty("error").GetString());
        Assert.Contains("not a player button", (await Post("player", new { action = "explode" })).GetProperty("error").GetString());

        // The dock changes the same settings as Chat settings, and only to real values.
        Assert.True((await Post("look", new { name = "inputMotion", value = "lift" })).GetProperty("ok").GetBoolean());
        Assert.True((await Post("look", new { name = "inputMotionSpeed", value = "slow" })).GetProperty("ok").GetBoolean());
        Assert.Equal(("lift", "slow"), (host.Look.Settings.InputMotion, host.Look.Settings.InputMotionSpeed));
        Assert.Contains("off, glow, lift or pulse", (await Post("look", new { name = "inputMotion", value = "spin" })).GetProperty("error").GetString());
        Assert.Contains("slow, normal or fast", (await Post("look", new { name = "inputMotionSpeed", value = 3 })).GetProperty("error").GetString());

        // Player buttons off: the dock hides them and its calls are refused.
        Assert.True((await Post("look", new { name = "showPlayer", value = false })).GetProperty("ok").GetBoolean());
        Assert.False((await Get("state")).GetProperty("look").GetProperty("showPlayer").GetBoolean());
        Assert.Contains("turned off", (await Post("player", new { action = "pause" })).GetProperty("error").GetString());
        Assert.False(host.Speech.IsPaused);
    }
    [Fact]
    public async Task Picking_from_the_emote_panel_only_redraws_Used_lately_and_sending_closes_the_panel()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            host.Look.SetPlatformEmotes("twitch", Enumerable.Range(0, 500).Select(i => ($"Emo{i}", "https://example.test/e.png", i < 20)));
            chat.EmotePanelOpen = true;
            var groups = chat.EmoteGroups.ToList();
            Assert.DoesNotContain(groups, g => g.Title == "Used lately");
            var changes = 0;
            chat.EmoteGroups.CollectionChanged += (_, _) => changes++;

            chat.InsertEmote.Execute(host.Look.Emotes().First(e => e.Code == "Emo7"));
            Assert.Equal(1, changes);   // one row added, nothing else drawn again
            Assert.Equal("Used lately", chat.EmoteGroups[0].Title);
            Assert.Equal(groups, chat.EmoteGroups.Skip(1));
            chat.InsertEmote.Execute(host.Look.Emotes().First(e => e.Code == "Emo300"));
            Assert.Equal(new[] { "Emo300", "Emo7" }, chat.EmoteGroups[0].Emotes.Select(e => e.Code));
            Assert.Equal(groups, chat.EmoteGroups.Skip(1));
            Assert.Equal("Emo7 Emo300 ", chat.Draft);

            chat.Simulate = true;
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Sent == 1);
            Assert.False(chat.EmotePanelOpen);
        }
    }
    [Fact]
    public async Task The_chat_bar_counts_the_voice_queue_and_any_queued_message_can_be_taken_out()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var player = shell.Chat.Player!;
            host.Speech.AddEngine(new FakeVoices());
            host.Speech.Output = new FakeOutput();
            host.Speech.Pause();   // nothing plays, so everything waits
            var a = host.Speech.Speak(new Voice.SpeechAsk("first one", Who: "Mia"));
            var b = host.Speech.Speak(new Voice.SpeechAsk("second one", Who: "Bo"));
            var c = host.Speech.Speak(new Voice.SpeechAsk("third one"));
            await PresentationTests.Until(() => player.WaitingCount == 3);
            Assert.True(player.HasWaiting);
            Assert.Equal("3", player.WaitingCountText);
            Assert.Equal(new[] { a.Id, b.Id, c.Id }, player.Queued.Select(q => q.Id));   // play order
            Assert.EndsWith("Mia", player.Queued[0].Who);
            Assert.Equal("second one", player.Queued[1].Text);

            player.ToggleQueueList.Execute(null);
            Assert.True(player.QueueListOpen);
            player.RemoveQueued.Execute(player.Queued[1]);
            await PresentationTests.Until(() => player.WaitingCount == 2);
            Assert.Equal(Voice.SpeechStatus.Cleared, b.Status);
            Assert.Equal(new[] { a.Id, c.Id }, player.Queued.Select(q => q.Id));

            // The OBS dock shows the same list and can take one out too.
            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
            var state = JsonDocument.Parse(await http.GetStringAsync("dock/state")).RootElement.GetProperty("player");
            Assert.Equal(2, state.GetProperty("waiting").GetInt32());
            Assert.Equal(new[] { "first one", "third one" }, state.GetProperty("queue").EnumerateArray().Select(q => q.GetProperty("text").GetString()));
            var r = JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/player", new { action = "remove", id = c.Id })).Content.ReadAsStringAsync()).RootElement;
            Assert.True(r.GetProperty("ok").GetBoolean());
            Assert.Equal(Voice.SpeechStatus.Cleared, c.Status);
            r = JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/player", new { action = "remove", id = c.Id })).Content.ReadAsStringAsync()).RootElement;
            Assert.Contains("already played or was taken out", r.GetProperty("error").GetString());

            host.Speech.Remove(a.Id);
            await PresentationTests.Until(() => !player.HasWaiting);
            Assert.False(player.QueueListOpen);   // the list closes once nothing waits
        }
    }
    [Fact]
    public async Task Always_on_top_is_a_menu_check_and_a_setting_that_comes_back_after_a_restart()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            Assert.False(chat.AlwaysOnTop);
            var item = chat.ListMenu("composer")!.Single(m => m.Header == "Always on top");
            Assert.False(item.IsChecked);
            item.Command!.Execute(null);
            await PresentationTests.Until(() => chat.AlwaysOnTop);
            Assert.True(session.Host.Look.Settings.AlwaysOnTop);
            Assert.True(chat.ListMenu("composer")!.Single(m => m.Header == "Always on top").IsChecked);

            var again = new ChatLook(d.Paths.Services, new Activity.ActivityLog());   // as after a restart
            Assert.True(again.Settings.AlwaysOnTop);

            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            Assert.True(settings.AlwaysOnTop);
            settings.AlwaysOnTop = false;
            await PresentationTests.Until(() => !chat.AlwaysOnTop);
        }
    }
    [Fact]
    public async Task Collapsed_quick_actions_show_their_own_icon_and_color_in_the_menus()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "hype", Name = "Hype",
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "Hype train", Icon = "heart", Color = "#E0399F", Collapse = true },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Clip it", Icon = "star", Collapse = true },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Event, Name = "Thank them", Icon = "trophy", Collapse = true },
                },
                Steps = { Make.Step("log", ("message", "x")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;

            var hype = chat.ListMenu("composer")!.Single(m => m.Header == "Hype train");
            Assert.Equal("heart", hype.Image!.Id);
            Assert.Equal("#E0399F", hype.ImageColor);

            await host.Chat.IngestAsync(Make.Chat("mia", "hello"));
            await host.Bus.PublishAsync(new Events.ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 5 } });
            await PresentationTests.Until(() => chat.Messages.Any(l => l.IsEvent) && chat.Messages.Any(l => l.Message is not null));
            var onMessage = chat.MenuFor(chat.Messages.First(l => l.Message is not null))!;
            Assert.Equal("star", onMessage.Single(m => m.Header == "Clip it").Image!.Id);
            var onEvent = chat.MenuFor(chat.Messages.First(l => l.IsEvent))!;   // events had no quick actions in this menu before
            Assert.Equal("trophy", onEvent.Single(m => m.Header == "Thank them").Image!.Id);
        }
    }
    [Fact]
    public async Task A_quick_action_that_works_shows_in_Activity_not_as_a_notice_over_the_box()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "brb-quick", Name = "BRB quick",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "BRB scene" } },
                Steps = { Make.Step("log", ("message", "going brb")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.QuickActions.Any(q => q.Label == "BRB scene"));

            chat.QuickActions.Single(q => q.Label == "BRB scene").Run.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("going brb")));
            await Task.Delay(100);
            Assert.Null(chat.Notice);
            Assert.Null(chat.Error);

            var runs = host.Activity.Snapshot().Count(e => e.Message.StartsWith("Done BRB quick"));
            chat.Draft = "/brbscene";   // the same quick action as a slash command
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Draft == "" || chat.Error is not null);
            Assert.Null(chat.Error);
            await PresentationTests.Until(() => host.Activity.Snapshot().Count(e => e.Message.StartsWith("Done BRB quick")) > runs);
            await Task.Delay(100);
            Assert.Null(chat.Notice);

            // The OBS dock: no notice on success either.
            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
            var r = JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/send", new { text = "/brbscene", platforms = Array.Empty<string>() })).Content.ReadAsStringAsync()).RootElement;
            Assert.True(r.GetProperty("ok").GetBoolean());
            Assert.Equal(JsonValueKind.Null, r.GetProperty("notice").ValueKind);
        }
    }

    [Fact]
    public async Task What_you_type_while_a_slow_quick_action_runs_is_not_wiped_when_it_ends()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "slow-quick", Name = "Slow quick",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "Slow one" } },
                Steps = { Make.Step("log", ("message", "SLOW started")), Make.Step("wait", ("amount", "1"), ("unit", "seconds")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.QuickActions.Any(q => q.Label == "Slow one"));
            chat.Simulate = true;
            var sent = chat.Sent;
            chat.Draft = "/slowone";
            chat.Send.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message == "SLOW started"));
            chat.Draft = "my next message";   // typed while it still runs
            await PresentationTests.Until(() => chat.Sent > sent);
            Assert.Equal("my next message", chat.Draft);
        }
    }

    [Fact]
    public async Task A_quick_action_button_has_no_cooldown_and_clicks_again_while_its_recipe_still_runs()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "slow-quick", Name = "Slow quick",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "Slow one" } },
                Steps = { Make.Step("log", ("message", "SLOW started")), Make.Step("wait", ("amount", "1"), ("unit", "seconds")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.QuickActions.Any(q => q.Label == "Slow one"));
            chat.Simulate = true;
            var button = chat.QuickActions.Single(q => q.Label == "Slow one").Run;
            button.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message == "SLOW started"));
            // Still running (it waits a second), and the button can be clicked again.
            Assert.True(button.CanExecute(null));
            button.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Count(e => e.Message == "SLOW started") == 2);
        }
    }

    [Fact]
    public async Task With_Simulate_as_a_viewer_on_quick_actions_run_simulated_as_that_viewer()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "brb-quick", Name = "BRB quick",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "BRB scene" } },
                Steps = { Make.Step("log", ("message", "BRB by %user%")) },
            });
            host.Store.Save(new Recipe
            {
                Id = "wave-quick", Name = "Wave quick",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Wave", Collapse = true } },
                Steps = { Make.Step("log", ("message", "WAVE from %user% to %targetUser%")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.QuickActions.Any(q => q.Label == "BRB scene"));
            await host.Chat.IngestAsync(Make.Chat("mia", "real line"));
            await PresentationTests.Until(() => chat.Messages.Any(l => l.Message?.Author.Login == "mia"));
            Activity.ActivityEntry Logged(string start) => host.Activity.Snapshot().Last(e => e.Message.StartsWith(start));

            // Off: the button runs for real.
            chat.QuickActions.Single(q => q.Label == "BRB scene").Run.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.StartsWith("BRB by")));
            Assert.False(Logged("BRB by").Simulated);

            chat.Simulate = true;
            chat.SimulateAs = "Pixel";
            var before = host.Activity.Snapshot().Count(e => e.Message.StartsWith("BRB by"));
            chat.QuickActions.Single(q => q.Label == "BRB scene").Run.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Count(e => e.Message.StartsWith("BRB by")) > before);
            Assert.True(Logged("BRB by").Simulated);
            Assert.Equal("BRB by Pixel", Logged("BRB by").Message);

            // A quick action in a message's menu: simulated, by Pixel, aimed at the viewer who wrote it.
            var menu = chat.MenuFor(chat.Messages.First(l => l.Message?.Author.Login == "mia"))!;
            menu.Single(m => m.Header == "Wave").Command!.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.StartsWith("WAVE")));
            Assert.True(Logged("WAVE").Simulated);
            Assert.Equal("WAVE from Pixel to Mia", Logged("WAVE").Message);

            // The same quick action typed as /brbscene runs simulated too, and is not posted as a chat line.
            before = host.Activity.Snapshot().Count(e => e.Message.StartsWith("BRB by"));
            chat.Draft = "/brbscene";
            chat.Send.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Count(e => e.Message.StartsWith("BRB by")) > before);
            Assert.True(Logged("BRB by").Simulated);
            Assert.Null(chat.Error);
            Assert.DoesNotContain(host.Chat.Lines, l => l.Message?.Text == "/brbscene");

            // Plain text still goes in as Pixel's simulated chat line.
            chat.Draft = "hello there";
            chat.Send.Execute(null);
            await PresentationTests.Until(() => host.Chat.Lines.Any(l => l.Message?.Text == "hello there"));
            var said = host.Chat.Lines.Last(l => l.Message?.Text == "hello there").Message!;
            Assert.True(said.Simulated);
            Assert.Equal("Pixel", said.Author.DisplayName);
        }
    }

    [Fact]
    public async Task A_changed_emote_list_redraws_chat_as_one_change_not_a_line_at_a_time()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            for (var i = 0; i < 300; i++) await host.Chat.IngestAsync(Make.Chat("viewer" + (i % 7), $"line {i} Kappa"));
            await PresentationTests.Until(() => chat.Messages.Count >= 300);
            var changes = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
            chat.Messages.CollectionChanged += (_, e) => changes.Add(e.Action);
            host.Look.SetPlatformEmotes("twitch", new[] { ("Kappa", "https://example.test/kappa.png", false) });
            await PresentationTests.Until(() => changes.Count > 0);
            await Task.Delay(100);
            Assert.Equal(new[] { System.Collections.Specialized.NotifyCollectionChangedAction.Reset }, changes);   // was 1 clear and 300 adds
            Assert.True(chat.Messages.Count >= 300);
            Assert.Contains(chat.Messages.First(l => l.Message is not null).Parts, p => p.IsEmote);   // the lines took the new emote
        }
    }
}
