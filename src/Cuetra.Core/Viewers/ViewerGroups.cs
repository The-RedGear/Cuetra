using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Viewers;

public sealed class GroupMember
{
    public string Platform { get; set; } = "twitch";
    public string UserId { get; set; } = "";
    public string Login { get; set; } = "";

    /// <summary>The group's rules put them here, so the rules can take them out again. Everyone else was added by hand or by a recipe and stays.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ByRule { get; set; }

    internal GroupMember Copy() => new() { Platform = Platform, UserId = UserId, Login = Login, ByRule = ByRule };
}

/// <summary>
/// Finds a viewer in a list without reading all of it. Two entries are the same viewer when their ids
/// match, or, while one of them has no id yet, when their logins do.
/// </summary>
sealed class MemberLookup<T> where T : class
{
    readonly Dictionary<(string Platform, string UserId), T> _byId = new();
    readonly Dictionary<(string Platform, string Login), T> _byLogin = new(), _waiting = new();

    public MemberLookup(IEnumerable<(GroupMember Who, T Item)> items)
    {
        foreach (var (who, item) in items)
        {
            var login = (who.Platform, who.Login.ToLowerInvariant());
            if (who.UserId.Length > 0) _byId.TryAdd((who.Platform, who.UserId), item);
            else if (who.Login.Length > 0) _waiting.TryAdd(login, item);
            if (who.Login.Length > 0) _byLogin.TryAdd(login, item);
        }
    }

    public T? Find(GroupMember who) => Find(who.Platform, who.UserId, who.Login);

    public T? Find(string platform, string userId, string login) =>
        userId.Length == 0 ? ByLogin(platform, login) : _byId.GetValueOrDefault((platform, userId)) ?? _waiting.GetValueOrDefault((platform, login.ToLowerInvariant()));

    /// <summary>Anyone with this login, whether their id is known or not.</summary>
    public T? ByLogin(string platform, string login) => _byLogin.GetValueOrDefault((platform, login.ToLowerInvariant()));

    /// <summary>An entry added by login that still has no id.</summary>
    public T? Waiting(string platform, string login) => _waiting.Count == 0 ? null : _waiting.GetValueOrDefault((platform, login.ToLowerInvariant()));
}

/// <summary>A viewer group. Role groups are automatic; custom groups list their members.</summary>
public sealed class ViewerGroup
{
    public string Name { get; set; } = "";
    /// <summary>Who is in it. Replaced, never changed in place, so it can be read while viewers come and go.</summary>
    public List<GroupMember> Members { get; set; } = new();

    /// <summary>Viewers who match all of these join on their own (see <see cref="GroupRules"/>). Null: it never had rules. Empty: they are off.</summary>
    public List<GroupRule>? Rules { get; set; }

    /// <summary>Viewers taken out by hand or by a recipe, whom the rules never put back.</summary>
    public List<GroupMember>? KeptOut { get; set; }

    [JsonIgnore] public bool HasRules => Rules is { Count: > 0 };

    (List<GroupMember> Of, MemberLookup<GroupMember> Index)? _members, _keptOut;
    internal MemberLookup<GroupMember> MemberIndex => Index(Members, ref _members);
    internal MemberLookup<GroupMember> KeptOutIndex => Index(KeptOut ?? Nobody, ref _keptOut);
    static readonly List<GroupMember> Nobody = new();

    static MemberLookup<GroupMember> Index(List<GroupMember> list, ref (List<GroupMember> Of, MemberLookup<GroupMember> Index)? kept)
    {
        if (kept is not { } k || !ReferenceEquals(k.Of, list)) kept = k = (list, new(list.Select(m => (m, m))));
        return k.Index;
    }

    /// <summary>Set for the automatic groups: the role that puts a viewer in it, or "*" for everyone.</summary>
    [JsonIgnore] public string? Role { get; init; }
    [JsonIgnore] public bool IsAutomatic => Role is not null;
}

/// <summary>What a group's rules do to the viewers who match them. The preview and the real check both use this.</summary>
sealed record RulePlan(List<GroupMember> Joins, List<GroupMember> Leaves, List<GroupMember> Stays, List<GroupMember> ByHand, List<GroupMember> KeptOut);

/// <summary>Who matches one group's rules. Only is set when just that viewer was checked.</summary>
sealed record RuleResult(List<GroupRule> Rules, IReadOnlyList<GroupMember> Matches, GroupMember? Only = null);

/// <summary>Who joined and left a group because of its rules.</summary>
sealed record RuleChange(string Group, IReadOnlyList<GroupMember> Joined, IReadOnlyList<GroupMember> Left);

/// <summary>
/// Viewer groups: the automatic ones (Broadcaster, Moderators, VIPs, Subscribers, Everyone) and
/// your own (Regulars, Friends...), saved in UserData/Groups/groups.json. A viewer is in a custom
/// group by platform and user id, so a name change does not drop them; you can also add someone by
/// login before they have chatted, and their id is filled in when they do. Your groups can also have
/// rules that add viewers (<see cref="GroupRules"/>); this class keeps who was placed by hand and who by rule.
/// </summary>
public sealed class ViewerGroups
{
    public static readonly IReadOnlyList<ViewerGroup> Automatic = new[]
    {
        new ViewerGroup { Name = "Broadcaster", Role = Roles.Broadcaster },
        new ViewerGroup { Name = "Moderators", Role = Roles.Moderator },
        new ViewerGroup { Name = "VIPs", Role = Roles.Vip },
        new ViewerGroup { Name = "Subscribers", Role = Roles.Subscriber },
        new ViewerGroup { Name = "Everyone", Role = "*" },
    };

    readonly string _path, _rolesPath;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    List<ViewerGroup> _custom = new();

    /// <summary>
    /// Who each platform says is the broadcaster, a moderator or a VIP, by role, saved in Groups/roles.json
    /// so the groups are right before the platform connects. A viewer is in a role group when a chat line
    /// of theirs carries the badge, or when they are on this list.
    /// </summary>
    Dictionary<string, List<GroupMember>> _roles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, MemberLookup<GroupMember>> _roleIndex = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The roles a platform can tell Cuetra about: the Broadcaster, Moderators and VIPs groups.</summary>
    public static readonly IReadOnlyList<string> ListedRoles = new[] { Roles.Broadcaster, Roles.Moderator, Roles.Vip };

    public ViewerGroups(string directory, ActivityLog activity)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "groups.json");
        _rolesPath = Path.Combine(directory, "roles.json");
        _activity = activity;
        LoadRoles();
        Reload();
    }

    public event Action? Changed;

    /// <summary>A group got a new name: the old name, then the new one. Recipes that named it follow.</summary>
    public event Action<string, string>? Renamed;

    /// <summary>A group was added, removed or cleared, or viewers joined or left one: (what, group, those viewers).</summary>
    public event Action<string, string, IReadOnlyList<GroupMember>>? GroupChanged;

    void TellGroup(string what, string group, params GroupMember[] who)
    {
        try { GroupChanged?.Invoke(what, group, who); } catch (Exception ex) { _activity.Warn("groups", $"Reacting to {group} changing failed: {ex.Message}"); }
    }

    public IReadOnlyList<ViewerGroup> Custom { get { lock (_gate) return _custom.ToArray(); } }

    /// <summary>Your groups first, then the automatic ones, Everyone last.</summary>
    public IReadOnlyList<ViewerGroup> All => Custom.Concat(Automatic).ToList();

    public ViewerGroup? Find(string name) => All.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool IsIn(Actor actor, string groupName)
    {
        var g = Find(groupName);
        if (g is null) return false;
        if (g.Role == "*") return true;
        lock (_gate)
        {
            if (g.Role is { } role)
                return Holds(actor, role) || (role == Roles.Moderator && Holds(actor, Roles.Broadcaster));
            return g.MemberIndex.Find(actor.Platform, actor.UserId, actor.Login) is not null;
        }
    }

    bool Holds(Actor actor, string role) =>
        actor.HasRole(role) || RoleIndex(role)?.Find(actor.Platform, actor.UserId, actor.Login) is not null;

    MemberLookup<GroupMember>? RoleIndex(string role)
    {
        if (!_roles.TryGetValue(role, out var list) || list.Count == 0) return null;
        if (!_roleIndex.TryGetValue(role, out var index)) _roleIndex[role] = index = new MemberLookup<GroupMember>(list.Select(m => (m, m)));
        return index;
    }

    /// <summary>Who a platform says has a role, in the order it listed them. Moderators starts with the broadcaster.</summary>
    public IReadOnlyList<GroupMember> RoleHolders(string role)
    {
        lock (_gate)
        {
            var list = _roles.GetValueOrDefault(role) ?? new();
            if (string.Equals(role, Roles.Moderator, StringComparison.OrdinalIgnoreCase))
                list = (_roles.GetValueOrDefault(Roles.Broadcaster) ?? new()).Concat(list).ToList();
            return list.Select(m => m.Copy()).ToList();
        }
    }

    /// <summary>
    /// Everyone a platform says has this role right now, replacing what it said before (other platforms
    /// are kept). Called when Cuetra signs in to the platform.
    /// </summary>
    public void SetRoleHolders(string platform, string role, IEnumerable<GroupMember> who)
    {
        var now = who.Where(m => m.UserId.Length > 0 || m.Login.Length > 0)
            .Select(m => new GroupMember { Platform = platform, UserId = m.UserId, Login = m.Login.Trim().TrimStart('@').ToLowerInvariant() })
            .DistinctBy(m => m.UserId.Length > 0 ? m.UserId : "@" + m.Login).ToList();
        lock (_gate)
        {
            var before = _roles.GetValueOrDefault(role) ?? new();
            var mine = before.Where(m => m.Platform == platform).ToList();
            if (mine.Count == now.Count && mine.Zip(now).All(p => p.First.UserId == p.Second.UserId && p.First.Login == p.Second.Login)) return;
            SetRole(role, before.Where(m => m.Platform != platform).Concat(now).ToList());
        }
        Raise();
    }

    /// <summary>One viewer got or lost a role, like a moderator added on Twitch. False when nothing changed.</summary>
    public bool SetRoleHolder(string platform, string role, string userId, string login, bool has)
    {
        login = (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
        lock (_gate)
        {
            var list = _roles.GetValueOrDefault(role) ?? new();
            var found = RoleIndex(role)?.Find(platform, userId ?? "", login);
            if (has == found is not null) return false;
            SetRole(role, has ? list.Append(new GroupMember { Platform = platform, UserId = userId ?? "", Login = login }).ToList() : list.Where(m => !ReferenceEquals(m, found)).ToList());
        }
        Raise();
        return true;
    }

    void SetRole(string role, List<GroupMember> list)
    {
        _roles[role] = list;
        _roleIndex.Remove(role);
        try { AtomicFile.WriteJson(_rolesPath, _roles); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("groups", $"Could not save Groups/roles.json: {ex.Message}. Your moderators and VIPs are right until Cuetra closes. Check the disk has space and the file is not open elsewhere.");
        }
    }

    void LoadRoles()
    {
        try
        {
            var saved = AtomicFile.ReadJson<Dictionary<string, List<GroupMember>>>(_rolesPath);
            lock (_gate)
            {
                _roles = new Dictionary<string, List<GroupMember>>(saved ?? new(), StringComparer.OrdinalIgnoreCase);
                _roleIndex.Clear();
            }
        }
        catch (JsonException ex) { _activity.Error("groups", $"Groups/roles.json could not be read: {ex.Message}. Cuetra reads your moderators and VIPs from Twitch again when it connects."); }
    }

    /// <summary>The groups a viewer is in, custom ones first.</summary>
    public IReadOnlyList<string> GroupsOf(Actor actor) => All.Where(g => IsIn(actor, g.Name)).Select(g => g.Name).ToList();

    public ViewerGroup Create(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new ArgumentException("Give the group a name, like Regulars.");
        if (Find(name) is not null) throw new ArgumentException($"There is already a group called {name}.");
        var g = new ViewerGroup { Name = name };
        lock (_gate) { _custom.Add(g); Save(); }
        _activity.Info("groups", $"Created the viewer group {name}.");
        Raise();
        TellGroup("added", name);
        return g;
    }

    public void Rename(string from, string to)
    {
        to = (to ?? "").Trim();
        if (to.Length == 0) throw new ArgumentException("Type a name.");
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, from, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"{from} is not one of your groups.");
            if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && Find(to) is not null) throw new ArgumentException($"There is already a group called {to}.");
            g.Name = to;
            Save();
        }
        Raise();
        if (!from.Trim().Equals(to, StringComparison.Ordinal)) Renamed?.Invoke(from.Trim(), to);
    }

    public bool Delete(string name)
    {
        bool removed;
        lock (_gate) { removed = _custom.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 0; if (removed) Save(); }
        if (removed) { _activity.Info("groups", $"Deleted the viewer group {name}."); Raise(); TellGroup("removed", name); }
        return removed;
    }

    /// <summary>
    /// Is this viewer in one of your groups? Matches by id, or by login for members added by
    /// name who have not chatted yet. Automatic groups need roles, so use IsIn(Actor) for those.
    /// </summary>
    public bool HasMember(string group, string platform, string? userId, string login)
    {
        login = (login ?? "").Trim().TrimStart('@');
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase));
            return g is not null && Member(g, platform, userId, login) is not null;
        }
    }

    static GroupMember? Member(ViewerGroup g, string platform, string? userId, string login) =>
        (string.IsNullOrEmpty(userId) ? null : g.MemberIndex.Find(platform, userId, login)) ?? g.MemberIndex.ByLogin(platform, login);

    static List<GroupMember> Without(List<GroupMember> list, GroupMember gone) => list.Where(m => !ReferenceEquals(m, gone)).ToList();

    static List<GroupMember> Swap(List<GroupMember> list, GroupMember old, GroupMember now) => list.Select(m => ReferenceEquals(m, old) ? now : m).ToList();

    /// <summary>
    /// The members of one of your groups, by login, in the order they joined. For Broadcaster, Moderators and
    /// VIPs: who the platforms say has that role (see RoleHolders). Everyone lists nobody.
    /// </summary>
    public IReadOnlyList<GroupMember> MembersOf(string group)
    {
        if (Automatic.FirstOrDefault(a => string.Equals(a.Name, group, StringComparison.OrdinalIgnoreCase)) is { Role: { } role })
            return role == "*" || role == Roles.Subscriber ? new List<GroupMember>() : RoleHolders(role);
        lock (_gate)
            return _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))?.Members
                .Select(m => m.Copy()).ToList() ?? new List<GroupMember>();
    }

    /// <summary>Takes everyone out of one of your groups. Returns how many left. In a group with rules they stay out, like anyone taken out by hand.</summary>
    public int Clear(string group)
    {
        int count;
        bool rules;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"{group} is automatic: viewers are in it by their role.");
            count = g.Members.Count;
            if (count == 0) return 0;
            if (g.Rules is not null) g.KeptOut = (g.KeptOut ?? new()).Concat(g.Members.Select(m => KeepOut(m))).ToList();
            g.Members = new();
            rules = g.HasRules;
            Save();
        }
        _activity.Info("groups", $"Took all {count} viewer(s) out of {group}.{(rules ? " Its rules will not put them back. To allow that, right-click the group and pick Let rules add removed viewers." : "")}");
        Raise();
        TellGroup("cleared", group);
        return count;
    }

    static GroupMember KeepOut(GroupMember m) => new() { Platform = m.Platform, UserId = m.UserId, Login = m.Login };

    /// <summary>
    /// Adds a viewer. With only a login, the id is filled in the first time they chat. False when they were
    /// already in it. Either way they are now in it by hand: its rules never take them out.
    /// </summary>
    public bool Add(string group, string platform, string? userId, string login)
    {
        login = (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (login.Length == 0 && string.IsNullOrEmpty(userId)) throw new ArgumentException("Type the viewer's name.");
        var who = new GroupMember { Platform = platform, UserId = userId ?? "", Login = login };
        GroupMember? already;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"{group} is automatic: viewers join it by their role.");
            already = Member(g, platform, userId, login);
            if (already is { ByRule: false }) return false;
            if (already is not null) g.Members = Swap(g.Members, already, KeepOut(already));
            else
            {
                if (KeptOut(g, platform, userId, login) is { } back) g.KeptOut = Without(g.KeptOut!, back);
                g.Members = g.Members.Append(who).ToList();
            }
            Save();
        }
        _activity.Info("groups", already is null ? $"Added {login} to {group}." : $"{(already.Login.Length > 0 ? already.Login : login)} now stays in {group}, whatever its rules say.");
        Raise();
        if (already is not null) return false;
        TellGroup("users-added", group, who);
        return true;
    }

    static GroupMember? KeptOut(ViewerGroup g, string platform, string? userId, string login) =>
        g.KeptOut is null ? null : (string.IsNullOrEmpty(userId) ? null : g.KeptOutIndex.Find(platform, userId, login)) ?? g.KeptOutIndex.ByLogin(platform, login);

    /// <summary>Takes a viewer out of one of your groups. False when they were not in it. Its rules do not put them back.</summary>
    public bool Remove(string group, string platform, string userIdOrLogin)
    {
        GroupMember? gone;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase));
            gone = g is null ? null : Member(g, platform, userIdOrLogin, userIdOrLogin);
            if (gone is not null)
            {
                g!.Members = Without(g.Members, gone);
                if (g.Rules is not null) g.KeptOut = (g.KeptOut ?? new()).Append(KeepOut(gone)).ToList();
                Save();
            }
        }
        if (gone is null) return false;
        var who = gone.Login.Length > 0 ? gone.Login : userIdOrLogin;
        _activity.Info("groups", $"Took {who} out of {group}.");
        Raise();
        TellGroup("users-removed", group, new GroupMember { Platform = gone.Platform, UserId = gone.UserId, Login = who });
        return true;
    }

    // ------------------------------------------------------------------ rules

    /// <summary>Saves a group's rules. None turns them off: everyone stays, and who was kept out is remembered. Use <see cref="GroupRules.Save"/>, which also fills the group.</summary>
    internal void SetRules(string group, IReadOnlyList<GroupRule> rules, string inWords)
    {
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"{group} is not one of your groups any more.");
            if (rules.Count == 0 && !g.HasRules) return;
            g.Rules = rules.ToList();
            Save();
        }
        _activity.Info("groups", rules.Count == 0 ? $"Turned off the rules of {group}. Everyone in it stays." : $"Viewers now join {group} by its rules: {inWords}.");
        Raise();
    }

    /// <summary>Forgets that a viewer was added by hand. True when that changed something.</summary>
    internal bool LetRulesDecide(string group, string platform, string userIdOrLogin)
    {
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase));
            if (g is not { HasRules: true } || Member(g, platform, userIdOrLogin, userIdOrLogin) is not { ByRule: false } m) return false;
            var free = m.Copy();
            free.ByRule = true;
            g.Members = Swap(g.Members, m, free);
            Save();
        }
        Raise();
        return true;
    }

    /// <summary>Forgets everyone who was taken out by hand, so rules can add them again. Returns how many.</summary>
    internal int ForgetKeptOut(string group)
    {
        int count;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase));
            count = g?.KeptOut?.Count ?? 0;
            if (count == 0) return 0;
            g!.KeptOut = null;
            Save();
        }
        _activity.Info("groups", $"The rules of {group} can add the {count} viewer(s) who were removed from it again.");
        Raise();
        return count;
    }

    internal static RulePlan Plan(ViewerGroup g, IReadOnlyList<GroupMember> matches)
    {
        var plan = new RulePlan(new(), new(), new(), new(), new());
        var (members, keptOut) = (g.MemberIndex, g.KeptOutIndex);
        var staying = new HashSet<GroupMember>(ReferenceEqualityComparer.Instance);
        foreach (var m in matches)
        {
            if (members.Find(m) is { } member) { (member.ByRule ? plan.Stays : plan.ByHand).Add(m); staying.Add(member); }
            else (keptOut.Find(m) is null ? plan.Joins : plan.KeptOut).Add(m);
        }
        plan.Leaves.AddRange(g.Members.Where(m => m.ByRule && !staying.Contains(m)));
        return plan;
    }

    /// <summary>
    /// Moves viewers in and out by rule, with one save for all of it. Looks at the groups as they are now:
    /// rules that were changed since the check are skipped, and so is anyone moved by hand in the meantime.
    /// </summary>
    internal IReadOnlyList<RuleChange> ApplyRules(IEnumerable<RuleResult> results)
    {
        var changes = new List<RuleChange>();
        lock (_gate)
        {
            foreach (var r in results)
            {
                if (_custom.FirstOrDefault(x => ReferenceEquals(x.Rules, r.Rules)) is not { } g) continue;
                List<GroupMember> joins, leaves;
                if (r.Only is { } only)
                {
                    var member = g.MemberIndex.Find(only);
                    joins = r.Matches.Count > 0 && member is null && g.KeptOutIndex.Find(only) is null ? new() { only } : new();
                    leaves = r.Matches.Count == 0 && member is { ByRule: true } ? new() { member } : new();
                }
                else (joins, leaves, _, _, _) = Plan(g, r.Matches);
                if (joins.Count == 0 && leaves.Count == 0) continue;
                var gone = new HashSet<GroupMember>(leaves, ReferenceEqualityComparer.Instance);
                g.Members = g.Members.Where(m => !gone.Contains(m))
                    .Concat(joins.Select(m => new GroupMember { Platform = m.Platform, UserId = m.UserId, Login = m.Login, ByRule = true })).ToList();
                changes.Add(new RuleChange(g.Name, joins, leaves));
            }
            if (changes.Count > 0)
            {
                try { Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _activity.Error("groups", $"Could not save Groups/groups.json: {ex.Message}. The groups are right for now and are saved with the next change.");
                }
            }
        }
        return changes;
    }

    /// <summary>Tells Activity, the pages and the Groups triggers what the rules did: one line and one trigger a group, however many viewers moved.</summary>
    internal void Announce(IReadOnlyList<RuleChange> changes)
    {
        if (changes.Count == 0) return;
        static string Names(IReadOnlyList<GroupMember> who) => string.Join(", ", who.Take(5).Select(m => m.Login)) + (who.Count > 5 ? $" and {who.Count - 5} more" : "");
        foreach (var c in changes)
            _activity.Info("groups", $"{c.Group}, by its rules: {string.Join(". ", new[] { c.Joined.Count > 0 ? $"{Names(c.Joined)} joined" : "", c.Left.Count > 0 ? $"{Names(c.Left)} left" : "" }.Where(t => t.Length > 0))}.");
        Raise();
        foreach (var c in changes)
        {
            if (c.Joined.Count > 0) TellGroup("users-added", c.Group, c.Joined.ToArray());
            if (c.Left.Count > 0) TellGroup("users-removed", c.Group, c.Left.ToArray());
        }
    }

    /// <summary>Fills in ids for members added by login, once they show up. Called for each chatter.</summary>
    public void Learn(Actor actor)
    {
        var changed = false;
        lock (_gate)
        {
            foreach (var g in _custom)
            {
                if (g.MemberIndex.Waiting(actor.Platform, actor.Login) is { } m) { g.Members = Swap(g.Members, m, Known(m)); changed = true; }
                if (g.KeptOut is not null && g.KeptOutIndex.Waiting(actor.Platform, actor.Login) is { } k) { g.KeptOut = Swap(g.KeptOut, k, Known(k)); changed = true; }
            }
            if (changed) Save();
        }
        if (changed) Raise();

        GroupMember Known(GroupMember m)
        {
            var known = m.Copy();
            known.UserId = actor.UserId;
            return known;
        }
    }

    public void Reload()
    {
        try
        {
            var list = AtomicFile.ReadJson<List<ViewerGroup>>(_path) ?? new();
            lock (_gate) _custom = list.Where(g => !string.IsNullOrWhiteSpace(g.Name) && !Automatic.Any(a => string.Equals(a.Name, g.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        catch (JsonException ex) { _activity.Error("groups", $"Groups/groups.json could not be read: {ex.Message}"); }
        Raise();
    }

    void Save() => AtomicFile.WriteJson(_path, _custom);

    void Raise() { try { Changed?.Invoke(); } catch { } }
}
