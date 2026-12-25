using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Speak text, Stop speaking and Get voices, with a fake in place of the Windows voices.</summary>
public class SpeechStepTests
{
    static async Task<(bool Ok, string Log, int Unused)> Run(TempUserData temp, Action<SpeechControl> setup, bool simulated, params Step[] steps)
    {
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        setup(host.Speech);
        host.Runtime.Load([new Recipe { Id = "tts", Name = "Talk", Steps = steps.ToList() }]);
        var result = await host.Runtime.RunAsync("tts", new() { ["user"] = "Mia" }, simulated: simulated);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        return (result.Success, log, 0);
    }

    static Step Speak(string text, params (string K, string V)[] more)
    {
        var s = new Step { Kind = "tts.speak", Args = { ["text"] = text } };
        foreach (var (k, v) in more) s.Args[k] = v;
        return s;
    }

    [Fact]
    public async Task Speaks_with_variables_links_tidied_and_the_chosen_voice()
    {
        using var temp = new TempUserData();
        var said = new List<(SpeechRequest Request, bool Wait)>();
        var stopped = 0;
        var (ok, log, _) = await Run(temp, c =>
        {
            c.Speak = (r, wait, _) => { said.Add((r, wait)); return Task.CompletedTask; };
            c.Stop = () => stopped++;
        }, false,
            Speak("%user% says   check https://spam.example/x now", ("voice", "zira"), ("rate", "3"), ("volume", "40"), ("wait", "true")),
            new Step { Kind = "tts.stop" });
        Assert.True(ok, log);
        var (request, wait) = Assert.Single(said);
        Assert.Equal(new SpeechRequest("Mia says check link now", "zira", 3, 40), request);
        Assert.True(wait);
        Assert.Equal(1, stopped);
    }

    [Fact]
    public async Task Settings_are_checked_and_simulated_runs_stay_quiet()
    {
        var said = 0;
        void Fake(SpeechControl c) => c.Speak = (_, _, _) => { said++; return Task.CompletedTask; };
        using var t1 = new TempUserData();
        var (ok, log, _) = await Run(t1, Fake, false, Speak("hi", ("rate", "11")));
        Assert.False(ok);
        Assert.Contains("speed goes from -10 to 10", log);
        using var t2 = new TempUserData();
        (ok, log, _) = await Run(t2, Fake, false, Speak(new string('a', 1001)));
        Assert.False(ok);
        Assert.Contains("too long to read aloud", log);
        using var t3 = new TempUserData();
        (ok, log, _) = await Run(t3, Fake, false, Speak("https://only.a/link"));
        Assert.True(ok, log);   // a bare link is read as "link"
        using var t4 = new TempUserData();
        (ok, log, _) = await Run(t4, Fake, true, Speak("hello"));
        Assert.True(ok, log);
        Assert.Equal(1, said);   // only t3 spoke; the simulated run did not
        using var t5 = new TempUserData();
        (ok, log, _) = await Run(t5, _ => { }, false, Speak("hello"));
        Assert.False(ok);
        Assert.Contains("only works in the desktop app on Windows", log);
    }

    [Fact]
    public async Task Get_voices_lists_them()
    {
        using var temp = new TempUserData();
        var (ok, log, _) = await Run(temp, c => c.Voices = () => ["Microsoft David", "Microsoft Zira"], false,
            new Step { Kind = "tts.voices" }, new Step { Kind = "log", Args = { ["message"] = "V=%voices% (%voiceCount%)" } });
        Assert.True(ok, log);
        Assert.Contains("V=Microsoft David, Microsoft Zira (2)", log);
    }
}
