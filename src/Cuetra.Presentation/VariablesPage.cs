using System.Collections.ObjectModel;
using Cuetra.Core.Points;
using Cuetra.Core.Templating;
using Cuetra.Core.Variables;

namespace Cuetra.Presentation;

public sealed class GlobalVariableRow : ObservableObject, IHasMenu
{
    readonly VariablesViewModel _page;

    public GlobalVariableRow(GlobalVariable v, VariablesViewModel page)
    {
        Variable = v;
        _page = page;
    }

    public GlobalVariable Variable { get; }
    public string Name => Variable.Name;
    public string Value => Variable.Value;
    public string Type => VariablesViewModel.TypeOf(Variable.Value);
    public string Usage => $"%global.{Variable.Name}%";
    public bool Remembered => Variable.Remembered;
    public string Lifetime => Variable.Remembered ? "Remembered" : "Until restart";
    public string Updated => Variable.UpdatedAt.ToLocalTime().ToString("g");

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do($"Copy {Usage}", () => _page.CopyUsage(Usage), Glyphs.Copy),
        MenuEntry.Do("Copy value", () => _page.CopyUsage(Value), Glyphs.Copy, Value.Length > 0),
        MenuEntry.Do("Change value...", () => _page.EditGlobal(this), Glyphs.Edit),
        MenuEntry.Check("Remember after restart", Remembered, () => _page.ToggleRemember(this)),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.DeleteGlobal(this), Glyphs.Delete),
    };
}

public sealed class ViewerVariableRow(ViewerVariable v, VariablesViewModel page) : IHasMenu
{
    public ViewerVariable Variable { get; } = v;
    public string Viewer => Variable.Login ?? Variable.UserId;
    public string Platform => Variable.Platform;
    public string Name => Variable.Name;
    public string Value => Variable.Value;
    public string Type => VariablesViewModel.TypeOf(Variable.Value);
    public string Usage => $"%viewer.{Variable.Name}%";
    public string Updated => Variable.UpdatedAt.ToLocalTime().ToString("g");

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do($"Copy {Usage}", () => page.CopyUsage(Usage), Glyphs.Copy),
        MenuEntry.Do("Copy value", () => page.CopyUsage(Value), Glyphs.Copy, Value.Length > 0),
        MenuEntry.Do("Change value...", () => page.EditViewer(this), Glyphs.Edit),
        MenuEntry.Separator,
        MenuEntry.Do($"Delete for {Viewer}", () => page.DeleteViewer(this), Glyphs.Delete),
    };
}

/// <summary>A built-in run variable, for the reference list.</summary>
public sealed record RunVariableInfo(string Name, string Example, string Meaning)
{
    public string Usage => $"%{Name}%";
}

/// <summary>One of the three kinds of variables, explained in plain words at the top of the window.</summary>
public sealed record VariableKind(string Glyph, string Name, string Lives, string Example, string Explanation);

/// <summary>
/// The Variables window. Most people meet variables for the first time here, so it starts with what
/// they are: a name in percent signs that Cuetra swaps for a value when the recipe runs. Then the
/// three kinds, how long each one lives, live tables you can edit, and a box to try templates in.
/// </summary>
public sealed class VariablesViewModel : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly VariableStore _store;
    string _filter = "";
    string _newName = "";
    string _newValue = "";
    bool _newRemembered = true;
    string _tryText = "Hi %user%! Deaths so far: %global.deaths%";
    string? _message;
    int _tab;

    public VariablesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _store = s.Host.Variables;
        AddGlobal = new RelayCommand(DoAddGlobal);
        Refresh = new RelayCommand(Fill);
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Variables));
        CopyRunVariable = new RelayCommand(p => { if (p is RunVariableInfo r) CopyUsage(r.Usage); });
        _store.Changed += () => ui.Post(Fill);
        Fill();
    }

    public override string Title => "Variables";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Refresh", () => Refresh.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Open the variables folder", () => OpenFolder.Execute(null), Glyphs.Folder),
    };
    public override string? Subtitle => "Names in %percent signs% that Cuetra replaces with a value when a recipe runs.";

    public IReadOnlyList<VariableKind> Kinds { get; } = new[]
    {
        new VariableKind(Glyphs.Recipes, "Run variables", "One run of one recipe",
            "Hi %user%, you said %message%",
            "Filled in by whatever started the recipe: who chatted, what they said, how many raided. A set step can add your own. Gone when the run ends."),
        new VariableKind(Glyphs.Platforms, "Global variables", "Until you change them",
            "Deaths: %global.deaths%",
            "One value every recipe shares. A !death command adds 1, a !deaths command reads it. Remembered after a restart unless you say otherwise."),
        new VariableKind(Glyphs.People, "Viewer variables", "Forever, one per viewer",
            "%user% has hugged %viewer.hugs% times",
            "A value for each viewer, like their own counter or favorite color. Cuetra picks the value for whoever started the recipe."),
    };

    public IReadOnlyList<RunVariableInfo> RunVariables => BuiltIns;

    /// <summary>The run variables most recipes have, with a sample and what they mean. The Variables panel uses them too.</summary>
    public static readonly IReadOnlyList<RunVariableInfo> BuiltIns = new[]
    {
        new RunVariableInfo("user", "Alice", "Display name of the viewer"),
        new RunVariableInfo("userName", "alice", "Their login, lowercase"),
        new RunVariableInfo("userId", "12345678", "Their id on the platform"),
        new RunVariableInfo("message", "!so bob nice stream", "The whole chat message"),
        new RunVariableInfo("command", "!so", "The command word"),
        new RunVariableInfo("rawInput", "bob nice stream", "Everything after the command"),
        new RunVariableInfo("input0", "bob", "First word after the command (input1, input2...)"),
        new RunVariableInfo("inputCount", "3", "How many words came after the command"),
        new RunVariableInfo("targetUser", "bob", "First word after the command, without @"),
        new RunVariableInfo("isMod", "false", "true or false (also isVip, isSub, isBroadcaster)"),
        new RunVariableInfo("channel", "redgear", "Channel it happened in"),
        new RunVariableInfo("platform", "twitch", "Where it happened"),
        new RunVariableInfo("viewers", "42", "Raids: how many viewers came"),
        new RunVariableInfo("months", "6", "Subs and resubs: months subscribed"),
        new RunVariableInfo("tier", "1000", "Subs: the tier"),
        new RunVariableInfo("recipient", "carol", "Gift subs: who got it"),
        new RunVariableInfo("timerName", "Be right back", "Timer triggers: the timer"),
        new RunVariableInfo("balance", "120", "After a points step: the viewer's balance"),
        new RunVariableInfo("value", "7", "After a global or viewer step: the new value"),
        new RunVariableInfo("recipeName", "Shout out", "The recipe that is running"),
        new RunVariableInfo("runId", "a1b2c3", "Id of this run, shown in Activity"),
        new RunVariableInfo("voices", "Plankton, Spongebob", "Your voices that are on (voiceCount, voiceTags)"),
        new RunVariableInfo("viewerVoices", "Plankton", "Voices viewers can pick in chat (viewerVoiceCount)"),
        new RunVariableInfo("sounds", "boom, horn", "Your sounds that are on (soundCount, soundTags)"),
    };

    public ObservableCollection<GlobalVariableRow> Globals { get; } = new();
    public ObservableCollection<ViewerVariableRow> ViewerValues { get; } = new();
    public bool HasGlobals => Globals.Count > 0;
    public bool HasViewerValues => ViewerValues.Count > 0;

    /// <summary>0 remembered globals, 1 globals kept until restart, 2 viewer values, 3 built-in run variables.</summary>
    public int Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            Raise(nameof(OnGlobalsTab));
            if (value is 0 or 1) NewRemembered = value == 0; // Add makes the kind of the tab you are on
            Fill();
        }
    }

    public bool OnGlobalsTab => _tab is 0 or 1;
    public string RememberedTab => $"Remembered ({_store.Globals.Count(g => g.Remembered)})";
    public string TemporaryTab => $"Until restart ({_store.Globals.Count(g => !g.Remembered)})";
    public string ViewerTab => $"Per viewer ({_store.ViewerVariables.Count})";

    /// <summary>What a value looks like, for the Type column: whole number, number, yes or no, list, object, text or empty.</summary>
    public static string TypeOf(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) return "empty";
        if (long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _)) return "whole number";
        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return "number";
        if (bool.TryParse(v, out _)) return "yes or no";
        if (v.StartsWith('[') && v.EndsWith(']')) return "list";
        if (v.StartsWith('{') && v.EndsWith('}')) return "object";
        return "text";
    }

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Fill(); } }
    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string NewValue { get => _newValue; set => Set(ref _newValue, value); }
    public bool NewRemembered { get => _newRemembered; set => Set(ref _newRemembered, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>The "try it" box: type any text with variables and see what a recipe would send.</summary>
    public string TryText { get => _tryText; set { if (Set(ref _tryText, value)) { Raise(nameof(TryResult)); Raise(nameof(TryMissing)); } } }

    public string TryResult => Preview(out _);

    public string TryMissing
    {
        get
        {
            Preview(out var missing);
            return missing.Count == 0 ? "" : $"Not a variable: {string.Join(", ", missing.Select(m => $"%{m}%"))}. Check the spelling, or set it first.";
        }
    }

    public RelayCommand AddGlobal { get; }
    public RelayCommand Refresh { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand CopyRunVariable { get; }

    public override void OnShown() => Fill();

    void Fill()
    {
        var f = _filter.Trim();
        bool Match(string a, string b) => f.Length == 0 || a.Contains(f, StringComparison.OrdinalIgnoreCase) || b.Contains(f, StringComparison.OrdinalIgnoreCase);
        Globals.Clear();
        foreach (var g in _store.Globals.Where(g => Match(g.Name, g.Value) && g.Remembered == (_tab != 1))) Globals.Add(new GlobalVariableRow(g, this));
        ViewerValues.Clear();
        foreach (var v in _store.ViewerVariables.Where(v => Match(v.Name, v.Login ?? v.UserId))) ViewerValues.Add(new ViewerVariableRow(v, this));
        Raise(nameof(HasGlobals));
        Raise(nameof(HasViewerValues));
        Raise(nameof(RememberedTab));
        Raise(nameof(TemporaryTab));
        Raise(nameof(ViewerTab));
        Raise(nameof(TryResult));
        Raise(nameof(TryMissing));
    }

    string Preview(out IReadOnlyList<string> missing)
    {
        var sample = RunVariables.ToDictionary(r => r.Name, r => (object?)r.Example, StringComparer.OrdinalIgnoreCase);
        return Template.Render(_tryText, name =>
        {
            if (sample.TryGetValue(name, out var v)) return (true, v);
            if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase)) return (true, _store.GetGlobal(name[7..])?.Value ?? "");
            if (name.StartsWith("viewer.", StringComparison.OrdinalIgnoreCase)) return (true, "");
            return (false, null);
        }, out missing);
    }

    void DoAddGlobal()
    {
        var name = _newName.Trim().TrimStart('%').TrimEnd('%');
        if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase)) name = name[7..];
        if (!VariableStore.IsValidName(name))
        {
            Message = name.Length == 0 ? "Type a name first, like deaths." : $"\"{name}\" cannot be a name. Use letters, digits and _ - . : only.";
            return;
        }
        _store.SetGlobal(name, _newValue, _newRemembered);
        Message = $"Added {name}. Use it in any recipe as %global.{name}%.";
        NewName = "";
        NewValue = "";
    }

    internal void CopyUsage(string usage)
    {
        _ui.CopyText(usage);
        Message = $"Copied {usage}. Paste it into any text in a recipe.";
    }

    internal void EditGlobal(GlobalVariableRow row)
    {
        var prompt = new PromptDialog($"Change global.{row.Name}", "Value", row.Value, "Save", _ => null);
        _ui.ShowDialog(prompt);
        if (prompt.Accepted) _store.SetGlobal(row.Name, prompt.Text);
    }

    internal void ToggleRemember(GlobalVariableRow row) => _store.SetGlobal(row.Name, row.Value, !row.Remembered);

    internal void DeleteGlobal(GlobalVariableRow row)
    {
        _store.DeleteGlobal(row.Name);
        Message = $"Deleted global.{row.Name}. Recipes that read it now get an empty value.";
    }

    internal void EditViewer(ViewerVariableRow row)
    {
        var prompt = new PromptDialog($"Change viewer.{row.Name} for {row.Viewer}", "Value", row.Value, "Save", _ => null);
        _ui.ShowDialog(prompt);
        if (prompt.Accepted) _store.SetViewer(row.Variable.Viewer, row.Variable.Login, row.Name, prompt.Text);
    }

    internal void DeleteViewer(ViewerVariableRow row) => _store.DeleteViewer(row.Variable.Viewer, row.Name);
}
