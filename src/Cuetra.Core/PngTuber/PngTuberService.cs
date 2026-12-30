using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Voice;

namespace Cuetra.Core.PngTuber;

/// <summary>
/// The PNG Tuber: the avatar in UserData/PngTuber/default, the mic, and whether you are talking.
/// The mic is only open while the PNG Tuber page is on screen or a browser source is showing the
/// avatar. Browser sources ask /pngtuber/live and get an answer the moment talking starts or stops.
/// </summary>
public sealed class PngTuberService : IPlaybackWatcher, IDisposable
{
    public const string Category = "pngtuber";
    public const string Quiet = "quiet", Talking = "talking";
    /// <summary>Trigger types, from source cuetra.</summary>
    public const string ExpressionType = "pngtuber.expression", StartedTalkingType = "pngtuber.talking", StoppedTalkingType = "pngtuber.quiet";
    public const int MostExpressions = 40;
    public static readonly string[] PictureTypes = [".png", ".apng", ".gif", ".webp", ".jpg", ".jpeg"];
    /// <summary>The biggest picture Cuetra copies in.</summary>
    public const long MostBytes = 50L * 1024 * 1024;
    /// <summary>A browser source that asked within this long still counts as showing the avatar.</summary>
    const long SourceGoneMs = 4000;
    const int TestTalkMs = 1500;
    /// <summary>A voice or sound louder than this moves the mouth. Read from the clip itself, before the volume, so it does not depend on the mic.</summary>
    public const double ClipTalkAtDb = -40;
    const int StepMs = 20;

    readonly ActivityLog _activity;
    readonly Func<long> _now;
    readonly object _gate = new();
    readonly TalkDetector _talk = new();
    readonly TalkDetector _clipTalk = new() { TalkAtDb = ClipTalkAtDb };
    readonly List<Clip> _clips = new();
    readonly bool _timers;
    Timer? _clipTimer;
    string _clipFrom = "";
    string _clipExpression = "";
    string _expression = PngExpression.DefaultId;
    int _backGen;
    string _shownExpression = PngExpression.DefaultId;
    bool _wasTalking;
    string _talkFrom = "";
    string _hotkeys = "";
    readonly Timer? _watch;
    PngAvatar _avatar;
    long _v;
    int _rev = 1;
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    IDisposable? _listening;
    string? _listeningTo;
    string? _failedMic;
    int _waiting;
    long _lastAsk = long.MinValue;
    long _testUntil;
    volatile bool _pageOpen;
    double _level = MicLevel.Silence;
    bool _disposed;

    /// <param name="watch">False in tests: call <see cref="CheckMic"/> yourself.</param>
    public PngTuberService(string folder, ActivityLog activity, Func<long>? now = null, bool watch = true)
    {
        Root = folder;
        AvatarFolder = Path.Combine(folder, "default");
        _activity = activity;
        _now = now ?? (() => Environment.TickCount64);
        _avatar = Load();
        _hotkeys = HotkeyText();
        Apply();
        _timers = watch;
        if (watch) _watch = new Timer(_ => CheckMic(), null, 500, 500);
    }

    /// <summary>UserData/PngTuber.</summary>
    public string Root { get; }
    /// <summary>Where the avatar's file and pictures are.</summary>
    public string AvatarFolder { get; }
    public string AvatarFile => Path.Combine(AvatarFolder, "avatar.json");

    /// <summary>The desktop app's mic. Null: the avatar only talks from Test talk.</summary>
    public IMicInput? Mic { get; set; }

    /// <summary>The avatar. Change it, then call <see cref="Save"/>.</summary>
    public PngAvatar Avatar => _avatar;

    /// <summary>The avatar changed, or talking started or stopped. Any thread.</summary>
    public event Action? Changed;

    /// <summary>An expression's hotkey was added, changed or taken away, so Windows shortcuts need setting again.</summary>
    public event Action? HotkeysChanged;

    /// <summary>Fires the PNG Tuber triggers. ShowHost hands it the event bus.</summary>
    public Func<string, Dictionary<string, object?>, Task>? Publish { get; set; }

    /// <summary>Each mic level in dB, about 50 times a second while the mic is open. Any thread.</summary>
    public event Action<double>? Heard;

    /// <summary>The newest mic level in dB.</summary>
    public double Level { get { lock (_gate) return _level; } }

    /// <summary>True while you are talking, a Cuetra voice or sound is, or Test talk runs.</summary>
    public bool IsTalking { get { lock (_gate) return TalkingNow(); } }

    /// <summary>The expression on show now, by id: a voice's own look while it talks, otherwise the one picked last.</summary>
    public string Expression { get { lock (_gate) return ShownNow(); } }

    /// <summary>The expression picked last by the page, a hotkey or a step, by id.</summary>
    public string PickedExpression { get { lock (_gate) return _expression; } }

    string ShownNow() => _clipExpression.Length > 0 && _avatar.FindExpression(_clipExpression) is not null ? _clipExpression
        : _avatar.FindExpression(_expression)?.Id ?? _avatar.Default().Id;

    /// <summary>What is talking now: mic, voice, sound, test, or empty when the mouth is shut.</summary>
    public string TalkingFrom { get { lock (_gate) return FromNow(); } }

    bool TalkingNow() => _talk.Talking || _clipTalk.Talking || _now() < _testUntil;
    string FromNow() => _talk.Talking ? "mic" : _clipTalk.Talking ? _clipFrom : _now() < _testUntil ? "test" : "";

    /// <summary>Changes each time the avatar is saved, so browser sources read it again.</summary>
    public int Rev { get { lock (_gate) return _rev; } }

    /// <summary>True while the mic is open.</summary>
    public bool Listening { get { lock (_gate) return _listening is not null; } }

    /// <summary>How many browser sources are waiting on /pngtuber/live now.</summary>
    public int Sources => Volatile.Read(ref _waiting);

    /// <summary>The PNG Tuber page is on screen: listen even with no browser source open.</summary>
    public bool PageOpen
    {
        get => _pageOpen;
        set { _pageOpen = value; CheckMic(); }
    }

    PngAvatar Load()
    {
        PngAvatar? avatar = null;
        try { avatar = AtomicFile.ReadJson<PngAvatar>(AvatarFile); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            var kept = AvatarFile + ".bad";
            try { File.Copy(AvatarFile, kept, overwrite: true); } catch (IOException) { }
            _activity.Error(Category, $"PNG Tuber: avatar.json in UserData/PngTuber/default could not be read ({e.Message}). Cuetra started a fresh avatar and kept the old file as avatar.json.bad.");
        }
        avatar ??= new PngAvatar();
        avatar.Main();
        avatar.Default();
        foreach (var v in avatar.Main().Variants.Where(v => v.File.Length > 0 && !File.Exists(Path.Combine(AvatarFolder, v.File))))
            _activity.Warn(Category, $"PNG Tuber: the {v.When} picture {v.File} is missing from UserData/PngTuber/default. Add it again on the PNG Tuber page.");
        return avatar;
    }

    void Apply()
    {
        lock (_gate)
        {
            _talk.TalkAtDb = _avatar.Voice.TalkAtDb;
            _talk.StayOpenMs = Math.Max(0, _avatar.Voice.StayOpenMs);
            _clipTalk.StayOpenMs = _talk.StayOpenMs;
        }
    }

    /// <summary>Writes avatar.json and tells every browser source to read it again.</summary>
    public void Save()
    {
        Directory.CreateDirectory(AvatarFolder);
        AtomicFile.WriteJson(AvatarFile, _avatar);
        Apply();
        lock (_gate) { _rev++; _failedMic = null; }
        var keys = HotkeyText();
        var hotkeysChanged = keys != _hotkeys;
        _hotkeys = keys;
        Bump();
        if (hotkeysChanged) try { HotkeysChanged?.Invoke(); } catch { }
    }

    string HotkeyText() => string.Join("|", Hotkeys().Select(h => h.Chord.ToString()));

    // ------------------------------------------------------------------ expressions

    /// <summary>Every expression hotkey that reads as a shortcut, with the expression it picks.</summary>
    public IReadOnlyList<(Hotkey Chord, PngExpression Expression)> Hotkeys() =>
        _avatar.Expressions.Select(e => (Chord: Hotkey.Parse(e.Hotkey), Expression: e)).Where(x => x.Chord is not null)
            .Select(x => (x.Chord!, x.Expression)).ToList();

    /// <summary>
    /// Switches to an expression by name or id and tells browser sources. Goes back to the first one after
    /// <paramref name="backAfterSeconds"/>, or after the expression's own Go back after when null. Null when there is no such expression.
    /// </summary>
    public PngExpression? SetExpression(string nameOrId, int? backAfterSeconds = null, string by = "")
    {
        var e = _avatar.FindExpression(nameOrId);
        if (e is null) return null;
        int gen;
        lock (_gate) { _expression = e.Id; gen = ++_backGen; }
        var back = backAfterSeconds ?? e.BackAfterSeconds;
        if (back > 0 && e.Id != _avatar.Default().Id)
            _ = Task.Delay(TimeSpan.FromSeconds(back)).ContinueWith(_ =>
            {
                bool now;
                lock (_gate) { now = _backGen == gen && !_disposed; if (now) _expression = _avatar.Default().Id; }
                if (now) Bump(by: "time");
            }, TaskScheduler.Default);
        Bump(by: by);
        return e;
    }

    /// <summary>Back to the first expression.</summary>
    public void ResetExpression(string by = "") => SetExpression(_avatar.Default().Id, 0, by);

    /// <summary>A hotkey was pressed: picks the expression that has it. False when none does.</summary>
    public bool Pressed(string? hotkey)
    {
        if (Hotkey.Parse(hotkey) is not { } chord) return false;
        var hit = Hotkeys().FirstOrDefault(h => h.Chord == chord).Expression;
        if (hit is null) return false;
        SetExpression(hit.Id, by: "hotkey");
        return true;
    }

    /// <summary>Makes a new expression with its own name and saves. Null when there are already too many.</summary>
    public PngExpression? AddExpression(string? name = null)
    {
        if (_avatar.Expressions.Count >= MostExpressions) return null;
        _avatar.Default();
        var n = 2;
        var baseName = string.IsNullOrWhiteSpace(name) ? "Expression" : name.Trim();
        var title = baseName;
        while (_avatar.FindExpression(title) is not null) title = $"{baseName} {n++}";
        var id = "e" + Guid.NewGuid().ToString("n")[..8];
        var e = new PngExpression { Id = id, Name = title };
        _avatar.Expressions.Add(e);
        Save();
        _activity.Info(Category, $"PNG Tuber: added the expression {title}.");
        return e;
    }

    /// <summary>Deletes an expression and its pictures and saves. The first one stays.</summary>
    public bool RemoveExpression(string id)
    {
        var e = _avatar.FindExpression(id);
        if (e is null || e == _avatar.Default()) return false;
        foreach (var part in _avatar.Parts)
            foreach (var v in part.Variants.Where(v => string.Equals(v.Expression, e.Id, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                part.Variants.Remove(v);
                TryDelete(v.File);
            }
        _avatar.Expressions.Remove(e);
        _avatar.Voice.Looks.RemoveAll(l => string.Equals(l.Expression, e.Id, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(_avatar.Voice.SoundExpression, e.Id, StringComparison.OrdinalIgnoreCase)) _avatar.Voice.SoundExpression = "";
        lock (_gate) if (_expression == e.Id) _expression = _avatar.Default().Id;
        Save();
        _activity.Info(Category, $"PNG Tuber: deleted the expression {e.Name}.");
        return true;
    }

    /// <summary>Gives an expression a hotkey, or none for empty text. Returns what is wrong, or null when it is set.</summary>
    public string? SetHotkey(PngExpression e, string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) { e.Hotkey = ""; Save(); return null; }
        if (Hotkey.Parse(t) is not { } chord) return $"{t} is not a shortcut Cuetra can use. {Hotkey.Hint}";
        if (Hotkeys().FirstOrDefault(h => h.Chord == chord && h.Expression != e).Expression is { } other)
            return $"{chord} already picks {other.Name}.";
        e.Hotkey = chord.ToString();
        Save();
        return null;
    }

    /// <summary>The look a voice gives the avatar while it talks, by expression id. Empty: none.</summary>
    public string LookFor(string voiceId) =>
        _avatar.Voice.Looks.FirstOrDefault(l => string.Equals(l.Voice, voiceId, StringComparison.OrdinalIgnoreCase))?.Expression ?? "";

    /// <summary>Sets the look a voice gives the avatar while it talks, empty for none, and saves.</summary>
    public void SetLook(string voiceId, string expressionId)
    {
        _avatar.Voice.Looks.RemoveAll(l => string.Equals(l.Voice, voiceId, StringComparison.OrdinalIgnoreCase));
        if (expressionId.Length > 0) _avatar.Voice.Looks.Add(new PngVoiceLook { Voice = voiceId, Expression = expressionId });
        Save();
    }

    // ------------------------------------------------------------------ variables any recipe can read

    /// <summary>The names of the PNG Tuber variables any recipe can read, like %pngExpression%.</summary>
    public static readonly string[] VariableNames =
    [
        "pngExpression", "pngExpressionId", "pngExpressionPicked", "pngExpressions", "pngExpressionCount", "pngExpressionHotkey", "pngExpressionBackAfter",
        "pngTalking", "pngTalkingFrom", "pngListening", "pngMic", "pngTalkAt", "pngStayOpen", "pngLevel",
        "pngSources", "pngInObs", "pngHasPicture", "pngVoices", "pngSounds", "pngHop", "pngWidth", "pngHeight", "pngSize", "pngX", "pngY",
    ];

    /// <summary>A PNG Tuber variable's value right now, or null when the name is not one of these.</summary>
    public object? Variable(string name)
    {
        if (!name.StartsWith("png", StringComparison.OrdinalIgnoreCase)) return null;
        var key = VariableNames.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (key is null) return null;
        var a = _avatar;
        var shown = a.FindExpression(Expression) ?? a.Default();
        var part = a.Main();
        var c = CultureInfo.InvariantCulture;
        return key switch
        {
            "pngExpression" => shown.Name,
            "pngExpressionId" => shown.Id,
            "pngExpressionPicked" => a.FindExpression(PickedExpression)?.Name ?? a.Default().Name,
            "pngExpressions" => string.Join(", ", a.Expressions.Select(e => e.Name)),
            "pngExpressionCount" => a.Expressions.Count,
            "pngExpressionHotkey" => shown.Hotkey,
            "pngExpressionBackAfter" => shown.BackAfterSeconds,
            "pngTalking" => IsTalking,
            "pngTalkingFrom" => TalkingFrom,
            "pngListening" => Listening,
            "pngMic" => a.Voice.Mic.Length > 0 ? a.Voice.Mic : "Windows default",
            "pngTalkAt" => a.Voice.TalkAtDb.ToString("0", c),
            "pngStayOpen" => a.Voice.StayOpenMs,
            "pngLevel" => Level <= MicLevel.Silence ? "-100" : Level.ToString("0", c),
            "pngSources" => Sources,
            "pngInObs" => Sources > 0,
            "pngHasPicture" => part.Variants.Any(v => v.File.Length > 0),
            "pngVoices" => a.Voice.Voices,
            "pngSounds" => a.Voice.Sounds,
            "pngHop" => a.Motion.TalkHop,
            "pngWidth" => a.Width,
            "pngHeight" => a.Height,
            "pngSize" => Math.Round(part.Scale * 100).ToString(c),
            "pngX" => part.X.ToString("0.#", c),
            "pngY" => part.Y.ToString("0.#", c),
            _ => null,
        };
    }

    static string FileFor(string expression, string when, string ext) =>
        (expression == PngExpression.DefaultId ? when : expression + "-" + when) + ext;

    /// <summary>
    /// Copies a picture into the avatar's folder as its Quiet or Talking picture and saves. The first
    /// picture is centered and sized to fit the canvas. Returns what to tell the streamer.
    /// </summary>
    public string AddPicture(string when, string source) => AddPicture(PngExpression.DefaultId, when, source);

    /// <summary>Copies a picture in as an expression's Quiet or Talking picture and saves. Returns what to tell the streamer.</summary>
    public string AddPicture(string expression, string when, string source)
    {
        var look = _avatar.FindExpression(expression) ?? throw new ArgumentException($"There is no expression {expression}.", nameof(expression));
        if (when is not (Quiet or Talking)) throw new ArgumentException($"A picture is {Quiet} or {Talking}, not {when}.", nameof(when));
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!PictureTypes.Contains(ext)) return $"Cuetra can not use {Path.GetFileName(source)}. Pick a PNG, GIF, WebP or JPEG picture.";
        var info = new FileInfo(source);
        if (!info.Exists) return $"{Path.GetFileName(source)} is not there any more. Pick it again.";
        if (info.Length > MostBytes) return $"{Path.GetFileName(source)} is over 50 MB. Pick a smaller picture.";
        var bytes = File.ReadAllBytes(source);
        var size = ImageSize.Read(bytes);
        if (size is null && ext != ".gif") return $"{Path.GetFileName(source)} does not look like a picture Cuetra can read. Save it again as a PNG.";

        var part = _avatar.Main();
        var first = part.Variants.Count == 0;
        var file = FileFor(look.Id, when, ext);
        Directory.CreateDirectory(AvatarFolder);
        var target = Path.Combine(AvatarFolder, file);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            AtomicFile.WriteAllBytes(target, bytes);
        var variant = part.For(look.Id, when);
        if (variant is null) part.Variants.Add(variant = new PngVariant { Id = look.Id == PngExpression.DefaultId ? when : look.Id + "-" + when, Expression = look.Id, When = when });
        else if (!string.Equals(variant.File, file, StringComparison.OrdinalIgnoreCase)) TryDelete(variant.File);
        variant.File = file;
        (variant.Width, variant.Height) = size ?? (0, 0);
        if (first && size is { } s)
        {
            part.X = _avatar.Width / 2.0;
            part.Y = _avatar.Height / 2.0;
            part.Scale = Math.Round(Math.Min(1, 0.9 * Math.Min(_avatar.Width / (double)s.Width, _avatar.Height / (double)s.Height)), 3);
        }
        Save();
        var of = look.Id == PngExpression.DefaultId ? "" : $" for {look.Name}";
        _activity.Info(Category, $"PNG Tuber: added {Path.GetFileName(source)} as the {Word(when)} picture{of}.");
        return $"Added as the {Word(when)} picture{of}.";
    }

    /// <summary>Takes the Quiet or Talking picture away and saves.</summary>
    public void RemovePicture(string when) => RemovePicture(PngExpression.DefaultId, when);

    /// <summary>Takes an expression's Quiet or Talking picture away and saves.</summary>
    public void RemovePicture(string expression, string when)
    {
        var part = _avatar.Main();
        if (part.For(expression, when) is not { } v) return;
        part.Variants.Remove(v);
        TryDelete(v.File);
        Save();
        _activity.Info(Category, $"PNG Tuber: removed the {Word(when)} picture.");
    }

    static string Word(string when) => when == Talking ? "Talking" : "Quiet";

    void TryDelete(string file)
    {
        if (file.Length == 0) return;
        try { File.Delete(Path.Combine(AvatarFolder, file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(Category, $"PNG Tuber: could not delete the old picture {file} ({e.Message}). Delete it from UserData/PngTuber/default when OBS lets go of it.");
        }
    }

    // ------------------------------------------------------------------ hearing

    /// <summary>One block of mic samples.</summary>
    public void Hear(short[] samples, int count) => HearDb(MicLevel.Db(samples.AsSpan(0, Math.Clamp(count, 0, samples.Length))));

    /// <summary>One mic level in dB.</summary>
    public void HearDb(double db)
    {
        bool changed;
        lock (_gate) { _level = db; changed = _talk.Hear(db, _now()); }
        try { Heard?.Invoke(db); } catch { }
        if (changed) Bump();
    }

    /// <summary>Talks for a moment without the mic, to check the browser source.</summary>
    public void TestTalk() => TalkFor(TestTalkMs);

    /// <summary>Opens the mouth for a while without the mic, like Test talk or the Make PNG Tuber talk step.</summary>
    public void TalkFor(int ms)
    {
        ms = Math.Clamp(ms, 1, 600_000);
        lock (_gate) _testUntil = Math.Max(_testUntil, _now() + ms);
        Bump();
        _ = Task.Delay(TimeSpan.FromMilliseconds(ms + 20)).ContinueWith(_ => Bump(), TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ Cuetra's voices and sounds

    /// <summary>One voice or sound playing, and how loud it is every 20 ms.</summary>
    sealed class Clip(bool sound, long started, bool mouth, string look)
    {
        public readonly bool Sound = sound;
        public readonly bool Mouth = mouth;
        public readonly string Look = look;
        public readonly long Started = started;
        public double[]? Levels;   // null until worked out, off the queue's thread
        public long PausedAt = -1, PausedFor;
        public bool Done;
    }

    /// <summary>The speech queue calls this as each voice or sound starts. Hands back a playback that tells the avatar about pauses and stops.</summary>
    public IPlayback Watch(IPlayback playback, SpeechAudio audio, bool sound, string? who = null)
    {
        var voice = _avatar.Voice;
        var mouth = sound ? voice.Sounds : voice.Voices;
        var look = sound ? voice.SoundExpression : LookFor(who ?? "");
        if (_avatar.FindExpression(look) is null) look = "";
        if (!mouth && look.Length == 0) return playback;
        var clip = new Clip(sound, _now(), mouth, look);
        lock (_gate)
        {
            if (_disposed) return playback;
            _clips.Add(clip);
            if (_timers) _clipTimer ??= new Timer(_ => Tick(), null, StepMs, StepMs);
        }
        _ = Task.Run(() => { var levels = MicLevel.Envelope(audio, StepMs); lock (_gate) clip.Levels = levels; });
        _ = playback.Finished.ContinueWith(_ => { lock (_gate) clip.Done = true; }, TaskScheduler.Default);
        return new WatchedPlayback(playback, this, clip);
    }

    /// <summary>Moves the mouth with the voices and sounds playing now. A timer calls it every 20 ms while any play; tests call it themselves.</summary>
    internal void Tick()
    {
        bool changed;
        lock (_gate)
        {
            var now = _now();
            var loudest = MicLevel.Silence;
            foreach (var c in _clips)
            {
                if (c.Done || c.PausedAt >= 0 || !c.Mouth || c.Levels is not { } levels) continue;   // paused: the mouth shuts
                var at = now - c.Started - c.PausedFor;
                var i = (int)(at / StepMs);
                if (i < 0 || i >= levels.Length) continue;
                if (levels[i] > loudest) { loudest = levels[i]; if (loudest > ClipTalkAtDb) _clipFrom = c.Sound ? "sound" : "voice"; }
            }
            _clips.RemoveAll(c => c.Done || (c.Levels is { } l && c.PausedAt < 0 && now - c.Started - c.PausedFor >= (long)l.Length * StepMs));
            changed = _clipTalk.Hear(loudest, now);
            // A voice with its own look shows it from its first moment to its last, pauses too.
            var look = _clips.FirstOrDefault(c => !c.Done && c.Look.Length > 0)?.Look ?? "";
            if (look != _clipExpression) { _clipExpression = look; changed = true; }
            if (_clips.Count == 0 && !_clipTalk.Talking) { _clipTimer?.Dispose(); _clipTimer = null; }
        }
        if (changed) Bump();
    }

    void Paused(Clip clip, bool paused)
    {
        lock (_gate)
        {
            var now = _now();
            if (paused && clip.PausedAt < 0) clip.PausedAt = now;
            else if (!paused && clip.PausedAt >= 0) { clip.PausedFor += now - clip.PausedAt; clip.PausedAt = -1; }
        }
        Tick();
    }

    void Stopped(Clip clip) { lock (_gate) clip.Done = true; Tick(); }

    /// <summary>The queue's playback, so the avatar sees pauses and stops.</summary>
    sealed class WatchedPlayback(IPlayback inner, PngTuberService owner, Clip clip) : IPlayback
    {
        public Task Finished => inner.Finished;
        public void Pause() { inner.Pause(); owner.Paused(clip, true); }
        public void Resume() { inner.Resume(); owner.Paused(clip, false); }
        public void Stop() { inner.Stop(); owner.Stopped(clip); }
        public void Dispose() { inner.Dispose(); owner.Stopped(clip); }
    }

    /// <summary>Opens the mic when something shows the avatar, closes it when nothing does, and follows a mic change.</summary>
    public void CheckMic()
    {
        // The timer, a browser source and the page can all ask at once: one at a time, so the mic opens once.
        lock (_micGate) CheckMicNow();
    }

    readonly object _micGate = new();

    void CheckMicNow()
    {
        IDisposable? stop = null;
        string? open = null;
        bool quiet;
        lock (_gate)
        {
            if (_disposed) return;
            var now = _now();
            var wanted = Mic is not null && (_pageOpen || _waiting > 0 || (_lastAsk != long.MinValue && now - _lastAsk < SourceGoneMs));
            var device = _avatar.Voice.Mic ?? "";
            if (_listening is not null && (!wanted || _listeningTo != device)) { stop = _listening; _listening = null; _listeningTo = null; }
            if (wanted && _listening is null && _failedMic != device) open = device;
            quiet = stop is not null && _talk.Reset();
        }
        stop?.Dispose();
        if (quiet) Bump();
        if (open is null || Mic is not { } mic) return;
        try
        {
            var listening = mic.Listen(open.Length == 0 ? null : open, Hear);
            bool keep;
            lock (_gate)
            {
                keep = _listening is null && !_disposed;
                if (keep) { _listening = listening; _listeningTo = open; }
            }
            if (!keep) listening.Dispose();
        }
        catch (Exception e)
        {
            lock (_gate) _failedMic = open;
            _activity.Error(Category, $"PNG Tuber: could not open the mic {(open.Length == 0 ? "(Windows default)" : open)}: {e.Message} Pick another mic on the PNG Tuber page, or check Windows mic privacy settings.");
        }
    }

    // ------------------------------------------------------------------ browser sources

    void Bump(string by = "")
    {
        TaskCompletionSource done;
        string? before = null, shown;
        bool? talkingNow = null;
        string from;
        lock (_gate)
        {
            _v++;
            done = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            shown = ShownNow();
            if (shown != _shownExpression) { before = _shownExpression; _shownExpression = shown; }
            var talking = TalkingNow();
            if (talking != _wasTalking) { _wasTalking = talking; talkingNow = talking; }
            from = FromNow();
            if (talkingNow == true) _talkFrom = from;
            else if (talkingNow == false) from = _talkFrom;
        }
        done.TrySetResult();
        try { Changed?.Invoke(); } catch { }
        if (Publish is not { } publish) return;
        if (before is not null)
        {
            var name = _avatar.FindExpression(shown)?.Name ?? shown;
            var was = _avatar.FindExpression(before)?.Name ?? before;
            if (by.Length == 0) by = _clipExpression == shown ? "voice" : "";
            Fire(publish, ExpressionType, new() { ["pngExpression"] = name, ["pngExpressionId"] = shown, ["pngExpressionBefore"] = was, ["pngExpressionBy"] = by });
        }
        if (talkingNow is { } t)
            Fire(publish, t ? StartedTalkingType : StoppedTalkingType, new() { ["pngExpression"] = _avatar.FindExpression(shown)?.Name ?? shown, ["pngTalkingFrom"] = from });
    }

    void Fire(Func<string, Dictionary<string, object?>, Task> publish, string type, Dictionary<string, object?> data)
    {
        try
        {
            _ = publish(type, data).ContinueWith(t => _activity.Error(Category, $"PNG Tuber: a recipe for {type} failed: {t.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception e) { _activity.Error(Category, $"PNG Tuber: could not fire {type}: {e.Message}"); }
    }

    /// <summary>What /pngtuber/live answers: {"v":7,"talking":true,"from":"voice","expression":"default","rev":3}. From is mic, voice, sound, test or empty.</summary>
    public string LiveJson()
    {
        lock (_gate)
            return JsonSerializer.Serialize(new { v = _v, talking = TalkingNow(), from = FromNow(), expression = ShownNow(), rev = _rev });
    }

    /// <summary>
    /// Waits until something changes after <paramref name="after"/>, at most <paramref name="most"/>,
    /// then answers like <see cref="LiveJson"/>. A browser source that asks with -1 gets an answer at once.
    /// </summary>
    public async Task<string> WaitAsync(long after, TimeSpan most, CancellationToken ct)
    {
        Interlocked.Increment(ref _waiting);
        try
        {
            CheckMic();
            Task changed;
            lock (_gate)
            {
                if (after != _v) return LiveJson();
                changed = _changed.Task;
            }
            try { await changed.WaitAsync(most, ct).ConfigureAwait(false); }
            catch (TimeoutException) { }
            return LiveJson();
        }
        finally
        {
            lock (_gate) _lastAsk = _now();
            Interlocked.Decrement(ref _waiting);
        }
    }

    /// <summary>What /pngtuber.json answers: the canvas, the parts with their pictures' addresses, and the motion.</summary>
    public object Data()
    {
        var a = _avatar;
        var rev = Rev.ToString(CultureInfo.InvariantCulture);
        object PartData(PngPart p) => new
        {
            id = p.Id, x = p.X, y = p.Y, scale = p.Scale, rotation = p.Rotation,
            variants = p.Variants.Where(v => v.File.Length > 0).Select(v => new { id = v.Id, expression = v.Expression, when = v.When, url = "/pngtuber/files/" + Uri.EscapeDataString(v.File) + "?r=" + rev, width = v.Width, height = v.Height }),
            parts = p.Parts.Select(PartData),
        };
        return new
        {
            rev = Rev, name = a.Name, width = a.Width, height = a.Height,
            motion = new { talkHop = a.Motion.TalkHop, hopPixels = a.Motion.HopPixels },
            first = a.Default().Id,
            expressions = a.Expressions.Select(e => new { id = e.Id, name = e.Name }),
            parts = a.Parts.Select(PartData),
        };
    }

    public void Dispose()
    {
        IDisposable? stop;
        lock (_gate) { _disposed = true; stop = _listening; _listening = null; _clipTimer?.Dispose(); _clipTimer = null; _clips.Clear(); }
        _watch?.Dispose();
        stop?.Dispose();
    }
}
