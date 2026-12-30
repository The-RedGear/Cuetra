using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>Listen for speech and Stop listening with a pretend microphone.</summary>
public class SpeechToTextTests
{
    /// <summary>Hears Words when Speak is called, or "" when stopped first; Fail makes it say why it cannot listen.</summary>
    sealed class FakeMic : IDictation
    {
        public int Opened;
        public string? Fail;
        public TimeSpan Longest;
        public string Locale = "";
        readonly TaskCompletionSource<string> _said = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Speak(string words) => _said.TrySetResult(words);
        public async Task<string> ListenAsync(TimeSpan longest, string locale, CancellationToken ct)
        {
            Interlocked.Increment(ref Opened);
            (Longest, Locale) = (longest, locale);
            if (Fail is not null) throw new InvalidOperationException(Fail);
            try { return await _said.Task.WaitAsync(ct); }
            catch (OperationCanceledException) { return "so far"; }   // stopped: what was said so far
        }
    }

    [Fact]
    public async Task Listen_sets_speechText_fires_Speech_heard_and_writes_the_text_file_and_overlay_data()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var mic = new FakeMic();
        host.SpeechToText.Dictation = mic;
        var heard = new List<ShowEvent>();
        host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == SpeechToText.HeardType) lock (heard) heard.Add(ev); return Task.CompletedTask; });

        var run = host.Runtime.RunStepsAsync("Push to talk", [Make.Step(SpeechToText.ListenStep, ("seconds", "5"), ("language", "en-GB")), Make.Step("global.set", ("name", "said"), ("value", "%speechText%|%speechHeard%"))], null, simulated: false);
        for (var i = 0; i < 100 && mic.Opened == 0; i++) await Task.Delay(10);
        Assert.True(host.SpeechToText.Listening);
        var second = host.SpeechToText.ListenAsync(TimeSpan.FromSeconds(5), "", "other");   // shares the open mic
        mic.Speak("  hello chat  ");
        Assert.True((await run).Success);
        Assert.Equal("hello chat", await second);
        Assert.Equal(1, mic.Opened);
        Assert.Equal((TimeSpan.FromSeconds(5), "en-GB"), (mic.Longest, mic.Locale));
        Assert.Equal("hello chat|true", host.Variables.GetGlobal("said")!.Value);
        for (var i = 0; i < 100 && heard.Count == 0; i++) await Task.Delay(10);
        Assert.Equal(("hello chat", "Push to talk"), (heard.Single().Data["speechText"], heard.Single().Data["speechFrom"]));
        Assert.Equal("hello chat", File.ReadAllText(host.SpeechToText.TextPath!));
        Assert.Contains("hello chat", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /speech-to-text.json HTTP/1.1").Body));
    }

    [Fact]
    public async Task Stop_listening_ends_it_early_and_problems_and_practice_runs_say_so()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var mic = new FakeMic();
        host.SpeechToText.Dictation = mic;

        var run = host.Runtime.RunStepsAsync("t", [Make.Step(SpeechToText.ListenStep), Make.Step("global.set", ("name", "said"), ("value", "%speechText%"))], null, simulated: false);
        for (var i = 0; i < 100 && mic.Opened == 0; i++) await Task.Delay(10);
        Assert.True((await host.Runtime.RunStepsAsync("t", [Make.Step(SpeechToText.StopStep)], null, simulated: false)).Success);
        Assert.True((await run).Success);
        Assert.Equal("so far", host.Variables.GetGlobal("said")!.Value);
        Assert.False(host.SpeechToText.Stop());   // nothing to stop now

        Assert.Contains("1 to 120 seconds", (await host.Runtime.RunStepsAsync("t", [Make.Step(SpeechToText.ListenStep, ("seconds", "500"))], null, simulated: false)).Error);

        var broken = new FakeMic { Fail = "Windows found no microphone to listen to." };
        host.SpeechToText.Dictation = broken;
        Assert.Equal("Listen for speech: Windows found no microphone to listen to.", (await host.Runtime.RunStepsAsync("t", [Make.Step(SpeechToText.ListenStep)], null, simulated: false)).Error);

        var practice = await host.Runtime.RunStepsAsync("t", [Make.Step(SpeechToText.ListenStep)], null, simulated: true);
        Assert.True(practice.Success);
        Assert.Equal(1, broken.Opened);   // a practice run never opens the mic
    }
}
