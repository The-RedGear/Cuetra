using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>The PNG Tuber page's blink, motion and moves: the panels, the timeline and the moving stage.</summary>
public sealed partial class PngTuberPage
{
    public const string NoExpression = "No expression";

    readonly Dictionary<string, PngSpring> _springs = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, PngPose> _poses = new(StringComparer.OrdinalIgnoreCase);
    IDisposable? _frames;
    double _clock = -1, _talkStart = -1e9, _talkStop = -1e9, _moveStart, _blinkUntil, _nextBlink, _time;
    int _moveSeqSeen = -1;
    bool _wasTalkingOnStage, _motionPreview = true, _hadPoses;
    string _editingMove = "";
    (string Part, double T)? _pickedKey;
    PngPart? _keyPart;
    (double X, double Y, double Scale, double Turn) _keyRest;

    void InitMotion()
    {
        PickBlink = new RelayCommand(() => Pick(PngTuberService.Blink));
        RemoveBlink = new RelayCommand(() => Remove(PngTuberService.Blink), () => BlinkFile is not null);
        AddMove = new RelayCommand(() =>
        {
            if (Tuber.AddMove() is { } m) { _editingMove = m.Id; _time = 0; InspectorTab = MotionTab; Message = $"Added {m.Name}. Move the playhead, then drag a part on the stage to set a key."; }
            else Message = $"That is {PngTuberService.MostMoves} moves, the most there can be.";
            RaiseMoves();
        });
        DeleteMove = new RelayCommand(() =>
        {
            if (EditingMove is not { } m) return;
            var ask = new ConfirmDialog("Delete move", $"Delete {m.Name}? This can not be undone.", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            Tuber.RemoveMove(m);
            _editingMove = "";
            Message = $"Deleted {m.Name}.";
            RaiseMoves();
        }, () => EditingMove is not null);
        PlayMove = new RelayCommand(() =>
        {
            if (EditingMove is not { } m) return;
            if (Tuber.PlayingMove == m) Tuber.StopMove("page");
            else Tuber.PlayMove(m.Id, by: "page");
            Raise(nameof(PlayText));
        }, () => EditingMove is not null);
        DeleteKey = new RelayCommand(() =>
        {
            if (PickedKey() is not { } k || EditingMove is not { } m) return;
            m.LaneOf(_pickedKey!.Value.Part)?.Keys.Remove(k);
            m.Lanes.RemoveAll(l => l.Keys.Count == 0);
            _pickedKey = null;
            Tuber.Save();
            RaiseLanes();
        }, () => _pickedKey is not null);
        RebuildMoves();
        RebuildMotionChoices();
    }

    // ------------------------------------------------------------------ blink

    public string? BlinkFile => FileOf(PngTuberService.Blink);
    public RelayCommand PickBlink { get; private set; } = null!;
    public RelayCommand RemoveBlink { get; private set; } = null!;

    public bool BlinkOn
    {
        get => Tuber.Avatar.Blink.On;
        set { if (value == Tuber.Avatar.Blink.On) return; Tuber.Avatar.Blink.On = value; Tuber.Save(); Raise(); }
    }

    /// <summary>About how often, in seconds.</summary>
    public double BlinkEvery
    {
        get => Tuber.Avatar.Blink.EverySeconds;
        set { Tuber.Avatar.Blink.EverySeconds = Math.Round(Math.Clamp(value, 1, 15), 1); Raise(); Raise(nameof(BlinkEveryText)); SaveSoon(); }
    }

    public string BlinkEveryText => Tuber.Avatar.Blink.EverySeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";

    public double BlinkShut
    {
        get => Tuber.Avatar.Blink.ShutMs;
        set { Tuber.Avatar.Blink.ShutMs = (int)Math.Round(Math.Clamp(value, 40, 500)); Raise(); Raise(nameof(BlinkShutText)); SaveSoon(); }
    }

    public string BlinkShutText => $"{Tuber.Avatar.Blink.ShutMs} ms";

    bool HasBlinkPictures => Tuber.Avatar.AllParts().Any(x => x.Part.Variants.Any(v => v.When == PngTuberService.Blink && v.File.Length > 0));
    public string BlinkHint => HasBlinkPictures ? "A little random, so it looks alive." : "Add a Blink picture, eyes shut, to blink.";

    /// <summary>The eyes are shut on the stage right now.</summary>
    bool Blinking => _clock >= 0 && _clock < _blinkUntil;

    // ------------------------------------------------------------------ motion

    public string MotionTitle => IsParts ? $"Motion: {Part.Name}" : "Motion";
    public IReadOnlyList<PngMotionChoice> IdleChoices { get; private set; } = [];
    public IReadOnlyList<PngMotionChoice> TalkChoices { get; private set; } = [];

    void RebuildMotionChoices()
    {
        IdleChoices = PngAnimate.IdleKinds.Select(k => new PngMotionChoice(this, k, idle: true)).ToList();
        TalkChoices = PngAnimate.TalkKinds.Select(k => new PngMotionChoice(this, k, idle: false)).ToList();
        Raise(nameof(IdleChoices)); Raise(nameof(TalkChoices));
        // A new list only when the motions that are on change: a new list on every pick made the list clear its
        // selection, which picked nothing, which made a new list, round and round until Cuetra crashed.
        var kinds = PngPartMotion.Kinds(Part.Motion.Idle).Concat(PngPartMotion.Kinds(Part.Motion.Talk)).Select(Capital).ToList();
        if (!kinds.SequenceEqual(_tuneKinds)) { _tuneKinds = kinds; Raise(nameof(TuneKinds)); Raise(nameof(HasTuneKinds)); }
        RaiseTune();
    }

    // ------------------------------------------------------------------ each motion's own settings

    string _tuneKind = "";
    IReadOnlyList<string> _tuneKinds = [];

    /// <summary>The motions that are on, idle ones first, to pick one to adjust. The same list until they change.</summary>
    public IReadOnlyList<string> TuneKinds => _tuneKinds;

    public bool HasTuneKinds => TuneKinds.Count > 0;

    /// <summary>The motion the sliders below adjust, like Squash.</summary>
    public string? TuneKind
    {
        get => TuneKinds.FirstOrDefault(k => string.Equals(k, _tuneKind, StringComparison.OrdinalIgnoreCase)) ?? TuneKinds.FirstOrDefault();
        set
        {
            // The list clears its pick while it changes: that is not a pick, so keep the one there was.
            if (value is null || string.Equals(value, _tuneKind, StringComparison.OrdinalIgnoreCase)) return;
            _tuneKind = value;
            RaiseTune();
        }
    }

    string TuneKey => (TuneKind ?? "").ToLowerInvariant();
    PngMotionTune ShownTune => Part.Motion.Tune(TuneKey);
    /// <summary>Talking motions ease in and out; idle ones always run.</summary>
    public bool TuneIsTalk => PngPartMotion.Has(Part.Motion.Talk, TuneKey);

    void ChangeTune(Action<PngMotionTune> change)
    {
        if (TuneKey.Length == 0) return;
        change(Part.Motion.TuneToChange(TuneKey));
        RaiseTune();
        SaveSoon();
    }

    public double TuneStrength { get => ShownTune.Strength; set => ChangeTune(t => t.Strength = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostStrength))); }
    public string TuneStrengthText => $"{ShownTune.Strength}%";
    public double TuneSpeed { get => ShownTune.Speed; set => ChangeTune(t => t.Speed = Math.Round(Math.Clamp(value, 0.25, 3), 2)); }
    public string TuneSpeedText => ShownTune.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";
    public double TuneIn { get => ShownTune.InMs; set => ChangeTune(t => t.InMs = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostEaseMs) / 10) * 10); }
    public string TuneInText => Ms(ShownTune.InMs);
    public double TunePlay { get => ShownTune.Play; set => ChangeTune(t => t.Play = (int)Math.Round(Math.Clamp(value, 0, 100))); }
    public string TunePlayText => ShownTune.Play switch { < 35 => "Sharp", > 65 => "Gentle", _ => "Even" };
    public double TuneOut { get => ShownTune.OutMs; set => ChangeTune(t => t.OutMs = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostEaseMs) / 10) * 10); }
    public string TuneOutText => Ms(ShownTune.OutMs);

    static string Ms(int ms) => ms == 0 ? "At once" : ms < 1000 ? $"{ms} ms" : (ms / 1000.0).ToString("0.##", CultureInfo.InvariantCulture) + " s";

    /// <summary>Puts the picked motion back to its defaults.</summary>
    public RelayCommand ResetTune => _resetTune ??= new RelayCommand(() =>
    {
        if (Part.Motion.Tunes.RemoveAll(t => string.Equals(t.Kind, TuneKey, StringComparison.OrdinalIgnoreCase)) == 0) return;
        RaiseTune();
        SaveSoon();
    });
    RelayCommand? _resetTune;

    void RaiseTune()
    {
        Raise(nameof(TuneKind)); Raise(nameof(TuneIsTalk));
        Raise(nameof(TuneStrength)); Raise(nameof(TuneStrengthText)); Raise(nameof(TuneSpeed)); Raise(nameof(TuneSpeedText));
        Raise(nameof(TuneIn)); Raise(nameof(TuneInText)); Raise(nameof(TunePlay)); Raise(nameof(TunePlayText)); Raise(nameof(TuneOut)); Raise(nameof(TuneOutText));
    }

    internal bool HasMotion(bool idle, string kind)
    {
        var list = idle ? Part.Motion.Idle : Part.Motion.Talk;
        return kind == "none" ? PngPartMotion.Kinds(list).Count == 0 : PngPartMotion.Has(list, kind);
    }

    /// <summary>Ticks a motion on or off: several can run at once. None takes them all off.</summary>
    internal void SetMotion(bool idle, string kind, bool on)
    {
        var m = Part.Motion;
        var order = idle ? PngAnimate.IdleKinds : PngAnimate.TalkKinds;
        var kinds = PngPartMotion.Kinds(idle ? m.Idle : m.Talk).ToList();
        if (kind == "none") { if (!on) return; kinds.Clear(); }
        else if (on) kinds.Add(kind);
        else kinds.Remove(kind);
        var list = PngPartMotion.Join(kinds, order);
        if (list == (idle ? m.Idle : m.Talk)) { RebuildMotionChoices(); return; }
        if (idle) m.Idle = list; else m.Talk = list;
        Tuber.Save();
        RebuildMotionChoices();
        RebuildParts();
    }

    public double MotionStrength
    {
        get => Part.Motion.Strength;
        set { Part.Motion.Strength = (int)Math.Round(Math.Clamp(value, 0, 200)); Raise(); Raise(nameof(StrengthText)); SaveSoon(); }
    }

    public string StrengthText => $"{Part.Motion.Strength}%";

    public double MotionSpeed
    {
        get => Part.Motion.Speed;
        set { Part.Motion.Speed = Math.Round(Math.Clamp(value, 0.25, 3), 2); Raise(); Raise(nameof(SpeedText)); SaveSoon(); }
    }

    public string SpeedText => Part.Motion.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";

    /// <summary>Springy needs something to lag behind: only parts inside a group.</summary>
    public bool CanSpring => IsParts && Tuber.Avatar.ParentOf(Part) is not null;

    public bool Springy
    {
        get => Part.Springy;
        set { if (value == Part.Springy) return; Part.Springy = value; _springs.Remove(Part.Id); Tuber.Save(); Raise(); RebuildParts(); }
    }

    public double Wobble
    {
        get => Part.Wobble;
        set { Part.Wobble = (int)Math.Round(Math.Clamp(value, 0, 100)); _springs.Remove(Part.Id); Raise(); Raise(nameof(WobbleText)); SaveSoon(); }
    }

    public string WobbleText => $"{Part.Wobble}%";

    /// <summary>The stage plays motion and blinking. Off while you place parts, if you like.</summary>
    public bool MotionPreview
    {
        get => _motionPreview;
        set { if (Set(ref _motionPreview, value) && !value) { _poses.Clear(); _springs.Clear(); _blinkUntil = 0; RaiseStage(); Raise(nameof(SimpleMotion)); Raise(nameof(ShownFile)); } }
    }

    void RaiseMotion()
    {
        RebuildMotionChoices();
        Raise(nameof(MotionTitle)); Raise(nameof(MotionStrength)); Raise(nameof(StrengthText)); Raise(nameof(MotionSpeed)); Raise(nameof(SpeedText));
        Raise(nameof(CanSpring)); Raise(nameof(Springy)); Raise(nameof(Wobble)); Raise(nameof(WobbleText));
        Raise(nameof(BlinkFile)); Raise(nameof(BlinkHint));
        RemoveBlink?.NotifyCanExecuteChanged();
        RaiseLanes();
    }

    // ------------------------------------------------------------------ moves

    public ObservableCollection<PngMoveChip> Moves { get; } = new();
    public RelayCommand AddMove { get; private set; } = null!;
    public RelayCommand DeleteMove { get; private set; } = null!;
    public RelayCommand PlayMove { get; private set; } = null!;
    public RelayCommand DeleteKey { get; private set; } = null!;

    /// <summary>The move being edited under the stage, or null.</summary>
    public PngMove? EditingMove => _editingMove.Length > 0 ? Tuber.Avatar.FindMove(_editingMove) : null;
    public bool HasEditingMove => EditingMove is not null;
    public bool HasNoMoves => Tuber.Avatar.Moves.Count == 0;
    public string PlayText => EditingMove is { } m && Tuber.PlayingMove == m ? "Stop" : "Play";

    internal void PickMove(PngMove m)
    {
        _editingMove = _editingMove == m.Id ? "" : m.Id;
        if (_editingMove.Length > 0) InspectorTab = MotionTab;   // the move's settings are on the Motion tab
        _time = 0;
        _pickedKey = null;
        RaiseMoves();
    }

    void RebuildMoves()
    {
        Moves.Clear();
        foreach (var m in Tuber.Avatar.Moves) Moves.Add(new PngMoveChip(this, m, m.Id == _editingMove));
    }

    void RaiseMoves()
    {
        if (EditingMove is null) _editingMove = "";
        RebuildMoves();
        Raise(nameof(EditingMove)); Raise(nameof(HasEditingMove)); Raise(nameof(HasNoMoves)); Raise(nameof(PlayText));
        Raise(nameof(MoveName)); Raise(nameof(MoveLength)); Raise(nameof(MoveLengthText)); Raise(nameof(MoveLoop)); Raise(nameof(MoveHotkey));
        Raise(nameof(MoveWhenChoices)); Raise(nameof(MoveWhen));
        DeleteMove.NotifyCanExecuteChanged(); PlayMove.NotifyCanExecuteChanged();
        RaiseLanes();
        RaiseStage();
    }

    public string MoveName
    {
        get => EditingMove?.Name ?? "";
        set
        {
            if (EditingMove is not { } m) return;
            var name = (value ?? "").Trim();
            if (name.Length == 0 || name == m.Name) { Raise(); return; }
            if (Tuber.Avatar.FindMove(name) is { } other && other != m) { Message = $"There is already a move called {name}."; Raise(); return; }
            m.Name = name;
            Tuber.Save();
            RaiseMoves();
        }
    }

    public double MoveLength
    {
        get => EditingMove?.Length ?? 2;
        set
        {
            if (EditingMove is not { } m) return;
            m.Length = Math.Round(Math.Clamp(value, 0.2, 30), 1);
            _time = Math.Min(_time, m.Length);
            Raise(); Raise(nameof(MoveLengthText));
            SaveSoon();
            RaiseLanes();
        }
    }

    public string MoveLengthText => (EditingMove?.Length ?? 2).ToString("0.0", CultureInfo.InvariantCulture) + " s";

    public bool MoveLoop
    {
        get => EditingMove?.Loop ?? false;
        set { if (EditingMove is not { } m || m.Loop == value) return; m.Loop = value; Tuber.Save(); Raise(); }
    }

    public string MoveHotkey
    {
        get => EditingMove?.Hotkey ?? "";
        set
        {
            if (EditingMove is not { } m) return;
            if (Tuber.SetMoveHotkey(m, value) is { } problem) Message = problem;
            Raise();
            RebuildMoves();
        }
    }

    public IReadOnlyList<string> MoveWhenChoices => [NoExpression, .. Tuber.Avatar.Expressions.Select(e => e.Name)];

    /// <summary>The expression that starts this move when it comes on, or No expression.</summary>
    public string MoveWhen
    {
        get => EditingMove is { } m && Tuber.Avatar.FindExpression(m.WhenExpression) is { } e && m.WhenExpression.Length > 0 ? e.Name : NoExpression;
        set
        {
            if (EditingMove is not { } m || value is null) return;
            m.WhenExpression = value == NoExpression ? "" : Tuber.Avatar.FindExpression(value)?.Id ?? "";
            Tuber.Save();
            Raise();
        }
    }

    // ------------------------------------------------------------------ the timeline

    /// <summary>One row per part with keys in the move, and the picked part's, ready for its first key.</summary>
    public ObservableCollection<PngLaneRow> Lanes { get; } = new();
    public IReadOnlyList<PngTick> Ticks { get; private set; } = [];

    /// <summary>The playhead, from 0 at the start to 1 at the end.</summary>
    public double PlayheadFraction => EditingMove is { } m ? Math.Clamp(_time / PngAnimate.Length(m), 0, 1) : 0;
    public string TimeText => _time.ToString("0.00", CultureInfo.InvariantCulture) + " s";

    void RaiseLanes()
    {
        Lanes.Clear();
        var m = EditingMove;
        if (m is not null)
        {
            var len = PngAnimate.Length(m);
            var tick = len <= 2 ? 0.5 : len <= 6 ? 1 : len <= 15 ? 2.5 : 5;
            Ticks = Enumerable.Range(0, (int)Math.Floor(len / tick + 1e-6) + 1)
                .Select(i => new PngTick(i * tick / len, (i * tick).ToString("0.#", CultureInfo.InvariantCulture) + (i == 0 ? " s" : ""))).ToList();
            var parts = Tuber.Avatar.IsParts ? Tuber.Avatar.AllParts().Select(x => x.Part).ToList() : [Tuber.Avatar.Main()];
            foreach (var p in parts)
            {
                var lane = m.LaneOf(p.Id);
                if (lane is not { Keys.Count: > 0 } && p != Part) continue;
                var keys = (lane?.Keys ?? []).OrderBy(k => k.T).Select(k => new PngKeyDot(this, p.Id, k, Math.Clamp(k.T / len, 0, 1),
                    _pickedKey is { } pk && string.Equals(pk.Part, p.Id, StringComparison.OrdinalIgnoreCase) && Math.Abs(pk.T - k.T) < 0.001)).ToList();
                Lanes.Add(new PngLaneRow(Tuber.Avatar.IsParts ? p.Name : "Whole avatar", keys, p == Part));
            }
        }
        else Ticks = [];
        Raise(nameof(Ticks)); Raise(nameof(PlayheadFraction)); Raise(nameof(TimeText));
        Raise(nameof(HasPickedKey)); Raise(nameof(KeyTitle)); Raise(nameof(KeyEase));
        DeleteKey?.NotifyCanExecuteChanged();
    }

    /// <summary>The timeline was clicked or dragged: move the playhead there.</summary>
    public void SetPlayhead(double fraction)
    {
        if (EditingMove is not { } m) return;
        if (Tuber.PlayingMove == m) Tuber.StopMove("page");
        _time = Math.Round(Math.Clamp(fraction, 0, 1) * PngAnimate.Length(m), 2);
        _pickedKey = null;
        RaiseLanes();
        PoseNow();
    }

    internal void PickKey(string partId, PngKey k)
    {
        _pickedKey = (partId, k.T);
        _time = k.T;
        if (Tuber.Avatar.FindPart(partId) is { } p && Tuber.Avatar.IsParts && p != Part) PickPart(p);
        RaiseLanes();
        PoseNow();
    }

    PngKey? PickedKey() => _pickedKey is { } pk && EditingMove?.LaneOf(pk.Part) is { } lane ? lane.Keys.FirstOrDefault(k => Math.Abs(k.T - pk.T) < 0.001) : null;
    public bool HasPickedKey => PickedKey() is not null;
    public string KeyTitle => PickedKey() is { } k ? $"Key at {k.T.ToString("0.##", CultureInfo.InvariantCulture)} s" : "";
    public IReadOnlyList<string> EaseChoices => PngAnimate.Eases;

    /// <summary>How the part gets to the picked key: smooth, linear, snap or bounce.</summary>
    public string KeyEase
    {
        get => PickedKey()?.Ease ?? "smooth";
        set { if (PickedKey() is not { } k || value is null || k.Ease == value) return; k.Ease = value; Tuber.Save(); Raise(); }
    }

    // ------------------------------------------------------------------ setting keys from the stage

    /// <summary>
    /// A drag on the stage is starting while a move is open: the part jumps to where the move has it at
    /// the playhead, so the drag sets that key. <see cref="EndKeyEdit"/> writes the key and puts the
    /// part's own place back.
    /// </summary>
    void BeginKeyEdit()
    {
        if (EditingMove is not { } m || Tuber.PlayingMove is not null) return;
        var p = Part;
        _keyPart = p;
        _keyRest = (p.X, p.Y, p.Scale, p.Rotation);
        var q = PngAnimate.Key(m, p.Id, _time);
        (p.X, p.Y, p.Scale, p.Rotation) = (p.X + q.Dx, p.Y + q.Dy, p.Scale * q.Sx, p.Rotation + q.Turn);
        _poses.Remove(p.Id);
    }

    /// <summary>True when a key was set.</summary>
    bool EndKeyEdit(bool changed)
    {
        if (_keyPart is not { } p) return false;
        _keyPart = null;
        var (x, y, s, r) = _keyRest;
        var key = new PngKey
        {
            T = Math.Round(_time, 2),
            X = Math.Round(p.X - x, 1),
            Y = Math.Round(p.Y - y, 1),
            Turn = Math.Round(p.Rotation - r, 1),
            Size = Math.Round(p.Scale / Math.Max(1e-6, s) * 100, 1),
        };
        (p.X, p.Y, p.Scale, p.Rotation) = (x, y, s, r);
        if (!changed || EditingMove is not { } m) { PoseNow(); return false; }
        SetKey(m, p, key);
        Tuber.Save();
        _pickedKey = (p.Id, key.T);
        RaiseLanes();
        RaisePlace();
        PoseNow();
        Message = $"Set a key for {(Tuber.Avatar.IsParts ? p.Name : "the avatar")} at {key.T.ToString("0.##", CultureInfo.InvariantCulture)} s.";
        return true;
    }

    /// <summary>Puts a key in the part's lane, over any key at the same moment.</summary>
    internal static void SetKey(PngMove m, PngPart p, PngKey key)
    {
        var lane = m.LaneOf(p.Id);
        if (lane is null) m.Lanes.Add(lane = new PngLane { Part = p.Id });
        if (lane.Keys.FirstOrDefault(k => Math.Abs(k.T - key.T) < 0.02) is { } same) { key.Ease = same.Ease; lane.Keys.Remove(same); }
        lane.Keys.Add(key);
        lane.Keys.Sort((a, b) => a.T.CompareTo(b.T));
    }

    // ------------------------------------------------------------------ the moving stage

    /// <summary>The whole avatar's motion in Simple, around the picture's middle.</summary>
    public Affine SimpleMotion
    {
        get
        {
            if (IsParts) return Affine.Identity;
            // Its own flip and turn first, as the browser source does, then the motion.
            var main = Tuber.Avatar.Main();
            var flip = Affine.Size(main.FlipX ? -1 : 1, main.FlipY ? -1 : 1);
            return _poses.TryGetValue(main.Id, out var q)
                ? flip * Affine.Size(q.Sx, q.Sy) * Affine.Turn(main.Rotation + q.Turn) * Affine.Move(q.Dx, q.Dy)
                : flip * Affine.Turn(main.Rotation);
        }
    }

    void StartFrames() => _frames ??= _ui.Every(TimeSpan.FromMilliseconds(FrameMs), () => Animate(Environment.TickCount64 / 1000.0));

    void StopFrames()
    {
        _frames?.Dispose();
        _frames = null;
        _clock = -1;
    }

    void PoseNow() { if (_clock >= 0) Animate(_clock, force: true); else Animate(0, force: true); }

    /// <summary>
    /// One frame of the stage at <paramref name="now"/> seconds: motion, the move playing or being edited,
    /// springy parts and blinking. Still while you drag.
    /// </summary>
    public void Animate(double now, bool force = false)
    {
        var dt = _clock >= 0 && now > _clock ? now - _clock : 0;
        if (!force || _clock < 0) _clock = now;
        StepFilters(now);
        var talking = IsTalking;
        if (talking && !_wasTalkingOnStage) _talkStart = now;
        if (!talking && _wasTalkingOnStage) _talkStop = now;
        _wasTalkingOnStage = talking;

        var (playing, seq, loop) = Tuber.MoveNow;
        if (seq != _moveSeqSeen) { _moveSeqSeen = seq; _moveStart = now; Raise(nameof(PlayText)); }
        PngMove? move = null;
        var t = 0.0;
        if (playing is not null)
        {
            move = playing;
            var len = PngAnimate.Length(playing);
            t = now - _moveStart;
            t = loop ? t % len : Math.Min(t, len);
            if (playing == EditingMove) { _time = t; Raise(nameof(PlayheadFraction)); Raise(nameof(TimeText)); }
        }
        else if (EditingMove is { } editing) { move = editing; t = _time; }

        var blinked = Blinking;
        if (_motionPreview && Tuber.Avatar.Blink.On && HasBlinkPictures)
        {
            if (_nextBlink <= 0 || _nextBlink > now + 60) _nextBlink = now + Tuber.Avatar.Blink.EverySeconds;
            else if (now >= _nextBlink && !Blinking)
            {
                _blinkUntil = now + Tuber.Avatar.Blink.ShutMs / 1000.0;
                _nextBlink = now + Tuber.Avatar.Blink.EverySeconds * (0.6 + Random.Shared.NextDouble() * 0.8);
            }
        }
        var blinkChanged = blinked != Blinking;

        if (_grab != Grab.None && !force) { if (blinkChanged) RefreshStage(); return; }
        var moving = move is not null || (_motionPreview && Tuber.Avatar.AllParts().Any(x => x.Part.Springy || PngPartMotion.Kinds(x.Part.Motion.Idle).Count > 0 || PngPartMotion.Kinds(x.Part.Motion.Talk).Count > 0));
        if (!moving && !_hadPoses && !blinkChanged && !force) return;
        var talk = new PngTalk(talking, now - _talkStart, now - _talkStop);
        _poses = PngAnimate.Poses(Tuber.Avatar, now, talk, move, t, _springs, dt, _motionPreview, _keyPart?.Id);
        _hadPoses = _poses.Count > 0;
        RefreshStage();
        if (!IsParts) { Raise(nameof(SimpleMotion)); if (blinkChanged) Raise(nameof(ShownFile)); }
    }

    /// <summary>A short tag for the parts list: what the part does.</summary>
    internal string MotionTag(PngPart p) =>
        p.Springy ? "Springy"
        : PngPartMotion.Kinds(p.Motion.Idle) is { Count: > 0 } idle ? string.Join(", ", idle.Select(Capital))
        : PngPartMotion.Kinds(p.Motion.Talk) is { Count: > 0 } talk ? string.Join(", ", talk.Select(Capital))
        : Tuber.Avatar.Moves.Any(m => m.LaneOf(p.Id) is { Keys.Count: > 0 }) ? "Move"
        : p.Variants.Any(v => v.When == PngTuberService.Blink) ? "Blinks"
        : "";

    static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}

/// <summary>One motion on the Motion panel, like Breathe.</summary>
public sealed class PngMotionChoice(PngTuberPage page, string kind, bool idle)
{
    public string Kind { get; } = kind;
    public string Name { get; } = char.ToUpperInvariant(kind[0]) + kind[1..];
    public string Group => idle ? "PngIdle" : "PngTalk";
    public bool IsChecked
    {
        get => page.HasMotion(idle, Kind);
        set => page.SetMotion(idle, Kind, value);
    }
}

/// <summary>One move on the Moves strip.</summary>
public sealed class PngMoveChip(PngTuberPage page, PngMove move, bool picked)
{
    public string Name => move.Name;
    public bool IsPicked { get; } = picked;
    public string Tip => move.Hotkey.Length > 0 ? $"{move.Name}, {move.Hotkey}" : move.Name;
    public RelayCommand Pick { get; } = new(() => page.PickMove(move));
}

/// <summary>One part's row on the timeline.</summary>
public sealed record PngLaneRow(string Name, IReadOnlyList<PngKeyDot> Keys, bool IsPicked);

/// <summary>A key on the timeline, at a fraction of the move's length.</summary>
public sealed class PngKeyDot(PngTuberPage page, string partId, PngKey key, double fraction, bool picked)
{
    public double Fraction { get; } = fraction;
    public bool IsPicked { get; } = picked;
    public string Tip => $"{key.T.ToString("0.##", CultureInfo.InvariantCulture)} s, {key.Ease}";
    public RelayCommand Pick { get; } = new(() => page.PickKey(partId, key));
}

/// <summary>A time mark on the timeline's ruler.</summary>
public sealed record PngTick(double Fraction, string Text);
