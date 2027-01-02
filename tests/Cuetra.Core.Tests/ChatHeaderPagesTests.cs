using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The header strip's pages, the arrows that move between them, and what recipes put there for a while.</summary>
public class ChatHeaderPagesTests
{
    static void Pages(ShowHost host, int switchSeconds, params HeaderPage[] pages)
    {
        var look = host.Look.Settings;
        look.Header.Pages = pages.ToList();
        look.Header.SwitchSeconds = switchSeconds;
        host.Look.Save(look);
    }

    [Fact]
    public async Task The_old_single_strip_becomes_pages_and_empty_pages_are_skipped()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        // Before pages: a goal and viewers, made into two pages.
        Assert.Equal(new[] { HeaderPage.Goal, HeaderPage.Viewers }, host.Header.View().Pages.Select(p => p.Kind));

        host.Variables.SetGlobal("game", "Celeste", remembered: false);
        Pages(host, 0,
            new HeaderPage { Kind = HeaderPage.TextKind, Text = "Playing %global.game%" },
            new HeaderPage { Kind = HeaderPage.TextKind, Text = "%nothing%" },     // empty after its variables: skipped
            new HeaderPage { Kind = HeaderPage.Poll },                            // no poll running: skipped
            new HeaderPage { Kind = HeaderPage.Ad },                              // no ad known: skipped
            new HeaderPage { Kind = HeaderPage.Viewers, On = false });            // turned off
        var view = host.Header.View();
        Assert.Equal("Playing Celeste", Assert.Single(view.Pages).Text);
        Assert.Equal(0, view.SwitchSeconds);
        Assert.True(view.Shown);

        Pages(host, 15, new HeaderPage { Kind = HeaderPage.Poll });
        Assert.False(host.Header.View().Shown);   // nothing to show hides the strip
    }

    [Fact]
    public async Task A_takeover_covers_the_pages_for_its_time_and_the_next_one_waits_its_turn()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        host.Header.TakeOver("Hydrate!", TimeSpan.FromSeconds(10));
        host.Header.TakeOver("Raid incoming", TimeSpan.FromSeconds(5), "#FF6B4A");
        var first = host.Header.View().Takeover!;
        Assert.Equal(("Hydrate!", 1, HeaderAnimations.Slide), (first.Text, first.Waiting, first.Animation));
        Assert.Equal(first.Id, host.Header.View().Takeover!.Id);   // the same one read again plays its animation once

        time.Advance(TimeSpan.FromSeconds(11));
        var second = host.Header.View().Takeover!;
        Assert.Equal(("Raid incoming", "#FF6B4A", 0), (second.Text, second.Color, second.Waiting));
        Assert.NotEqual(first.Id, second.Id);

        time.Advance(TimeSpan.FromSeconds(6));
        Assert.Null(host.Header.View().Takeover);

        // Show right away drops what waits; clearing ends it.
        host.Header.TakeOver("one", TimeSpan.FromSeconds(30));
        host.Header.TakeOver("two", TimeSpan.FromSeconds(30));
        host.Header.TakeOver("now", TimeSpan.FromSeconds(30), now: true);
        Assert.Equal(("now", 0), (host.Header.View().Takeover!.Text, host.Header.View().Takeover!.Waiting));
        Assert.Equal(1, host.Header.ClearTakeovers());
        Assert.Null(host.Header.View().Takeover);

        // A strip with every page off still shows a takeover.
        var look = host.Look.Settings;
        look.Header.Pages = [];
        host.Look.Save(look);
        host.Header.TakeOver("Still here", TimeSpan.FromSeconds(3));
        Assert.True(host.Header.View().Shown);
    }

    [Fact]
    public async Task Recipe_steps_put_text_with_variables_in_the_header_and_clear_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        async Task<RunResult> Run(params Step[] steps)
        {
            host.Runtime.Load([new Recipe { Id = "r", Name = "r", Steps = steps.ToList() }]);
            return await host.Runtime.RunAsync("r");
        }

        host.Variables.SetGlobal("raider", "Mira", remembered: false);
        Assert.True((await Run(Make.Step("chat.header.show", ("text", "%global.raider% is raiding!"), ("seconds", "20"), ("color", "#22aa66")),
            Make.Step("log", ("message", "until %headerUntil% waiting %headerWaiting%")))).Success);
        var t = host.Header.View().Takeover!;
        Assert.Equal(("Mira is raiding!", "#22AA66"), (t.Text, t.Color));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("until ") && e.Message.EndsWith("waiting 0"));

        Assert.True((await Run(Make.Step("chat.header.clear"), Make.Step("log", ("message", "cleared %headerCleared%")))).Success);
        Assert.Null(host.Header.View().Takeover);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "cleared 1");

        // Readable failures, nothing shown.
        Assert.False((await Run(Make.Step("chat.header.show", ("text", "hi"), ("seconds", "0")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("For (seconds) is 1 to 3600"));
        Assert.False((await Run(Make.Step("chat.header.show", ("text", "hi"), ("color", "red")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Color is a color like #FF6B4A"));
        Assert.Null(host.Header.View().Takeover);

        Assert.False((await Run(Make.Step("chat.header.show", ("text", "hi"), ("animation", "wobble")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("How it shows is slide in, fade, pop, typewriter, scroll across, none, not \"wobble\""));
        Assert.Null(host.Header.View().Takeover);

        // Only you see the strip, so a test run shows it for real, with the animation picked.
        host.Runtime.Load([new Recipe { Id = "s", Name = "s", Steps = { Make.Step("chat.header.show", ("text", "test"), ("animation", "Typewriter")) } }]);
        await host.Runtime.RunAsync("s", simulated: true);
        var shown = host.Header.View().Takeover!;
        Assert.Equal(("test", HeaderAnimations.Type), (shown.Text, shown.Animation));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("showed \"test\" in your chat header"));

        // Even with the strip turned off: the recipe asked for it.
        var look = host.Look.Settings;
        look.Header.StripOn = false;
        host.Look.Save(look);
        Assert.True(host.Header.View().Shown);
        host.Header.ClearTakeovers();
        Assert.False(host.Header.View().Shown);
    }

    [Fact]
    public async Task The_chat_window_moves_between_pages_with_arrows_and_round_again()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            Pages(host, 0,
                new HeaderPage { Kind = HeaderPage.TextKind, Text = "one" },
                new HeaderPage { Kind = HeaderPage.Viewers },
                new HeaderPage { Kind = HeaderPage.TextKind, Text = "three" });
            var chat = shell.Chat;
            await Until(() => chat.Header.Pages.Count == 3 && chat.HeaderDots.Count == 3);
            Assert.Equal("one", chat.HeaderPage!.Text);
            Assert.True(chat.HeaderPaging);
            Assert.Equal(new[] { true, false, false }, chat.HeaderDots.Select(x => x.IsOn));
            var dots = chat.HeaderDots.ToList();

            var turn = chat.HeaderTurn;
            chat.HeaderNext.Execute(null);
            Assert.True(chat.HeaderPage!.IsViewers);
            Assert.Equal("Page 2 of 3", chat.HeaderPageName);
            // The window slides the new page in from the right, and back from the left.
            Assert.Equal(turn + 1, chat.HeaderTurn);
            Assert.Equal(1, chat.HeaderWay);
            // The same dots stay and only the one that is on changes, so the window can glide it.
            Assert.Equal(dots, chat.HeaderDots);
            Assert.Equal(new[] { false, true, false }, chat.HeaderDots.Select(x => x.IsOn));
            chat.HeaderPrevious.Execute(null);
            Assert.Equal(-1, chat.HeaderWay);
            chat.HeaderPrevious.Execute(null);
            Assert.Equal("three", chat.HeaderPage!.Text);   // round to the last one
            Assert.Equal(turn + 3, chat.HeaderTurn);
            // The once-a-second refresh of the same page does not count as a turn.
            var still = chat.HeaderTurn;
            await Task.Delay(1200);
            Assert.Equal("three", chat.HeaderPage!.Text);
            Assert.Equal(still, chat.HeaderTurn);

            host.Header.TakeOver("Hydrate!", TimeSpan.FromSeconds(30));
            await Until(() => chat.HeaderTakenOver);
            Assert.False(chat.HeaderPaging);                // the arrows wait until it ends
            Assert.Equal("Hydrate!", chat.HeaderTakeover!.Text);
        }
    }

    [Fact]
    public async Task Chat_settings_add_move_turn_off_and_take_away_pages()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            var host = session.Host;
            Assert.Equal(new[] { "Goal", "Viewers" }, settings.HeaderPages.Select(p => p.Title));

            // Each edit goes through the fake window: the page reloads after every save and ignores edits meanwhile.
            ui.Do(() => settings.AddHeaderPage.Execute(HeaderPage.TextKind));
            await Until(() => ui.Read(() => settings.HeaderPages.Count) == 3);
            ui.Do(() => settings.HeaderPages[2].Text = "Socials: %twitter%");
            await Until(() => host.Look.Settings.Header.Pages![2].Text == "Socials: %twitter%");

            ui.Do(() => settings.HeaderPages[2].MoveUp.Execute(null));
            await Until(() => host.Look.Settings.Header.Pages![1].Kind == HeaderPage.TextKind);
            Assert.False(ui.Read(() => settings.HeaderPages[0].MoveUp.CanExecute(null)));
            Assert.False(ui.Read(() => settings.HeaderPages[2].MoveDown.CanExecute(null)));

            ui.Do(() => settings.HeaderPages[0].On = false);
            await Until(() => !host.Look.Settings.Header.Pages![0].On);
            ui.Do(() => settings.HeaderPages[0].Remove.Execute(null));
            await Until(() => ui.Read(() => settings.HeaderPages.Count) == 2);
            Assert.Equal(new[] { HeaderPage.TextKind, HeaderPage.Viewers }, host.Look.Settings.Header.Pages!.Select(p => p.Kind));

            ui.Do(() => settings.HeaderSwitch30 = true);
            await Until(() => host.Look.Settings.Header.SwitchSeconds == 30);
            Assert.True(settings.HeaderSwitch30);
            Assert.False(settings.HeaderSwitchArrows);
        }
    }
}
