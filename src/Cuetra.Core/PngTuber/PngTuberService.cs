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
public sealed partial class PngTuberService : IPlaybackWatcher, IDisposable
{
    public const string Category = "pngtuber";
    public const string Quiet = "quiet", Talking = "talking", Blink = "blink";
    /// <summary>Trigger types, from source cuetra.</summary>
    public const string ExpressionType = "pngtuber.expression", StartedTalkingType = "pngtuber.talking", StoppedTalkingType = "pngtuber.quiet", PartType = "pngtuber.part",
        MoveStartedType = "pngtuber.move-started", MoveFinishedType = "pngtuber.move-finished";
    public const int MostExpressions = 40, MostParts = 200, MostMoves = 60;
    public static readonly string[] PictureTypes = [".png", ".apng", ".gif", ".webp", ".jpg", ".jpeg"];
    /// <summary>The biggest picture Cuetra copies in.</summary>
    public const long MostBytes = 50L * 1024 * 1024;
    /// <summary>A browser source that asked within this long still counts as showing the avatar.</summary>
    const long SourceGoneMs = 4000;
    const int TestTalkMs = 1500;
    /// <summary>A voice or sound louder than this moves the mouth. Read from the clip itself, before the volume, so it does not depend on the mic.</summary>
    public const double ClipTalkAtDb = -40;
    /// <summary>A voice or sound opens the mouth within this many dB of its own loudest moment.</summary>
    public const double VoiceGapDb = 15;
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
    readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    string _move = "";
    bool _moveLoop;
    int _moveSeq, _moveGen, _blinkSeq;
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
        : this(folder, Path.Combine(folder, "default"), activity, now, watch) { }

    /// <summary>One avatar of several: its own folder in UserData/PngTuber, like UserData/PngTuber/cozy.</summary>
    public PngTuberService(string root, string avatarFolder, ActivityLog activity, Func<long>? now = null, bool watch = true)
    {
        Root = root;
        AvatarFolder = avatarFolder;
        _activity = activity;
        _now = now ?? (() => Environment.TickCount64);
        _avatar = Load();
        _savedJson = JsonSerializer.Serialize(_avatar);
        ClearUndoFolder();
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

    /// <summary>The avatar's folder as a streamer finds it, like UserData/PngTuber/default.</summary>
    public string FolderText => "UserData/PngTuber/" + Path.GetFileName(AvatarFolder);

    /// <summary>What else uses a shortcut, like another avatar's switch hotkey. Null when nothing does. Set by <see cref="PngTuberAvatars"/>.</summary>
    public Func<Hotkey, string?>? OtherHotkeys { get; set; }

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
            _activity.Error(Category, $"PNG Tuber: avatar.json in {FolderText} could not be read ({e.Message}). Cuetra started a fresh avatar and kept the old file as avatar.json.bad.");
        }
        avatar ??= new PngAvatar();
        avatar.Main();
        avatar.Default();
        if (avatar.Motion.TalkHop)
        {
            // Before motions, Hop was its own switch, on by default. It is the first part's talk motion now.
            var main = avatar.Main();
            if (main.Motion.Talk == "none") { main.Motion.Talk = "hop"; main.Motion.Strength = Math.Clamp(avatar.Motion.HopPixels * 100 / 30, 5, 200); }
            avatar.Motion.TalkHop = false;
        }
        foreach (var (part, _, _) in avatar.AllParts())
            foreach (var v in part.Variants.Where(v => v.File.Length > 0 && !File.Exists(Path.Combine(AvatarFolder, v.File))))
                _activity.Warn(Category, $"PNG Tuber: the {v.When} picture {v.File} of {part.Name} is missing from {FolderText}. Add it again in the PNG Tuber widget.");
        CheckFilters(avatar);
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
        Remember();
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

    string HotkeyText() => string.Join("|", Hotkeys().Select(h => h.Chord.ToString()).Concat(MoveHotkeys().Select(h => "m" + h.Chord)));

    /// <summary>Every move hotkey that reads as a shortcut, with the move it plays.</summary>
    public IReadOnlyList<(Hotkey Chord, PngMove Move)> MoveHotkeys() =>
        _avatar.Moves.Select(m => (Chord: Hotkey.Parse(m.Hotkey), Move: m)).Where(x => x.Chord is not null)
            .Select(x => (x.Chord!, x.Move)).ToList();

    /// <summary>What already uses a shortcut, other than <paramref name="except"/>: an expression or a move. Null when nothing does.</summary>
    string? UsedBy(Hotkey chord, object except) =>
        Hotkeys().FirstOrDefault(h => h.Chord == chord && h.Expression != except).Expression is { } e ? $"{chord} already picks {e.Name}."
        : MoveHotkeys().FirstOrDefault(h => h.Chord == chord && h.Move != except).Move is { } m ? $"{chord} already plays {m.Name}."
        : OtherHotkeys?.Invoke(chord);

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
        if (_avatar.Moves.FirstOrDefault(m => string.Equals(m.WhenExpression, e.Id, StringComparison.OrdinalIgnoreCase)) is { } starts)
            PlayMove(starts.Id, by: "expression " + e.Name);
        return e;
    }

    // ------------------------------------------------------------------ blink and moves

    /// <summary>Every browser source blinks now, if any part has a Blink picture.</summary>
    public void BlinkNow()
    {
        lock (_gate) _blinkSeq++;
        Bump();
    }

    /// <summary>The move playing now, how many moves have started (a new number means start again) and whether it loops.</summary>
    public (PngMove? Move, int Seq, bool Loop) MoveNow
    {
        get { lock (_gate) return (_move.Length > 0 ? _avatar.FindMove(_move) : null, _moveSeq, _moveLoop); }
    }

    /// <summary>The move playing now, or null.</summary>
    public PngMove? PlayingMove { get { lock (_gate) return _move.Length > 0 ? _avatar.FindMove(_move) : null; } }

    /// <summary>
    /// Plays a move by name or id on every browser source, once or looping (the move's own setting when
    /// null). Fires the move triggers. Null when there is no such move.
    /// </summary>
    public PngMove? PlayMove(string nameOrId, bool? loop = null, string by = "")
    {
        var m = _avatar.FindMove(nameOrId);
        if (m is null) return null;
        int gen;
        var looping = loop ?? m.Loop;
        lock (_gate) { _move = m.Id; _moveLoop = looping; _moveSeq++; gen = ++_moveGen; }
        Bump();
        if (Publish is { } publish) Fire(publish, MoveStartedType, new() { ["pngMove"] = m.Name, ["pngMoveId"] = m.Id, ["pngMoveBy"] = by, ["pngMoveLoop"] = looping });
        if (!looping)
            _ = Task.Delay(TimeSpan.FromSeconds(PngAnimate.Length(m))).ContinueWith(_ =>
            {
                bool done;
                lock (_gate) { done = _moveGen == gen && !_disposed; if (done) _move = ""; }
                if (!done) return;
                Bump();
                if (Publish is { } p) Fire(p, MoveFinishedType, new() { ["pngMove"] = m.Name, ["pngMoveId"] = m.Id, ["pngMoveBy"] = by, ["pngMoveStopped"] = false });
            }, TaskScheduler.Default);
        return m;
    }

    /// <summary>Stops the move playing now, if any. Fires Move finished.</summary>
    public void StopMove(string by = "")
    {
        PngMove? m;
        lock (_gate)
        {
            m = _move.Length > 0 ? _avatar.FindMove(_move) : null;
            if (_move.Length == 0) return;
            _move = "";
            _moveGen++;
        }
        Bump();
        if (m is not null && Publish is { } publish) Fire(publish, MoveFinishedType, new() { ["pngMove"] = m.Name, ["pngMoveId"] = m.Id, ["pngMoveBy"] = by, ["pngMoveStopped"] = true });
    }

    /// <summary>Makes a new move with its own name and saves. Null when there are too many.</summary>
    public PngMove? AddMove(string? name = null)
    {
        if (_avatar.Moves.Count >= MostMoves) return null;
        var baseName = string.IsNullOrWhiteSpace(name) ? "Move" : name.Trim();
        var title = baseName;
        for (var n = 2; _avatar.FindMove(title) is not null; n++) title = $"{baseName} {n}";
        var m = new PngMove { Id = "m" + Guid.NewGuid().ToString("n")[..8], Name = title };
        _avatar.Moves.Add(m);
        Save();
        _activity.Info(Category, $"PNG Tuber: added the move {title}.");
        return m;
    }

    /// <summary>Deletes a move and saves.</summary>
    public void RemoveMove(PngMove m)
    {
        lock (_gate) if (_move == m.Id) { _move = ""; _moveGen++; }
        _avatar.Moves.Remove(m);
        Save();
        _activity.Info(Category, $"PNG Tuber: deleted the move {m.Name}.");
    }

    /// <summary>Gives a move a hotkey, or none for empty text. Returns what is wrong, or null when it is set.</summary>
    public string? SetMoveHotkey(PngMove m, string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) { m.Hotkey = ""; Save(); return null; }
        if (Hotkey.Parse(t) is not { } chord) return $"{t} is not a shortcut Cuetra can use. {Hotkey.Hint}";
        if (UsedBy(chord, m) is { } taken) return taken;
        m.Hotkey = chord.ToString();
        Save();
        return null;
    }

    /// <summary>Back to the first expression.</summary>
    public void ResetExpression(string by = "") => SetExpression(_avatar.Default().Id, 0, by);

    /// <summary>A hotkey was pressed: picks the expression that has it. False when none does.</summary>
    public bool Pressed(string? hotkey)
    {
        if (Hotkey.Parse(hotkey) is not { } chord) return false;
        var hit = Hotkeys().FirstOrDefault(h => h.Chord == chord).Expression;
        if (hit is not null) { SetExpression(hit.Id, by: "hotkey"); return true; }
        var move = MoveHotkeys().FirstOrDefault(h => h.Chord == chord).Move;
        if (move is null) return false;
        PlayMove(move.Id, by: "hotkey");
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
        foreach (var (part, _, _) in _avatar.AllParts().ToList())
        {
            foreach (var v in part.Variants.Where(v => string.Equals(v.Expression, e.Id, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                part.Variants.Remove(v);
                DeleteIfUnused(v.File);
            }
            part.OnlyIn.RemoveAll(x => string.Equals(x, e.Id, StringComparison.OrdinalIgnoreCase));
        }
        _avatar.Expressions.Remove(e);
        ForgetFilters(l => string.Equals(l.Expression, e.Id, StringComparison.OrdinalIgnoreCase));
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
        if (UsedBy(chord, e) is { } taken) return taken;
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
        "pngMode", "pngParts", "pngPartCount", "pngHiddenParts", "pngCanvas",
        "pngMove", "pngMoves", "pngBlink", "pngIdleMotion", "pngTalkMotion",
        "pngFilters",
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
            "pngHasPicture" => a.AllParts().Any(x => x.Part.Variants.Any(v => v.File.Length > 0)),
            "pngVoices" => a.Voice.Voices,
            "pngSounds" => a.Voice.Sounds,
            "pngHop" => PngPartMotion.Has(part.Motion.Talk, "hop"),
            "pngMove" => PlayingMove?.Name ?? "",
            "pngMoves" => string.Join(", ", a.Moves.Select(m => m.Name)),
            "pngBlink" => a.Blink.On,
            "pngIdleMotion" => part.Motion.Idle,
            "pngTalkMotion" => part.Motion.Talk,
            "pngWidth" => a.Width,
            "pngHeight" => a.Height,
            "pngSize" => Math.Round(part.Scale * 100).ToString(c),
            "pngX" => part.X.ToString("0.#", c),
            "pngY" => part.Y.ToString("0.#", c),
            "pngMode" => a.IsParts ? "parts" : "simple",
            "pngParts" => string.Join(", ", a.AllParts().Select(x => x.Part.Name)),
            "pngPartCount" => a.AllParts().Count(),
            "pngHiddenParts" => string.Join(", ", HiddenParts().Select(x => x.Name)),
            "pngCanvas" => $"{a.Width}x{a.Height}",
            "pngFilters" => FilterSummary(),
            _ => null,
        };
    }

    static string FileFor(string expression, string when, string ext) =>
        (expression == PngExpression.DefaultId ? when : expression + "-" + when) + ext;

    /// <summary>
    /// Copies a picture into the avatar's folder as its Neutral or Talking picture and saves. The first
    /// picture is centered and sized to fit the canvas. Returns what to tell the streamer.
    /// </summary>
    public string AddPicture(string when, string source) => AddPicture(PngExpression.DefaultId, when, source);

    /// <summary>Copies a picture in as an expression's Neutral or Talking picture and saves. Returns what to tell the streamer.</summary>
    public string AddPicture(string expression, string when, string source) => AddPicture(_avatar.Main(), expression, when, source);

    /// <summary>Checks a picture file and reads it. Returns what is wrong, or null with its bytes and size.</summary>
    static string? Read(string source, out byte[] bytes, out (int Width, int Height)? size)
    {
        bytes = [];
        size = null;
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!PictureTypes.Contains(ext)) return $"Cuetra can not use {Path.GetFileName(source)}. Pick a PNG, GIF, WebP or JPEG picture.";
        var info = new FileInfo(source);
        if (!info.Exists) return $"{Path.GetFileName(source)} is not there any more. Pick it again.";
        if (info.Length > MostBytes) return $"{Path.GetFileName(source)} is over 50 MB. Pick a smaller picture.";
        bytes = File.ReadAllBytes(source);
        size = ImageSize.Read(bytes);
        if (size is null && ext != ".gif") return $"{Path.GetFileName(source)} does not look like a picture Cuetra can read. Save it again as a PNG.";
        return null;
    }

    /// <summary>Copies a picture in as one part's Neutral or Talking picture for an expression and saves. Returns what to tell the streamer.</summary>
    public string AddPicture(PngPart part, string expression, string when, string source)
    {
        var look = _avatar.FindExpression(expression) ?? throw new ArgumentException($"There is no expression {expression}.", nameof(expression));
        if (when is not (Quiet or Talking or Blink)) throw new ArgumentException($"A picture is neutral, talking or blink, not {when}.", nameof(when));
        if (part.IsGroup) return $"{part.Name} is a group, so it has no pictures. Pick one of its parts.";
        if (Read(source, out var bytes, out var size) is { } problem) return problem;
        var ext = Path.GetExtension(source).ToLowerInvariant();

        var first = !_avatar.AllParts().Any(x => x.Part.Variants.Count > 0);
        // The simple avatar keeps its old file names; parts get their own, kept in the part's pictures.
        var simple = part == _avatar.Main() && part.Pictures.Count == 0;
        var file = simple ? FileFor(look.Id, when, ext) : NewFile(part, ext);
        Directory.CreateDirectory(AvatarFolder);
        var target = Path.Combine(AvatarFolder, file);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            AtomicFile.WriteAllBytes(target, bytes);
        if (!simple) part.Pictures.Add(new PngPicture { File = file, Width = size?.Width ?? 0, Height = size?.Height ?? 0 });
        Assign(part, look, when, file, size ?? (0, 0));
        if (first && !_avatar.IsParts && size is { } s && _avatar.ParentOf(part) is null)
        {
            part.X = _avatar.Width / 2.0;
            part.Y = _avatar.Height / 2.0;
            part.Scale = Math.Round(Math.Min(1, 0.9 * Math.Min(_avatar.Width / (double)s.Width, _avatar.Height / (double)s.Height)), 3);
        }
        Save();
        var of = (look.Id == PngExpression.DefaultId ? "" : $" for {look.Name}") + (_avatar.IsParts ? $" of {part.Name}" : "");
        _activity.Info(Category, $"PNG Tuber: added {Path.GetFileName(source)} as the {Word(when)} picture{of}.");
        return $"Added as the {Word(when)} picture{of}.";
    }

    string NewFile(PngPart part, string ext)
    {
        string file;
        do file = $"{part.Id}-{Guid.NewGuid().ToString("n")[..6]}{ext}";
        while (File.Exists(Path.Combine(AvatarFolder, file)));
        return file;
    }

    void Assign(PngPart part, PngExpression look, string when, string file, (int W, int H) size)
    {
        var variant = part.For(look.Id, when);
        if (variant is null) part.Variants.Add(variant = new PngVariant { Id = look.Id == PngExpression.DefaultId ? when : look.Id + "-" + when, Expression = look.Id, When = when });
        var old = variant.File;
        variant.File = file;
        (variant.Width, variant.Height) = size;
        if (!string.Equals(old, file, StringComparison.OrdinalIgnoreCase)) DeleteIfUnused(old);
    }

    /// <summary>Copies pictures into a part's own pictures without putting them in a slot, and saves. Returns what to tell the streamer.</summary>
    public string AddToLibrary(PngPart part, IEnumerable<string> sources)
    {
        if (part.IsGroup) return $"{part.Name} is a group, so it has no pictures.";
        var added = 0;
        string? problem = null;
        foreach (var source in sources)
        {
            if (Read(source, out var bytes, out var size) is { } p) { problem = p; continue; }
            var file = NewFile(part, Path.GetExtension(source).ToLowerInvariant());
            Directory.CreateDirectory(AvatarFolder);
            AtomicFile.WriteAllBytes(Path.Combine(AvatarFolder, file), bytes);
            part.Pictures.Add(new PngPicture { File = file, Width = size?.Width ?? 0, Height = size?.Height ?? 0 });
            added++;
        }
        if (added > 0) Save();
        return problem is not null && added == 0 ? problem
            : (added == 1 ? $"Added a picture to {part.Name}." : $"Added {added} pictures to {part.Name}.") + (problem is null ? "" : " " + problem);
    }

    /// <summary>Puts one of a part's own pictures in an expression's Neutral or Talking slot, and saves.</summary>
    public void UsePicture(PngPart part, string expression, string when, string file)
    {
        var look = _avatar.FindExpression(expression) ?? throw new ArgumentException($"There is no expression {expression}.", nameof(expression));
        var pic = part.Library().FirstOrDefault(p => string.Equals(p.File, file, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"{file} is not one of {part.Name}'s pictures.", nameof(file));
        if (!part.Pictures.Any(p => string.Equals(p.File, pic.File, StringComparison.OrdinalIgnoreCase))) part.Pictures.Add(pic);   // keep it when the slot changes
        Assign(part, look, when, pic.File, (pic.Width, pic.Height));
        Save();
    }

    /// <summary>Deletes one of a part's pictures, from every slot that uses it too, and saves.</summary>
    public void RemoveFromLibrary(PngPart part, string file)
    {
        part.Pictures.RemoveAll(p => string.Equals(p.File, file, StringComparison.OrdinalIgnoreCase));
        part.Variants.RemoveAll(v => string.Equals(v.File, file, StringComparison.OrdinalIgnoreCase));
        DeleteIfUnused(file);
        Save();
    }

    /// <summary>Takes the Neutral or Talking picture away and saves.</summary>
    public void RemovePicture(string when) => RemovePicture(PngExpression.DefaultId, when);

    /// <summary>Takes an expression's Neutral or Talking picture away and saves.</summary>
    public void RemovePicture(string expression, string when) => RemovePicture(_avatar.Main(), expression, when);

    /// <summary>Takes one part's picture for an expression out of its slot and saves. The file stays when the part keeps it.</summary>
    public void RemovePicture(PngPart part, string expression, string when)
    {
        if (part.For(expression, when) is not { } v) return;
        part.Variants.Remove(v);
        DeleteIfUnused(v.File);
        Save();
        _activity.Info(Category, $"PNG Tuber: removed the {Word(when)} picture{(_avatar.IsParts ? " of " + part.Name : "")}.");
    }

    /// <summary>Deletes a file nothing uses any more: no part keeps it and no slot shows it.</summary>
    void DeleteIfUnused(string file)
    {
        if (file.Length == 0) return;
        var used = _avatar.AllParts().Any(x => x.Part.Pictures.Any(p => string.Equals(p.File, file, StringComparison.OrdinalIgnoreCase))
            || x.Part.Variants.Any(v => string.Equals(v.File, file, StringComparison.OrdinalIgnoreCase)));
        if (!used) TryDelete(file);
    }

    // ------------------------------------------------------------------ parts

    /// <summary>Switches between the simple page and parts, and saves. Nothing is deleted either way.</summary>
    public void SetMode(bool parts)
    {
        if (_avatar.IsParts == parts) return;
        _avatar.Mode = parts ? PngAvatar.PartsMode : PngAvatar.Simple;
        var main = _avatar.Main();
        if (parts && main.Name == "Whole picture" && main.Variants.Count > 0) main.Name = "Avatar";
        Save();
        _activity.Info(Category, parts ? "PNG Tuber: switched to parts." : "PNG Tuber: switched to simple. Only the first part shows; the others are kept.");
    }

    /// <summary>Sets the canvas size, keeping each top part at the same spot on it, and saves. Returns what is wrong, or null.</summary>
    public string? SetCanvas(int width, int height)
    {
        if (width < PngAvatar.SmallestCanvas || height < PngAvatar.SmallestCanvas || width > PngAvatar.BiggestCanvas || height > PngAvatar.BiggestCanvas)
            return $"The canvas can be {PngAvatar.SmallestCanvas} to {PngAvatar.BiggestCanvas} pixels each way, not {width} x {height}.";
        if (width == _avatar.Width && height == _avatar.Height) return null;
        foreach (var p in _avatar.Parts)
        {
            p.X = Math.Round(p.X * width / _avatar.Width, 2);
            p.Y = Math.Round(p.Y * height / _avatar.Height, 2);
        }
        _avatar.Width = width;
        _avatar.Height = height;
        Save();
        _activity.Info(Category, $"PNG Tuber: the canvas is {width} x {height} now. Set the browser source in OBS to the same size.");
        return null;
    }

    string NewPartName(string wanted)
    {
        var baseName = string.IsNullOrWhiteSpace(wanted) ? "Part" : wanted.Trim();
        var name = baseName;
        for (var n = 2; _avatar.AllParts().Any(x => string.Equals(x.Part.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{baseName} {n}";
        return name;
    }

    /// <summary>Makes a new part or group on top, in the middle of the canvas, and saves. Null when there are too many.</summary>
    public PngPart? AddPart(string? name = null, bool group = false, PngPart? into = null)
    {
        if (_avatar.AllParts().Count() >= MostParts) return null;
        var p = new PngPart { Id = "p" + Guid.NewGuid().ToString("n")[..8], Name = NewPartName(name ?? (group ? "Group" : "Part")), IsGroup = group };
        var list = into?.Parts ?? _avatar.Parts;
        list.Add(p);
        var (x, y) = PngPlace.ParentWorld(_avatar, p).Invert().Apply(_avatar.Width / 2.0, _avatar.Height / 2.0);
        (p.X, p.Y) = (Math.Round(x, 2), Math.Round(y, 2));
        Save();
        _activity.Info(Category, $"PNG Tuber: added the {(group ? "group" : "part")} {p.Name}.");
        return p;
    }

    /// <summary>Makes a part from a picture file, named after it, with the picture as its Neutral one. Returns the part, or null with what is wrong.</summary>
    public (PngPart? Part, string Said) AddPartFrom(string source, PngPart? into = null)
    {
        if (Read(source, out _, out var size) is { } problem) return (null, problem);
        var p = AddPart(Path.GetFileNameWithoutExtension(source), into: into);
        if (p is null) return (null, $"That is {MostParts} parts, the most there can be.");
        var said = AddPicture(p, _avatar.Default().Id, Quiet, source);
        if (size is { } s && s.Width > 0 && s.Height > 0)
        {
            // Pictures drawn on the full canvas, like most layered avatars, line up as they are; a bigger one is fitted.
            var fit = Math.Min(_avatar.Width / (double)s.Width, _avatar.Height / (double)s.Height);
            p.Scale = fit < 1 ? Math.Round(0.9 * fit, 3) : 1;
            Save();
        }
        return (p, said);
    }

    /// <summary>Deletes a part, the parts inside it, and their pictures, and saves.</summary>
    public void RemovePart(PngPart part)
    {
        var gone = _avatar.AllParts().Where(x => PngAvatar.Within(x.Part, part)).Select(x => x.Part).ToList();
        _avatar.ListOf(part).Remove(part);
        lock (_gate) foreach (var g in gone) _hidden.Remove(g.Id);
        foreach (var g in gone)
            foreach (var f in g.Library().Select(x => x.File).ToList()) DeleteIfUnused(f);
        foreach (var m in _avatar.Moves) m.Lanes.RemoveAll(l => gone.Any(g => string.Equals(g.Id, l.Part, StringComparison.OrdinalIgnoreCase)));
        ForgetFilters(l => gone.Any(g => string.Equals(g.Id, l.Part, StringComparison.OrdinalIgnoreCase)));
        Save();
        _activity.Info(Category, $"PNG Tuber: deleted {part.Name}.");
    }

    /// <summary>Copies a part, with its pictures shared, just above it, and saves.</summary>
    public PngPart? DuplicatePart(PngPart part)
    {
        if (_avatar.AllParts().Count() >= MostParts) return null;
        var json = JsonSerializer.Serialize(part);
        var copy = JsonSerializer.Deserialize<PngPart>(json)!;
        foreach (var (p, _, _) in new PngAvatar { Parts = { copy } }.AllParts()) p.Id = "p" + Guid.NewGuid().ToString("n")[..8];
        copy.Name = NewPartName(part.Name);
        // Each copy keeps its own files, so deleting one never takes the other's pictures.
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (p, _, _) in new PngAvatar { Parts = { copy } }.AllParts())
        {
            foreach (var pic in p.Pictures) pic.File = CopyFile(p, pic.File, files);
            foreach (var v in p.Variants) v.File = CopyFile(p, v.File, files);
        }
        var list = _avatar.ListOf(part);
        list.Insert(list.IndexOf(part) + 1, copy);
        Save();
        return copy;
    }

    string CopyFile(PngPart owner, string file, Dictionary<string, string> done)
    {
        if (file.Length == 0) return file;
        if (done.TryGetValue(file, out var again)) return again;
        var to = NewFile(owner, Path.GetExtension(file));
        try { File.Copy(Path.Combine(AvatarFolder, file), Path.Combine(AvatarFolder, to)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(Category, $"PNG Tuber: could not copy the picture {file} ({e.Message}). The copy shares it.");
            to = file;
        }
        return done[file] = to;
    }

    /// <summary>Moves a part above or below another, or into a group, keeping where it looks, and saves. Returns what is wrong, or null.</summary>
    public string? MovePart(PngPart part, PngPart target, string where)
    {
        if (part == target) return null;
        if (PngAvatar.Within(target, part)) return $"{part.Name} can not go inside a part that is inside it.";
        if (where == "into")
            PngPlace.Regroup(_avatar, part, target, target.Parts.Count);
        else
        {
            var parent = _avatar.ParentOf(target);
            // Drawing order is bottom first: "above" on screen means after it in the list.
            var list = parent?.Parts ?? _avatar.Parts;
            var at = list.IndexOf(target) + (where == "above" ? 1 : 0);
            if (_avatar.ListOf(part) == list && list.IndexOf(part) < at) at--;
            PngPlace.Regroup(_avatar, part, parent, at);
        }
        Save();
        return null;
    }

    /// <summary>Moves a part out of any group to the very bottom of the list, drawn under everything, keeping where it looks, and saves.</summary>
    public void MovePartToBottom(PngPart part)
    {
        if (_avatar.Parts.IndexOf(part) == 0) return;
        PngPlace.Regroup(_avatar, part, null, 0);
        Save();
    }

    /// <summary>One step up or down in drawing order, among the parts it sits with, and saves.</summary>
    public void Nudge(PngPart part, bool up)
    {
        var list = _avatar.ListOf(part);
        var i = list.IndexOf(part);
        var to = i + (up ? 1 : -1);
        if (to < 0 || to >= list.Count) return;
        (list[i], list[to]) = (list[to], list[i]);
        Save();
    }

    /// <summary>Parts hidden by a step or the page's switch, on every browser source.</summary>
    public IReadOnlyList<PngPart> HiddenParts()
    {
        lock (_gate) return _avatar.AllParts().Select(x => x.Part).Where(p => _hidden.Contains(p.Id)).ToList();
    }

    public bool IsHidden(PngPart part) { lock (_gate) return _hidden.Contains(part.Id); }

    /// <summary>Shows or hides a part on stream until Cuetra restarts; null flips it. Fires the part trigger when it changes.</summary>
    public void SetPartShown(PngPart part, bool? show, string by = "")
    {
        bool shown;
        lock (_gate)
        {
            var now = !_hidden.Contains(part.Id);
            shown = show ?? !now;
            if (shown == now) return;
            if (shown) _hidden.Remove(part.Id); else _hidden.Add(part.Id);
        }
        Bump();
        if (Publish is { } publish)
            Fire(publish, PartType, new() { ["pngPart"] = part.Name, ["pngPartId"] = part.Id, ["pngPartShown"] = shown, ["pngPartBy"] = by });
    }

    static string Word(string when) => when == Talking ? "Talking" : "Neutral";

    /// <summary>
    /// Takes a picture nothing uses out of the avatar's folder. It waits in .undo, so Undo can bring it
    /// back, until Cuetra starts again.
    /// </summary>
    void TryDelete(string file)
    {
        if (file.Length == 0) return;
        var from = Path.Combine(AvatarFolder, file);
        if (!File.Exists(from)) return;
        try
        {
            Directory.CreateDirectory(UndoFolder);
            File.Move(from, Path.Combine(UndoFolder, file), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(Category, $"PNG Tuber: could not take away the old picture {file} ({e.Message}). Delete it from {FolderText} when OBS lets go of it.");
        }
    }

    // ------------------------------------------------------------------ undo

    /// <summary>How many changes Undo can take back.</summary>
    public const int MostUndo = 100;
    readonly List<string> _undo = new(), _redo = new();
    string _savedJson = "";
    long _lastChange = long.MinValue;
    bool _restoring;

    string UndoFolder => Path.Combine(AvatarFolder, ".undo");

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The next save starts a change of its own, however soon it comes. A key press is one change.</summary>
    public void EndChange() => _lastChange = long.MinValue;

    /// <summary>Takes back the last saved change. False when there is nothing to take back.</summary>
    public bool Undo() => Restore(_undo, _redo);

    /// <summary>Puts back the change Undo took back. False when there is none.</summary>
    public bool Redo() => Restore(_redo, _undo);

    /// <summary>Called by Save: keeps the avatar as it was before this change. Saves a moment apart are one change.</summary>
    void Remember()
    {
        var json = JsonSerializer.Serialize(_avatar);
        if (json == _savedJson) return;
        if (!_restoring)
        {
            var now = _now();
            if (_undo.Count == 0 || _lastChange == long.MinValue || now - _lastChange > 250)
            {
                _undo.Add(_savedJson);
                if (_undo.Count > MostUndo) _undo.RemoveAt(0);
            }
            _lastChange = now;
            _redo.Clear();
        }
        _savedJson = json;
    }

    bool Restore(List<string> from, List<string> to)
    {
        if (from.Count == 0) return false;
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_savedJson);
        var before = Files(_avatar);
        _avatar = JsonSerializer.Deserialize<PngAvatar>(json) ?? new PngAvatar();
        _avatar.Main();
        _avatar.Default();
        var after = Files(_avatar);
        foreach (var f in after.Where(f => !File.Exists(Path.Combine(AvatarFolder, f)) && File.Exists(Path.Combine(UndoFolder, f))))
        {
            try { File.Move(Path.Combine(UndoFolder, f), Path.Combine(AvatarFolder, f)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _activity.Warn(Category, $"PNG Tuber: could not bring back the picture {f} ({e.Message}).");
            }
        }
        foreach (var f in before.Except(after, StringComparer.OrdinalIgnoreCase)) TryDelete(f);
        _restoring = true;
        try { Save(); }
        finally { _restoring = false; _lastChange = long.MinValue; }
        return true;
    }

    static HashSet<string> Files(PngAvatar a) => a.AllParts().SelectMany(x => x.Part.Library().Select(p => p.File))
        .Where(f => f.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Pictures waiting in .undo from last time are deleted for good when Cuetra starts.</summary>
    void ClearUndoFolder()
    {
        try { if (Directory.Exists(UndoFolder)) Directory.Delete(UndoFolder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
        /// <summary>The mouth opens at this level: some way under the clip's loudest, so it shuts in the soft gaps between words.</summary>
        public double OpenAt = ClipTalkAtDb;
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
        _ = Task.Run(() =>
        {
            var levels = MicLevel.Envelope(audio, StepMs);
            var loudest = levels.Length > 0 ? levels.Max() : MicLevel.Silence;
            lock (_gate) { clip.OpenAt = Math.Max(ClipTalkAtDb, loudest - VoiceGapDb); clip.Levels = levels; }
        });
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
            var open = false;
            foreach (var c in _clips)
            {
                if (c.Done || c.PausedAt >= 0 || !c.Mouth || c.Levels is not { } levels) continue;   // paused: the mouth shuts
                var at = now - c.Started - c.PausedFor;
                var i = (int)(at / StepMs);
                if (i < 0 || i >= levels.Length) continue;
                if (levels[i] >= c.OpenAt && !open) { open = true; _clipFrom = c.Sound ? "sound" : "voice"; }
            }
            _clips.RemoveAll(c => c.Done || (c.Levels is { } l && c.PausedAt < 0 && now - c.Started - c.PausedFor >= (long)l.Length * StepMs));
            changed = _clipTalk.Hear(open ? 0 : MicLevel.Silence, now);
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
            _activity.Error(Category, $"PNG Tuber: could not open the mic {(open.Length == 0 ? "(Windows default)" : open)}: {e.Message} Pick another mic in the PNG Tuber widget, or check Windows mic privacy settings.");
        }
    }

    // ------------------------------------------------------------------ browser sources

    /// <summary>Wakes the browser sources so they read something kept outside this avatar, like whether it is shown on stream.</summary>
    internal void Refresh() => Bump();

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
            return JsonSerializer.Serialize(new
            {
                v = _v, talking = TalkingNow(), from = FromNow(), expression = ShownNow(), hidden = _hidden.ToArray(),
                move = _move, moveSeq = _moveSeq, moveLoop = _moveLoop, blink = _blinkSeq, rev = _rev, filters = FiltersLive(),
            });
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
            id = p.Id, name = p.Name, x = p.X, y = p.Y, scale = p.Scale, rotation = p.Rotation,
            group = p.IsGroup, pictureX = p.PictureX, pictureY = p.PictureY, flipX = p.FlipX, flipY = p.FlipY,
            missing = p.Missing, onlyIn = p.OnlyIn,
            motion = new
            {
                idle = p.Motion.Idle, talk = p.Motion.Talk, strength = p.Motion.Strength, speed = p.Motion.Speed,
                tunes = p.Motion.Tunes.Select(t => new { kind = t.Kind, strength = t.Strength, speed = t.Speed, inMs = t.InMs, play = t.Play, outMs = t.OutMs }),
            },
            springy = p.Springy, wobble = p.Wobble,
            variants = p.Variants.Where(v => v.File.Length > 0).Select(v => new { id = v.Id, expression = v.Expression, when = v.When, url = "/pngtuber/files/" + Uri.EscapeDataString(v.File) + "?r=" + rev, width = v.Width, height = v.Height }),
            parts = p.Parts.Select(PartData),
        };
        return new
        {
            rev = Rev, name = a.Name, width = a.Width, height = a.Height, mode = a.IsParts ? "parts" : "simple",
            blink = new { on = a.Blink.On, every = a.Blink.EverySeconds, shut = a.Blink.ShutMs },
            moves = a.Moves.Select(m => new
            {
                id = m.Id, name = m.Name, length = PngAnimate.Length(m), loop = m.Loop,
                lanes = m.Lanes.Where(l => l.Keys.Count > 0).Select(l => new
                {
                    part = l.Part,
                    keys = l.Keys.OrderBy(k => k.T).Select(k => new { t = k.T, x = k.X, y = k.Y, turn = k.Turn, size = k.Size, ease = k.Ease }),
                }),
            }),
            first = a.Default().Id,
            fade = a.FadeMs,
            fps = a.Fps,
            // Any picture in any part, groups included, so the page only asks for pictures when there are none.
            hasPictures = (a.IsParts ? a.AllParts().Select(x => x.Part) : [a.Main()]).Any(p => p.Variants.Any(v => v.File.Length > 0)),
            filters = FiltersSaved(),
            expressions = a.Expressions.Select(e => new { id = e.Id, name = e.Name }),
            // Simple shows only the first part; the others wait for parts mode.
            parts = (a.IsParts ? a.Parts : a.Parts.Take(1)).Select(PartData),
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
