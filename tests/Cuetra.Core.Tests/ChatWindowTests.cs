using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Chat window: slash commands across platforms, quick-action buttons, and sending to chosen chats.</summary>
public class ChatWindowTests
{
    static List<(string Kind, Dictionary<string, string> Args)> Record(PlatformControl control)
    {
        var calls = new List<(string, Dictionary<string, string>)>();
        control.Execute = (kind, args, _) => { lock (calls) calls.Add((kind, new(args))); return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()); };
        return calls;
    }

    [Fact]
    public async Task Slash_title_changes_every_chosen_platform_that_is_signed_in()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = Record(host.Twitch);
        var kick = Record(host.Kick);

        var r = await host.Slash.RunAsync("/title Cozy Sunday build", new[] { "twitch", "youtube", "kick" });
        Assert.True(r.Handled);
        Assert.True(r.Ok, r.Message);
        Assert.Equal("twitch.title", Assert.Single(twitch).Kind);
        Assert.Equal("Cozy Sunday build", twitch[0].Args["title"]);
        Assert.Equal("Cozy Sunday build", Assert.Single(kick).Args["title"]);
        Assert.Contains("Not on YouTube: not signed in", r.Message);

        // Only the chosen ones.
        twitch.Clear(); kick.Clear();
        r = await host.Slash.RunAsync("/timeout @bo 120 spam links", new[] { "kick" });
        Assert.True(r.Ok, r.Message);
        Assert.Empty(twitch);
        var k = Assert.Single(kick);
        Assert.Equal("kick.timeout", k.Kind);
        Assert.Equal("bo", k.Args["user"]);
        Assert.Equal("2", k.Args["minutes"]);
        Assert.Equal("spam links", k.Args["reason"]);
    }

    [Fact]
    public async Task Slash_explains_mistakes_and_leaves_plain_lines_alone()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Record(host.Twitch);

        Assert.False((await host.Slash.RunAsync("hello chat", new[] { "twitch" })).Handled);
        Assert.False((await host.Slash.RunAsync("//shrug", new[] { "twitch" })).Handled);
        var r = await host.Slash.RunAsync("/nope", new[] { "twitch" });
        Assert.True(r.Handled); Assert.False(r.Ok); Assert.Contains("is not a command", r.Message);
        r = await host.Slash.RunAsync("/ban", new[] { "twitch" });
        Assert.Contains("Use it like this: /ban <viewer>", r.Message);
        r = await host.Slash.RunAsync("/raid ava", new[] { "youtube" });
        Assert.Contains("/raid works on Twitch", r.Message);
        r = await host.Slash.RunAsync("/title Hi", new[] { "youtube" });
        Assert.Contains("needs YouTube signed in", r.Message);
        Assert.Contains(host.Slash.Matching("/ti"), c => c.Name == "title");
        Assert.DoesNotContain(host.Slash.Matching("/ti"), c => c.Name == "ban");
    }

    [Fact]
    public async Task Quick_actions_are_buttons_that_run_with_the_clicked_viewer_and_message()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe
        {
            Id = "so", Name = "Shoutout recipe",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Shout" }, new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Global, Name = "BRB scene" } },
            Steps = { Make.Step("log", ("message", "QA %quickAction% %targetUser% %targetUserName% [%message%] %msgId%")) },
        });
        // A turned-off recipe keeps its button (clicking runs it, like Run now); a turned-off trigger hides it.
        host.Store.Save(new Recipe { Id = "off", Name = "Off", Enabled = false, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message } }, Steps = { Make.Step("log", ("message", "x")) } });
        host.Store.Save(new Recipe { Id = "hid", Name = "Hidden", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Enabled = false } }, Steps = { Make.Step("log", ("message", "x")) } });
        host.ReloadRecipes();

        var buttons = QuickActions.For(host.Runtime, QuickActions.Message);
        Assert.Equal(new[] { "Shout", "Off" }, buttons.Select(x => x.Label));
        var b = buttons[0];

        var msg = Make.Chat("cy_plays", "so ava please");
        var r = await QuickActions.RunAsync(host.Runtime, b, msg);
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains($"QA Shout Cy_plays cy_plays [so ava please] {msg.Id}", log);

        // A chat-bar quick action is a slash command by its name too.
        Assert.Contains(host.Slash.List(), c => c.Name == "brbscene" && c.IsRecipe);
        var s = await host.Slash.RunAsync("/brbscene", Array.Empty<string>());
        Assert.True(s.Ok, s.Message);
        Assert.Contains("Ran BRB scene", s.Message);
    }

    [Fact]
    public async Task Send_to_goes_to_each_chosen_chat_and_says_which_are_not_connected()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var tw = new FakeConnection("twitch");
        var kk = new FakeConnection("kick");
        host.Chat.Register(tw);
        host.Chat.Register(kk);

        var results = await host.Chat.SendToAsync(new[] { "twitch", "kick", "youtube" }, "hi all", asBot: false);
        Assert.Equal(3, results.Count);
        Assert.True(results[0].Result.Ok);
        Assert.True(results[1].Result.Ok);
        Assert.False(results[2].Result.Ok);
        Assert.Contains("youtube is not connected", results[2].Result.Error);
        Assert.Equal("hi all", Assert.Single(tw.Sent).Text);
        Assert.False(tw.LastOptions!.AsBot);
        Assert.Single(kk.Sent);
    }
}

/// <summary>The Chat window's view model: events in the feed, highlights, badges and the Send to chips.</summary>
public class ChatWindowViewTests
{
    [Fact]
    public async Task Events_show_in_chat_with_their_actions_and_first_chats_are_marked()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.message", Actor = Make.Viewer("bo"), Text = "not a card" });
            await host.Chat.IngestAsync(Make.Chat("priya", "hi first time") with { FirstTime = true, Badges = new[] { new ChatBadge("subscriber", "12", "Subscriber, 14 months") } });
            await PresentationTests.Until(() => shell.Chat.Messages.Count >= 2);
            var raid = shell.Chat.Messages.Single(m => m.IsEvent);
            Assert.Equal("Ava raided with 48 viewers", raid.Text);
            Assert.Equal("raid", raid.EventKind);
            Assert.Contains(raid.Actions, a => a.Label == "Shout out Ava");
            var first = shell.Chat.Messages.Single(m => !m.IsEvent);
            Assert.Equal("first", first.Highlight);
            Assert.Equal("Subscriber, 14 months", Assert.Single(first.Badges).Title);
            Assert.Empty(first.Actions);   // hover keeps room for quick actions; reply and moderation are in the menu
            var menu = shell.Chat.MenuFor(first)!.Select(e => e.Header).Where(h => h.Length > 0).ToList();
            Assert.Equal(new[] { "Reply", "Delete message", "Pin message", "Time out", "Ban", "Twitch" }, menu.Take(6));
            var pin = shell.Chat.MenuFor(first)!.Single(e => e.Header == "Pin message");
            Assert.Equal(new[] { "For 1 minute", "For 5 minutes", "For 30 minutes", "Until the stream ends" }, pin.Children!.Select(e => e.Header));
        }
    }

    [Fact]
    public async Task Your_own_message_menu_has_no_double_line_and_offers_delete_but_not_time_out()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe { Id = "say", Name = "Say", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = Core.Chat.QuickActions.Message, Name = "Read Message", Collapse = true } } });
            host.ReloadRecipes();
            await host.Chat.IngestAsync(Make.Chat("theredgear", "test") with { IsSelf = true });
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 1);
            var menu = shell.Chat.MenuFor(shell.Chat.Messages[0])!;
            for (var i = 1; i < menu.Count; i++) Assert.False(menu[i].IsSeparator && menu[i - 1].IsSeparator, "two lines in a row at " + i);
            var headers = menu.Select(e => e.Header).ToList();
            Assert.Contains("Delete message", headers);
            Assert.Contains("Pin message", headers);   // you can pin your own too
            Assert.DoesNotContain("Time out", headers);
            Assert.DoesNotContain("Reply", headers);
        }
    }
}
