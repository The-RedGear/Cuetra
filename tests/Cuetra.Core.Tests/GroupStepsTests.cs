using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Tests;

/// <summary>Recipes put viewers in groups, take them out, branch on groups, list and empty them.</summary>
public class GroupStepsTests
{
    static async Task<RunResult> Run(ShowHost host, Recipe recipe, ShowEvent? ev = null, Dictionary<string, object?>? vars = null, bool simulated = false)
    {
        host.Runtime.Load(new[] { recipe });
        return await host.Runtime.RunAsync(recipe.Id, vars, ev, simulated);
    }

    static Recipe R(params Step[] steps) { var r = new Recipe { Id = "r", Name = "Sorter" }; r.Steps.AddRange(steps); return r; }

    [Fact]
    public async Task A_recipe_adds_the_viewer_who_ran_it_and_a_named_one_and_fires_the_trigger()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Groups.Create("Regulars");
        var joined = new List<string>();
        host.Bus.Subscribe("test", (e, _) => { if (e.Type == "groups.users-added") joined.Add(e.Data["group.user0.userName"]!.ToString()!); return Task.CompletedTask; });

        var result = await Run(host, R(
            Make.Step("group.add", ("group", "Regulars")),
            Make.Step("group.add", ("group", "regulars"), ("user", "@%input0%")),
            Make.Step("group.add", ("group", "Regulars"))), Make.ChatEvent("alice", "!regular Bob"), new() { ["input0"] = "Bob" });

        Assert.True(result.Success, result.Error);
        var members = host.Groups.MembersOf("Regulars");
        Assert.Equal(new[] { "alice", "bob" }, members.Select(m => m.Login));
        Assert.Equal("id-alice", members[0].UserId);
        Assert.Equal("", members[1].UserId);
        Assert.Equal(new[] { "alice", "bob" }, joined);
        Assert.True(Make.HasActivity(host.Activity, "alice is already in Regulars"));
    }

    [Fact]
    public async Task If_in_group_branches_and_works_for_role_groups_too()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Groups.Create("Regulars");
        host.Groups.Add("Regulars", "twitch", null, "bob");

        Step Branch(string group, string user = "")
        {
            var s = Make.Step("group.if", ("group", group), ("user", user));
            s.Then = new() { Make.Step("set", ("name", "said"), ("value", "yes")) };
            s.Else = new() { Make.Step("set", ("name", "said"), ("value", "no")) };
            return s;
        }

        var recipe = R(Branch("Regulars", "%input0%"), Make.Step("set", ("name", "first"), ("value", "%said%")), Branch("Moderators"));
        host.Runtime.Load(new[] { recipe });
        host.Runtime.Load(new[] { recipe });
        var mod = await host.Runtime.RunAsync("r", new() { ["input0"] = "bob" }, Make.ChatEvent("carol", "!x", Roles.Moderator));
        Assert.True(mod.Success, mod.Error);
        Assert.True(Make.HasActivity(host.Activity, "bob is in Regulars"));
        Assert.True(Make.HasActivity(host.Activity, "carol is in Moderators"));

        var viewer = await host.Runtime.RunAsync("r", new() { ["input0"] = "zed" }, Make.ChatEvent("dave", "!x"));
        Assert.True(viewer.Success, viewer.Error);
        Assert.True(Make.HasActivity(host.Activity, "zed is not in Regulars"));
        Assert.True(Make.HasActivity(host.Activity, "dave is not in Moderators"));
    }

    [Fact]
    public async Task Everyone_cannot_be_changed_role_groups_can_and_missing_groups_fail_loudly_unless_created()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var ev = Make.ChatEvent("alice", "!x");

        var everyone = await Run(host, R(Make.Step("group.add", ("group", "Everyone"))), ev);
        Assert.Contains("Everyone has every viewer in it", everyone.Error);
        var role = await Run(host, R(Make.Step("group.add", ("group", "Moderators"))), ev);
        Assert.True(role.Success, role.Error);
        Assert.Equal("alice", Assert.Single(host.Groups.MembersOf("Moderators")).Login);

        var missing = await Run(host, R(Make.Step("group.add", ("group", "Raiders"))), ev);
        Assert.Contains("there is no viewer group called Raiders", missing.Error);

        var made = await Run(host, R(Make.Step("group.add", ("group", "Raiders"), ("create", "true"))), ev);
        Assert.True(made.Success, made.Error);
        Assert.Equal("alice", Assert.Single(host.Groups.MembersOf("Raiders")).Login);

        var noViewer = await Run(host, R(Make.Step("group.add", ("group", "Raiders"))));
        Assert.Contains("this run has no viewer", noViewer.Error);

        // Someone else is checked by the platform's lists and who was added by hand.
        host.Groups.SetRoleHolders("twitch", Roles.Vip, [new GroupMember { UserId = "60", Login = "bob" }]);
        var roleOfOther = await Run(host, R(Make.Step("group.if", ("group", "VIPs"), ("user", "bob"))), ev);
        Assert.True(roleOfOther.Success, roleOfOther.Error);
        Assert.True(Make.HasActivity(host.Activity, "bob is in VIPs"));
    }

    [Fact]
    public async Task Remove_list_and_empty_and_simulations_change_nothing()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Groups.Create("Regulars");
        foreach (var n in new[] { "ann", "ben", "cat" }) host.Groups.Add("Regulars", "twitch", null, n);

        var sim = await Run(host, R(Make.Step("group.remove", ("group", "Regulars"), ("user", "ben")), Make.Step("group.clear", ("group", "Regulars"))), Make.ChatEvent("ann", "!x"), simulated: true);
        Assert.True(sim.Success, sim.Error);
        Assert.Equal(3, host.Groups.MembersOf("Regulars").Count);
        Assert.True(Make.HasActivity(host.Activity, "[simulated] would have taken ben out of Regulars"));

        var listed = new Recipe { Id = "r", Name = "Sorter", Steps =
        {
            Make.Step("group.remove", ("group", "Regulars"), ("user", "ben")),
            Make.Step("group.list", ("group", "Regulars")),
            Make.Step("set", ("name", "out"), ("value", "%groupCount%: %groupMembers% (%groupMember1%) removed=%removed%")),
            Make.Step("log", ("message", "%out%")),
        } };
        Assert.True((await Run(host, listed, Make.ChatEvent("ann", "!x"))).Success);
        Assert.True(Make.HasActivity(host.Activity, "2: ann, cat (cat) removed=true"));

        var cleared = false;
        host.Bus.Subscribe("test", (e, _) => { if (e.Type == "groups.cleared") cleared = true; return Task.CompletedTask; });
        Assert.True((await Run(host, R(Make.Step("group.clear", ("group", "Regulars"))), Make.ChatEvent("ann", "!x"))).Success);
        Assert.Empty(host.Groups.MembersOf("Regulars"));
        Assert.True(cleared);
    }
}
