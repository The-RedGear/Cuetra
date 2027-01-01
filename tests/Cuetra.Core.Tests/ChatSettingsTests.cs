using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Presentation;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>Chat settings: highlight rules, the file, Twitch's highlight tags, and the Chat window following them.</summary>
public class ChatSettingsTests
{
    static ChatLookSettings Only(params string[] kinds)
    {
        var s = new ChatLookSettings();
        foreach (var h in s.Highlights) h.On = kinds.Contains(h.Kind);
        return s;
    }

    [Fact]
    public void The_first_highlight_that_is_on_and_matches_wins()
    {
        var s = new ChatLookSettings();
        var sub = Make.Chat("bo", "hi first time", Roles.Subscriber) with { FirstTime = true };
        Assert.Equal(ChatHighlights.First, ChatHighlights.Match(s, sub, new[] { "theredgear" })!.Kind);
        s.Highlights.First(h => h.Kind == ChatHighlights.First).On = false;
        Assert.Null(ChatHighlights.Match(s, sub, new[] { "theredgear" }));   // subscribers are off by default
        s.Highlights.First(h => h.Kind == ChatHighlights.Subscriber).On = true;
        Assert.Equal(ChatHighlights.Subscriber, ChatHighlights.Match(s, sub, new[] { "theredgear" })!.Kind);
        Assert.Null(ChatHighlights.Match(s, sub with { IsSelf = true }, new[] { "theredgear" }));
    }

    [Fact]
    public void Mentions_and_replies_need_your_name_on_its_own()
    {
        var s = Only(ChatHighlights.Mention, ChatHighlights.Reply);
        string[] me = { "#TheRedGear", "redbot" };
        Assert.NotNull(ChatHighlights.Match(s, Make.Chat("bo", "@theredgear nice"), me));
        Assert.NotNull(ChatHighlights.Match(s, Make.Chat("bo", "go Redbot!"), me));
        Assert.Null(ChatHighlights.Match(s, Make.Chat("bo", "theredgearfan here"), me));
        Assert.Equal(ChatHighlights.Reply, ChatHighlights.Match(s, Make.Chat("bo", "yes") with { ReplyTo = "TheRedGear" }, me)!.Kind);
        Assert.Null(ChatHighlights.Match(s, Make.Chat("bo", "yes") with { ReplyTo = "someone" }, me));
    }

    [Fact]
    public void Keywords_match_whole_words_and_fill_in_variables()
    {
        var s = Only(ChatHighlights.Keyword);
        s.Keywords = new() { "giveaway", "%game%" };
        Assert.NotNull(ChatHighlights.Match(s, Make.Chat("bo", "a GIVEAWAY?"), Array.Empty<string>()));
        Assert.Null(ChatHighlights.Match(s, Make.Chat("bo", "giveaways"), Array.Empty<string>()));
        // %game% is not set: skipped, never matched as the literal text.
        Assert.Null(ChatHighlights.Match(s, Make.Chat("bo", "love %game%"), Array.Empty<string>(), _ => null));
        Assert.NotNull(ChatHighlights.Match(s, Make.Chat("bo", "is this Celeste"), Array.Empty<string>(), n => n == "game" ? "celeste" : null));
    }

    [Fact]
    public void Bits_rewards_returning_and_roles_each_highlight()
    {
        var s = Only(ChatHighlights.Bits, ChatHighlights.Reward, ChatHighlights.Returning, ChatHighlights.Moderator, ChatHighlights.Vip);
        string Kind(ChatMessage m) => ChatHighlights.Match(s, m, Array.Empty<string>())?.Kind ?? "";
        Assert.Equal(ChatHighlights.Bits, Kind(Make.Chat("bo", "cheer100") with { Bits = 100 }));
        Assert.Equal("CHEER 100", ChatHighlights.Label(ChatHighlights.Bits, Make.Chat("bo", "x") with { Bits = 100 }));
        Assert.Equal(ChatHighlights.Reward, Kind(Make.Chat("bo", "play x") with { RewardId = "r1" }));
        Assert.Equal(ChatHighlights.Returning, Kind(Make.Chat("bo", "back") with { Returning = true }));
        Assert.Equal(ChatHighlights.Moderator, Kind(Make.Chat("cy", "hey", Roles.Moderator)));
        Assert.Equal(ChatHighlights.Vip, Kind(Make.Chat("cy", "hey", Roles.Vip)));
        Assert.Equal("", Kind(Make.Chat("dex", "hey")));
        Assert.Null(ChatHighlights.Label(ChatHighlights.Moderator));   // the badge already says it
    }

    [Fact]
    public void Bots_and_commands_are_recognised()
    {
        var s = new ChatLookSettings();
        Assert.True(ChatHighlights.IsBot(s, Make.Chat("streamelements", "hi")));
        Assert.True(ChatHighlights.IsBot(s, Make.Chat("nightbot", "hi")));
        Assert.False(ChatHighlights.IsBot(s, Make.Chat("bo", "hi")));
        Assert.True(ChatHighlights.IsCommand(Make.Chat("bo", " !hello")));
        Assert.False(ChatHighlights.IsCommand(Make.Chat("bo", "hello!")));
    }

    [Fact]
    public void A_hand_edited_file_is_repaired_and_saved_settings_come_back()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Services);
        File.WriteAllText(Path.Combine(d.Paths.Services, "chat-look.json"),
            """{ "Highlights": [ { "Kind": "vip", "On": true, "Color": "pink" }, { "Kind": "made-up", "On": true } ], "TextSize": 90, "Spacing": "huge", "Keywords": [" hype ", "HYPE", ""] }""");
        var look = new ChatLook(d.Paths.Services, new ActivityLog());
        var s = look.Settings;
        Assert.Equal(ChatHighlights.Defaults().Select(h => h.Kind), s.Highlights.Select(h => h.Kind));
        var vip = s.Highlights.Single(h => h.Kind == ChatHighlights.Vip);
        Assert.True(vip.On);
        Assert.Equal("#D3138E", vip.Color);   // "pink" is not a color Cuetra can draw: the usual one
        Assert.Equal(22, s.TextSize);
        Assert.Equal("comfortable", s.Spacing);
        Assert.Equal(new[] { "hype" }, s.Keywords);

        s.TimeStamps = "12h";
        s.HideCommands = true;
        look.Save(s);
        var again = new ChatLook(d.Paths.Services, new ActivityLog()).Settings;
        Assert.Equal("12h", again.TimeStamps);
        Assert.True(again.HideCommands);
    }

    [Fact]
    public async Task Reload_emotes_says_when_twitch_has_not_joined()
    {
        using var d = new TempUserData();
        var look = new ChatLook(d.Paths.Services, new ActivityLog());
        Assert.False(await look.ReloadExtensionsAsync());
    }

    [Fact]
    public void Twitch_sends_returning_bits_reward_and_reply_tags()
    {
        var line = "@display-name=Bo;id=m9;user-id=7;returning-chatter=1;bits=50;custom-reward-id=abc;reply-parent-user-login=theredgear :bo!bo@bo.tmi.twitch.tv PRIVMSG #theredgear :cheer50 hi";
        var m = new TwitchChatConnection(new ActivityLog()).ToChatMessage(IrcMessage.Parse(line)!);
        Assert.True(m.Returning);
        Assert.Equal(50, m.Bits);
        Assert.Equal("abc", m.RewardId);
        Assert.Equal("theredgear", m.ReplyTo);
        var plain = new TwitchChatConnection(new ActivityLog()).ToChatMessage(IrcMessage.Parse("@display-name=Bo;user-id=7 :bo!bo@bo.tmi.twitch.tv PRIVMSG #c :hi")!);
        Assert.False(plain.Returning);
        Assert.Equal(0, plain.Bits);
        Assert.Null(plain.RewardId);
        Assert.Null(plain.ReplyTo);
    }

    [Fact]
    public async Task The_chat_window_hides_fades_and_crosses_out_as_settings_say()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("bo", "hello") with { Id = "m1" });
            await host.Chat.IngestAsync(Make.Chat("bo", "!points") with { Id = "m2" });
            await host.Chat.IngestAsync(Make.Chat("nightbot", "Follow us!") with { Id = "m3" });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("ava") });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 3 } });
            await PresentationTests.Until(() => chat.Messages.Count == 4);   // follows are off by default
            Assert.DoesNotContain(chat.Messages, l => l.EventKind == "follow");
            Assert.True(chat.Messages.Single(l => l.Author == "Nightbot").IsDimmed);

            var s = host.Look.Settings;
            s.HideCommands = true;
            s.HideBots = true;
            s.FollowEvents = true;
            s.RaidEvents = false;
            s.TimeStamps = "off";
            s.TextSize = 18;
            host.Look.Save(s);
            await PresentationTests.Until(() => chat.Messages.Count == 2);
            Assert.Equal(new[] { "hello", "Ava followed" }, chat.Messages.Select(l => l.Text));
            Assert.Equal("", chat.Messages[0].Time);
            Assert.Equal(0, chat.Look.TimeWidth);
            Assert.Equal(18, chat.Look.TextSize);

            // A moderator deletes a message: crossed out by default, gone when Removed is picked.
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = "m1" } });
            await PresentationTests.Until(() => chat.Messages[0].IsDeleted);
            s = host.Look.Settings;
            s.RemoveDeleted = true;
            host.Look.Save(s);
            await PresentationTests.Until(() => chat.Messages.Count == 1);

            // A timeout crosses out everything that viewer said.
            await host.Chat.IngestAsync(Make.Chat("dex", "spam 1"));
            await host.Chat.IngestAsync(Make.Chat("dex", "spam 2"));
            await PresentationTests.Until(() => chat.Messages.Count == 3);
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.user-timed-out", Actor = Make.Viewer("dex") });
            await PresentationTests.Until(() => chat.Messages.Count == 1);
        }
    }

    [Fact]
    public async Task Deleted_and_cleared_messages_can_be_crossed_out_dimmed_or_hidden_on_their_own()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("bo", "hello") with { Id = "m1" });
            await host.Chat.IngestAsync(Make.Chat("cy", "hi") with { Id = "m2" });
            await PresentationTests.Until(() => chat.Messages.Count == 2);
            var page = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            page.DimCleared = true;
            Assert.True(page.StrikeDeleted && page.DimCleared && !page.StrikeCleared);

            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = "m1" } });
            await PresentationTests.Until(() => chat.Messages[0].IsDeleted);
            Assert.True(chat.Messages[0].IsCrossedOut);
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-cleared" });
            await PresentationTests.Until(() => chat.Messages[1].IsDeleted);
            Assert.Equal(("dim", false), (chat.Messages[1].GoneLook, chat.Messages[1].IsCrossedOut));
            Assert.True(chat.Messages[1].IsCleared && !chat.Messages[0].IsCleared);   // the one deleted first stays deleted
            Assert.True(host.Chat.Lines.Last().Cleared);

            // Hidden for a clear takes only the cleared one away; deleted ones keep their own look.
            page.RemoveCleared = true;
            await PresentationTests.Until(() => chat.Messages.Count == 1);
            Assert.Equal("hello", chat.Messages[0].Text);
            page.DimDeleted = true;
            await PresentationTests.Until(() => chat.Messages[0].GoneLook == "dim");
        }
    }

    [Fact]
    public void Chat_settings_saved_before_the_looks_keep_removing_deleted_messages()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<ChatLookSettings>("{\"RemoveDeleted\":true}")!;
        Assert.Equal(("hide", "cross"), (old.DeletedLook, old.ClearedLook));
        var now = System.Text.Json.JsonSerializer.Deserialize<ChatLookSettings>(System.Text.Json.JsonSerializer.Serialize(new ChatLookSettings { DeletedLook = "dim" }))!;
        Assert.Equal("dim", now.GoneLook(false));
        Assert.Equal("cross", new ChatLookSettings { ClearedLook = "odd" }.GoneLook(true));
    }

    [Fact]
    public async Task The_OBS_dock_card_copies_the_real_link_never_shows_the_key_and_New_link_asks_first()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var ui = new PresentationTests.FakeShell();
            var page = new ChatSettingsViewModel(session, ui, shell.Chat);
            var key = host.Dock.Key;
            Assert.DoesNotContain(key, page.DockUrl);       // shown on screen with the key hidden
            page.CopyDockUrl.Execute(null);
            Assert.Equal(host.Dock.Url, ui.Clipboard);      // Copy gives the real link
            Assert.Contains("Custom Browser Docks", page.DockMessage);
            Assert.Equal("Not open in OBS", page.DockStatus);

            page.DockModeration = false;
            Assert.False(host.Look.Settings.DockModeration);

            page.NewDockLink.Execute(null);                 // cancelled: nothing changes
            Assert.Equal(key, host.Dock.Key);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.NewDockLink.Execute(null);
            Assert.NotEqual(key, host.Dock.Key);
            Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(key) || e.Message.Contains(host.Dock.Key));

            // The OBS connection page has the short card, with the same link.
            var obs = session.Obs.DockCard;
            obs.AttachUi(ui);
            obs.Copy.Execute(null);
            Assert.Equal(host.Dock.Url, ui.Clipboard);
            Assert.Null(session.Streamlabs.DockCard);
        }
    }

    [Fact]
    public async Task The_settings_page_saves_each_change_and_colors_the_chat()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = new ChatSettingsViewModel(session, new PresentationTests.FakeShell(), shell.Chat);
            Assert.Equal(10, page.Highlights.Count);
            Assert.Equal(4, page.PreviewLines.Count);
            Assert.Equal(ChatHighlights.First, page.PreviewLines[1].Highlight);
            Assert.Equal(ChatHighlights.Mention, page.PreviewLines[2].Highlight);   // "you" stands in, signed out
            Assert.True(page.PreviewLines[3].IsDimmed);

            var first = page.Highlights.Single(h => h.Kind == ChatHighlights.First);
            var blue = first.ListMenu("color")!.First(e => e.Header == "Blue");
            blue.Command!.Execute(null);
            Assert.Equal("#3BA7FF", host.Look.Settings.Highlights.Single(h => h.Kind == ChatHighlights.First).Color);

            await host.Chat.IngestAsync(Make.Chat("priya", "hi") with { FirstTime = true });
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 1);
            Assert.Equal("#3BA7FF", shell.Chat.Messages[0].HighlightColor);
            Assert.Equal("FIRST CHAT", shell.Chat.Messages[0].HighlightLabel);

            first.On = false;
            await PresentationTests.Until(() => shell.Chat.Messages[0].Highlight == "");

            page.NewKeyword = "giveaway";
            page.AddKeyword.Execute(null);
            Assert.Equal(new[] { "giveaway" }, host.Look.Settings.Keywords);
            Assert.Equal("", page.NewKeyword);
            page.NewKeyword = "GIVEAWAY";
            page.AddKeyword.Execute(null);
            Assert.Contains("already on the list", page.Message);
            page.Keywords.Single().Remove.Execute(null);
            Assert.Empty(host.Look.Settings.Keywords);

            page.Time12 = true;
            page.EnterAll = true;
            page.SendAsBot = false;
            var saved = host.Look.Settings;
            Assert.Equal("12h", saved.TimeStamps);
            Assert.True(saved.EnterSendsToAll);
            await PresentationTests.Until(() => !shell.Chat.AsBot);
            Assert.Equal(60, shell.Chat.Look.TimeWidth);

            await page.ReloadEmotes.ExecuteAsync();
            Assert.Contains("Connect Twitch chat", page.Message);
        }
    }

    [Fact]
    public async Task Reward_and_membership_events_get_their_own_cards()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var s = host.Look.Settings;
            s.RewardEvents = true;
            host.Look.Save(s);
            await host.Bus.PublishAsync(new ShowEvent
            {
                Source = "cuetra", Type = Core.Rewards.RewardService.RedeemedType, Actor = Make.Viewer("bo"),
                Data = new Dictionary<string, object?> { ["rewardName"] = "Hydrate", ["rewardInput"] = "drink up", ["platform"] = "twitch" },
            });
            await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "general.new-sponsor", Actor = Make.Viewer("priya") });
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 2);
            var reward = shell.Chat.Messages.Single(l => l.EventKind == "reward");
            Assert.Equal("Bo redeemed Hydrate", reward.Text);
            Assert.Equal("drink up", reward.Detail);
            Assert.Equal("twitch", reward.Platform);
            Assert.Contains(shell.Chat.Messages, l => l.EventKind == "membership");
        }
    }
}
