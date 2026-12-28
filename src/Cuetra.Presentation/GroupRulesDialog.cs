using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>One rule in the Rules dialog: what to look at, at least or at most, and the number.</summary>
public sealed class GroupRuleRow : ObservableObject
{
    readonly IReadOnlyList<RuleStat> _stats;
    readonly Action _changed;
    string _stat, _value;
    int _is;

    public GroupRuleRow(GroupRule rule, IReadOnlyList<RuleStat> stats, IReadOnlyList<Choice> choices, Action changed)
    {
        (_stats, StatChoices, _changed) = (stats, choices, changed);
        (_stat, _is, _value) = (rule.Stat, (int)rule.Is, rule.Value.ToString("0.##", CultureInfo.CurrentCulture));
    }

    public static IReadOnlyList<string> IsChoices { get; } = new[] { "at least", "at most" };
    public IReadOnlyList<Choice> StatChoices { get; }

    public string Stat { get => _stat; set { if (value is not null && Set(ref _stat, value)) { Raise(nameof(Unit)); _changed(); } } }
    public int Is { get => _is; set { if (value >= 0 && Set(ref _is, value)) _changed(); } }
    public string Value { get => _value; set { if (Set(ref _value, value)) { Raise(nameof(Unit)); _changed(); } } }

    double? Number => double.TryParse(Value, NumberStyles.Number, CultureInfo.CurrentCulture, out var n) && n >= 0 ? n : null;

    /// <summary>The word after the number, like hours. Empty when the name says it all.</summary>
    public string Unit => _stats.FirstOrDefault(s => s.Key == Stat)?.Unit(Number ?? 0) ?? "";

    /// <summary>The rule as typed, or null when the number is not one.</summary>
    public GroupRule? ToRule() => Number is { } n ? new GroupRule(Stat, (RuleIs)Is, n) : null;

    public string Title => StatChoices.FirstOrDefault(c => c.Value == Stat)?.Title ?? Stat;
}

/// <summary>One viewer in the preview.</summary>
public sealed record RulePreviewLine(string Name, string Platform, string Fate, string Numbers, bool Changes);

/// <summary>
/// The rules of one of your viewer groups, with a live preview of who they match and what saving
/// changes. Nothing happens to the group until Save.
/// </summary>
public sealed class GroupRulesDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly string _group;
    readonly IReadOnlyList<RuleStat> _stats;
    readonly IReadOnlyList<Choice> _choices;
    readonly IReadOnlyList<ViewerFacts> _everyone;
    readonly bool _hadRules;
    string _summary = "";

    public GroupRulesDialog(ShowHost host, string group)
    {
        (_host, _group) = (host, group);
        _stats = host.GroupRules.Stats();
        _everyone = host.GroupRules.Everyone();
        var rules = host.Groups.Find(group)?.Rules ?? new();
        _hadRules = rules.Count > 0;
        _choices = _stats.Select(s => new Choice(s.Title, s.Key))
            .Concat(rules.Select(r => r.Stat).Where(k => _stats.All(s => s.Key != k)).Distinct().Select(k => new Choice($"{k} (gone)", k))).ToList();
        AddRule = new RelayCommand(() =>
        {
            var unused = _stats.FirstOrDefault(s => Rules.All(r => r.Stat != s.Key)) ?? _stats[0];
            Rules.Add(Row(new GroupRule(unused.Key, RuleIs.AtLeast, 10)));
            Refresh();
        });
        RemoveRule = new RelayCommand(r => { if (r is GroupRuleRow row && Rules.Remove(row)) Refresh(); });
        foreach (var r in rules) Rules.Add(Row(r));
        if (rules.Count == 0) Rules.Add(Row(new GroupRule("watch", RuleIs.AtLeast, 10)));
        Refresh();
    }

    GroupRuleRow Row(GroupRule r) => new(r, _stats, _choices, Refresh);

    public override string Title => $"Rules for {_group}";
    public override double Width => 620;
    public override string? HelpTip =>
        "Viewers who match every rule join this group on their own, and leave when they stop matching. " +
        "Anyone you add or remove by hand, or with a recipe, stays that way. " +
        "Cuetra checks a viewer when they chat and everyone once a minute. You, your bots and the names left out of Watch time never join by rule.";

    public ObservableCollection<GroupRuleRow> Rules { get; } = new();
    public RelayCommand AddRule { get; }
    public RelayCommand RemoveRule { get; }

    /// <summary>Who matches, the ones who would join or leave first.</summary>
    public IReadOnlyList<RulePreviewLine> Preview { get; private set; } = Array.Empty<RulePreviewLine>();
    public bool HasPreview => Preview.Count > 0;
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    /// <summary>What is wrong with a rule as typed, or null.</summary>
    string? Mistake => Rules.FirstOrDefault(r => r.ToRule() is null) is { } bad ? $"Type a number for {bad.Title}, like 10." : null;

    void Refresh()
    {
        Error = null;
        var preview = new RulePreview(Array.Empty<RulePreviewRow>());
        if (Rules.Count == 0) Summary = _hadRules ? "No rules: nobody joins or leaves on their own. Everyone in the group now stays." : "Add a rule to see who matches.";
        else if (Mistake is { } mistake) Summary = mistake;
        else
        {
            preview = _host.GroupRules.Preview(_group, Rules.Select(r => r.ToRule()!).ToList(), _everyone);
            Summary = preview.Problem ?? Sum(preview);
        }
        Preview = preview.Rows.Select(r => new RulePreviewLine(r.Viewer.Name, r.Viewer.Who.Platform, r.Fate switch
        {
            RuleFate.Joins => "Joins",
            RuleFate.Leaves => "Leaves",
            RuleFate.Stays => "Stays",
            RuleFate.ByHand => "Added by hand",
            _ => "Removed by hand",
        }, r.Numbers, r.Fate is RuleFate.Joins or RuleFate.Leaves)).ToList();
        Raise(nameof(Preview));
        Raise(nameof(HasPreview));
    }

    static string Sum(RulePreview p)
    {
        static string Many(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n:N0} {many}";
        var parts = new List<string> { p.Matching == 0 ? "Nobody matches yet" : Many(p.Matching, "viewer matches", "viewers match") };
        if (p.Count(RuleFate.Joins) is > 0 and var joins) parts.Add(Many(joins, "joins", "join"));
        if (p.Count(RuleFate.Stays) + p.Count(RuleFate.ByHand) is > 0 and var already) parts.Add(Many(already, "is already in it", "are already in it"));
        if (p.Count(RuleFate.KeptOut) is > 0 and var kept) parts.Add(Many(kept, "was removed by hand and stays out", "were removed by hand and stay out"));
        if (p.Count(RuleFate.Leaves) is > 0 and var leaves) parts.Add(Many(leaves, "no longer matches and leaves", "no longer match and leave"));
        return string.Join(". ", parts) + ".";
    }

    protected override bool TryAccept()
    {
        if (Mistake is { } mistake) { Error = mistake; return false; }
        try
        {
            _host.GroupRules.Save(_group, Rules.Select(r => r.ToRule()!).ToList());
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
