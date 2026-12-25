using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;

namespace Cuetra.Core.Tests;

/// <summary>Run program, with Windows' own cmd.exe as the program.</summary>
public class ProgramStepTests
{
    static Step Run(string arguments, params (string, string)[] more) =>
        Make.Step("code.program", new[] { ("program", "cmd"), ("arguments", arguments) }.Concat(more).ToArray());

    static async Task<(ShowHost Host, FakeConnection Twitch)> Start(TempUserData d, params Step[] steps)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { Make.Command("go", "!go", steps.Append(Make.Step("chat.send", ("text", "[%programOutput%] %programExitCode%"))).ToArray()) });
        await Task.CompletedTask;
        return (host, twitch);
    }

    static async Task Go(ShowHost host, bool simulated = false)
    {
        await host.Chat.IngestAsync(Make.Chat("alice", "!go") with { Simulated = simulated });
        await host.Runtime.DrainAsync();
    }

    static List<string> Sent(FakeConnection t) { lock (t.Sent) return t.Sent.Select(s => s.Text).ToList(); }

    [Fact]
    public async Task It_runs_the_program_with_variables_and_gives_back_its_output_and_exit_code()
    {
        using var d = new TempUserData();
        var (host, twitch) = await Start(d, Run("/c echo hello %user%"));
        await using var _ = host;
        await Go(host);
        Assert.Equal("[hello Alice] 0", Assert.Single(Sent(twitch)));
    }

    [Fact]
    public async Task A_failing_program_stops_the_recipe_unless_told_to_carry_on()
    {
        using var d = new TempUserData();
        var (host, twitch) = await Start(d, Run("/c echo broken 1>&2 & exit 3"));
        await using var _ = host;
        await Go(host);
        Assert.Empty(Sent(twitch));
        Assert.True(Make.HasActivity(host.Activity, "cmd failed with exit code 3: broken"));

        host.Runtime.Load(new[] { Make.Command("go", "!go", Run("/c exit 3", ("failOnError", "false")), Make.Step("chat.send", ("text", "code %programExitCode%"))) });
        await Go(host);
        Assert.Equal("code 3", Assert.Single(Sent(twitch)));
    }

    [Fact]
    public async Task A_program_that_runs_too_long_is_stopped_and_a_missing_one_says_so()
    {
        using var d = new TempUserData();
        var (host, twitch) = await Start(d, Run("/c ping -n 8 127.0.0.1 >nul", ("timeout", "1")));
        await using var _ = host;
        await Go(host);
        Assert.True(Make.HasActivity(host.Activity, "ran longer than 1 second and was stopped"));

        host.Runtime.Load(new[] { Make.Command("go", "!go", Make.Step("code.program", ("program", "no-such-program-cuetra-test"))) });
        await Go(host);
        Assert.True(Make.HasActivity(host.Activity, "could not start no-such-program-cuetra-test"));
        Assert.Empty(Sent(twitch));
    }

    [Fact]
    public async Task Simulated_runs_start_nothing_and_imports_with_it_are_turned_off()
    {
        using var d = new TempUserData();
        var marker = Path.Combine(d.Paths.Root, "ran.txt");
        var (host, twitch) = await Start(d, Run($"/c echo x > \"{marker}\""));
        await using var _ = host;
        await Go(host, simulated: true);
        Assert.False(File.Exists(marker));
        Assert.True(Make.HasActivity(host.Activity, "simulated: nothing was started"));

        Assert.True(CodeSteps.Contain(new[] { Make.Step("code.program", ("program", "cmd")) }));
        Assert.False(CodeSteps.UsesCodeEditor("code.program"));
        Assert.True(CodeSteps.UsesCodeEditor("code.python"));
    }
}
