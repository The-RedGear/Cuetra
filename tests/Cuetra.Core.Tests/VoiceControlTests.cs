using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Real Windows speech recognition, fed a sound file that a Windows voice spoke, so no microphone is needed.</summary>
public class VoiceControlTests
{
    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    /// <summary>16 kHz 16-bit mono speech, with a pause before and after, the way the recognizer hears a microphone.</summary>
    internal static MemoryStream Spoken(params string[] sentences)
    {
        var ms = new MemoryStream();
        using (var synth = new SpeechSynthesizer())
        {
            synth.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            synth.Rate = -1;
            var p = new PromptBuilder();
            p.AppendBreak(TimeSpan.FromMilliseconds(600));
            foreach (var s in sentences)
            {
                p.AppendText(s);
                p.AppendBreak(TimeSpan.FromMilliseconds(1200));
            }
            synth.Speak(p);
        }
        ms.Position = 0;
        return ms;
    }

    static Recipe On(string id, string type, string? command, string log)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, Source = VoiceControl.Source, EventName = command } } };
        r.Steps.Add(Make.Step("log", ("message", log)));
        return r;
    }

    static async Task Hear(ShowHost host, params string[] sentences)
    {
        Assert.True(host.VoiceControl.StartListening(Spoken(sentences)), host.VoiceControl.Status);
        var finished = host.VoiceControl.Finished;
        Assert.Same(finished, await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(30))));
        await Task.Delay(100);
        await host.Runtime.DrainAsync();
    }

    [Fact]
    public async Task Spoken_commands_fire_with_streamer_bot_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var vc = host.VoiceControl;
        vc.SaveSettings(false, "en-US", 30, false);
        vc.SaveCommand(null, new VoiceCommand { Name = "Camera", Phrases = "switch to camera\ncamera scene", Location = VoiceControl.Exact });
        vc.SaveCommand(null, new VoiceCommand { Name = "Say", Phrases = "tell chat", Location = VoiceControl.Start });
        host.Runtime.Load(new[]
        {
            On("any", VoiceControl.CommandType, null, "HEARD %spokenCommand% | %spokenText% | %spokenTextInput% | %spokenTextConfidencePercent%"),
            On("camera", VoiceControl.CommandType, "camera", "CAMERA"),
        });

        await Hear(host, "switch to camera", "tell chat hello everyone");
        var log = Log(host);
        Assert.Contains("HEARD switch to camera | switch to camera |  | ", log);
        Assert.Contains("CAMERA", log);
        Assert.Matches(@"HEARD tell chat \| tell chat hello everyone \| hello everyone \| \d", log);
        Assert.Equal(1, host.Activity.Snapshot().Count(e => e.Message == "CAMERA"));
        Assert.False(vc.Listening);
    }

    [Fact]
    public async Task Turned_off_commands_and_low_confidence_do_nothing_and_dictation_hears_the_rest()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var vc = host.VoiceControl;
        vc.SaveSettings(false, "en-US", 30, true);
        vc.SaveCommand(null, new VoiceCommand { Name = "Camera", Phrases = "switch to camera" });
        vc.SaveCommand(null, new VoiceCommand { Name = "Picky", Phrases = "start the raid", OwnConfidence = true, Confidence = 100 });
        Assert.False(vc.SetCommandEnabled("camera", false));
        host.Runtime.Load(new[]
        {
            On("cmd", VoiceControl.CommandType, null, "COMMAND %spokenText%"),
            On("dict", VoiceControl.DictationType, null, "DICTATION %spokenText%"),
        });
        await Hear(host, "the weather is nice today");
        var log = Log(host);
        Assert.DoesNotContain("COMMAND", log);
        Assert.Contains("DICTATION ", log);
    }

    [Fact]
    public async Task Settings_are_checked_saved_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var vc = host.VoiceControl;
            Assert.False(vc.StartListening(new MemoryStream()));
            Assert.Contains("nothing to listen for", vc.Status);
            Assert.Contains("phrase", Assert.Throws<ArgumentException>(() => vc.SaveCommand(null, new VoiceCommand { Name = "A" })).Message);
            Assert.Contains("Exact, Start or Anywhere", Assert.Throws<ArgumentException>(() => vc.SaveCommand(null, new VoiceCommand { Name = "A", Phrases = "a", Location = "Middle" })).Message);
            vc.SaveCommand(null, new VoiceCommand { Name = "A", Phrases = "hello there", Location = "start" });
            Assert.Contains("already", Assert.Throws<ArgumentException>(() => vc.SaveCommand(null, new VoiceCommand { Name = "a", Phrases = "x" })).Message);
            vc.SaveSettings(true, "xx-NOPE", 55, false);
            Assert.False(vc.Listening);
        }
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(VoiceControl.Start, Assert.Single(host.VoiceControl.Settings.Commands).Location);
            Assert.Equal(55, host.VoiceControl.Settings.Confidence);
            Assert.Contains("Windows has no speech recognition for xx", Log(host), StringComparison.OrdinalIgnoreCase);
        }
        var path = Path.Combine(d.Paths.Services, "voice-control.json");
        File.WriteAllText(path, "{ nope");
        await using var broken = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Contains("voice-control.json could not be read", Log(broken));
        Assert.Throws<InvalidOperationException>(() => broken.VoiceControl.SaveSettings(false, "", 50, false));
        Assert.Equal("{ nope", File.ReadAllText(path));
        Assert.True(Catalog.Triggers.Single(t => t.Type == VoiceControl.CommandType).Live);
        Assert.True(Catalog.Triggers.Single(t => t.Type == VoiceControl.DictationType).Live);
    }

    [Fact]
    public async Task The_page_adds_commands_turns_them_off_and_saves_settings()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new VoiceControlPage(host);
        Assert.True(page.NoCommands);
        var dlg = new VoiceCommandDialog(host, null) { Name = "Raid", Phrases = "start the raid\nraid now", Location = VoiceControl.Anywhere };
        dlg.Ok.Execute(null);
        Assert.Null(dlg.Error);
        var bad = new VoiceCommandDialog(host, null) { Name = "X", Phrases = "x", Confidence = "lots" };
        bad.Ok.Execute(null);
        Assert.Contains("0 to 100", bad.Error);
        var row = Assert.Single(page.Commands);
        Assert.Equal("\"start the raid\", \"raid now\"", row.Phrases);
        Assert.Equal("Anywhere in a sentence", row.Where);
        row.On = false;
        Assert.False(host.VoiceControl.Settings.Commands.Single().Enabled);
        page.Confidence = "45";
        page.Confidence = "200";
        page.Dictation = true;
        Assert.Equal(45, host.VoiceControl.Settings.Confidence);
        Assert.True(host.VoiceControl.Settings.Dictation);
        Assert.Equal("45", page.Confidence);

        var r = new Recipe { Id = "r", Name = "r" };
        r.Steps.Add(Make.Step("voice-control.command-state", ("command", "raid"), ("turn", "on")));
        r.Steps.Add(Make.Step("log", ("message", "NOW %voiceCommandEnabled%")));
        var missing = new Recipe { Id = "m", Name = "m" };
        missing.Steps.Add(Make.Step("voice-control.command-state", ("command", "Nope")));
        host.Runtime.Load(new[] { r, missing });
        await host.Runtime.RunAsync("r");
        await host.Runtime.RunAsync("m");
        await host.Runtime.DrainAsync();
        Assert.True(host.VoiceControl.Settings.Commands.Single().Enabled);
        Assert.Contains("NOW true", Log(host));
        Assert.Contains("there is no voice command called Nope", Log(host));
    }
}
