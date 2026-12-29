namespace Cuetra.Presentation;

/// <summary>
/// A busy show for the UI audit: many scenes, many inputs in every state, and moving levels.
/// It fills a connection that is not connected to anything, so the audit can picture Live without OBS.
/// </summary>
public static class LiveSample
{
    public static void Fill(AppLink link, int scenes = 60, int inputs = 40)
    {
        var names = Enumerable.Range(1, scenes).Select(i => i switch
        {
            1 => "Starting soon",
            2 => "Just chatting",
            3 => "Gameplay",
            4 => "Be right back",
            5 => "Ending",
            _ => $"Scene {i:00}",
        }).ToList();
        link.Scenes = names;
        link.NestedScenes = new Dictionary<string, IReadOnlyList<string>> { ["Gameplay"] = ["Scene 06", "Scene 07"] };
        link.NestingKnown = true;
        link.NestingReported = true;
        link.Scene = "Gameplay";
        var audio = Enumerable.Range(1, inputs).Select(i => new AudioSource(
            i switch { 1 => "Mic", 2 => "Desktop audio", 3 => "Game capture", 4 => "Music", 5 => "Discord", _ => $"Audio {i:00}" },
            Muted: i % 7 == 0,
            VolumeDb: i == 1 ? 0 : -i * 0.7,
            Monitor: i % 5 == 0 ? AudioMonitor.MonitorAndOutput : i == 5 ? AudioMonitor.MonitorOnly : AudioMonitor.Off,
            Active: i % 3 != 0)).ToList();
        link.Audio = audio;
        link.Streaming = "Live";
        link.StreamingSince = DateTime.UtcNow - new TimeSpan(1, 42, 7);
        link.Recording = "Off";
    }

    /// <summary>One frame of levels: every input that is on air and not muted gets a level that moves with the frame.</summary>
    public static void Pulse(AppLink link, int frame)
    {
        var i = 0;
        foreach (var a in link.Audio)
        {
            i++;
            if (a.Muted || a.Active == false) continue;
            var wave = 0.45 + 0.4 * Math.Abs(Math.Sin((frame + i * 3) * 0.37));
            var level = (float)Math.Pow(10, (wave * 60 - 60) / 20);
            link.Meters.Set(a.Name, level, level * 0.8f);
        }
    }
}
