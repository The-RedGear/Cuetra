using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>Speak text, Stop speaking, Control speech, Get voices, Get speech queue and CPH.TtsSpeak, with a fake engine and output.</summary>
public class SpeechStepTests
{
    static Step Speak(string text, params (string K, string V)[] more)
    {
        var s = new Step { Kind = "tts.speak", Args = { ["text"] = text } };
        foreach (var (k, v) in more) s.Args[k] = v;
        return s;
    }

    static Step Log(string message) => new() { Kind = "log", Args = { ["message"] = message } };
    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static (ShowHost Host, FakeVoices Engine, FakeOutput Output) Make(TempUserData temp, bool withEngine = true)
    {
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var engine = new FakeVoices();
        var output = new FakeOutput { AutoFinish = true };
        if (withEngine) { host.Speech.AddEngine(engine); host.Speech.Output = output; }
        return (host, engine, output);
    }

    static async Task<(bool Ok, string Log)> Run(ShowHost host, bool simulated, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "tts", Name = "Talk", Steps = steps.ToList() }]);
        var result = await host.Runtime.RunAsync("tts", new() { ["user"] = "Mia", ["platform"] = "twitch" }, simulated: simulated);
        return (result.Success, Logged(host));
    }

    [Fact]
    public async Task Speaks_with_variables_links_tidied_and_the_chosen_voice_then_waits()
    {
        using var temp = new TempUserData();
        var (host, engine, output) = Make(temp);
        await using var _ = host;
        var (ok, log) = await Run(host, false,
            Speak("%user% says   check https://spam.example/x now", ("voice", "zira"), ("rate", "3"), ("volume", "40"), ("wait", "true")),
            Log("id=%speechId%"));
        Assert.True(ok, log);
        var (text, voice) = Assert.Single(engine.Made);
        Assert.Equal("Mia says check link now", text);
        Assert.Equal("Microsoft Zira Desktop", voice.Name);   // part of a Windows voice's name still works
        Assert.Equal(3, voice.Speed);
        Assert.Equal(40, output.Last.Volume);
        Assert.Contains("id=s1", log);
        var m = Assert.Single(host.Speech.Messages);
        Assert.Equal(SpeechStatus.Done, m.Status);   // wait: it was said before the next step
        Assert.Equal("Mia", m.Who);
        Assert.Equal("twitch", m.Platform);
        Assert.Equal("Speak text in Talk", m.Origin);
    }

    [Fact]
    public async Task A_voice_from_the_Voice_page_is_used_by_name_with_the_step_speed_on_top()
    {
        using var temp = new TempUserData();
        var (host, engine, _) = Make(temp);
        await using var _h = host;
        host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira", Speed = 8, Volume = 50 });
        var (ok, log) = await Run(host, false, Speak("hi", ("voice", "Plankton"), ("rate", "5"), ("wait", "true")));
        Assert.True(ok, log);
        var (_, voice) = Assert.Single(engine.Made);
        Assert.Equal("Plankton", voice.Name);
        Assert.Equal(10, voice.Speed);   // 8 + 5, kept to 10
        (ok, log) = await Run(host, false, Speak("hi", ("voice", "Squidward")));
        Assert.False(ok);
        Assert.Contains("There is no voice called Squidward. Your voices: Plankton.", log);
    }

    [Fact]
    public async Task Settings_are_checked_and_simulated_runs_stay_quiet()
    {
        using var temp = new TempUserData();
        var (host, engine, _) = Make(temp);
        await using var _h = host;
        var (ok, log) = await Run(host, false, Speak("hi", ("rate", "11")));
        Assert.False(ok);
        Assert.Contains("speed goes from -10 to 10", log);
        (ok, log) = await Run(host, false, Speak(new string('a', 1001)));
        Assert.False(ok);
        Assert.Contains("too long to read aloud", log);
        (ok, log) = await Run(host, false, Speak("https://only.a/link", ("wait", "true")));
        Assert.True(ok, log);   // a bare link is read as "link"
        (ok, log) = await Run(host, true, Speak("hello"), new Step { Kind = "tts.stop" }, new Step { Kind = "tts.control", Args = { ["action"] = "skip" } });
        Assert.True(ok, log);
        Assert.Single(engine.Made);   // the simulated run said nothing
        Assert.Contains("[simulated] would skip the speech queue", log);
    }

    [Fact]
    public async Task Without_the_desktop_app_speech_fails_with_a_reason()
    {
        using var temp = new TempUserData();
        var (host, _, _) = Make(temp, withEngine: false);
        await using var _h = host;
        var (ok, log) = await Run(host, false, Speak("hello"));
        Assert.False(ok);
        Assert.Contains("There are no voices yet", log);
    }

    [Fact]
    public async Task Control_speech_and_get_speech_queue()
    {
        using var temp = new TempUserData();
        var (host, _, output) = Make(temp);
        await using var _h = host;
        output.AutoFinish = false;
        var (ok, log) = await Run(host, false, Speak("one"), Speak("two"), Speak("three"));
        Assert.True(ok, log);
        await Until(() => output.Played.Count == 1);
        (ok, log) = await Run(host, false,
            new Step { Kind = "tts.control", Args = { ["action"] = "pause" } },
            new Step { Kind = "tts.queue" },
            Log("waiting=%speechWaiting% speaking=%speechSpeaking% paused=%speechPaused% now=%speechNow%"),
            new Step { Kind = "tts.control", Args = { ["action"] = "clear waiting" } },
            Log("cleared=%speechCleared%"),
            new Step { Kind = "tts.control", Args = { ["action"] = "resume" } },
            new Step { Kind = "tts.control", Args = { ["action"] = "nap" } });
        Assert.False(ok, log);
        Assert.Contains("waiting=2 speaking=true paused=true now=one", log);
        Assert.Contains("cleared=2", log);
        Assert.Contains("Control speech: pick one of pause, resume, toggle pause, pause after this, skip, clear waiting, remove, replay, replay last, set volume, not \"nap\".", log);
        Assert.False(host.Speech.IsPaused);
        (ok, log) = await Run(host, false, new Step { Kind = "tts.stop" });
        Assert.True(ok, log);
        await Until(() => host.Speech.Current is null);
    }

    [Fact]
    public async Task Get_voices_lists_yours_and_the_Windows_ones()
    {
        using var temp = new TempUserData();
        var (host, _, _) = Make(temp);
        await using var _h = host;
        host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        var (ok, log) = await Run(host, false, new Step { Kind = "tts.voices" }, Log("V=%voices% W=%windowsVoices% (%voiceCount%)"));
        Assert.True(ok, log);
        Assert.Contains("V=Plankton W=Microsoft David Desktop, Microsoft Zira Desktop (1)", log);
    }

    [Fact]
    public async Task Scripts_speak_with_CPH_TtsSpeak()
    {
        using var temp = new TempUserData();
        var (host, engine, _) = Make(temp);
        await using var _h = host;
        host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        var words = new Moderation.SpamRule { Name = "Words", Kind = Moderation.SpamKind.SwearWords, Words = ["darn"], Use = Moderation.SpamUse.Chat, VoiceAction = Moderation.SpamVoiceAction.Replace };
        host.Spam.Save(new() { Rules = [words] });
        var script = new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = """
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetArgument("a", CPH.TtsSpeak("Plankton", "hello from a script"));
                    CPH.SetArgument("b", CPH.TtsSpeak("Nobody", "who is this"));
                    CPH.SetArgument("c", CPH.TtsSpeak("Plankton", "oh darn", true));
                    return true;
                }
            }
            """ } };
        var (ok, log) = await Run(host, false, script, Log("a=%a% b=%b% c=%c%"));
        Assert.True(ok, log);
        Assert.Contains("a=0 b=1 c=1", log);   // the only word rule is for chat, so nothing would filter it
        Assert.Contains("no word rule in Moderation is on for Voice", log);
        Assert.Contains("CPH.TtsSpeak did not speak: There is no voice called Nobody.", log);
        await Until(() => engine.Made.Count == 1);
        Assert.Equal(("hello from a script", "Plankton"), (engine.Made.Single().Text, engine.Made.Single().Voice.Name));
        Assert.Equal("CPH.TtsSpeak in Talk", host.Speech.Messages.Single().Origin);

        words.Use = Moderation.SpamUse.Voice;
        host.Spam.Save(new() { Rules = [words] });
        (ok, log) = await Run(host, false, script, Log("a=%a% b=%b% c=%c%"));
        Assert.Contains("a=0 b=1 c=0", log);
        await Until(() => engine.Made.Count == 3);
        Assert.Contains("oh beep", engine.Made.Select(x => x.Text));
    }

    [Fact]
    public async Task Wait_for_its_whole_queue_holds_on_until_that_steps_last_message_and_no_other()
    {
        using var temp = new TempUserData();
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        await using var _ = host;
        var output = new FakeOutput();   // each message plays until finished by hand
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        host.Runtime.Load([
            new Recipe { Id = "puppet", Name = "Puppet", Steps = { Speak("%message%", ("wait", "true"), ("waitAll", "true")), Log("hide after %message%") } },
            new Recipe { Id = "other", Name = "Other", Steps = { Speak("someone else") } },
        ]);
        var first = host.Runtime.RunAsync("puppet", new() { ["message"] = "one" });
        await Until(() => output.Texts.Contains("one"));
        var second = host.Runtime.RunAsync("puppet", new() { ["message"] = "two" });
        await Until(() => host.Speech.Messages.Any(m => m.Text == "two"));
        await host.Runtime.RunAsync("other", new());

        output.Played.Single(p => p.Text == "one").Finish();
        await Until(() => output.Texts.Contains("two"));
        await Task.Delay(100);
        Assert.False(first.IsCompleted);   // its own step still has "two" to say: the puppet stays up

        output.Played.Single(p => p.Text == "two").Finish();
        Assert.True((await first.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        Assert.Contains(host.Speech.Messages, m => m.Text == "someone else" && m.IsOpen);   // another step's message is not waited for
    }

    [Fact]
    public async Task Wait_for_its_whole_queue_on_a_one_at_a_time_queue_lets_the_next_message_line_up_before_it_carries_on()
    {
        // A puppet recipe on a blocking queue: the next run used to wait for this one to finish, hide included,
        // so the puppet hid and came back between every message.
        using var temp = new TempUserData();
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        await using var _ = host;
        var output = new FakeOutput();
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        host.Runtime.Load([
            new Recipe { Id = "puppet", Name = "Puppet", Queue = "TTS", Steps = { Speak("%message%", ("wait", "true"), ("waitAll", "true")), Log("hide after %message%") } },
        ]);
        host.Runtime.SetBlocking("TTS", true);
        var first = host.Runtime.RunAsync("puppet", new() { ["message"] = "one" });
        await Until(() => output.Texts.Contains("one"));
        var second = host.Runtime.RunAsync("puppet", new() { ["message"] = "two" });
        await Until(() => host.Speech.Messages.Any(m => m.Text == "two"));   // started while the first one waits

        output.Played.Single(p => p.Text == "one").Finish();
        await Until(() => output.Texts.Contains("two"));
        await Task.Delay(100);
        Assert.False(first.IsCompleted);   // "two" is still to say: nothing after the Speak step has run
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("hide after"));

        output.Played.Single(p => p.Text == "two").Finish();
        Assert.True((await first.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).Success);
    }

    [Fact]
    public async Task A_one_at_a_time_queue_still_runs_one_at_a_time_without_wait_for_its_whole_queue()
    {
        using var temp = new TempUserData();
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        await using var _ = host;
        var output = new FakeOutput();
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        host.Runtime.Load([
            new Recipe { Id = "say", Name = "Say", Queue = "TTS", Steps = { Speak("%message%", ("wait", "true")) } },
        ]);
        host.Runtime.SetBlocking("TTS", true);
        var first = host.Runtime.RunAsync("say", new() { ["message"] = "one" });
        await Until(() => output.Texts.Contains("one"));
        var second = host.Runtime.RunAsync("say", new() { ["message"] = "two" });
        await Task.Delay(200);
        Assert.DoesNotContain(host.Speech.Messages, m => m.Text == "two");   // still waiting its turn

        output.Played.Single(p => p.Text == "one").Finish();
        Assert.True((await first.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        await Until(() => output.Texts.Contains("two"));
        output.Played.Single(p => p.Text == "two").Finish();
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).Success);
    }

    static async Task Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException();
            await Task.Delay(10);
        }
    }
}
