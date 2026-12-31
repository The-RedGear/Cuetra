using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>The look of a show and hide piece: its glyph and words.</summary>
public static class ShowPieceLooks
{
    public const string Color = "#B6A3FF";

    public static string Glyph(string kind, string from = "") => kind switch
    {
        "fade" => "\uE706",
        "grow" => "\uE740",
        "slide" => from switch { "top" => "\uE74B", "left" => "\uE72A", "right" => "\uE72B", _ => "\uE74A" },
        "spin" => "\uE7AD",
        "squish" => "\uE73F",
        "blur" => "\uE91B",
        "flip" => "\uE8AB",
        _ => Glyphs.Sliders,
    };

    public static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}

/// <summary>
/// The Avatar tab's Show and hide: pieces like Slide and Spin that play together when the avatar is shown or
/// hidden on stream, over one time with one feel. Hide plays them backwards, or its own pieces.
/// </summary>
public sealed partial class PngTuberPage
{
    public static readonly IReadOnlyList<string> ShowFeels = ["Even", "Smooth", "Snappy", "Bouncy"];

    PngShowAnimation _show = new();
    bool _showPickerOpen, _pickForHide;

    public ObservableCollection<PngShowPieceRow> ShowPieces { get; } = new();
    public ObservableCollection<PngShowPieceRow> HidePieces { get; } = new();
    public bool HasNoShowPieces => ShowPieces.Count == 0;
    public bool HasNoHidePieces => HidePieces.Count == 0;
    public string ShowCountText => ShowPieces.Count switch { 0 => "", 1 => "1", var n => $"{n}, all at once" };

    public RelayCommand AddShowPiece => _addShowPiece ??= new RelayCommand(() => { _pickForHide = false; Raise(nameof(ShowPickGroups)); ShowPickerOpen = !ShowPickerOpen; HidePickerOpen = false; });
    public RelayCommand AddHidePiece => _addHidePiece ??= new RelayCommand(() => { _pickForHide = true; Raise(nameof(ShowPickGroups)); HidePickerOpen = !HidePickerOpen; ShowPickerOpen = false; });
    RelayCommand? _addShowPiece, _addHidePiece;
    public bool ShowPickerOpen { get => _showPickerOpen; set { _showPickerOpen = value; Raise(); } }
    bool _hidePickerOpen;
    public bool HidePickerOpen { get => _hidePickerOpen; set { _hidePickerOpen = value; Raise(); } }

    /// <summary>Add piece: every kind, as often as you like. Two of a kind add up, like Slide left and Slide top for a corner.</summary>
    public IReadOnlyList<FilterPickGroup> ShowPickGroups
    {
        get
        {
            var hide = _pickForHide;
            return [new FilterPickGroup("Pieces", PngShowKind.All.Select(k => new FilterPick(k.Name, k.Blurb, ShowPieceLooks.Glyph(k.Id), ShowPieceLooks.Color,
                false, new RelayCommand(() => AddPiece(k, hide)))).ToList())];
        }
    }

    internal void AddPiece(PngShowKind kind, bool hide)
    {
        ShowPickerOpen = HidePickerOpen = false;
        var list = hide ? _show.HidePieces : _show.Pieces;
        if (list.Count >= PngShowAnimation.MostPieces) { Message = $"That is {PngShowAnimation.MostPieces} pieces, the most there can be."; return; }
        var piece = kind.New();
        list.Add(piece);
        (hide ? HidePieces : ShowPieces).Add(new PngShowPieceRow(this, piece, expanded: true, inHide: hide));
        SaveShow();
        RaiseShowLists();
    }

    internal void RemovePiece(PngShowPieceRow row)
    {
        if (_show.Pieces.Remove(row.Piece)) ShowPieces.Remove(row);
        else if (_show.HidePieces.Remove(row.Piece)) HidePieces.Remove(row);
        SaveShow();
        RaiseShowLists();
    }

    /// <summary>A slider or a way changed: save, and the browser sources pick it up.</summary>
    internal void SaveShow() => Avatars.SetShowAnimation(Tuber, _show);

    public double ShowTime
    {
        get => _show.Ms;
        set
        {
            var ms = (int)Math.Round(Math.Clamp(value, 0, 2000) / 50) * 50;
            if (ms == _show.Ms) return;
            _show.Ms = ms;
            SaveShow();
            Raise(); Raise(nameof(ShowTimeText));
        }
    }

    public string ShowTimeText => _show.Ms.ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>How long hiding takes, for every piece without a hide time of its own. Its own speed, apart from show's.</summary>
    public double HideTime
    {
        get => _show.HideTime;
        set
        {
            var ms = (int)Math.Round(Math.Clamp(value, 0, 2000) / 50) * 50;
            if (ms == _show.HideTime) return;
            _show.HideMs = ms;
            SaveShow();
            Raise(); Raise(nameof(HideTimeText));
        }
    }

    public string HideTimeText => _show.HideTime.ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>The longest a piece's own time or wait can be on its slider.</summary>
    public const double PieceTimeMost = 2000;

    public string ShowFeel
    {
        get => ShowPieceLooks.Capital(_show.Feel);
        set
        {
            if (value is null || value.Equals(_show.Feel, StringComparison.OrdinalIgnoreCase)) return;
            _show.Feel = value.ToLowerInvariant();
            SaveShow();
            Raise();
        }
    }

    public bool HideBackwards
    {
        get => _show.HideBackwards;
        set
        {
            if (value == _show.HideBackwards) return;
            _show.HideBackwards = value;
            SaveShow();
            Raise(); Raise(nameof(HasOwnHide));
            foreach (var row in ShowPieces) row.RaiseWhen();
        }
    }

    public bool HasOwnHide => !_show.HideBackwards;

    /// <summary>Plays hide, then show, on the stage, as it is set here.</summary>
    public RelayCommand TryShow => _tryShow ??= new RelayCommand(() =>
    {
        _tryStart = -1;
        _tryFrames ??= _ui.Every(TimeSpan.FromMilliseconds(16), () => ShowTryFrame(StageSeconds()));
        IsTryingShow = true;
    });
    RelayCommand? _tryShow;
    IDisposable? _tryFrames;
    double _tryStart = -1;
    PngShowPose? _tryPose = PngShowPose.Shown;

    /// <summary>How long the stage stays empty between Try it's hide and show.</summary>
    internal const double TryGapMs = 500;

    public bool IsTryingShow { get => _tryingShow; private set { if (_tryingShow == value) return; _tryingShow = value; Raise(); } }
    bool _tryingShow;

    /// <summary>One frame of Try it at <paramref name="now"/> seconds: hiding, a short gap, then showing, read live from the settings here.</summary>
    internal void ShowTryFrame(double now)
    {
        if (_tryStart < 0) _tryStart = now;
        var ms = (now - _tryStart) * 1000;
        var hideFor = _show.TotalMs(false);
        var showFor = _show.TotalMs(true);
        if (ms < hideFor) _tryPose = PngShowPose.At(_show, false, ms);
        else if (ms < hideFor + TryGapMs) _tryPose = null;
        else if (ms < hideFor + TryGapMs + showFor) _tryPose = PngShowPose.At(_show, true, ms - hideFor - TryGapMs);
        else { StopTryShow(); return; }
        RaiseTry();
    }

    void StopTryShow()
    {
        _tryFrames?.Dispose();
        _tryFrames = null;
        _tryPose = PngShowPose.Shown;
        IsTryingShow = false;
        RaiseTry();
    }

    void RaiseTry() { Raise(nameof(ShowTryPlace)); Raise(nameof(ShowTryOpacity)); Raise(nameof(ShowTryBlur)); }

    /// <summary>Try it's place for everything on the stage, around its middle. Flips squash flat, the way a card turns.</summary>
    public Affine ShowTryPlace
    {
        get
        {
            if (_tryPose is not { } p || p == PngShowPose.Shown) return Affine.Identity;
            double w = CanvasWidth, h = CanvasHeight;
            var flipX = Math.Cos(p.FlipY * Math.PI / 180);
            var flipY = Math.Cos(p.FlipX * Math.PI / 180);
            return Affine.Move(-w / 2, -h / 2) * Affine.Size(p.SizeX * flipX, p.SizeY * flipY) * Affine.Turn(p.Turn) * Affine.Move(w / 2 + p.MoveX * w, h / 2 + p.MoveY * h);
        }
    }

    public double ShowTryOpacity => _tryPose?.Opacity ?? 0;
    public double ShowTryBlur => _tryPose?.Blur ?? 0;

    /// <summary>Loads the avatar's animation into the lists: a new avatar, or a step changed it.</summary>
    void LoadShow()
    {
        var now = Avatars.ShowAnimationOf(Tuber);
        if (now.Text() == _show.Text() && now.HideBackwards == _show.HideBackwards
            && string.Join(",", now.HidePieces.Select(PngShowAnimation.Text)) == string.Join(",", _show.HidePieces.Select(PngShowAnimation.Text))
            && ShowPieces.Count == _show.Pieces.Count) return;
        _show = now;
        ShowPieces.Clear();
        foreach (var p in _show.Pieces) ShowPieces.Add(new PngShowPieceRow(this, p, expanded: false, inHide: false));
        HidePieces.Clear();
        foreach (var p in _show.HidePieces) HidePieces.Add(new PngShowPieceRow(this, p, expanded: false, inHide: true));
        RaiseShowLists();
        Raise(nameof(ShowTime)); Raise(nameof(ShowTimeText)); Raise(nameof(HideTime)); Raise(nameof(HideTimeText)); Raise(nameof(ShowFeel)); Raise(nameof(HideBackwards)); Raise(nameof(HasOwnHide));
    }

    void RaiseShowLists()
    {
        Raise(nameof(HasNoShowPieces)); Raise(nameof(HasNoHidePieces)); Raise(nameof(ShowCountText)); Raise(nameof(ShowPickGroups));
    }
}

/// <summary>One show and hide piece: a tile and summary that open to its way and amount.</summary>
public sealed class PngShowPieceRow : ObservableObject
{
    readonly PngTuberPage _page;
    readonly PngShowKind _kind;
    bool _expanded;

    readonly bool _inHide;

    public PngShowPieceRow(PngTuberPage page, PngShowPiece piece, bool expanded, bool inHide = false)
    {
        _page = page;
        _inHide = inHide;
        Piece = piece;
        _kind = PngShowKind.Find(piece.Kind)!;
        _expanded = expanded;
        Toggle = new RelayCommand(() => Expanded = !Expanded);
        Remove = new RelayCommand(() => _page.RemovePiece(this));
    }

    internal PngShowPiece Piece { get; }
    public string Name => _kind.Name;
    public string Glyph => ShowPieceLooks.Glyph(Piece.Kind, Piece.From);
    public string Color => ShowPieceLooks.Color;
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) Raise(nameof(Chevron)); } }
    public string Chevron => _expanded ? "\uE70D" : "\uE76C";
    public RelayCommand Toggle { get; }
    public RelayCommand Remove { get; }

    public bool HasFrom => _kind.Froms.Length > 0;
    public IReadOnlyList<string> Froms => _kind.Froms.Select(ShowPieceLooks.Capital).ToList();
    public string? From
    {
        get => HasFrom ? ShowPieceLooks.Capital(Piece.From) : null;
        set
        {
            if (value is null || value.Equals(Piece.From, StringComparison.OrdinalIgnoreCase)) return;
            Piece.From = value.ToLowerInvariant();
            _page.SaveShow();
            Raise(); Raise(nameof(Glyph)); Raise(nameof(Summary));
        }
    }

    public string AmountName => _kind.AmountName;
    public double Min => _kind.Min;
    public double Max => _kind.Max;
    public double Step => _kind.Step;
    public double Amount
    {
        get => Piece.Amount;
        set
        {
            var a = Math.Clamp(Math.Round(value / _kind.Step) * _kind.Step, _kind.Min, _kind.Max);
            if (a == Piece.Amount) return;
            Piece.Amount = a;
            _page.SaveShow();
            Raise(); Raise(nameof(AmountText)); Raise(nameof(Summary));
        }
    }
    public string AmountText => _kind.AmountText(Piece.Amount);

    /// <summary>Like "Below · 100%", "Start 0% · Show only" or "Below · 100% · 600 ms".</summary>
    public string Summary
    {
        get
        {
            var s = HasFrom ? $"{ShowPieceLooks.Capital(Piece.From)} · {AmountText}" : $"{_kind.AmountName} {AmountText}";
            if (!_inHide && Piece.When == PngShowAnimation.ShowOnly) s += " · Show only";
            if (!_inHide && Piece.When == PngShowAnimation.HideOnly) s += " · Hide only";
            if (Piece.Ms > 0 || Piece.HideMs > 0) s += " · Own speed";
            if (Piece.Delay > 0) s += $" · Waits {Piece.Delay} ms";
            return s;
        }
    }

    // When it plays, its own speeds and its wait

    public static readonly IReadOnlyList<string> WhenChoices = ["Show and hide", "Show only", "Hide only"];

    /// <summary>Only pieces of the shared list choose: a hide of its own plays all of its pieces.</summary>
    public bool CanChooseWhen => !_inHide;
    public string When
    {
        get => Piece.When switch { PngShowAnimation.ShowOnly => WhenChoices[1], PngShowAnimation.HideOnly => WhenChoices[2], _ => WhenChoices[0] };
        set
        {
            var w = value == WhenChoices[1] ? PngShowAnimation.ShowOnly : value == WhenChoices[2] ? PngShowAnimation.HideOnly : PngShowAnimation.Both;
            if (w == Piece.When) return;
            Piece.When = w;
            _page.SaveShow();
            Raise(); Raise(nameof(Summary)); RaiseWhen();
        }
    }

    /// <summary>The show speed slider: for pieces that play on show, and every piece of a hide of its own (its one time).</summary>
    public bool HasShowSpeed => _inHide || Piece.When != PngShowAnimation.HideOnly;
    /// <summary>The hide speed slider: for pieces that play on hide while hide plays the show backwards.</summary>
    public bool HasHideSpeed => !_inHide && Piece.When != PngShowAnimation.ShowOnly && _page.HideBackwards;
    public string ShowSpeedName => _inHide ? "Time" : "Show time";

    internal void RaiseWhen() { Raise(nameof(HasShowSpeed)); Raise(nameof(HasHideSpeed)); }

    static int Snap(double v) => (int)Math.Round(Math.Clamp(v, 0, PngTuberPage.PieceTimeMost) / 50) * 50;
    static string TimeText(int ms) => ms == 0 ? "Same as all" : ms.ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>Its own show time; 0 follows Show time above.</summary>
    public double ShowMs
    {
        get => Piece.Ms;
        set { var ms = Snap(value); if (ms == Piece.Ms) return; Piece.Ms = ms; _page.SaveShow(); Raise(); Raise(nameof(ShowMsText)); Raise(nameof(Summary)); }
    }
    public string ShowMsText => TimeText(Piece.Ms);

    /// <summary>Its own hide time; 0 follows Hide time above.</summary>
    public double HideMs
    {
        get => Piece.HideMs;
        set { var ms = Snap(value); if (ms == Piece.HideMs) return; Piece.HideMs = ms; _page.SaveShow(); Raise(); Raise(nameof(HideMsText)); Raise(nameof(Summary)); }
    }
    public string HideMsText => TimeText(Piece.HideMs);

    /// <summary>How long it waits before it starts, on show and on hide.</summary>
    public double Delay
    {
        get => Piece.Delay;
        set { var ms = Snap(value); if (ms == Piece.Delay) return; Piece.Delay = ms; _page.SaveShow(); Raise(); Raise(nameof(DelayText)); Raise(nameof(Summary)); }
    }
    public string DelayText => Piece.Delay == 0 ? "No wait" : Piece.Delay.ToString(CultureInfo.InvariantCulture) + " ms";
}
