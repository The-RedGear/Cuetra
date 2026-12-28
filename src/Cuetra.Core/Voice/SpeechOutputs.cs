using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>
/// Shows what is being said outside Cuetra, every way a creator might want it:
/// <list type="bullet">
/// <item>The captions browser source at /voice/captions, which shows each message while it is read.</item>
/// <item>Your own browser sources: a "speech" event on every change and /voice.json for a page that just opened.</item>
/// <item>OBS Text sources: Overlays/Text/now-speaking.txt (the words) and speaker.txt (who sent them),
/// both empty while nothing is being said.</item>
/// </list>
/// </summary>
public sealed class SpeechOutputs : IDisposable
{
    public const string NowSpeakingFile = "now-speaking.txt";
    public const string SpeakerFile = "speaker.txt";

    readonly SpeechQueue _queue;
    readonly VoiceStore _voices;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    string? _lastJson;
    (string Text, string Who)? _lastFiles;
    bool _warned;

    public string TextFolder { get; }

    public SpeechOutputs(SpeechQueue queue, VoiceStore voices, AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        _queue = queue;
        _voices = voices;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        overlay.SpeechState = Payload;
        queue.Changed += Update;
        // At start: the empty text files, so they are there to pick in OBS. No event: pages read /voice.json when they open.
        _lastJson = System.Text.Json.JsonSerializer.Serialize(Payload());
        Update(now: true);
    }

    /// <summary>What /voice.json and the "speech" event carry.</summary>
    public object Payload()
    {
        var m = _queue.Current;
        var part = _queue.CurrentPart;
        return new
        {
            speaking = m is not null,
            paused = _queue.IsPaused,
            waiting = _queue.Waiting,
            id = m?.Id,
            text = m?.Text ?? "",
            part = part?.Text ?? "",
            user = m?.ShownWho ?? "",
            platform = m?.Platform ?? "",
            voice = part?.Voice.Name ?? "",
            color = part?.Voice.Color ?? "",
        };
    }

    void Update() => Update(now: false);

    void Update(bool now)
    {
        var payload = Payload();
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        var m = _queue.Current;
        var files = (Text: m is null ? "" : _queue.CurrentPart?.Text ?? m.Text, Who: m?.ShownWho ?? "");
        bool send, write;
        lock (_gate)
        {
            send = json != _lastJson;
            _lastJson = json;
            write = _voices.Settings.WriteTextFiles && files != _lastFiles;
            if (write) _lastFiles = files;
        }
        if (send) _overlay.Send("speech", payload);
        if (!write) return;
        // Written on their own, newest wins: writing a file can take tens of milliseconds, and the
        // speech queue raises this between one message and the next, so it must not wait on the disk.
        lock (_gate)
        {
            _pending = files;
            if (_writing) return;
            _writing = true;
        }
        if (now) Flush(); else _ = Task.Run(Flush);
    }

    (string Text, string Who)? _pending;
    bool _writing;

    void Flush()
    {
        while (true)
        {
            (string Text, string Who) files;
            lock (_gate)
            {
                if (_pending is not { } next) { _writing = false; return; }
                files = next;
                _pending = null;
                _writing = true;
            }
            try
            {
                AtomicFile.WriteAllText(Path.Combine(TextFolder, NowSpeakingFile), files.Text);
                AtomicFile.WriteAllText(Path.Combine(TextFolder, SpeakerFile), files.Who);
                _warned = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (_warned) continue;
                _warned = true;
                _activity.Warn("voice", $"Could not write the speech text files in Overlays/Text ({ex.Message}). OBS Text sources reading them will not change until this is fixed.");
            }
        }
    }

    public void Dispose() => _queue.Changed -= Update;
}
