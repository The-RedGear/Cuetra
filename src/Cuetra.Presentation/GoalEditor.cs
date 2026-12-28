using System.Globalization;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>New goal and Edit goal: what it counts, its target, when it starts over and what happens at the target.</summary>
public sealed class GoalEditorDialog : IconColorDialog
{
    readonly ShowHost _host;
    readonly GoalDefinition _original;
    readonly bool _isNew;
    // What each type counts and what that is worth, so trying another type loses nothing.
    readonly Dictionary<GoalType, List<GoalPart>> _parts = new();
    GoalType _type;
    string _name, _target, _unit, _startAt = "0", _at, _day, _nextTargets, _nextStep;
    int _countIndex, _every, _week, _month, _after;
    bool _showLook, _named, _targeted, _colored;

    public GoalEditorDialog(ShowHost host, GoalDefinition? goal, GoalType type, IShellServices ui)
        : base(goal?.Icon ?? "", goal?.Color is { Length: > 0 } c ? c : GoalLooks.Color(type), host.Icons, host.Iconify, ui)
    {
        _host = host;
        _isNew = goal is null;
        var d = _original = goal?.Copy() ?? new GoalDefinition { Type = type, Name = UsualName(type), Target = UsualTarget(type) };
        _type = d.Type;
        _name = d.Name;
        _target = GoalMath.Plain(d.Target);
        _unit = d.Unit ?? "";
        _named = _targeted = _colored = !_isNew;
        _countIndex = d.ChannelTotal ? 1 : 0;
        _every = (int)d.Reset.Every;
        _at = GoalLooks.TimeOfDay(d.Reset.At);
        _week = ((int)d.Reset.WeekStart + 6) % 7;
        _day = d.Reset.Day.ToString(CultureInfo.InvariantCulture);
        _month = d.Reset.Month - 1;
        _after = (int)d.AtTarget;
        _nextTargets = string.Join(", ", d.NextTargets.Select(GoalMath.Plain));
        _nextStep = d.NextStep == 0 ? "" : GoalMath.Plain(d.NextStep);
        if (!_isNew) _parts[d.Type] = d.Parts;
        EditValues = new RelayCommand(OpenValues);
        LoadIcons();
        ShowParts();
    }

    static string UsualName(GoalType type) => type switch
    {
        GoalType.Followers => "Follower goal", GoalType.Subs => "Sub goal", GoalType.Tips => "Tip goal", GoalType.Counter => "Counter", _ => GoalLooks.Title(type) + " goal",
    };

    static decimal UsualTarget(GoalType type) => type switch { GoalType.Subs => 25, GoalType.Bits => 5000, GoalType.Charity => 500, GoalType.Combined => 3500, _ => 100 };

    public override string Title => _isNew ? "New goal" : "Edit goal";
    public override string OkText => _isNew ? "Make goal" : "Save";
    public override double Width => 660;
    public string? SavedId { get; private set; }
    public bool IsNew => _isNew;

    // ------------------------------------------------------------------ name and look

    public string Name { get => _name; set { if (Set(ref _name, value ?? "")) _named = true; } }
    public bool ShowLook { get => _showLook; set => Set(ref _showLook, value); }
    public RelayCommand ToggleLook => _toggleLook ??= new RelayCommand(() => ShowLook = !ShowLook);
    RelayCommand? _toggleLook;
    /// <summary>No icon picked means the picture of its type.</summary>
    public override IconImage IconImage => Icon.Length == 0 ? new IconImage("", GoalLooks.Glyph(_type), null) : base.IconImage;
    protected override IEnumerable<IconChoice> ExtraChoices() => [new IconChoice("", "The usual icon", new IconImage("", GoalLooks.Glyph(_type), null))];

    // ------------------------------------------------------------------ what it counts

    public IReadOnlyList<string> TypeNames { get; } = GoalLooks.Types.Select(GoalLooks.Title).ToList();
    public int TypeIndex
    {
        get => (int)_type;
        set
        {
            if (value < 0 || value == (int)_type) return;
            var usualColor = !_colored && Color.Equals(GoalLooks.Color(_type), StringComparison.OrdinalIgnoreCase);
            _type = (GoalType)value;
            if (!_named) { _name = UsualName(_type); Raise(nameof(Name)); }
            if (!_targeted) { _target = GoalMath.Plain(UsualTarget(_type)); Raise(nameof(Target)); }
            if (usualColor) Color = GoalLooks.Color(_type);
            LoadIcons();
            Raise(nameof(IconImage));
            Raise(nameof(TypeIndex));
            ShowParts();
        }
    }

    public string TypeHint => _type switch
    {
        GoalType.Counter => "Yours to use for anything, like deaths or pushups. The page's buttons and recipes move it.",
        GoalType.Combined => "Adds up several things. You decide what each one is worth.",
        GoalType.Tips => "Tips and Super Chats in one currency. Cuetra does not convert money.",
        GoalType.Charity => "Donations to your Twitch charity campaign.",
        _ => "",
    };
    public bool HasTypeHint => TypeHint.Length > 0;

    public bool CanTotal => _type is GoalType.Followers or GoalType.Subs or GoalType.Charity;
    public IReadOnlyList<string> CountNames { get; } = ["New ones since it starts", "Your channel's total"];
    public int CountIndex { get => _countIndex; set { if (value >= 0 && Set(ref _countIndex, value)) ShowParts(); } }
    bool IsTotal => CanTotal && _countIndex == 1;

    /// <summary>What it counts and what each is worth, as it is now. Changed in the values window.</summary>
    public List<GoalPart> Parts { get => _parts.TryGetValue(_type, out var p) ? p : _parts[_type] = GoalDefinition.UsualParts(_type); private set => _parts[_type] = value; }

    GoalDefinition Draft() => new() { Name = Name, Type = _type, ChannelTotal = IsTotal, Parts = Parts, Target = Math.Max(Number(Target) ?? 0, 0) };

    public RelayCommand EditValues { get; }
    public string ValuesText => _type is GoalType.Combined or GoalType.Subs && !IsTotal ? "Values..." : _type == GoalType.Tips ? "Platforms and currency..." : "Platforms...";
    public IReadOnlyList<GoalWorthRow> Worths => _type is GoalType.Combined or GoalType.Subs ? GoalWorth.Rows(Draft()) : [];

    /// <summary>Each platform and whether it works. A combined goal has too many, so the values window says it there.</summary>
    public IReadOnlyList<GoalSourceRow> Sources => (_type is GoalType.Combined or GoalType.Counter) ? new List<GoalSourceRow>()
        : Parts.SelectMany(p => _host.Goals.Lines(p.Kind, IsTotal).Where(l => p.Takes(l.Platform))).Select(l => new GoalSourceRow(l.Name, l.Status.Text, GoalLooks.Level(l.Status.Level), "")).ToList();

    void OpenValues()
    {
        var dialog = new GoalValuesDialog(_host.Goals, Draft(), counting: !_isNew && _type == _original.Type && IsTotal == _original.ChannelTotal);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        Parts = dialog.Result!;
        ShowParts();
    }

    public bool HasParts => _type != GoalType.Counter;

    void ShowParts()
    {
        foreach (var n in new[] { nameof(TypeHint), nameof(HasTypeHint), nameof(CanTotal), nameof(Parts), nameof(HasParts), nameof(Worths), nameof(Sources), nameof(ValuesText), nameof(CanReset), nameof(ShowStartAt), nameof(UnitHint), nameof(ResetHint) }) Raise(n);
        RaiseReset();
    }

    public string Target { get => _target; set { if (Set(ref _target, value ?? "")) _targeted = true; } }
    public string Unit { get => _unit; set => Set(ref _unit, value ?? ""); }
    /// <summary>The word used when Unit is empty.</summary>
    public string UnitHint => new GoalDefinition { Type = _type }.UnitText is { Length: > 0 } word ? word : _type == GoalType.Counter ? "like pushups" : "nothing";
    public string StartAt { get => _startAt; set => Set(ref _startAt, value ?? ""); }
    public bool ShowStartAt => _isNew && !IsTotal;

    // ------------------------------------------------------------------ starting over

    public bool CanReset => !IsTotal;
    public IReadOnlyList<string> EveryNames { get; } = ["Never", "Each stream", "Every day", "Every week", "Every month", "Every year"];
    public int EveryIndex { get => _every; set { if (value >= 0 && Set(ref _every, value)) RaiseReset(); } }
    GoalEvery Every => (GoalEvery)_every;
    public bool ShowTime => CanReset && Every is not (GoalEvery.Never or GoalEvery.Stream);
    public bool ShowWeek => CanReset && Every == GoalEvery.Week;
    public bool ShowDay => CanReset && Every is (GoalEvery.Month or GoalEvery.Year);
    public bool ShowMonth => CanReset && Every == GoalEvery.Year;
    public string At { get => _at; set { if (Set(ref _at, value ?? "")) Raise(nameof(ResetHint)); } }
    public IReadOnlyList<string> WeekNames { get; } = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    public int WeekIndex { get => _week; set { if (value >= 0 && Set(ref _week, value)) Raise(nameof(ResetHint)); } }
    public string Day { get => _day; set { if (Set(ref _day, value ?? "")) Raise(nameof(ResetHint)); } }
    public IReadOnlyList<string> MonthNames { get; } = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToList();
    public int MonthIndex { get => _month; set { if (value >= 0 && Set(ref _month, value)) Raise(nameof(ResetHint)); } }

    void RaiseReset()
    {
        foreach (var n in new[] { nameof(ShowTime), nameof(ShowWeek), nameof(ShowDay), nameof(ShowMonth), nameof(ResetHint) }) Raise(n);
    }

    public string ResetHint
    {
        get
        {
            if (!CanReset) return "A channel total has nothing to start over from.";
            if (Every == GoalEvery.Never) return "It counts until you reset it.";
            if (Every == GoalEvery.Stream) return "Starts at 0 when you go live. A stream that runs past midnight, or drops for under 30 minutes, stays one stream.";
            if (!GoalCalendar.TryTime(At, out _)) return "Type a time of day, like 4:00 AM.";
            var next = GoalCalendar.Next(BuildReset(), DateTime.Now)!.Value;
            return $"Next: {next.ToString("dddd, MMM d, h:mm tt", CultureInfo.InvariantCulture)}, this PC's time. If Cuetra is closed then, it catches up when it opens.";
        }
    }

    GoalReset BuildReset() => new()
    {
        Every = CanReset ? Every : GoalEvery.Never,
        At = At.Trim(),
        WeekStart = (DayOfWeek)((_week + 1) % 7),
        Day = int.TryParse(Day, out var day) ? Math.Clamp(day, 1, 31) : 1,
        Month = _month + 1,
    };

    // ------------------------------------------------------------------ at the target

    public IReadOnlyList<string> AfterNames { get; } = ["Stop", "Keep counting", "Go to the next target"];
    public int AfterIndex { get => _after; set { if (value >= 0 && Set(ref _after, value)) { Raise(nameof(ShowNext)); Raise(nameof(AfterHint)); } } }
    public bool ShowNext => _after == (int)GoalAfter.Next;
    public string AfterHint => (GoalAfter)_after switch
    {
        GoalAfter.Stop => "The goal is finished and stays at its target until it starts over.",
        GoalAfter.Keep => "It keeps going past 100%.",
        _ => "The count carries on toward the next one. The last box repeats after your list runs out.",
    };
    public string NextTargets { get => _nextTargets; set => Set(ref _nextTargets, value ?? ""); }
    public string NextStep { get => _nextStep; set => Set(ref _nextStep, value ?? ""); }

    // ------------------------------------------------------------------ saving

    /// <summary>12,500 or 12.5. Null when it is not a number.</summary>
    internal static decimal? Number(string? text) =>
        decimal.TryParse((text ?? "").Trim().TrimStart('$'), NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>200, 300, 500 or 1,000, 2,000: with spaces between them, a comma inside a number is part of it.</summary>
    static List<decimal> Targets(string text) => text.Trim()
        .Split(text.Trim().Any(c => char.IsWhiteSpace(c) || c == ';') ? [' ', ';', '\t', '\r', '\n'] : [','], StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t.Trim(',')).Where(t => t.Length > 0)
        .Select(t => Number(t) ?? throw new ArgumentException($"\"{t}\" is not a number. Type the next targets with commas between them, like 200, 300, 500.")).ToList();

    protected override bool TryAccept()
    {
        try
        {
            if (NormalizedColor() is not { } color) throw new ArgumentException("The color is not valid. Pick one, or type it like #4CC38A.");
            var d = _original.Copy();
            d.Name = Name;
            d.Type = _type;
            d.Icon = Icon.Length == 0 ? null : Icon;
            d.Color = color.Length == 0 || color.Equals(GoalLooks.Color(_type), StringComparison.OrdinalIgnoreCase) ? null : color;
            d.Target = Number(Target) ?? throw new ArgumentException($"\"{Target}\" is not a number. Type the target, like 100.");
            d.Unit = Unit;
            d.ChannelTotal = IsTotal;
            d.Parts = Parts;
            if (ShowTime && !GoalCalendar.TryTime(At, out _)) throw new ArgumentException($"\"{At}\" is not a time of day. Try 4:00 AM.");
            if (ShowDay && (!int.TryParse(Day, out var day) || day is < 1 or > 31)) throw new ArgumentException("The day of the month is 1 to 31.");
            d.Reset = BuildReset();
            if (!ShowTime) d.Reset.At = _original.Reset.At;
            d.AtTarget = (GoalAfter)_after;
            d.NextTargets = ShowNext ? Targets(NextTargets) : [];
            d.NextStep = !ShowNext || NextStep.Trim().Length == 0 ? 0 : Number(NextStep) ?? throw new ArgumentException($"\"{NextStep}\" is not a number. Type how much each later target goes up by.");
            // The old sub counter only makes sense for new Twitch subs, one for one.
            if (d.Type != GoalType.Subs || d.ChannelTotal) d.FollowsSubCounter = false;
            var start = ShowStartAt ? Number(StartAt) ?? throw new ArgumentException($"\"{StartAt}\" is not a number. Type where it starts, like 0.") : 0;
            if (start < 0) throw new ArgumentException("A goal starts at 0 or more.");
            SavedId = _host.Goals.Save(d, start);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
