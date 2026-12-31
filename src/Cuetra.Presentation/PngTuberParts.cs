using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>
/// The PNG Tuber page in Parts: the parts list (top draws on top), the picked part's settings, its
/// pictures, and the stage where parts are picked, moved, sized and turned. Also the canvas size,
/// which both Simple and Parts use.
/// </summary>
public sealed partial class PngTuberPage
{
    public const string Nothing = "Nothing", Custom = "Custom";
    /// <summary>What a drag on the stage is doing.</summary>
    enum Grab { None, Move, Size, Turn, Pivot }

    PngPart? _picked;
    readonly HashSet<string> _stageHidden = new(StringComparer.OrdinalIgnoreCase);
    Grab _grab;
    (double X, double Y) _from, _press;
    (double X, double Y)? _pressPivot;
    double _startScale, _startTurn, _startDistance, _startAngle;
    double _zoom = 1;
    bool _customCanvas;

    void InitParts()
    {
        UseSimple = new RelayCommand(() => SwitchMode(false));
        UseParts = new RelayCommand(() => SwitchMode(true));
        AddParts = new RelayCommand(() =>
        {
            var files = _ui.PickOpenFiles("Pick pictures for new parts, one part each", PictureFilter);
            AddPartsFrom(files);
        });
        AddGroup = new RelayCommand(() =>
        {
            if (Tuber.AddPart(group: true, into: GroupToAddInto()) is { } g) { _picked = g; Message = $"Added {g.Name}. Drag parts onto it, or pick it in Moves with."; }
            else Message = $"That is {PngTuberService.MostParts} parts, the most there can be.";
            PartsChanged();
        });
        DuplicatePart = new RelayCommand(() =>
        {
            if (Tuber.DuplicatePart(Part) is { } copy) { _picked = copy; Message = $"Made {copy.Name}."; }
            else Message = $"That is {PngTuberService.MostParts} parts, the most there can be.";
            PartsChanged();
        }, () => HasParts);
        DeletePart = new RelayCommand(() =>
        {
            var part = Part;
            var inside = Tuber.Avatar.AllParts().Count(x => PngAvatar.Within(x.Part, part)) - 1;
            var ask = new ConfirmDialog("Delete part", $"Delete {part.Name}{(inside > 0 ? $" and the {inside} part{(inside == 1 ? "" : "s")} in it" : "")}, with its pictures? This can not be undone.", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            Tuber.RemovePart(part);
            _picked = null;
            Message = $"Deleted {part.Name}.";
            PartsChanged();
        }, () => HasParts && Tuber.Avatar.AllParts().Count() > 1);
        AddToLibrary = new RelayCommand(() =>
        {
            var files = _ui.PickOpenFiles($"Add pictures to {Part.Name}", PictureFilter);
            if (files.Count == 0) return;
            Message = Tuber.AddToLibrary(Part, files);
            RaisePictures();
            RebuildParts();
        }, () => !Part.IsGroup);
        ApplyCanvas = new RelayCommand(() => SetCanvas(CustomWidth, CustomHeight));
        (CustomWidth, CustomHeight) = (CanvasWidth, CanvasHeight);
        RebuildParts();
    }

    // ------------------------------------------------------------------ mode

    public bool IsParts => Tuber.Avatar.IsParts;
    public bool IsSimple => !IsParts;
    public RelayCommand UseSimple { get; private set; } = null!;
    public RelayCommand UseParts { get; private set; } = null!;

    void SwitchMode(bool parts)
    {
        if (parts == IsParts) return;
        var others = Tuber.Avatar.AllParts().Count() - 1;
        if (!parts && others > 0)
        {
            var ask = new ConfirmDialog("Switch to Simple", $"Simple shows only {Tuber.Avatar.Main().Name}. Your other {others} part{(others == 1 ? "" : "s")} are kept for when you switch back.", "Switch");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) { Raise(nameof(IsParts)); Raise(nameof(IsSimple)); return; }
        }
        Flush();
        Tuber.SetMode(parts);
        _picked = null;
        Message = parts ? "Parts: add eyes, a mouth or a hat as their own pictures. Your avatar is the first part." : "Simple: one Neutral and one Talking picture.";
        PartsChanged();
    }

    // ------------------------------------------------------------------ parts list

    /// <summary>The part picked in the list or on the stage, or the top one with pictures.</summary>
    PngPart Picked()
    {
        var all = Tuber.Avatar.AllParts().Select(x => x.Part).ToList();
        if (_picked is not null && all.Contains(_picked)) return _picked;
        _picked = all.LastOrDefault(p => !p.IsGroup) ?? all.LastOrDefault() ?? Tuber.Avatar.Main();
        return _picked;
    }

    /// <summary>Every part, the top one first, with the parts that move with it under it.</summary>
    public ObservableCollection<PngPartRow> PartRows { get; } = new();
    public bool HasParts => Tuber.Avatar.Parts.Count > 0;

    public RelayCommand AddParts { get; private set; } = null!;
    public RelayCommand AddGroup { get; private set; } = null!;
    public RelayCommand DuplicatePart { get; private set; } = null!;
    public RelayCommand DeletePart { get; private set; } = null!;

    PngPart? GroupToAddInto() => IsParts && Part.IsGroup ? Part : null;

    /// <summary>New parts from picture files, one each, from the picker or dropped on the list.</summary>
    public void AddPartsFrom(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return;
        if (!IsParts) Tuber.SetMode(true);
        PngPart? last = null;
        string? said = null;
        foreach (var f in files)
        {
            try
            {
                var (part, text) = Tuber.AddPartFrom(f, GroupToAddInto());
                said = text;
                if (part is not null) last = part;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                said = $"Could not add {Path.GetFileName(f)}: {e.Message}";
                _s.Host.Activity.Error(PngTuberService.Category, $"PNG Tuber: could not add {Path.GetFileName(f)}: {e.Message}");
            }
        }
        if (last is not null) _picked = last;
        Message = files.Count > 1 && last is not null ? $"Added {files.Count} parts. Drag them on the stage to place them." : said;
        PartsChanged();
    }

    internal void PickPart(PngPart part)
    {
        if (_picked == part) return;
        Flush();
        _picked = part;
        PartsChanged();
    }

    internal bool StageHides(PngPart p) => _stageHidden.Contains(p.Id);

    internal void ToggleStageHidden(PngPart p)
    {
        if (!_stageHidden.Remove(p.Id)) _stageHidden.Add(p.Id);
        RebuildParts();
        RefreshStage();
    }

    internal void NudgePart(PngPart p, bool up)
    {
        Tuber.Nudge(p, up);
        PartsChanged();
    }

    /// <summary>
    /// Where a row dropped at <paramref name="y"/> (0 at its top, 1 at its bottom) lands, as the list shows it.
    /// A group's lower part is the top of the group, where its first part shows, so it goes in there:
    /// "below" a group would drop it under all of the group's parts, far from where you let go.
    /// </summary>
    public static string DropWhere(PngPartRow target, double y) =>
        target.IsGroup ? (y < 0.3 ? "above" : "into") : (y < 0.5 ? "above" : "below");

    /// <summary>A row dropped on the empty space under the list: out of any group, under everything.</summary>
    public void DropPartAtBottom(PngPartRow moved)
    {
        Tuber.MovePartToBottom(moved.Part);
        _picked = moved.Part;
        PartsChanged();
    }

    /// <summary>A row dropped on another row: above it, below it, or into it.</summary>
    public void DropPart(PngPartRow moved, PngPartRow target, string where)
    {
        if (Tuber.MovePart(moved.Part, target.Part, where) is { } problem) Message = problem;
        _picked = moved.Part;
        PartsChanged();
    }

    void RebuildParts()
    {
        var a = Tuber.Avatar;
        var picked = IsParts ? Part : null;
        var rows = new List<PngPartRow>();
        void Walk(List<PngPart> list, int depth)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var p = list[i];
                rows.Add(new PngPartRow(this, p, depth, p == picked, Thumb(p), Tuber.IsHidden(p)));
                Walk(p.Parts, depth + 1);
            }
        }
        Walk(a.Parts, 0);
        PartRows.Clear();
        foreach (var r in rows) PartRows.Add(r);
        Raise(nameof(HasParts));
    }

    string? Thumb(PngPart p)
    {
        var v = p.For(Editing.Id, PngTuberService.Quiet) ?? p.For(Tuber.Avatar.Default().Id, PngTuberService.Quiet) ?? p.Variants.FirstOrDefault(x => x.File.Length > 0);
        var file = v?.File ?? p.Library().FirstOrDefault()?.File;
        return file is { Length: > 0 } ? Path.Combine(Tuber.AvatarFolder, file) : null;
    }

    void PartsChanged()
    {
        RaiseExpressions();
        Raise(nameof(IsParts)); Raise(nameof(IsSimple));
        RaisePart();
        DuplicatePart.NotifyCanExecuteChanged(); DeletePart.NotifyCanExecuteChanged(); AddToLibrary.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ the picked part

    public string PartTitle => Part.Name;
    public bool PartIsGroup => Part.IsGroup;
    public bool PartHasPictures => !Part.IsGroup;
    public string SlotsTitle => Tuber.Avatar.Expressions.Count > 1 ? $"Pictures for {Editing.Name}" : "Pictures";

    public string PartName
    {
        get => Part.Name;
        set { RenamePart(Part, value); Raise(); }
    }

    /// <summary>Renames a part and saves. A name another part has, or an empty one, keeps the old name.</summary>
    public bool RenamePart(PngPart part, string? value)
    {
        var name = (value ?? "").Trim();
        if (name.Length == 0 || name == part.Name) return false;
        if (Tuber.Avatar.FindPart(name) is { } other && other != part) { Message = $"There is already a part called {name}."; return false; }
        part.Name = name;
        Tuber.Save();
        RebuildParts();
        RaisePart();
        return true;
    }

    string? _renaming;

    /// <summary>Double-click or F2 on a part in the list: its name turns into a box right there.</summary>
    public void StartRename(PngPart part)
    {
        if (!PngAvatar.Within(part, part) || Tuber.Avatar.FindPart(part.Id) != part) return;
        _picked = part;
        _renaming = part.Id;
        RebuildParts();
        RaisePart();
    }

    /// <summary>Enter or leaving the box keeps the new name (null: Esc, keep the old one).</summary>
    public void FinishRename(PngPart part, string? name)
    {
        if (_renaming != part.Id) return;
        _renaming = null;
        if (name is null || !RenamePart(part, name)) RebuildParts();
    }

    internal bool IsRenaming(PngPart part) => _renaming == part.Id;

    /// <summary>"Use Normal's": what the part shows in an expression with no pictures of its own.</summary>
    public string UseFirstText => $"Use {Tuber.Avatar.Default().Name}'s";

    public bool HideWhenMissing
    {
        get => string.Equals(Part.Missing, PngPart.Hide, StringComparison.OrdinalIgnoreCase);
        set
        {
            // Two radio buttons in one group set this back and forth: only a real change saves and raises.
            if (value == HideWhenMissing) return;
            Part.Missing = value ? PngPart.Hide : PngPart.UseFirst;
            Tuber.Save();
            Raise(); Raise(nameof(UseFirstWhenMissing));
            RefreshStage();
        }
    }

    public bool UseFirstWhenMissing { get => !HideWhenMissing; set => HideWhenMissing = !value; }

    public double PartX
    {
        get => Math.Round(Part.X, 1);
        set { Part.X = Math.Round(value, 2); Tuber.Save(); RaisePlace(); }
    }

    public double PartY
    {
        get => Math.Round(Part.Y, 1);
        set { Part.Y = Math.Round(value, 2); Tuber.Save(); RaisePlace(); }
    }

    public double Turn
    {
        get => Math.Round(Part.Rotation);
        set { Part.Rotation = Math.Round(Math.Clamp(value, -180, 180), 1); RaisePlace(); Raise(nameof(SimpleMotion)); SaveSoon(); }
    }

    public string TurnText => Math.Round(Part.Rotation).ToString(CultureInfo.InvariantCulture) + "°";

    public bool FlipX
    {
        get => Part.FlipX;
        set { Part.FlipX = value; Tuber.Save(); Raise(); Raise(nameof(SimpleMotion)); RefreshStage(); }
    }

    public bool FlipY
    {
        get => Part.FlipY;
        set { Part.FlipY = value; Tuber.Save(); Raise(); Raise(nameof(SimpleMotion)); RefreshStage(); }
    }

    /// <summary>"Nothing", then every part this one could move with: not itself, nor a part inside it.</summary>
    public IReadOnlyList<string> MovesWithChoices =>
        [Nothing, .. Tuber.Avatar.AllParts().Select(x => x.Part).Where(p => !PngAvatar.Within(p, Part)).Select(p => p.Name)];

    public string MovesWith
    {
        get => Tuber.Avatar.ParentOf(Part)?.Name ?? Nothing;
        set
        {
            var into = value is null || value == Nothing ? null : Tuber.Avatar.FindPart(value);
            if (into == Tuber.Avatar.ParentOf(Part)) return;
            if (into is not null && PngAvatar.Within(into, Part)) { Message = $"{Part.Name} can not move with a part inside it."; Raise(); return; }
            PngPlace.Regroup(Tuber.Avatar, Part, into, into?.Parts.Count ?? Tuber.Avatar.Parts.Count);
            Tuber.Save();
            PartsChanged();
        }
    }

    /// <summary>Shows in every expression, or only in the ticked ones.</summary>
    public bool ShowsAlways
    {
        get => Part.OnlyIn.Count == 0 && !_onlySome;
        set
        {
            _onlySome = !value;
            if (value) { Part.OnlyIn.Clear(); Tuber.Save(); }
            RaiseShows();
        }
    }

    bool _onlySome;
    public bool ShowsInSome { get => !ShowsAlways; set => ShowsAlways = !value; }

    public ObservableCollection<PngShowCheck> ShowChecks { get; } = new();

    internal bool ShowsIn(string expression) => Part.OnlyIn.Contains(expression, StringComparer.OrdinalIgnoreCase);

    internal void SetShowsIn(string expression, bool on)
    {
        Part.OnlyIn.RemoveAll(x => string.Equals(x, expression, StringComparison.OrdinalIgnoreCase));
        if (on) Part.OnlyIn.Add(expression);
        Tuber.Save();
        RefreshStage();
    }

    /// <summary>On every browser source, until Cuetra restarts. Steps can switch it too.</summary>
    public bool ShownOnStream
    {
        get => !Tuber.IsHidden(Part);
        set { Tuber.SetPartShown(Part, value, "page"); Raise(); RebuildParts(); RefreshStage(); }
    }

    void RaiseShows()
    {
        Raise(nameof(ShowsAlways)); Raise(nameof(ShowsInSome));
        var list = Tuber.Avatar.Expressions.Select(e => new PngShowCheck(this, e.Id, e.Name)).ToList();
        ShowChecks.Clear();
        foreach (var c in list) ShowChecks.Add(c);
        RefreshStage();
    }

    void RaisePlace()
    {
        Raise(nameof(PartX)); Raise(nameof(PartY)); Raise(nameof(Turn)); Raise(nameof(TurnText)); Raise(nameof(SizePercent));
        RefreshStage();
    }

    void RaisePart()
    {
        _onlySome = Part.OnlyIn.Count > 0;
        Raise(nameof(PartTitle)); Raise(nameof(PartIsGroup)); Raise(nameof(PartHasPictures)); Raise(nameof(PartName)); Raise(nameof(SlotsTitle));
        Raise(nameof(UseFirstText)); Raise(nameof(HideWhenMissing)); Raise(nameof(UseFirstWhenMissing));
        Raise(nameof(FlipX)); Raise(nameof(FlipY)); Raise(nameof(MovesWithChoices)); Raise(nameof(MovesWith)); Raise(nameof(ShownOnStream));
        RaiseShows();
        RaisePictures();
        RaisePlace();
        RaiseMotion();
        RaiseFilters();
    }

    // ------------------------------------------------------------------ the part's own pictures

    public ObservableCollection<PngLibraryPicture> PartPictures { get; } = new();
    public RelayCommand AddToLibrary { get; private set; } = null!;

    void RaisePartPictures()
    {
        if (PartPictures is null) return;   // while the page is being made
        var quiet = Part.For(Editing.Id, PngTuberService.Quiet)?.File;
        var talking = Part.For(Editing.Id, PngTuberService.Talking)?.File;
        var list = Part.Library().Select(p => new PngLibraryPicture(this, p.File, Path.Combine(Tuber.AvatarFolder, p.File),
            string.Equals(p.File, quiet, StringComparison.OrdinalIgnoreCase), string.Equals(p.File, talking, StringComparison.OrdinalIgnoreCase))).ToList();
        PartPictures.Clear();
        foreach (var p in list) PartPictures.Add(p);
    }

    /// <summary>One of the part's pictures put in the Neutral or Talking slot, from its menu or dragged onto the slot.</summary>
    public void UseLibraryPicture(string file, string when)
    {
        Tuber.UsePicture(Part, Editing.Id, when, file);
        Message = $"{Part.Name} uses it as the {(when == PngTuberService.Talking ? "Talking" : "Neutral")} picture{(Tuber.Avatar.Expressions.Count > 1 ? " for " + Editing.Name : "")}.";
        RaisePictures();
        RebuildParts();
    }

    internal void RemoveLibraryPicture(string file)
    {
        var used = Tuber.Avatar.Expressions.Count(e => Part.Variants.Any(v => v.Expression == e.Id && string.Equals(v.File, file, StringComparison.OrdinalIgnoreCase)));
        if (used > 0)
        {
            var ask = new ConfirmDialog("Delete picture", $"{Part.Name} uses this picture in {used} slot{(used == 1 ? "" : "s")}. Delete it anyway?", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
        }
        Tuber.RemoveFromLibrary(Part, file);
        RaisePictures();
        RebuildParts();
    }

    // ------------------------------------------------------------------ canvas

    public IReadOnlyList<string> CanvasChoices => [.. PngAvatar.CanvasSizes.Select(s => $"{s.W} x {s.H}"), Custom];

    public string CanvasChoice
    {
        get => _customCanvas || !PngAvatar.CanvasSizes.Contains((CanvasWidth, CanvasHeight)) ? Custom : SizeText;
        set
        {
            if (value == Custom) { _customCanvas = true; Raise(); Raise(nameof(IsCustomCanvas)); return; }
            var bits = (value ?? "").Split('x', StringSplitOptions.TrimEntries);
            if (bits.Length == 2 && int.TryParse(bits[0], out var w) && int.TryParse(bits[1], out var h)) { _customCanvas = false; SetCanvas(w, h); }
        }
    }

    public bool IsCustomCanvas => CanvasChoice == Custom;
    public int CustomWidth { get; set; } = 0;
    public int CustomHeight { get; set; } = 0;
    public RelayCommand ApplyCanvas { get; private set; } = null!;

    void SetCanvas(int w, int h)
    {
        if (Tuber.SetCanvas(w, h) is { } problem) { Message = problem; return; }
        CustomWidth = w; CustomHeight = h;
        Message = $"The canvas is {w} x {h}. Set the browser source in OBS to the same size.";
        Raise(nameof(CanvasWidth)); Raise(nameof(CanvasHeight)); Raise(nameof(SizeText)); Raise(nameof(CanvasChoice)); Raise(nameof(IsCustomCanvas));
        Raise(nameof(CustomWidth)); Raise(nameof(CustomHeight));
        RaisePlace();
        RaiseStage();
    }

    // ------------------------------------------------------------------ stage, in Parts

    /// <summary>Each part's picture on the stage, bottom first, placed on the canvas.</summary>
    public ObservableCollection<PngStagePart> StageParts { get; } = new();
    public ObservableCollection<PngHandle> Handles { get; } = new();
    /// <summary>The picked part's outline, as path data in canvas pixels.</summary>
    public string SelectionPath { get; private set; } = "";
    public bool StageEmpty => IsParts ? StageParts.Count == 0 : HasNoPicture;
    public string StageEmptyText => IsParts ? "Add a part to start" : "Add a Neutral picture to start";

    /// <summary>Canvas pixels per screen pixel, so handles and lines stay the same size on screen.</summary>
    public double StageZoom
    {
        get => _zoom;
        set { if (Math.Abs(value - _zoom) < 0.001 || value <= 0) return; _zoom = value; Raise(); Raise(nameof(StageLine)); Raise(nameof(GridLine)); RefreshStage(); }
    }

    public double StageLine => 1.5 * _zoom;
    double HandleSize => 12 * _zoom;

    (double W, double H) SizeOf(PngVariant v) => v is { Width: > 0, Height: > 0 } ? (v.Width, v.Height) : (200, 200);

    /// <summary>The parts on the stage now: the shown expression, talking or not, minus the ones hidden with the eye.</summary>
    List<(PngPart Part, PngVariant Variant)> Visible()
    {
        var list = new List<(PngPart, PngVariant)>();
        foreach (var (p, _, _) in Tuber.Avatar.AllParts())
        {
            if (AnyHidden(p)) continue;
            if (p.Showing(Tuber.Expression, IsTalking, Tuber.Avatar.Default().Id, Blinking) is { File.Length: > 0 } v) list.Add((p, v));
        }
        return list;
    }

    /// <summary>Hidden with the eye, its own or a group's it moves with.</summary>
    bool AnyHidden(PngPart p)
    {
        for (PngPart? at = p; at is not null; at = Tuber.Avatar.ParentOf(at)) if (_stageHidden.Contains(at.Id)) return true;
        return false;
    }

    bool OffOnStream(PngPart p)
    {
        for (PngPart? at = p; at is not null; at = Tuber.Avatar.ParentOf(at)) if (Tuber.IsHidden(at)) return true;
        return false;
    }

    void RefreshStage()
    {
        if (StageParts is null || Handles is null) return;   // while the page is being made
        if (!IsParts)
        {
            if (StageParts.Count > 0) StageParts.Clear();
            Handles.Clear();
            SelectionPath = "";
            Raise(nameof(SelectionPath)); Raise(nameof(StageEmpty)); Raise(nameof(StageEmptyText));
            return;
        }
        var a = Tuber.Avatar;
        var now = Visible();
        if (now.Count != StageParts.Count || now.Where((x, i) => StageParts[i].Part != x.Part).Any())
        {
            StageParts.Clear();
            foreach (var (p, _) in now) StageParts.Add(new PngStagePart(p));
        }
        for (var i = 0; i < now.Count; i++)
        {
            var (p, v) = now[i];
            var (w, h) = SizeOf(v);
            StageParts[i].Update(Path.Combine(Tuber.AvatarFolder, v.File), w, h, PngPlace.Picture(a, p, w, h, _poses), OffOnStream(p) ? 0.35 : 1);
            var filters = StageFiltersFor(p);
            if (!filters.SequenceEqual(StageParts[i].Filters)) StageParts[i].Filters = filters;   // a new list redraws its effects
        }
        DrawSelection();
        Raise(nameof(StageEmpty)); Raise(nameof(StageEmptyText));
    }

    /// <summary>The picked part's four corners on the canvas: its picture, or around the parts in it.</summary>
    (double X, double Y)[]? Box()
    {
        var a = Tuber.Avatar;
        var p = Part;
        var own = p.Showing(Tuber.Expression, IsTalking, a.Default().Id, Blinking);
        if (own is { File.Length: > 0 })
        {
            var (w, h) = SizeOf(own);
            return PngPlace.Corners(a, p, w, h, _poses);
        }
        var points = Visible().Where(x => PngAvatar.Within(x.Part, p)).SelectMany(x => { var (w, h) = SizeOf(x.Variant); return PngPlace.Corners(a, x.Part, w, h, _poses); }).ToList();
        if (points.Count == 0) return null;
        var (l, t, r, b) = (points.Min(q => q.X), points.Min(q => q.Y), points.Max(q => q.X), points.Max(q => q.Y));
        return [(l, t), (r, t), (r, b), (l, b)];
    }

    void DrawSelection()
    {
        var pivot = PngPlace.Pivot(Tuber.Avatar, Part, _poses);
        var box = Box();
        string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        var handles = new List<PngHandle>();
        var path = "";
        if (box is not null)
        {
            path = $"M{F(box[0].X)},{F(box[0].Y)} L{F(box[1].X)},{F(box[1].Y)} L{F(box[2].X)},{F(box[2].Y)} L{F(box[3].X)},{F(box[3].Y)} Z";
            foreach (var c in box) handles.Add(new PngHandle("size", c.X, c.Y, HandleSize));
            var top = TurnHandle(box);
            handles.Add(new PngHandle("turn", top.X, top.Y, HandleSize));
        }
        handles.Add(new PngHandle("pivot", pivot.X, pivot.Y, HandleSize * 1.2));
        // Only what moved is redrawn: every frame of motion would otherwise rebuild the handles and the outline.
        if (handles.Count != Handles.Count) { Handles.Clear(); foreach (var h in handles) Handles.Add(h); }
        else for (var i = 0; i < handles.Count; i++) if (Handles[i] != handles[i]) Handles[i] = handles[i];
        if (path != SelectionPath) { SelectionPath = path; Raise(nameof(SelectionPath)); }
    }

    /// <summary>The dot above the top edge's middle that turns the part.</summary>
    (double X, double Y) TurnHandle((double X, double Y)[] box)
    {
        var mid = ((box[0].X + box[1].X) / 2, (box[0].Y + box[1].Y) / 2);
        var center = ((box[0].X + box[2].X) / 2, (box[0].Y + box[2].Y) / 2);
        var (dx, dy) = (mid.Item1 - center.Item1, mid.Item2 - center.Item2);
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.001) (dx, dy, len) = (0, -1, 1);
        var away = 28 * _zoom;
        return (mid.Item1 + dx / len * away, mid.Item2 + dy / len * away);
    }

    static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    static double Angle((double X, double Y) from, (double X, double Y) to) => Math.Atan2(to.Y - from.Y, to.X - from.X) * 180 / Math.PI;

    /// <summary>
    /// The mouse went down on the stage, in canvas pixels. A handle of the picked part sizes or turns it,
    /// Alt on the ring moves the turning point, and anywhere else picks the part under the mouse to move.
    /// Returns false when nothing is there.
    /// </summary>
    public bool StagePress(double x, double y, bool alt = false)
    {
        _grab = Grab.None;
        _from = (x, y);
        _press = (x, y);
        _pressPivot = null;
        if (!IsParts) { _grab = Grab.Move; BeginKeyEdit(); return true; }
        var a = Tuber.Avatar;
        var pivot = PngPlace.Pivot(a, Part, _poses);
        var reach = HandleSize;
        if (alt && Distance(pivot, (x, y)) <= reach * 1.5)
        {
            if (EditingMove is not null) { Message = "Close the move under the stage to move the turning point."; return false; }
            _grab = Grab.Pivot;
            return true;
        }
        foreach (var h in Handles)
        {
            if (h.Kind == "pivot" || Distance((h.X, h.Y), (x, y)) > reach) continue;
            BeginKeyEdit();
            pivot = PngPlace.Pivot(a, Part, _poses);
            _grab = h.Kind == "turn" ? Grab.Turn : Grab.Size;
            _startScale = Part.Scale;
            _startTurn = Part.Rotation;
            _startDistance = Math.Max(1, Distance(pivot, (x, y)));
            _startAngle = Angle(pivot, (x, y));
            return true;
        }
        var visible = Visible();
        for (var i = visible.Count - 1; i >= 0; i--)
        {
            var (p, v) = visible[i];
            var (w, h) = SizeOf(v);
            if (!PngPlace.Hits(a, p, w, h, x, y, _poses)) continue;
            // A click on a part inside the picked group or part moves the whole of it.
            if (!PngAvatar.Within(p, Part)) PickPart(p);
            BeginKeyEdit();
            _grab = Grab.Move;
            return true;
        }
        return false;
    }

    /// <summary>The mouse moved with the button down, in canvas pixels.</summary>
    public void StageDrag(double x, double y)
    {
        var a = Tuber.Avatar;
        switch (_grab)
        {
            case Grab.Move when Snap:
            {
                // The turning point lands on the grid: where the drag would put it, rounded.
                _pressPivot ??= PivotNow();
                var (px, py) = PivotNow();
                MovePart(SnapTo(_pressPivot.Value.X + x - _press.X) - px, SnapTo(_pressPivot.Value.Y + y - _press.Y) - py);
                break;
            }
            case Grab.Move:
                MovePart(x - _from.X, y - _from.Y);
                break;
            case Grab.Size:
            {
                var d = Distance(PngPlace.Pivot(a, Part, _poses), (x, y));
                Part.Scale = Math.Round(Math.Clamp(_startScale * d / _startDistance, 0.02, 20), 4);
                _dirty = true;
                RaisePlace();
                break;
            }
            case Grab.Turn:
            {
                var turn = _startTurn + Angle(PngPlace.Pivot(a, Part, _poses), (x, y)) - _startAngle;
                if (Snap) turn = Math.Round(turn / 15) * 15;
                turn = ((turn + 180) % 360 + 360) % 360 - 180;
                Part.Rotation = Math.Round(turn, 1);
                _dirty = true;
                RaisePlace();
                break;
            }
            case Grab.Pivot:
                PngPlace.MovePivotTo(a, Part, x, y);
                _dirty = true;
                RaisePlace();
                break;
        }
        _from = (x, y);
    }
}

/// <summary>One row in the parts list.</summary>
public sealed class PngPartRow
{
    internal PngPartRow(PngTuberPage page, PngPart part, int depth, bool picked, string? thumb, bool offOnStream)
    {
        Part = part;
        Indent = depth * 18;
        IsPicked = picked;
        Thumb = thumb;
        OffOnStream = offOnStream;
        StageHidden = page.StageHides(part);
        MotionTag = page.MotionTag(part);
        FilterTag = page.FilterTag(part);
        var count = part.Library().Count();
        PictureTag = !part.IsGroup && count > 1 ? count.ToString(CultureInfo.InvariantCulture) : "";
        Pick = new RelayCommand(() => page.PickPart(part));
        IsRenaming = page.IsRenaming(part);
        Rename = new RelayCommand(() => page.StartRename(part));
        _page = page;
        ToggleEye = new RelayCommand(() => page.ToggleStageHidden(part));
        MoveUp = new RelayCommand(() => page.NudgePart(part, up: true));
        MoveDown = new RelayCommand(() => page.NudgePart(part, up: false));
    }

    public PngPart Part { get; }
    readonly PngTuberPage _page;
    /// <summary>The name shows as a box to type a new one in.</summary>
    public bool IsRenaming { get; }
    /// <summary>Puts the name box over the name: past the indent and the picture.</summary>
    public string RenameMargin => $"{6 + Indent + 36},0,40,0";
    public RelayCommand Rename { get; }
    public void FinishRename(string? name) => _page.FinishRename(Part, name);
    public string Name => Part.Name;
    public bool IsGroup => Part.IsGroup;
    public double Indent { get; }
    public bool IsPicked { get; }
    public string? Thumb { get; }
    public bool HasThumb => Thumb is not null;
    /// <summary>How many pictures the part keeps, when more than one.</summary>
    public string PictureTag { get; }
    public bool HasPictureTag => PictureTag.Length > 0;
    /// <summary>What the part does: Breathe, Springy, Blinks and the like.</summary>
    public string MotionTag { get; }
    public bool HasMotionTag => MotionTag.Length > 0;
    /// <summary>Its filter, like Glow, or how many it has.</summary>
    public string FilterTag { get; }
    public bool HasFilterTag => FilterTag.Length > 0;
    /// <summary>Hidden on the stage only, while you work.</summary>
    public bool StageHidden { get; }
    /// <summary>Hidden on stream by a step or the Show on stream switch.</summary>
    public bool OffOnStream { get; }
    public bool Faded => StageHidden || OffOnStream;
    public string EyeTip => StageHidden ? $"Show {Name} on the stage" : $"Hide {Name} on the stage while you work. It still shows on stream.";
    public string Tip => OffOnStream ? $"{Name} is hidden on stream." : Name;
    public RelayCommand Pick { get; }
    public RelayCommand ToggleEye { get; }
    public RelayCommand MoveUp { get; }
    public RelayCommand MoveDown { get; }
}

/// <summary>One part's picture on the stage.</summary>
public sealed partial class PngStagePart(PngPart part) : ObservableObject
{
    string _file = "";
    double _width, _height, _opacity = 1;
    Affine _place = Affine.Identity;

    public PngPart Part { get; } = part;
    public string File { get => _file; private set => Set(ref _file, value); }
    public double Width { get => _width; private set => Set(ref _width, value); }
    public double Height { get => _height; private set => Set(ref _height, value); }
    /// <summary>From the picture's own pixels to the canvas.</summary>
    public Affine Place { get => _place; private set => Set(ref _place, value); }
    public double Opacity { get => _opacity; private set => Set(ref _opacity, value); }

    internal void Update(string file, double w, double h, Affine place, double opacity)
    {
        File = file; Width = w; Height = h; Place = place; Opacity = opacity;
    }
}

/// <summary>A handle on the stage: a corner that sizes, the dot that turns, or the turning point's ring.</summary>
public sealed record PngHandle(string Kind, double X, double Y, double Size)
{
    public double Left => X - Size / 2;
    public double Top => Y - Size / 2;
    public bool IsRing => Kind == "pivot";
}

/// <summary>One expression's tick in Shows: only in some expressions.</summary>
public sealed class PngShowCheck(PngTuberPage page, string id, string name) : ObservableObject
{
    public string Name { get; } = name;
    public bool IsChecked
    {
        get => page.ShowsIn(id);
        set { page.SetShowsIn(id, value); Raise(); }
    }
}

/// <summary>One of the picked part's own pictures.</summary>
public sealed class PngLibraryPicture
{
    internal PngLibraryPicture(PngTuberPage page, string file, string path, bool quiet, bool talking)
    {
        File = file;
        Path = path;
        IsQuiet = quiet;
        IsTalking = talking;
        UseAsQuiet = new RelayCommand(() => page.UseLibraryPicture(file, PngTuberService.Quiet));
        UseAsTalking = new RelayCommand(() => page.UseLibraryPicture(file, PngTuberService.Talking));
        UseAsBlink = new RelayCommand(() => page.UseLibraryPicture(file, PngTuberService.Blink));
        Delete = new RelayCommand(() => page.RemoveLibraryPicture(file));
    }

    public string File { get; }
    public string Path { get; }
    public bool IsQuiet { get; }
    public bool IsTalking { get; }
    public bool IsUsed => IsQuiet || IsTalking;
    public string Tag => IsQuiet && IsTalking ? "Both" : IsQuiet ? "Neutral" : IsTalking ? "Talking" : "";
    public RelayCommand UseAsQuiet { get; }
    public RelayCommand UseAsTalking { get; }
    public RelayCommand UseAsBlink { get; }
    public RelayCommand Delete { get; }
}
