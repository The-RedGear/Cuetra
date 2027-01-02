using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Credits: recorded from every platform's events, cleared when the stream goes live, read by steps and the /credits page.</summary>
public class CreditsTests
{
    static ShowEvent Ev(string source, string type, Actor? who, params (string, object?)[] data) => new()
    {
        Source = source, Type = type, Actor = who,
        Data = data.ToDictionary(d => d.Item1, d => d.Item2, StringComparer.OrdinalIgnoreCase),
    };

    static Actor On(string platform, string login, params string[] roles) => Make.Viewer(login, roles) with { Platform = platform };

    static async Task Feed(ShowHost host)
    {
        await host.Bus.PublishAsync(Ev("twitch", "channel.follow", Make.Viewer("ava")));
        await host.Bus.PublishAsync(Ev("twitch", "channel.follow", Make.Viewer("ava")));   // twice: listed once
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.Subscription, Make.Viewer("bo")));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.GiftSubscription, Make.Viewer("cy")));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.GiftSubscription, Make.Viewer("cy")));
        await host.Bus.PublishAsync(Ev("youtube", "membership.gift", On("youtube", "priya"), ("count", 5)));
        await host.Bus.PublishAsync(Ev("twitch", "chat.cheer", Make.Viewer("dex"), ("bits", 100)));
        await host.Bus.PublishAsync(Ev("twitch", "chat.cheer", Make.Viewer("mia"), ("bits", 500)));
        await host.Bus.PublishAsync(Ev("twitch", "chat.cheer", Make.Viewer("dex"), ("bits", 50)));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.Raid, Make.Viewer("sam"), ("viewers", 48)));
        await host.Bus.PublishAsync(Ev("youtube", "chat.super-chat", On("youtube", "lee"), ("amount", "$5.00")));
        await host.Bus.PublishAsync(Ev("youtube", "general.new-sponsor", On("youtube", "kim")));
        // One Twitch redemption that Cuetra's reward service also reports: counted once.
        await host.Bus.PublishAsync(Ev("twitch", "channel-reward.reward-redemption", Make.Viewer("bo"), ("redemptionId", "r1")));
        await host.Bus.PublishAsync(Ev("cuetra", Core.Rewards.RewardService.RedeemedType, Make.Viewer("bo"), ("redemptionId", "c9"), ("twitchRedemptionId", "r1")));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.ChatMessage, Make.Viewer("zed")));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.ChatMessage, Make.Viewer("cy_plays", Roles.Moderator)));
        await host.Bus.PublishAsync(Ev("kick", EventTypes.ChatMessage, On("kick", "vee", Roles.Vip)));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.ChatMessage, Make.Viewer("theredgear", Roles.Broadcaster)));
        await host.Bus.PublishAsync(Ev("twitch", EventTypes.ChatMessage, Make.Viewer("tester")) with { Simulated = true });
    }

    [Fact]
    public async Task A_closed_show_writes_no_more_credits_files()
    {
        // The text files are written a moment after start. A show closed right then (or copied to its new
        // place beside Cuetra.exe) used to get them written into its folder after it had closed.
        using var d = new TempUserData();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        var dir = host.CreditsOutputs.TextFolder;
        using var stop = new CancellationTokenSource();
        var writing = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested) host.CreditsOutputs.WriteTexts();
        });
        await PresentationTests.Until(() => File.Exists(Path.Combine(dir, "credits.txt")));
        await host.DisposeAsync();
        string Stamp() => string.Join("|", Directory.GetFiles(dir).Order().Select(f => f + File.GetLastWriteTimeUtc(f).Ticks));
        var closed = Stamp();
        await Task.Delay(300);
        Assert.Equal(closed, Stamp());
        stop.Cancel();
        await writing;
    }

    [Fact]
    public async Task Every_platform_fills_its_section_and_a_restart_keeps_them()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            await Feed(host);
            var s = host.Credits.Sections().ToDictionary(x => x.Key);
            Assert.Equal(new[] { "subs", "gifts", "cheers", "tips", "members", "raids", "follows", "rewards", "moderators", "vips", "chatters" }, host.Credits.Sections().Select(x => x.Key));
            Assert.Equal(new[] { "Ava" }, s["follows"].Entries.Select(e => e.Name));
            Assert.Equal(new[] { ("Priya", 5L), ("Cy", 2L) }, s["gifts"].Entries.Select(e => (e.Name, e.Amount)));
            Assert.Equal(new[] { ("Mia", 500L), ("Dex", 150L) }, s["cheers"].Entries.Select(e => (e.Name, e.Amount)));   // biggest first
            Assert.Equal(48, s["raids"].Entries.Single().Amount);
            Assert.Equal(1, s["rewards"].Entries.Single().Amount);
            Assert.Equal(new[] { "Cy_plays" }, s["moderators"].Entries.Select(e => e.Name));
            Assert.Equal("kick", s["vips"].Entries.Single().Platform);
            Assert.Equal(new[] { "Zed", "Cy_plays", "Vee" }, s["chatters"].Entries.Select(e => e.Name));   // not you, not simulated
        }
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(650, again.Credits.Section("Cheers").Sum(e => e.Amount));
            // Going live starts fresh; with the switch off it does not.
            again.Credits.ResetWhenLive = false;
            await again.Bus.PublishAsync(Ev("twitch", "channel.stream-online", null));
            Assert.NotEqual(0, again.Credits.Count);
            again.Credits.ResetWhenLive = true;
            await again.Bus.PublishAsync(Ev("twitch", "channel.stream-online", null));
            Assert.Equal(0, again.Credits.Count);
            again.Credits.IncludeChat = false;
            await again.Bus.PublishAsync(Ev("twitch", EventTypes.ChatMessage, Make.Viewer("zed")));
            Assert.Equal(0, again.Credits.Count);
        }
    }

    [Fact]
    public async Task Steps_add_read_reset_and_roll_and_the_page_serves_them()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await Feed(host);
        host.Store.Save(new Recipe { Id = "c", Name = "Credits", Steps =
        {
            Make.Step("credits.add", ("section", "Artists"), ("name", "%who%")),
            Make.Step("credits.add", ("section", "cheers"), ("name", "Mia"), ("amount", "25")),
            Make.Step("credits.get", ("section", "Cheers")),
            Make.Step("log", ("message", "C=%credits% N=%creditsCount%")),
            Make.Step("credits.get", ("section", "Artists")),
            Make.Step("log", ("message", "A=%credits%")),
            Make.Step("credits.roll"),
        } });
        host.ReloadRecipes();
        var seq = host.Overlay.Send("before", null);
        var r = await host.Runtime.RunAsync("c", new Dictionary<string, object?> { ["who"] = "Nova" });
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("C=Mia (525 bits), Dex (150 bits) N=2", log);
        Assert.Contains("A=Nova", log);
        Assert.Contains("credits.roll", host.Overlay.EventsAfter(seq));
        Assert.Equal("Artists", host.Credits.Sections().Last().Title);   // a recipe's own section rolls after the built-in ones

        var (status, type, body) = host.Overlay.Route("GET /credits.json HTTP/1.1");
        Assert.Equal("200 OK", status);
        var json = System.Text.Encoding.UTF8.GetString(body);
        Assert.Contains("\"title\":\"Cheers\"", json);
        Assert.Contains("\"amountWord\":\"bits\"", json);
        Assert.Contains("text/html", host.Overlay.Route("GET /credits?speed=80 HTTP/1.1").Type);

        Assert.True((await host.Runtime.RunAsync("c", simulated: true)).Success);
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("credits.add", ("section", "Thanks"), ("name", "x"), ("amount", "lots")) } });
        host.Store.Save(new Recipe { Id = "reset", Name = "Reset", Steps = { Make.Step("credits.reset") } });
        host.ReloadRecipes();
        Assert.Contains("not a whole number", (await host.Runtime.RunAsync("bad")).Error);
        Assert.True((await host.Runtime.RunAsync("reset", simulated: true)).Success);
        Assert.NotEqual(0, host.Credits.Count);   // simulated: nothing cleared
        Assert.True((await host.Runtime.RunAsync("reset")).Success);
        Assert.Equal(0, host.Credits.Count);
    }

    [Fact]
    public async Task Text_files_and_your_own_pages_get_the_credits_too()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var seq = host.Overlay.Send("before", null);
        await Feed(host);
        host.Credits.Add("Artists & mods", "Nova");

        // Your own pages: an event after each change, one per new name, and the roll carries the credits.
        var events = host.Overlay.EventsAfter(seq);
        Assert.Contains("\"event\":\"credits.added\"", events);
        Assert.Contains("\"name\":\"Mia\"", events);
        Assert.Contains("\"event\":\"credits\"", events);
        seq = host.Overlay.RollCredits();
        Assert.Contains("\"title\":\"Cheers\"", host.Overlay.EventsAfter(seq - 1));
        var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /credits.json HTTP/1.1").Body);
        Assert.Contains("\"count\":16,", json);

        // OBS Text sources: written a moment after the change, or now.
        var dir = host.CreditsOutputs.TextFolder;
        host.CreditsOutputs.WriteTexts();
        var all = LiveFile.Read(Path.Combine(dir, "credits.txt"))!;
        Assert.StartsWith("Subscribers" + Environment.NewLine + "Bo", all);
        Assert.Contains("Mia (500 bits)", all);
        Assert.Contains("Cheers: Mia (500 bits), Dex (150 bits)   |   Super Chats and tips: Lee", LiveFile.Read(Path.Combine(dir, "credits-line.txt")));
        Assert.Equal("Sam (48 viewers)", LiveFile.Read(Path.Combine(dir, "credits-raids.txt")));
        Assert.Equal("Nova", LiveFile.Read(Path.Combine(dir, "credits-artists-mods.txt")));

        // After a clear every file empties, a recipe's own section too, so OBS shows no old names.
        host.Credits.Reset("test");
        host.CreditsOutputs.WriteTexts();
        Assert.Equal("", LiveFile.Read(Path.Combine(dir, "credits-cheers.txt")));
        Assert.Equal("", LiveFile.Read(Path.Combine(dir, "credits-artists-mods.txt")));

        // Switched off: nothing is written.
        host.Credits.WriteTextFiles = false;
        File.Delete(Path.Combine(dir, "credits.txt"));
        host.Credits.Add("Thanks", "Ava");
        host.CreditsOutputs.WriteTexts();
        Assert.False(File.Exists(Path.Combine(dir, "credits.txt")));

        // %credits% one name a line, for a Set text step.
        host.Store.Save(new Recipe { Id = "g", Name = "G", Steps = { Make.Step("credits.add", ("section", "Thanks"), ("name", "Bo")), Make.Step("credits.get", ("section", "Thanks"), ("separator", "\\n")), Make.Step("log", ("message", "[%credits%]")) } });
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("g")).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "[Ava\nBo]");
    }

    [Fact]
    public void A_broken_credits_file_starts_empty_and_is_kept()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Services);
        File.WriteAllText(Path.Combine(d.Paths.Services, "credits.json"), "{ not json");
        var bus = new EventBus(new Core.Activity.ActivityLog());
        var log = new Core.Activity.ActivityLog();
        using var credits = new CreditsService(d.Paths.Services, bus, log);
        Assert.Equal(0, credits.Count);
        Assert.True(File.Exists(Path.Combine(d.Paths.Services, "credits.json.broken")));
        Assert.Contains(log.Snapshot(), e => e.Message.Contains("could not be read"));
    }

    [Fact]
    public async Task Changed_is_told_after_the_credits_are_free_again()
    {
        // The Credits page refreshes on the window's thread when the credits change. Told while the credits
        // were still held, a listener waiting on that thread waited forever (a full test run hung on it).
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var stuck = new List<string>();
        host.Credits.Changed += () =>
        {
            var read = Task.Run(() => host.Credits.Count);   // another thread reading, like the page's refresh
            if (!read.Wait(Wait.Long)) lock (stuck) stuck.Add("a reader waited for the credits");
        };
        host.Credits.Add("Cheers", "Mia", 5);
        host.Credits.ChangeLook(l => l.Speed = 20);
        host.Credits.IncludeChat = !host.Credits.IncludeChat;
        host.Credits.Reset("a test");
        lock (stuck) Assert.Empty(stuck);
    }

    [Fact]
    public async Task The_credits_page_shows_sections_and_clears_after_asking()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new CreditsPage(session, ui);
            Assert.True(page.HasNone);
            Assert.EndsWith("/credits", page.Url);
            await Feed(session.Host);
            await PresentationTests.Until(() => page.Sections.Count == 11);
            Assert.Equal("Mia (500 bits),  Dex (150 bits)", page.Sections.Single(s => s.Title == "Cheers").NamesText);
            Assert.Contains("names.", page.Since);

            page.CopyUrl.Execute(null);
            Assert.Contains("Browser source", page.Message);
            page.ResetWhenLive = false;
            Assert.False(session.Host.Credits.ResetWhenLive);

            page.Reset.Execute(null);   // cancelled
            Assert.NotEqual(0, session.Host.Credits.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.Reset.Execute(null);
            Assert.Equal(0, session.Host.Credits.Count);
            await PresentationTests.Until(() => page.HasNone);
        }
    }

    [Fact]
    public async Task The_credits_look_and_motion_are_saved_and_reach_the_browser_source()
    {
        using var d = new TempUserData();
        {
            await using var host = new ShowHost(d.Paths, writeLogFiles: false);
            var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /credits.json HTTP/1.1").Body);
            Assert.Contains("\"look\":{\"title\":\"Thanks for watching\",\"size\":34,\"speed\":50,\"loop\":true,\"wait\":false}", json);

            var seq = host.Overlay.Send("before", null);
            host.Credits.ChangeLook(l => { l.Title = "  GG everyone  "; l.Size = 500; l.Speed = 2; l.Loop = false; l.Wait = true; });
            Assert.Contains("credits", host.Overlay.EventsAfter(seq));
            var look = host.Credits.Look;
            Assert.Equal(("GG everyone", 96, 10, false, true), (look.Title, look.Size, look.Speed, look.Loop, look.Wait));
            host.Credits.ChangeLook(l => l.Title = " ");
            Assert.Equal(CreditsLook.DefaultTitle, host.Credits.Look.Title);   // blank goes back to the default

            var page = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /credits HTTP/1.1").Body);
            Assert.Contains("look.title", page);     // the page follows the settings
            Assert.Contains("q.has('wait')", page);  // and the address still wins
        }
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
            Assert.Equal((96, 10, true), (again.Credits.Look.Size, again.Credits.Look.Speed, again.Credits.Look.Wait));   // kept over a restart
    }

    [Fact]
    public async Task The_credits_page_sets_the_look_picks_a_background_and_says_how_long_they_roll()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Assert.IsType<CreditsPage>(shell.Canvases.Editors["credits"]);
            Assert.Equal("clear", page.Back);
            page.BackIndex = 2;
            Assert.Equal("dark", page.Back);
            page.TabIndex = 1;
            Assert.True(page.IsMotion);

            var slow = page.RollTimeText;
            page.RollTitle = "Thank you!";
            page.RollSize = 48;
            page.RollSpeed = 200;
            page.RollWait = true;
            Assert.Equal(("Thank you!", 48, 200, true), (session.Host.Credits.Look.Title, session.Host.Credits.Look.Size, session.Host.Credits.Look.Speed, session.Host.Credits.Look.Wait));
            Assert.Equal(48 * 1.6, page.PreviewTitleSize, 3);
            Assert.NotEqual(slow, page.RollTimeText);

            await Feed(session.Host);
            await PresentationTests.Until(() => page.Sections.Count == 11);
            Assert.Equal("CHEERS", page.Sections.Single(s => s.Title == "Cheers").Heading);
            Assert.StartsWith("About ", page.RollTimeText);
        }
    }
}
