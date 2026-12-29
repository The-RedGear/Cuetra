using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Reminders that stay in the header strip until they are marked done, icons, the Preview button,
/// and live pages: the pinned message, the hype train and running timers.
/// </summary>
public class ChatHeaderRemindersTests
{
    static void Pages(ShowHost host, int switchSeconds, params HeaderPage[] pages)
    {
        var look = host.Look.Settings;
        look.Header.Pages = pages.ToList();
        look.Header.SwitchSeconds = switchSeconds;
        host.Look.Save(look);
    }

    static List<ShowEvent> DoneEvents(ShowHost host)
    {
        var seen = new List<ShowEvent>();
        host.Bus.Subscribe("test-done", (ev, _) => { if (ev.Type == ChatHeader.DoneType) lock (seen) seen.Add(ev); return Task.CompletedTask; });
        return seen;
    }

    static async Task<RunResult> Run(ShowHost host, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "r", Name = "r", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("r");
    }

    [Fact]
    public async Task A_reminder_stays_until_done_and_timed_text_goes_over_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var done = DoneEvents(host);

        var reminder = host.Header.TakeOver("Stretch!", null, icon: "bell");
        var shown = host.Header.View().Takeover!;
        Assert.True(shown.Reminder);
        Assert.Null(shown.Until);
        Assert.Equal(("Stretch!", "bell", reminder), (shown.Text, shown.Icon, shown.Id));

        var raid = host.Header.TakeOver("Raid incoming", TimeSpan.FromSeconds(30));
        shown = host.Header.View().Takeover!;
        Assert.Equal(("Raid incoming", 1, "1 more"), (shown.Text, shown.Waiting, shown.More));   // the reminder waits under it

        Assert.True(host.Header.Done(raid));
        Assert.Equal("Stretch!", host.Header.View().Takeover!.Text);   // the reminder comes back
        Assert.True(host.Header.Done(reminder));
        Assert.Null(host.Header.View().Takeover);
        Assert.False(host.Header.Done(reminder));                      // already gone

        await Until(() => { lock (done) return done.Count == 2; });
        lock (done)
        {
            Assert.Equal(new[] { "Raid incoming", "Stretch!" }, done.Select(e => e.Data["headerText"]));
            Assert.All(done, e => Assert.Equal("you", e.Data["headerDoneBy"]));
            Assert.Equal("true", done[1].Data["headerReminder"]);
        }
    }

    [Fact]
    public async Task Steps_show_reminders_with_names_and_icons_and_mark_them_done()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var done = DoneEvents(host);

        Assert.True((await Run(host,
            Make.Step("chat.header.show", ("text", "Drink water"), ("untilDone", "true"), ("icon", "bell"), ("name", "water")),
            Make.Step("chat.header.show", ("text", "Check the oven"), ("untilDone", "true"), ("name", "oven")),
            Make.Step("log", ("message", "until %headerUntil% id %headerId%")))).Success);
        Assert.Equal(2, host.Header.Reminders().Count);
        Assert.Equal("Check the oven", host.Header.View().Takeover!.Text);   // the newest shows
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("until until done id "));

        // The same name replaces the old one instead of adding a second.
        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "Drink more water"), ("untilDone", "true"), ("name", "WATER")))).Success);
        Assert.Equal(new[] { "Drink more water", "Check the oven" }, host.Header.Reminders().Select(r => r.Text).OrderBy(t => t.Length).Reverse());

        Assert.True((await Run(host, Make.Step("chat.header.done", ("which", "by name"), ("name", "oven")), Make.Step("log", ("message", "done %headerDone%")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "done 1");
        Assert.Equal("Drink more water", host.Header.View().Takeover!.Text);

        Assert.True((await Run(host, Make.Step("chat.header.done", ("which", "every reminder")))).Success);
        Assert.Null(host.Header.View().Takeover);
        await Until(() => { lock (done) return done.Count == 2; });
        lock (done) Assert.All(done, e => Assert.Equal("recipe", e.Data["headerDoneBy"]));

        // Nothing to mark done is fine, and says so.
        Assert.True((await Run(host, Make.Step("chat.header.done"))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("there was nothing to mark done"));
    }

    [Fact]
    public void Run_history_shows_the_chat_header_variables_but_still_hides_http_headers()
    {
        var vars = RunHistory.Capture(new Dictionary<string, object?>
        {
            ["headerUntil"] = "21:04:10", ["headerWaiting"] = "1", ["headerId"] = "7", ["headerDone"] = "2", ["headerCleared"] = "3",
            ["headerText"] = "Stretch", ["headerName"] = "water", ["headerDoneBy"] = "you", ["headerReminder"] = "true",
            ["authHeader"] = "Bearer abc", ["responseHeaders"] = "Set-Cookie: x",
        });
        Assert.All(vars.Where(v => v.Name.StartsWith("header")), v => Assert.False(v.Hidden, v.Name));
        Assert.Equal("21:04:10", vars.Single(v => v.Name == "headerUntil").Value);
        Assert.All(vars.Where(v => !v.Name.StartsWith("header")), v => Assert.True(v.Hidden, v.Name));
    }

    [Fact]
    public async Task A_wrong_icon_or_an_empty_name_stops_the_step_with_what_to_fix()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);

        var bad = await Run(host, Make.Step("chat.header.show", ("text", "Hi"), ("icon", "unicorn")));
        Assert.False(bad.Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("there is no icon called \"unicorn\""));
        Assert.Null(host.Header.View().Takeover);

        host.Variables.SetGlobal("which", "", remembered: false);
        var empty = await Run(host, Make.Step("chat.header.done", ("which", "by name"), ("name", "%global.which%")));
        Assert.False(empty.Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Name is empty"));
    }

    [Fact]
    public async Task The_pinned_page_shows_while_a_message_is_pinned_and_leaves_once_it_is_unpinned()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Pages(host, 0, new HeaderPage { Kind = HeaderPage.Viewers }, new HeaderPage { Kind = HeaderPage.Pinned });
        var pinned = true;
        var calls = 0;
        host.Twitch.Execute = (kind, _, _) =>
        {
            Assert.Equal("twitch.pin-get", kind);
            calls++;
            IReadOnlyDictionary<string, string> vars = pinned
                ? new Dictionary<string, string> { ["pinnedFound"] = "true", ["pinnedMessageId"] = "m1", ["pinnedUser"] = "Mira", ["pinnedMessage"] = "Giveaway at 9!", ["pinnedUntil"] = "stream end" }
                : new Dictionary<string, string> { ["pinnedFound"] = "false" };
            return Task.FromResult(vars);
        };

        await host.Header.RefreshPinAsync();
        var page = host.Header.View().Pages.Single(p => p.Kind == HeaderPage.Pinned);
        Assert.Equal(("Mira: Giveaway at 9!", "pin", true), (page.Text, page.Icon, page.Jump));

        pinned = false;
        await host.Header.RefreshPinAsync();
        Assert.DoesNotContain(host.Header.View().Pages, p => p.Kind == HeaderPage.Pinned);

        // With no Pinned page on, Twitch is not asked at all.
        Pages(host, 0, new HeaderPage { Kind = HeaderPage.Viewers });
        var before = calls;
        await host.Header.RefreshPinAsync();
        Assert.Equal(before, calls);
    }

    [Fact]
    public async Task A_pin_problem_is_written_to_Activity_once()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Pages(host, 0, new HeaderPage { Kind = HeaderPage.Pinned });
        host.Twitch.Execute = (_, _, _) => throw new InvalidOperationException("Sign in again with chat moderation allowed.");

        await host.Header.RefreshPinAsync();
        await host.Header.RefreshPinAsync();
        Assert.Single(host.Activity.Snapshot(), e => e.Message.Contains("could not read your pinned message") && e.Message.Contains("Sign in again"));
        Assert.Empty(host.Header.View().Pages);
    }

    [Fact]
    public async Task Hype_train_and_timer_pages_show_only_while_they_run()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Pages(host, 0, new HeaderPage { Kind = HeaderPage.Hype }, new HeaderPage { Kind = HeaderPage.Timer });
        Assert.Empty(host.Header.View().Pages);

        await host.Bus.PublishAsync(new ShowEvent
        {
            Source = "twitch", Type = "hype-train.begin",
            Data = new Dictionary<string, object?> { ["level"] = 3, ["percent"] = 45, ["total"] = 900, ["expiresAt"] = DateTimeOffset.UtcNow.AddMinutes(4).ToString("o") },
        });
        await Until(() => host.Header.View().Pages.Any(p => p.Kind == HeaderPage.Hype));
        var hype = host.Header.View().Pages.Single(p => p.Kind == HeaderPage.Hype);
        Assert.Equal("Hype train level 3", hype.Label);
        Assert.Equal(0.45, hype.Fill, 3);
        Assert.True(hype.IsBar);
        Assert.EndsWith("left", hype.Value);

        host.Timers.Ensure("cake", "Cake in oven", TimerMode.Countdown, 300);
        host.Timers.Start("cake");
        var timer = host.Header.View().Pages.Single(p => p.Kind == HeaderPage.Timer);
        Assert.StartsWith("Cake in oven  ", timer.Text);
        Assert.Equal("clock", timer.Icon);

        // A timer page for one timer only follows that one.
        Pages(host, 0, new HeaderPage { Kind = HeaderPage.Timer, TimerId = "nope" });
        Assert.Empty(host.Header.View().Pages);
    }

    [Fact]
    public async Task The_chat_window_jumps_to_a_new_pin_and_its_check_mark_marks_a_reminder_done()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            Pages(host, 0, new HeaderPage { Kind = HeaderPage.TextKind, Text = "Socials", Icon = "megaphone" }, new HeaderPage { Kind = HeaderPage.Pinned });
            var pinned = false;
            host.Twitch.Execute = (_, _, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(pinned
                ? new Dictionary<string, string> { ["pinnedFound"] = "true", ["pinnedMessageId"] = "m1", ["pinnedUser"] = "Mira", ["pinnedMessage"] = "Hi" }
                : new Dictionary<string, string> { ["pinnedFound"] = "false" });
            await Until(() => chat.HeaderPage?.Text == "Socials");
            Assert.Equal(HeaderIconGlyphs.Of("megaphone"), chat.HeaderPageGlyph);

            pinned = true;
            await host.Header.RefreshPinAsync();
            await Until(() => chat.HeaderPage?.Kind == HeaderPage.Pinned);   // jumped to it
            Assert.Equal(HeaderIconGlyphs.Of("pin"), chat.HeaderPageGlyph);

            pinned = false;
            await host.Header.RefreshPinAsync();
            await Until(() => chat.HeaderPage?.Text == "Socials");          // unpinned: gone again

            host.Header.TakeOver("Stretch", null, icon: "heart");
            await Until(() => chat.HeaderTakenOver);
            Assert.Equal("Mark done", chat.HeaderDoneTip);
            Assert.Equal(HeaderIconGlyphs.Of("heart"), chat.HeaderTakeoverGlyph);
            chat.HeaderDone.Execute(null);
            await Until(() => !chat.HeaderTakenOver);
            Assert.Empty(host.Header.Reminders());
        }
    }

    [Fact]
    public async Task Chat_settings_add_live_pages_with_jump_a_timer_and_icons_for_text()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Timers.Ensure("cake", "Cake in oven", TimerMode.Countdown, 600);
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            Pages(host, 0);
            await Until(() => settings.HeaderPages.Count == 0);

            foreach (var kind in new[] { HeaderPage.Pinned, HeaderPage.Hype, HeaderPage.Timer, HeaderPage.TextKind })
                settings.AddHeaderPage.Execute(kind);
            await Until(() => settings.HeaderPages.Count == 4);
            Assert.Equal(new[] { "Pinned message", "Hype train", "Timer", "Your text" }, settings.HeaderPages.Select(p => p.Title));
            Assert.Equal(new[] { true, true, true, false }, settings.HeaderPages.Select(p => p.IsLive));

            settings.HeaderPages[0].Jump = false;
            await Until(() => !host.Look.Settings.Header.Pages![0].Jump);

            var timer = settings.HeaderPages[2];
            Assert.Equal("The one ending soonest", timer.TimerNames[0]);
            timer.TimerIndex = timer.TimerNames.ToList().IndexOf("Cake in oven");
            await Until(() => host.Look.Settings.Header.Pages![2].TimerId == "cake");
            Assert.Equal("Cake in oven", timer.TimerNames[timer.TimerIndex]);

            var text = settings.HeaderPages[3];
            Assert.True(text.Icon.IsNone);
            text.Icon = text.Icons.Single(i => i.Name == "star");
            await Until(() => host.Look.Settings.Header.Pages![3].Icon == "star");
        }
    }

    [Fact]
    public async Task The_step_editor_picks_an_icon_and_previews_the_text_in_the_header()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            page.StepSearch = "chat.header.show";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var icon = e.Fields.Single(f => f.Spec.Name == "icon");
                Assert.True(icon.IsIcon);
                Assert.True(icon.Icon!.IsNone);
                icon.Icon = icon.Icons.Single(i => i.Name == "bell");
                Assert.Equal("bell", icon.Value);
                e.Fields.Single(f => f.Spec.Name == "text").Value = "Hydrate!";
                e.Fields.Single(f => f.Spec.Name == "untilDone").Value = "true";

                Assert.True(e.CanPreviewHeader);
                e.PreviewHeader.Execute(null);
                var shown = host.Header.View().Takeover!;
                Assert.Equal(("Hydrate!", "bell", false), (shown.Text, shown.Icon, shown.Reminder));   // a reminder previews for a few seconds
                Assert.Empty(host.Header.Reminders());

                e.Fields.Single(f => f.Spec.Name == "text").Value = "";
                e.PreviewHeader.Execute(null);
                Assert.Contains("text is empty", e.Error);
                e.Fields.Single(f => f.Spec.Name == "text").Value = "Hydrate!";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "chat.header.show"));
            var step = host.Runtime.Find("hello")!.Steps.Last();
            Assert.Equal(("chat.header.show", "bell", "true"), (step.Kind, step.Arg("icon"), step.Arg("untilDone")));
        }
    }
}
