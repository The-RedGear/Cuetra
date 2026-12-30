using System.Globalization;
using System.Speech.Recognition;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>Turns what you say into text, once. Windows dictation by default; tests use a pretend one.</summary>
public interface IDictation
{
    /// <summary>Listens to the default microphone until you stop talking, the time runs out or ct is cancelled. Returns the words, or "" when nothing was understood. Throws InvalidOperationException with a readable reason when it cannot listen.</summary>
    Task<string> ListenAsync(TimeSpan longest, string locale, CancellationToken ct);
}

/// <summary>
/// Speech to text on demand: the Listen for speech step (start it from a hotkey for push to talk) hears one
/// sentence and gives %speechText%; Stop listening ends it early. What was heard also fires Speech heard,
/// goes to Overlays/Text/speech-to-text.txt and to browser sources (the speech-to-text event and
/// /speech-to-text.json), so captions can show it. Voice control's always-on Dictation is separate.
/// </summary>
public sealed class SpeechToText
{
    public const string Source = "cuetra";
    public const string HeardType = "speech-to-text.heard";
    public const string ListenStep = "stt.listen";
    public const string StopStep = "stt.stop";
    public const string TextName = "speech-to-text.txt";

    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly Recipes.Steps.AlertOverlay? _overlay;
    readonly string? _textFolder;
    readonly object _gate = new();
    Task<string>? _listening;
    CancellationTokenSource? _stop;
    string _last = "";

    public SpeechToText(EventBus bus, ActivityLog activity, Recipes.Steps.AlertOverlay? overlay = null, string? textFolder = null)
    {
        _bus = bus;
        _activity = activity;
        _overlay = overlay;
        _textFolder = textFolder;
        if (overlay is not null) overlay.SpeechToTextState = () => new { text = Last };
    }

    /// <summary>Windows dictation unless something else was set.</summary>
    public IDictation Dictation { get; set; } = new WindowsDictation();

    public bool Listening { get { lock (_gate) return _listening is { IsCompleted: false }; } }
    public string Last { get { lock (_gate) return _last; } }
    public string? TextPath => _textFolder is null ? null : Path.Combine(_textFolder, TextName);

    /// <summary>Hears one sentence. A second call while listening waits for the same words instead of opening the mic twice.</summary>
    public Task<string> ListenAsync(TimeSpan longest, string locale, string from)
    {
        lock (_gate)
        {
            if (_listening is { IsCompleted: false } open) return open;
            _stop = new CancellationTokenSource();
            _listening = RunAsync(longest, locale, from, _stop.Token);
            return _listening;
        }
    }

    /// <summary>Ends listening now: what was said so far still counts.</summary>
    public bool Stop()
    {
        lock (_gate)
        {
            if (_listening is not { IsCompleted: false }) return false;
            _stop?.Cancel();
            return true;
        }
    }

    async Task<string> RunAsync(TimeSpan longest, string locale, string from, CancellationToken ct)
    {
        var text = (await Dictation.ListenAsync(longest, locale, ct).ConfigureAwait(false)).Trim();
        if (text.Length == 0) return text;
        lock (_gate) _last = text;
        _overlay?.Send("speech-to-text", new { text });
        if (_textFolder is not null)
        {
            try
            {
                Directory.CreateDirectory(_textFolder);
                AtomicFile.WriteAllText(TextPath!, text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _activity.Warn("speech-to-text", $"Could not write {TextName} in Overlays/Text, so an OBS Text source there shows old words: {ex.Message}");
            }
        }
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = HeardType, Data = new Dictionary<string, object?> { ["speechText"] = text, ["speechFrom"] = from } });
        return text;
    }
}

/// <summary>Windows speech recognition in dictation mode, the engine Voice control uses.</summary>
public sealed class WindowsDictation : IDictation
{
    public Task<string> ListenAsync(TimeSpan longest, string locale, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Speech to text needs Windows.");
        var culture = locale.Trim().Length > 0 ? new CultureInfo(locale.Trim()) : CultureInfo.CurrentUICulture;
        var info = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.Name == culture.Name)
            ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName)
            ?? throw new InvalidOperationException($"Windows has no speech recognition for {culture.Name}. Add it in Windows Settings > Time and language > Speech, or pick another language.");
        var engine = new SpeechRecognitionEngine(info);
        try
        {
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToDefaultAudioDevice();
            engine.InitialSilenceTimeout = longest;
            engine.BabbleTimeout = longest;
            engine.EndSilenceTimeout = TimeSpan.FromSeconds(1.2);
        }
        catch (InvalidOperationException)
        {
            engine.Dispose();
            throw new InvalidOperationException("Windows found no microphone to listen to. Plug one in or pick a default recording device in Windows sound settings.");
        }
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var words = new List<string>();
        engine.SpeechRecognized += (_, e) => { lock (words) words.Add(e.Result.Text); };
        engine.RecognizeCompleted += (_, e) =>
        {
            lock (words) done.TrySetResult(string.Join(' ', words));
            engine.Dispose();
        };
        var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(longest + TimeSpan.FromSeconds(2));
        limit.Token.Register(() => { try { engine.RecognizeAsyncStop(); } catch (ObjectDisposedException) { } });
        engine.RecognizeAsync(RecognizeMode.Single);
        return done.Task.ContinueWith(t => { limit.Dispose(); return t.Result; }, TaskScheduler.Default);
    }
}
