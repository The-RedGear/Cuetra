using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Get global, clear temporary globals, chat words, comments, signals, UDP, the command list, group checks and step switches.</summary>
public class CoreStepTests
{
    static ShowHost Start(TempUserData d, params Recipe[] recipes)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        foreach (var r in recipes) host.Store.Save(r);
        host.ReloadRecipes();
        return host;
    }

    static async Task<(RunResult Result, string Log)> Run(ShowHost host, Dictionary<string, object?>? vars, bool simulated, params Step[] steps)
    {
        host.Store.Save(new Recipe { Id = "t", Name = "Test", Steps = steps.ToList() });
        host.ReloadRecipes();
        var result = await host.Runtime.RunAsync("t", vars, simulated: simulated);
        return (result, string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }

    static Step Log(string text) => Make.Step("log", ("message", text));

    [Fact]
    public async Task Globals_words_and_comments()
    {
        using var d = new TempUserData();
        await using var host = Start(d);
        host.Variables.SetGlobal("deaths", "7", remembered: true);
        host.Variables.SetGlobal("streamHypes", "3", remembered: false);
        var (r, log) = await Run(host, new() { ["input0"] = "sword", ["input1"] = "" }, false,
            Make.Step("comment", ("text", "this is only a note")),
            Make.Step("global.get", ("name", "%global.deaths%".Replace("%global.deaths%", "global.deaths")), ("into", "d")),
            Make.Step("global.get", ("name", "missing"), ("into", "m"), ("default", "none")),
            Make.Step("input.get", ("index", "0"), ("into", "item")),
            Make.Step("input.get", ("index", "1"), ("into", "count"), ("default", "1")),
            Log("G d=%d% m=%m% found=%globalFound% item=%item% count=%count% inputFound=%inputFound%"),
            Make.Step("global.clear-temp"),
            Log("C %globalsCleared%"));
        Assert.True(r.Success, r.Error);
        Assert.Contains("G d=7 m=none found=", log);
        Assert.Contains("item=sword count=1", log);
        Assert.Contains("C 1", log);
        Assert.NotNull(host.Variables.GetGlobal("deaths"));
        Assert.Null(host.Variables.GetGlobal("streamHypes"));

        (r, _) = await Run(host, null, false, Make.Step("input.get", ("index", "-1"), ("into", "x")));
        Assert.Contains("from 0 to 100", r.Error);
    }

    [Fact]
    public async Task A_signal_wakes_a_waiting_recipe_and_a_missing_one_times_out()
    {
        using var d = new TempUserData();
        await using var host = Start(d, new Recipe { Id = "waiter", Name = "Waiter", Queue = "side", Steps =
        {
            Make.Step("signal.wait", ("signal", "intro-done"), ("timeout", "10")),
            Log("W %signalReceived% %signalData%"),
        } });
        var waiting = host.Runtime.RunAsync("waiter");
        for (var i = 0; i < 100 && host.Runtime.Signals.Waiting("Intro-Done") == 0; i++) await Task.Delay(20);
        var (r, log) = await Run(host, null, false, Make.Step("signal.send", ("signal", "INTRO-DONE"), ("data", "go %userName%")), Log("S %signalWoke%"));
        Assert.True(r.Success, r.Error);
        Assert.True((await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("S 1", log);
        Assert.Contains("W True go", log, StringComparison.OrdinalIgnoreCase);

        (r, log) = await Run(host, null, false, Make.Step("signal.wait", ("signal", "never"), ("timeout", "1"), ("stop", "true")), Log("AFTER"));
        Assert.True(r.Stopped);
        Assert.Contains("never did not come within 1 seconds", log);
        Assert.DoesNotContain("AFTER", log);
    }

    [Fact]
    public async Task Udp_sends_the_message()
    {
        using var d = new TempUserData();
        await using var host = Start(d);
        using var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        var receive = listener.ReceiveAsync();
        var (r, _) = await Run(host, new() { ["userName"] = "Mia" }, false, Make.Step("udp.send", ("host", "127.0.0.1"), ("port", port.ToString()), ("message", "lights:%userName%")));
        Assert.True(r.Success, r.Error);
        var got = await receive.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("lights:Mia", Encoding.UTF8.GetString(got.Buffer));

        (r, _) = await Run(host, null, false, Make.Step("udp.send", ("host", "127.0.0.1"), ("port", "70000"), ("message", "x")));
        Assert.Contains("from 1 to 65535", r.Error);
    }

    [Fact]
    public async Task Commands_groups_and_steps_switch()
    {
        using var d = new TempUserData();
        await using var host = Start(d,
            new Recipe { Id = "game", Name = "Game", Group = "Games", Triggers =
            {
                new Trigger { Kind = TriggerKind.Command, Command = "!dice", Group = "Fun" },
                new Trigger { Kind = TriggerKind.Command, Command = "!coin", Group = "Fun", Enabled = false },
            }, Random = true, Steps = { Log("one"), Log("two"), new Step { Kind = "group", Steps = new() { Log("inner") } } } },
            new Recipe { Id = "hi", Name = "Hi", Group = "Chat", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!hi" } }, Steps = { Log("hi") } });
        var (r, log) = await Run(host, null, false,
            Make.Step("command.list", ("group", "Fun")), Log("L1 %commands% (%commandCount%)"),
            Make.Step("command.list"), Log("L0 %commands%"),
            Make.Step("command.list", ("group", "fun"), ("include", "all")), Log("L2 %commands%"),
            new Step { Kind = "command.group.if", Args = { ["group"] = "Fun" }, Then = new() { Log("FUN ON") }, Else = new() { Log("FUN OFF") } },
            new Step { Kind = "recipe.group.if", Args = { ["group"] = "games" }, Then = new() { Log("GAMES ON") } },
            Make.Step("step.state", ("recipe", "Game"), ("step", "3.1"), ("turn", "off")),
            Make.Step("step.weight", ("recipe", "game"), ("step", "2"), ("weight", "5")));
        Assert.True(r.Success, r.Error);
        Assert.Contains("L1 !dice (1)", log);
        Assert.Matches("L0 .*!hi", log);   // every command that is on, the starter ones included
        Assert.DoesNotMatch(@"L0 [^\n]*!coin\b", log);
        Assert.Contains("L2 !coin, !dice", log);
        Assert.Contains("FUN ON", log);
        Assert.Contains("GAMES ON", log);
        var game = host.Store.LoadAll().Recipes.Single(x => x.Id == "game");
        Assert.False(game.Steps[2].Steps![0].Enabled);
        Assert.Equal(5, game.Steps[1].Weight);

        (r, _) = await Run(host, null, false, Make.Step("step.state", ("recipe", "game"), ("step", "9")));
        Assert.Contains("has no step 9", r.Error);
        (r, _) = await Run(host, null, false, new Step { Kind = "command.group.if", Args = { ["group"] = "nope" } });
        Assert.Contains("no commands are in the group \"nope\"", r.Error);
    }
}
