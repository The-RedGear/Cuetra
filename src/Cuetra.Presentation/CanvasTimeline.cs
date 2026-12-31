using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// The timeline under the stage: moves (animations), a playhead to scrub and play, and keys for each
/// layer's place, size, turn and opacity. While a move is open the stage shows it at the playhead, and
/// changing a property that has keys sets a key there; a property with no keys changes the layer itself.
/// </summary>
public sealed partial class CanvasesPage
{
    public const double FrameSeconds = 1.0 / 30;
    /// <summary>Screen pixels: how near the mouse must be to a key, or the playhead, to grab it or land on it.</summary>
    const double KeyReach = 6;

    string? _moveId;
    double _time;
    IDisposable? _player;
    double _playFrom, _clockFrom;
    double _timelineWidth = 600;
    bool _timelineOpen = true;
    (string Layer, string Prop, double T)? _pickedKey;
    CanvasKey? _dragKey;
    CanvasLane? _dragLane;
    bool _scrubbing;
    CanvasFile? _keyBefore;

    static readonly Stopwatch Watch = Stopwatch.StartNew();
    /// <summary>Seconds on a clock that only goes forward. Tests replace it.</summary>
    internal Func<double> Clock { get; set; } = () => Watch.Elapsed.TotalSeconds;

    // ------------------------------------------------------------------ moves

    public CanvasMove? OpenMove => _moveId is null ? null : _canvas?.Moves.FirstOrDefault(m => m.Id == _moveId);
    public bool HasMove => OpenMove is not null;
    public bool HasNoMoves => (_canvas?.Moves.Count ?? 0) == 0;
    public IReadOnlyList<string> MoveNames => _canvas?.Moves.Select(m => m.Name).ToList() ?? [];

    public int MoveIndex
    {
        get => _canvas?.Moves.FindIndex(m => m.Id == _moveId) ?? -1;
        set { if (_canvas is not null && value >= 0 && value < _canvas.Moves.Count) OpenMoveById(_canvas.Moves[value].Id); }
    }

    void OpenMoveById(string? id)
    {
        if (id == _moveId) return;
        StopPlaying();
        _moveId = id;
        _pickedKey = null;
        _time = Math.Min(_time, OpenMove?.Length ?? 0);
        RefreshTimeline();
        RaiseInspector();
        DrawSelection();
    }

    public bool TimelineOpen { get => _timelineOpen; set => Set(ref _timelineOpen, value); }

    public RelayCommand NewMove => new(() => AddMove());

    /// <summary>Adds a move named "Move N", 3 seconds long, and opens it at its start.</summary>
    internal CanvasMove? AddMove()
    {
        if (_canvas is null) return null;
        if (_canvas.Moves.Count >= CanvasAnimate.MostMoves) { Message = $"A canvas holds up to {CanvasAnimate.MostMoves} moves."; return null; }
        var names = _canvas.Moves.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 1;
        while (names.Contains($"Move {n}")) n++;
        var move = new CanvasMove { Name = $"Move {n}" };
        Edit(c => c.Moves.Add(move));
        _time = 0;
        _moveId = null;
        OpenMoveById(move.Id);
        TimelineOpen = true;
        return move;
    }

    public RelayCommand DeleteMove => new(() =>
    {
        if (_canvas is null || OpenMove is not { } m) return;
        var at = _canvas.Moves.IndexOf(m);
        StopPlaying();
        Edit(c => c.Moves.RemoveAll(x => x.Id == m.Id));
        _moveId = _canvas.Moves.Count == 0 ? null : _canvas.Moves[Math.Clamp(at - 1, 0, _canvas.Moves.Count - 1)].Id;
        _pickedKey = null;
        RefreshTimeline();
        RaiseInspector();
        DrawSelection();
        Message = $"Deleted the move {m.Name}. Ctrl+Z brings it back.";
    });

    void EditMove(Action<CanvasMove> change, string? merge = null)
    {
        if (OpenMove is not { } m) return;
        var id = m.Id;
        Edit(c => { if (c.Moves.FirstOrDefault(x => x.Id == id) is { } x) change(x); }, merge is null ? null : "move:" + id + ":" + merge);
    }

    public string MoveName
    {
        get => OpenMove?.Name ?? "";
        set { if (!string.IsNullOrWhiteSpace(value)) EditMove(m => m.Name = value.Trim(), "name"); }
    }

    /// <summary>Seconds. Keys past a shorter end stay, and come back when it is longer again.</summary>
    public double MoveLength
    {
        get => OpenMove?.Length ?? 0;
        set
        {
            if (!double.IsFinite(value)) return;
            EditMove(m => m.Length = Math.Round(Math.Clamp(value, CanvasAnimate.ShortestMove, CanvasAnimate.LongestMove), 2), "length");
            if (_time > MoveLength) SetTime(MoveLength);
        }
    }

    public bool MoveLoop { get => OpenMove?.Loop == true; set => EditMove(m => m.Loop = value); }

    // ------------------------------------------------------------------ the playhead

    public double Time { get => _time; set => SetTime(value); }

    public string TimeText => FormatTime(_time) + (OpenMove is { } m ? " / " + FormatTime(m.Length) : "");

    static string FormatTime(double s) => s.ToString("0.00", CultureInfo.CurrentCulture) + " s";

    /// <summary>Set by the view: how wide the keys area is, in screen pixels.</summary>
    public double TimelineWidth
    {
        get => _timelineWidth;
        set { if (value > 20 && Math.Abs(value - _timelineWidth) > 0.5) { _timelineWidth = value; RefreshTimeline(); } }
    }

    double PxPerSecond => _timelineWidth / Math.Max(CanvasAnimate.ShortestMove, OpenMove?.Length ?? 3);
    public double PlayheadLeft => _time * PxPerSecond;

    /// <summary>What the stage page shows: the open move at the playhead, as cuetraCanvas.seek takes it.</summary>
    public string StageSeek => JsonSerializer.Serialize(new { m = OpenMove?.Id, t = Math.Round(_time, 4) });

    internal void SetTime(double t, bool playing = false)
    {
        if (!playing) StopPlaying();
        var length = OpenMove?.Length ?? 0;
        t = Math.Clamp(double.IsFinite(t) ? t : 0, 0, length);
        if (Math.Abs(t - _time) < 1e-9 && !playing) return;
        _time = t;
        Raise(nameof(Time)); Raise(nameof(TimeText)); Raise(nameof(PlayheadLeft)); Raise(nameof(StageSeek));
        foreach (var track in Tracks) track.Refresh();
        RaisePose();
        DrawSelection();
    }

    public bool Playing => _player is not null;

    public RelayCommand PlayPause => new(() => { if (Playing) StopPlaying(); else Play(); });
    public RelayCommand ToStart => new(() => SetTime(0));

    void Play()
    {
        if (OpenMove is not { } m) { Message = "Make a move first: New move, then set keys."; return; }
        if (!m.Loop && _time >= m.Length - 1e-6) SetTime(0);
        _playFrom = _time;
        _clockFrom = Clock();
        _player = _ui.Every(TimeSpan.FromMilliseconds(16), Tick);
        Raise(nameof(Playing));
    }

    /// <summary>One frame while playing: the playhead follows the clock, wraps when the move loops, stops at its end when not.</summary>
    internal void Tick()
    {
        if (_player is null || OpenMove is not { } m) { StopPlaying(); return; }
        var t = _playFrom + (Clock() - _clockFrom);
        if (m.Loop) t = CanvasAnimate.Local(m, t);
        else if (t >= m.Length) { SetTime(m.Length, playing: true); StopPlaying(); return; }
        SetTime(t, playing: true);
    }

    void StopPlaying()
    {
        if (_player is null) return;
        _player.Dispose();
        _player = null;
        Raise(nameof(Playing));
    }

    // ------------------------------------------------------------------ what the stage and inspector show

    /// <summary>A layer as the open move shows it at the playhead; the layer itself when no move is open.</summary>
    internal CanvasLayer ShownOf(CanvasLayer l) => CanvasAnimate.At(l, OpenMove, _time);

    CanvasLayer? Shown => Selected is { } l ? ShownOf(l) : null;

    void RaisePose()
    {
        foreach (var n in new[] { nameof(LayerX), nameof(LayerY), nameof(LayerW), nameof(LayerH), nameof(LayerRotation), nameof(LayerOpacity), nameof(LayerDraw), nameof(SelectionTag) })
            Raise(n);
        RaiseKeyStates();
    }

    void RaiseKeyStates()
    {
        foreach (var n in new[] { nameof(KeyX), nameof(KeyY), nameof(KeyW), nameof(KeyH), nameof(KeyRotation), nameof(KeyOpacity), nameof(KeyDraw) }) Raise(n);
    }

    /// <summary>
    /// Changes the picked layer as it shows now. Each property that changed goes to the open move as a key
    /// at the playhead when it has keys there, and to the layer itself when it does not.
    /// </summary>
    internal void EditPose(Action<CanvasLayer> change, string? merge = null)
    {
        if (Selected is null) return;
        var id = Selected.Id;
        Edit(c =>
        {
            if (c.Layers.FirstOrDefault(l => l.Id == id) is not { } l) return;
            var pose = ShownOf(l);
            change(pose);
            PutPose(l, pose);
        }, merge is null ? null : id + ":" + merge);
    }

    /// <summary>Writes what differs between a pose and how the layer shows now: keyed properties as keys at the playhead.</summary>
    void PutPose(CanvasLayer layer, CanvasLayer pose)
    {
        var now = ShownOf(layer);
        if (layer.Kind == CanvasKinds.Group && _canvas is not null)
        {
            // A folder's own place is the box around its layers: moving, sizing or turning it carries them.
            // Properties keyed in the open move are keys on the folder, which moves them all on stream.
            var to = now.Copy();
            foreach (var prop in new[] { CanvasProps.X, CanvasProps.Y, CanvasProps.W, CanvasProps.H, CanvasProps.Rotation })
            {
                var v = CanvasProps.Get(pose, prop);
                if (Math.Abs(v - CanvasProps.Get(now, prop)) < 1e-6) continue;
                if (OpenMove?.LaneOf(layer.Id, prop) is { } lane) SetKey(lane, _time, v);
                else CanvasProps.Set(to, prop, v);
            }
            CanvasGroups.Carry(_canvas.Layers.Where(l => l.Group == layer.Id), now, to);
            if (Math.Abs(pose.Opacity - now.Opacity) > 1e-6)
            {
                if (OpenMove?.LaneOf(layer.Id, CanvasProps.Opacity) is { } lane) SetKey(lane, _time, pose.Opacity);
                else layer.Opacity = pose.Opacity;
            }
            return;
        }
        foreach (var prop in CanvasProps.All)
        {
            var v = CanvasProps.Get(pose, prop);
            if (Math.Abs(v - CanvasProps.Get(now, prop)) < 1e-6) continue;
            if (OpenMove?.LaneOf(layer.Id, prop) is { } lane) SetKey(lane, _time, v);
            else CanvasProps.Set(layer, prop, prop == CanvasProps.Rotation ? Turned(v) : v);
        }
    }

    /// <summary>A turn between -180 and 180, for the layer itself. Keys keep any turn, so a move can spin.</summary>
    static double Turned(double v) => ((v + 180) % 360 + 360) % 360 - 180;

    static void SetKey(CanvasLane lane, double t, double v)
    {
        t = Math.Round(t, 3);
        v = CanvasProps.Clean(lane.Prop, v);
        if (lane.Keys.FirstOrDefault(k => Math.Abs(k.T - t) < 0.0005) is { } key) { key.V = v; return; }
        var at = lane.Keys.FindIndex(k => k.T > t);
        var add = new CanvasKey { T = t, V = v };
        if (at < 0) lane.Keys.Add(add); else lane.Keys.Insert(at, add);
    }

    // ------------------------------------------------------------------ keys

    public CanvasPropKey KeyX => new(this, CanvasProps.X);
    public CanvasPropKey KeyY => new(this, CanvasProps.Y);
    public CanvasPropKey KeyW => new(this, CanvasProps.W);
    public CanvasPropKey KeyH => new(this, CanvasProps.H);
    public CanvasPropKey KeyRotation => new(this, CanvasProps.Rotation);
    public CanvasPropKey KeyOpacity => new(this, CanvasProps.Opacity);
    public CanvasPropKey KeyDraw => new(this, CanvasProps.Draw);

    internal bool HasLane(string layer, string prop) => OpenMove?.LaneOf(layer, prop) is { Keys.Count: > 0 };
    internal bool HasKeyAt(string layer, string prop, double t) => OpenMove?.LaneOf(layer, prop) is { } lane && lane.Keys.Any(k => Math.Abs(k.T - t) < 0.0005);

    /// <summary>
    /// The diamond: sets a key for one property at the playhead, or takes away the key that is there. With no
    /// move yet, it makes one first.
    /// </summary>
    internal void ToggleKey(string layerId, string prop)
    {
        if (_canvas is null || LayerOf(layerId) is null) return;
        if (OpenMove is null && AddMove() is null) return;
        var moveId = _moveId!;
        var t = Math.Round(_time, 3);
        var removing = HasKeyAt(layerId, prop, t);
        Edit(c =>
        {
            if (c.Moves.FirstOrDefault(m => m.Id == moveId) is not { } m || c.Layers.FirstOrDefault(l => l.Id == layerId) is not { } l) return;
            var lane = m.LaneOf(layerId, prop);
            if (removing && lane is not null)
            {
                lane.Keys.RemoveAll(k => Math.Abs(k.T - t) < 0.0005);
                if (lane.Keys.Count == 0) m.Lanes.Remove(lane);
                return;
            }
            var value = CanvasProps.Get(CanvasAnimate.At(l, m, t), prop);
            if (lane is null) m.Lanes.Add(lane = new CanvasLane { Layer = layerId, Prop = prop });
            SetKey(lane, t, value);
        });
        _pickedKey = removing ? null : (layerId, prop, t);
        RefreshTimeline();
    }

    /// <summary>The key picked on the timeline, for its ease and to delete it.</summary>
    CanvasKey? PickedKey => _pickedKey is { } p && OpenMove?.LaneOf(p.Layer, p.Prop) is { } lane
        ? lane.Keys.FirstOrDefault(k => Math.Abs(k.T - p.T) < 0.0005) : null;

    public bool HasPickedKey => PickedKey is not null;

    public string PickedKeyText => _pickedKey is { } p && PickedKey is { } k && LayerOf(p.Layer) is { } l
        ? $"{l.Name}, {CanvasProps.Title(p.Prop)} at {FormatTime(k.T)}" : "";

    public IReadOnlyList<string> EaseTitles { get; } = Eases.All.Select(Eases.Title).ToList();

    /// <summary>How the move gets into the picked key from the key before it.</summary>
    public int KeyEaseIndex
    {
        get => PickedKey is { } k ? Math.Max(0, Eases.All.ToList().IndexOf(k.Ease)) : 0;
        set
        {
            if (value < 0 || value >= Eases.All.Count || _pickedKey is not { } p || _moveId is not { } moveId) return;
            Edit(c =>
            {
                if (c.Moves.FirstOrDefault(m => m.Id == moveId)?.LaneOf(p.Layer, p.Prop)?.Keys.FirstOrDefault(k => Math.Abs(k.T - p.T) < 0.0005) is { } k)
                    k.Ease = Eases.All[value];
            });
            RefreshTimeline();
        }
    }

    public RelayCommand DeleteKey => new(() => DeletePickedKey());

    void DeletePickedKey()
    {
        if (_pickedKey is not { } p || _moveId is not { } moveId) return;
        Edit(c =>
        {
            if (c.Moves.FirstOrDefault(m => m.Id == moveId) is not { } m || m.LaneOf(p.Layer, p.Prop) is not { } lane) return;
            lane.Keys.RemoveAll(k => Math.Abs(k.T - p.T) < 0.0005);
            if (lane.Keys.Count == 0) m.Lanes.Remove(lane);
        });
        _pickedKey = null;
        RefreshTimeline();
        Message = "Deleted the key. Ctrl+Z brings it back.";
    }

    internal IReadOnlyList<CanvasKeyMark> KeyMarks(string layer, string prop)
    {
        if (OpenMove is not { } m || m.LaneOf(layer, prop) is not { } lane) return [];
        return lane.Keys.Select(k => new CanvasKeyMark(k.T, Math.Min(k.T, m.Length) * PxPerSecond,
            _pickedKey is { } p && p.Layer == layer && p.Prop == prop && Math.Abs(p.T - k.T) < 0.0005, k.T > m.Length + 1e-6, k.Ease)).ToList();
    }

    /// <summary>Jumps to the picked layer's key before or after the playhead.</summary>
    void JumpToKey(int direction)
    {
        if (OpenMove is not { } m || Selected is not { } l) return;
        var times = m.Lanes.Where(x => x.Layer == l.Id).SelectMany(x => x.Keys).Select(k => k.T).Distinct().OrderBy(t => t).ToList();
        double? to = direction > 0 ? times.FirstOrDefault(t => t > _time + 1e-4, double.NaN) : times.LastOrDefault(t => t < _time - 1e-4, double.NaN);
        if (to is { } t && double.IsFinite(t)) SetTime(t);
    }

    // ------------------------------------------------------------------ the timeline's rows and ruler

    public ObservableCollection<CanvasTrack> Tracks { get; } = new();
    public ObservableCollection<CanvasTick> Ticks { get; } = new();

    void RefreshTimeline()
    {
        if (Tracks is null) return;   // while the page is being made
        Tracks.Clear();
        Ticks.Clear();
        if (OpenMove is { } move && _canvas is not null)
        {
            foreach (var l in _canvas.Layers.AsEnumerable().Reverse())
            {
                var picked = l.Id == _selectedId;
                var props = picked ? CanvasProps.For(l.Kind) : CanvasProps.For(l.Kind).Where(p => move.LaneOf(l.Id, p) is { Keys.Count: > 0 }).ToList();
                var first = true;
                foreach (var prop in props)
                {
                    Tracks.Add(new CanvasTrack(this, l.Id, first ? l.Name : "", prop, picked));
                    first = false;
                }
            }
            var step = TickStep(move.Length, _timelineWidth);
            for (var t = 0.0; t <= move.Length + 1e-6; t += step)
                // A mark too near the right end keeps its line but not its label, which would not fit.
                Ticks.Add(new CanvasTick(t * PxPerSecond, t * PxPerSecond > _timelineWidth - 36 ? "" : t.ToString(step < 1 ? "0.0#" : "0", CultureInfo.CurrentCulture) + " s"));
        }
        foreach (var n in new[]
        {
            nameof(OpenMove), nameof(HasMove), nameof(HasNoMoves), nameof(MoveNames), nameof(MoveIndex), nameof(MoveName), nameof(MoveLength), nameof(MoveLoop), nameof(MoveOnOpen),
            nameof(Time), nameof(TimeText), nameof(PlayheadLeft), nameof(StageSeek), nameof(HasPickedKey), nameof(PickedKeyText), nameof(KeyEaseIndex), nameof(Playing),
        })
            Raise(n);
        RaiseKeyStates();
    }

    /// <summary>Seconds between ruler marks, so they sit about 80 pixels apart.</summary>
    static double TickStep(double length, double width)
    {
        var want = length * 80 / Math.Max(80, width);
        foreach (var s in new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120 }) if (s >= want) return s;
        return 300;
    }

    /// <summary>
    /// The mouse went down on the timeline: on a key, it picks the key to drag along the row; anywhere else on
    /// a row or the ruler, the playhead goes there and follows the drag. A row picks its layer too.
    /// </summary>
    public void TimelinePress(CanvasTrack? track, double x)
    {
        if (OpenMove is not { } m) return;
        StopPlaying();
        _scrubbing = false;
        _dragKey = null;
        if (track is not null)
        {
            if (track.LayerId != _selectedId) Select(track.LayerId);
            if (m.LaneOf(track.LayerId, track.Prop) is { } lane
                && lane.Keys.Where(k => Math.Abs(k.T * PxPerSecond - x) <= KeyReach).OrderBy(k => Math.Abs(k.T * PxPerSecond - x)).FirstOrDefault() is { } key)
            {
                _pickedKey = (track.LayerId, track.Prop, key.T);
                _dragKey = key;
                _dragLane = lane;
                _keyBefore = _canvas!.Copy();
                RefreshTimeline();
                SetTime(key.T);
                return;
            }
            _pickedKey = null;
            RefreshTimeline();
        }
        _scrubbing = true;
        SetTime(x / PxPerSecond);
    }

    /// <summary>The mouse moved with the button down: the key slides along its row (landing on the playhead nearby), or the playhead follows.</summary>
    public void TimelineDrag(double x)
    {
        if (OpenMove is not { } m) return;
        if (_dragKey is { } key && _dragLane is { } lane)
        {
            var t = Math.Clamp(x / PxPerSecond, 0, m.Length);
            if (Math.Abs(t * PxPerSecond - PlayheadLeft) <= KeyReach) t = _time;
            else t = Math.Round(t / FrameSeconds) * FrameSeconds;
            key.T = Math.Round(t, 3);
            lane.Keys.Sort((a, b) => a.T.CompareTo(b.T));
            _pickedKey = (lane.Layer, lane.Prop, key.T);
            foreach (var row in Tracks) row.Refresh();
            Raise(nameof(PickedKeyText));
            RefreshStage();
            return;
        }
        if (_scrubbing) SetTime(x / PxPerSecond);
    }

    /// <summary>The mouse came up: a moved key is one step to undo, and lands on top of any key it was dropped on.</summary>
    public void TimelineRelease()
    {
        _scrubbing = false;
        if (_dragKey is not { } key || _dragLane is not { } lane || _keyBefore is null) { _dragKey = null; return; }
        lane.Keys.RemoveAll(k => !ReferenceEquals(k, key) && Math.Abs(k.T - key.T) < 0.0005);
        var before = _keyBefore;
        _dragKey = null;
        _dragLane = null;
        _keyBefore = null;
        if (JsonSerializer.Serialize(before.Moves) == JsonSerializer.Serialize(_canvas!.Moves)) return;
        Remember(before, null);
        Save();
        AfterChange();
    }
}

/// <summary>One row of the timeline: one property of one layer, with its keys along it.</summary>
public sealed class CanvasTrack : ObservableObject
{
    readonly CanvasesPage _page;

    internal CanvasTrack(CanvasesPage page, string layerId, string layerName, string prop, bool isPickedLayer)
    {
        _page = page;
        LayerId = layerId;
        LayerName = layerName;
        Prop = prop;
        IsPickedLayer = isPickedLayer;
        Toggle = new RelayCommand(() => _page.ToggleKey(LayerId, Prop));
        Refresh();
    }

    public string LayerId { get; }
    /// <summary>On the layer's first row only.</summary>
    public string LayerName { get; }
    public bool HasLayerName => LayerName.Length > 0;
    public string Prop { get; }
    public string Title => CanvasProps.Title(Prop);
    public bool IsPickedLayer { get; }
    public RelayCommand Toggle { get; }

    public bool IsKeyed => _page.HasLane(LayerId, Prop);
    public bool IsHere => _page.HasKeyAt(LayerId, Prop, Math.Round(_page.Time, 3));
    public string ToolTip => IsHere ? "Take away the key here" : "Set a key here";
    public IReadOnlyList<CanvasKeyMark> Keys { get; private set; } = [];

    internal void Refresh()
    {
        Keys = _page.KeyMarks(LayerId, Prop);
        Raise(nameof(Keys)); Raise(nameof(IsKeyed)); Raise(nameof(IsHere)); Raise(nameof(ToolTip));
    }
}

/// <summary>A key drawn on a timeline row.</summary>
public sealed record CanvasKeyMark(double T, double Left, bool IsPicked, bool IsPastEnd, string Ease)
{
    public string ToolTip => $"{T.ToString("0.00", CultureInfo.CurrentCulture)} s, {Eases.Title(Ease)} in";
}

/// <summary>A mark on the timeline's ruler.</summary>
public sealed record CanvasTick(double Left, string Label);

/// <summary>The diamond next to a property in the inspector: keyed in the open move, and a key at the playhead.</summary>
public sealed class CanvasPropKey(CanvasesPage page, string prop)
{
    public bool IsKeyed => page.Selected is { } l && page.HasLane(l.Id, prop);
    public bool IsHere => page.Selected is { } l && page.HasKeyAt(l.Id, prop, Math.Round(page.Time, 3));
    public string ToolTip => IsHere ? $"Take away the {CanvasProps.Title(prop).ToLowerInvariant()} key here"
        : $"Set a {CanvasProps.Title(prop).ToLowerInvariant()} key here, so it moves on the timeline";
    public RelayCommand Toggle => new(() => { if (page.Selected is { } l) page.ToggleKey(l.Id, prop); });
}
