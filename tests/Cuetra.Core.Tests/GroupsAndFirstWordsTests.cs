using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class ViewerGroupTests
{
    [Fact]
    public async Task Custom_groups_by_login_learn_ids_and_survive_restart()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.Groups.Create("Regulars");
            Assert.Throws<ArgumentException>(() => host.Groups.Create("regulars"));
            Assert.Throws<ArgumentException>(() => host.Groups.Create("Moderators"));
            host.Groups.Add("Regulars", "twitch", null, "@Alice");
            Assert.Throws<ArgumentException>(() => host.Groups.Add("Everyone", "twitch", null, "bob"));

            var alice = new Actor("twitch", "id-alice", "alice", "Alice", Array.Empty<string>());
            Assert.True(host.Groups.IsIn(alice, "Regulars"));
            Assert.Equal(new[] { "Regulars", "Everyone" }, host.Groups.GroupsOf(alice).ToArray());

            await host.Chat.IngestAsync(Make.Chat("alice", "hi"));      // fills in her id
            Assert.Equal("id-alice", host.Groups.Find("Regulars")!.Members.Single().UserId);

            var mod = new Actor("twitch", "id-m", "m", "M", new[] { Roles.Moderator });
            Assert.True(host.Groups.IsIn(mod, "Moderators"));
            Assert.False(host.Groups.IsIn(mod, "VIPs"));
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal("alice", again.Groups.Find("Regulars")!.Members.Single().Login);
    }
}

public class FirstWordsServiceTests
{
    static Recipe Welcome() => new()
    {
        Id = "welcome", Name = "welcome",
        Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.FirstWords } },
        Steps = { Make.Step("chat.send", ("text", "Welcome %user% (%firstWordsGroup%)")) },
    };

    [Fact]
    public async Task Rules_decide_per_group_and_greetings_need_no_recipe()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { Welcome() });
        host.Groups.Create("Regulars");
        host.Groups.Add("Regulars", "twitch", null, "alice");
        host.FirstWords.Save(new FirstWordsSettings
        {
            Rules =
            {
                new FirstWordsRule { Group = "Moderators", Action = FirstWordsAction.Skip },
                new FirstWordsRule { Group = "Regulars", Greeting = "Hey %user%, the regular!" },
                new FirstWordsRule { Group = "Everyone" },
            },
        });

        async Task Say(string who, string text, params string[] roles) { await host.Chat.IngestAsync(Make.Chat(who, text, roles)); await host.Runtime.DrainAsync(); }
        await Say("alice", "hi");
        await Say("mo", "hello", Roles.Moderator);
        await Say("bob", "yo");

        var sent = twitch.Sent.Select(s => s.Text).ToList();
        Assert.Contains("Welcome Alice (Regulars)", sent);
        Assert.Contains("Hey Alice, the regular!", sent);
        Assert.Contains("Welcome Bob (Everyone)", sent);
        Assert.DoesNotContain(sent, t => t.Contains("Mo"));
        Assert.Equal(3, host.FirstWords.Count);
        Assert.Equal("Skipped", host.FirstWords.Spoken().Single(v => v.Name == "Mo").Fired ? "Greeted" : "Skipped");

        host.FirstWords.Forget("twitch", "id-bob");
        await Say("bob", "back");
        Assert.Equal("Welcome Bob (Everyone)", twitch.Sent.Last().Text);
    }

    [Fact]
    public async Task Turned_off_or_other_platform_means_no_first_words()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { Welcome() });

        host.FirstWords.Save(new FirstWordsSettings { Platforms = new() { "youtube" } });
        await host.Chat.IngestAsync(Make.Chat("alice", "hi"));
        await host.Runtime.DrainAsync();
        host.FirstWords.Save(new FirstWordsSettings { Enabled = false });
        await host.Chat.IngestAsync(Make.Chat("bob", "hi"));
        await host.Runtime.DrainAsync();
        Assert.Empty(twitch.Sent);
    }

    [Fact]
    public async Task First_words_and_groups_pages()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var groups = (ViewerGroupsViewModel)shell.Find("Viewer Groups").Page;
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Regulars"; dlg.Ok.Execute(null); });
            groups.NewGroup.Execute(null);
            Assert.Equal("Regulars", groups.Selected!.Name);
            groups.NewMember = "alice";
            groups.AddMember.Execute(null);
            await Until(() => groups.Members.Count == 1);
            groups.Selected = groups.Groups.Single(g => g.Name == "Everyone");
            Assert.False(groups.AddMember.CanExecute(null));
            Assert.NotNull(groups.AutomaticNote);
            Assert.Empty(groups.Ways);

            // Moderators lists who Twitch says are mods, you first, and says how each one is in it.
            session.Host.Groups.SetRoleHolders("twitch", Roles.Broadcaster, [new GroupMember { UserId = "1", Login = "theredgear" }]);
            session.Host.Groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "50", Login = "CuetraBot" }, new GroupMember { UserId = "51", Login = "alice" }]);
            await Until(() => groups.Groups.Single(g => g.Name == "Moderators").Members == "3");
            groups.Selected = groups.Groups.Single(g => g.Name == "Moderators");
            Assert.Equal("From Twitch roles", groups.Selected.Section);
            Assert.Equal(["alice", "cuetrabot", "theredgear"], groups.Members.Select(m => m.Login).Order());
            Assert.Equal("Broadcaster", groups.Members.Single(m => m.Login == "theredgear").Added);
            Assert.Equal("Twitch list", groups.Members.Single(m => m.Login == "cuetrabot").Added);
            Assert.Equal("Moderators: 3 member(s)", groups.MembersTitle);
            Assert.True(groups.CanEditMembers);
            Assert.Equal(["You, the broadcaster", "Twitch's moderator list", "The mod badge on a chat line", "Rules", "Added by you or a recipe"], groups.Ways.Select(w => w.Title));

            // A friend who is not a mod on Twitch, by hand, and Alice kept out though Twitch still lists her.
            groups.NewMember = "gearfriend";
            groups.AddMember.Execute(null);
            await Until(() => groups.Members.Any(m => m.Login == "gearfriend"));
            Assert.Equal(("By hand", "not a mod on Twitch"), (groups.Members.Single(m => m.Login == "gearfriend").Added, groups.Members.Single(m => m.Login == "gearfriend").Note));
            groups.MenuFor(groups.Members.Single(m => m.Login == "alice"))!.Single(m => m.Header == "Take alice out of Moderators").Command!.Execute(null);
            await Until(() => groups.Members.All(m => m.Login != "alice"));
            groups.Filter = "out";
            var alice = Assert.Single(groups.Members);
            Assert.Equal(("Kept out", "still a mod on Twitch"), (alice.Added, alice.Note));
            Assert.Equal(["all", "twitch", "hand", "out"], groups.Filters.Select(f => f.Key));
            groups.MenuFor(alice)!.Single(m => m.Header == "Let alice back in").Command!.Execute(null);
            await Until(() => groups.Filter == "all" && groups.Members.Any(m => m.Login == "alice"));

            // Turning a way off moves its people out at once, and is saved.
            groups.Ways.Single(w => w.Title == "You, the broadcaster").On = false;
            await Until(() => groups.Members.All(m => m.Login != "theredgear"));
            Assert.False(session.Host.Groups.SettingsOf("Moderators")!.UseBroadcaster);

            var fw = shell.FirstWords;
            fw.AddRule.Execute(null);
            Assert.Equal(2, fw.Rules.Count);
            fw.Rules[0].Group = "Regulars";
            fw.Rules[0].Greeting = "Welcome back %user%";
            Assert.Equal("Welcome back %user%", session.Host.FirstWords.Settings.Rules[0].Greeting);
            fw.Platforms.Single().On = false;
            Assert.Empty(session.Host.FirstWords.Settings.Platforms!);   // all off: listens nowhere
            fw.Platforms.Single().On = true;
            Assert.Null(session.Host.FirstWords.Settings.Platforms);     // all on: every platform, even future ones

            shell.Twitch.ShowFirstWords.Execute(null);
            Assert.Same(fw, shell.Current);
        }
    }
}
