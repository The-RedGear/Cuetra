using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Ads;

/// <summary>
/// Ads on stream: Overlays/Text/ads.txt for an OBS Text source ("Ad in 2:00", "Ad running, back in 1:30",
/// empty otherwise), the ads event and /ads.json for your own browser sources, and the /ads browser source.
/// </summary>
public sealed class AdOutputs : IDisposable
{
    public const string TextName = "ads.txt";
    readonly AdService _ads;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    string? _written;
    object? _sent;
    bool _warned, _disposed;

    public AdOutputs(AdService ads, AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        _ads = ads;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        overlay.AdsState = () => Payload(_ads.State());
        ads.Changed += Update;
    }

    public string TextFolder { get; }
    public string TextPath => Path.Combine(TextFolder, TextName);
    public string Url => _overlay.Url.TrimEnd('/') + "/ads";
    public string DataUrl => _overlay.Url.TrimEnd('/') + "/ads.json";

    /// <summary>
    /// What a page gets. Times are milliseconds since 1970 (UTC), null when there is none, so a page can
    /// count down by itself. Names are part of the overlay format, so do not rename them.
    /// </summary>
    public static object Payload(AdState s) => new
    {
        status = s.Status,
        display = s.Display,
        nextAdAt = s.Status == "upcoming" ? s.Schedule?.NextAdAt?.ToUnixTimeMilliseconds() : null,
        nextAdLength = s.Schedule?.NextAdLength ?? 0,
        endsAt = s.RunningEndsAt?.ToUnixTimeMilliseconds(),
        length = s.RunningLength,
        scheduled = s.RunningScheduled,
        snoozes = s.Schedule?.Snoozes ?? 0,
        snoozeRefreshAt = s.Schedule?.SnoozeRefreshAt?.ToUnixTimeMilliseconds(),
        prerollFree = s.PrerollLeft,
        now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    };

    /// <summary>The parts of the payload that change only when something happens, not every second.</summary>
    static object Key(AdState s) => (s.Status, s.Schedule?.NextAdAt, s.RunningEndsAt, s.Schedule?.Snoozes, s.Schedule?.PrerollFreeSeconds, s.ReadAt);

    /// <summary>Rewrites the text file when its words changed, and tells browser sources when the ads did.</summary>
    public void Update()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var s = _ads.State();
            var key = Key(s);
            if (!key.Equals(_sent))
            {
                _sent = key;
                _overlay.Send("ads", Payload(s));
            }
            if (_written == s.Display) return;
            try
            {
                Directory.CreateDirectory(TextFolder);
                AtomicFile.WriteAllText(TextPath, s.Display);
                _written = s.Display;
                _warned = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // OBS may hold the file for a moment. The next second tries again; say so once.
                if (!_warned) _activity.Warn("ads", $"Could not write Overlays/Text/{TextName} for OBS: {ex.Message}. Trying again.");
                _warned = true;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _ads.Changed -= Update;
    }
}
