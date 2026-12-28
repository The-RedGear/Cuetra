using System.IO;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Voice;

namespace Cuetra.Desktop;

/// <summary>
/// --speech-timing report.txt (with --userdata): plays messages that swap between two Windows voices
/// and a sound, at volume 0 so nothing is heard, and writes how long each hand-over is quiet and
/// where the time goes. Adds two voices and a sound for the check and takes them away after.
/// Connects to nothing.
/// </summary>
internal static class SpeechTimingCheck
{
    public static async Task RunAsync(ShowHost host, string report)
    {
        var timed = new TimedOutput(host.Speech.Output ?? throw new InvalidOperationException("No audio output."));
        host.Speech.Output = timed;
        var windows = host.Speech.Engine(VoiceAlias.WindowsEngineId)?.Voices() ?? Array.Empty<EngineVoice>();
        if (windows.Count < 2) throw new InvalidOperationException("The check needs two Windows voices.");
        var a = host.Voices.Save(new VoiceAlias { Name = "Timing A", EngineVoice = windows[0].Id });
        var b = host.Voices.Save(new VoiceAlias { Name = "Timing B", EngineVoice = windows[1].Id });
        var blip = Path.Combine(host.Paths.Voice, "timing-blip.wav");
        AtomicFile.WriteAllBytes(blip, SpeechQueue.Bleep().ToWav());
        var sound = host.Voices.SaveSound(new VoiceSound { Name = "timingblip", Files = [blip] });
        var lines = new List<string> { $"Speech hand-over timing, {DateTime.Now:yyyy-MM-dd HH:mm}. Voices: {windows[0].Name}, {windows[1].Name}." };
        try
        {
            // Warm up once, like a show that has been running a while.
            await host.Speech.Speak(new SpeechAsk("[Timing A] Ready. [Timing B] Ready.", VolumePercent: 0)).Spoken;
            timed.Clear();
            for (var i = 0; i < 3; i++)
                await host.Speech.Speak(new SpeechAsk("[Timing A] The first voice says this line. [Timing B] Now the second voice answers it. [timingblip] [Timing A] And the first voice is back. [Timing B] Last word.", VolumePercent: 0)).Spoken;
            lines.Add(TimedOutput.Report("Inside one message (voice to voice, voice to sound, sound to voice):", TimedOutput.Gaps(timed.Clips)));
            timed.Clear();
            var waits = new List<SpeechMessage>();
            for (var i = 0; i < 4; i++) waits.Add(host.Speech.Speak(new SpeechAsk(i % 2 == 0 ? "[Timing A] One message." : "[Timing B] The next message.", VolumePercent: 0)));
            foreach (var w in waits) await w.Spoken;
            lines.Add(TimedOutput.Report("Message to message (queued back to back):", TimedOutput.Gaps(timed.Clips)));
        }
        finally
        {
            host.Voices.Delete(a.Id);
            host.Voices.Delete(b.Id);
            host.Voices.DeleteSound(sound.Id);
            File.Delete(blip);
        }
        AtomicFile.WriteAllText(report, string.Join(Environment.NewLine, lines));
    }
}
