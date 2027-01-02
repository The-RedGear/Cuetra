using System.Text;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Chat on a browser source: /chat, the lines it gets, what it drops, and its settings.</summary>
public class ChatOverlayTests
{
    [Fact]
    public async Task Chat_lines_reach_the_browser_source_and_deleted_ones_leave_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Contains("text/html", host.Overlay.Route("GET /chat?max=5 HTTP/1.1").Type);
        var seq = host.Overlay.Send("before", null);

        var hi = Make.Chat("priya", "hello <b>there</b>");
        await host.Chat.IngestAsync(hi);
        await host.Chat.IngestAsync(Make.Chat("nightbot", "!discord is in the panels"));
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("fin") }); // off in chat by default

        var lines = host.ChatOverlay.Lines;
        Assert.Equal(3, lines.Count);
        Assert.Equal("hello <b>there</b>", string.Concat(lines[0].Parts.Select(p => p.Text))); // the page escapes it
        Assert.Equal("Ava raided with 48 viewers", lines[2].Parts[0].Text);
        Assert.Equal(("event", "raid"), (lines[2].Kind, lines[2].EventKind));
        Assert.Contains("chat.line", host.Overlay.EventsAfter(seq));

        var json = Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body);
        Assert.Contains("\"max\":12", json);
        Assert.Contains("\"fade\":30", json);
        Assert.Contains("Priya", json);

        // Hidden bots stay off the overlay too.
        var s = host.Look.Settings.Copy();
        s.HideBots = true;
        s.Overlay.Max = 6;
        s.Overlay.FadeSeconds = 0;
        host.Look.Save(s);
        Assert.Contains("chat.settings", host.Overlay.EventsAfter(seq));
        await host.Chat.IngestAsync(Make.Chat("nightbot", "another bot line"));
        Assert.Equal(3, host.ChatOverlay.Lines.Count);
        Assert.Contains("\"max\":6", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body));

        var before = host.Overlay.Send("mark", null);
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = hi.Id } });
        Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Id == hi.Id);
        Assert.Contains("chat.removed", host.Overlay.EventsAfter(before));
        Assert.Contains(hi.Id, host.Overlay.EventsAfter(before));

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-cleared" });
        Assert.Empty(host.ChatOverlay.Lines);
    }

    [Fact]
    public async Task Chat_lines_say_who_wrote_them_so_your_own_pages_can_color_by_role()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var seq = host.Overlay.Send("before", null);

        await host.Chat.IngestAsync(Make.Chat("mia", "hi", Roles.Moderator, "VIP") with { FirstTime = true });
        await host.Chat.IngestAsync(Make.Chat("bo", "hello"));
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava", Roles.Broadcaster), Data = new Dictionary<string, object?> { ["viewers"] = 3 } });

        var lines = host.ChatOverlay.Lines;
        Assert.Equal(("mia", true), (lines[0].Login, lines[0].FirstTime));
        Assert.Equal(new[] { "moderator", "vip" }, lines[0].Roles);
        Assert.Equal(("bo", false), (lines[1].Login, lines[1].FirstTime));
        Assert.Empty(lines[1].Roles);
        Assert.Equal("ava", lines[2].Login);
        Assert.Equal(new[] { "broadcaster" }, lines[2].Roles);

        // A page that uses /cuetra.js gets them in chat.line, and a page that opens later in /chat.json.
        var sent = host.Overlay.EventsAfter(seq);
        Assert.Contains("\"Login\":\"mia\"", sent);
        Assert.Contains("\"Roles\":[\"moderator\",\"vip\"]", sent);
        Assert.Contains("\"FirstTime\":true", sent);
        Assert.Contains("\"Login\":\"mia\"", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body));
    }

    [Fact]
    public async Task The_overlay_page_shows_the_address_a_preview_and_saves_its_settings()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var overlay = Assert.IsType<ChatOverlayPage>(shell.Canvases.Editors["chat"]);
            Assert.DoesNotContain(shell.Nav.SelectMany(n => n.Children), c => c.Page == overlay);   // it opens in its widget
            var page = overlay.Settings;
            Assert.Same(shell.Find("Chat settings").Page, page);   // the gear in the Chat window changes the same settings
            Assert.EndsWith("/chat", page.OverlayUrl);
            Assert.True(page.OverlayPreviewIsSample);
            Assert.Contains(page.OverlayPreview, l => l.IsEvent);

            // Each edit goes through the fake window: the page reloads after every save and ignores edits meanwhile.
            ui.Do(() => page.OverlayEvents = false);
            await PresentationTests.Until(() => ui.Read(() => !page.OverlayPreview.Any(l => l.IsEvent)));
            ui.Do(() => page.OverlayMax = 2);
            ui.Do(() => page.OverlayFade = 0);
            ui.Do(() => page.OverlaySize = 30);
            await PresentationTests.Until(() => ui.Read(() => page.OverlayPreview.Count) == 2);
            Assert.Equal("Lines stay until newer ones push them off", ui.Read(() => page.OverlayFadeText));
            var saved = session.Host.Look.Settings.Overlay;
            Assert.Equal((2, 0, 30, false), (saved.Max, saved.FadeSeconds, saved.Size, saved.Events));

            await session.Host.Chat.IngestAsync(Make.Chat("bo", "live line"));
            await PresentationTests.Until(() => !page.OverlayPreviewIsSample);
            Assert.Equal("live line", page.OverlayPreview.Last().Text);

            page.CopyOverlayUrl.Execute(null);
            Assert.Contains("Browser source", page.OverlayMessage);
        }
    }

    [Fact]
    public async Task Test_lines_and_the_way_lines_come_in_reach_the_browser_source()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var seq = host.Overlay.Send("before", null);
        host.ChatOverlay.Test(asEvent: false);
        host.ChatOverlay.Test(asEvent: true);
        var lines = host.ChatOverlay.Lines;
        Assert.Equal(2, lines.Count);
        Assert.Equal(("chat", "Cuetra"), (lines[0].Kind, lines[0].Name));
        Assert.Equal(("event", "raid"), (lines[1].Kind, lines[1].EventKind));
        Assert.Contains("chat.line", host.Overlay.EventsAfter(seq));

        Assert.Contains("\"enter\":\"slide\"", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body));
        var s = host.Look.Settings.Copy();
        s.Overlay.Enter = "POP";
        host.Look.Save(s);
        Assert.Contains("\"enter\":\"pop\"", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body));
        s.Overlay.Enter = "wobble";   // unknown: slides, as before
        Assert.Equal("slide", s.Overlay.Normalized().Enter);
        var page = Encoding.UTF8.GetString(host.Overlay.Route("GET /chat HTTP/1.1").Body);
        Assert.Contains(".enter-pop .l", page);
        Assert.Contains("'enter-' + e", page);

        // Test lines are practice: clearing practice lines takes them away.
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-cleared", Simulated = true });
        Assert.Empty(host.ChatOverlay.Lines);
    }

    [Fact]
    public async Task The_chat_overlay_page_tests_lines_picks_a_move_and_a_preview_background()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Assert.IsType<ChatOverlayPage>(shell.Canvases.Editors["chat"]);
            Assert.Equal("clear", page.Back);
            page.BackIndex = 1;
            Assert.Equal("green", page.Back);
            Assert.True(page.IsLook);
            page.TabIndex = 1;
            Assert.True(page.IsMotion);
            page.TabIndex = 2;
            Assert.True(page.IsData);
            Assert.EndsWith("/chat.json", page.Settings.OverlayDataUrl);

            page.Settings.OverlayEnterIndex = 2;
            Assert.Equal("pop", session.Host.Look.Settings.Overlay.Enter);
            Assert.Equal(2, page.Settings.OverlayEnterIndex);

            page.Settings.TestOverlayMessage.Execute(null);
            await PresentationTests.Until(() => !page.Settings.OverlayPreviewIsSample);
            Assert.Contains("test message", page.Settings.OverlayPreview.Last().Text);
        }
    }
}
