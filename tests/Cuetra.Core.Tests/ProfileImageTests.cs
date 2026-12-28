using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

public class ProfileImageTests
{
    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Uses_the_viewer_who_started_the_recipe_and_sets_profileImage()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Twitch.Execute = (kind, args, _) =>
        {
            Assert.Equal("viewer.profile-image", kind);
            Assert.Equal("ava", args["user"]);
            Assert.Equal("42", args["userId"]);
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["profileImage"] = "https://img/ava.png" });
        };
        host.Runtime.Load([new Recipe
        {
            Id = "pic",
            Name = "Picture",
            Steps =
            {
                new Step { Kind = "viewer.profile-image" },
                new Step { Kind = "log", Args = { ["message"] = "PIC=%profileImage%" } },
            },
        }]);
        var ev = new ShowEvent
        {
            Source = "twitch",
            Type = EventTypes.ChatMessage,
            Actor = new Actor("twitch", "42", "ava", "Ava", Array.Empty<string>()),
            Channel = "chan",
            Text = "!pic",
        };
        var result = await host.Runtime.RunAsync("pic", null, ev);
        Assert.True(result.Success, result.Error);
        Assert.Contains("PIC=https://img/ava.png", Logged(host));
    }

    [Fact]
    public async Task A_missing_viewer_or_platform_leaves_profileImage_empty_and_the_recipe_keeps_going()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Runtime.Load([new Recipe
        {
            Id = "empty",
            Name = "Empty",
            Steps =
            {
                new Step { Kind = "viewer.profile-image" },
                new Step { Kind = "log", Args = { ["message"] = "PIC=[%profileImage%]" } },
            },
        }]);
        var result = await host.Runtime.RunAsync("empty");
        Assert.True(result.Success, result.Error);
        Assert.Contains("PIC=[]", Logged(host));
        Assert.Contains("no viewer was given", Logged(host));
    }

    [Fact]
    public async Task An_unknown_platform_stops_the_step_in_plain_words()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Runtime.Load([new Recipe
        {
            Id = "bad",
            Steps = { new Step { Kind = "viewer.profile-image", Args = { ["user"] = "ava", ["platform"] = "tiktok" } } },
        }]);
        var result = await host.Runtime.RunAsync("bad");
        Assert.False(result.Success);
        Assert.Contains("twitch, youtube or kick", result.Error);
    }
}
