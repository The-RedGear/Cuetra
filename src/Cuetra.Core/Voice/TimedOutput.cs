using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Cuetra.Core.Voice;

/// <summary>
/// Wraps an audio output and writes down when each clip was asked for, when it started, when the
/// player said it ended, and how much silence it has at each end. From that, how long the quiet
/// stretch is when one voice or sound hands over to the next, and where that time goes.
/// </summary>
public sealed class TimedOutput(IAudioOutput inner) : IAudioOutput
{
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly List<Clip> _clips = new();

    /// <summary>One clip, in milliseconds since the wrapper was made.</summary>
    public sealed class Clip
    {
        public double Asked { get; init; }
        /// <summary>When Play returned: the device is open and has the audio.</summary>
        public double Started { get; init; }
        public double Finished { get; internal set; } = double.NaN;
        public double Length { get; init; }
        public double Lead { get; init; }
        public double Tail { get; init; }
    }

    public IReadOnlyList<Clip> Clips { get { lock (_clips) return _clips.ToList(); } }
    public void Clear() { lock (_clips) _clips.Clear(); }

    public IReadOnlyList<string> Devices() => inner.Devices();

    public IPlayback Play(SpeechAudio audio, string? device, int volume)
    {
        var asked = Now;
        var playback = inner.Play(audio, device, volume);
        var (lead, tail) = AudioLevel.Silence(audio);
        var clip = new Clip { Asked = asked, Started = Now, Length = audio.Duration.TotalMilliseconds, Lead = lead.TotalMilliseconds, Tail = tail.TotalMilliseconds };
        lock (_clips) _clips.Add(clip);
        _ = playback.Finished.ContinueWith(_ => clip.Finished = Now, TaskContinuationOptions.ExecuteSynchronously);
        return playback;
    }

    double Now => _clock.Elapsed.TotalMilliseconds;

    /// <summary>One hand-over from a clip to the next, in milliseconds.</summary>
    /// <param name="Tail">Silence at the end of the clip before.</param>
    /// <param name="LateEnd">How long after its audio ran out the player said it had ended.</param>
    /// <param name="Queue">From that to asking for the next clip.</param>
    /// <param name="Open">Asking for the next clip until it started.</param>
    /// <param name="Lead">Silence at the start of the next clip.</param>
    public sealed record Gap(double Tail, double LateEnd, double Queue, double Open, double Lead)
    {
        /// <summary>The quiet stretch a viewer hears, from the last sound of one clip to the first of the next.</summary>
        public double Total => Tail + LateEnd + Queue + Open + Lead;
    }

    /// <summary>The hand-overs between clips that played one after another, in order.</summary>
    public static IReadOnlyList<Gap> Gaps(IReadOnlyList<Clip> clips)
    {
        var gaps = new List<Gap>();
        for (var i = 1; i < clips.Count; i++)
        {
            var (a, b) = (clips[i - 1], clips[i]);
            if (double.IsNaN(a.Finished) || b.Asked < a.Finished) continue;   // they overlapped: not a hand-over
            gaps.Add(new Gap(a.Tail, a.Finished - (a.Started + a.Length), b.Asked - a.Finished, b.Started - b.Asked, b.Lead));
        }
        return gaps;
    }

    /// <summary>A plain table of the hand-overs, then the average and the worst.</summary>
    public static string Report(string title, IReadOnlyList<Gap> gaps)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(title);
        sb.AppendLine("  gap ms | tail  late-end  queue  open  lead");
        foreach (var g in gaps)
            sb.AppendLine(string.Format(c, "  {0,6:0} | {1,4:0}  {2,8:0}  {3,5:0}  {4,4:0}  {5,4:0}", g.Total, g.Tail, g.LateEnd, g.Queue, g.Open, g.Lead));
        if (gaps.Count > 0)
        {
            sb.AppendLine(string.Format(c, "  average {0:0} ms, worst {1:0} ms, over {2} hand-overs", gaps.Average(g => g.Total), gaps.Max(g => g.Total), gaps.Count));
            sb.AppendLine(string.Format(c, "  average parts: tail {0:0}, late end {1:0}, queue {2:0}, open {3:0}, lead {4:0}",
                gaps.Average(g => g.Tail), gaps.Average(g => g.LateEnd), gaps.Average(g => g.Queue), gaps.Average(g => g.Open), gaps.Average(g => g.Lead)));
        }
        return sb.ToString();
    }
}
