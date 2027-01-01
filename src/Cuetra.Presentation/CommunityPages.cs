using System.Collections.ObjectModel;
using Cuetra.Core.Events;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>One group in the list on the left of Viewer Groups.</summary>
public sealed record GroupRow(string Name, bool IsAutomatic, string Members, string Kind)
{
    /// <summary>The list's section: From Twitch roles, Your groups, or Built in.</summary>
    public string Section => Kind switch { "Role" => "From Twitch roles", "Yours" => "Your groups", _ => "Built in" };
    public string Description { get; init; } = "";
    public IconImage Image { get; init; } = IconImage.None;
    public string? Color { get; init; }
    /// <summary>The first group of its section, which shows the section's name above it.</summary>
    public bool StartsSection { get; init; }
}

/// <summary>
/// One person in the selected group. Added says how they are in it: By hand, By rule, Broadcaster, Twitch list,
/// Badge in chat or Kept out. Note says what that means for them, like "not a mod on Twitch".
/// </summary>
public sealed record MemberRow(string Login, string Platform, string UserId, string Status, string Added)
{
    public GroupWay Way { get; init; }
    public string Note { get; init; } = "";
    public string LastSeen { get; init; } = "";
    public string PlatformName => Format.Platform(Platform);
    public bool IsKeptOut => Way == GroupWay.KeptOut;
}

/// <summary>One way into a group, with its switch: Twitch's list, the chat badge, you as broadcaster, rules, by hand.</summary>
public sealed class WayRow : ObservableObject
{
    readonly Action<bool>? _turn;
    bool _on;

    public WayRow(string title, string detail, int count, bool on, Action<bool>? turn, string glyph)
    {
        (Title, Detail, Count, _on, _turn, Glyph) = (title, detail, count, on, turn, glyph);
    }

    public string Title { get; }
    public string Detail { get; }
    public int Count { get; }
    public string CountText => Count == 1 ? "1 person" : $"{Count:N0} people";
    public string Glyph { get; }
    /// <summary>False for ways that are always on, like adding by hand.</summary>
    public bool CanTurn => _turn is not null;
    public bool On { get => _on; set { if (_turn is not null && Set(ref _on, value)) _turn(value); } }
    /// <summary>A button on the row, like Rules... Null shows none.</summary>
    public string? ActionText { get; init; }
    public RelayCommand? Action { get; init; }
    public bool HasAction => Action is not null;
}

/// <summary>A filter chip above the member table, with how many it shows.</summary>
public sealed record MemberFilter(string Key, string Title, int Count)
{
    public string Text => $"{Title}  {Count:N0}";
    public override string ToString() => Text;
}

/// <summary>
/// Viewers > Viewer Groups. Every group but Everyone works the same way: people get in by the ways you
/// leave on (Twitch's lists, the chat badge, rules), you add anyone by hand, and you keep anyone out,
/// whatever Twitch says. Broadcaster, Moderators, VIPs and Subscribers come with Cuetra; make your own too.
/// </summary>
public sealed class ViewerGroupsViewModel : PageViewModel, IRowMenus, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    GroupRow? _selected;
    string _newMember = "";
    string? _message;
    string _filter = "all";
    IReadOnlyList<MemberRow> _all = Array.Empty<MemberRow>();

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
            if (!CanEditMembers) return;
            var name = NewMember.Trim().TrimStart('@');
            if (name.Length == 0) throw new ArgumentException("Type a viewer's name, like gear_fan.");
            var kept = _all.FirstOrDefault(m => m.IsKeptOut && string.Equals(m.Login, name, StringComparison.OrdinalIgnoreCase));
            if (kept is not null) _s.Host.Groups.LetBackIn(Selected!.Name, kept.Platform, Id(kept));
            if (!_s.Host.Groups.Add(Selected!.Name, "twitch", null, name) && kept is null) Message = $"{name} is in {Selected.Name} already.";
            NewMember = "";
        }), () => CanEditMembers);
        EditRules = new RelayCommand(() => { if (CanEditMembers) _ui.ShowDialog(new GroupRulesDialog(_s.Host, Selected!.Name)); }, () => CanEditMembers);
        OpenSettings = new RelayCommand(() => { if (CanEditMembers) Settings(Selected!.Name); }, () => CanEditMembers);
        ReadFromTwitch = new AsyncCommand(async () =>
        {
            Message = null;
            if (_s.Twitch.Streamer is null) { Message = "Sign in to Twitch on Connections first, then Cuetra reads your moderators and VIPs."; return; }
            await _s.Twitch.ReadRolesAsync();
            Fill();
        }, ex => Message = ex.Message);
        ShowFilter = new RelayCommand(p => { if (p is MemberFilter f) Filter = f.Key; });
        s.Host.Groups.Changed += () => ui.Post(Fill);
        Fill();
    }

    public override string Title => "Viewer Groups";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New viewer group", () => NewGroup.Execute(null), Glyphs.Add),
        MenuEntry.Do("Read from Twitch again", () => ReadFromTwitch.Execute(null), Refresh),
    };
    public override string? Subtitle => "Cuetra moves viewers in by their Twitch roles, badges and rules. Add anyone by hand, or keep anyone out.";

    const string Refresh = "\uE72C";

    public ObservableCollection<GroupRow> Groups { get; } = new();
    public ObservableCollection<MemberRow> Members { get; } = new();
    public ObservableCollection<WayRow> Ways { get; } = new();
    public ObservableCollection<MemberFilter> Filters { get; } = new();
    public RelayCommand NewGroup { get; }
    public RelayCommand AddMember { get; }
    /// <summary>Opens the rules of the selected group, with a preview of who they match.</summary>
    public RelayCommand EditRules { get; }
    /// <summary>Name, icon and color, platforms, and whether people the rules added stay.</summary>
    public RelayCommand OpenSettings { get; }
    /// <summary>Reads your moderators and VIPs from Twitch now, instead of waiting for the next sign-in.</summary>
    public AsyncCommand ReadFromTwitch { get; }
    public RelayCommand ShowFilter { get; }
    /// <summary>The selected group's rules in one line, why they are paused, or that it has none.</summary>
    public string RulesText { get; private set; } = "";
    public string NewMember { get => _newMember; set => Set(ref _newMember, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    /// <summary>Every group but Everyone takes people by hand, rules and settings.</summary>
    public bool CanEditMembers => Selected is { } g && g.Name != "Everyone";
    public bool IsEveryone => Selected is { Name: "Everyone" };
    public string MembersTitle => Selected is null ? "Members" : IsEveryone ? "Everyone" : $"{Selected.Name}: {InCount} member(s)";
    /// <summary>Under the group's name: how many are in it, and when Twitch was last read.</summary>
    public string HeadLine { get; private set; } = "";
    public string? AutomaticNote => IsEveryone ? "Everyone is in this group: anybody in chat. There is nobody to add or keep out." : null;
    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) ShowMembers(); }
    }

    int InCount => _all.Count(m => !m.IsKeptOut);

    public GroupRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            _filter = "all";
            Raise(nameof(Filter));
            FillMembers();
            AddMember.NotifyCanExecuteChanged();
            EditRules.NotifyCanExecuteChanged();
            OpenSettings.NotifyCanExecuteChanged();
            Raise(nameof(CanEditMembers));
            Raise(nameof(IsEveryone));
            Raise(nameof(AutomaticNote));
        }
    }

    public override void OnShown() => Fill();

    void Fill()
    {
        var keep = _selected?.Name;
        var groups = _s.Host.Groups;
        var rows = groups.All.Select(g => new GroupRow(g.Name, g.IsAutomatic,
                g.IsEveryone ? "all" : Everybody(g).Count(m => !m.IsKeptOut).ToString(),
                g.IsEveryone ? "Built in" : g.IsAutomatic ? "Role" : "Yours")
            {
                Description = Describe(g),
                Image = Look(g),
                Color = g.Color ?? RoleColor(g.Role),
            })
            // Role groups first, as on the mockup; yours keep the order you made them in.
            .OrderBy(r => r.Kind switch { "Role" => 0, "Yours" => 1, _ => 2 }).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { StartsSection = i == 0 || rows[i - 1].Kind != rows[i].Kind };
        if (rows.SequenceEqual(Groups)) { FillMembers(); return; }
        Groups.Clear();
        foreach (var r in rows) Groups.Add(r);
        _selected = null;
        Selected = Groups.FirstOrDefault(g => g.Name == keep) ?? Groups.FirstOrDefault();
    }

    static string Describe(ViewerGroup g) => g.Role switch
    {
        Roles.Broadcaster => "You",
        Roles.Moderator => "Mods on your channel",
        Roles.Vip => "VIPs on your channel",
        Roles.Subscriber => "Subs and members",
        "*" => "Anybody in chat",
        _ => g.HasRules ? "By hand and by rules" : "By hand",
    };

    IconImage Look(ViewerGroup g) => g.Icon is { Length: > 0 } icon ? IconImage.Resolve(icon, _s.Host.Icons) : new IconImage("", RoleGlyph(g.Role), null);

    internal static string RoleGlyph(string? role) => role switch
    {
        Roles.Broadcaster => Glyphs.Camera,
        Roles.Moderator => Glyphs.Shield,
        Roles.Vip => "\uEB51",
        Roles.Subscriber => "\uE735",
        "*" => Glyphs.People,
        _ => Glyphs.Group,
    };

    internal static string? RoleColor(string? role) => role switch
    {
        Roles.Broadcaster => "#E91916",
        Roles.Moderator => "#00A03C",
        Roles.Vip => "#D3138E",
        Roles.Subscriber => "#7B45D6",
        _ => null,
    };

    /// <summary>Everyone in a group and how, with viewers Cuetra saw wearing the badge in chat added from viewer history.</summary>
    IReadOnlyList<MemberRow> Everybody(ViewerGroup g)
    {
        if (g.IsEveryone) return Array.Empty<MemberRow>();
        var groups = _s.Host.Groups;
        var history = _s.Host.ViewerHistory;
        var rows = groups.Entries(g.Name).Select(e => Row(g, e.Who, e.Way)).ToList();
        if (g.Role is { } role && !g.NoBadge)
        {
            var listed = new HashSet<(string, string)>(rows.Select(r => (r.Platform, r.UserId.Length > 0 ? r.UserId : "@" + r.Login.ToLowerInvariant())));
            foreach (var v in history.All())
            {
                if (!v.Roles.Contains(role, StringComparer.OrdinalIgnoreCase) || listed.Contains((v.Platform, v.UserId))) continue;
                if (!groups.IsIn(new Actor(v.Platform, v.UserId, v.Login, v.Name, v.Roles), g.Name)) continue;
                rows.Add(Row(g, new GroupMember { Platform = v.Platform, UserId = v.UserId, Login = v.Login }, GroupWay.Badge));
            }
        }
        return rows;

        MemberRow Row(ViewerGroup g, GroupMember m, GroupWay way)
        {
            var seen = m.UserId.Length > 0 ? history.Find(new Core.Points.ViewerKey(m.Platform, m.UserId)) : null;
            return new MemberRow(m.Login, m.Platform, m.UserId, m.UserId.Length == 0 ? "Waiting for them to chat" : "Known", WayText(way))
            {
                Way = way,
                Note = WayNote(g, m, way),
                LastSeen = seen?.LastSeen is { } at ? Format.Ago(at, _s.Host.Time.GetUtcNow()) : m.UserId.Length == 0 ? "Not yet" : "",
            };
        }
    }

    static string WayText(GroupWay way) => way switch
    {
        GroupWay.ByHand => "By hand",
        GroupWay.ByRule => "By rule",
        GroupWay.Broadcaster => "Broadcaster",
        GroupWay.List => "Twitch list",
        GroupWay.Badge => "Badge in chat",
        _ => "Kept out",
    };

    string WayNote(ViewerGroup g, GroupMember m, GroupWay way)
    {
        var real = new Actor(m.Platform, m.UserId, m.Login, m.Login, Array.Empty<string>());
        var role = g.Role;
        return way switch
        {
            GroupWay.ByHand when role is Roles.Moderator or Roles.Vip && !_s.Host.Groups.HasRole(real, role) => $"not a {(role == Roles.Moderator ? "mod" : "VIP")} on Twitch",
            GroupWay.ByHand when m.UserId.Length == 0 => "waiting for them to chat",
            GroupWay.KeptOut when role is Roles.Moderator or Roles.Vip && _s.Host.Groups.HasRole(real, role) => $"still a {(role == Roles.Moderator ? "mod" : "VIP")} on Twitch",
            _ => "",
        };
    }

    void FillMembers()
    {
        var g = _selected is null ? null : _s.Host.Groups.Find(_selected.Name);
        _all = g is null ? Array.Empty<MemberRow>() : Everybody(g);
        FillWays(g);
        var counts = new (string Key, string Title, Func<MemberRow, bool> Is)[]
        {
            ("all", "All", m => !m.IsKeptOut),
            ("twitch", "From Twitch", m => m.Way is GroupWay.List or GroupWay.Broadcaster),
            ("badge", "Badge", m => m.Way == GroupWay.Badge),
            ("rule", "By rule", m => m.Way == GroupWay.ByRule),
            ("hand", "By hand", m => m.Way == GroupWay.ByHand),
            ("out", "Kept out", m => m.IsKeptOut),
        };
        var filters = counts.Select(c => new MemberFilter(c.Key, c.Title, _all.Count(c.Is))).Where(f => f.Key == "all" || f.Count > 0).ToList();
        if (!filters.SequenceEqual(Filters))
        {
            Filters.Clear();
            foreach (var f in filters) Filters.Add(f);
        }
        if (Filters.All(f => f.Key != _filter)) { _filter = "all"; Raise(nameof(Filter)); }
        ShowMembers();
        RulesText = g is null || g.IsEveryone ? ""
            : g is not { HasRules: true } ? "No rules. Only viewers you or a recipe add are in it."
            : _s.Host.GroupRules.ProblemOf(g) is { } problem ? $"Paused, everyone stays: {problem}"
            : $"Joins by rule: {_s.Host.GroupRules.Describe(g.Rules!)}.";
        var read = _s.Host.Groups.RolesReadAt("twitch");
        HeadLine = g is null ? "" : g.IsEveryone ? "Anybody in chat"
            : $"{InCount:N0} {(InCount == 1 ? "person" : "people")}" + (g.Role is Roles.Moderator or Roles.Vip or Roles.Broadcaster
                ? read is { } at ? $" · read from Twitch {Format.Ago(at, _s.Host.Time.GetUtcNow()).ToLowerInvariant()}" : " · not read from Twitch yet, sign in on Connections"
                : "");
        Raise(nameof(RulesText));
        Raise(nameof(MembersTitle));
        Raise(nameof(HeadLine));
    }

    void ShowMembers()
    {
        Func<MemberRow, bool> show = _filter switch
        {
            "twitch" => m => m.Way is GroupWay.List or GroupWay.Broadcaster,
            "badge" => m => m.Way == GroupWay.Badge,
            "rule" => m => m.Way == GroupWay.ByRule,
            "hand" => m => m.Way == GroupWay.ByHand,
            "out" => m => m.IsKeptOut,
            _ => m => !m.IsKeptOut,
        };
        var rows = _all.Where(show).ToList();
        // Rules can move viewers any minute: leave the list, and your place in it, alone when it is the same.
        if (rows.SequenceEqual(Members)) return;
        Members.Clear();
        foreach (var row in rows) Members.Add(row);
    }

    void FillWays(ViewerGroup? g)
    {
        var ways = new List<WayRow>();
        if (g is not null && !g.IsEveryone)
        {
            int N(GroupWay w) => _all.Count(m => m.Way == w);
            void Turn(Func<GroupSettings, GroupSettings> change) => Act(() => _s.Host.Groups.Set(g.Name, change(_s.Host.Groups.SettingsOf(g.Name)!)));
            var (list, badge) = g.Role switch
            {
                Roles.Broadcaster => ("Twitch says it is you", "The broadcaster badge on a chat line"),
                Roles.Moderator => ("Twitch's moderator list", "The mod badge on a chat line"),
                Roles.Vip => ("Twitch's VIP list", "The VIP badge on a chat line"),
                Roles.Subscriber => (null, "The sub or member badge on a chat line"),
                _ => ((string?)null, (string?)null),
            };
            if (g.Role == Roles.Moderator)
                ways.Add(new WayRow("You, the broadcaster", "You can do everything a mod can", N(GroupWay.Broadcaster), !g.NoBroadcaster, on => Turn(x => x with { UseBroadcaster = on }), Glyphs.Camera));
            if (list is not null)
                ways.Add(new WayRow(list, "Read when you sign in, and kept up as you change it on Twitch", g.Role == Roles.Broadcaster ? N(GroupWay.Broadcaster) : N(GroupWay.List), !g.NoList, on => Turn(x => x with { UseList = on }), Globe));
            if (badge is not null)
                ways.Add(new WayRow(badge, "Twitch, YouTube and Kick. Counted as they chat", N(GroupWay.Badge), !g.NoBadge, on => Turn(x => x with { UseBadge = on }), Glyphs.Star));
            ways.Add(new WayRow("Rules", RulesLine(g), N(GroupWay.ByRule), g.HasRules, null, Glyphs.Filter) { ActionText = g.HasRules ? "Edit rules" : "+ Add rule", Action = EditRules });
            ways.Add(new WayRow("Added by you or a recipe", "They stay, whatever Twitch or the rules say", N(GroupWay.ByHand), true, null, Glyphs.Person));
        }
        Ways.Clear();
        foreach (var w in ways) Ways.Add(w);
    }

    const string Globe = Glyphs.Globe;

    string RulesLine(ViewerGroup g) => g.HasRules
        ? (_s.Host.GroupRules.ProblemOf(g) is { } problem ? $"Paused: {problem}" : _s.Host.GroupRules.Describe(g.Rules!))
          + (g.StayWhenUnmatched ? ". They stay when they stop matching" : "")
        : "Like watch time or messages. None yet";

    void Settings(string group)
    {
        var d = new GroupSettingsDialog(_s, _ui, group);
        _ui.ShowDialog(d);
        if (d.Accepted) Fill();
    }

    static string Id(MemberRow m) => m.UserId.Length > 0 ? m.UserId : m.Login;

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        GroupRow { IsAutomatic: false } g => new[]
        {
            MenuEntry.Do("Group settings...", () => Settings(g.Name), Glyphs.Settings),
            MenuEntry.Do("Rules...", () => _ui.ShowDialog(new GroupRulesDialog(_s.Host, g.Name)), Glyphs.Filter),
        }.Concat(_s.Host.Groups.Find(g.Name) is { HasRules: true, KeptOut: { Count: > 0 } kept } ? new[]
        {
            MenuEntry.Do($"Let rules add removed viewers ({kept.Count})", () => Act(() => _s.Host.GroupRules.LetRulesDecideAboutRemoved(g.Name)), Glyphs.Group),
        } : Array.Empty<MenuEntry>()).Concat(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Delete", () =>
            {
                var c = new ConfirmDialog("Delete group", $"Delete {g.Name}? Its {g.Members} member(s) stay viewers; they just leave the group.", "Delete");
                _ui.ShowDialog(c);
                if (c.Accepted) Act(() => _s.Host.Groups.Delete(g.Name));
            }, Glyphs.Delete),
        }).ToList(),
        GroupRow { IsAutomatic: true, Name: not "Everyone" } g => new[]
        {
            MenuEntry.Do("Group settings...", () => Settings(g.Name), Glyphs.Settings),
            MenuEntry.Do("Rules...", () => _ui.ShowDialog(new GroupRulesDialog(_s.Host, g.Name)), Glyphs.Filter),
            MenuEntry.Do("Read from Twitch again", () => ReadFromTwitch.Execute(null), Refresh),
        },
        MemberRow m when CanEditMembers => MemberMenu(Selected!.Name, m),
        _ => null,
    };

    IReadOnlyList<MenuEntry> MemberMenu(string group, MemberRow m)
    {
        var groups = _s.Host.Groups;
        var list = new List<MenuEntry>();
        if (m.UserId.Length > 0)
            list.Add(MenuEntry.Do("Open viewer profile", () => _ui.ShowWindow(new ViewerProfilePage(_s, _ui, new Core.Points.ViewerKey(m.Platform, m.UserId)), $"Cuetra: {m.Login}", 980, 760), Glyphs.User));
        var others = groups.Editable.Where(o => !string.Equals(o.Name, group, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count > 0)
            list.Add(MenuEntry.Sub("Add to another group", Glyphs.Group, others.Select(o =>
                MenuEntry.Check(o.Name, groups.HasMember(o.Name, m.Platform, m.UserId, m.Login), () => Act(() =>
                {
                    if (groups.HasMember(o.Name, m.Platform, m.UserId, m.Login)) groups.Remove(o.Name, m.Platform, Id(m));
                    else groups.Add(o.Name, m.Platform, m.UserId.Length > 0 ? m.UserId : null, m.Login);
                }))).ToArray()));
        list.Add(MenuEntry.Separator);
        switch (m.Way)
        {
            case GroupWay.KeptOut:
                list.Add(MenuEntry.Do($"Let {m.Login} back in", () => Act(() => groups.LetBackIn(group, m.Platform, Id(m))), Glyphs.Add));
                break;
            case GroupWay.List or GroupWay.Badge or GroupWay.Broadcaster:
                list.Add(MenuEntry.Do("Keep in this group, whatever Twitch says", () => Act(() => groups.Add(group, m.Platform, m.UserId.Length > 0 ? m.UserId : null, m.Login)), Glyphs.Person));
                break;
            case GroupWay.ByRule:
                list.Add(MenuEntry.Do($"Always keep {m.Login} in {group}", () => Act(() => groups.Add(group, m.Platform, m.UserId, m.Login)), Glyphs.Person));
                break;
            case GroupWay.ByHand when groups.Find(group) is { HasRules: true }:
                list.Add(MenuEntry.Do($"Let the rules decide about {m.Login}", () => Act(() => _s.Host.GroupRules.LetRulesDecide(group, m.Platform, Id(m))), Glyphs.Filter));
                break;
        }
        if (m.Way != GroupWay.KeptOut)
            list.Add(MenuEntry.Do($"Take {m.Login} out of {group}", () => Act(() =>
            {
                if (!groups.Remove(group, m.Platform, Id(m))) groups.KeepOutOf(group, m.Platform, m.UserId, m.Login);
            }), Glyphs.Delete));
        list.Add(MenuEntry.Do("Copy name", () => _ui.CopyText(m.Login), Glyphs.Copy));
        return list;
    }

    void Act(Action a)
    {
        try { Message = null; a(); }
        catch (ArgumentException ex) { Message = ex.Message; }
    }
}

/// <summary>
/// A group's settings: its name (a role group keeps its own), icon and color, the platforms it counts, and
/// whether people its rules added stay when they stop matching.
/// </summary>
public sealed class GroupSettingsDialog : DialogViewModel
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly string _group;
    readonly GroupSettings _was;
    string _name;
    string? _icon, _color;
    bool _stay;

    public GroupSettingsDialog(AppSession s, IShellServices ui, string group)
    {
        (_s, _ui, _group) = (s, ui, group);
        _was = s.Host.Groups.SettingsOf(group) ?? throw new ArgumentException($"There is no viewer group called {group}.");
        IsRole = s.Host.Groups.Find(group)?.IsAutomatic == true;
        (_name, _icon, _color, _stay) = (_was.Name, _was.Icon, _was.Color, _was.StayWhenUnmatched);
        foreach (var (id, name) in new[] { ("twitch", "Twitch"), ("youtube", "YouTube"), ("kick", "Kick") })
        {
            var t = new PlatformToggle(id, name, () => { });
            t.Init(_was.Platforms is not { Count: > 0 } p || p.Contains(id));
            Platforms.Add(t);
        }
        ChangeLook = new RelayCommand(() =>
        {
            var role = s.Host.Groups.Find(group)?.Role;
            var d = new LookDialog($"Icon and color: {Name}", Name, _icon, _color ?? ViewerGroupsViewModel.RoleColor(role), ViewerGroupsViewModel.RoleGlyph(role), _s.Host.Icons, _s.Host.Iconify, _ui);
            _ui.ShowDialog(d);
            if (!d.Accepted) return;
            (_icon, _color) = (d.Result.Icon is { Length: > 0 } i ? i : null, d.Result.Color);
            Raise(nameof(Image));
            Raise(nameof(Color));
        });
    }

    public override string Title => $"Group settings: {_group}";
    public override double Width => 480;
    /// <summary>Broadcaster, Moderators, VIPs and Subscribers keep their names.</summary>
    public bool IsRole { get; }
    public bool CanRename => !IsRole;
    public string Name { get => _name; set => Set(ref _name, value); }
    public IconImage Image => _icon is { Length: > 0 } i ? IconImage.Resolve(i, _s.Host.Icons) : new IconImage("", ViewerGroupsViewModel.RoleGlyph(_s.Host.Groups.Find(_group)?.Role), null);
    public string? Color => _color ?? ViewerGroupsViewModel.RoleColor(_s.Host.Groups.Find(_group)?.Role);
    public RelayCommand ChangeLook { get; }
    public ObservableCollection<PlatformToggle> Platforms { get; } = new();
    public bool StayWhenUnmatched { get => _stay; set => Set(ref _stay, value); }

    protected override bool TryAccept()
    {
        var on = Platforms.Where(p => p.On).Select(p => p.Platform).ToList();
        if (on.Count == 0) { Error = "Pick at least one platform."; return false; }
        try
        {
            _s.Host.Groups.Set(_group, _was with
            {
                Name = IsRole ? _was.Name : Name,
                Icon = _icon,
                Color = _color,
                Platforms = on.Count == Platforms.Count ? null : on,
                StayWhenUnmatched = _stay,
            });
            return true;
        }
        catch (ArgumentException ex) { Error = ex.Message; return false; }
    }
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
