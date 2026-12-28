using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>One platform a goal can count, with a plain sentence about whether it works.</summary>
public sealed class GoalPlatformChoice : ObservableObject
{
    bool _on;
    string _text = "", _level = "idle";
    bool _possible = true;

    public required string Platform { get; init; }
    public required string Name { get; init; }
    /// <summary>What was picked. Kept while the platform cannot count, so switching back keeps it.</summary>
    public bool On { get => _on; set { if (Set(ref _on, value)) Raise(nameof(Ticked)); } }
    /// <summary>The checkbox: a platform that can never count is not ticked.</summary>
    public bool Ticked { get => _on && _possible; set => On = value; }
    public bool Possible { get => _possible; private set { if (Set(ref _possible, value)) Raise(nameof(Ticked)); } }
    public string Text { get => _text; private set => Set(ref _text, value); }
    public string Level { get => _level; private set => Set(ref _level, value); }

    public void Show(GoalSourceStatus status)
    {
        Text = status.Text;
        Level = GoalLooks.Level(status.Level);
        Possible = status.Level != GoalSourceLevel.NotPossible;
    }
}

/// <summary>One thing a goal counts, as edited: which platforms, what is included and what each is worth.</summary>
public sealed class GoalPartEdit : ObservableObject
{
    static readonly ChatHeaderSettings Usual = new();
    readonly GoalService _goals;
    readonly GoalPart _original;
    readonly bool _fresh;
    bool _on, _weighted, _total, _tiers, _shown;
    string _weight, _tier1, _tier2, _tier3, _prime, _currency;

    public GoalPartEdit(GoalService goals, GoalKind kind, GoalPart? part)
    {
        _goals = goals;
        Kind = kind;
        _on = part is not null;
        _fresh = part is null;
        var p = _original = part ?? Suggested(kind);
        _weight = GoalMath.Plain(p.Weight);
        (_tier1, _tier2, _tier3, _prime) = (GoalMath.Plain(p.Tier1), GoalMath.Plain(p.Tier2), GoalMath.Plain(p.Tier3), GoalMath.Plain(p.Prime));
        _tiers = p.Tier1 != p.Tier2 || p.Tier1 != p.Tier3 || p.Tier1 != p.Prime || p.Tier1 != 1;
        (NewSubs, Resubs, Gifts, PowerUps, _currency) = (p.NewSubs, p.Resubs, p.Gifts, p.PowerUps, p.Currency);
        Platforms = goals.Lines(kind, false).Select(l => new GoalPlatformChoice { Platform = l.Platform, Name = l.Name, On = p.Takes(l.Platform) }).ToList();
        foreach (var c in Platforms) c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GoalPlatformChoice.Ticked)) Raise(nameof(Problem)); };
        Show(false, false);
    }

    // What the Chat window's combined goal has always used, for a combined goal that starts from nothing.
    static GoalPart Suggested(GoalKind kind) => kind switch
    {
        GoalKind.Subs => new GoalPart { Kind = kind, Tier1 = Usual.Tier1Sub, Tier2 = Usual.Tier2Sub, Tier3 = Usual.Tier3Sub, Prime = Usual.PrimeSub },
        GoalKind.Tips => new GoalPart { Kind = kind, Weight = Usual.DollarPoints },
        GoalKind.Charity => new GoalPart { Kind = kind, Weight = Usual.DollarPoints },
        GoalKind.Followers => new GoalPart { Kind = kind, Weight = 50 },
        GoalKind.Rewards => new GoalPart { Kind = kind, Weight = Usual.RewardPoints },
        _ => new GoalPart { Kind = kind },
    };

    public GoalKind Kind { get; }
    public string Title => Kind switch { GoalKind.Rewards => "Rewards redeemed", GoalKind.Tips => "Tips", _ => Kind.ToString() };
    public string Glyph => Kind == GoalKind.Rewards ? Glyphs.Star : GoalLooks.Glyph(Enum.Parse<GoalType>(Kind.ToString()));
    public bool IsSubs => Kind == GoalKind.Subs;
    public bool IsBits => Kind == GoalKind.Bits;
    public bool IsTips => Kind == GoalKind.Tips;
    /// <summary>"each is worth": per follower, per bit, per dollar.</summary>
    public string WeightLabel => Kind switch
    {
        GoalKind.Followers => "points a follower", GoalKind.Bits => "points a bit", GoalKind.Tips => "points for each 1.00", GoalKind.Charity => "points for each 1.00", _ => "points each",
    };

    /// <summary>Counted, in a combined goal.</summary>
    public bool On { get => _on; set { if (Set(ref _on, value)) RaiseShown(); } }
    public string Weight { get => _weight; set => Set(ref _weight, value ?? ""); }
    /// <summary>Subs have a value for each tier instead of one for all.</summary>
    public bool ShowWeight => _weighted && !IsSubs && On;
    public bool IsWeighted => _weighted;
    public bool ShowBody => _on || !_weighted;
    /// <summary>The platform lines with their sentences. In a combined goal they are chips, and only problems get a sentence.</summary>
    public bool ShowLines => !_weighted;
    public bool ShowSubOptions => IsSubs && !_total && ShowBody;
    public bool ShowTiers => ShowSubOptions && (_weighted || _tiers);
    public bool ShowTierSwitch => ShowSubOptions && !_weighted;
    public bool ShowBitOptions => IsBits && ShowBody;
    public bool ShowTipOptions => IsTips && ShowBody;

    public bool NewSubs { get; set; }
    public bool Resubs { get; set; }
    public bool Gifts { get; set; }
    public bool PowerUps { get; set; }
    /// <summary>Tier 1, 2, 3 and Prime are worth different amounts.</summary>
    public bool Tiers
    {
        get => _tiers;
        set
        {
            if (!Set(ref _tiers, value)) return;
            // The numbers Twitch itself uses for sub points, a good start to change.
            if (value && _tier1 == _tier2 && _tier1 == _tier3) (Tier1, Tier2, Tier3, Prime) = ("1", "2", "6", "1");
            RaiseShown();
        }
    }
    public string Tier1 { get => _tier1; set => Set(ref _tier1, value ?? ""); }
    public string Tier2 { get => _tier2; set => Set(ref _tier2, value ?? ""); }
    public string Tier3 { get => _tier3; set => Set(ref _tier3, value ?? ""); }
    public string Prime { get => _prime; set => Set(ref _prime, value ?? ""); }

    public static IReadOnlyList<string> Currencies { get; } = ["USD", "EUR", "GBP", "CAD", "AUD", "BRL", "MXN", "JPY"];
    public IReadOnlyList<string> CurrencyChoices => Currencies;
    public string Currency { get => _currency; set { if (Set(ref _currency, value ?? "")) Raise(nameof(CurrencyHint)); } }
    public string CurrencyHint => _fresh || _weighted || IsNewGoal || Currency.Trim().Equals(_original.Currency, StringComparison.OrdinalIgnoreCase)
        ? "Others are left out, and the page says how many." : "Another currency starts this goal over at 0. What it got to stays in its history.";
    /// <summary>Nothing was counted yet, so there is nothing to start over.</summary>
    public bool IsNewGoal { get; init; }


    public IReadOnlyList<GoalPlatformChoice> Platforms { get; }

    /// <summary>In a combined goal: why nothing counts here right now. Null when something does.</summary>
    public string? Problem => !_weighted || !_on || Platforms.Any(p => p is { Ticked: true, Level: "ok" }) ? null
        : Platforms.FirstOrDefault(p => p is { Ticked: true, Level: "warn" })?.Text ?? Platforms.FirstOrDefault(p => !p.Possible)?.Text ?? "Pick a platform.";

    /// <summary>Set by the editor: inside a combined goal, or a channel total.</summary>
    public void Show(bool weighted, bool total)
    {
        // Until it is part of the goal, its worth follows the type: points in a combined goal, one for one alone.
        if (_fresh && IsSubs && (weighted != _weighted || !_shown))
        {
            var p = weighted ? Suggested(Kind) : new GoalPart();
            (Tier1, Tier2, Tier3, Prime) = (GoalMath.Plain(p.Tier1), GoalMath.Plain(p.Tier2), GoalMath.Plain(p.Tier3), GoalMath.Plain(p.Prime));
            _tiers = false;
            Raise(nameof(Tiers));
        }
        _shown = true;
        (_weighted, _total) = (weighted, total);
        foreach (var line in _goals.Lines(Kind, total))
            Platforms.FirstOrDefault(p => p.Platform == line.Platform)?.Show(line.Status);
        RaiseShown();
    }

    void RaiseShown()
    {
        foreach (var n in new[]
        {
            nameof(ShowWeight), nameof(IsWeighted), nameof(ShowBody), nameof(ShowLines), nameof(ShowSubOptions), nameof(ShowTiers), nameof(ShowTierSwitch), nameof(ShowBitOptions), nameof(ShowTipOptions), nameof(Problem),
        }) Raise(n);
    }

    /// <summary>The part as edited. Throws with what to fix.</summary>
    public GoalPart Build()
    {
        decimal Worth(string text, string what) => GoalEditorDialog.Number(text) ?? throw new ArgumentException($"{Title}: \"{text}\" is not a number for {what}.");
        var part = new GoalPart
        {
            Kind = Kind, Weight = _weighted && !IsSubs ? Worth(Weight, "what each is worth") : 1,
            NewSubs = NewSubs, Resubs = Resubs, Gifts = Gifts, PowerUps = PowerUps,
            Currency = Currency.Trim(),
        };
        if (IsSubs && (_weighted || _tiers))
            (part.Tier1, part.Tier2, part.Tier3, part.Prime) = (Worth(Tier1, "Tier 1"), Worth(Tier2, "Tier 2"), Worth(Tier3, "Tier 3"), Worth(Prime, "Prime"));
        // Everything ticked is saved as "all", so a tip service added later counts without another visit here.
        var picked = Platforms.Where(p => p.On).Select(p => p.Platform).ToList();
        if (picked.Count < Platforms.Count)
        {
            // A platform saved earlier that is not here now, like a tip service that is signed out, stays picked.
            if (_original.Platforms is { } saved) picked.AddRange(saved.Where(s => Platforms.All(p => !p.Platform.Equals(s, StringComparison.OrdinalIgnoreCase))));
            if (!Platforms.Any(p => p.Ticked) && picked.Count == Platforms.Count(p => p.On)) throw new ArgumentException($"{Title}: pick at least one platform to count.");
            part.Platforms = picked;
        }
        return part;
    }
}

/// <summary>New goal and Edit goal: what it counts, its target, when it starts over and what happens at the target.</summary>
public sealed class GoalEditorDialog : IconColorDialog
{
    readonly ShowHost _host;
    readonly GoalDefinition _original;
    readonly bool _isNew;
    readonly List<GoalPartEdit> _parts;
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
        _parts = Enum.GetValues<GoalKind>().Select(k => new GoalPartEdit(host.Goals, k, d.Parts.FirstOrDefault(p => p.Kind == k)) { IsNewGoal = _isNew }).ToList();
        if (_isNew) foreach (var p in _parts) p.On = p.Kind is GoalKind.Subs or GoalKind.Bits or GoalKind.Tips;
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

    /// <summary>What it counts: every kind for a combined goal, else the one its type is about.</summary>
    public IReadOnlyList<GoalPartEdit> Parts => _type switch
    {
        GoalType.Counter => [],
        GoalType.Combined => _parts,
        _ => _parts.Where(p => p.Kind.ToString() == _type.ToString()).ToList(),
    };
    public bool HasParts => _type != GoalType.Counter;

    void ShowParts()
    {
        foreach (var p in _parts) p.Show(_type == GoalType.Combined, IsTotal);
        foreach (var n in new[] { nameof(TypeHint), nameof(HasTypeHint), nameof(CanTotal), nameof(Parts), nameof(HasParts), nameof(CanReset), nameof(ShowStartAt), nameof(UnitHint), nameof(ResetHint) }) Raise(n);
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
            d.Parts = Parts.Where(p => _type != GoalType.Combined || p.On).Select(p => p.Build()).ToList();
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
