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
    public const string CaptionsStep = "stt.captions";
    public const string CaptionsText = "captions.txt";
    /// <summary>How many lines /captions.json and captions.txt keep.</summary>
    public const int CaptionLines = 3;
    /// <summary>The longest one listen inside captions waits for a sentence before starting the next.</summary>
    public static readonly TimeSpan CaptionListen = TimeSpan.FromSeconds(30);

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
        if (overlay is not null)
        {
            overlay.SpeechToTextState = () => new { text = Last };
            overlay.CaptionsState = CaptionsPayload;
        }
    }

    // ------------------------------------------------------------------ Live captions

    readonly List<string> _captions = new();
    CancellationTokenSource? _captionsStop;
    Task? _captionsLoop;

    public bool CaptionsOn { get { lock (_gate) return _captionsLoop is { IsCompleted: false }; } }
    public event Action? CaptionsChanged;

    string _partial = "";

    /// <summary>Live captions' settings, key and engine. Null: Windows dictation only, as in tests and before it was set.</summary>
    public CaptionsSetup? Setup { get; set; }

    /// <summary>Writes captions into an OBS Text source: (source, text). Set by the host; null without OBS.</summary>
    public Func<string, string, Task>? ObsText { get; set; }

    /// <summary>The finished lines on screen now, oldest first.</summary>
    public IReadOnlyList<string> CaptionLinesNow { get { lock (_gate) return _captions.ToList(); } }

    /// <summary>Caption words changed: a word arrived, a line finished or everything cleared.</summary>
    public event Action? CaptionsUpdated;

    /// <summary>The words of the line being said right now, before it is finished. Empty between lines.</summary>
    public string Partial { get { lock (_gate) return _partial; } }

    /// <summary>What /captions.json and the captions event give. Names are part of the overlay format.</summary>
    public object CaptionsPayload() { lock (_gate) return new { on = _captionsLoop is { IsCompleted: false }, lines = _captions.ToList(), text = _captions.LastOrDefault() ?? "", partial = _partial }; }

    /// <summary>Keeps listening, sentence after sentence, until StopCaptions. Each sentence is a caption and fires Speech heard.</summary>
    public bool StartCaptions(string locale)
    {
        var settings = Setup?.Load(p => _activity.Warn("speech-to-text", p)) ?? new CaptionSettings();
        if (locale.Trim().Length > 0) settings.Language = locale.Trim();
        ICaptionEngine? engine;
        try { engine = Setup?.Engine(settings); }
        catch (CaptionException e)
        {
            _activity.Error("speech-to-text", "Live captions did not start: " + e.Message);
            return false;
        }
        lock (_gate)
        {
            if (_captionsLoop is { IsCompleted: false }) return false;
            _captionsStop = new CancellationTokenSource();
            _obsSource = settings.ObsText.Trim();
            _captionsLoop = engine is null ? CaptionsAsync(settings.Language, _captionsStop.Token) : EngineAsync(engine, _captionsStop.Token);
        }
        _activity.Info("speech-to-text", engine is null
            ? "Live captions are on: Cuetra is listening to your microphone with Windows speech recognition."
            : "Live captions are on: Cuetra is listening to your microphone with AssemblyAI.");
        _overlay?.Send("captions", CaptionsPayload());
        CaptionsChanged?.Invoke();
        return true;
    }

    public bool StopCaptions()
    {
        Task? loop;
        lock (_gate)
        {
            if (_captionsLoop is not { IsCompleted: false }) return false;
            _captionsStop?.Cancel();
            loop = _captionsLoop;
            if (_listening is { IsCompleted: false }) _stop?.Cancel();
        }
        try { loop.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
        lock (_gate) { _captions.Clear(); _partial = ""; }
        Write(CaptionsText, "");
        ToObs("", force: true);
        _activity.Info("speech-to-text", "Live captions are off.");
        _overlay?.Send("captions", CaptionsPayload());
        CaptionsChanged?.Invoke();
        return true;
    }

    async Task CaptionsAsync(string locale, CancellationToken ct)
    {
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            string text;
            try { text = await ListenAsync(CaptionListen, locale, "captions").ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _activity.Error("speech-to-text", "Live captions stopped: " + ex.Message);
                break;
            }
            if (ct.IsCancellationRequested) break;
            if (text.Length == 0) { try { await Task.Delay(200, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; } continue; }
            Caption(text, final: true);
        }
        if (!ct.IsCancellationRequested)
        {
            lock (_gate) _captions.Clear();
            _overlay?.Send("captions", CaptionsPayload());
            CaptionsChanged?.Invoke();
        }
    }

    string _obsSource = "";
    long _lastPartialAt;

    /// <summary>
    /// A caption line from any engine: the words so far, or a finished line. Finished lines join the last few;
    /// words in progress show live, at most five times a second in the text file and OBS.
    /// </summary>
    internal void Caption(string text, bool final)
    {
        string lines;
        lock (_gate)
        {
            if (final)
            {
                if (text.Length > 0) _captions.Add(text);
                while (_captions.Count > CaptionLines) _captions.RemoveAt(0);
                _partial = "";
            }
            else _partial = text;
            lines = string.Join(Environment.NewLine, _partial.Length > 0 ? _captions.Append(_partial) : _captions);
        }
        _overlay?.Send("captions", CaptionsPayload());
        CaptionsUpdated?.Invoke();
        var now = Environment.TickCount64;
        if (!final && now - _lastPartialAt < 200) return;
        _lastPartialAt = final ? 0 : now;
        Write(CaptionsText, lines);
        ToObs(lines, force: final);
    }

    void ToObs(string lines, bool force)
    {
        string source;
        lock (_gate) source = _obsSource;
        if (source.Length == 0 || ObsText is not { } send) return;
        _ = Send();
        async Task Send()
        {
            try { await send(source, lines).ConfigureAwait(false); }
            catch (Exception e) when (force)
            {
                _activity.Warn("speech-to-text", $"Captions could not write to the OBS Text source \"{source}\": {e.Message}");
            }
            catch (Exception) { }   // a live word that missed is followed by the next one
        }
    }

    /// <summary>A line from a caption engine. A finished one is also what was heard, like Windows dictation's: Speech heard, %speechText% and speech-to-text.txt.</summary>
    void Line(string text, bool final)
    {
        Caption(text, final);
        if (!final || text.Length == 0) return;
        lock (_gate) _last = text;
        _overlay?.Send("speech-to-text", new { text });
        Write(TextName, text);
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = HeardType, Data = new Dictionary<string, object?> { ["speechText"] = text, ["speechFrom"] = "captions" } });
    }

    /// <summary>Runs a caption engine until captions are turned off, starting it again when the problem may pass.</summary>
    async Task EngineAsync(ICaptionEngine engine, CancellationToken ct)
    {
        await Task.Yield();
        var wait = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await engine.RunAsync(Line, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;
                wait = TimeSpan.FromSeconds(1);   // it ended by itself after working: start again in a moment
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (CaptionException e) when (e.TryAgain)
            {
                _activity.Warn("speech-to-text", $"{e.Message} Captions try again in {wait.TotalSeconds:0} seconds.");
            }
            catch (Exception e)
            {
                _activity.Error("speech-to-text", "Live captions stopped: " + e.Message);
                break;
            }
            try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            wait = TimeSpan.FromSeconds(Math.Min(60, wait.TotalSeconds * 2));
        }
        if (!ct.IsCancellationRequested)
        {
            lock (_gate) { _captions.Clear(); _partial = ""; }
            _overlay?.Send("captions", CaptionsPayload());
            CaptionsChanged?.Invoke();
        }
    }

    readonly object _fileGate = new();
    /// <summary>The newest words for each text file that could not be written yet, while a retry is on its way.</summary>
    readonly Dictionary<string, string> _unwritten = new();
    const int WriteRetries = 30;
    static readonly TimeSpan WriteRetryEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Writes a text file for OBS. OBS, or anything else reading the file at that moment, can keep it from being
    /// replaced for a while on a busy PC. Then the newest words are written again shortly, so the file never stays
    /// on old words; only when that keeps failing for a few seconds does Activity say so.
    /// </summary>
    void Write(string name, string text)
    {
        if (_textFolder is null) return;
        lock (_fileGate)
        {
            var retrying = _unwritten.ContainsKey(name);
            if (TryWrite(name, text, create: true) is null) { _unwritten.Remove(name); return; }
            _unwritten[name] = text;
            if (retrying) return;   // the retry already on its way writes these newer words
        }
        _ = RetryWriteAsync(name);
    }

    async Task RetryWriteAsync(string name)
    {
        string? problem = null;
        for (var attempt = 0; attempt < WriteRetries; attempt++)
        {
            await Task.Delay(WriteRetryEvery).ConfigureAwait(false);
            lock (_fileGate)
            {
                if (!_unwritten.TryGetValue(name, out var text)) return;   // written since
                // Never makes the folder again: a show closed in the meantime gets no new files.
                if (!Directory.Exists(_textFolder)) { _unwritten.Remove(name); return; }
                problem = TryWrite(name, text, create: false);
                if (problem is null) { _unwritten.Remove(name); return; }
            }
        }
        lock (_fileGate) if (!_unwritten.Remove(name)) return;
        _activity.Warn("speech-to-text", $"Could not write {name} in Overlays/Text, so an OBS Text source there shows old words: {problem}");
    }

    /// <summary>Null when written, else why not.</summary>
    string? TryWrite(string name, string text, bool create)
    {
        try
        {
            if (create) Directory.CreateDirectory(_textFolder!);
            AtomicFile.WriteAllText(Path.Combine(_textFolder!, name), text);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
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
        Write(TextName, text);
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
