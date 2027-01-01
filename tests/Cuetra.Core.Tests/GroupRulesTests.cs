using System.Diagnostics;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class GroupRulesTests
{
    static GroupRule AtLeast(string stat, double value) => new(stat, RuleIs.AtLeast, value);
    static GroupRule AtMost(string stat, double value) => new(stat, RuleIs.AtMost, value);

    /// <summary>A host on a test clock, so nothing is checked unless a test says so, with a group called Regulars.</summary>
    static ShowHost Host(TempUserData d, ManualTime? time = null)
    {
        var host = new ShowHost(d.Paths, time ?? new ManualTime(), writeLogFiles: false);
        host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        if (host.Groups.Find("Regulars") is null) host.Groups.Create("Regulars");
        return host;
    }

    static string[] In(ShowHost host, string group = "Regulars") => host.Groups.MembersOf(group).Select(m => m.Login).OrderBy(l => l).ToArray();
    static void Watch(ShowHost host, string login, double hours) => host.WatchTime.Add("twitch", "id-" + login, login, (long)(hours * 3600));
    static Task Say(ShowHost host, string login, params string[] roles) => host.Chat.IngestAsync(Make.Chat(login, "hi", roles));
    static string GroupsFile(TempUserData d) => Path.Combine(d.Paths.Groups, "groups.json");

    [Fact]
    public async Task A_viewer_joins_when_every_rule_matches_and_leaves_when_one_stops()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        Watch(host, "ava", 12); Watch(host, "bo", 12); Watch(host, "cy", 2);
        host.Points.Add(new("twitch", "id-ava"), "coins", 500, "test", "ava");
        host.Points.Add(new("twitch", "id-cy"), "coins", 500, "test", "cy");

        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10), AtLeast("balance:coins", 100) });
        Assert.Equal(new[] { "ava" }, In(host));                     // bo has no coins, cy has not watched enough
        Assert.True(host.Groups.IsIn(Make.Viewer("ava"), "regulars"));

        host.Points.Add(new("twitch", "id-bo"), "coins", 100, "test", "bo");
        host.Points.Set(new("twitch", "id-ava"), "coins", 99, "test", "ava");
        host.GroupRules.Check();
        Assert.Equal(new[] { "bo" }, In(host));
        Assert.True(Make.HasActivity(host.Activity, "Regulars, by its rules: bo joined. ava left."));
    }

    [Fact]
    public async Task Every_stat_reads_what_Cuetra_stored()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = Host(d, time);
        var ava = Make.Viewer("ava");
        ShowEvent Ev(string type, params (string, object?)[] data) => new() { Source = "twitch", Type = type, At = time.GetUtcNow(), Actor = ava, Text = "hi", Data = data.ToDictionary(x => x.Item1, x => x.Item2) };
        await host.Bus.PublishAsync(Ev(EventTypes.ChatMessage));
        time.Advance(TimeSpan.FromDays(40));
        await host.Bus.PublishAsync(Ev(EventTypes.ChatMessage));
        await host.Bus.PublishAsync(Ev(EventTypes.Resubscription, ("months", 7)));
        await host.Bus.PublishAsync(Ev("chat.cheer", ("bits", 250)));
        await host.Bus.PublishAsync(Ev(EventTypes.GiftSubscription, ("recipient", "bo")));
        time.Advance(TimeSpan.FromDays(3));
        Watch(host, "ava", 1.5);
        host.Points.Add(new("twitch", ava.UserId), "coins", 30, "test", "ava");

        var values = new Dictionary<string, double>
        {
            ["watch"] = 1.5, ["messages"] = 2, ["balance:coins"] = 30, ["subMonths"] = 7, ["daysActive"] = 2, ["firstSeen"] = 43, ["lastSeen"] = 3, ["bits"] = 250, ["gifts"] = 1,
        };
        Assert.Equal(host.GroupRules.Stats().Select(s => s.Key).Where(k => !k.StartsWith("balance:") || k == "balance:coins").OrderBy(k => k), values.Keys.OrderBy(k => k));
        var everyone = host.GroupRules.Everyone();
        foreach (var (stat, value) in values)
        {
            int Matching(GroupRule rule) => host.GroupRules.Preview("Regulars", new[] { rule }, everyone).Matching;
            Assert.True(Matching(AtLeast(stat, value)) == 1, stat);
            Assert.True(Matching(AtLeast(stat, value + 0.5)) == 0, stat);
            Assert.True(Matching(AtMost(stat, value + 0.01)) == 1, stat);
            Assert.True(Matching(AtMost(stat, value - 0.5)) == 0, stat);
        }
    }

    [Fact]
    public async Task Added_or_removed_by_hand_stays_that_way_through_checks_and_restarts()
    {
        using var d = new TempUserData();
        await using (var host = Host(d))
        {
            Watch(host, "ava", 12); Watch(host, "bo", 12);
            host.Groups.Add("Regulars", "twitch", null, "zoe");      // never watched: does not match
            host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
            Assert.Equal(new[] { "ava", "bo", "zoe" }, In(host));

            Assert.True(host.Groups.Remove("Regulars", "twitch", "ava"));
            Assert.False(host.Groups.Add("Regulars", "twitch", "id-bo", "bo"));   // already in it: now by hand
            host.WatchTime.Reset("twitch", "id-bo", "bo", streamOnly: false);
            host.GroupRules.Check();
            await Say(host, "ava");
            await Say(host, "bo");
            Assert.Equal(new[] { "bo", "zoe" }, In(host));
        }
        await using var again = Host(d);
        again.GroupRules.Check();
        Assert.Equal(new[] { "bo", "zoe" }, In(again));

        // Adding her again by hand wins over having been removed.
        again.Groups.Add("Regulars", "twitch", null, "ava");
        again.GroupRules.Check();
        Assert.Equal(new[] { "ava", "bo", "zoe" }, In(again));
        // Handing bo back to the rules takes him out: he no longer matches.
        again.GroupRules.LetRulesDecide("Regulars", "twitch", "id-bo");
        Assert.Equal(new[] { "ava", "zoe" }, In(again));
    }

    [Fact]
    public async Task Removed_by_name_before_chatting_still_keeps_them_out_once_the_id_is_known()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        host.GroupRules.Save("Regulars", new[] { AtLeast("messages", 1) });
        host.Groups.Add("Regulars", "twitch", null, "ava");
        host.Groups.Remove("Regulars", "twitch", "ava");
        await Say(host, "ava");
        host.GroupRules.Check();
        Assert.Empty(In(host));
        Assert.Equal("id-ava", host.Groups.Find("Regulars")!.KeptOut!.Single().UserId);
    }

    [Fact]
    public async Task Clearing_a_group_keeps_everyone_out_until_you_let_the_rules_add_them_again()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        Watch(host, "ava", 12); Watch(host, "bo", 12);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        Assert.Equal(2, host.Groups.Clear("Regulars"));
        host.GroupRules.Check();
        Assert.Empty(In(host));
        Assert.True(Make.HasActivity(host.Activity, "Its rules will not put them back"));
        host.GroupRules.LetRulesDecideAboutRemoved("Regulars");
        Assert.Equal(new[] { "ava", "bo" }, In(host));
    }

    [Fact]
    public async Task Turning_rules_off_leaves_everyone_in_and_remembers_who_was_removed()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        Watch(host, "ava", 12); Watch(host, "bo", 12);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        host.Groups.Remove("Regulars", "twitch", "bo");
        host.GroupRules.Save("Regulars", Array.Empty<GroupRule>());
        host.WatchTime.ResetAll();
        host.GroupRules.Check();
        Assert.Equal(new[] { "ava" }, In(host));
        Watch(host, "bo", 12);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        Assert.Empty(In(host));                                       // ava has no watch time now, bo was removed by hand
    }

    [Fact]
    public async Task Groups_from_before_rules_load_the_same_and_are_saved_the_same()
    {
        using var d = new TempUserData();
        const string before = """
            [
              { "name": "Regulars", "members": [ { "platform": "twitch", "userId": "1", "login": "ava" }, { "platform": "twitch", "userId": "", "login": "bo" } ] },
              { "name": "Friends", "members": [] }
            ]
            """;
        AtomicFile.WriteAllText(GroupsFile(d), before);
        await using var host = Host(d);
        Assert.Equal(new[] { "ava", "bo" }, In(host));
        Assert.Null(host.Groups.Find("Regulars")!.Rules);
        Watch(host, "cy", 100);
        host.GroupRules.Check();
        host.Groups.Create("New");
        host.Groups.Delete("New");                                    // saves the file
        using var was = JsonDocument.Parse(before);
        using var now = JsonDocument.Parse(File.ReadAllText(GroupsFile(d)));
        Assert.Equal(JsonSerializer.Serialize(was), JsonSerializer.Serialize(now));

        // Everyone from before counts as added by hand, so new rules do not take them out.
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        Assert.Equal(new[] { "ava", "bo", "cy" }, In(host));
    }

    [Fact]
    public async Task A_rule_that_cannot_be_checked_moves_nobody_and_says_so_once()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        host.Points.Add(new("twitch", "id-ava"), "coins", 500, "test", "ava");
        host.GroupRules.Save("Regulars", new[] { AtLeast("balance:coins", 100) });
        Assert.Equal(new[] { "ava" }, In(host));

        var currencies = Path.Combine(d.Paths.Currencies, "currencies.json");
        var saved = File.ReadAllText(currencies);
        AtomicFile.WriteAllText(currencies, "[]");
        host.Points.ReloadCurrencies();
        host.GroupRules.Check();
        host.GroupRules.Check();
        Assert.Equal(new[] { "ava" }, In(host));
        Assert.Single(host.Activity.Snapshot(), e => e.Message.Contains("The rules of Regulars are paused"));
        Assert.Contains("coins", host.GroupRules.ProblemOf(host.Groups.Find("Regulars")!));
        Assert.Throws<ArgumentException>(() => host.GroupRules.Save("Regulars", new[] { AtLeast("balance:coins", 1) }));

        AtomicFile.WriteAllText(currencies, saved);
        host.Points.ReloadCurrencies();
        host.GroupRules.Check();
        Assert.True(Make.HasActivity(host.Activity, "The rules of Regulars work again"));
    }

    [Fact]
    public async Task Watch_time_that_cannot_be_read_does_not_empty_a_group()
    {
        using var d = new TempUserData();
        await using (var host = Host(d))
        {
            Watch(host, "ava", 12);
            host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        }
        File.WriteAllText(Path.Combine(d.Paths.Services, "watchtime.json"), "{ broken");
        await using var again = Host(d);
        again.GroupRules.Check();
        Assert.Equal(new[] { "ava" }, In(again));
        Assert.True(Make.HasActivity(again.Activity, "Watch time could not be read"));
    }

    [Fact]
    public async Task You_bots_and_names_left_out_of_watch_time_never_join_by_rule()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        host.WatchTime.OwnLogins.Add("me");
        host.GroupRules.Save("Regulars", new[] { AtLeast("messages", 1) });
        await Say(host, "me");
        await Say(host, "streamer", Roles.Broadcaster);
        await Say(host, "nightbot");
        await Say(host, "ava");
        host.GroupRules.Check();
        Assert.Equal(new[] { "ava" }, In(host));
    }

    [Fact]
    public async Task The_message_that_qualifies_a_viewer_already_finds_them_in_the_group()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "vip", Name = "vip", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "hi" } },
                Steps = { new Step { Kind = "group.if", Args = { ["group"] = "Regulars" }, Then = new() { Make.Step("chat.send", ("text", "hello regular")) }, Else = new() { Make.Step("chat.send", ("text", "not yet")) } } },
            },
        });
        host.GroupRules.Save("Regulars", new[] { AtLeast("messages", 2) });
        await host.Chat.IngestAsync(Make.Chat("ava", "hi")); await host.Runtime.DrainAsync();
        await host.Chat.IngestAsync(Make.Chat("ava", "hi")); await host.Runtime.DrainAsync();
        Assert.Equal(new[] { "not yet", "hello regular" }, twitch.Sent.Select(s => s.Text).ToArray());

        await host.SimulateChatAsync("fake", "hi");                    // simulations never fill groups
        await host.SimulateChatAsync("fake", "hi");
        Assert.Equal(new[] { "ava" }, In(host));
    }

    [Fact]
    public async Task Many_joining_at_once_are_one_trigger_with_all_of_them_counted()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        var seen = new List<ShowEvent>();
        using var sub = host.Bus.Subscribe("test", (ev, _) => { if (ev.Type.StartsWith("groups.")) lock (seen) seen.Add(ev); return Task.CompletedTask; });
        for (var i = 0; i < 150; i++) Watch(host, $"viewer{i}", 12);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        await Until(() => { lock (seen) return seen.Count > 0; });
        var added = Assert.Single(seen);
        Assert.Equal("groups.users-added", added.Type);
        Assert.Equal(150, added.Data["group.user.count"]);
        Assert.StartsWith("viewer", (string)added.Data["group.user0.userName"]!);
        Assert.StartsWith("id-viewer", (string)added.Data["group.user99.userId"]!);
        Assert.False(added.Data.ContainsKey("group.user100.userName"));

        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 100) });
        await Until(() => { lock (seen) return seen.Count == 2; });
        Assert.Equal("groups.users-removed", seen[1].Type);
    }

    [Fact]
    public async Task The_preview_says_exactly_what_saving_then_does()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        foreach (var (login, hours) in new[] { ("joins", 12.0), ("stays", 12), ("leaves", 7), ("byhand", 12), ("out", 12), ("nobody", 1) }) Watch(host, login, hours);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 5) });
        host.Groups.Remove("Regulars", "twitch", "out");
        host.Groups.Add("Regulars", "twitch", "id-byhand", "byhand");
        host.Groups.Remove("Regulars", "twitch", "joins");
        host.GroupRules.LetRulesDecideAboutRemoved("Regulars");
        host.Groups.Remove("Regulars", "twitch", "out");
        host.Groups.Add("Regulars", "twitch", null, "always");
        Watch(host, "late", 11);

        var rules = new[] { AtLeast("watch", 10) };
        var preview = host.GroupRules.Preview("Regulars", rules, host.GroupRules.Everyone());
        string[] Of(RuleFate fate) => preview.Rows.Where(r => r.Fate == fate).Select(r => r.Viewer.Name).ToArray();
        Assert.Equal(new[] { "late" }, Of(RuleFate.Joins));
        Assert.Equal(new[] { "leaves" }, Of(RuleFate.Leaves));
        Assert.Equal(new[] { "joins", "stays" }, Of(RuleFate.Stays));
        Assert.Equal(new[] { "byhand" }, Of(RuleFate.ByHand));
        Assert.Equal(new[] { "out" }, Of(RuleFate.KeptOut));
        Assert.Equal("7h watched", preview.Rows.Single(r => r.Fate == RuleFate.Leaves).Numbers);
        Assert.DoesNotContain("late", In(host));                       // looking changes nothing

        host.GroupRules.Save("Regulars", rules);
        Assert.Equal(new[] { "always", "byhand", "joins", "late", "stays" }, In(host));
    }

    [Fact]
    public async Task Someone_first_known_by_name_is_one_viewer_once_they_chat()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        host.WatchTime.Add("twitch", null, "ava", 12 * 3600);
        host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
        Assert.Equal(new[] { "ava" }, In(host));
        await Say(host, "ava");
        host.GroupRules.Check();
        var ava = Assert.Single(host.Groups.MembersOf("Regulars"));
        Assert.Equal(("id-ava", true), (ava.UserId, ava.ByRule));
        // Someone else who takes over the name later is not her.
        Assert.False(host.Groups.IsIn(new Actor("twitch", "id-other", "ava", "ava", Array.Empty<string>()), "Regulars"));
    }

    [Fact]
    public async Task The_running_app_checks_everyone_when_it_starts()
    {
        using var d = new TempUserData();
        await using (var host = Host(d))
        {
            host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
            Watch(host, "ava", 12);
            Assert.Empty(In(host));
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        await Until(() => again.Groups.MembersOf("Regulars").Count == 1);
    }

    /// <summary>Timed on the clock, so it runs alone, after the tests that run side by side.</summary>
    [Collection(SpeedChecks.Name)]
    public class Speed
    {
        /// <summary>
        /// Ten thousand viewers. The limits are far above what it takes (about 20 ms a check and a few millionths of a second a lookup) so a slow
        /// test machine passes, and far below what reading every member for every viewer would take.
        /// </summary>
        [Fact]
        public async Task Ten_thousand_viewers_stay_cheap()
        {
            using var d = new TempUserData();
            const int viewers = 10_000;
            AtomicFile.WriteJson(Path.Combine(d.Paths.Services, "watchtime.json"), new
            {
                Viewers = Enumerable.Range(0, viewers).Select(i => new WatchViewer { UserId = "id-v" + i, Login = "v" + i, Name = "V" + i, TotalSeconds = i % 2 == 0 ? 40_000 : 60 }).ToList(),
            });
            Directory.CreateDirectory(Path.Combine(d.Paths.Root, ViewerHistory.FolderName));
            AtomicFile.WriteJson(Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "viewers.json"), new
            {
                ThroughSeq = 0, Filled = true,
                Viewers = Enumerable.Range(0, viewers).Select(i => new ViewerStats { UserId = "id-v" + i, Login = "v" + i, Name = "V" + i, Messages = 50 }).ToList(),
            });
            await using var host = Host(d);
            host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10), AtLeast("messages", 20) });
            Assert.Equal(viewers / 2, In(host).Length);

            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 10; i++) host.GroupRules.Check();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"10 checks of everyone took {clock.ElapsedMilliseconds} ms");

            // One chat line looks at one viewer, and asking who is in the group does not read the group.
            clock.Restart();
            for (var i = 0; i < viewers; i++) Assert.Equal(i % 2 == 0, host.Groups.IsIn(Make.Viewer("v" + i), "Regulars"));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{viewers} lookups took {clock.ElapsedMilliseconds} ms");
            var saved = File.GetLastWriteTimeUtc(GroupsFile(d));
            await Say(host, "v0");
            await Say(host, "v1");
            Assert.Equal(saved, File.GetLastWriteTimeUtc(GroupsFile(d)));  // nobody moved, so nothing is written
        }
    }

    [Fact]
    public async Task Rules_dialog_previews_as_you_type_and_saves()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Groups.Create("Regulars");
            Watch(host, "ava", 12); Watch(host, "bo", 3);
            var page = (ViewerGroupsViewModel)shell.Find("Viewer Groups").Page;
            page.Selected = page.Groups.Single(g => g.Name == "Everyone");
            Assert.False(page.EditRules.CanExecute(null));
            page.Selected = page.Groups.Single(g => g.Name == "Regulars");
            Assert.StartsWith("No rules", page.RulesText);

            ui.Answers.Enqueue(dlg =>
            {
                var rules = (GroupRulesDialog)dlg;
                Assert.Equal("hours", rules.Rules.Single().Unit);
                Assert.Equal("1 viewer matches. 1 joins.", rules.Summary);
                rules.Rules[0].Value = "3";
                Assert.Equal(new[] { "ava", "bo" }, rules.Preview.Select(p => p.Name).ToArray());
                rules.Rules[0].Value = "lots";
                Assert.Empty(rules.Preview);
                rules.Ok.Execute(null);
                Assert.False(rules.Accepted);
                Assert.Equal("Type a number for Watch time, like 10.", rules.Error);
                rules.Rules[0].Value = "3";
                rules.AddRule.Execute(null);
                rules.Rules[1].Stat = "firstSeen";
                rules.RemoveRule.Execute(rules.Rules[1]);
                Assert.Empty(host.Groups.MembersOf("Regulars"));       // nothing happens before Save
                rules.Ok.Execute(null);
                Assert.True(rules.Accepted);
            });
            page.EditRules.Execute(null);
            await Until(() => page.Members.Count == 2);
            Assert.Equal("Joins by rule: Watch time at least 3 hours.", page.RulesText);
            Assert.All(page.Members, m => Assert.Equal("By rule", m.Added));

            MenuEntry Pick(object row, string start) => page.MenuFor(row)!.Single(m => m.Header.StartsWith(start));
            Pick(page.Members.Single(m => m.Login == "bo"), "Always keep").Command!.Execute(null);
            await Until(() => page.Members.Single(m => m.Login == "bo").Added == "By hand");
            Pick(page.Members.Single(m => m.Login == "ava"), "Take ava out").Command!.Execute(null);
            await Until(() => page.Members.Count == 1);
            Pick(page.Groups.Single(g => g.Name == "Regulars"), "Let rules add removed viewers (1)").Command!.Execute(null);
            await Until(() => page.Members.Count == 2);

            ui.Answers.Enqueue(dlg =>
            {
                var rules = (GroupRulesDialog)dlg;
                rules.Rules[0].Value = "50";
                Assert.Equal("Nobody matches yet. 1 no longer matches and leaves.", rules.Summary);
                rules.RemoveRule.Execute(rules.Rules[0]);
                Assert.StartsWith("No rules", rules.Summary);
                rules.Ok.Execute(null);
            });
            page.EditRules.Execute(null);
            await Until(() => page.RulesText.StartsWith("No rules"));
            Assert.Equal(2, page.Members.Count);
        }
    }

    [Fact]
    public async Task Viewers_joining_by_rule_do_not_reload_the_spam_filter_page()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Groups.Create("Regulars");
            var spam = (SpamFilterViewModel)shell.Find("Spam filter").Page;
            var open = spam.Rules.First();
            Watch(host, "ava", 12);
            host.GroupRules.Save("Regulars", new[] { AtLeast("watch", 10) });
            Assert.Same(open, spam.Rules.First());
            host.Groups.Create("Friends");
            await Until(() => !ReferenceEquals(open, spam.Rules.First()));
        }
    }
}
