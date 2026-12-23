using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class CommandOptionsTests
{
    [Fact]
    public async Task Grant_matches_either_list_and_exempts_broadcaster()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var a = new Actor("twitch", "42", "alice", "Alice", Array.Empty<string>());
        var o = new CommandOptions();
        Assert.True(o.Allows(a, host.Groups));
        o.Deny = true;
        Assert.False(o.Allows(a, host.Groups));
        Assert.True(o.Allows(a with { Roles = new[] { Roles.Broadcaster } }, host.Groups));
        o.Users.Add("@ALICE");
        Assert.False(o.Allows(a, host.Groups));
        o.Deny = false;
        o.Users.Clear();
        o.Groups.Add("Regulars");
        host.Groups.Create("Regulars");
        Assert.False(o.Allows(a, host.Groups));
        host.Groups.Add("Regulars", "twitch", "42", "alice");
        Assert.True(o.Allows(a, host.Groups));
    }

    [Fact]
    public void Preview_restart_and_independent_reset()
    {
        using var d = new TempUserData();
        var c = new CommandCounters(d.Paths.Services);
        Assert.Equal(1, c.Update("users", "a", true));
        Assert.Equal(2, c.Update("users", "a", true, true));
        Assert.Equal(1, c.Update("users", "b", true));
        c.Update("total", "all", true);
        c.Update("total", null, false);
        c = new CommandCounters(d.Paths.Services);
        Assert.Equal(1, c.Update("total", "all", true));
        Assert.Equal(2, c.Update("users", "a", true));
    }
}
