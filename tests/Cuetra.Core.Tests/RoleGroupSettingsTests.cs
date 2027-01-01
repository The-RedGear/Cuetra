using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Tests;

/// <summary>
/// The groups that come with Cuetra (Broadcaster, Moderators, VIPs, Subscribers) work like your own:
/// add people by hand, keep people out whatever Twitch says, turn each way in on or off, and rules.
/// </summary>
public class RoleGroupSettingsTests
{
    static Actor Plain(string id, string login) => new("twitch", id, login, login, Array.Empty<string>());
    static Actor Badged(string id, string login, string role) => new("twitch", id, login, login, new[] { role });

    [Fact]
    public void Add_by_hand_to_a_role_group_and_keep_out_someone_twitch_lists()
    {
        using var data = new TempUserData();
        var groups = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        groups.SetRoleHolders("twitch", Roles.Broadcaster, [new GroupMember { UserId = "1", Login = "theredgear" }]);
        groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "50", Login = "cuetrabot" }, new GroupMember { UserId = "51", Login = "alice" }]);

        // A friend who is not a mod on Twitch, added by hand.
        Assert.True(groups.Add("Moderators", "twitch", null, "gearfriend"));
        Assert.True(groups.IsIn(Plain("", "gearfriend"), "Moderators"));

        // Alice is still a mod on Twitch, but you take her out: she stays out.
        Assert.True(groups.Remove("Moderators", "twitch", "alice"));
        Assert.False(groups.IsIn(Plain("51", "alice"), "Moderators"));
        Assert.False(groups.IsIn(Badged("51", "alice", Roles.Moderator), "Moderators"));

        var ways = groups.Entries("Moderators").ToDictionary(e => e.Who.Login, e => e.Way);
        Assert.Equal(GroupWay.Broadcaster, ways["theredgear"]);
        Assert.Equal(GroupWay.List, ways["cuetrabot"]);
        Assert.Equal(GroupWay.ByHand, ways["gearfriend"]);
        Assert.Equal(GroupWay.KeptOut, ways["alice"]);
        Assert.Equal(["theredgear", "cuetrabot", "gearfriend"], groups.MembersOf("Moderators").Select(m => m.Login));

        // All of it is saved.
        var again = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        Assert.True(again.IsIn(Plain("", "gearfriend"), "Moderators"));
        Assert.False(again.IsIn(Plain("51", "alice"), "Moderators"));

        Assert.True(again.LetBackIn("Moderators", "twitch", "alice"));
        Assert.True(again.IsIn(Plain("51", "alice"), "Moderators"));
    }

    [Fact]
    public void Keep_out_someone_in_only_by_their_chat_badge()
    {
        using var data = new TempUserData();
        var groups = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        var dave = Badged("53", "dave", Roles.Vip);
        Assert.True(groups.IsIn(dave, "VIPs"));
        Assert.False(groups.Remove("VIPs", "twitch", "dave"));
        Assert.True(groups.KeepOutOf("VIPs", "twitch", "53", "dave"));
        Assert.False(groups.IsIn(dave, "VIPs"));
        Assert.False(groups.KeepOutOf("VIPs", "twitch", "53", "dave"));
        // The real role is still known, for badges on the Leaderboard.
        Assert.True(groups.HasRole(dave, Roles.Vip));
    }

    [Fact]
    public void Each_way_in_can_be_turned_off_and_platforms_limit_a_group()
    {
        using var data = new TempUserData();
        var groups = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        groups.SetRoleHolders("twitch", Roles.Broadcaster, [new GroupMember { UserId = "1", Login = "theredgear" }]);
        groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "50", Login = "cuetrabot" }]);
        var me = Plain("1", "theredgear");
        var bot = Plain("50", "cuetrabot");
        var badge = Badged("53", "dave", Roles.Moderator);
        var youtubeMod = new Actor("youtube", "UCx", "ytmod", "ytmod", new[] { Roles.Moderator });
        Assert.True(groups.IsIn(me, "Moderators") && groups.IsIn(bot, "Moderators") && groups.IsIn(badge, "Moderators") && groups.IsIn(youtubeMod, "Moderators"));

        groups.Set("Moderators", new GroupSettings("ignored", "shield", "#00A03C", ["twitch"], false, UseList: false, UseBadge: true, UseBroadcaster: false));
        Assert.False(groups.IsIn(me, "Moderators"));
        Assert.False(groups.IsIn(bot, "Moderators"));
        Assert.True(groups.IsIn(badge, "Moderators"));
        Assert.False(groups.IsIn(youtubeMod, "Moderators"));
        Assert.Empty(groups.MembersOf("Moderators"));

        var saved = new ViewerGroups(data.Paths.Groups, new ActivityLog()).SettingsOf("Moderators")!;
        Assert.Equal("Moderators", saved.Name);
        Assert.Equal(("shield", "#00A03C"), (saved.Icon, saved.Color));
        Assert.Equal(["twitch"], saved.Platforms);
        Assert.False(saved.UseList);
        Assert.False(saved.UseBroadcaster);
        Assert.True(saved.UseBadge);

        Assert.Throws<ArgumentException>(() => groups.Set("Moderators", saved with { Platforms = [] }));
    }

    [Fact]
    public void Role_groups_keep_their_names_and_cannot_be_deleted_but_yours_can_be_renamed_in_settings()
    {
        using var data = new TempUserData();
        var groups = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        Assert.Throws<ArgumentException>(() => groups.Delete("VIPs"));
        Assert.Throws<ArgumentException>(() => groups.Rename("VIPs", "Friends"));
        Assert.Throws<ArgumentException>(() => groups.Add("Everyone", "twitch", null, "bob"));
        Assert.Null(groups.SettingsOf("Everyone"));

        groups.Create("Regulars");
        string? renamed = null;
        groups.Renamed += (from, to) => renamed = $"{from}>{to}";
        groups.Set("Regulars", groups.SettingsOf("Regulars")! with { Name = "Crew", Color = "#3F7DE5" });
        Assert.Equal("Regulars>Crew", renamed);
        Assert.Equal("#3F7DE5", groups.Find("Crew")!.Color);

        // The role groups are always there, once each, in the file and after it is read back.
        var names = new ViewerGroups(data.Paths.Groups, new ActivityLog()).All.Select(g => g.Name).ToList();
        Assert.Equal(["Crew", "Broadcaster", "Moderators", "VIPs", "Subscribers", "Everyone"], names);
        Assert.Equal(["Crew"], groups.Custom.Select(g => g.Name));
    }

    [Fact]
    public async Task Rules_work_on_a_role_group_and_stay_when_unmatched_keeps_people()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.GroupRules.Save("Subscribers", new[] { new GroupRule("messages", RuleIs.AtLeast, 1) });
        await host.Bus.PublishAsync(Make.ChatEvent("alice", "hello"));
        await Until(() => host.Groups.Entries("Subscribers").Any(e => e.Who.Login == "alice" && e.Way == GroupWay.ByRule));

        host.Groups.Set("Subscribers", host.Groups.SettingsOf("Subscribers")! with { StayWhenUnmatched = true });
        host.GroupRules.Save("Subscribers", new[] { new GroupRule("messages", RuleIs.AtLeast, 100) });
        Assert.Contains(host.Groups.MembersOf("Subscribers"), m => m.Login == "alice");

        host.Groups.Set("Subscribers", host.Groups.SettingsOf("Subscribers")! with { StayWhenUnmatched = false });
        host.GroupRules.Check();
        Assert.DoesNotContain(host.Groups.MembersOf("Subscribers"), m => m.Login == "alice");
    }

    static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("waited too long");
            await Task.Delay(25);
        }
    }
}
