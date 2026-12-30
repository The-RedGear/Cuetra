using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;
namespace Cuetra.Core.Tests;
public class ZzRealVoiceProbe
{
    [Fact]
    public async Task Probe()
    {
        var src = Environment.GetEnvironmentVariable("PROBE_VOICE");
        if (src is null) return;
        using var d = new TempUserData();
        foreach (var f in new[] { "voices.json", "services.json" }) File.Copy(Path.Combine(src, f), Path.Combine(d.Paths.Voice, f), true);
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var output = new FakeOutput { AutoFinish = true };
        host.Speech.Output = output;
        var echo = new List<AudioFilter> { new() { Type = "echo", Settings = { ["delay"] = "800", ["repeats"] = "0" } } };
        async Task<string> Say(SpeechAsk ask)
        {
            var m = host.Speech.Speak(ask);
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(90));
            var a = output.Audio.Last();
            return $"{a.Duration.TotalSeconds:0.00}s parts={m.Parts.Count} tag={string.Join(",", m.Parts.Select(p => p.TagFilters.Count))} status={m.Status}";
        }
        var lines = new List<string>
        {
            "plain " + await Say(new SpeechAsk("testing one two", "Wallace")),
            "msgfilter " + await Say(new SpeechAsk("testing one two", "Wallace", Filters: echo)),
            "tag " + await Say(new SpeechAsk("[echo] testing one two", "Wallace")),
        };
        lines.AddRange(host.Activity.Snapshot().Select(e => "ACT " + e.Level + " " + e.Message));
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "probe-out.txt"), lines);
    }
}
