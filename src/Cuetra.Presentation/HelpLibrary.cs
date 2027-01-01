using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One part of a Help article. Each kind has its own look on the Help page.</summary>
public abstract record HelpBlock;

/// <summary>A paragraph.</summary>
public sealed record HelpText(string Text) : HelpBlock;

/// <summary>A small heading inside an article.</summary>
public sealed record HelpHeading(string Text) : HelpBlock;

/// <summary>Numbered how-to steps, like the ? card's.</summary>
public sealed record HelpNumbered(IReadOnlyList<HelpStep> Steps) : HelpBlock;

/// <summary>A tip on a tinted line.</summary>
public sealed record HelpTipText(string Text) : HelpBlock;

/// <summary>A heading and name and meaning lines, like a trigger's variables. A name with a link opens that article.</summary>
public sealed record HelpTable(string Heading, IReadOnlyList<HelpLine> Lines) : HelpBlock
{
    /// <summary>Variables and shortcuts show their names in the code font.</summary>
    public bool Code { get; init; }
}

/// <summary>One line of a table: a name, what it means, and the article it opens (if any).</summary>
public sealed record HelpLine(string Name, string Text, string? Link = null)
{
    public bool HasLink => Link is not null;
    public bool HasText => Text.Length > 0;
    /// <summary>Set by the Help page: opens the Link article, or the recipe for a Used by line.</summary>
    public RelayCommand? Open { get; init; }
}

/// <summary>A topic on the Help page: a guide, a page, a trigger, a step or a variable.</summary>
public sealed class HelpArticle
{
    public HelpArticle(string id, string section, string group, string title, string glyph, string intro, IReadOnlyList<HelpBlock> blocks, string words = "")
    {
        Id = id;
        Section = section;
        Group = group;
        Title = title;
        Glyph = glyph;
        Intro = intro;
        Blocks = blocks;
        Haystack = string.Join(" ", new[] { title, group, intro, words }
            .Concat(blocks.SelectMany(BlockWords))).ToLowerInvariant();
    }

    /// <summary>"page:RecipesViewModel", "trigger:raid", "step:chat.send", "var:user" or "guide:start".</summary>
    public string Id { get; }
    /// <summary>Guides, Pages, Triggers, Steps or Variables.</summary>
    public string Section { get; }
    /// <summary>Where it sits in its section, like "Twitch > Raid". The list shows it as a heading.</summary>
    public string Group { get; }
    public string Title { get; }
    public string Glyph { get; }
    public string Intro { get; }
    public IReadOnlyList<HelpBlock> Blocks { get; }

    /// <summary>"Triggers > Twitch > Raid", over the title.</summary>
    public string Crumb => Group.Length == 0 ? Section : $"{Section} > {Group}";

    /// <summary>Everything search looks in, in lower case.</summary>
    internal string Haystack { get; }

    public TriggerInfo? Trigger { get; init; }
    public StepInfo? Step { get; init; }
    /// <summary>The page kind, like RecipesViewModel, for a page article.</summary>
    public string? PageKey { get; init; }
    /// <summary>The variable's name without percent signs, for a variable article.</summary>
    public string? Variable { get; init; }
    /// <summary>A variable a step sets while a run goes: Try it has no value for it, since no step runs there.</summary>
    public bool SetByStep { get; init; }

    public override string ToString() => Title;

    static IEnumerable<string> BlockWords(HelpBlock b) => b switch
    {
        HelpText t => [t.Text],
        HelpHeading h => [h.Text],
        HelpTipText t => [t.Text],
        HelpNumbered n => n.Steps.Select(s => s.Text),
        HelpTable t => t.Lines.SelectMany(l => new[] { l.Name, l.Text }),
        _ => [],
    };
}

/// <summary>A page for the Help page's Pages section: its help, its title and place in the menu, and how to open it.</summary>
public sealed record HelpPageEntry(string Key, string Title, string Place, string Glyph);

/// <summary>
/// Builds every Help article from what Cuetra already knows, so Help cannot fall behind the app: the
/// ? card of every page, every trigger and step in the Add menus (mods included), every variable in the
/// Variables window, and the guides in HelpGuides.
/// </summary>
public static class HelpLibrary
{
    public const string Guides = "Guides";
    public const string Pages = "Pages";
    public const string Triggers = "Triggers";
    public const string Steps = "Steps";
    public const string Variables = "Variables";
    public static readonly IReadOnlyList<string> Sections = [Guides, Pages, Triggers, Steps, Variables];

    public static string PageId(string key) => "page:" + key;
    public static string TriggerId(TriggerInfo t) => "trigger:" + t.Id;
    public static string StepId(StepInfo s) => "step:" + s.Kind;
    public static string VariableId(string name) => "var:" + name.Trim('%').ToLowerInvariant();

    /// <summary>Every article, in section order. Pages not in the list still get an article from their ? card.</summary>
    public static IReadOnlyList<HelpArticle> Build(IEnumerable<HelpPageEntry> pages) =>
        Build(pages, Catalog.AllTriggers, Catalog.AllSteps, VariableWiki.Build());

    internal static IReadOnlyList<HelpArticle> Build(IEnumerable<HelpPageEntry> pages, IReadOnlyList<TriggerInfo> triggers, IReadOnlyList<StepInfo> steps, IReadOnlyList<WikiEntry> variables)
    {
        var list = new List<HelpArticle>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(HelpArticle a) { if (seen.Add(a.Id)) list.Add(a); }

        // Links to triggers and steps go by the path the Variables window names them with.
        var triggerByPath = triggers.GroupBy(t => t.Path).ToDictionary(g => g.Key, g => TriggerId(g.First()));
        var stepByPath = steps.GroupBy(s => s.Path).ToDictionary(g => g.Key, g => StepId(g.First()));
        var knownVariables = variables.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var g in HelpGuides.All) Add(g);

        foreach (var p in pages)
            if (HelpTopics.ForKey(p.Key) is { } topic) Add(PageArticle(p.Key, p.Title, p.Place, p.Glyph, topic));
        // A page without a menu entry (Credits, Chat overlay, the PNG Tuber) still has its help.
        foreach (var topic in HelpTopics.All.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase))
            if (topic.Key is { } key) Add(PageArticle(key, topic.Title, "", Glyphs.Document, topic));

        foreach (var t in triggers) Add(TriggerArticle(t, knownVariables));
        var setsBy = variables.Where(v => v.FromStep)
            .SelectMany(v => v.SetBy.Select(path => (path, v)))
            .GroupBy(x => x.path).ToDictionary(g => g.Key, g => g.Select(x => x.v).ToList());
        foreach (var s in steps) Add(StepArticle(s, setsBy.GetValueOrDefault(s.Path) ?? []));
        foreach (var v in variables) Add(VariableArticle(v, v.FromStep ? stepByPath : triggerByPath));
        return list;
    }

    static HelpArticle PageArticle(string key, string title, string place, string glyph, HelpTopic topic)
    {
        var blocks = new List<HelpBlock>();
        if (topic.HasSteps) blocks.Add(new HelpNumbered(topic.Numbered));
        if (topic.HasTip) blocks.Add(new HelpTipText(topic.Tip!));
        var group = place.Length == 0 || place == title ? "" : place;
        return new HelpArticle(PageId(key), Pages, group, title, glyph, topic.Intro, blocks, topic.Title) { PageKey = key };
    }

    /// <summary>Raid Start and Raid Cancelled: Twitch tells apps about neither, so Cuetra fires them for the raids it starts.</summary>
    internal const string RaidNote = "Fires when Cuetra starts or cancels a raid: a Start raid or Cancel raid step, or /raid and /unraid in Cuetra's Chat window. Twitch does not tell apps about a raid started on Twitch itself, so that one does not fire it.";

    /// <summary>How a trigger reaches Cuetra, in a streamer's words.</summary>
    internal static string Arrives(TriggerInfo t) => !t.Live
        ? $"Simulate only for now: Cuetra cannot hear this from {t.Category} yet. You can add it to a recipe and try it with Simulate."
        : t.Via switch
        {
            "twitch-chat" => "Fires live from Twitch chat once Twitch is signed in.",
            "twitch-eventsub" => "Fires live once you sign in to Twitch as the streamer.",
            "twitch-raid" => RaidNote,
            "cuetra" => "Cuetra fires this itself.",
            _ when t.Kind == TriggerKind.Command => "Fires when a viewer types the command in chat, on any platform you connect.",
            _ when t.Category.Equals(Core.Mods.ModHost.Area, StringComparison.OrdinalIgnoreCase) => "Comes from a mod. It fires while that mod is turned on.",
            _ => $"Fires live once {t.Category} is connected.",
        };

    static HelpArticle TriggerArticle(TriggerInfo t, HashSet<string> knownVariables)
    {
        var blocks = new List<HelpBlock> { new HelpText(Arrives(t)) };
        var vars = t.AllVariables;
        if (vars.Count > 0)
            blocks.Add(new HelpTable("Variables it gives you", vars.Select(v =>
                new HelpLine($"%{v}%", VariableHelp.Describe(v) ?? "", knownVariables.Contains(v) ? VariableId(v) : null)).ToList()) { Code = true });
        var group = t.Group is null ? t.Category : $"{t.Category} > {t.Group}";
        return new HelpArticle(TriggerId(t), Triggers, group, t.Title, RecipesViewModel.TriggerAreaGlyph(t.Category) ?? Glyphs.Triggers, Sentence(t.Description), blocks, t.Type ?? t.Id) { Trigger = t };
    }

    static HelpArticle StepArticle(StepInfo s, IReadOnlyList<WikiEntry> sets)
    {
        var blocks = new List<HelpBlock>();
        if (s.Children == StepChildren.ThenElse) blocks.Add(new HelpText("It has a True result and a False result. Put the steps for each inside them."));
        else if (s.Children == StepChildren.Inside) blocks.Add(new HelpText("It holds other steps. Drag steps into it, or right-click it and pick Add."));
        if (s.Args.Count > 0)
            blocks.Add(new HelpTable("Settings", s.Args.Select(a => new HelpLine(a.Required ? a.Label + " (needed)" : a.Label, a.Help ?? "")).ToList()));
        if (sets.Count > 0)
            blocks.Add(new HelpTable("Variables it sets", sets.Select(v => new HelpLine(v.Usage, v.Meaning, VariableId(v.Name))).ToList()) { Code = true });
        var group = s.Group is null ? s.Category : $"{s.Category} > {s.Group}";
        return new HelpArticle(StepId(s), Steps, group, s.Title, Glyphs.Checklist, Sentence(s.Description), blocks, $"{s.Kind} {s.Also}") { Step = s };
    }

    static HelpArticle VariableArticle(WikiEntry v, IReadOnlyDictionary<string, string> links)
    {
        var blocks = new List<HelpBlock>();
        if (v.HasExample) blocks.Add(new HelpText($"Example: {v.Example}"));
        if (!v.AnyPlatform) blocks.Add(new HelpText("On " + string.Join(", ", v.Platforms) + "."));
        if (v.IsEveryRun) blocks.Add(new HelpText("Every recipe run has it, whatever started it."));
        if (v.SetBy.Count > 0)
            blocks.Add(new HelpTable(v.SetByTitle, v.SetBy.Select(path => new HelpLine(path, "", links.GetValueOrDefault(path))).ToList()));
        blocks.Add(new HelpTipText($"Type {v.Usage} in any step setting, or press the variable button beside it to pick one."));
        return new HelpArticle(VariableId(v.Name), Variables, v.Section, v.Usage, Glyphs.Variables, Sentence(v.Meaning), blocks, v.Name + " " + VariableWiki.Words(v.Name)) { Variable = v.Name, SetByStep = v.FromStep };
    }

    static string Sentence(string s)
    {
        s = s.Trim();
        return s.Length == 0 || s.EndsWith('.') || s.EndsWith('?') || s.EndsWith('!') || s.EndsWith(')') ? s : s + ".";
    }

    /// <summary>
    /// The articles that match, best first: titles that start with what was typed, then any word of the
    /// title, then letters in order, then articles with every typed word somewhere inside them.
    /// Percent signs are ignored, so %rawInput% finds the rawInput variable.
    /// </summary>
    public static IReadOnlyList<HelpArticle> Search(IEnumerable<HelpArticle> articles, string query, int max = 200)
    {
        var q = query.Replace("%", "").Trim();
        if (q.Length == 0) return [];
        var words = q.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return articles
            .Select(a => (Article: a, Score: Score(a, q, words)))
            .Where(x => x.Score >= 0)
            .OrderBy(x => x.Score).ThenBy(x => SectionRank(x.Article.Section)).ThenBy(x => x.Article.Title.Length)
            .Select(x => x.Article).Take(max).ToList();
    }

    static int Score(HelpArticle a, string q, string[] words)
    {
        var title = CommandPalette.Score(a.Title.Replace("%", ""), q);
        if (title is >= 0 and <= 2) return title;
        if (words.All(w => a.Haystack.Contains(w, StringComparison.Ordinal))) return 3 + (title < 0 ? 1 : 0);
        return title >= 0 && q.Length >= 3 ? 5 : -1;
    }

    internal static int SectionRank(string section) => Sections.ToList().IndexOf(section) is var i and >= 0 ? i : Sections.Count;
}
