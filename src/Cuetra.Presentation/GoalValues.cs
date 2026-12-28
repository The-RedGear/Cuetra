using System.Globalization;
using Cuetra.Core.Goals;

namespace Cuetra.Presentation;

/// <summary>What one thing adds to a goal, like "Tier 3 sub" and "+1,250".</summary>
public sealed record GoalWorthRow(string What, string Adds);

/// <summary>What everything is worth to a goal, in words.</summary>
public static class GoalWorth
{
    public static IReadOnlyList<GoalWorthRow> Rows(GoalDefinition d)
    {
        if (d.ChannelTotal) return [];
        var rows = new List<GoalWorthRow>();
        foreach (var p in d.Parts)
        {
            string Plus(decimal n) => "+" + GoalMath.Amount(n, d.Money);
            if (p.Kind == GoalKind.Subs) rows.AddRange(Subs(p));
            else rows.Add(p.Kind switch
            {
                GoalKind.Followers => new("Follower", Plus(p.Weight)),
                GoalKind.Bits => new(p.Per == 1 ? "1 bit" : $"{GoalMath.Amount(p.Per, null)} bits", Plus(p.Weight)),
                GoalKind.Tips => new($"{GoalMath.Amount(p.Per, p.Currency)} tip", Plus(p.Weight)),
                GoalKind.Charity => new($"{GoalMath.Amount(p.Per, null)} to charity", Plus(p.Weight)),
                _ => new("Reward", Plus(p.Weight)),
            });
        }
        return rows;
    }

    // New subs, resubs and gifts that are worth the same are said once.
    static IEnumerable<GoalWorthRow> Subs(GoalPart p)
    {
        var kinds = new[] { GoalSubKind.New, GoalSubKind.Resub, GoalSubKind.Gift }.Where(p.Counts).ToList();
        foreach (var group in kinds.GroupBy(k => k == GoalSubKind.Gift ? p.SubWorth(k) with { Prime = p.SubWorth(GoalSubKind.New).Prime } : p.SubWorth(k)))
        {
            var word = group.Count() == 3 ? "sub" : string.Join(" or ", group.Select(k => k switch { GoalSubKind.New => "new sub", GoalSubKind.Resub => "resub", _ => "gift sub" }));
            var prime = group.Any(k => k != GoalSubKind.Gift);
            string Plus(decimal n) => "+" + GoalMath.Amount(n, null);
            var t = group.Key;
            if (t.Tier1 == t.Tier2 && t.Tier1 == t.Tier3 && (!prime || t.Tier1 == t.Prime)) { yield return new($"Any {word}", Plus(t.Tier1)); continue; }
            yield return new($"Tier 1 {word}", Plus(t.Tier1));
            yield return new($"Tier 2 {word}", Plus(t.Tier2));
            yield return new($"Tier 3 {word}", Plus(t.Tier3));
            if (prime) yield return new($"Prime {word}", Plus(t.Prime));
        }
    }

    /// <summary>A few things worked out, like "A Tier 3 sub adds 1,250. 500 bits add 500. Together that is 1,750 of 3,500, or 50%."</summary>
    public static string Example(GoalDefinition d)
    {
        var lines = new List<string>();
        decimal sum = 0;
        void Say(string what, decimal n) { lines.Add($"{what} {GoalMath.Amount(n, d.Money)}."); sum += n; }
        foreach (var p in d.Parts)
            switch (p.Kind)
            {
                case GoalKind.Subs when new[] { GoalSubKind.New, GoalSubKind.Resub, GoalSubKind.Gift }.Cast<GoalSubKind?>().FirstOrDefault(k => p.Counts(k!.Value)) is { } kind:
                    var word = kind switch { GoalSubKind.New => "sub", GoalSubKind.Resub => "resub", _ => "gift sub" };
                    if (d.Type == GoalType.Subs) return $"A Tier 1 {word} adds {GoalMath.Amount(p.SubWorth(kind).Tier1, null)}. A Tier 3 {word} adds {GoalMath.Amount(p.SubWorth(kind).Tier3, null)}.";
                    Say($"A Tier 3 {word} adds", p.SubWorth(kind).Tier3);
                    break;
                case GoalKind.Bits: Say("500 bits add", p.Worth(500)); break;
                case GoalKind.Tips: Say($"A {GoalMath.Amount(5, p.Currency)} tip adds", p.Worth(5)); break;
                case GoalKind.Charity: Say("A donation of 5 adds", p.Worth(5)); break;
                case GoalKind.Followers: Say("A follower adds", p.Weight); break;
                case GoalKind.Rewards: Say("A reward adds", p.Weight); break;
            }
        if (lines.Count > 1) lines.Add($"Together that is {GoalMath.Amount(sum, null)} of {GoalMath.Amount(d.Target, null)}, or {GoalMath.Percent(sum, d.Target)}%.");
        return string.Join(" ", lines);
    }
}

/// <summary>One platform a goal can count, with a plain sentence about whether it works.</summary>
public sealed class GoalPlatformChoice : ObservableObject
{
    bool _on;

    public required string Platform { get; init; }
    public required string Name { get; init; }
    public required GoalSourceStatus Status { get; init; }
    public bool On { get => _on; set { if (Set(ref _on, value)) Raise(nameof(Ticked)); } }
    /// <summary>The switch: a platform that can never count is not on.</summary>
    public bool Ticked { get => _on && Possible; set => On = value; }
    public bool Possible => Status.Level != GoalSourceLevel.NotPossible;
    public string Text => Status.Text;
    public string Level => GoalLooks.Level(Status.Level);
}

/// <summary>New subs, resubs or gift subs: counted or not, and what each tier is worth.</summary>
public sealed class GoalSubRow : ObservableObject
{
    readonly string[] _worth;
    bool _on;

    public GoalSubRow(string title, bool on, GoalTiers worth, bool hasPrime)
    {
        Title = title;
        _on = on;
        HasPrime = hasPrime;
        _worth = Words(worth);
    }

    static string[] Words(GoalTiers t) => [GoalMath.Plain(t.Tier1), GoalMath.Plain(t.Tier2), GoalMath.Plain(t.Tier3), GoalMath.Plain(t.Prime)];

    public string Title { get; }
    /// <summary>Nobody can gift a Prime sub.</summary>
    public bool HasPrime { get; }
    /// <summary>Rows whose numbers go along with this one's for as long as they are the same.</summary>
    public IReadOnlyList<GoalSubRow> Followers { get; init; } = [];

    public bool On { get => _on; set => Set(ref _on, value); }
    public string Tier1 { get => _worth[0]; set => Put(0, value); }
    public string Tier2 { get => _worth[1]; set => Put(1, value); }
    public string Tier3 { get => _worth[2]; set => Put(2, value); }
    public string Prime { get => _worth[3]; set => Put(3, value); }

    void Put(int tier, string? value)
    {
        var (was, now) = (_worth[tier], value ?? "");
        if (was == now) return;
        foreach (var f in Followers.Where(f => f._worth[tier] == was)) f.Put(tier, now);
        _worth[tier] = now;
        Raise(tier switch { 0 => nameof(Tier1), 1 => nameof(Tier2), 2 => nameof(Tier3), _ => nameof(Prime) });
    }

    public void Fill(GoalTiers t) => (Tier1, Tier2, Tier3, Prime) = (GoalMath.Plain(t.Tier1), GoalMath.Plain(t.Tier2), GoalMath.Plain(t.Tier3), GoalMath.Plain(t.Prime));

    public GoalTiers Read()
    {
        decimal One(string text, string tier) => GoalEditorDialog.Number(text) ?? throw new ArgumentException($"{Title}: \"{text}\" is not a number for {tier}.");
        return new(One(Tier1, "Tier 1"), One(Tier2, "Tier 2"), One(Tier3, "Tier 3"), One(Prime, "Prime"));
    }
}

/// <summary>One thing a goal counts, as edited: on or off, what it is worth, and which platforms.</summary>
public sealed class GoalPartEdit : ObservableObject
{
    readonly GoalPart _original;
    readonly bool _combined, _total;
    readonly GoalSubRow? _new, _resub, _gift;
    bool _on, _powerUps;
    string _weight, _per, _currency;

    public GoalPartEdit(GoalService goals, GoalKind kind, GoalPart? part, bool combined, bool total)
    {
        Kind = kind;
        (_combined, _total) = (combined, total);
        _on = part is not null;
        var p = _original = part ?? GoalPart.Usual(kind, combined);
        (_weight, _per, _currency, _powerUps) = (GoalMath.Plain(p.Weight), GoalMath.Plain(p.Per), p.Currency, p.PowerUps);
        Platforms = goals.Lines(kind, total).Select(l => new GoalPlatformChoice { Platform = l.Platform, Name = l.Name, Status = l.Status, On = p.Takes(l.Platform) }).ToList();
        if (kind == GoalKind.Subs)
        {
            _resub = new("Resubs", p.Resubs, p.SubWorth(GoalSubKind.Resub), true);
            _gift = new("Gift subs", p.Gifts, p.SubWorth(GoalSubKind.Gift), false);
            _new = new("New subs", p.NewSubs, p.SubWorth(GoalSubKind.New), true) { Followers = [_resub, _gift] };
            SubRows = [_new, _resub, _gift];
        }
        foreach (var o in SubRows.Cast<ObservableObject>().Concat(Platforms)) o.PropertyChanged += (_, _) => Touch(nameof(Problem), nameof(Note));
    }

    /// <summary>Anything about it changed, so the worked example is worked out again.</summary>
    public event Action? Changed;

    void Touch(params string[] names)
    {
        foreach (var n in names) Raise(n);
        Changed?.Invoke();
    }

    public GoalKind Kind { get; }
    public string Title => Kind == GoalKind.Rewards ? "Rewards redeemed" : Kind.ToString();
    public string Glyph => Kind == GoalKind.Rewards ? Glyphs.Star : GoalLooks.Glyph(Enum.Parse<GoalType>(Kind.ToString()));

    /// <summary>Counted. Only a combined goal can leave a kind out.</summary>
    public bool On { get => _on; set { if (Set(ref _on, value)) Touch(nameof(Problem), nameof(ShowWeight), nameof(ShowPer), nameof(ShowUnit), nameof(ShowCurrency), nameof(ShowSubs), nameof(ShowChips), nameof(ShowPowerUps), nameof(Note)); } }
    public bool CanSwitch => _combined;

    public string Weight { get => _weight; set { if (Set(ref _weight, value ?? "")) Touch(); } }
    public string Per { get => _per; set { if (Set(ref _per, value ?? "")) Touch(); } }
    public string Unit => Kind switch { GoalKind.Bits => "bits", GoalKind.Charity => "donated", _ => "for each one" };
    public bool ShowWeight => _combined && _on && Kind != GoalKind.Subs;
    public bool ShowPer => ShowWeight && Kind is GoalKind.Bits or GoalKind.Tips or GoalKind.Charity;
    public bool ShowUnit => ShowWeight && Kind != GoalKind.Tips;

    public IReadOnlyList<GoalSubRow> SubRows { get; } = [];
    public bool ShowSubs => Kind == GoalKind.Subs && _on && !_total;

    public bool PowerUps { get => _powerUps; set { if (Set(ref _powerUps, value)) Touch(); } }
    public bool ShowPowerUps => Kind == GoalKind.Bits && _on;

    public static IReadOnlyList<string> Currencies { get; } = ["USD", "EUR", "GBP", "CAD", "AUD", "BRL", "MXN", "JPY"];
    public IReadOnlyList<string> CurrencyChoices => Currencies;
    public string Currency { get => _currency; set { if (Set(ref _currency, value ?? "")) Touch(); } }
    public bool ShowCurrency => Kind == GoalKind.Tips && _on;
    public string CurrencyTip => "The one currency that counts. Cuetra does not convert money, so others are left out and the page says how many.";
    /// <summary>A tip goal shows money, so in another currency its count means nothing.</summary>
    internal bool StartsOver => !_combined && Kind == GoalKind.Tips && !_currency.Trim().Equals(_original.Currency, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<GoalPlatformChoice> Platforms { get; }
    /// <summary>In a combined goal, platforms are small switches, and only when there is more than one to pick.</summary>
    public bool ShowChips => _combined && _on && Platforms.Count(p => p.Possible) > 1;
    public IReadOnlyList<GoalPlatformChoice> Chips => Platforms.Where(p => p.Possible).ToList();
    /// <summary>In any other goal, each platform has its own line that says whether it works.</summary>
    public bool ShowLines => !_combined;
    public string? Note => ShowSubs && Platforms.Any(p => p is { Platform: "youtube", Ticked: true }) ? "YouTube memberships have no tiers, so they count as Tier 1." : null;

    /// <summary>In a combined goal: why nothing counts here right now. Null when something does.</summary>
    public string? Problem => !_combined || !_on || Platforms.Any(p => p is { Ticked: true, Level: "ok" }) ? null
        : Platforms.FirstOrDefault(p => p is { Ticked: true, Level: "warn" })?.Text ?? "Pick a platform.";

    /// <summary>Puts the numbers back to the usual ones. Switches, platforms and the currency stay.</summary>
    public void Restore(GoalPart usual)
    {
        (Weight, Per) = (GoalMath.Plain(usual.Weight), GoalMath.Plain(usual.Per));
        foreach (var row in SubRows) row.Fill(usual.SubWorth(GoalSubKind.New));
    }

    /// <summary>The part as edited. Throws with what to fix.</summary>
    public GoalPart Build()
    {
        decimal Read(string text, string what) => GoalEditorDialog.Number(text) ?? throw new ArgumentException($"{Title}: \"{text}\" is not a number for {what}.");
        var part = new GoalPart { Kind = Kind, PowerUps = PowerUps, Currency = Currency.Trim().ToUpperInvariant() };
        if (_combined && Kind != GoalKind.Subs)
        {
            part.Weight = Read(Weight, "what it adds");
            part.Per = Read(Per, "\"for every\"");
            if (part.Per <= 0) throw new ArgumentException($"{Title}: \"for every\" is a number above 0.");
        }
        if (_new is not null)
        {
            (part.NewSubs, part.Resubs, part.Gifts) = (_new.On, _resub!.On, _gift!.On);
            var worth = _new.Read();
            (part.Tier1, part.Tier2, part.Tier3, part.Prime) = (worth.Tier1, worth.Tier2, worth.Tier3, worth.Prime);
            part.ResubWorth = _resub.Read() is var r && r == worth ? null : r;
            part.GiftWorth = _gift.Read() is var g && g with { Prime = worth.Prime } == worth ? null : g;
        }
        // Everything ticked is saved as "all", so a platform added later counts without another visit here.
        var picked = Platforms.Where(p => p.On).Select(p => p.Platform).ToList();
        if (picked.Count < Platforms.Count)
        {
            // A platform saved earlier that is not here now stays picked.
            if (_original.Platforms is { } saved) picked.AddRange(saved.Where(s => Platforms.All(p => !p.Platform.Equals(s, StringComparison.OrdinalIgnoreCase))));
            if (!Platforms.Any(p => p.Ticked) && picked.Count == Platforms.Count(p => p.On)) throw new ArgumentException($"{Title}: pick at least one platform to count.");
            part.Platforms = picked;
        }
        return part;
    }
}

/// <summary>
/// What everything is worth to one goal: every source it can count, on or off, with its value. The one place for it,
/// opened from the goal's panel, its menu and the goal editor.
/// </summary>
public sealed class GoalValuesDialog : DialogViewModel
{
    readonly GoalDefinition _goal;
    readonly Action<List<GoalPart>>? _save;
    readonly bool _counting;

    /// <param name="save">Saves the values at once. Null for a goal still being edited, which reads Result.</param>
    /// <param name="counting">The goal exists, so say what happens to what it already counted.</param>
    public GoalValuesDialog(GoalService goals, GoalDefinition goal, Action<List<GoalPart>>? save = null, bool counting = false)
    {
        _goal = goal.Copy();
        _save = save;
        _counting = counting;
        var combined = goal.Type == GoalType.Combined;
        var kinds = combined ? Enum.GetValues<GoalKind>() : [Enum.Parse<GoalKind>(goal.Type.ToString())];
        Parts = kinds.Select(k => new GoalPartEdit(goals, k, goal.Parts.FirstOrDefault(p => p.Kind == k), combined, goal.ChannelTotal)).ToList();
        foreach (var p in Parts) p.Changed += () => { Raise(nameof(Example)); Raise(nameof(KeepNote)); Error = null; };
        Restore = new RelayCommand(() => { foreach (var p in Parts) p.Restore(GoalPart.Usual(p.Kind, combined)); });
        TwitchPoints = new RelayCommand(() => { foreach (var p in Parts) p.Restore(new GoalPart { Kind = p.Kind, Tier1 = 1, Tier2 = 2, Tier3 = 6, Prime = 1 }); });
    }

    public override string Title => $"{(HasValues ? "Values" : "What counts")}{(_goal.Name.Trim() is { Length: > 0 } name ? ": " + name : "")}";
    public override double Width => 640;

    public IReadOnlyList<GoalPartEdit> Parts { get; }
    public List<GoalPart>? Result { get; private set; }

    /// <summary>There are numbers to change: a combined goal, or a goal for new subs.</summary>
    public bool HasValues => _goal.Type is GoalType.Combined or GoalType.Subs && !_goal.ChannelTotal;
    public string Intro => _goal.ChannelTotal ? "This goal shows your channel's total, where everyone counts once. Pick which platforms are in it."
        : _goal.Type switch
        {
            GoalType.Combined => "Turn on what counts, and set how many points each one adds.",
            GoalType.Subs => "Set how much each sub adds.",
            GoalType.Tips or GoalType.Charity => "This goal shows money, so each one adds its own amount. To give money points, make a Combined goal.",
            _ => "Each one adds 1. To give it points beside other things, make a Combined goal.",
        };

    public RelayCommand Restore { get; }
    public RelayCommand TwitchPoints { get; }
    public bool HasTwitchPoints => HasValues && _goal.Type == GoalType.Subs;

    /// <summary>The values worked out on a few examples, as they are typed.</summary>
    public string Example
    {
        get
        {
            if (_goal.ChannelTotal) return "";
            try
            {
                var d = _goal.Copy();
                d.Parts = Build();
                return d.Parts.Count == 0 ? "Nothing is turned on, so nothing would move this goal." : GoalWorth.Example(d);
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException) { return ex.Message; }
        }
    }

    public string? KeepNote => !_counting || _goal.ChannelTotal ? null
        : Parts.Any(p => p.StartsOver) ? "Another currency starts this goal over at 0. What it got to stays in its history."
        : "What was already counted stays as it is. Changes count from now on.";

    List<GoalPart> Build() => Parts.Where(p => p.On || !p.CanSwitch).Select(p => p.Build()).ToList();

    protected override bool TryAccept()
    {
        try
        {
            var parts = Build();
            // The same checks as saving, also when the goal itself is saved later.
            var d = _goal.Copy();
            d.Parts = parts;
            GoalService.CheckParts(d);
            _save?.Invoke(parts);
            Result = parts;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
