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
    public async Task Speech_that_is_no_command_is_not_taken_for_the_only_command_there_is()
    {
        // Bug: with one command and Dictation off, Windows could only answer with that command, so
        // everything said came back as "testing" and ran it.
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var vc = host.VoiceControl;
        vc.SaveSettings(false, "en-US", 30, false);
        vc.SaveCommand(null, new VoiceCommand { Name = "Test", Phrases = "testing" });
        host.Runtime.Load(new[]
        {
            On("cmd", VoiceControl.CommandType, null, "COMMAND %spokenText%"),
            On("dict", VoiceControl.DictationType, null, "DICTATION %spokenText%"),
        });

        await Hear(host, "the weather is really nice today", "I am going to play a game with my friends", "testing");
        var log = Log(host);
        Assert.Equal(1, host.Activity.Snapshot().Count(e => e.Message == "COMMAND testing"));
        Assert.DoesNotContain("DICTATION", log);
        var missed = vc.HeardLog.Where(h => h.Kind != VoiceHeardKind.Ran).ToList();
        Assert.NotEmpty(missed);
        Assert.All(missed, h => Assert.NotEqual("testing", h.Text, StringComparer.OrdinalIgnoreCase));
        Assert.All(missed, h => Assert.Equal(VoiceHeardKind.NotACommand, h.Kind));
    }

    /// <summary>A pretend mic that plays a sound file, 20 ms at a time, like WindowsMic does.</summary>
    sealed class FileMic(MemoryStream sound) : Cuetra.Core.PngTuber.IMicInput
    {
        public string? Opened;
        public bool Closed;
        public IReadOnlyList<string> Devices() => ["Desk mic", "Headset"];
        public IDisposable Listen(string? device, Action<short[], int> heard)
        {
            if (device is { Length: > 0 } && !Devices().Contains(device)) throw new InvalidOperationException("Windows has no mic by that name now. It may be unplugged.");
            Opened = device;
            var cts = new CancellationTokenSource();
            var bytes = sound.ToArray();
            _ = Task.Run(async () =>
            {
                var block = new short[320];
                for (var at = 0; !cts.IsCancellationRequested; at += 640)
                {
                    var n = 0;
                    if (at < bytes.Length) { n = Math.Min(320, (bytes.Length - at) / 2); Buffer.BlockCopy(bytes, at, block, 0, n * 2); }
                    if (n < 320) Array.Clear(block, n, 320 - n);   // silence after the file, like a quiet room
                    heard(block, 320);
                    try { await Task.Delay(at < bytes.Length ? 5 : 20, cts.Token); } catch (OperationCanceledException) { }
                }
            });
            return new Stop(() => { Closed = true; cts.Cancel(); });
        }
        sealed class Stop(Action a) : IDisposable { public void Dispose() => a(); }
    }

    [Fact]
    public async Task Voice_control_listens_to_the_mic_picked_and_says_when_it_is_gone()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
            await MicPicked(host);
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal("Old USB mic", again.VoiceControl.Settings.Mic);
            // Set to start with Cuetra: it waits for the app's mics, then says why it can not open this one.
            again.VoiceControl.SaveSettings(true, "en-US", 30, false);
        }
        await using var third = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.False(third.VoiceControl.Listening);
        third.VoiceControl.MicsReady();
        Assert.Contains("can not pick a mic", third.VoiceControl.Status);
    }

    static async Task MicPicked(ShowHost host)
    {
        var mic = new FileMic(Spoken("switch to camera"));
        host.PngTubers.Mic = mic;
        var vc = host.VoiceControl;
        Assert.Equal(["Desk mic", "Headset"], vc.Microphones());
        vc.SaveSettings(false, "en-US", 30, false, "Headset");
        vc.SaveCommand(null, new VoiceCommand { Name = "Camera", Phrases = "switch to camera" });
        host.Runtime.Load(new[] { On("cmd", VoiceControl.CommandType, null, "COMMAND %spokenText%") });

        Assert.True(vc.StartListening(), vc.Status);
        Assert.Equal("Headset", mic.Opened);
        for (var i = 0; i < 300 && !Log(host).Contains("COMMAND switch to camera"); i++) await Task.Delay(100);
        await host.Runtime.DrainAsync();
        Assert.True(Log(host).Contains("COMMAND switch to camera"), vc.Status + " | heard: " + string.Join(", ", vc.HeardLog.Select(h => h.Text + " " + h.Kind)));
        vc.StopListening();
        Assert.True(mic.Closed);

        vc.SaveSettings(false, "en-US", 30, false, "Old USB mic");
        Assert.Equal("Old USB mic", vc.Settings.Mic);
        Assert.False(vc.StartListening());
        Assert.Contains("Old USB mic", vc.Status);
        Assert.Contains("unplugged", vc.Status);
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

        // Microphone: Windows default first, then the mics, and a saved one that is unplugged still shows.
        Assert.Equal([VoiceControlPage.DefaultMic], page.Mics);
        host.PngTubers.Mic = new FileMic(new MemoryStream());
        page.Mic = "Headset";
        Assert.Equal("Headset", host.VoiceControl.Settings.Mic);
        Assert.Equal([VoiceControlPage.DefaultMic, "Desk mic", "Headset"], page.Mics);
        host.VoiceControl.SaveSettings(false, "", 45, true, "Gone mic");
        Assert.Equal([VoiceControlPage.DefaultMic, "Desk mic", "Headset", "Gone mic"], page.Mics);
        page.Mic = VoiceControlPage.DefaultMic;
        Assert.Equal("", host.VoiceControl.Settings.Mic);
        Assert.Equal(45, host.VoiceControl.Settings.Confidence);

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

    [Fact]
    public async Task Heard_keeps_what_ran_and_what_was_too_unsure_with_the_command_it_was_close_to()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var vc = host.VoiceControl;
        vc.SaveSettings(false, "en-US", 30, false);
        vc.SaveCommand(null, new VoiceCommand { Name = "Camera", Phrases = "switch to camera" });
        vc.SaveCommand(null, new VoiceCommand { Name = "Picky", Phrases = "start the raid", OwnConfidence = true, Confidence = 100 });

        await Hear(host, "switch to camera", "start the raid");
        var log = vc.HeardLog;
        var ran = Assert.Single(log, h => h.Kind == VoiceHeardKind.Ran);
        Assert.Equal("Camera", ran.Command);
        Assert.Equal(1, vc.FiredToday("camera"));
        var missed = Assert.Single(log, h => h.Command == "Picky");
        Assert.Equal(VoiceHeardKind.TooUnsure, missed.Kind);
        Assert.Equal(100, missed.Needed);
        Assert.Same(log[0], log.OrderByDescending(h => h.At).First());   // newest first
    }

    [Fact]
    public async Task The_page_shows_heard_lines_and_turns_one_into_a_word_or_a_command()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var vc = host.VoiceControl;
        vc.SaveCommand(null, new VoiceCommand { Name = "Scene: gameplay", Phrases = "go to game", Location = VoiceControl.Exact });
        var r = new Recipe { Id = "g", Name = "Switch to Game scene", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = VoiceControl.CommandType, Source = VoiceControl.Source, EventName = "scene: gameplay" } } };
        r.Steps.Add(Make.Step("log", ("message", "x")));
        host.Runtime.Load(new[] { r });
        var now = DateTimeOffset.Now;
        vc.Log(new VoiceHeard(now.AddSeconds(-3), "go to game", 91, "Scene: gameplay", VoiceHeardKind.Ran, 60));
        vc.Log(new VoiceHeard(now.AddSeconds(-2), "go to gamer", 52, "Scene: gameplay", VoiceHeardKind.TooUnsure, 60));
        vc.Log(new VoiceHeard(now.AddSeconds(-1), "that was so close", 88, null, VoiceHeardKind.NotACommand, 60));

        var ui = new PresentationTests.FakeShell();
        var page = new VoiceControlPage(host, ui);
        Assert.Equal(["\"that was so close\"", "\"go to gamer\"", "\"go to game\""], page.Heard.Select(h => h.Said));
        Assert.Equal("No command, 88%", page.Heard[0].Outcome);
        Assert.Equal("Close to Scene: gameplay, 52%, under 60%", page.Heard[1].Outcome);
        Assert.Equal("warn", page.Heard[1].Tone);
        Assert.Equal("ok", page.Heard[2].Tone);
        var row = Assert.Single(page.Commands);
        Assert.Equal(["\"go to game\""], row.Words);
        Assert.Equal("Runs Switch to Game scene", row.Runs);
        Assert.Equal("ran once today", row.Fired);

        page.HeardFilter = 2;
        Assert.Equal(2, page.Heard.Count);
        page.HeardFilter = 1;
        Assert.Single(page.Heard);
        page.HeardFilter = 0;

        // The near miss becomes another word for the command it was close to.
        var add = page.Heard[1].BuildMenu().Single(m => m.Header == "Add it to Scene: gameplay");
        add.Command!.Execute(null);
        Assert.Equal(["go to game", "go to gamer"], vc.Settings.Commands.Single().PhraseList());
        Assert.Equal(2, page.Commands.Single().Words.Count);
        // Adding it again changes nothing.
        Assert.False(vc.AddPhrase("scene: gameplay", "Go To Gamer"));

        // Anything said can start a new command with it as the words.
        page.Heard[0].BuildMenu().Single(m => m.Header == "Make it a command...").Command!.Execute(null);
        var dlg = Assert.IsType<VoiceCommandDialog>(ui.Dialogs.Last());
        Assert.Equal("that was so close", dlg.Phrases);
    }
}
