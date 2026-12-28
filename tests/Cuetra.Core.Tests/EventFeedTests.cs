using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Event Feed window and the Settings that came with it: Chat and Event Feed at start, Keep
/// Variables off stream, the comment and turned-off step colors, and where Duplicate puts a step.
/// </summary>
public class EventFeedTests
{
    static ShowEvent Raid(string who, int viewers) => new() { Source = "twitch", Type = "raid", Actor = Make.Viewer(who), Data = new Dictionary<string, object?> { ["viewers"] = viewers } };
    static ShowEvent Follow(string who, string source = "twitch") => new() { Source = source, Type = "channel.follow", Actor = Make.Viewer(who) with { Platform = source } };
    static ShowEvent Sub(string who) => new() { Source = "twitch", Type = "sub", Actor = Make.Viewer(who), Text = "love the stream" };

    [Fact]
    public async Task The_top_bar_opens_the_Event_Feed_window_with_events_only_newest_first()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.OpenEventFeed.Execute(null);
            Assert.Equal(new[] { EventFeedViewModel.WindowTitle }, ui.Windows);
            var feed = shell.EventFeed;
            Assert.True(feed.IsEmpty);
            Assert.Contains("No events yet", feed.EmptyText);

            var host = session.Host;
            await host.Bus.PublishAsync(Raid("ava", 48));
            await host.Chat.IngestAsync(Make.Chat("priya", "hello"));
            await host.Bus.PublishAsync(Sub("bo"));
            await PresentationTests.Until(() => feed.Lines.Count == 2);

            Assert.Equal(new[] { "sub", "raid" }, feed.Lines.Select(l => l.Kind)); // newest first, no chat lines
            Assert.Equal("Ava raided with 48 viewers", feed.Lines[1].Headline);
            Assert.Equal("love the stream", feed.Lines[0].Detail);
            Assert.Equal("twitch", feed.Lines[0].Platform);
            Assert.Equal("2 events", feed.CountText);
            Assert.NotEmpty(feed.Lines[0].Time);
        }
    }

    [Fact]
    public async Task The_feed_follows_the_Events_tab_setting_and_is_not_empty_after_a_restart()
    {
        using var d = new TempUserData();
        await using (var first = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(first, new PresentationTests.FakeShell());
            await first.Host.Bus.PublishAsync(Raid("ava", 12));
            await first.Host.Bus.PublishAsync(Follow("fin"));
            await PresentationTests.Until(() => shell.EventFeed.Lines.Count == 2);
        }

        await using var again = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var feed = new ShellViewModel(again, new PresentationTests.FakeShell()).EventFeed;
        Assert.Equal(new[] { "follow", "raid" }, feed.Lines.Select(l => l.Kind));

        // Taken off the Events tab in Chat settings: gone from the feed too.
        var look = again.Host.Look;
        var s = look.Settings;
        ChatEvents.Set(s, "twitch", "raid", chat: true, feed: false);
        look.Save(s);
        await PresentationTests.Until(() => feed.Lines.Count == 1);
        Assert.Equal("follow", feed.Lines[0].Kind);
        Assert.Equal("1 event", feed.CountText);
    }

    [Fact]
    public async Task Chips_hide_kinds_and_platforms_the_search_finds_names_and_hidden_chips_are_saved()
    {
        using var d = new TempUserData();
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(session, new PresentationTests.FakeShell());
            var feed = shell.EventFeed;
            session.Platforms.Set("kick", true);
            Assert.True(feed.HasPlatformChips);
            Assert.Equal(new[] { "Twitch", "Kick" }, feed.ShownPlatformFilters.Select(f => f.Title));
            Assert.Equal(new[] { "Subs", "Raids", "Cheers and tips", "Members", "Follows", "Redemptions", "Other" }, feed.KindFilters.Select(f => f.Title));

            await session.Host.Bus.PublishAsync(Raid("ava", 3));
            await session.Host.Bus.PublishAsync(Follow("fin"));
            await session.Host.Bus.PublishAsync(Follow("kai", "kick"));
            await PresentationTests.Until(() => feed.Lines.Count == 3);

            feed.KindFilters.Single(f => f.Title == "Follows").IsOn = false;
            Assert.Equal(new[] { "raid" }, feed.Lines.Select(l => l.Kind));
            Assert.Equal("1 of 3 events", feed.CountText);
            Assert.True(feed.AnyHidden);

            feed.KindFilters.Single(f => f.Title == "Follows").IsOn = true;
            feed.ShownPlatformFilters.Single(f => f.Title == "Kick").IsOn = false;
            Assert.DoesNotContain(feed.Lines, l => l.Platform == "kick");
            Assert.Equal(2, feed.Lines.Count);

            feed.Search = "fin";
            Assert.Equal("Fin", Assert.Single(feed.Lines).Author);
            feed.Search = "nobody";
            Assert.True(feed.IsEmpty);
            Assert.Contains("Nothing matches", feed.EmptyText);

            feed.ShowAll.Execute(null);
            Assert.Equal(3, feed.Lines.Count);
            Assert.Equal("", feed.Search);
            feed.KindFilters.Single(f => f.Title == "Raids").IsOn = false;
        }

        // The chip that was off is still off after a restart.
        await using var again = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var feed2 = new ShellViewModel(again, new PresentationTests.FakeShell()).EventFeed;
        Assert.False(feed2.KindFilters.Single(f => f.Title == "Raids").IsOn);
        Assert.True(feed2.KindFilters.Single(f => f.Title == "Follows").IsOn);
        Assert.DoesNotContain(feed2.Lines, l => l.Kind == "raid");
    }

    [Fact]
    public async Task Right_click_on_an_event_runs_your_On_an_event_and_On_a_viewer_quick_actions()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "thanks", Name = "Thanks",
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Event, Name = "Thank them" },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Event, Name = "Hidden thanks", Collapse = true },
                },
                Steps = { Make.Step("log", ("message", "thanks sent")) },
            });
            host.Store.Save(new Recipe
            {
                Id = "lurk", Name = "Lurk check",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "Check viewer" } },
                Steps = { Make.Step("log", ("message", "checked %user%")) },
            });
            host.ReloadRecipes();
            var feed = shell.EventFeed;
            await host.Bus.PublishAsync(Raid("ava", 5));
            await PresentationTests.Until(() => feed.Lines.Count == 1 && feed.Lines[0].Actions.Any(a => a.Label == "Thank them"));

            var line = feed.Lines[0];
            // Hover buttons: the quick action (not the collapsed one), then Shout out on a Twitch raid.
            Assert.Equal(new[] { "Thank them", "Shout out Ava" }, line.Actions.Select(a => a.Label));

            var menu = line.BuildMenu();
            Assert.Equal("Hidden thanks", menu[0].Header); // collapsed ones first, as in Chat
            Assert.Contains(menu, m => m.Header == "Check viewer");
            Assert.Contains(menu, m => m.Header == "Shout out Ava");

            menu.Single(m => m.Header == "Thank them").Command!.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("thanks sent")));
            menu.Single(m => m.Header == "Check viewer").Command!.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("checked Ava")));

            menu.Single(m => m.Header == "Copy name").Command!.Execute(null);
            Assert.Equal("Ava", ui.Clipboard);
            menu.Single(m => m.Header == "Copy line").Command!.Execute(null);
            Assert.Equal("Ava raided with 5 viewers", ui.Clipboard);

            menu.Single(m => m.Header == "Hide raids").Command!.Execute(null);
            Assert.True(feed.IsEmpty);
            Assert.False(feed.KindFilters.Single(f => f.Title == "Raids").IsOn);
        }
    }

    [Fact]
    public async Task Clearing_chat_history_and_simulated_lines_empties_the_feed_the_same_way()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var feed = shell.EventFeed;
            await session.Host.Bus.PublishAsync(Raid("ava", 1));
            var fake = new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("sim"), Simulated = true };
            await session.Host.Bus.PublishAsync(fake);
            await PresentationTests.Until(() => feed.Lines.Count == 2);
            Assert.True(feed.Lines[0].IsSimulated);

            session.Host.Chat.RemoveSimulated();
            await PresentationTests.Until(() => feed.Lines.Count == 1);
            session.Host.Chat.ClearHistory();
            await PresentationTests.Until(() => feed.IsEmpty);
        }
    }

    [Fact]
    public void Times_show_the_date_before_today_and_follow_the_12_hour_setting()
    {
        var now = new DateTimeOffset(2026, 12, 27, 20, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 27)));
        var s = new ChatLookSettings();
        Assert.Equal("19:05", EventFeedViewModel.TimeText(now.AddMinutes(-55), s, now));
        Assert.Equal("Dec 26 19:05", EventFeedViewModel.TimeText(now.AddDays(-1).AddMinutes(-55), s, now));
        s.TimeStamps = "12h";
        Assert.Equal("7:05 PM", EventFeedViewModel.TimeText(now.AddMinutes(-55), s, now));
        s.TimeStamps = "off";   // chat shows no time, the feed still does
        Assert.Equal("19:05", EventFeedViewModel.TimeText(now.AddMinutes(-55), s, now));
    }

    // ---- Settings > Windows ----

    [Fact]
    public async Task Chat_and_Event_Feed_open_at_start_only_when_Settings_says_so_and_it_is_remembered()
    {
        using var d = new TempUserData();
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var ui = new PresentationTests.FakeShell();
            var shell = new ShellViewModel(session, ui);
            shell.OpenStartupWindows();
            Assert.Empty(ui.Windows);
            shell.Settings.OpenChatAtStart = true;
            shell.Settings.OpenEventFeedAtStart = true;
        }
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var ui = new PresentationTests.FakeShell();
            var shell = new ShellViewModel(session, ui);
            Assert.True(shell.Settings.OpenChatAtStart);
            shell.OpenStartupWindows();
            Assert.Equal(new[] { "Cuetra Chat", EventFeedViewModel.WindowTitle }, ui.Windows);
            shell.Settings.OpenChatAtStart = false;
        }
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var ui = new PresentationTests.FakeShell();
            new ShellViewModel(session, ui).OpenStartupWindows();
            Assert.Equal(new[] { EventFeedViewModel.WindowTitle }, ui.Windows);
        }
    }

    [Fact]
    public async Task Keep_Variables_off_stream_marks_only_the_Variables_window_and_tells_the_window_at_once()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var told = 0;
            shell.CaptureChanged += () => told++;
            Assert.False(shell.HidesFromCapture(shell.Variables));

            shell.Settings.HideVariablesFromCapture = true;
            Assert.Equal(1, told);
            Assert.True(shell.HidesFromCapture(shell.Variables));
            Assert.False(shell.HidesFromCapture(shell.Chat));
            Assert.False(shell.HidesFromCapture(shell.EventFeed));
            shell.Settings.HideVariablesFromCapture = true;   // no change, no second call
            Assert.Equal(1, told);

            // Windows refusing is not silent: it says so in Activity.
            shell.CaptureNotHidden("Variables", "Windows said no (error 5).");
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("out of screen capture") && e.Message.Contains("error 5"));

            shell.Settings.HideVariablesFromCapture = false;
            Assert.Equal(2, told);
            Assert.False(shell.HidesFromCapture(shell.Variables));
        }
    }

    // ---- Settings > Steps ----

    [Fact]
    public void Step_colors_comment_color_own_color_wins_and_turned_off_color_replaces_the_fade()
    {
        string? comment = null, off = null;
        var looks = new StepLooks(() => comment, () => off, () => false);
        var note = Make.Step("comment", ("text", "intro"));
        var log = Make.Step("log", ("message", "x"));

        Assert.Null(looks.TextColor(note, true));
        Assert.True(looks.Fades(false));

        comment = "#4cc38a";
        Assert.Equal("#4CC38A", looks.TextColor(note, true));
        Assert.Null(looks.TextColor(log, true));
        note.Args["color"] = "#E0399F";
        Assert.Equal("#E0399F", looks.TextColor(note, true));   // its own color wins

        off = "#8A8A8A";
        Assert.Equal("#8A8A8A", looks.TextColor(log, false));
        Assert.Equal("#8A8A8A", looks.TextColor(note, false));
        Assert.False(looks.Fades(false));
        Assert.True(looks.ColorsTitle(false));
        Assert.False(looks.ColorsTitle(true));
        Assert.NotNull(Catalog.Step("comment")!.Args.SingleOrDefault(a => a.Name == "color"));
    }

    [Fact]
    public async Task Settings_step_colors_redraw_the_step_list_and_a_bad_color_changes_nothing()
    {
        using var d = new TempUserData();
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(session, new PresentationTests.FakeShell());
            var r = new Recipe { Id = "intro", Name = "Intro", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!intro" } } };
            r.Steps.Add(Make.Step("comment", ("text", "say hi")));
            var off = Make.Step("log", ("message", "x"));
            off.Enabled = false;
            r.Steps.Add(off);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = shell.Recipes;
            page.Selected = page.Items.Single(i => i.Id == "intro");
            Assert.False(page.Steps[0].HasTextColor);
            Assert.True(page.Steps[1].Faded);

            var settings = shell.Settings;
            settings.CommentColor = "#4CC38";   // not a full color yet: nothing changes
            Assert.Equal("", shell.CommentColor);
            settings.CommentColor = "#4CC38A";
            Assert.Equal("#4CC38A", page.Steps[0].TextColor);
            Assert.Equal("#4CC38A", settings.CommentSwatch);

            settings.DisabledStepColor = "8a8a8a";
            Assert.Equal("#8A8A8A", shell.DisabledStepColor);
            Assert.False(page.Steps[1].Faded);
            Assert.True(page.Steps[1].TitleColored);
            Assert.Equal("#8A8A8A", page.Steps[1].TextColor);

            settings.ResetDisabledColor.Execute(null);
            Assert.True(page.Steps[1].Faded);
            Assert.Null(settings.DisabledSwatch);
        }
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(session, new PresentationTests.FakeShell());
            Assert.Equal("#4CC38A", shell.Settings.CommentColor);
            Assert.Equal("", shell.Settings.DisabledStepColor);
        }
    }

    [Fact]
    public async Task Duplicate_puts_the_copy_after_the_step_or_at_the_end_of_its_list_as_Settings_says()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var r = new Recipe { Id = "dup", Name = "Dup", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!dup" } } };
            foreach (var m in new[] { "one", "two", "three" }) r.Steps.Add(Make.Step("log", ("message", m)));
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = shell.Recipes;
            page.Selected = page.Items.Single(i => i.Id == "dup");
            string[] Messages() => session.Host.Runtime.Find("dup")!.Steps.Select(s => s.Arg("message")!).ToArray();

            Assert.Equal("Right after it", shell.Settings.DuplicatePlace);
            Assert.True(Edits.Run(page.EditsFor("steps")!, EditKey.Duplicate, new object[] { page.Steps[0] }, ui));
            Assert.Equal(new[] { "one", "one", "two", "three" }, Messages());

            shell.Settings.DuplicatePlace = "At the end";
            Assert.True(shell.DuplicateStepAtEnd);
            Assert.True(Edits.Run(page.EditsFor("steps")!, EditKey.Duplicate, new object[] { page.Steps[2] }, ui));
            Assert.Equal(new[] { "one", "one", "two", "three", "two" }, Messages());
            Assert.Contains("at the end", page.LastResult);

            // The copy is its own step, and Undo takes it back.
            Assert.True(Edits.Run(page.EditsFor("steps")!, EditKey.Undo, Array.Empty<object>(), ui));
            Assert.Equal(new[] { "one", "one", "two", "three" }, Messages());
        }
    }
}
