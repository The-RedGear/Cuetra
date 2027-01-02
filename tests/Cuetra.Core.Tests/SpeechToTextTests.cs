using Cuetra.Core.Activity;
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
        await Wait.Until(() => mic.Opened != 0);
        Assert.True(host.SpeechToText.Listening);
        var second = host.SpeechToText.ListenAsync(TimeSpan.FromSeconds(5), "", "other");   // shares the open mic
        mic.Speak("  hello chat  ");
        Assert.True((await run).Success);
        Assert.Equal("hello chat", await second);
        Assert.Equal(1, mic.Opened);
        Assert.Equal((TimeSpan.FromSeconds(5), "en-GB"), (mic.Longest, mic.Locale));
        Assert.Equal("hello chat|true", host.Variables.GetGlobal("said")!.Value);
        await Wait.Until(() => heard.Count != 0);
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
        await Wait.Until(() => mic.Opened != 0);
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

    /// <summary>Says each line in turn, one per listen, then waits until stopped.</summary>
    sealed class Talker(params string[] lines) : IDictation
    {
        int _next;
        public async Task<string> ListenAsync(TimeSpan longest, string locale, CancellationToken ct)
        {
            var i = Interlocked.Increment(ref _next) - 1;
            if (i < lines.Length) { await Task.Delay(5, ct); return lines[i]; }
            try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { }
            return "";
        }
    }

    [Fact]
    public async Task Live_captions_keep_listening_and_show_the_last_lines_until_turned_off()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.SpeechToText.Dictation = new Talker("hello chat", "welcome in", "this is a test", "last one");
        var heard = 0;
        host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == SpeechToText.HeardType) Interlocked.Increment(ref heard); return Task.CompletedTask; });

        // A practice run never turns the mic on
        Assert.True((await host.Runtime.RunStepsAsync("t", [Make.Step("stt.captions", ("state", "On"))], null, simulated: true)).Success);
        Assert.False(host.SpeechToText.CaptionsOn);

        var run = await host.Runtime.RunStepsAsync("t", [Make.Step("stt.captions")], null, simulated: false);   // Toggle
        Assert.True(run.Success, run.Error);
        Assert.True(host.SpeechToText.CaptionsOn);
        var file = Path.Combine(d.Paths.Overlays, "Text", SpeechToText.CaptionsText);
        // Read like OBS does: the file can be mid-replace for a moment.
        static string Read(string f) { try { return File.ReadAllText(f); } catch (IOException) { return ""; } }
        await PresentationTests.Until(() => File.Exists(file) && Read(file).Contains("last one"));
        Assert.Equal(["welcome in", "this is a test", "last one"], Read(file).Split(Environment.NewLine));   // the last three
        await PresentationTests.Until(() => Volatile.Read(ref heard) == 4);
        var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /captions.json HTTP/1.1").Body);
        Assert.Contains("\"on\":true", json);
        Assert.Contains("\"text\":\"last one\"", json);
        Assert.Contains("/captions.json", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /captions HTTP/1.1").Body));

        run = await host.Runtime.RunStepsAsync("t", [Make.Step("stt.captions", ("state", "Off"))], null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.False(host.SpeechToText.CaptionsOn);
        Assert.Contains("\"lines\":[]", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /captions.json HTTP/1.1").Body));
    }

    [Fact]
    public async Task A_caption_written_while_OBS_holds_the_file_still_gets_there()
    {
        using var d = new TempUserData();
        var folder = Path.Combine(d.Paths.Overlays, "Text");
        var log = new ActivityLog();
        var stt = new SpeechToText(new EventBus(log), log, null, folder);
        var file = Path.Combine(folder, SpeechToText.CaptionsText);
        stt.Caption("first", final: true);
        // A reader that keeps the file open, the way OBS or a busy PC can, longer than a quick retry waits.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stt.Caption("second", final: true);
            await Task.Delay(500);
        }
        await Wait.Until(() => LiveFile.Read(file) == "first" + Environment.NewLine + "second", "the newest words in the file");
        Assert.DoesNotContain(log.Snapshot(), e => e.Message.Contains("Could not write"));
    }

    [Fact]
    public async Task Live_captions_stop_with_a_reason_when_there_is_no_microphone()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.SpeechToText.Dictation = new FakeMic { Fail = "Windows found no microphone to listen to." };
        Assert.True(host.SpeechToText.StartCaptions(""));
        await PresentationTests.Until(() => !host.SpeechToText.CaptionsOn);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Live captions stopped: Windows found no microphone to listen to.");
    }
}
