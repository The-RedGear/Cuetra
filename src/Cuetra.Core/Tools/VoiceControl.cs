using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>A spoken command on Controls > Voice control: one or more phrases that fire the Command trigger.</summary>
public sealed class VoiceCommand
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>What to say, one phrase per line.</summary>
    public string Phrases { get; set; } = "";
    /// <summary>Exact (the phrase alone), Start (the phrase, then anything) or Anywhere (the phrase inside a sentence).</summary>
    public string Location { get; set; } = VoiceControl.Exact;
    /// <summary>Use this command's own confidence instead of the one for all commands.</summary>
    public bool OwnConfidence { get; set; }
    public int Confidence { get; set; } = 70;

    public IReadOnlyList<string> PhraseList() =>
        Phrases.Split('\n').Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public VoiceCommand Copy() => (VoiceCommand)MemberwiseClone();
}

/// <summary>What came of something heard: a command ran, Dictation fired, it was too unsure, or it was no command.</summary>
public enum VoiceHeardKind { Ran, Dictation, TooUnsure, NotACommand }

/// <summary>
/// One line of the Heard log. <see cref="Command"/> is the command that ran, or for a miss the one Windows
/// thought it was closest to (null when none). <see cref="Needed"/> is the confidence it needed.
/// </summary>
public sealed record VoiceHeard(DateTimeOffset At, string Text, double Percent, string? Command, VoiceHeardKind Kind, int Needed);

public sealed class VoiceControlSettings
{
    /// <summary>Start listening when Cuetra opens.</summary>
    public bool AutoStart { get; set; }
    /// <summary>The recognizer language, like en-US. Empty uses Windows' own language.</summary>
    public string Locale { get; set; } = "";
    /// <summary>0 to 100. What Windows is less sure of than this is ignored.</summary>
    public int Confidence { get; set; } = 70;
    /// <summary>Also fire Dictation for anything said that is not a command.</summary>
    public bool Dictation { get; set; }
    /// <summary>The mic to listen to, by its Windows name. Empty is the Windows default.</summary>
    public string Mic { get; set; } = "";
    public List<VoiceCommand> Commands { get; set; } = new();
}

/// <summary>
/// Controls > Voice control: Windows speech recognition (the engine Streamer.bot uses too) listens to the
/// default microphone and fires Command and Dictation with Streamer.bot's variables. Saved in Services/voice-control.json.
/// </summary>
public sealed class VoiceControl : IDisposable
{
    public const string Source = "cuetra";
    public const string CommandType = "voice-control.command";
    public const string DictationType = "voice-control.dictation";
    /// <summary>Which command fired, by its name, so a trigger can pick one.</summary>
    public const string NameKey = "voiceCommandName";
    public const string Exact = "Exact", Start = "Start", Anywhere = "Anywhere";
    public static readonly string[] Locations = { Exact, Start, Anywhere };
    const string FileName = "voice-control.json";
    const string DictationGrammarName = "\u0001dictation";

    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly string? _broken;
    VoiceControlSettings _settings = new();
    SpeechRecognitionEngine? _engine;
    TaskCompletionSource? _done;

    public VoiceControl(string servicesDirectory, EventBus bus, ActivityLog activity, bool start = true)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _bus = bus;
        _activity = activity;
        try
        {
            if (AtomicFile.ReadJson<VoiceControlSettings>(_path) is { } saved)
            {
                saved.Commands.RemoveAll(c => string.IsNullOrWhiteSpace(c.Name));
                _settings = saved;
            }
        }
        catch (JsonException ex)
        {
            _broken = $"Services/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then voice control cannot be changed.";
            _activity.Error("voice-control", _broken);
        }
        if (start && _settings.AutoStart)
        {
            if (_settings.Mic.Length == 0) StartListening();
            else _waitingForMic = true;
        }
    }

    bool _waitingForMic;

    /// <summary>
    /// The desktop app calls this once its mics are ready: voice control set to start with Cuetra and to
    /// listen to a picked mic starts now. Without it (the runner) the start says why it can not.
    /// </summary>
    public void MicsReady()
    {
        if (!_waitingForMic) return;
        _waitingForMic = false;
        StartListening();
    }

    public event Action? Changed;

    public VoiceControlSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return new VoiceControlSettings
                {
                    AutoStart = _settings.AutoStart, Locale = _settings.Locale, Confidence = _settings.Confidence,
                    Dictation = _settings.Dictation, Mic = _settings.Mic, Commands = _settings.Commands.Select(c => c.Copy()).ToList(),
                };
            }
        }
    }

    public bool Listening { get { lock (_gate) return _engine is not null; } }
    public string Status { get; private set; } = "Off";
    /// <summary>What was heard last and what came of it, for the page.</summary>
    public string? LastHeard { get; private set; }

    /// <summary>How many lines the Heard log keeps.</summary>
    public const int HeardKept = 200;
    readonly List<VoiceHeard> _heard = new();
    readonly Dictionary<string, int> _firedToday = new(StringComparer.OrdinalIgnoreCase);
    DateOnly _today;

    /// <summary>Everything heard since Cuetra opened, newest first, up to <see cref="HeardKept"/>.</summary>
    public IReadOnlyList<VoiceHeard> HeardLog { get { lock (_gate) return Enumerable.Reverse(_heard).ToList(); } }

    /// <summary>How many times a command ran today (since midnight, while Cuetra was open).</summary>
    public int FiredToday(string name)
    {
        lock (_gate) return _today == DateOnly.FromDateTime(DateTime.Now) && _firedToday.TryGetValue(name, out var n) ? n : 0;
    }

    /// <summary>Adds one more thing to say to a command, like a line from the Heard log. False when it already had it.</summary>
    public bool AddPhrase(string name, string phrase)
    {
        phrase = (phrase ?? "").Trim().Trim('"').Trim();
        if (phrase.Length == 0) throw new ArgumentException("There is nothing to add.");
        var c = Settings.Commands.FirstOrDefault(x => Same(x.Name, name)) ?? throw new ArgumentException($"There is no voice command called {name}.");
        if (c.PhraseList().Any(p => Same(p, phrase))) return false;
        c.Phrases = string.Join("\n", c.PhraseList().Append(phrase));
        SaveCommand(c.Name, c);
        return true;
    }

    /// <summary>Puts a line in the Heard log. Internal so tests can add lines without a microphone.</summary>
    internal void Log(VoiceHeard h)
    {
        lock (_gate)
        {
            _heard.Add(h);
            if (_heard.Count > HeardKept) _heard.RemoveAt(0);
            if (h.Kind == VoiceHeardKind.Ran && h.Command is { } name)
            {
                var today = DateOnly.FromDateTime(h.At.LocalDateTime);
                if (today != _today) { _firedToday.Clear(); _today = today; }
                _firedToday[name] = _firedToday.GetValueOrDefault(name) + 1;
            }
        }
    }

    /// <summary>Where mics come from: the desktop app's. Null or returning null: only the Windows default, as in the runner.</summary>
    public Func<PngTuber.IMicInput?>? MicSource { get; set; }

    /// <summary>The mics that can be picked, by name. Empty when this copy of Cuetra can not pick one.</summary>
    public IReadOnlyList<string> Microphones()
    {
        try { return MicSource?.Invoke()?.Devices() ?? Array.Empty<string>(); }
        catch (InvalidOperationException) { return Array.Empty<string>(); }
    }

    /// <summary>The languages Windows can recognize here, like en-US.</summary>
    public static IReadOnlyList<string> Languages()
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<string>();
        try { return SpeechRecognitionEngine.InstalledRecognizers().Select(r => r.Culture.Name).Distinct().OrderBy(n => n).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    // ------------------------------------------------------------------ editing

    /// <summary>Saves the settings. <paramref name="mic"/> null keeps the mic picked before; empty is the Windows default.</summary>
    public void SaveSettings(bool autoStart, string locale, int confidence, bool dictation, string? mic = null)
    {
        Check();
        if (confidence is < 0 or > 100) throw new ArgumentException("Confidence is 0 to 100.");
        lock (_gate)
        {
            _settings.AutoStart = autoStart;
            _settings.Locale = (locale ?? "").Trim();
            _settings.Confidence = confidence;
            _settings.Dictation = dictation;
            if (mic is not null) _settings.Mic = mic.Trim();
            Write();
        }
        Reload();
    }

    public void SaveCommand(string? current, VoiceCommand command)
    {
        Check();
        var c = command.Copy();
        c.Name = c.Name.Trim();
        if (c.Name.Length == 0) throw new ArgumentException("Give the command a name, like Scene camera.");
        if (c.PhraseList().Count == 0) throw new ArgumentException("Write what to say, one phrase per line.");
        c.Location = Locations.FirstOrDefault(l => string.Equals(l, c.Location?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Where is Exact, Start or Anywhere.");
        if (c.Confidence is < 0 or > 100) throw new ArgumentException("Confidence is 0 to 100.");
        lock (_gate)
        {
            if (_settings.Commands.Any(x => Same(x.Name, c.Name) && (current is null || !Same(x.Name, current))))
                throw new ArgumentException($"There is already a voice command called {c.Name}.");
            var i = current is null ? -1 : _settings.Commands.FindIndex(x => Same(x.Name, current));
            if (i >= 0) _settings.Commands[i] = c; else _settings.Commands.Add(c);
            Write();
        }
        _activity.Info("voice-control", current is null ? $"Added the voice command {c.Name}." : $"Saved the voice command {c.Name}.");
        Reload();
    }

    public void DeleteCommand(string name)
    {
        Check();
        lock (_gate)
        {
            if (_settings.Commands.RemoveAll(x => Same(x.Name, name)) == 0) return;
            Write();
        }
        _activity.Info("voice-control", $"Deleted the voice command {name}.");
        Reload();
    }

    /// <summary>Turns a command on or off. Returns whether it is on, or null when there is no such command.</summary>
    public bool? SetCommandEnabled(string name, bool? on)
    {
        Check();
        bool now;
        lock (_gate)
        {
            var c = _settings.Commands.FirstOrDefault(x => Same(x.Name, name));
            if (c is null) return null;
            now = on ?? !c.Enabled;
            if (c.Enabled == now) return now;
            c.Enabled = now;
            Write();
        }
        Reload();
        return now;
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    void Check() { if (_broken is not null) throw new InvalidOperationException(_broken); }
    void Write() => AtomicFile.WriteJson(_path, _settings);
    void Raise() { try { Changed?.Invoke(); } catch { } }

    /// <summary>A change while listening takes effect at once: Cuetra listens again with the new commands.</summary>
    void Reload()
    {
        if (Listening && _input is null) { StopListening(quiet: true); StartListening(quiet: true); }
        Raise();
    }

    // ------------------------------------------------------------------ listening

    Stream? _input;
    IDisposable? _micSession;
    MicStream? _micStream;

    /// <summary>Listens to the default microphone, or to a sound file (16 kHz, 16-bit mono) when one is given. Returns false and says why when it cannot.</summary>
    public bool StartListening(Stream? input = null, bool quiet = false)
    {
        if (!OperatingSystem.IsWindows()) { Fail("Voice control needs Windows."); return false; }
        VoiceControlSettings s;
        lock (_gate)
        {
            if (_engine is not null) return true;
            s = Settings;
        }
        SpeechRecognitionEngine engine;
        MicStream? micStream = null;
        IDisposable? micSession = null;
        try
        {
            var culture = s.Locale.Length > 0 ? new CultureInfo(s.Locale) : CultureInfo.CurrentUICulture;
            var info = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.Name == culture.Name)
                ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName);
            if (info is null)
            {
                Fail($"Windows has no speech recognition for {culture.Name}. Add it in Windows Settings > Time and language > Speech, or pick another language.");
                return false;
            }
            engine = new SpeechRecognitionEngine(info);
            var grammars = 0;
            foreach (var c in s.Commands.Where(c => c.Enabled))
                foreach (var phrase in c.PhraseList())
                {
                    engine.LoadGrammar(Build(c, phrase, info.Culture));
                    grammars++;
                }
            if (grammars == 0 && !s.Dictation)
            {
                engine.Dispose();
                Fail("There is nothing to listen for. Add a voice command or turn on Dictation.");
                return false;
            }
            // Always there, Dictation on or off: with only the commands to choose from, Windows answers
            // everything said with the closest command. This lets it answer with the words really said.
            engine.LoadGrammar(new DictationGrammar { Name = DictationGrammarName });
            var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
            if (input is not null) engine.SetInputToAudioStream(input, format);
            else if (s.Mic.Length == 0) engine.SetInputToDefaultAudioDevice();
            else
            {
                if (MicSource?.Invoke() is not { } source)
                {
                    engine.Dispose();
                    Fail($"Voice control is set to the mic \"{s.Mic}\", but this copy of Cuetra can not pick a mic. Pick Windows default, or use the desktop app.");
                    return false;
                }
                micStream = new MicStream();
                try
                {
                    var pipe = micStream;
                    micSession = source.Listen(s.Mic, (samples, count) => pipe.Add(samples, count));
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException)
                {
                    engine.Dispose();
                    micStream.Complete();
                    Fail($"Voice control could not open the mic \"{s.Mic}\": {ex.Message} Pick another mic on Controls > Voice control.");
                    return false;
                }
                engine.SetInputToAudioStream(micStream, format);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or CultureNotFoundException or PlatformNotSupportedException or System.Runtime.InteropServices.COMException)
        {
            micSession?.Dispose();
            micStream?.Complete();
            Fail(input is null && ex is InvalidOperationException
                ? "Windows found no microphone to listen to. Plug one in or pick a default recording device in Windows sound settings."
                : $"Voice control could not start: {ex.Message}");
            return false;
        }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.SpeechRecognized += (_, e) => OnHeard(e.Result, s);
        engine.SpeechRecognitionRejected += (_, e) =>
        {
            if (e.Result?.Text is not { Length: > 0 } t) return;
            var closest = e.Result.Grammar?.Name == DictationGrammarName ? null : s.Commands.FirstOrDefault(c => c.Name == e.Result.Grammar?.Name)?.Name;
            Log(new VoiceHeard(DateTimeOffset.Now, t, Math.Round(e.Result.Confidence * 100, 1), closest, VoiceHeardKind.NotACommand, s.Confidence));
            Heard($"Heard \"{t}\", not a command.");
        };
        engine.RecognizeCompleted += (_, e) =>
        {
            var stillOurs = false;
            lock (_gate) if (_engine == engine) { _engine = null; _micSession = null; stillOurs = true; }
            if (stillOurs)
            {
                micSession?.Dispose();
                micStream?.Complete();
                Status = e.Error is null ? "Off" : "Stopped: " + e.Error.Message;
                if (e.Error is not null) _activity.Warn("voice-control", $"Voice control stopped listening: {e.Error.Message}");
                try { engine.Dispose(); } catch { }
                Raise();
            }
            done.TrySetResult();
        };
        lock (_gate) { _engine = engine; _done = done; _input = input; _micSession = micSession; _micStream = micStream; }
        engine.RecognizeAsync(RecognizeMode.Multiple);
        Status = "Listening";
        if (!quiet) _activity.Info("voice-control", input is not null ? "Voice control is listening to a sound file."
            : s.Mic.Length > 0 ? $"Voice control is listening to {s.Mic}." : "Voice control is listening to the Windows default mic.");
        Raise();
        return true;
    }

    /// <summary>Finishes when a sound file given to StartListening has been heard to the end.</summary>
    public Task Finished { get { lock (_gate) return _done?.Task ?? Task.CompletedTask; } }

    public void StopListening(bool quiet = false)
    {
        SpeechRecognitionEngine? engine;
        IDisposable? mic;
        MicStream? pipe;
        lock (_gate) { engine = _engine; _engine = null; _input = null; mic = _micSession; _micSession = null; pipe = _micStream; _micStream = null; }
        if (engine is null) return;
        try { mic?.Dispose(); } catch { }
        pipe?.Complete();   // before Dispose, so the recognizer is not left waiting for sound
        try { engine.RecognizeAsyncCancel(); } catch { }
        try { engine.Dispose(); } catch { }
        Status = "Off";
        if (!quiet) _activity.Info("voice-control", "Voice control stopped listening.");
        Raise();
    }

    void Fail(string message)
    {
        Status = message;
        _activity.Warn("voice-control", message);
        Raise();
    }

    void Heard(string text) { LastHeard = text; Raise(); }

    static Grammar Build(VoiceCommand c, string phrase, CultureInfo culture)
    {
        var b = new GrammarBuilder { Culture = culture };
        if (c.Location == Anywhere) b.AppendWildcard();
        b.Append(phrase);
        if (c.Location == Start) b.AppendDictation();
        else if (c.Location == Anywhere) b.AppendWildcard();
        return new Grammar(b) { Name = c.Name };
    }

    void OnHeard(RecognitionResult r, VoiceControlSettings s)
    {
        var percent = Math.Round(r.Confidence * 100, 1);
        var dictation = r.Grammar?.Name == DictationGrammarName;
        var command = dictation ? null : s.Commands.FirstOrDefault(c => c.Name == r.Grammar?.Name);
        var needed = command is { OwnConfidence: true } ? command.Confidence : s.Confidence;
        if (dictation && !s.Dictation)
        {
            // What was said, when it was no command: it shows in the Heard log and runs nothing.
            Log(new VoiceHeard(DateTimeOffset.Now, r.Text, percent, null, VoiceHeardKind.NotACommand, needed));
            Heard($"Heard \"{r.Text}\", not a command.");
            return;
        }
        if (percent < needed)
        {
            Log(new VoiceHeard(DateTimeOffset.Now, r.Text, percent, command?.Name, VoiceHeardKind.TooUnsure, needed));
            Heard($"Heard \"{r.Text}\" at {percent.ToString(CultureInfo.InvariantCulture)}%, below {needed}%, so nothing ran.");
            return;
        }
        if (!dictation && command is null) return;
        var phrase = command is null ? "" : command.PhraseList().FirstOrDefault(p => r.Text.Contains(p, StringComparison.OrdinalIgnoreCase)) ?? command.PhraseList()[0];
        var input = "";
        if (command?.Location == Start)
        {
            var at = r.Text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            input = at >= 0 ? r.Text[(at + phrase.Length)..].Trim() : "";
        }
        var data = new Dictionary<string, object?>
        {
            [NameKey] = command?.Name ?? "",
            ["spokenCommand"] = phrase,
            ["spokenText"] = r.Text,
            ["spokenTextConfidence"] = r.Confidence,
            ["spokenTextConfidencePercent"] = percent,
            ["spokenTextInput"] = input,
        };
        var i = 0;
        foreach (var alt in r.Alternates.Where(a => a.Text != r.Text).Take(5))
        {
            data["altPhraseText" + i] = alt.Text;
            data["altPhraseConfidence" + i] = alt.Confidence;
            data["altPhraseConfidencePercent" + i] = Math.Round(alt.Confidence * 100, 1);
            i++;
        }
        Log(new VoiceHeard(DateTimeOffset.Now, r.Text, percent, command?.Name, command is null ? VoiceHeardKind.Dictation : VoiceHeardKind.Ran, needed));
        Heard(command is null ? $"Heard \"{r.Text}\" ({percent.ToString(CultureInfo.InvariantCulture)}%): Dictation." : $"Heard \"{r.Text}\" ({percent.ToString(CultureInfo.InvariantCulture)}%): {command.Name}.");
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = dictation ? DictationType : CommandType, Text = null, Data = data });
    }

    public void Dispose() => StopListening(quiet: true);
}

/// <summary>
/// A picked mic as a stream the recognizer reads: the mic adds 16-bit samples on its thread, Read waits
/// for them. It keeps at most a few seconds, dropping the oldest, so a busy recognizer never falls far behind.
/// </summary>
sealed class MicStream : Stream
{
    const int MostBytes = 16000 * 2 * 5;
    readonly Queue<byte[]> _blocks = new();
    readonly object _gate = new();
    byte[]? _current;
    int _at, _queued;
    bool _done;

    public void Add(short[] samples, int count)
    {
        if (count <= 0) return;
        var bytes = new byte[count * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        lock (_gate)
        {
            if (_done) return;
            _blocks.Enqueue(bytes);
            _queued += bytes.Length;
            while (_queued > MostBytes && _blocks.Count > 1) _queued -= _blocks.Dequeue().Length;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>No more sound: Read gives what is left, then 0, and the recognizer finishes.</summary>
    public void Complete() { lock (_gate) { _done = true; Monitor.PulseAll(_gate); } }

    public override int Read(byte[] buffer, int offset, int count)
    {
        // Windows takes a read that comes back short as the end of the sound, so this fills it all.
        var filled = 0;
        lock (_gate)
        {
            while (filled < count)
            {
                if (_current is not null && _at < _current.Length)
                {
                    var n = Math.Min(count - filled, _current.Length - _at);
                    Buffer.BlockCopy(_current, _at, buffer, offset + filled, n);
                    _at += n;
                    filled += n;
                    continue;
                }
                if (_blocks.Count > 0) { _current = _blocks.Dequeue(); _queued -= _current.Length; _at = 0; continue; }
                if (_done) break;
                Monitor.Wait(_gate);
            }
        }
        Interlocked.Add(ref _read, filled);
        return filled;
    }

    // The recognizer asks for these on a stream it can not seek; a live mic has no length.
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    // Windows reads until Position reaches Length, so a live mic says it is endless.
    public override long Length => long.MaxValue;
    long _read;
    public override long Position { get => Interlocked.Read(ref _read); set { } }
    public override long Seek(long offset, SeekOrigin origin) => Position;
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
