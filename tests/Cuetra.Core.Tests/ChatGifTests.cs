using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>
/// Twitch chat GIFs: the IRC gifs tag (start-end|gifID|gifURL, as dev.twitch.tv documents it) read from a fake
/// Twitch over a real socket, then shown in the Chat window, the OBS dock and the chat overlay, kept in chat
/// history, and given to recipes as %hasGif%, %gifUrl% and %gifTitle% with a trigger filter.
/// </summary>
public class ChatGifTests
{
    const string Url = "https://media4.giphy.com/media/joSNxeswxuc74Juo8X/giphy.gif?cid=790b7611&ep=v1_gifs&rid=giphy.gif&ct=g";
    const string Words = "[Y A Y Yes GIF by Djemilah Birnie]";
    // The documented shape: the GIF's words are the message, and the tag says where they are.
    static readonly string GifLine =
        $"@badges=subscriber/12;color=#9146FF;display-name=Ava;gifs=0-33|joSNxeswxuc74Juo8X|{Url};id=401abf17-7e99-45d6-9bdf-43934e839327;room-id=12826;tmi-sent-ts=1783632907018;user-id=141981764 :ava!ava@ava.tmi.twitch.tv PRIVMSG #theredgear :{Words}";

    [Fact]
    public void The_gifs_tag_is_read_with_its_position_id_address_and_name()
    {
        var gifs = ChatGifs.ParseTwitch($"0-33|joSNxeswxuc74Juo8X|{Url}", Words);
        var g = Assert.Single(gifs);
        Assert.Equal((0, 34), (g.Start, g.Length));
        Assert.Equal("joSNxeswxuc74Juo8X", g.Id);
        Assert.Equal(Url, g.Url);   // used as given, never changed
        Assert.Equal("Y A Y Yes GIF by Djemilah Birnie", g.Title);

        // Two GIFs with words between, and an emoji before them: Twitch counts characters, not UTF-16 units.
        var text = "\U0001F600 [A GIF] and [B GIF]";
        var two = ChatGifs.ParseTwitch("2-8|a1|https://x.test/a.gif,14-20|b2|https://x.test/b.gif?x=1,2", text);
        Assert.Equal(new[] { "A GIF", "B GIF" }, two.Select(x => x.Title));
        Assert.Equal("https://x.test/b.gif?x=1,2", two[1].Url);   // a comma inside an address does not split it

        // Nothing usable: past the end, no https address, or nonsense.
        Assert.Empty(ChatGifs.ParseTwitch("0-99|a|https://x.test/a.gif", "short"));
        Assert.Empty(ChatGifs.ParseTwitch("0-4|a|http://x.test/a.gif", "short"));
        Assert.Empty(ChatGifs.ParseTwitch("junk", "short"));
        Assert.Empty(ChatGifs.ParseTwitch("", "short"));
    }

    [Fact]
    public async Task A_gif_from_Twitch_reaches_recipes_the_dock_the_overlay_and_chat_history()
    {
        await using var server = await TwitchConnectionTests.FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var conn = new TwitchChatConnection(host.Activity, server.Uri);
        host.Chat.Register(conn);
        conn.MessageReceived += m => host.Chat.IngestAsync(m);

        host.Store.Save(new Recipe
        {
            Id = "gif", Name = "GIF thanks",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage, Gif = "with" } },
            Steps = { Make.Step("chat.send", ("text", "GIF from %user%: %gifTitle% | %gifUrl% | %hasGif% | %gifCount% | %gifId%")) },
        });
        host.Store.Save(new Recipe
        {
            Id = "plain", Name = "No GIF",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage, Gif = "without" } },
            Steps = { Make.Step("chat.send", ("text", "plain from %user% gif=%hasGif%")) },
        });
        host.ReloadRecipes();

        await conn.StartAsync("TheRedGear", new TwitchAccount { Login = "cuetrabot", UserId = "500", AccessToken = "tok" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();
        await server.SendAsync(":tmi.twitch.tv 001 cuetrabot :Welcome\r\n@room-id=12826 :tmi.twitch.tv ROOMSTATE #theredgear");
        await TwitchConnectionTests.WaitUntil(() => conn.Status.State == ConnectionState.Connected);

        await server.SendAsync(GifLine);
        var said = await LineStarting(server, "PRIVMSG #theredgear :GIF from ");
        Assert.Equal($"PRIVMSG #theredgear :GIF from Ava: Y A Y Yes GIF by Djemilah Birnie | {Url} | True | 1 | joSNxeswxuc74Juo8X", said, ignoreCase: true);

        // The message itself carries the GIF.
        await TwitchConnectionTests.WaitUntil(() => host.Chat.History.Any(m => m.Gifs is { Count: 1 }));
        var msg = host.Chat.History.Single(m => m.Gifs is { Count: 1 });
        Assert.Equal(Url, msg.Gifs![0].Url);

        // A message without one runs the other recipe, and not the GIF one.
        await server.SendAsync("@display-name=Bo;id=m-2;user-id=78 :bo!bo@bo.tmi.twitch.tv PRIVMSG #theredgear :just words");
        Assert.Equal("PRIVMSG #theredgear :plain from Bo gif=False", await LineStarting(server, "PRIVMSG #theredgear :plain from "), ignoreCase: true);
        Assert.DoesNotContain(host.Runtime.History.Recent(), r => r.RecipeName == "GIF thanks" && r.EventId == "m-2");

        // The chat overlay: a GIF part with its picture, played by default.
        var line = host.ChatOverlay.Lines.Single(l => l.Id == msg.Id);
        var part = Assert.Single(line.Parts);
        Assert.Equal(("play", Url, "Y A Y Yes GIF by Djemilah Birnie"), (part.Gif, part.Emote, part.Text));
        Assert.Contains("\"Gif\":\"play\"", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat.json HTTP/1.1").Body));
        Assert.Contains(".g img", Encoding.UTF8.GetString(host.Overlay.Route("GET /chat HTTP/1.1").Body));

        // The OBS dock, through the real overlay server the way the dock page asks.
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
        var state = JsonDocument.Parse(await http.GetStringAsync("dock/state")).RootElement;
        var dockLine = state.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("id").GetString() == msg.Id);
        var dockPart = Assert.Single(dockLine.GetProperty("parts").EnumerateArray().ToList());
        Assert.Equal("play", dockPart.GetProperty("gif").GetString());
        Assert.Equal(Url, dockPart.GetProperty("img").GetString());
        Assert.Contains("function gif(p)", await http.GetStringAsync("dock?key=" + host.Dock.Key));

        // Still: the first frame only, everywhere.
        var s = host.Look.Settings.Copy();
        s.Gifs = ChatGifs.Still;
        host.Look.Save(s);
        Assert.Equal("still", ChatLook.GifShow(Assert.Single(host.Look.Parts(msg))));
        await server.SendAsync(GifLine.Replace("id=401abf17-7e99-45d6-9bdf-43934e839327", "id=gif-2"));
        await TwitchConnectionTests.WaitUntil(() => host.ChatOverlay.Lines.Any(l => l.Id == "gif-2"));
        Assert.Equal("still", Assert.Single(host.ChatOverlay.Lines.Single(l => l.Id == "gif-2").Parts).Gif);
    }

    [Fact]
    public async Task Chat_history_keeps_the_gif()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var settings = Path.Combine(d.Paths.Services, "chat-history.json");
        var sent = Make.Chat("ava", Words) with { Gifs = ChatGifs.ParseTwitch($"0-33|joSNxeswxuc74Juo8X|{Url}", Words) };
        await using (var store = new ChatHistoryStore(d.Paths.Chat, settings, log))
        {
            var hub = new ChatHub(new EventBus(log), log, capacity: 5, store: store);
            await hub.IngestAsync(sent);
        }
        await using var again = new ChatHistoryStore(d.Paths.Chat, settings, log);
        var back = new ChatHub(new EventBus(log), log, capacity: 5, store: again).History.Single();
        var g = Assert.Single(back.Gifs!);
        Assert.Equal((0, 34, "joSNxeswxuc74Juo8X", Url, "Y A Y Yes GIF by Djemilah Birnie"), (g.Start, g.Length, g.Id, g.Url, g.Title));
    }

    [Fact]
    public async Task The_chat_window_shows_the_gif_and_follows_the_GIFs_setting()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            var m = Make.Chat("ava", "look " + Words + " lol") with { Gifs = ChatGifs.ParseTwitch($"5-38|joSNxeswxuc74Juo8X|{Url}", "look " + Words + " lol") };
            await host.Chat.IngestAsync(m);
            await PresentationTests.Until(() => chat.Messages.Any(l => l.Message?.Id == m.Id));
            ChatLine Line() => chat.Messages.Single(l => l.Message?.Id == m.Id);

            Assert.Equal(new[] { "look ", "Y A Y Yes GIF by Djemilah Birnie", " lol" }, Line().Parts.Select(p => p.Text));
            var gif = Line().Parts[1];
            Assert.True(gif.IsGif);
            Assert.False(gif.Still);
            Assert.Equal(Url, gif.ImageUrl);

            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            Assert.True(settings.GifAnimated);
            settings.GifStill = true;
            await PresentationTests.Until(() => Line().Parts.Any(p => p.IsGif && p.Still));
            Assert.Equal(ChatGifs.Still, host.Look.Settings.Gifs);

            settings.GifName = true;
            await PresentationTests.Until(() => !Line().Parts.Any(p => p.IsGif));
            Assert.Equal("look GIF: Y A Y Yes GIF by Djemilah Birnie lol", string.Concat(Line().Parts.Select(p => p.Text)));
        }
    }

    [Fact]
    public void Chat_triggers_list_the_gif_variables_and_the_filter_reads_well()
    {
        var info = Catalog.Triggers.Single(t => t.Id == "chat.message");
        foreach (var name in new[] { "hasGif", "gifUrl", "gifTitle", "gifId", "gifCount", "gifUrls" }) Assert.Contains(name, info.AllVariables);
        Assert.Contains("hasGif", Catalog.Triggers.Single(t => t.Id == "chat.first").AllVariables);
        Assert.Contains("with a GIF", RecipesViewModel.Describe(new Trigger { Kind = TriggerKind.Event, Type = "chat.message", Gif = "with" }).Criteria);
        Assert.False((bool)ChatGifs.Variables(null)["hasGif"]!);
        Assert.Equal("", ChatGifs.Variables(null)["gifUrl"]);
    }

    [Fact]
    public void Simulating_a_trigger_that_wants_a_gif_sends_a_sample_gif()
    {
        var with = Simulation.EventFor(new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage, Gif = "with" });
        Assert.Equal(true, with.Data["hasGif"]);
        Assert.Equal(Simulation.SampleGifUrl, with.Data["gifUrl"]);
        var plain = Simulation.EventFor(new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage });
        Assert.Equal(false, plain.Data["hasGif"]);
    }

    static async Task<string> LineStarting(TwitchConnectionTests.FakeTwitchServer server, string start)
    {
        for (var i = 0; i < 20; i++)
        {
            var line = await server.NextLineAsync();
            if (line.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return line;
        }
        throw new Xunit.Sdk.XunitException("Cuetra never sent a line starting with " + start);
    }
}
