using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>The three colors of rule tiles: about the event, about who set it off, about when and how often.</summary>
public enum RuleTint { Event, Who, When }

/// <summary>A rule the Add a rule list offers.</summary>
public sealed record RuleOption(string Id, string Title, string Description, string Glyph, RuleTint Tint, string Group);

/// <summary>One day in the Days rule.</summary>
public sealed class DayChip : ObservableObject
{
    readonly Action _changed;
    bool _on;

    public DayChip(DayOfWeek day, bool on, Action changed) { Day = day; _on = on; _changed = changed; }

    public DayOfWeek Day { get; }
    public string Short => Day.ToString()[..3];
    public bool IsOn { get => _on; set { if (Set(ref _on, value)) _changed(); } }
}

/// <summary>
/// One rule in the trigger window: a single line with its tile, its few settings and a remove button.
/// Each kind is its own class so the window can give it its own layout.
/// </summary>
public abstract class RuleRow : ObservableObject
{
    protected RuleRow(RuleOption option) => Option = option;

    public RuleOption Option { get; }
    public string Title => Option.Title;
    public string Glyph => Option.Glyph;
    public RuleTint Tint => Option.Tint;
    public RelayCommand Remove { get; internal set; } = new(() => { });

    /// <summary>Set by the rule list: raised on every change, so the read-back sentence follows.</summary>
    internal Action? Changed { get; set; }

    protected bool Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!Set(ref field, value, name)) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>What it adds to the sentence, like "with 100 bits or more". Null adds nothing.</summary>
    public abstract string? Phrase { get; }

    /// <summary>Writes it onto the trigger being saved. False with a message saying what to fix.</summary>
    public virtual bool Apply(Trigger t, out string? error) { error = null; return true; }

    /// <summary>Called when it is taken off, to undo what it set.</summary>
    public virtual void Cleared() { }

    protected static string Plain(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
}

// ---- Rules that keep their own settings

public sealed class AmountRule : RuleRow
{
    public static readonly IReadOnlyList<string> Compares = new[] { "at least", "at most", "between" };
    string _compare = Compares[0], _value = "", _value2 = "";
    TriggerNumber? _number;

    public AmountRule(RuleOption o, IReadOnlyList<TriggerNumber> numbers, Trigger t) : base(o)
    {
        Numbers = numbers;
        _number = numbers.FirstOrDefault(n => n.Variable.Equals(t.Amount ?? "", StringComparison.OrdinalIgnoreCase)) ?? numbers.FirstOrDefault();
        (_compare, _value, _value2) = (t.AtLeast, t.AtMost) switch
        {
            ({ } a, { } b) => (Compares[2], Plain(a), Plain(b)),
            (null, { } b) => (Compares[1], Plain(b), ""),
            ({ } a, null) => (Compares[0], Plain(a), ""),
            _ => (Compares[0], "", ""),
        };
    }

    public IReadOnlyList<TriggerNumber> Numbers { get; }
    public bool PicksNumber => Numbers.Count > 1;
    public TriggerNumber? Number { get => _number; set => Edit(ref _number, value); }
    public string Compare { get => _compare; set { if (Edit(ref _compare, value)) Raise(nameof(IsBetween)); } }
    public bool IsBetween => Compare == Compares[2];
    public string Value { get => _value; set => Edit(ref _value, value); }
    public string Value2 { get => _value2; set => Edit(ref _value2, value); }

    string Label => (Number?.Label ?? "amount").ToLowerInvariant();

    public override string? Phrase => (Compare, Value.Trim(), Value2.Trim()) switch
    {
        (_, "", _) => null,
        ("at most", var v, _) => $"with up to {v} {Label}",
        ("between", var v, { Length: > 0 } w) => $"with {v} to {w} {Label}",
        (_, var v, _) => $"with {v} {Label} or more",
    };

    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (!Num(Value, out var a) || IsBetween && !Num(Value2, out _)) { error = $"{Number?.Label ?? "Amount"}: type a number, like 100."; return false; }
        Num(Value2, out var b);
        if (a is null || IsBetween && b is null) { error = $"{Number?.Label ?? "Amount"}: type the number, or take the rule off."; return false; }
        t.Amount = Number?.Variable;
        (t.AtLeast, t.AtMost) = Compare switch
        {
            "at most" => ((double?)null, a),
            "between" => (Math.Min(a.Value, b!.Value), Math.Max(a.Value, b.Value)),
            _ => (a, (double?)null),
        };
        return true;
    }

    static bool Num(string text, out double? value)
    {
        value = null;
        if (text.Trim().Length == 0) return true;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0) return false;
        value = v;
        return true;
    }
}

/// <summary>Sub triggers: only some tiers.</summary>
public sealed class TierRule : RuleRow
{
    public sealed class Chip : ObservableObject
    {
        readonly Action _changed;
        bool _on;
        public Chip(string code, bool on, Action changed) { Code = code; _on = on; _changed = changed; }
        public string Code { get; }
        public string Name => TriggerFilters.TierName(Code);
        public bool IsOn { get => _on; set { if (Set(ref _on, value)) _changed(); } }
    }

    public TierRule(RuleOption o, Trigger t) : base(o)
    {
        var have = t.Tiers is { Count: > 0 } x ? x : new List<string> { "1" };
        Tiers = new[] { "1", "2", "3", "prime" }.Select(c => new Chip(c, have.Contains(c, StringComparer.OrdinalIgnoreCase), () => Changed?.Invoke())).ToList();
    }

    public IReadOnlyList<Chip> Tiers { get; }
    public override string? Phrase => Tiers.Where(c => c.IsOn).Select(c => c.Name).ToList() is { Count: > 0 and < 4 } on ? "at " + RuleSentence.Join(on, "or") : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        var on = Tiers.Where(c => c.IsOn).Select(c => c.Code).ToList();
        if (on.Count == 0) { error = "Tier: pick at least one, or take the rule off."; return false; }
        t.Tiers = on.Count < 4 ? on : null;
        return true;
    }
}

public sealed class FirstTimeRule : RuleRow
{
    public static readonly IReadOnlyList<string> Scopes = new[] { "this stream", "ever" };
    string _scope;
    public FirstTimeRule(RuleOption o, Trigger t) : base(o) => _scope = t.FirstTime == "ever" ? Scopes[1] : Scopes[0];
    public string Scope { get => _scope; set => Edit(ref _scope, value); }
    public override string? Phrase => Scope == Scopes[1] ? "only each viewer's first time ever" : "only each viewer's first time this stream";
    public override bool Apply(Trigger t, out string? error) { error = null; t.FirstTime = Scope == Scopes[1] ? "ever" : "stream"; return true; }
}

public sealed class ChanceRule : RuleRow
{
    string _percent;
    public ChanceRule(RuleOption o, Trigger t) : base(o) => _percent = t.Chance?.ToString(CultureInfo.InvariantCulture) ?? "50";
    public string Percent { get => _percent; set => Edit(ref _percent, value); }
    public override string? Phrase => Percent.Trim().TrimEnd('%') is { Length: > 0 } p ? $"{p}% of the time" : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (!int.TryParse(Percent.Trim().TrimEnd('%').Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 99)
        { error = "Chance: type a percent from 1 to 99, like 25."; return false; }
        t.Chance = p;
        return true;
    }
}

public sealed class EveryNthRule : RuleRow
{
    string _nth;
    public EveryNthRule(RuleOption o, Trigger t) : base(o) => _nth = t.EveryNth?.ToString(CultureInfo.InvariantCulture) ?? "10";
    public string Nth { get => _nth; set => Edit(ref _nth, value); }
    public override string? Phrase => int.TryParse(Nth.Trim(), out var n) && n > 1 ? $"every {Ordinal(n)} time" : null;
    static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (!int.TryParse(Nth.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 2)
        { error = "Every Nth time: type 2 or more, like 10 for every 10th time."; return false; }
        t.EveryNth = n;
        return true;
    }
}

public sealed class HoursRule : RuleRow
{
    string _from, _to;
    public HoursRule(RuleOption o, Trigger t) : base(o) { _from = t.FromTime ?? "18:00"; _to = t.ToTime ?? "23:00"; }
    public string From { get => _from; set => Edit(ref _from, value); }
    public string To { get => _to; set => Edit(ref _to, value); }
    public override string? Phrase => From.Trim().Length > 0 && To.Trim().Length > 0 ? $"from {From.Trim()} to {To.Trim()}" : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (!TriggerFilters.TryTime(From, out var a) || !TriggerFilters.TryTime(To, out var b) || a == b)
        { error = "Hours: type two different times on a 24 hour clock, like 18:00 and 23:30."; return false; }
        (t.FromTime, t.ToTime) = (From.Trim(), To.Trim());
        return true;
    }
}

public sealed class DaysRule : RuleRow
{
    public DaysRule(RuleOption o, Trigger t) : base(o)
    {
        var days = t.Days ?? new();
        Days = TriggerFilters.Week.Select(d => new DayChip(d, days.Contains(d.ToString(), StringComparer.OrdinalIgnoreCase), () => Changed?.Invoke())).ToList();
    }
    public IReadOnlyList<DayChip> Days { get; }
    public override string? Phrase => Days.Where(d => d.IsOn).Select(d => d.Short).ToList() is { Count: > 0 and < 7 } on ? "on " + RuleSentence.Join(on) : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        var on = Days.Where(d => d.IsOn).Select(d => d.Day.ToString()).ToList();
        if (on.Count == 0) { error = "Days: pick at least one day, or take the rule off."; return false; }
        t.Days = on.Count < 7 ? on : null;
        return true;
    }
}

public sealed class GroupsRule : RuleRow
{
    readonly bool _skip;
    string _groups;
    public GroupsRule(RuleOption o, Trigger t, bool skip, IReadOnlyList<string> choices) : base(o)
    {
        _skip = skip;
        Choices = choices;
        _groups = string.Join(", ", (skip ? t.SkipGroups : t.InGroups) ?? new());
    }
    public IReadOnlyList<string> Choices { get; }
    public string Groups { get => _groups; set => Edit(ref _groups, value); }
    public string? AddGroup
    {
        get => null;
        set
        {
            if (value?.Trim() is not { Length: > 0 } g) return;
            var have = List();
            if (!have.Contains(g, StringComparer.OrdinalIgnoreCase)) have.Add(g);
            Groups = string.Join(", ", have);
            Raise();
        }
    }
    List<string> List() => Groups.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    public override string? Phrase => List() is { Count: > 0 } g ? (_skip ? "not from " : "only from ") + RuleSentence.Join(g, "or") : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (List() is not { Count: > 0 } g) { error = $"{Title}: pick a group, or take the rule off."; return false; }
        if (_skip) t.SkipGroups = g; else t.InGroups = g;
        return true;
    }
}

public sealed class LiveRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public LiveRule(RuleOption o, TriggerEditorDialog d) : base(o) { _d = d; d.OnlyLive = true; }
    public override string? Phrase => "while you are live";
    public override void Cleared() => _d.OnlyLive = false;
}

/// <summary>The block list: not while a recipe, a category, any other recipe or the alert overlay is going. Skip it, or wait.</summary>
public sealed class NotWhileRule : RuleRow
{
    public static readonly IReadOnlyList<string> Modes = new[] { "skip it", "wait until it ends" };

    /// <summary>One thing on the list, or one the Add box offers.</summary>
    public sealed record Choice(string Entry, string Label);

    /// <summary>One thing on the list, with its remove button.</summary>
    public sealed class Item
    {
        public Item(Choice choice, Action<Item> remove) { Choice = choice; Remove = new RelayCommand(() => remove(this)); }
        public Choice Choice { get; }
        public string Label => Choice.Label;
        public RelayCommand Remove { get; }
    }

    string _mode;

    public NotWhileRule(RuleOption o, Trigger t, IReadOnlyList<KeyValuePair<string, string>> recipes, IReadOnlyList<string> categories) : base(o)
    {
        var all = new List<Choice>
        {
            new(TriggerBlocks.Any, "Any other recipe"),
            new(TriggerBlocks.Alert, "The alert overlay"),
        };
        all.AddRange(categories.Select(c => new Choice(TriggerBlocks.ForCategory(c), "Category: " + c)));
        all.AddRange(recipes.Select(r => new Choice(TriggerBlocks.ForRecipe(r.Key), r.Value)));
        _all = all;
        foreach (var entry in t.NotWhile ?? new())
            Items.Add(new Item(all.FirstOrDefault(c => c.Entry.Equals(entry.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Unknown(entry), Take));
        _mode = t.NotWhileWait ? Modes[1] : Modes[0];
    }

    readonly IReadOnlyList<Choice> _all;

    static Choice Unknown(string entry) => entry.StartsWith(TriggerBlocks.CategoryPrefix, StringComparison.OrdinalIgnoreCase)
        ? new(entry, "Category: " + entry[TriggerBlocks.CategoryPrefix.Length..])
        : new(entry, entry.StartsWith(TriggerBlocks.RecipePrefix, StringComparison.OrdinalIgnoreCase) ? "A deleted recipe" : entry);

    public ObservableCollection<Item> Items { get; } = new();

    /// <summary>What the Add box lists: what is not on the list yet.</summary>
    public IReadOnlyList<Choice> Choices => _all.Where(c => Items.All(i => !i.Choice.Entry.Equals(c.Entry, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Picking one in the Add box puts it on the list.</summary>
    public Choice? AddChoice
    {
        get => null;
        set
        {
            if (value is null || Items.Any(i => i.Choice.Entry == value.Entry)) return;
            Items.Add(new Item(value, Take));
            Raise();
            Raise(nameof(Choices));
            Changed?.Invoke();
        }
    }

    void Take(Item item)
    {
        Items.Remove(item);
        Raise(nameof(Choices));
        Changed?.Invoke();
    }

    public string Mode { get => _mode; set => Edit(ref _mode, value); }
    public bool Waits => Mode == Modes[1];

    public override string? Phrase => Items.Count == 0 ? null
        : "not while " + RuleSentence.Join(Items.Select(i => i.Choice.Entry switch
        {
            TriggerBlocks.Any => "another recipe runs",
            TriggerBlocks.Alert => "the alert overlay shows",
            var e when e.StartsWith(TriggerBlocks.CategoryPrefix, StringComparison.OrdinalIgnoreCase) => "a recipe in " + e[TriggerBlocks.CategoryPrefix.Length..] + " runs",
            _ => i.Label + " runs",
        }).ToList(), "or") + (Waits ? " (it waits)" : "");

    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (Items.Count == 0) { error = "Not while: pick what it waits for, or take the rule off."; return false; }
        t.NotWhile = Items.Select(i => i.Choice.Entry).ToList();
        t.NotWhileWait = Waits;
        return true;
    }
}

// ---- Rules that show settings the trigger window already keeps

public sealed class MessageRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public MessageRule(RuleOption o, TriggerEditorDialog d) : base(o) => _d = d;
    public string Text { get => _d.TextContains; set { _d.TextContains = value; Raise(); Changed?.Invoke(); } }
    public override string? Phrase => Text.Trim() is { Length: > 0 } x ? $"when the message contains \"{x}\"" : null;
    public override void Cleared() => _d.TextContains = "";
}

public sealed class GifRule : RuleRow
{
    public static readonly IReadOnlyList<string> Choices = new[] { "with a GIF", "without a GIF" };
    readonly TriggerEditorDialog _d;
    public GifRule(RuleOption o, TriggerEditorDialog d) : base(o)
    {
        _d = d;
        if (d.Gif == TriggerEditorDialog.GifChoices[0]) d.Gif = TriggerEditorDialog.GifChoices[1];
    }
    public string Choice
    {
        get => _d.Gif == TriggerEditorDialog.GifChoices[2] ? Choices[1] : Choices[0];
        set { _d.Gif = value == Choices[1] ? TriggerEditorDialog.GifChoices[2] : TriggerEditorDialog.GifChoices[1]; Raise(); Changed?.Invoke(); }
    }
    public override string? Phrase => Choice;
    public override void Cleared() => _d.Gif = TriggerEditorDialog.GifChoices[0];
}

public sealed class PlatformRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public PlatformRule(RuleOption o, TriggerEditorDialog d) : base(o)
    {
        _d = d;
        if (!Choices.Contains(d.PlatformChoice) && Choices.Count > 0) d.PlatformChoice = Choices[0];
    }
    /// <summary>The platforms, without Any: the rule itself is the "only".</summary>
    public IReadOnlyList<string> Choices => _d.PlatformChoices.Where(c => !c.StartsWith("Any", StringComparison.OrdinalIgnoreCase)).ToList();
    public string Choice { get => _d.PlatformChoice; set { _d.PlatformChoice = value; Raise(); Changed?.Invoke(); } }
    public override string? Phrase => $"from {Choice}";
    public override void Cleared() => _d.Source = "Any";
}

public sealed class RolesRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public RolesRule(RuleOption o, TriggerEditorDialog d) : base(o)
    {
        _d = d;
        if (!d.ModOnly && !d.VipOnly && !d.SubOnly) d.SubOnly = true;
    }
    public bool Mods { get => _d.ModOnly; set { _d.ModOnly = value; Raise(); Changed?.Invoke(); } }
    public bool Vips { get => _d.VipOnly; set { _d.VipOnly = value; Raise(); Changed?.Invoke(); } }
    public bool Subs { get => _d.SubOnly; set { _d.SubOnly = value; Raise(); Changed?.Invoke(); } }
    public override string? Phrase
    {
        get
        {
            var who = new List<string>();
            if (Mods) who.Add("mods"); if (Vips) who.Add("VIPs"); if (Subs) who.Add("subs");
            return who.Count == 0 ? null : "only from " + RuleSentence.Join(who, "or");
        }
    }
    public override bool Apply(Trigger t, out string? error)
    {
        error = Mods || Vips || Subs ? null : "Mods, VIPs or subs: pick at least one, or take the rule off.";
        return error is null;
    }
    public override void Cleared() { _d.ModOnly = false; _d.VipOnly = false; _d.SubOnly = false; }
}

public sealed class BotsRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public BotsRule(RuleOption o, TriggerEditorDialog d) : base(o) { _d = d; d.IgnoreBots = true; }
    public override string? Phrase => null;   // the usual, so the sentence leaves it out
    public override void Cleared() => _d.IgnoreBots = false;
}

public sealed class CooldownRule : RuleRow
{
    public static readonly IReadOnlyList<string> Pers = new[] { "for everyone", "for each viewer" };
    readonly TriggerEditorDialog _d;
    readonly RuleList _list;
    string _per;

    public CooldownRule(RuleOption o, TriggerEditorDialog d, RuleList list, bool eachViewer) : base(o)
    {
        (_d, _list) = (d, list);
        _per = eachViewer ? Pers[1] : Pers[0];
        if (Seconds.Trim().Length == 0) Seconds = "30";
    }

    public bool HasViewer => _d.HasViewer;
    public IReadOnlyList<string> PerChoices => Pers;
    public bool EachViewer => _per == Pers[1];

    public string Per
    {
        get => _per;
        set
        {
            if (value == _per || _list.Rows.OfType<CooldownRule>().Any(c => c != this && c.Per == value)) { Raise(); return; }
            var seconds = Seconds;
            Seconds = "";
            _per = value;
            Seconds = seconds;
            Raise();
            Raise(nameof(Seconds));
            Changed?.Invoke();
        }
    }

    public string Seconds
    {
        get => EachViewer ? _d.UserCooldown : _d.GlobalCooldown;
        set { if (EachViewer) _d.UserCooldown = value; else _d.GlobalCooldown = value; Raise(); Changed?.Invoke(); }
    }

    public bool ModsSkip { get => _d.ModsSkipCooldown; set { _d.ModsSkipCooldown = value; Raise(); Changed?.Invoke(); } }

    public override string? Phrase => int.TryParse(Seconds.Trim(), out var s) && s > 0
        ? $"at most once every {Duration(s)}{(EachViewer ? " for each viewer" : "")}" : null;

    static string Duration(int s) => s % 3600 == 0 ? Plural(s / 3600, "hour") : s % 60 == 0 && s >= 60 ? Plural(s / 60, "minute") : Plural(s, "second");
    static string Plural(int n, string unit) => n == 1 ? unit : $"{n} {unit}s";

    public override bool Apply(Trigger t, out string? error)
    {
        error = Seconds.Trim().Length == 0 ? "Cooldown: type the seconds, or take the rule off." : null;
        return error is null;
    }

    public override void Cleared() => Seconds = "";
}

// ---- A new command's own settings, as rules

public sealed class ViewersRule : RuleRow
{
    public static readonly IReadOnlyList<string> Modes = new[] { "only these", "everyone except these" };
    readonly TriggerEditorDialog _d;
    public ViewersRule(RuleOption o, TriggerEditorDialog d) : base(o) => _d = d;
    public string Mode { get => _d.Deny ? Modes[1] : Modes[0]; set { _d.Deny = value == Modes[1]; Raise(); Changed?.Invoke(); } }
    public string Users { get => _d.UserList; set { _d.UserList = value; Raise(); Changed?.Invoke(); } }
    public string Groups { get => _d.GroupList; set { _d.GroupList = value; Raise(); Changed?.Invoke(); } }
    public IReadOnlyList<string> Choices => _d.ViewerGroups;
    public string? AddGroup { get => null; set { _d.AddGroup = value; Raise(nameof(Groups)); Raise(); Changed?.Invoke(); } }
    public override string? Phrase
    {
        get
        {
            var who = Users.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Concat(Groups.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
            return who.Count == 0 ? null : (_d.Deny ? "from everyone but " : "only from ") + RuleSentence.Join(who, _d.Deny ? "and" : "or");
        }
    }
    public override bool Apply(Trigger t, out string? error)
    {
        error = Users.Trim().Length + Groups.Trim().Length == 0 ? "Viewers and groups: type a viewer or pick a group, or take the rule off." : null;
        return error is null;
    }
    public override void Cleared() { _d.UserList = ""; _d.GroupList = ""; _d.Deny = false; }
}

public sealed class MatchingRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public MatchingRule(RuleOption o, TriggerEditorDialog d) : base(o) => _d = d;
    public IReadOnlyList<string> ModeNames => _d.ModeNames;
    public IReadOnlyList<string> LocationNames => _d.LocationNames;
    public int ModeIndex { get => _d.ModeIndex; set { _d.ModeIndex = value; Raise(); Changed?.Invoke(); } }
    public int LocationIndex { get => _d.LocationIndex; set { _d.LocationIndex = value; Raise(); Changed?.Invoke(); } }
    public bool CaseSensitive { get => _d.CaseSensitive; set { _d.CaseSensitive = value; Raise(); Changed?.Invoke(); } }
    public override string? Phrase => CaseSensitive ? "with capitals matching" : null;
    public override void Cleared() { _d.ModeIndex = 0; _d.LocationIndex = 0; _d.CaseSensitive = false; }
}

public sealed class CountsRule : RuleRow
{
    readonly TriggerEditorDialog _d;
    public CountsRule(RuleOption o, TriggerEditorDialog d) : base(o)
    {
        _d = d;
        if (!d.PersistTotal && !d.PersistUsers) d.PersistTotal = true;
    }
    public bool Total { get => _d.PersistTotal; set { _d.PersistTotal = value; Raise(); Changed?.Invoke(); } }
    public bool EachViewer { get => _d.PersistUsers; set { _d.PersistUsers = value; Raise(); Changed?.Invoke(); } }
    public RelayCommand ResetTotal => _d.ResetTotal;
    public RelayCommand ResetUsers => _d.ResetUsers;
    public override string? Phrase => null;
    public override void Cleared() { _d.PersistTotal = false; _d.PersistUsers = false; }
}

/// <summary>Joins phrases the way a person would: "a, b and c".</summary>
public static class RuleSentence
{
    public static string Join(IReadOnlyList<string> parts, string and = "and") => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + $" {and} " + parts[^1],
    };
}

/// <summary>
/// The trigger window's rules: only the ones added show, each on one line. Add a rule lists the others this
/// trigger can use, and the suggestions under it are the two or three people reach for first on it.
/// </summary>
public sealed class RuleList : ObservableObject, IListMenus
{
    const string Event = "The event", Who = "Who", When = "When and how often";

    readonly TriggerEditorDialog _d;
    readonly Trigger _t;
    readonly IReadOnlyList<TriggerNumber> _numbers;
    readonly IReadOnlyList<string> _groups;
    readonly List<RuleOption> _options = new();

    public RuleList(TriggerEditorDialog d, Trigger t, IReadOnlyList<TriggerNumber> numbers, IReadOnlyList<string> groups, bool hasTier)
    {
        (_d, _t, _numbers, _groups) = (d, t, numbers, groups);
        Add = new RelayCommand(o => { if (o is RuleOption opt) AddRule(opt); });

        if (d.MakesCommand) Offer("matching", "Matching", "Whole words, where in the message, capitals", "\uE71C", RuleTint.Event, Event);
        if (numbers.Count > 0) Offer("amount", numbers[0].Label, "At least, at most, or between", "\uE8EF", RuleTint.Event, Event);
        if (hasTier) Offer("tier", "Tier", "Tier 1, 2, 3 or Prime", "\uE8D4", RuleTint.Event, Event);
        if (d.HasMessageFilter) Offer("message", "Message contains", "Only messages with these words", "\uE8BD", RuleTint.Event, Event);
        if (d.HasGif) Offer("gif", "GIFs", "Only messages with a GIF, or without", "\uE8B9", RuleTint.Event, Event);
        if (d.ShowsPlatform) Offer("platform", "Platform", "Only from Twitch, YouTube or Kick", "\uE774", RuleTint.Event, Event);
        if (d.HasViewer)
        {
            if (d.MakesCommand) Offer("viewers", "Viewers and groups", "Only some viewers, or everyone but them", "\uE716", RuleTint.Who, Who);
            Offer("roles", "Mods, VIPs or subs", "Only viewers with one of these", "\uE83D", RuleTint.Who, Who);
            if (!d.IsCommand)
            {
                Offer("in-groups", "Only these groups", "Only viewers in the groups you pick", "\uE716", RuleTint.Who, Who);
                Offer("skip-groups", "Skip these groups", "Never viewers in the groups you pick", "\uE716", RuleTint.Who, Who);
            }
            Offer("first-time", "First time only", "Each viewer's first this stream, or ever", "\uE7C1", RuleTint.Who, Who);
            Offer("bots", "Skip bots", "Nightbot, StreamElements and your own bot", "\uE99A", RuleTint.Who, Who);
        }
        if (d.ShowsOnlyLive) Offer("live", "Only while live", "Skipped while you are offline", "\uE714", RuleTint.When, When);
        Offer("hours", "Hours", "Only between two times", "\uE823", RuleTint.When, When);
        Offer("days", "Days", "Only on some days of the week", "\uE787", RuleTint.When, When);
        Offer("chance", "Chance", "Only some of the time", "\uE8B1", RuleTint.When, When);
        Offer("every-nth", "Every Nth time", "Like every 10th follow", "\uE8EE", RuleTint.When, When);
        if (d.MakesCommand) Offer("counts", "Keep counts", "%counter% and %userCounter% after a restart", "\uE8EF", RuleTint.When, When);
        Offer("not-while", "Not while", "Hold it back while something else is going", "\uE733", RuleTint.When, When);
        if (d.ShowsTriggerCooldown || d.MakesCommand) Offer("cooldown", "Cooldown", "A wait before it runs again", "\uE916", RuleTint.When, When);

        // What the trigger already has shows as rules.
        foreach (var o in _options)
        {
            var has = o.Id switch
            {
                "amount" => t.AtLeast is not null || t.AtMost is not null,
                "tier" => t.Tiers is { Count: > 0 },
                "matching" => d.ModeIndex != 0 || d.LocationIndex != 0 || d.CaseSensitive,
                "viewers" => d.UserList.Trim().Length + d.GroupList.Trim().Length > 0,
                "counts" => d.PersistTotal || d.PersistUsers,
                "message" => d.TextContains.Trim().Length > 0,
                "gif" => d.Gif != TriggerEditorDialog.GifChoices[0],
                "platform" => d.Source is not ("Any" or "" or "*"),
                "roles" => d.ModOnly || d.VipOnly || d.SubOnly,
                "in-groups" => t.InGroups is { Count: > 0 },
                "skip-groups" => t.SkipGroups is { Count: > 0 },
                "first-time" => t.FirstTime is { Length: > 0 },
                "bots" => d.IgnoreBots,
                "live" => d.OnlyLive,
                "hours" => t.FromTime is { Length: > 0 },
                "days" => t.Days is { Count: > 0 },
                "chance" => t.Chance is not null,
                "every-nth" => t.EveryNth is not null,
                "cooldown" => d.GlobalCooldown.Trim().Length > 0,
                "not-while" => t.NotWhile is { Count: > 0 },
                _ => false,
            };
            if (has) Place(Make(o));
            if (o.Id == "cooldown" && d.HasViewer && d.UserCooldown.Trim().Length > 0) Place(new CooldownRule(o, d, this, eachViewer: true));
        }
    }

    void Offer(string id, string title, string description, string glyph, RuleTint tint, string group) =>
        _options.Add(new RuleOption(id, title, description, glyph, tint, group));

    RuleRow Make(RuleOption o) => o.Id switch
    {
        "amount" => new AmountRule(o, _numbers, _t),
        "tier" => new TierRule(o, _t),
        "matching" => new MatchingRule(o, _d),
        "viewers" => new ViewersRule(o, _d),
        "counts" => new CountsRule(o, _d),
        "message" => new MessageRule(o, _d),
        "gif" => new GifRule(o, _d),
        "platform" => new PlatformRule(o, _d),
        "roles" => new RolesRule(o, _d),
        "in-groups" => new GroupsRule(o, _t, skip: false, _groups),
        "skip-groups" => new GroupsRule(o, _t, skip: true, _groups),
        "first-time" => new FirstTimeRule(o, _t),
        "bots" => new BotsRule(o, _d),
        "live" => new LiveRule(o, _d),
        "hours" => new HoursRule(o, _t),
        "days" => new DaysRule(o, _t),
        "chance" => new ChanceRule(o, _t),
        "every-nth" => new EveryNthRule(o, _t),
        "not-while" => new NotWhileRule(o, _t, _d.RecipeNames, _d.RecipeCategories),
        "cooldown" => new CooldownRule(o, _d, this, eachViewer: Rows.OfType<CooldownRule>().Any(c => !c.EachViewer)),
        _ => throw new InvalidOperationException($"No rule called {o.Id}."),
    };

    /// <summary>The rules added, in the order the Add a rule list has them.</summary>
    public ObservableCollection<RuleRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    void Place(RuleRow row)
    {
        row.Changed = Refresh;
        row.Remove = new RelayCommand(() => { Rows.Remove(row); row.Cleared(); Refresh(); });
        var at = Rows.TakeWhile(r => _options.IndexOf(r.Option) <= _options.IndexOf(row.Option)).Count();
        Rows.Insert(at, row);
    }

    /// <summary>Adds a rule; picking one from the list or a suggestion does this.</summary>
    public RelayCommand Add { get; }

    public RuleRow AddRule(RuleOption option)
    {
        var row = Make(option);
        Place(row);
        Refresh();
        LastAdded = row;
        return row;
    }

    /// <summary>The rule just added, so the window can put the cursor in it.</summary>
    public RuleRow? LastAdded { get; private set; }

    bool CanAdd(RuleOption o) => o.Id == "cooldown"
        ? Rows.OfType<CooldownRule>().Count() < (_d.HasViewer ? 2 : 1)
        : Rows.All(r => r.Option != o);

    /// <summary>What Add a rule lists: the ones not added yet, in groups.</summary>
    public IReadOnlyList<RuleOption> Available => _options.Where(CanAdd).ToList();
    public IReadOnlyList<IGrouping<string, RuleOption>> AvailableGroups => Available.GroupBy(o => o.Group).ToList();
    public bool CanAddMore => Available.Count > 0;

    static readonly string[] SuggestionOrder = { "amount", "tier", "message", "first-time", "live", "cooldown" };

    /// <summary>Up to three rules people reach for first on this trigger, not added yet.</summary>
    public IReadOnlyList<RuleOption> Suggestions =>
        SuggestionOrder.Select(id => Available.FirstOrDefault(o => o.Id == id)).OfType<RuleOption>().Take(3).ToList();

    /// <summary>The trigger read back in one sentence, like "Runs on Cheer with 100 bits or more, while you are live."</summary>
    public string Sentence
    {
        get
        {
            var parts = Rows.Select(r => r.Phrase).OfType<string>().ToList();
            var what = _d.SentenceSubject;
            return parts.Count == 0 ? $"Runs on {what}, every time." : $"Runs on {what} {RuleSentence.Join(parts)}.";
        }
    }

    void Refresh()
    {
        foreach (var n in new[] { nameof(Sentence), nameof(HasRows), nameof(Available), nameof(AvailableGroups), nameof(CanAddMore), nameof(Suggestions) }) Raise(n);
    }

    /// <summary>The Add a rule menu: search, then the rules in their groups, each with a line on what it does.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key)
    {
        if (key != "rules") return null;
        MenuEntry Entry(RuleOption o) => MenuEntry.Explained(o.Title, () => AddRule(o), o.Glyph, o.Description);
        var entries = new List<MenuEntry>
        {
            MenuEntry.Search("Search rules", text => Available.Where(o => o.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
                || o.Description.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(Entry).ToList()),
        };
        foreach (var g in AvailableGroups)
        {
            entries.Add(MenuEntry.Separator);
            entries.AddRange(g.Select(Entry));
        }
        return entries;
    }

    /// <summary>Writes every rule onto the trigger being saved. False with a message saying what to fix.</summary>
    public bool TryApply(Trigger t, out string? error)
    {
        (t.Amount, t.AtLeast, t.AtMost, t.FirstTime, t.Chance, t.EveryNth) = (null, null, null, null, null, null);
        (t.FromTime, t.ToTime, t.Days, t.InGroups, t.SkipGroups, t.Tiers) = (null, null, null, null, null, null);
        (t.NotWhile, t.NotWhileWait) = (null, false);
        foreach (var row in Rows)
            if (!row.Apply(t, out error)) return false;
        error = null;
        return true;
    }
}
