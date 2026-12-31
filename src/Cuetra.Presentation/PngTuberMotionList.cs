using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>The look of a motion: its glyph, tile color and a few words on what it does.</summary>
public static class MotionLooks
{
    public const string IdleColor = "#7FB4FF", TalkColor = "#F29A5C";

    public static string Glyph(string kind) => kind switch
    {
        "breathe" => "\uE740",
        "float" => "\uE753",
        "sway" => "\uE8AB",
        "bounce" => "\uE74A",
        "shake" => "\uE945",
        "squash" => "\uE73F",
        "tilt" => "\uE7AD",
        "hop" => "\uE898",
        _ => Glyphs.Sliders,
    };

    public static string Blurb(string kind) => kind switch
    {
        "breathe" => "Grows and shrinks a little",
        "float" => "Drifts up and down",
        "sway" => "Rocks side to side",
        "bounce" => "Bobs up as you talk",
        "shake" => "A quick jitter as you talk",
        "squash" => "Squishes down as you talk",
        "tilt" => "Tips side to side as you talk",
        "hop" => "One jump when you start talking",
        _ => "",
    };

    public static bool IsIdle(string kind) => PngAnimate.IdleKinds.Contains(kind) && kind != "none";
    public static bool IsTalk(string kind) => PngAnimate.TalkKinds.Contains(kind) && kind != "none";
}

/// <summary>
/// The Motion panel's list: each motion the picked part has, with its own sliders, an on/off switch and
/// remove. Add motion offers the rest, idle ones and talking ones. A motion switched off keeps its settings.
/// </summary>
public sealed partial class PngTuberPage
{
    bool _motionPickerOpen;
    string _motionSearch = "";

    /// <summary>The picked part's motions, idle ones first, in a steady order.</summary>
    public ObservableCollection<PngMotionRow> MotionRows { get; } = new();
    public bool HasMotionRows => MotionRows.Count > 0;
    public bool HasNoMotionRows => MotionRows.Count == 0;
    public string MotionCountText => MotionRows.Count == 0 ? "" : MotionRows.Count.ToString(CultureInfo.InvariantCulture);

    public RelayCommand AddMotion => _addMotion ??= new RelayCommand(() => { MotionSearch = ""; MotionPickerOpen = !MotionPickerOpen; });
    RelayCommand? _addMotion;
    public bool MotionPickerOpen { get => _motionPickerOpen; set => Set(ref _motionPickerOpen, value); }
    public string MotionSearch { get => _motionSearch; set { if (Set(ref _motionSearch, value ?? "")) Raise(nameof(MotionPickGroups)); } }

    /// <summary>Add motion: idle motions, then talking ones. Ones the part has are grayed.</summary>
    public IReadOnlyList<FilterPickGroup> MotionPickGroups
    {
        get
        {
            var q = _motionSearch.Trim();
            bool Match(string kind) => q.Length == 0 || kind.Contains(q, StringComparison.OrdinalIgnoreCase) || MotionLooks.Blurb(kind).Contains(q, StringComparison.OrdinalIgnoreCase);
            FilterPick Pick(string kind, string color) => new(Capital(kind), MotionLooks.Blurb(kind), MotionLooks.Glyph(kind), color,
                MotionRows.Any(r => r.Kind == kind), new RelayCommand(() => AddMotionKind(kind)));
            var groups = new List<FilterPickGroup>();
            var idle = PngAnimate.IdleKinds.Where(k => k != "none" && Match(k)).Select(k => Pick(k, MotionLooks.IdleColor)).ToList();
            var talk = PngAnimate.TalkKinds.Where(k => k != "none" && Match(k)).Select(k => Pick(k, MotionLooks.TalkColor)).ToList();
            if (idle.Count > 0) groups.Add(new FilterPickGroup("While idle", idle));
            if (talk.Count > 0) groups.Add(new FilterPickGroup("While talking", talk));
            return groups;
        }
    }

    /// <summary>Adds a motion, on and opened, and closes the picker.</summary>
    internal void AddMotionKind(string kind)
    {
        MotionPickerOpen = false;
        SetMotion(MotionLooks.IsIdle(kind), kind, true);
        if (MotionRows.FirstOrDefault(r => r.Kind == kind) is { } row) row.Expanded = true;
        Message = $"Added {Capital(kind)}.";
    }

    /// <summary>The part's motions: the ones that run, and the ones switched off, which keep their settings.</summary>
    IReadOnlyList<string> PartMotionKinds()
    {
        var m = Part.Motion;
        var on = PngPartMotion.Kinds(m.Idle).Concat(PngPartMotion.Kinds(m.Talk)).ToHashSet();
        var off = m.Tunes.Where(t => t.Off).Select(t => t.Kind.ToLowerInvariant());
        var all = on.Concat(off).ToHashSet();
        return PngAnimate.IdleKinds.Concat(PngAnimate.TalkKinds).Where(k => k != "none" && all.Contains(k)).ToList();
    }

    /// <summary>
    /// Brings the list up to date. The same motions keep their rows (and stay open or shut); a new list only
    /// when motions come or go, so a list never rebuilds under the slider being dragged.
    /// </summary>
    void RebuildMotionRows()
    {
        var kinds = PartMotionKinds();
        if (!kinds.SequenceEqual(MotionRows.Select(r => r.Kind)))
        {
            var open = MotionRows.Where(r => r.Expanded).Select(r => r.Kind).ToHashSet();
            MotionRows.Clear();
            foreach (var k in kinds) MotionRows.Add(new PngMotionRow(this, k, open.Contains(k)));
            Raise(nameof(HasMotionRows)); Raise(nameof(HasNoMotionRows)); Raise(nameof(MotionCountText));
        }
        foreach (var r in MotionRows) r.Refresh();
        Raise(nameof(MotionPickGroups));
    }

    internal bool HasMotion(bool idle, string kind)
    {
        var list = idle ? Part.Motion.Idle : Part.Motion.Talk;
        return kind == "none" ? PngPartMotion.Kinds(list).Count == 0 : PngPartMotion.Has(list, kind);
    }

    /// <summary>Turns a motion on or off: several can run at once. Off keeps it in the list with its settings. None takes them all off.</summary>
    internal void SetMotion(bool idle, string kind, bool on)
    {
        var m = Part.Motion;
        var order = idle ? PngAnimate.IdleKinds : PngAnimate.TalkKinds;
        var kinds = PngPartMotion.Kinds(idle ? m.Idle : m.Talk).ToList();
        if (kind == "none") { if (!on) return; kinds.Clear(); }
        else if (on) kinds.Add(kind);
        else kinds.Remove(kind);
        if (kind != "none")
        {
            if (on) { if (m.Tunes.FirstOrDefault(t => string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase)) is { } tune) tune.Off = false; }
            else m.TuneToChange(kind).Off = true;
        }
        var list = PngPartMotion.Join(kinds, order);
        if (idle) m.Idle = list; else m.Talk = list;
        Tuber.Save();
        RebuildMotionRows();
        RebuildParts();
    }

    /// <summary>Takes a motion off the part, with its settings.</summary>
    internal void RemoveMotion(string kind)
    {
        var m = Part.Motion;
        var idle = MotionLooks.IsIdle(kind);
        var kinds = PngPartMotion.Kinds(idle ? m.Idle : m.Talk).Where(k => k != kind);
        var list = PngPartMotion.Join(kinds, idle ? PngAnimate.IdleKinds : PngAnimate.TalkKinds);
        if (idle) m.Idle = list; else m.Talk = list;
        m.Tunes.RemoveAll(t => string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase));
        Tuber.Save();
        RebuildMotionRows();
        RebuildParts();
        Message = $"Removed {Capital(kind)}.";
    }

    internal PngMotionTune TuneOf(string kind) => Part.Motion.Tune(kind);

    internal void ChangeTune(string kind, Action<PngMotionTune> change)
    {
        change(Part.Motion.TuneToChange(kind));
        SaveSoon();
    }

    /// <summary>Puts a motion's sliders back to where they start, keeping it on or off.</summary>
    internal void ResetTune(string kind)
    {
        var m = Part.Motion;
        var off = m.Tunes.Any(t => t.Off && string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase));
        m.Tunes.RemoveAll(t => string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase));
        if (off) m.TuneToChange(kind).Off = true;
        SaveSoon();
    }

    internal static string Ms(int ms) => ms == 0 ? "At once" : ms < 1000 ? $"{ms} ms" : (ms / 1000.0).ToString("0.##", CultureInfo.InvariantCulture) + " s";
}

/// <summary>One motion in the Motion panel's list: a tile and a summary that open to its sliders.</summary>
public sealed class PngMotionRow : ObservableObject
{
    readonly PngTuberPage _page;
    bool _expanded;

    public PngMotionRow(PngTuberPage page, string kind, bool expanded)
    {
        _page = page;
        Kind = kind;
        _expanded = expanded;
        Toggle = new RelayCommand(() => Expanded = !Expanded);
        Remove = new RelayCommand(() => _page.RemoveMotion(Kind));
        Reset = new RelayCommand(() => { _page.ResetTune(Kind); Refresh(); });
    }

    public string Kind { get; }
    public string Name => char.ToUpperInvariant(Kind[0]) + Kind[1..];
    public string Glyph => MotionLooks.Glyph(Kind);
    public bool IsIdle => MotionLooks.IsIdle(Kind);
    public string Color => IsIdle ? MotionLooks.IdleColor : MotionLooks.TalkColor;
    /// <summary>Talking motions ease in and out, except Hop, which is one jump.</summary>
    public bool Eases => !IsIdle && Kind != "hop";

    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) Raise(nameof(Chevron)); } }
    public string Chevron => _expanded ? "\uE70D" : "\uE76C";
    public RelayCommand Toggle { get; }
    public RelayCommand Remove { get; }
    public RelayCommand Reset { get; }

    public bool On
    {
        get => _page.HasMotion(IsIdle, Kind);
        set { if (value != On) _page.SetMotion(IsIdle, Kind, value); }
    }

    /// <summary>Dimmed while off.</summary>
    public bool Dim => !On;

    PngMotionTune Tune => _page.TuneOf(Kind);

    void Change(Action<PngMotionTune> change)
    {
        _page.ChangeTune(Kind, change);
        Refresh();
    }

    public double Strength { get => Tune.Strength; set => Change(t => t.Strength = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostStrength))); }
    public string StrengthText => $"{Tune.Strength}%";
    public double Speed { get => Tune.Speed; set => Change(t => t.Speed = Math.Round(Math.Clamp(value, 0.25, 3), 2)); }
    public string SpeedText => Tune.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";
    public double In { get => Tune.InMs; set => Change(t => t.InMs = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostEaseMs) / 10) * 10); }
    public string InText => PngTuberPage.Ms(Tune.InMs);
    public double Play { get => Tune.Play; set => Change(t => t.Play = (int)Math.Round(Math.Clamp(value, 0, 100))); }
    public string PlayText => Tune.Play switch { < 35 => "Sharp", > 65 => "Gentle", _ => "Even" };
    public double Out { get => Tune.OutMs; set => Change(t => t.OutMs = (int)Math.Round(Math.Clamp(value, 0, PngMotionTune.MostEaseMs) / 10) * 10); }
    public string OutText => PngTuberPage.Ms(Tune.OutMs);

    /// <summary>Under the name, short enough for the narrow column, like "Talking · 120% · 1x · Even".</summary>
    public string Summary => $"{(!On ? "Off" : IsIdle ? "Idle" : "Talking")} · {StrengthText} · {SpeedText} · {PlayText}";

    internal void Refresh()
    {
        Raise(nameof(On)); Raise(nameof(Dim)); Raise(nameof(Summary));
        Raise(nameof(Strength)); Raise(nameof(StrengthText)); Raise(nameof(Speed)); Raise(nameof(SpeedText));
        Raise(nameof(In)); Raise(nameof(InText)); Raise(nameof(Play)); Raise(nameof(PlayText)); Raise(nameof(Out)); Raise(nameof(OutText));
    }
}
