using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>{x}: every step setting takes a %variable%, switches and choices too.</summary>
public class StepSettingsTests
{
    static async Task<RunResult> Run(ShowHost host, Dictionary<string, object?> vars, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "t", Name = "Settings test", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("t", vars);
    }

    [Fact]
    public async Task Switches_and_choices_take_variables_and_are_checked_when_the_recipe_runs()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var sent = new List<Dictionary<string, string>>();
        host.Twitch.Execute = (kind, args, ct) => { sent.Add(args); return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()); };

        // A choice from a variable, any case.
        var ok = await Run(host, new() { ["mode"] = "OFF" }, new Step { Kind = "twitch.shield", Args = { ["state"] = "%mode%" } });
        Assert.True(ok.Success, ok.Error);
        Assert.Equal("off", sent.Single()["state"]);

        // A value that does not fit names the setting, what it came out as, and what it needs.
        var bad = await Run(host, new() { ["mode"] = "maybe" }, new Step { Kind = "twitch.shield", Args = { ["state"] = "%mode%" } });
        Assert.False(bad.Success);
        Assert.Equal("Shield mode: State: %mode% came out as \"maybe\". It needs to be one of on, off.", bad.Error);

        // A switch from a variable: "no" means off (it used to count as on).
        var keep = await Run(host, new() { ["keep"] = "no" }, new Step { Kind = "global.set", Args = { ["name"] = "score", ["value"] = "5", ["remember"] = "%keep%" } });
        Assert.True(keep.Success, keep.Error);
        Assert.False(host.Variables.GetGlobal("score")!.Remembered);
        var empty = await Run(host, new(), new Step { Kind = "global.set", Args = { ["name"] = "score", ["value"] = "5", ["remember"] = "%nothing%" } });
        Assert.Contains("Remember after restart: %nothing% is not a variable this recipe has. It needs to be true or false", empty.Error);
        var blank = await Run(host, new() { ["keep"] = "" }, new Step { Kind = "global.set", Args = { ["name"] = "score", ["value"] = "5", ["remember"] = "%keep%" } });
        Assert.Contains("%keep% came out empty", blank.Error);
    }

    [Fact]
    public void The_x_button_turns_a_switch_or_list_into_a_variable_box_and_back()
    {
        var spec = new ArgSpec("state", "State", ArgKind.Choice, true, null, "on", new[] { "on", "off" });
        var field = new ArgField(spec, "on", spec.Choices!);
        Assert.True(field.CanUseVariable);
        Assert.True(field.IsChoice);
        field.UseVariable = true;
        Assert.False(field.IsChoice);
        Assert.True(field.IsPlain);
        field.Value = "%mode%";
        field.UseVariable = false;                    // a list cannot show %mode%: back to its default
        Assert.Equal("on", field.Value);

        // Opens as a variable box when the saved value is one.
        var saved = new ArgField(new ArgSpec("remember", "Remember", ArgKind.Bool, Default: "true"), "%keep%", Array.Empty<string>());
        Assert.True(saved.UseVariable);
        Assert.False(saved.IsBool);
        Assert.False(new ArgField(new ArgSpec("text", "Text", ArgKind.Text), "", Array.Empty<string>()).CanUseVariable); // text takes variables already
    }
}
