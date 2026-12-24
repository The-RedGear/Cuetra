using System.Collections.ObjectModel;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

public sealed record GroupRow(string Name, bool IsAutomatic, string Members, string Kind);

public sealed record MemberRow(string Login, string Platform, string UserId, string Status);

/// <summary>
/// Viewers > Groups: the automatic role groups and your own. Custom groups hold viewers you add by
/// name (or from the Viewers page); First Words and other features can treat each group differently.
/// </summary>
public sealed class ViewerGroupsViewModel : PageViewModel, IRowMenus, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    GroupRow? _selected;
    string _newMember = "";
    string? _message;

    public ViewerGroupsViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        NewGroup = new RelayCommand(() => Act(() =>
        {
            var p = new PromptDialog("New viewer group", "Group name", "", "Add", t => t.Length == 0 ? "Type a name, like Regulars." : null);
            _ui.ShowDialog(p);
            if (!p.Accepted) return;
            var g = _s.Host.Groups.Create(p.Text);
            Fill();
            Selected = Groups.FirstOrDefault(x => x.Name == g.Name);
        }));
        AddMember = new RelayCommand(() => Act(() =>
        {
            if (Selected is not { IsAutomatic: false } g) return;
            _s.Host.Groups.Add(g.Name, "twitch", null, NewMember);
            NewMember = "";
        }), () => Selected is { IsAutomatic: false });
        s.Host.Groups.Changed += () => ui.Post(Fill);
        Fill();
    }

    public override string Title => "Viewer Groups";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New viewer group", () => NewGroup.Execute(null), Glyphs.Add),
    };
    public override string? Subtitle => "Role groups fill themselves. Make your own, like Regulars, and add viewers by name or from the Viewers page.";

    public ObservableCollection<GroupRow> Groups { get; } = new();
    public ObservableCollection<MemberRow> Members { get; } = new();
    public RelayCommand NewGroup { get; }
    public RelayCommand AddMember { get; }
    public string NewMember { get => _newMember; set => Set(ref _newMember, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public bool CanEditMembers => Selected is { IsAutomatic: false };
    public string MembersTitle => Selected is null ? "Members" : Selected.IsAutomatic ? $"{Selected.Name}: automatic" : $"{Selected.Name}: {Members.Count} member(s)";
    public string? AutomaticNote => Selected is { IsAutomatic: true } g
        ? g.Name == "Everyone" ? "Everyone is in this group." : $"Viewers are in {g.Name} when Twitch says they have that role. Nothing to add by hand."
        : null;

    public GroupRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            FillMembers();
            AddMember.NotifyCanExecuteChanged();
            Raise(nameof(CanEditMembers));
            Raise(nameof(AutomaticNote));
        }
    }

    public override void OnShown() => Fill();

    void Fill()
    {
        var keep = _selected?.Name;
        Groups.Clear();
        foreach (var g in _s.Host.Groups.All)
            Groups.Add(new GroupRow(g.Name, g.IsAutomatic, g.IsAutomatic ? "automatic" : g.Members.Count.ToString(), g.IsAutomatic ? "Role" : "Yours"));
        _selected = null;
        Selected = Groups.FirstOrDefault(g => g.Name == keep) ?? Groups.FirstOrDefault();
    }

    void FillMembers()
    {
        Members.Clear();
        if (_selected is { IsAutomatic: false } && _s.Host.Groups.Find(_selected.Name) is { } g)
            foreach (var m in g.Members.OrderBy(m => m.Login))
                Members.Add(new MemberRow(m.Login, m.Platform, m.UserId, m.UserId.Length == 0 ? "Waiting for them to chat" : "Known"));
        Raise(nameof(MembersTitle));
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        GroupRow { IsAutomatic: false } g => new[]
        {
            MenuEntry.Do("Rename...", () => Act(() =>
            {
                var p = new PromptDialog("Rename group", "Group name", g.Name, "Rename", t => t.Length == 0 ? "Type a name." : null);
                _ui.ShowDialog(p);
                if (p.Accepted) _s.Host.Groups.Rename(g.Name, p.Text);
            }), Glyphs.Edit),
            MenuEntry.Do("Delete", () =>
            {
                var c = new ConfirmDialog("Delete group", $"Delete {g.Name}? Its {g.Members} member(s) stay viewers; they just leave the group.", "Delete");
                _ui.ShowDialog(c);
                if (c.Accepted) _s.Host.Groups.Delete(g.Name);
            }, Glyphs.Delete),
        },
        MemberRow m when Selected is { IsAutomatic: false } g => new[]
        {
            MenuEntry.Do($"Remove {m.Login} from {g.Name}", () => _s.Host.Groups.Remove(g.Name, m.Platform, m.UserId.Length > 0 ? m.UserId : m.Login), Glyphs.Delete),
            MenuEntry.Do("Copy name", () => _ui.CopyText(m.Login), Glyphs.Copy),
        },
        _ => null,
    };

    void Act(Action a)
    {
        try { Message = null; a(); }
        catch (ArgumentException ex) { Message = ex.Message; }
    }
}

public sealed class OverlayPage(AppSession session, IShellServices? ui = null) : PageViewModel, IPageMenu
{
    public override string Title => "Browser alerts";

    /// <summary>The right-click menu: a test alert, and the address to paste into OBS.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Show a test alert", () => Test.Execute(null), Glyphs.Play),
        MenuEntry.Do("Copy the browser source address", () => ui?.CopyText(Url), Glyphs.Copy, ui is not null),
    };
    public string Url => session.Host.Overlay.Url;
    public RelayCommand Test => new(() => {
        session.Host.Overlay.Show("Cuetra test alert");
        session.Host.Activity.Info("overlay", "Test alert shown for five seconds.");
    });
}

public sealed class FirstWordsRuleRow : ObservableObject
{
    string _group;
    bool _fire;
    string _greeting;

    readonly Action? _changed;

    public FirstWordsRuleRow(FirstWordsRule r, Action? changed = null)
    {
        _changed = changed;
        _group = r.Group;
        _fire = r.Action == FirstWordsAction.Fire;
        _greeting = r.Greeting ?? "";
    }

    public string Group { get => _group; set { if (Set(ref _group, value)) _changed?.Invoke(); } }

    /// <summary>On: raise First Words (and greet). Off: skip viewers in this group.</summary>
    public bool Fire { get => _fire; set { if (Set(ref _fire, value)) _changed?.Invoke(); } }
    public string Greeting { get => _greeting; set { if (Set(ref _greeting, value)) _changed?.Invoke(); } }

    public FirstWordsRule ToRule() => new()
    {
        Group = Group.Trim(),
        Action = Fire ? FirstWordsAction.Fire : FirstWordsAction.Skip,
        Greeting = string.IsNullOrWhiteSpace(Greeting) ? null : Greeting.Trim(),
    };
}

public sealed class PlatformToggle(string platform, string name, Action changed) : ObservableObject
{
    bool _on;
    public string Platform { get; } = platform;
    public string Name { get; } = name;
    public bool On { get => _on; set { if (Set(ref _on, value)) changed(); } }
    internal void Init(bool on) => _on = on;
}

public sealed record SpokenRow(string Name, string Platform, string UserId, string Group, string Result, string When);

/// <summary>
/// Services > First Words. A viewer's first message this session raises a chat.first event for
/// recipes, and can greet them. Pick the platforms, and decide per viewer group: rules are checked
/// top to bottom and the first group the viewer is in decides.
/// </summary>
public sealed class FirstWordsViewModel : PageViewModel, IRowMenus, ISavesEdits, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    bool _enabled, _ignoreBots;
    string? _message;

    public FirstWordsViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        Save = new RelayCommand(() => { SaveEdits(); Message = "Saved."; });
        AddRule = new RelayCommand(() => { Rules.Insert(Math.Max(0, Rules.Count - 1), new FirstWordsRuleRow(new FirstWordsRule { Group = FirstFreeGroup() }, SaveEdits)); SaveEdits(); });
        Reset = new RelayCommand(() => { _s.Host.FirstWords.Reset(); Message = "Reset. Everyone's next message counts as their first."; });
        s.Host.FirstWords.Changed += () => ui.Post(FillSpoken);
        s.Host.Groups.Changed += () => ui.Post(() => Raise(nameof(GroupNames)));
        Load();
    }

    public override string Title => "First Words";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Add a rule", () => AddRule.Execute(null), Glyphs.Add),
        MenuEntry.Do("Start fresh: everyone's next message counts as their first", () => Reset.Execute(null), Glyphs.Reload),
    };
    public override string? Subtitle => "Greet each viewer's first message of the stream. Add an event trigger of type First Words to a recipe, or type a greeting here.";

    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) SaveEdits(); } }
    public bool IgnoreBots { get => _ignoreBots; set { if (Set(ref _ignoreBots, value)) SaveEdits(); } }
    public ObservableCollection<PlatformToggle> Platforms { get; } = new();
    public ObservableCollection<FirstWordsRuleRow> Rules { get; } = new();
    public ObservableCollection<SpokenRow> Spoken { get; } = new();
    public IReadOnlyList<string> GroupNames => _s.Host.Groups.All.Select(g => g.Name).ToList();
    public string SpokenTitle => Spoken.Count == 1 ? "1 viewer has spoken this session" : $"{Spoken.Count} viewers have spoken this session";
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public RelayCommand Save { get; }
    public RelayCommand AddRule { get; }
    public RelayCommand Reset { get; }

    public override void OnShown() => FillSpoken();

    void Load()
    {
        var st = _s.Host.FirstWords.Settings;
        _enabled = st.Enabled;
        _ignoreBots = st.IgnoreBots;
        Platforms.Clear();
        // Every platform Cuetra can connect to. All on when none are listed.
        foreach (var (id, name) in new[] { ("twitch", "Twitch") })
        {
            var t = new PlatformToggle(id, name, SaveEdits);
            t.Init(st.Platforms is null || st.Platforms.Contains(id, StringComparer.OrdinalIgnoreCase));
            Platforms.Add(t);
        }
        Rules.Clear();
        foreach (var r in st.Rules) Rules.Add(new FirstWordsRuleRow(r, SaveEdits));
        if (Rules.Count == 0) Rules.Add(new FirstWordsRuleRow(new FirstWordsRule(), SaveEdits));
        Raise(nameof(Enabled));
        Raise(nameof(IgnoreBots));
        FillSpoken();
    }

    void FillSpoken()
    {
        Spoken.Clear();
        foreach (var v in _s.Host.FirstWords.Spoken())
            Spoken.Add(new SpokenRow(v.Name, v.Platform, v.UserId, v.Group.Length == 0 ? "Everyone" : v.Group, v.Fired ? "Greeted" : "Skipped", v.At.ToLocalTime().ToString("t")));
        Raise(nameof(SpokenTitle));
    }

    string FirstFreeGroup() => GroupNames.FirstOrDefault(n => !Rules.Any(r => r.Group == n)) ?? "Everyone";

    public void SaveEdits()
    {
        var on = Platforms.Where(p => p.On).Select(p => p.Platform).ToList();
        _s.Host.FirstWords.Save(new FirstWordsSettings
        {
            Enabled = _enabled,
            IgnoreBots = _ignoreBots,
            // All platforms on is stored as "all", so a platform added later is on too.
            Platforms = on.Count == Platforms.Count ? null : on,
            Rules = Rules.Select(r => r.ToRule()).ToList(),
        });
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        FirstWordsRuleRow r => new[]
        {
            MenuEntry.Do("Move up", () => Move(r, -1), "", Rules.IndexOf(r) > 0),
            MenuEntry.Do("Move down", () => Move(r, +1), "", Rules.IndexOf(r) < Rules.Count - 1),
            MenuEntry.Separator,
            MenuEntry.Do("Add rule", () => AddRule.Execute(null), Glyphs.Add),
            MenuEntry.Do("Delete rule", () => { Rules.Remove(r); SaveEdits(); }, Glyphs.Delete, Rules.Count > 1),
        },
        SpokenRow v => new[]
        {
            MenuEntry.Do($"Forget {v.Name}", () => _s.Host.FirstWords.Forget(v.Platform, v.UserId), Glyphs.Reload),
            MenuEntry.Do("Copy name", () => _ui.CopyText(v.Name), Glyphs.Copy),
        },
        _ => null,
    };

    void Move(FirstWordsRuleRow r, int by)
    {
        var at = Rules.IndexOf(r);
        var to = at + by;
        if (at < 0 || to < 0 || to >= Rules.Count) return;
        Rules.Move(at, to);
        SaveEdits();
    }
}
