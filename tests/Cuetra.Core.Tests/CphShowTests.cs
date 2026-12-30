using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Tests;

/// <summary>
/// Streamer.bot style scripts reaching Cuetra's own features through CPH: commands and their
/// counters, timers, the recipe list, viewer groups, viewer variables, rewards and Discord.
/// Each runs a real script through the C# runner.
/// </summary>
public class CphShowTests
{
    sealed class FakeDiscord : HttpMessageHandler
    {
        public ConcurrentQueue<(string Url, JsonObject Body)> Posts { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Posts.Enqueue((request.RequestUri!.ToString(), JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject()));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"msg-1"}""", Encoding.UTF8, "application/json") };
        }
    }

    static Step Code(string code) => new() { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = code } };
    static Step Log(string message) => new() { Kind = "log", Args = { ["message"] = message } };
    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Scripts_turn_commands_and_timers_on_and_off_and_read_and_reset_counters()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Timers.Upsert(new TimerDefinition { Id = "brb", Name = "Be right back", DurationSeconds = 300 });
        var hi = new Trigger { Kind = TriggerKind.Command, Command = "!hi", StreamerBotId = "sb-cmd-1" };
        var bye = new Trigger { Kind = TriggerKind.Command, Command = "!bye" };
        host.Runtime.Load([
            new Recipe { Id = "cmds", Name = "Commands", Triggers = { hi, bye }, Steps = { Log("x") } },
            new Recipe { Id = "s", Name = "Script", Steps = { Code("""
                public class CPHInline
                {
                    public bool Execute()
                    {
                        CPH.DisableCommand("sb-cmd-1");     // by its Streamer.bot id
                        CPH.DisableCommand("!bye");         // by the command itself
                        CPH.SetArgument("before", CPH.CommandGetCounter("sb-cmd-1"));
                        CPH.CommandResetCounter("sb-cmd-1");
                        CPH.CommandResetAllUserCounters("!hi");
                        CPH.SetArgument("after", CPH.CommandGetCounter("!hi"));
                        CPH.EnableTimer("Be right back");    // by the name on the Timers page
                        return true;
                    }
                }
                """), Log("before=%before% after=%after%") } },
        ]);
        host.Runtime.SetTimesUsed("cmds", hi, 5);

        var r = await host.Runtime.RunAsync("s");
        Assert.True(r.Success, r.Error);
        Assert.Contains("before=5 after=0", Logged(host));
        Assert.All(host.Runtime.Find("cmds")!.Triggers, t => Assert.False(t.Enabled));
        Assert.Equal(TimerState.Running, host.Timers.Get("brb")!.State);

        host.Runtime.Load([
            .. host.Runtime.Recipes.Where(x => x.Id == "cmds"),
            new Recipe { Id = "s2", Name = "Script 2", Steps = { Code("""
                public class CPHInline
                {
                    public bool Execute()
                    {
                        CPH.EnableCommand("sb-cmd-1");
                        CPH.DisableTimerById("brb");
                        return true;
                    }
                }
                """) } },
        ]);
        r = await host.Runtime.RunAsync("s2");
        Assert.True(r.Success, r.Error);
        var triggers = host.Runtime.Find("cmds")!.Triggers;
        Assert.True(triggers.Single(t => t.Command == "!hi").Enabled);
        Assert.False(triggers.Single(t => t.Command == "!bye").Enabled);
        Assert.Equal(TimerState.Paused, host.Timers.Get("brb")!.State);

        // A command that does not exist says so, naming what to use instead.
        host.Runtime.Load([new Recipe { Id = "bad", Name = "Bad", Steps = { Code("""
            public class CPHInline { public bool Execute() { CPH.CommandGetCounter("!nope"); return true; } }
            """) } }]);
        r = await host.Runtime.RunAsync("bad");
        Assert.False(r.Success);
        Assert.Contains("there is no command !nope", r.Error);
    }

    [Fact]
    public async Task Scripts_list_recipes_groups_and_rewards_and_set_viewer_variables_by_id()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Groups.Create("Regulars");
        host.Groups.Add("Regulars", "twitch", "111", "ava");
        host.Rewards.Save(new Cuetra.Core.Rewards.Reward { Name = "Hydrate", TwitchId = "tw-hydrate", TwitchCost = 100, AsksForText = true, Group = "Health" });
        host.Runtime.Load([
            new Recipe { Id = "other", Name = "Other recipe", Group = "Fun", Steps = { Log("other ran") } },
            new Recipe { Id = "s", Name = "Script", Steps = { Code("""
                using System.Linq;
                public class CPHInline
                {
                    public bool Execute()
                    {
                        var other = CPH.GetActions().First(a => a.Name == "Other recipe");
                        CPH.SetArgument("action", $"{other.Name}|{other.Group}|{other.Enabled}|{other.Id != System.Guid.Empty}");
                        CPH.RunActionById(other.Id.ToString());              // the Guid finds the recipe again
                        CPH.DisableActionById(other.Id.ToString());
                        var users = CPH.UsersInGroup("Regulars");
                        CPH.SetArgument("users", string.Join(",", users.Select(u => $"{u.Login}:{u.Id}:{u.Type}")));
                        CPH.SetArgument("none", CPH.UsersInGroup("Nobody here").Count);
                        var reward = CPH.TwitchGetRewards().Single();
                        CPH.SetArgument("reward", $"{reward.Id}|{reward.Title}|{reward.Cost}|{reward.InputRequired}|{reward.Group}|{reward.IsOurs}");
                        CPH.SetTwitchUserVarById("111", "points", 42, true);
                        return true;
                    }
                }
                """), Log("action=%action% users=%users% none=%none% reward=%reward%") } },
        ]);

        var r = await host.Runtime.RunAsync("s");
        Assert.True(r.Success, r.Error);
        var log = Logged(host);
        Assert.Contains("action=Other recipe|Fun|True|True users=ava:111:twitch none=0 reward=tw-hydrate|Hydrate|100|True|Health|True", log);
        Assert.Contains("other ran", log);
        Assert.Contains("CPH.UsersInGroup found no viewer group \"Nobody here\"", log);
        Assert.False(host.Runtime.Find("other")!.Enabled);
        Assert.Equal("42", host.Runtime.Variables!.GetViewer(new ViewerKey("twitch", "111"), "points")!.Value);
    }

    [Fact]
    public async Task Scripts_read_set_and_remove_viewer_variables_by_login_and_roll_Between()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Runtime.Variables!.SetViewer(new ViewerKey("twitch", "111"), "ava", "seen", "yes");   // Cuetra has seen Ava
        host.Runtime.Load([new Recipe { Id = "s", Name = "Script", Steps = { Code("""
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetTwitchUserVar("@Ava", "wins", 3, true);
                    var wins = CPH.GetTwitchUserVar<int>("ava", "wins", true) + 1;
                    CPH.SetTwitchUserVar("ava", "wins", wins, true);
                    CPH.SetArgument("byId", CPH.GetTwitchUserVarById<string>("111", "wins", true));
                    CPH.SetArgument("ghost", CPH.GetTwitchUserVar<int>("ghost", "wins", true));
                    CPH.UnsetTwitchUserVar("ava", "seen", true);
                    CPH.SetArgument("gone", CPH.GetTwitchUserVar<string>("ava", "seen", true) == null);
                    var roll = CPH.Between(1, 3);
                    CPH.SetArgument("roll", roll >= 1 && roll <= 3 && CPH.Between(5, 5) == 5);
                    CPH.SetArgument("timeout", CPH.TwitchTimeoutUser("troll", 60, "spam"));
                    return true;
                }
            }
            """), Log("byId=%byId% ghost=%ghost% gone=%gone% roll=%roll% timeout=%timeout%") } }]);

        var r = await host.Runtime.RunAsync("s");
        Assert.True(r.Success, r.Error);
        Assert.Contains("byId=4 ghost=0 gone=true roll=true timeout=false", Logged(host));   // no Twitch here, so the timeout says no
        Assert.Contains("CPH.TwitchTimeoutUser:", Logged(host));
        Assert.Null(host.Runtime.Variables.GetViewer(new ViewerKey("twitch", "111"), "seen"));
    }

    [Fact]
    public async Task Scripts_post_to_a_Discord_webhook_address_without_pings()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var discord = new FakeDiscord();
        host.Discord.Redirect(new HttpClient(discord));
        host.Runtime.Load([new Recipe { Id = "s", Name = "Script", Steps = { Code("""
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetArgument("id", CPH.DiscordPostTextToWebhook("https://discord.com/api/webhooks/1/abc", "We are live @everyone", "Cuetra", "https://img.test/a.png"));
                    CPH.SetArgument("bad", CPH.DiscordPostTextToWebhook("https://example.com/hook", "hi", "x", "") == null);
                    return true;
                }
            }
            """), Log("id=%id% bad=%bad%") } }]);

        var r = await host.Runtime.RunAsync("s");
        Assert.True(r.Success, r.Error);
        var log = Logged(host);
        Assert.Contains("id=msg-1 bad=true", log);
        Assert.Contains("not a Discord webhook address", log);
        var (url, body) = Assert.Single(discord.Posts);
        Assert.Equal("https://discord.com/api/webhooks/1/abc?wait=true", url);
        Assert.Equal("We are live @everyone", (string?)body["content"]);
        Assert.Equal("Cuetra", (string?)body["username"]);
        Assert.Empty(body["allowed_mentions"]!["parse"]!.AsArray());   // @everyone stays plain text
        Assert.DoesNotContain("webhooks/1/abc", log);                    // the address never reaches Activity
    }
}
