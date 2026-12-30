using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Set run variable, Cuetra's take on Streamer.bot's Set Argument.</summary>
public class SetArgumentTests
{
    static ShowHost Host(TempUserData d) => new(d.Paths, writeLogFiles: false);

    [Fact]
    public async Task Auto_type_stores_numbers_and_yes_no_as_the_real_thing_and_keeps_the_rest_as_typed()
    {
        using var d = new TempUserData();
        await using var host = Host(d);

        async Task<object?> Set(string value, string? autoType = null)
        {
            var args = new Dictionary<string, string> { ["name"] = "x", ["value"] = value };
            if (autoType is not null) args["autoType"] = autoType;
            return (await ModTests.Run(host, "set", args))["x"];
        }

        Assert.Equal(5L, await Set("5"));
        Assert.Equal(-12L, await Set("-12"));
        Assert.Equal(2.5, await Set("2.5"));
        Assert.Equal(true, await Set("True"));
        Assert.Equal(false, await Set("false"));
        // Only when it prints back the same: these stay text.
        Assert.Equal("007", await Set("007"));
        Assert.Equal("1.50", await Set("1.50"));
        Assert.Equal("[UDS] - Pattern", await Set("[UDS] - Pattern"));
        Assert.Equal("", await Set(""));
        // Off keeps everything as text, however the switch is written.
        Assert.Equal("5", await Set("5", "false"));
        Assert.Equal("5", await Set("5", "no"));
        // Variables fill in first, then get typed.
        var bag = await ModTests.Run(host, "set", new() { ["name"] = "total", ["value"] = "%count%" }, new() { ["count"] = "40" });
        Assert.Equal(40L, bag["total"]);
    }

    [Fact]
    public async Task A_name_typed_with_percent_signs_sets_that_name()
    {
        using var d = new TempUserData();
        await using var host = Host(d);

        var bag = await ModTests.Run(host, "set", new() { ["name"] = "%filter_name%", ["value"] = "[UDS] - Pattern" });
        Assert.Equal("[UDS] - Pattern", bag["filter_name"]);

        // A variable inside a longer name still fills in.
        bag = await ModTests.Run(host, "set", new() { ["name"] = "score_%user%", ["value"] = "3" }, new() { ["user"] = "ava" });
        Assert.Equal(3L, bag["score_ava"]);
    }

    [Fact]
    public void Searching_argument_finds_it_like_in_Streamer_bot()
    {
        Assert.Equal("set", Catalog.SearchSteps("set argument")[0].Kind);
        Assert.Contains(Catalog.SearchSteps("argument"), s => s.Kind == "set");
        Assert.Contains(Catalog.Step("set")!.Args, a => a.Name == "autoType" && a.Default == "true");
    }

    [Fact]
    public void Streamer_bot_Set_Argument_keeps_its_Auto_Type()
    {
        const string json = """
        { "actions": [ { "id": "x", "name": "Filter", "subActions": [
            { "type": 123, "index": 0, "variableName": "filter_name", "value": "[UDS] - Pattern", "autoType": true },
            { "type": 123, "index": 1, "variableName": "%count%", "value": "5", "autoType": false }
        ] } ] }
        """;
        var steps = Assert.Single(StreamerBotImport.Read(json).Recipes).Steps;
        Assert.Equal("set", steps[0].Kind);
        Assert.Equal("filter_name", steps[0].Arg("name"));
        Assert.Equal("[UDS] - Pattern", steps[0].Arg("value"));
        Assert.Equal("true", steps[0].Arg("autoType"));
        Assert.Equal("count", steps[1].Arg("name"));
        Assert.Equal("false", steps[1].Arg("autoType"));
    }
}
