using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The card that opens over the chat when you click a name.</summary>
public class ChatViewerCardTests
{
    /// <summary>A stand-in platform that keeps every step it is asked for and answers with the values given.</summary>
    static List<(string Kind, Dictionary<string, string> Args)> Record(PlatformControl control, Func<string, Dictionary<string, string>, Dictionary<string, string>>? answer = null)
    {
        var calls = new List<(string, Dictionary<string, string>)>();
        control.Execute = (kind, args, _) =>
        {
            lock (calls) calls.Add((kind, new(args)));
            return Task.FromResult<IReadOnlyDictionary<string, string>>(answer?.Invoke(kind, args) ?? new());
        };
        return calls;
    }

    static List<(string Kind, Dictionary<string, string> Args)> Only(List<(string Kind, Dictionary<string, string> Args)> calls, string kind)
    {
        lock (calls) return calls.Where(c => c.Kind == kind).ToList();
    }

    static Actor On(string platform, string id, string login, string name, params string[] roles) => new(platform, id, login, name, roles);

    static async Task<ChatLine> Say(ShellViewModel shell, AppSession session, ChatMessage m)
    {
        await session.Host.Chat.IngestAsync(m);
        await PresentationTests.Until(() => shell.Chat.Messages.Any(l => l.Message?.Id == m.Id));
        return shell.Chat.Messages.Single(l => l.Message?.Id == m.Id);
    }

    static ViewerCard Open(ShellViewModel shell, ChatLine line)
    {
        shell.Chat.OpenViewer.Execute(line);
        return shell.Chat.Card ?? throw new InvalidOperationException("The card did not open.");
    }

    static async Task Run(AsyncCommand command, Func<bool> done)
    {
        command.Execute(null);
        await PresentationTests.Until(done);
    }

    [Fact]
    public async Task A_name_in_a_message_or_an_event_opens_the_card_and_closing_takes_it_away()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var line = await Say(shell, session, Make.Chat("bo", "hello", "subscriber"));
            // View viewer in the line's menu is the same as clicking the name.
            shell.Chat.MenuFor(line)!.Click("View viewer");
            var card = shell.Chat.Card!;
            Assert.True(shell.Chat.HasCard);
            Assert.Equal(("Bo", "twitch", "B"), (card.Name, card.Platform, card.Initial));
            Assert.False(card.ShowLogin);
            Assert.Contains(card.Chips, c => c.Text == "Subscriber");
            Assert.Equal("https://www.twitch.tv/bo", card.ChannelUrl);
            Assert.Equal("https://www.twitch.tv/popout/chan/viewercard/bo", card.TwitchCardUrl);
            shell.Chat.CloseViewer.Execute(null);
            Assert.False(shell.Chat.HasCard);

            await session.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
            await PresentationTests.Until(() => shell.Chat.Messages.Any(l => l.IsEvent));
            var raid = shell.Chat.Messages.Single(l => l.IsEvent);
            Assert.Equal(("", "Ava", " raided with 48 viewers"), (raid.TextBeforeName, raid.TextName, raid.TextAfterName));
            Assert.Equal("Ava", Open(shell, raid).Name);

            // Opening the settings puts the card away.
            shell.Chat.OpenSettingsHere.Execute(null);
            Assert.False(shell.Chat.HasCard);
        }
    }

    [Fact]
    public void Only_the_whole_name_in_an_events_headline_is_clickable()
    {
        ChatLine Line(string text, Actor? who) => new() { Look = new ChatRowLook(), Author = "", Text = text, Event = new ShowEvent { Source = "twitch", Type = "sub", Actor = who } };
        var mia = Line("Miami trip: MIA subscribed", Make.Viewer("mia"));
        Assert.Equal(("Miami trip: ", "MIA", " subscribed"), (mia.TextBeforeName, mia.TextName, mia.TextAfterName));
        // Someone the headline does not name still opens from the menu; nobody at all does not.
        var other = Line("New subscriber", Make.Viewer("mia"));
        Assert.Equal(("New subscriber", ""), (other.TextBeforeName + other.TextAfterName, other.TextName));
        Assert.NotNull(other.Viewer);
        Assert.Null(Line("Someone cheered", null).Viewer);
        // The made-up lines in the Chat settings preview open nothing.
        var sample = Line("Mia subscribed", Make.Viewer("mia"));
        sample.IsSample = true;
        Assert.Null(sample.Viewer);
    }

    [Fact]
    public async Task Messages_come_from_chat_and_history_once_each_for_this_viewer_on_this_platform()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var old = DateTimeOffset.UtcNow.AddDays(-3);
            host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", "chat", "from last week", at: old);
            host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", "command", "!coins", at: old);
            host.ViewerHistory.Record("youtube", "id-bo", "bo", "Bo", "chat", "another Bo", at: old);
            await Say(shell, session, Make.Chat("bo", "gg"));
            await Say(shell, session, Make.Chat("ava", "not mine"));
            var line = await Say(shell, session, Make.Chat("bo", "gg"));   // saying the same thing twice is two messages
            await PresentationTests.Until(() => host.ViewerHistory.Entries(new("twitch", "id-bo")).Count(e => e.Kind == "chat") == 3);

            var card = Open(shell, line);
            Assert.Equal(new[] { "gg", "gg", "from last week" }, card.Messages.Select(m => m.Line.Text));
            Assert.Equal(new[] { true, true, false }, card.Messages.Select(m => m.InChat));

            // Clearing the view does not lose them, and does not double them.
            shell.Chat.PageMenu().Click("Clear the view");
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 0);
            card.LoadMessages();
            Assert.Equal(new[] { true, true, false }, card.Messages.Select(m => m.InChat));

            // Right-click: old lines can be copied, not deleted.
            var menu = card.MenuFor(card.Messages[2])!;
            Assert.Equal("Copy message", Assert.Single(menu).Header);
            menu.Click("Copy message");
            Assert.Equal("from last week", ui.Clipboard);

            // Each row keeps the clock. The date is named once, on the first message of that day.
            Assert.All(card.Messages, m => Assert.DoesNotContain("Dec", m.When));
            Assert.All(card.Messages, m => Assert.Matches(@"^\d{2}:\d{2}$", m.When));
            Assert.Equal("Today", card.Messages[0].Day);
            Assert.Equal("", card.Messages[1].Day);
            Assert.True(card.Messages[2].HasDay);
            Assert.NotEqual("Today", card.Messages[2].Day);
            Assert.Equal(old.ToLocalTime().ToString("MMM d yyyy", System.Globalization.CultureInfo.InvariantCulture) + " " + card.Messages[2].When, card.Messages[2].WhenTip);
        }
    }

    [Fact]
    public void Card_times_stay_a_clock_and_the_day_is_named_once()
    {
        var at = new DateTimeOffset(new DateTime(2026, 12, 26, 20, 53, 0, DateTimeKind.Local));
        var today = new DateTime(2026, 12, 27);
        Assert.Equal("20:53", ViewerCard.Clock(at, new ChatLookSettings { TimeStamps = "off" }));
        Assert.Equal("20:53", ViewerCard.Clock(at, new ChatLookSettings { TimeStamps = "24h" }));
        Assert.Equal("8:53 PM", ViewerCard.Clock(at, new ChatLookSettings { TimeStamps = "12h" }));
        Assert.Equal("Dec 26 2026 20:53", ViewerCard.WhenTip(at, new ChatLookSettings { TimeStamps = "24h" }));
        Assert.Equal("Today", ViewerCard.DayLabel(today, today));
        Assert.Equal("Yesterday", ViewerCard.DayLabel(today.AddDays(-1), today));
        Assert.Equal("Dec 24", ViewerCard.DayLabel(new DateTime(2026, 12, 24), today));
        Assert.Equal("Dec 24 2025", ViewerCard.DayLabel(new DateTime(2025, 12, 24), today));
        Assert.Equal(40, ViewerCard.TimeWidth(new ChatLookSettings { TimeStamps = "24h" }));
        Assert.Equal(60, ViewerCard.TimeWidth(new ChatLookSettings { TimeStamps = "12h" }));
    }

    [Fact]
    public async Task A_new_line_lands_on_top_and_a_removed_one_is_crossed_out()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var calls = Record(session.Host.Twitch);
            var card = Open(shell, await Say(shell, session, Make.Chat("bo", "one")));
            await Say(shell, session, Make.Chat("ava", "someone else"));
            var two = Make.Chat("bo", "two");
            await Say(shell, session, two);
            Assert.Equal(new[] { "two", "one" }, card.Messages.Select(m => m.Line.Text));

            card.MenuFor(card.Messages[0])!.Click("Delete message");
            await PresentationTests.Until(() => calls.Any(c => c.Kind.Contains("delete")));
            await session.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = two.Id } });
            await PresentationTests.Until(() => card.Messages[0].Line.IsDeleted);
            Assert.False(card.Messages[1].Line.IsDeleted);
        }
    }

    [Fact]
    public async Task Stats_are_the_profiles_own_numbers()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", "cheer", "", 500);
            var line = await Say(shell, session, Make.Chat("bo", "hello there"));
            await PresentationTests.Until(() => session.Host.ViewerHistory.Find(new("twitch", "id-bo"))?.Messages == 1);
            var card = Open(shell, line);
            card.Tab = ViewerCard.StatsTab;
            string Flat(IEnumerable<StatSection> all) => string.Join("\n", all.SelectMany(s => s.Tiles.Select(t => $"{s.Title}/{t.Title}={t.Value} ({t.Note})")));
            Assert.Contains("500", Flat(card.Sections));
            // Points for chatting arrive a moment after the message, so this also shows the open card keeps up.
            await PresentationTests.Until(() => card.Sections.Any(s => s.Tiles.Any(t => t.Note?.Contains("earned") == true))
                && Flat(new ViewerProfilePage(session, ui, card.Key).Sections) == Flat(card.Sections));

            card.OpenProfile.Execute(null);
            Assert.Contains("Cuetra: Bo", ui.Windows);
        }
    }

    [Fact]
    public async Task Quick_actions_for_viewers_run_for_the_viewer_on_the_card()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var line = await Say(shell, session, Make.Chat("bo", "hi"));
            var card = Open(shell, line);
            Assert.False(card.HasQuickActions);

            host.Store.Save(new Recipe
            {
                Id = "hug", Name = "Hug",
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "Hug them", Color = "#E0399F" },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "Hug later", Collapse = true },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Not here" },
                },
                Steps = { Make.Step("log", ("message", "hugging %targetUserName%")) },
            });
            host.ReloadRecipes();
            shell.Chat.OpenViewer.Execute(line);
            card = shell.Chat.Card!;
            var hug = Assert.Single(card.QuickActions);
            Assert.Equal(("Hug them", "#E0399F"), (hug.Label, hug.Color));
            Assert.Equal("Hug later", Assert.Single(card.ListMenu("card-quick")!).Header);
            hug.Run.Execute(null);
            await PresentationTests.Until(() => card.Result is not null);
            Assert.Equal("Ran Hug them.", card.Result);
            Assert.True(Make.HasActivity(host.Activity, "hugging bo"));
        }
    }

    [Fact]
    public async Task Bans_and_timeouts_reach_twitch_with_the_right_viewer_and_seconds()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var calls = Record(session.Host.Twitch);
            var card = Open(shell, await Say(shell, session, Make.Chat("bo", "spam")));
            Assert.Null(card.ModerationNote);
            Assert.Equal(new[] { 1, 30, 60, 600, 1800, 3600, 14400, 43200, 86400, 604800, 1209600 }, card.Timeouts.Select(t => t.Seconds));
            Assert.Equal(new[] { "1s", "30s", "60s", "10m", "30m", "1h", "4h", "12h", "1d", "7d", "14d" }, card.Timeouts.Select(t => t.Label));

            await Run(card.Timeouts[3].Run, () => card.Result is not null);
            Assert.Equal("Bo is timed out for 10 minutes.", card.Result);
            var timeout = Assert.Single(Only(calls, "twitch.timeout"));
            Assert.Equal(("bo", "600"), (timeout.Args["user"], timeout.Args["seconds"]));

            await Run(card.Ban, () => card.Result == "Bo is banned.");
            Assert.Equal("bo", Assert.Single(Only(calls, "twitch.ban")).Args["user"]);
            await Run(card.Unban, () => card.Result == "Bo can chat again.");
            Assert.Single(Only(calls, "twitch.unban"));

            card.ListMenu("card-shield")!.Click("Make VIP");
            await PresentationTests.Until(() => card.Result == "Bo is a VIP now.");
            Assert.Equal("add", Assert.Single(Only(calls, "twitch.vip")).Args["action"]);
        }
    }

    [Fact]
    public async Task A_refused_ban_says_why_on_the_card_and_in_Activity()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Twitch.Execute = (kind, _, _) => kind == "twitch.ban"
                ? throw new StepException("Twitch said no: that viewer is a moderator.")
                : Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
            var card = Open(shell, await Say(shell, session, Make.Chat("bo", "spam")));
            await Run(card.Ban, () => card.Error is not null);
            Assert.Null(card.Result);
            Assert.Contains("that viewer is a moderator", card.Error);
            Assert.True(Make.HasActivity(session.Host.Activity, "that viewer is a moderator"));
        }
    }

    [Fact]
    public async Task YouTube_and_Kick_offer_only_what_they_can_do()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var youtube = Record(session.Host.YouTube);
            var kick = Record(session.Host.Kick);
            // A YouTube name can have spaces, so the ban goes by channel id.
            var card = Open(shell, await Say(shell, session, Make.Chat("x", "hi") with { Platform = "youtube", Author = On("youtube", "UCabc123", "Priya Plays Games", "Priya Plays Games") }));
            Assert.Equal(86400, card.Timeouts[^1].Seconds);
            Assert.False(card.CanUnban);
            Assert.False(card.HasShield);
            Assert.Null(card.TwitchCardUrl);
            Assert.Equal("https://www.youtube.com/channel/UCabc123", card.ChannelUrl);
            await Run(card.Ban, () => card.Result is not null);
            Assert.Equal("UCabc123", Assert.Single(youtube).Args["user"]);

            card = Open(shell, await Say(shell, session, Make.Chat("dex", "hi") with { Platform = "kick", Author = On("kick", "777", "dex_k", "Dex_K") }));
            Assert.Equal((60, 604800, "1m"), (card.Timeouts[0].Seconds, card.Timeouts[^1].Seconds, card.Timeouts[0].Label));
            Assert.True(card.CanUnban);
            Assert.False(card.HasShield);
            await Run(card.Timeouts[1].Run, () => card.Result is not null);
            var timeout = Assert.Single(kick);
            Assert.Equal(("kick.timeout", "777", "10"), (timeout.Kind, timeout.Args["user"], timeout.Args["minutes"]));
        }
    }

    [Fact]
    public async Task Your_own_account_and_simulated_viewers_have_no_moderation()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var calls = Record(session.Host.Twitch);
            var me = Open(shell, await Say(shell, session, Make.Chat("streamer", "hi all", "broadcaster")));
            Assert.True(me.IsSelf);
            Assert.False(me.CanModerate);
            Assert.Empty(me.Timeouts);
            Assert.Contains("your own account", me.ModerationNote);
            // The lookup for your own card can still be in flight. Wait for it before the next card.
            await PresentationTests.Until(() => !me.IsLooking);

            lock (calls) calls.Clear();
            var fake = Open(shell, await Say(shell, session, Make.Chat("bo", "pretend") with { Simulated = true }));
            Assert.True(fake.IsSimulated);
            Assert.False(fake.CanModerate);
            Assert.Null(fake.ChannelUrl);
            Assert.Contains("simulated", fake.ModerationNote);
            Assert.Null(fake.ListMenu("card-shield"));
            Assert.Empty(calls);   // nobody to look up either
        }
    }

    [Fact]
    public async Task Without_a_sign_in_the_card_says_where_to_sign_in()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var card = Open(shell, await Say(shell, session, Make.Chat("bo", "hi")));
            Assert.False(card.CanModerate);
            Assert.Equal("To ban or time out here, sign in on Connections > Twitch.", card.ModerationNote);
            Assert.Contains("Sign in on Connections > Twitch", card.DetailsNote);
            Assert.False(card.IsLooking);
            Assert.Null(card.LookupError);
        }
    }

    [Fact]
    public async Task Details_come_from_twitch_once_and_say_what_it_would_not_tell()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var calls = Record(session.Host.Twitch, (kind, _) => kind == "twitch.follow-age" ? new() { ["followedAt"] = "2024-02-01T00:00:00Z" } : new()
            {
                ["targetCreatedAt"] = "2019-03-04T10:00:00Z", ["targetType"] = "affiliate", ["targetDescription"] = "Speedruns", ["targetProfileImage"] = "https://example.com/bo.png",
                ["targetIsFollowing"] = "true", ["targetIsSubscribed"] = "true", ["targetSubscriptionTier"] = "2000", ["targetNotChecked"] = "VIP",
            });
            var line = await Say(shell, session, Make.Chat("bo", "hi"));
            var card = Open(shell, line);
            await PresentationTests.Until(() => !card.IsLooking && card.Details.Any(x => x.Title == "Following since"));
            string Of(string title) => card.Details.Single(x => x.Title == title).Value;
            Assert.Contains("ago", Of("Account created"));
            Assert.Contains("ago", Of("Following since"));
            Assert.Equal(("Tier 2", "Speedruns", "Affiliate"), (Of("Subscription"), Of("About them"), Of("Channel")));
            Assert.Contains(card.Chips, c => c.Text == "Subscriber, Tier 2");
            Assert.Contains(card.Chips, c => c.Text == "Follower");
            Assert.Equal("https://example.com/bo.png", card.PictureUrl);
            Assert.Contains("would not let Cuetra check: VIP", card.DetailsNote);
            card.Details.Single(x => x.CanCopy).Copy!.Execute(null);
            Assert.Equal("id-bo", ui.Clipboard);

            // Opening it again within a few minutes does not ask Twitch again.
            var again = Open(shell, line);
            await PresentationTests.Until(() => !again.IsLooking && again.PictureUrl is not null);
            Assert.Single(Only(calls, "twitch.user-info"));
        }
    }

    [Fact]
    public async Task A_failed_lookup_shows_on_the_card_and_in_Activity_and_can_be_tried_again()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var broken = true;
            session.Host.Twitch.Execute = (_, _, _) => broken ? throw new StepException("Twitch is having a bad day.")
                : Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["targetType"] = "partner" });
            var card = Open(shell, await Say(shell, session, Make.Chat("bo", "hi")));
            await PresentationTests.Until(() => card.LookupError is not null && !card.IsLooking);
            Assert.Equal("Twitch is having a bad day.", card.LookupError);
            Assert.True(Make.HasActivity(session.Host.Activity, "could not look up Bo on Twitch: Twitch is having a bad day."));
            Assert.Single(card.Messages);   // the rest of the card works

            broken = false;
            card.LookAgain.Execute(null);
            await PresentationTests.Until(() => card.Chips.Any(c => c.Text == "Partner"));
            Assert.Null(card.LookupError);
        }
    }

    [Fact]
    public async Task A_slow_answer_never_lands_on_the_next_viewers_card()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var slow = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Host.Twitch.Execute = (_, args, _) => args["user"] == "bo" ? slow.Task
                : Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["targetDescription"] = "I am Ava" });
            var bo = Open(shell, await Say(shell, session, Make.Chat("bo", "hi")));
            Assert.True(bo.IsLooking);
            Assert.Single(bo.Messages);   // open and usable while Twitch thinks
            var ava = Open(shell, await Say(shell, session, Make.Chat("ava", "hey")));
            await PresentationTests.Until(() => !ava.IsLooking);

            slow.SetResult(new Dictionary<string, string> { ["targetDescription"] = "I am Bo", ["targetType"] = "partner" });
            await Task.Delay(150);
            Assert.Same(ava, shell.Chat.Card);
            Assert.Equal("I am Ava", ava.Details.Single(x => x.Title == "About them").Value);
            Assert.DoesNotContain(ava.Chips, c => c.Text == "Partner");
            Assert.DoesNotContain(bo.Details, x => x.Title == "About them");   // the closed card stays as it was
        }
    }
}
