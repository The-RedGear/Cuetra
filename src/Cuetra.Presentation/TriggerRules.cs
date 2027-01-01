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
    public bool HasItems => Items.Count > 0;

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
            Raise(nameof(HasItems));
            Changed?.Invoke();
        }
    }

    void Take(Item item)
    {
        Items.Remove(item);
        Raise(nameof(Choices));
        Raise(nameof(HasItems));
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
// ---- Rules built from a few shapes, so the window has one layout for each shape

/// <summary>A rule with nothing to set, like Skip yourself.</summary>
public sealed class FlagRule(RuleOption o, string phrase, Action<Trigger> apply) : RuleRow(o)
{
    public override string? Phrase => phrase;
    public override bool Apply(Trigger t, out string? error) { error = null; apply(t); return true; }
}

/// <summary>A list of names, typed with commas or picked from a list: viewers, scenes, words.</summary>
/// <summary>
/// A list of names: scenes, viewer groups, viewers or words. You add from a list of what Cuetra knows
/// (scenes from OBS, your groups), or, for viewers and words, type one and press Enter. Each one picked
/// shows as a chip with its own remove button.
/// </summary>
public sealed class NamesRule : RuleRow
{
    /// <summary>One name on the list, with its remove button.</summary>
    public sealed class Pick
    {
        public Pick(string name, Action<Pick> remove) { Name = name; Remove = new RelayCommand(() => remove(this)); }
        public string Name { get; }
        public RelayCommand Remove { get; }
    }

    readonly Func<IReadOnlyList<string>> _choices;
    readonly Func<IReadOnlyList<string>, string> _phrase;
    readonly Action<Trigger, List<string>> _apply;
    readonly string _empty;
    string _typed = "";

    public NamesRule(RuleOption o, IEnumerable<string>? now, Func<IReadOnlyList<string>> choices, bool canType, string addHint, string noChoices,
        Func<IReadOnlyList<string>, string> phrase, Action<Trigger, List<string>> apply, string empty) : base(o)
    {
        (_choices, CanType, AddHint, NoChoices, _phrase, _apply, _empty) = (choices, canType, addHint, noChoices, phrase, apply, empty);
        foreach (var n in now ?? []) Put(n);
        AddTyped = new RelayCommand(() => { foreach (var n in Split(Typed)) Put(n); Typed = ""; Changed?.Invoke(); });
    }

    public ObservableCollection<Pick> Picked { get; } = new();
    public bool HasPicked => Picked.Count > 0;

    /// <summary>What the Add list offers: what Cuetra knows that is not picked yet.</summary>
    public IReadOnlyList<string> Choices => _choices().Where(c => !Picked.Any(p => p.Name.Equals(c, StringComparison.OrdinalIgnoreCase))).ToList();
    public bool HasChoices => Choices.Count > 0;
    /// <summary>A search box at the top of the list once it is long.</summary>
    public bool ManyChoices => Choices.Count > 8;
    /// <summary>Viewers and words: not every one is in a list, so you can type one.</summary>
    public bool CanType { get; }
    /// <summary>Shown in the Add list or box, like "Add a scene".</summary>
    public string AddHint { get; }
    /// <summary>Said when there is nothing to pick from and nothing to type, like "Connect OBS to pick a scene."</summary>
    public string NoChoices { get; }
    public bool ShowNoChoices => !CanType && !HasChoices;

    /// <summary>Picking one from the list adds it, once.</summary>
    public string? AddName
    {
        get => null;
        set
        {
            if (value?.Trim() is not { Length: > 0 } n) return;
            Put(n);
            Raise();
            Changed?.Invoke();
        }
    }

    public string Typed { get => _typed; set => Set(ref _typed, value); }
    public RelayCommand AddTyped { get; }

    /// <summary>All the names as one line, comma separated. Setting it replaces the list.</summary>
    public string Names
    {
        get => string.Join(", ", Picked.Select(p => p.Name));
        set
        {
            Picked.Clear();
            foreach (var n in Split(value)) Put(n);
            Changed?.Invoke();
        }
    }

    static IEnumerable<string> Split(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    void Put(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Picked.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Picked.Add(new Pick(name, Take));
        Lists();
    }

    void Take(Pick pick)
    {
        Picked.Remove(pick);
        Lists();
        Changed?.Invoke();
    }

    void Lists() { Raise(nameof(Choices)); Raise(nameof(HasChoices)); Raise(nameof(ManyChoices)); Raise(nameof(ShowNoChoices)); Raise(nameof(HasPicked)); Raise(nameof(Names)); }

    // A name typed but not added with Enter still counts.
    List<string> All() => Picked.Select(p => p.Name).Concat(Split(Typed)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    public override string? Phrase => All() is { Count: > 0 } n ? _phrase(n) : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (All() is not { Count: > 0 } n) { error = _empty; return false; }
        _apply(t, n);
        return true;
    }
}

/// <summary>A choice and a number (and a second number for between): watch time, points, viewer count, time into the stream.</summary>
public sealed class ChoiceNumberRule : RuleRow
{
    readonly Func<string, double, double?, string?> _phrase;
    readonly Func<Trigger, string, double, double?, string?> _apply;
    string _choice, _value, _value2;
    public ChoiceNumberRule(RuleOption o, IReadOnlyList<string> choices, string choice, double? value, double? value2, string unit,
        Func<string, double, double?, string?> phrase, Func<Trigger, string, double, double?, string?> apply) : base(o)
    {
        (Choices, Unit, _phrase, _apply) = (choices, unit, phrase, apply);
        _choice = choices.Contains(choice) ? choice : choices[0];
        _value = value is { } v ? Plain(v) : "";
        _value2 = value2 is { } w ? Plain(w) : "";
    }
    public IReadOnlyList<string> Choices { get; }
    public bool HasChoices => Choices.Count > 1;
    public string Unit { get; }
    public string Choice { get => _choice; set { if (Edit(ref _choice, value)) Raise(nameof(IsBetween)); } }
    public bool IsBetween => Choice == "between";
    public string Value { get => _value; set => Edit(ref _value, value); }
    public string Value2 { get => _value2; set => Edit(ref _value2, value); }
    static double? Num(string s) => double.TryParse(s.Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : null;
    public override string? Phrase => Num(Value) is { } n ? _phrase(Choice, n, IsBetween ? Num(Value2) : null) : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (Num(Value) is not { } n || (IsBetween && Num(Value2) is null)) { error = $"{Title}: type a number{(IsBetween ? " in both boxes" : "")}."; return false; }
        error = _apply(t, Choice, n, IsBetween ? Num(Value2) : null);
        return error is null;
    }
}

/// <summary>Only when a variable compares to a value. The value takes %variables% too.</summary>
public sealed class VariableRule : RuleRow
{
    public static readonly IReadOnlyList<string> Compares = new[] { "is", "is not", "contains", "at least", "at most" };
    string _name, _compare, _value;
    public VariableRule(RuleOption o, Trigger t) : base(o)
    {
        _name = t.VarName is { Length: > 0 } n ? "%" + n.Trim('%') + "%" : "";
        _compare = Compares.Contains(t.VarCompare ?? "") ? t.VarCompare! : Compares[0];
        _value = t.VarValue ?? "";
    }
    public string Name { get => _name; set => Edit(ref _name, value); }
    public string Compare { get => _compare; set => Edit(ref _compare, value); }
    public string Value { get => _value; set => Edit(ref _value, value); }
    string Bare => Name.Trim().Trim('%').Trim();
    public override string? Phrase => Bare.Length > 0 ? $"when %{Bare}% {Compare} {(Value.Trim().Length > 0 ? Value.Trim() : "empty")}" : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (Bare.Length == 0) { error = "Variable: type the variable's name, like %gameMode%."; return false; }
        (t.VarName, t.VarCompare, t.VarValue) = (Bare, Compare, Value.Trim());
        return true;
    }
}

/// <summary>Only between two dates each year, like a December event.</summary>
public sealed class DatesRule : RuleRow
{
    string _from, _to;
    public DatesRule(RuleOption o, Trigger t) : base(o) { _from = t.FromDate ?? "12-01"; _to = t.ToDate ?? "12-31"; }
    public string From { get => _from; set => Edit(ref _from, value); }
    public string To { get => _to; set => Edit(ref _to, value); }
    static string Show(int md) => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(md / 100) + " " + md % 100;
    public override string? Phrase => TriggerFilters.TryDate(From, out var a) && TriggerFilters.TryDate(To, out var b) ? $"from {Show(a)} to {Show(b)}" : null;
    public override bool Apply(Trigger t, out string? error)
    {
        error = null;
        if (!TriggerFilters.TryDate(From, out _) || !TriggerFilters.TryDate(To, out _))
        { error = "Dates: type month and day, like 12-01 and 12-31."; return false; }
        (t.FromDate, t.ToDate) = (From.Trim(), To.Trim());
        return true;
    }
}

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
    const string Event = "The event", Who = "Who", Show = "The show", When = "When and how often";
    public const string InAll = "in all", EachViewer = "each viewer";
    static string Plain(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);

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
            if (!d.IsCommand)
            {
                Offer("only-viewers", "Only these viewers", "Only the viewers you name", "\uE77B", RuleTint.Who, Who);
                Offer("skip-viewers", "Skip these viewers", "Never the viewers you name", "\uE77B", RuleTint.Who, Who);
            }
            Offer("first-time", "First time only", "Each viewer's first this stream, or ever", "\uE7C1", RuleTint.Who, Who);
            Offer("followers", "Followers only", "Viewers Cuetra saw follow you", "\uE734", RuleTint.Who, Who);
            Offer("watch-time", "Watch time", "Only viewers who watched long enough", "\uE916", RuleTint.Who, Who);
            Offer("points", "Points", "Only viewers with enough points", "\uE8C7", RuleTint.Who, Who);
            Offer("bots", "Skip bots", "Nightbot, StreamElements and your own bot", "\uE99A", RuleTint.Who, Who);
            Offer("skip-self", "Skip yourself", "Never from your own account", "\uE77B", RuleTint.Who, Who);
        }
        if (d.HasMessageFilter) Offer("skip-words", "Skip words", "Never messages with these words", "\uE8BD", RuleTint.Event, Event);
        Offer("scene", "OBS scene", "Only while OBS is on these scenes", "\uE7F4", RuleTint.When, Show);
        Offer("viewer-count", "Viewer count", "Only with enough people watching", "\uE7B3", RuleTint.When, Show);
        Offer("stream-time", "Time into the stream", "In the first minutes, or only after them", "\uE916", RuleTint.When, Show);
        Offer("variable", "Variable", "Only when a variable has a value", "\uE943", RuleTint.When, Show);
        Offer("ads", "Not during ads", "Skipped while a Twitch ad runs", "\uE8B2", RuleTint.When, Show);
        if (d.ShowsOnlyLive) Offer("live", "Only while live", "Skipped while you are offline", "\uE714", RuleTint.When, When);
        Offer("hours", "Hours", "Only between two times", "\uE823", RuleTint.When, When);
        Offer("days", "Days", "Only on some days of the week", "\uE787", RuleTint.When, When);
        Offer("chance", "Chance", "Only some of the time", "\uE8B1", RuleTint.When, When);
        Offer("every-nth", "Every Nth time", "Like every 10th follow", "\uE8EE", RuleTint.When, When);
        Offer("per-stream", "Times per stream", "At most so many times a stream", "\uE8EF", RuleTint.When, When);
        Offer("dates", "Dates", "Only between two dates each year", "\uE787", RuleTint.When, When);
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
                "only-viewers" => t.OnlyViewers is { Count: > 0 },
                "skip-viewers" => t.SkipViewers is { Count: > 0 },
                "followers" => t.FollowersOnly,
                "watch-time" => t.MinWatchMinutes is not null,
                "points" => t.MinPoints is not null,
                "skip-self" => t.SkipSelf,
                "skip-words" => t.SkipWords is { Length: > 0 },
                "scene" => t.Scenes is { Count: > 0 },
                "viewer-count" => t.MinViewers is not null || t.MaxViewers is not null,
                "stream-time" => t.LiveMinutes is not null,
                "variable" => t.VarName is { Length: > 0 },
                "ads" => t.SkipDuringAds,
                "per-stream" => t.MaxPerStream is not null || (t.MaxPerViewer is not null && !d.HasViewer),
                "dates" => t.FromDate is { Length: > 0 },
                "not-while" => t.NotWhile is { Count: > 0 },
                _ => false,
            };
            if (has) Place(Make(o));
            if (o.Id == "per-stream" && d.HasViewer && t.MaxPerViewer is not null) Place(PerStream(o, EachViewer));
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
        "in-groups" => new NamesRule(o, _t.InGroups, () => _groups, false, "Add a viewer group", "Make a group on Viewers > Viewer Groups first.",
            g => "only from " + RuleSentence.Join(g, "or"), (t, g) => t.InGroups = g, "Only these groups: pick a group, or take the rule off."),
        "skip-groups" => new NamesRule(o, _t.SkipGroups, () => _groups, false, "Add a viewer group", "Make a group on Viewers > Viewer Groups first.",
            g => "not from " + RuleSentence.Join(g, "or"), (t, g) => t.SkipGroups = g, "Skip these groups: pick a group, or take the rule off."),
        "first-time" => new FirstTimeRule(o, _t),
        "bots" => new BotsRule(o, _d),
        "live" => new LiveRule(o, _d),
        "hours" => new HoursRule(o, _t),
        "days" => new DaysRule(o, _t),
        "chance" => new ChanceRule(o, _t),
        "every-nth" => new EveryNthRule(o, _t),
        "not-while" => new NotWhileRule(o, _t, _d.RecipeNames, _d.RecipeCategories),
        "cooldown" => new CooldownRule(o, _d, this, eachViewer: Rows.OfType<CooldownRule>().Any(c => !c.EachViewer)),
        "only-viewers" => new NamesRule(o, _t.OnlyViewers, () => [], true, "Add a viewer, then Enter", "", n => "only from " + RuleSentence.Join(n, "or"), (t, n) => t.OnlyViewers = n, "Only these viewers: add a name, or take the rule off."),
        "skip-viewers" => new NamesRule(o, _t.SkipViewers, () => [], true, "Add a viewer, then Enter", "", n => "not from " + RuleSentence.Join(n, "or"), (t, n) => t.SkipViewers = n, "Skip these viewers: add a name, or take the rule off."),
        "followers" => new FlagRule(o, "only from followers", t => t.FollowersOnly = true),
        "skip-self" => new FlagRule(o, "not from you", t => t.SkipSelf = true),
        "ads" => new FlagRule(o, "not during ads", t => t.SkipDuringAds = true),
        "watch-time" => new ChoiceNumberRule(o, new[] { "all time", "this stream" }, _t.WatchScope == "stream" ? "this stream" : "all time", _t.MinWatchMinutes ?? 30, null, "min or more",
            (c, n, _) => $"from viewers who watched {Plain(n)} minutes{(c == "this stream" ? " this stream" : "")}",
            (t, c, n, _) => { (t.MinWatchMinutes, t.WatchScope) = (n, c == "this stream" ? "stream" : null); return null; }),
        "points" => new ChoiceNumberRule(o, _d.CurrencyChoices.Count > 0 ? _d.CurrencyChoices : new[] { "points" }, _t.Currency ?? _d.CurrencyChoices.FirstOrDefault() ?? "points", _t.MinPoints ?? 100, null, "or more",
            (c, n, _) => $"from viewers with {Plain(n)} {c} or more",
            (t, c, n, _) => { (t.MinPoints, t.Currency) = ((long)n, _d.CurrencyChoices.Count > 0 && c != _d.CurrencyChoices[0] ? c : null); return null; }),
        "skip-words" => new NamesRule(o, (_t.SkipWords ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), () => [], true, "Add a word, then Enter", "", n => "without " + RuleSentence.Join(n.Select(w => $"\"{w}\"").ToList(), "or"), (t, n) => t.SkipWords = string.Join(", ", n), "Skip words: add a word, or take the rule off."),
        "scene" => new NamesRule(o, _t.Scenes, () => _d.Names?.Invoke(NameList.Scene) ?? [], false, "Add a scene", "Connect OBS on Connections to pick from your scenes.", n => "while OBS is on " + RuleSentence.Join(n, "or"), (t, n) => t.Scenes = n, "OBS scene: pick a scene, or take the rule off."),
        "viewer-count" => new ChoiceNumberRule(o, AmountRule.Compares, _t is { MinViewers: not null, MaxViewers: not null } ? "between" : _t.MaxViewers is not null ? "at most" : "at least",
            _t.MinViewers ?? _t.MaxViewers ?? 10, _t is { MinViewers: not null, MaxViewers: { } mv } ? mv : null, "viewers",
            (c, n, m) => c == "between" && m is { } hi ? $"with {Plain(n)} to {Plain(hi)} viewers" : c == "at most" ? $"with {Plain(n)} viewers or fewer" : $"with {Plain(n)} viewers or more",
            (t, c, n, m) => { (t.MinViewers, t.MaxViewers) = c switch { "at most" => ((int?)null, (int?)n), "between" => ((int?)Math.Min(n, m!.Value), (int?)Math.Max(n, m.Value)), _ => ((int?)n, (int?)null) }; return null; }),
        "stream-time" => new ChoiceNumberRule(o, new[] { "in the first", "after the first" }, _t.LiveMode == "after" ? "after the first" : "in the first", _t.LiveMinutes ?? 10, null, "minutes",
            (c, n, _) => $"{c} {Plain(n)} minutes of the stream",
            (t, c, n, _) => { if (n < 1) return "Time into the stream: type 1 minute or more."; (t.LiveMinutes, t.LiveMode) = ((int)n, c == "after the first" ? "after" : "within"); return null; }),
        "variable" => new VariableRule(o, _t),
        "per-stream" => PerStream(o, Rows.Any(r => r.Option.Id == "per-stream") ? EachViewer : InAll),
        "dates" => new DatesRule(o, _t),
        _ => throw new InvalidOperationException($"No rule called {o.Id}."),
    };

    RuleRow PerStream(RuleOption o, string scope) => new ChoiceNumberRule(o, _d.HasViewer ? new[] { InAll, EachViewer } : new[] { InAll }, scope,
        (scope == EachViewer ? _t.MaxPerViewer : _t.MaxPerStream) ?? (scope == EachViewer ? 1 : 3), null, "times",
        (c, n, _) => $"at most {(n == 1 ? "once" : Plain(n) + " times")} a stream{(c == EachViewer ? " for each viewer" : "")}",
        (t, c, n, _) => { if (n < 1) return "Times per stream: type 1 or more."; if (c == EachViewer) t.MaxPerViewer = (int)n; else t.MaxPerStream = (int)n; return null; });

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

    bool CanAdd(RuleOption o) => o.Id switch
    {
        "cooldown" => Rows.OfType<CooldownRule>().Count() < (_d.HasViewer ? 2 : 1),
        "per-stream" => Rows.Count(r => r.Option == o) < (_d.HasViewer ? 2 : 1),
        _ => Rows.All(r => r.Option != o),
    };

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

    /// <summary>More than this many rules and the sentence shows the first ones and how many more, since each rule has its own card below.</summary>
    public const int SentenceRules = 3;
    bool _wholeSentence;

    public bool SentenceIsLong => Rows.Count(r => r.Phrase is not null) > SentenceRules;

    /// <summary>What the top of the window shows: the whole sentence, or its start and "and 9 more rules".</summary>
    public string ShownSentence
    {
        get
        {
            var parts = Rows.Select(r => r.Phrase).OfType<string>().ToList();
            if (parts.Count <= SentenceRules || _wholeSentence) return Sentence;
            var more = parts.Count - 2;
            return $"Runs on {_d.SentenceSubject} {string.Join(", ", parts.Take(2))}, and {more} more rules.";
        }
    }

    public bool WholeSentence
    {
        get => _wholeSentence;
        set { if (Set(ref _wholeSentence, value)) { Raise(nameof(ShownSentence)); Raise(nameof(SentenceToggle)); } }
    }
    public string SentenceToggle => _wholeSentence ? "Show less" : "Show all";
    public RelayCommand ToggleSentence => new(() => WholeSentence = !WholeSentence);

    void Refresh()
    {
        foreach (var n in new[] { nameof(Sentence), nameof(ShownSentence), nameof(SentenceIsLong), nameof(HasRows), nameof(Available), nameof(AvailableGroups), nameof(CanAddMore), nameof(Suggestions) }) Raise(n);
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
        (t.OnlyViewers, t.SkipViewers, t.SkipSelf, t.FollowersOnly, t.MinWatchMinutes, t.WatchScope, t.MinPoints, t.Currency) = (null, null, false, false, null, null, null, null);
        (t.VarName, t.VarCompare, t.VarValue, t.Scenes, t.MinViewers, t.MaxViewers, t.LiveMinutes, t.LiveMode) = (null, null, null, null, null, null, null, null);
        (t.MaxPerStream, t.MaxPerViewer, t.FromDate, t.ToDate, t.SkipWords, t.SkipDuringAds) = (null, null, null, null, null, false);
        (t.NotWhile, t.NotWhileWait) = (null, false);
        foreach (var row in Rows)
            if (!row.Apply(t, out error)) return false;
        error = null;
        return true;
    }
}
