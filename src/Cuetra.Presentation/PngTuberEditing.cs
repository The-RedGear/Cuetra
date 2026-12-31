using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>A page whose panels fold shut by their title. The desktop app asks it what was folded last time.</summary>
public interface IPanelFolds
{
    bool IsFolded(string key);
    void SetFolded(string key, bool folded);
}

/// <summary>
/// The PNG Tuber editor's keys, undo and redo, snap to grid, folding panels and frame rate.
/// The desktop app passes each key press here by name, so the rules stay out of the view.
/// </summary>
public sealed partial class PngTuberPage : IPanelFolds
{
    UiLayout? _layout;
    UiLayout Layout => _layout ??= new UiLayout(Path.Combine(_s.Host.Paths.Root, "ui-layout.json"));

    /// <summary>Every key the editor answers, for the ? help and the page menu.</summary>
    public static IReadOnlyList<ShortcutLine> Keys { get; } =
    [
        new("Ctrl+Z", "Undo"),
        new("Ctrl+Y or Ctrl+Shift+Z", "Redo"),
        new("Arrow keys", "Nudge, on the stage. Shift moves 10. With Snap on, to the next grid line"),
        new("H", "Flip sideways"),
        new("V", "Flip upside down"),
        new("[ and ]", "Turn 15 degrees. Shift turns 90"),
        new("+ and -", "Bigger and smaller"),
        new("C", "Center"),
        new("G", "Snap to grid on or off"),
        new("T", "Test talk"),
        new("Ctrl+D", "Duplicate the part, in Parts"),
        new("F2 or double-click", "Rename the part in the list, in Parts"),
        new("Del", "Delete the part, in Parts"),
    ];

    public static string KeysText => string.Join("\n", Keys.Select(k => $"{k.Keys}: {k.What}"));

    // ------------------------------------------------------------------ undo

    public void Undo()
    {
        Flush();
        if (!Tuber.Undo()) { Message = "Nothing to undo."; return; }
        AfterRestore("Undone. Ctrl+Y puts it back.");
    }

    public void Redo()
    {
        Flush();
        if (!Tuber.Redo()) { Message = "Nothing to redo."; return; }
        AfterRestore("Redone.");
    }

    /// <summary>The avatar was swapped for an earlier copy: find the picked part again by id and show everything afresh.</summary>
    void AfterRestore(string said)
    {
        var a = Tuber.Avatar;
        _picked = _picked is null ? null : a.FindPart(_picked.Id);
        _keyPart = _keyPart is null ? null : a.FindPart(_keyPart.Id);
        _pickedKey = null;
        _poses.Clear();
        _springs.Clear();
        _lastShown = _lastPicked = _lastHidden = _lastMoves = "";
        _avatarRow = "";
        (CustomWidth, CustomHeight) = (CanvasWidth, CanvasHeight);
        RestartFrames();
        Raise(string.Empty);
        RaiseExpressions();
        RaiseMoves();
        RaisePictures();
        RebuildParts();
        PartsChanged();
        RaiseFilters();
        RaiseAvatar();
        RaiseStage();
        Message = said;
    }

    // ------------------------------------------------------------------ flip, turn, size

    /// <summary>Turns the part by some degrees, round past 180, and saves.</summary>
    public void TurnBy(double degrees)
    {
        var r = Part.Rotation + degrees;
        if (Snap) r = Math.Round(r / 15) * 15;
        Part.Rotation = Math.Round(((r + 180) % 360 + 360) % 360 - 180, 1);
        RaisePlace();
        Raise(nameof(SimpleMotion));
        Tuber.Save();
    }

    public void SizeBy(double factor)
    {
        Part.Scale = Math.Round(Math.Clamp(Part.Scale * factor, 0.02, 20), 4);
        RaiseStage();
        RaisePlace();
        Tuber.Save();
    }

    // ------------------------------------------------------------------ snap to grid

    public static IReadOnlyList<int> GridSizes { get; } = [10, 25, 50, 100];

    /// <summary>Moves land on the grid and turns on 15 degrees. Kept for this PC, not in the avatar.</summary>
    public bool Snap
    {
        get => Layout.Get("png.snap", 0, 0, 1) >= 1;
        set
        {
            if (value == Snap) return;
            Layout.Set("png.snap", value ? 1 : 0);
            Layout.Save();
            Raise(); Raise(nameof(GridTile));
        }
    }

    /// <summary>Grid squares, in canvas pixels.</summary>
    public int GridSize
    {
        get => (int)Layout.Get("png.grid", 25, 5, 200);
        set
        {
            var v = Math.Clamp(value, 5, 200);
            if (v == GridSize) return;
            Layout.Set("png.grid", v);
            Layout.Save();
            Raise(); Raise(nameof(GridTile)); Raise(nameof(GridLine));
        }
    }

    /// <summary>One grid square for the stage's tiled lines, as "0,0,25,25".</summary>
    public string GridTile => $"0,0,{GridSize},{GridSize}";

    /// <summary>The grid's line width inside one square, so a line is about one screen pixel at any zoom.</summary>
    public double GridLine => _zoom / GridSize;

    double SnapTo(double v) => Math.Round(v / GridSize) * GridSize;

    /// <summary>Where the part's turning point is on the canvas now.</summary>
    (double X, double Y) PivotNow() => IsParts ? PngPlace.Pivot(Tuber.Avatar, Part, _poses) : (Part.X, Part.Y);

    /// <summary>The arrow keys. With Snap on, to the next grid line that way; otherwise 1 pixel, or 10 with Shift.</summary>
    public void Nudge(int dx, int dy, bool big)
    {
        if (Snap)
        {
            var (x, y) = PivotNow();
            double Next(double v, int d) => d > 0 ? Math.Floor(v / GridSize + 1e-6) * GridSize + GridSize
                : d < 0 ? Math.Ceiling(v / GridSize - 1e-6) * GridSize - GridSize : v;
            MovePart(Next(x, dx) - x, Next(y, dy) - y);
        }
        else
        {
            var step = big ? 10 : 1;
            MovePart(dx * step, dy * step);
        }
        EndMove();
    }

    // ------------------------------------------------------------------ keys

    /// <summary>
    /// A key pressed on the page, by its WPF name (like "H", "Left", "OemOpenBrackets"). Keys typed in a box never
    /// come here. Arrow keys only count on the stage, where they do not fight a slider or a list. True when used.
    /// </summary>
    public bool Key(string key, bool ctrl, bool shift, bool alt, bool onStage)
    {
        if (alt) return false;
        Tuber.EndChange();
        if (ctrl)
        {
            switch (key)
            {
                case "Z": if (shift) Redo(); else Undo(); return true;
                case "Y" when !shift: Redo(); return true;
                case "D" when !shift && IsParts: DuplicatePart.Execute(null); return true;
                default: return false;
            }
        }
        if (onStage)
        {
            var (dx, dy) = key switch { "Left" => (-1, 0), "Right" => (1, 0), "Up" => (0, -1), "Down" => (0, 1), _ => (0, 0) };
            if (dx != 0 || dy != 0) { Nudge(dx, dy, shift); return true; }
        }
        switch (key)
        {
            case "H" when !shift: FlipX = !FlipX; Raise(nameof(SimpleMotion)); return true;
            case "V" when !shift: FlipY = !FlipY; Raise(nameof(SimpleMotion)); return true;
            case "OemOpenBrackets": TurnBy(shift ? -90 : -15); return true;
            case "OemCloseBrackets": TurnBy(shift ? 90 : 15); return true;
            case "OemPlus" or "Add": SizeBy(1.05); return true;
            case "OemMinus" or "Subtract": SizeBy(1 / 1.05); return true;
            case "C" when !shift: CenterPart.Execute(null); return true;
            case "G" when !shift: Snap = !Snap; Message = Snap ? $"Snap to grid is on, every {GridSize} pixels. G turns it off." : "Snap to grid is off."; return true;
            case "T" when !shift: TestTalk.Execute(null); return true;
            case "F2" when IsParts: StartRename(Part); return true;
            case "Delete" when IsParts: if (DeletePart.CanExecute(null)) DeletePart.Execute(null); return true;
            default: return false;
        }
    }

    // ------------------------------------------------------------------ folding panels

    public bool IsFolded(string key) => Layout.Get("png.fold." + key, 0, 0, 1) >= 1;

    public void SetFolded(string key, bool folded)
    {
        Layout.Set("png.fold." + key, folded ? 1 : 0);
        Layout.Save();
    }

    // ------------------------------------------------------------------ frame rate

    static string FpsName(int fps) => fps <= 0 ? "Smooth" : $"{fps} fps";

    public IReadOnlyList<string> FrameRateChoices { get; } = PngAvatar.FrameRates.Select(FpsName).ToList();

    /// <summary>How often the browser source and the stage draw. Lower is lighter on OBS and gives a choppy, hand-drawn look.</summary>
    public string FrameRate
    {
        get => FpsName(Tuber.Avatar.Fps);
        set
        {
            var fps = PngAvatar.FrameRates.FirstOrDefault(f => FpsName(f) == value);
            if (fps == Tuber.Avatar.Fps) return;
            Tuber.Avatar.Fps = fps;
            Tuber.Save();
            RestartFrames();
            Raise();
        }
    }

    /// <summary>Milliseconds between the stage's frames. Smooth is 60 a second.</summary>
    internal int FrameMs => Tuber.Avatar.Fps > 0 ? (int)Math.Round(1000.0 / Tuber.Avatar.Fps) : 16;

    void RestartFrames()
    {
        if (_frames is null) return;
        StopFrames();
        StartFrames();
    }
}
