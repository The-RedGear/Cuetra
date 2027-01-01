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

    /// <summary>
    /// Set for the groups that come with Cuetra: the role that puts a viewer in it (broadcaster, moderator, vip,
    /// subscriber), or "*" for Everyone. They cannot be renamed or deleted, but every other setting works.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Role { get; set; }
    [JsonIgnore] public bool IsAutomatic => Role is not null;
    /// <summary>Everyone: anybody in chat, with nothing to add or take out.</summary>
    [JsonIgnore] public bool IsEveryone => Role == "*";

    /// <summary>Optional, display only: an icon name or custom:name, and #RRGGBB.</summary>
    public string? Icon { get; set; }
    public string? Color { get; set; }

    /// <summary>Only viewers on these platforms are in it. Null: every platform.</summary>
    public List<string>? Platforms { get; set; }

    /// <summary>Someone the rules put here stays when they stop matching, as if added by hand.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool StayWhenUnmatched { get; set; }

    /// <summary>Role groups: leave out the platform's own list (like Twitch's moderators), the chat badge, or (Moderators) the broadcaster.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoList { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoBadge { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoBroadcaster { get; set; }

    public bool Allows(string platform) => Platforms is not { Count: > 0 } p || p.Contains(platform, StringComparer.OrdinalIgnoreCase);
}

/// <summary>How someone is in a group, for the Viewer Groups page.</summary>
public enum GroupWay { ByHand, ByRule, Broadcaster, List, Badge, KeptOut }

/// <summary>One person in a group and how they got there.</summary>
public sealed record GroupEntry(GroupMember Who, GroupWay Way);

/// <summary>Everything about a group you can change on its settings, in one go.</summary>
public sealed record GroupSettings(string Name, string? Icon, string? Color, IReadOnlyList<string>? Platforms, bool StayWhenUnmatched,
    bool UseList = true, bool UseBadge = true, bool UseBroadcaster = true);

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
    /// <summary>The groups you can change: the role groups (Broadcaster, Moderators, VIPs, Subscribers) and yours.</summary>
    List<ViewerGroup> _list = new();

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

    /// <summary>The groups you made.</summary>
    public IReadOnlyList<ViewerGroup> Custom { get { lock (_gate) return _list.Where(g => g.Role is null).ToArray(); } }

    /// <summary>Every group people can be added to or taken out of: yours, then the role groups. Not Everyone.</summary>
    public IReadOnlyList<ViewerGroup> Editable { get { lock (_gate) return _list.Where(g => g.Role is null).Concat(_list.Where(g => g.Role is not null)).ToArray(); } }

    /// <summary>Your groups first, then the role groups, Everyone last.</summary>
    public IReadOnlyList<ViewerGroup> All => Editable.Append(Everyone).ToList();

    static readonly ViewerGroup Everyone = Automatic.Single(a => a.Role == "*");

    public ViewerGroup? Find(string name) => All.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A group people can be put in, by name. Call inside the lock.</summary>
    ViewerGroup? Mine(string name) => _list.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

    ViewerGroup Need(string name, string what) => Mine(name) ?? throw new ArgumentException(
        string.Equals(name, Everyone.Name, StringComparison.OrdinalIgnoreCase) ? $"Everyone has everybody in it, so nobody can be {what} it." : $"There is no viewer group called {name}.");

    public bool IsIn(Actor actor, string groupName)
    {
        var g = Find(groupName);
        if (g is null) return false;
        if (g.Role == "*") return true;
        lock (_gate)
        {
            if (!g.Allows(actor.Platform)) return false;
            if (g.KeptOut is not null && g.KeptOutIndex.Find(actor.Platform, actor.UserId, actor.Login) is not null) return false;
            if (g.MemberIndex.Find(actor.Platform, actor.UserId, actor.Login) is not null) return true;
            return g.Role is { } role && ByRole(g, actor, role) is not null;
        }
    }

    /// <summary>How a role group's own ways put this viewer in it, or null. Call inside the lock.</summary>
    GroupWay? ByRole(ViewerGroup g, Actor actor, string role)
    {
        if (role == Roles.Moderator && !g.NoBroadcaster && (actor.HasRole(Roles.Broadcaster) || OnList(actor, Roles.Broadcaster))) return GroupWay.Broadcaster;
        if (!g.NoList && OnList(actor, role)) return role == Roles.Broadcaster ? GroupWay.Broadcaster : GroupWay.List;
        if (!g.NoBadge && actor.HasRole(role)) return GroupWay.Badge;
        return null;
    }

    bool OnList(Actor actor, string role) => RoleIndex(role)?.Find(actor.Platform, actor.UserId, actor.Login) is not null;

    /// <summary>
    /// Does the platform say this viewer has the role, by their chat badge or its own list? The real role,
    /// whatever the group's settings and whoever was added by hand. For badges on the Leaderboard and profiles.
    /// </summary>
    public bool HasRole(Actor actor, string role)
    {
        lock (_gate) return actor.HasRole(role) || OnList(actor, role);
    }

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

    readonly Dictionary<string, DateTimeOffset> _rolesRead = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When a platform last gave Cuetra its lists of roles (since Cuetra started), or null.</summary>
    public DateTimeOffset? RolesReadAt(string platform) { lock (_gate) return _rolesRead.TryGetValue(platform, out var at) ? at : null; }

    /// <summary>A platform's lists were read just now, for the Viewer Groups page.</summary>
    public void RolesRead(string platform, DateTimeOffset at)
    {
        lock (_gate) _rolesRead[platform] = at;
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
        lock (_gate) { _list.Add(g); Save(); }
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
            var g = Mine(from) is { Role: null } mine ? mine : throw new ArgumentException(Mine(from) is null ? $"{from} is not one of your groups." : $"{from} comes with Cuetra, so it keeps its name.");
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
        lock (_gate)
        {
            if (Mine(name) is { Role: not null } kept) throw new ArgumentException($"{kept.Name} comes with Cuetra, so it cannot be deleted. Turn off its ways in instead.");
            removed = _list.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) Save();
        }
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
            var g = Mine(group);
            return g is not null && Member(g, platform, userId, login) is not null;
        }
    }

    static GroupMember? Member(ViewerGroup g, string platform, string? userId, string login) =>
        (string.IsNullOrEmpty(userId) ? null : g.MemberIndex.Find(platform, userId, login)) ?? g.MemberIndex.ByLogin(platform, login);

    static List<GroupMember> Without(List<GroupMember> list, GroupMember gone) => list.Where(m => !ReferenceEquals(m, gone)).ToList();

    static List<GroupMember> Swap(List<GroupMember> list, GroupMember old, GroupMember now) => list.Select(m => ReferenceEquals(m, old) ? now : m).ToList();

    /// <summary>
    /// Everyone Cuetra can list in a group, in the order they joined: those added by hand or by its rules, and
    /// for a role group, who the platform lists (Moderators starts with the broadcaster). Not who is kept out,
    /// and not viewers who are in only by the badge on their chat line (Cuetra checks that as they chat).
    /// Everyone lists nobody.
    /// </summary>
    public IReadOnlyList<GroupMember> MembersOf(string group) =>
        Entries(group).Where(e => e.Way != GroupWay.KeptOut).Select(e => e.Who).ToList();

    /// <summary>Who is in a group and how, the people kept out last. Badge-only viewers are not here: the page adds them from viewer history.</summary>
    public IReadOnlyList<GroupEntry> Entries(string group)
    {
        lock (_gate)
        {
            if (Mine(group) is not { } g) return Array.Empty<GroupEntry>();
            var list = new List<GroupEntry>();
            var seen = new HashSet<(string, string)>();
            bool Add(GroupMember m, GroupWay way)
            {
                if (!g.Allows(m.Platform)) return false;
                if (!seen.Add((m.Platform, m.UserId.Length > 0 ? m.UserId : "@" + m.Login))) return false;
                if (g.KeptOut is not null && g.KeptOutIndex.Find(m) is not null) return false;
                list.Add(new GroupEntry(m.Copy(), way));
                return true;
            }
            if (g.Role is { } role)
            {
                if (role == Roles.Moderator && !g.NoBroadcaster)
                    foreach (var m in _roles.GetValueOrDefault(Roles.Broadcaster) ?? new()) Add(m, GroupWay.Broadcaster);
                if (!g.NoList)
                    foreach (var m in _roles.GetValueOrDefault(role) ?? new()) Add(m, role == Roles.Broadcaster ? GroupWay.Broadcaster : GroupWay.List);
            }
            // Someone on the list and added by hand shows as by hand: that is what keeps them if the list drops them.
            foreach (var m in g.Members)
            {
                var i = list.FindIndex(e => Same(e.Who, m));
                if (i >= 0) { if (!m.ByRule) list[i] = new GroupEntry(m.Copy(), GroupWay.ByHand); }
                else Add(m, m.ByRule ? GroupWay.ByRule : GroupWay.ByHand);
            }
            foreach (var k in g.KeptOut ?? new()) list.Add(new GroupEntry(k.Copy(), GroupWay.KeptOut));
            return list;
        }
    }

    static bool Same(GroupMember a, GroupMember b) => a.Platform == b.Platform &&
        (a.UserId.Length > 0 && b.UserId.Length > 0 ? a.UserId == b.UserId : string.Equals(a.Login, b.Login, StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes everyone out of one of your groups. Returns how many left. In a group with rules they stay out, like anyone taken out by hand.</summary>
    public int Clear(string group)
    {
        int count;
        bool rules;
        lock (_gate)
        {
            var g = Need(group, "taken out of");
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
            var g = Need(group, "added to");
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

    /// <summary>
    /// Takes a viewer out of a group. False when they were not in it. Its rules do not put them back, and in a
    /// role group, someone the platform lists (like a Twitch mod) is kept out so the list does not put them back.
    /// </summary>
    public bool Remove(string group, string platform, string userIdOrLogin)
    {
        GroupMember? gone;
        var listed = false;
        lock (_gate)
        {
            var g = Mine(group);
            if (g is null) return false;
            gone = Member(g, platform, userIdOrLogin, userIdOrLogin);
            var onList = g.Role is { } role ? Listed(g, role, platform, userIdOrLogin) : null;
            if (gone is null && onList is null) return false;
            if (gone is not null) g.Members = Without(g.Members, gone);
            if (onList is not null)
            {
                listed = true;
                if (KeptOut(g, platform, onList.UserId, onList.Login) is null) g.KeptOut = (g.KeptOut ?? new()).Append(KeepOut(onList)).ToList();
                gone ??= onList;
            }
            else if (g.Rules is not null) g.KeptOut = (g.KeptOut ?? new()).Append(KeepOut(gone!)).ToList();
            Save();
        }
        var who = gone.Login.Length > 0 ? gone.Login : userIdOrLogin;
        _activity.Info("groups", listed ? $"Took {who} out of {group}. Twitch still lists them, so they stay out until you let them back in." : $"Took {who} out of {group}.");
        Raise();
        TellGroup("users-removed", group, new GroupMember { Platform = gone.Platform, UserId = gone.UserId, Login = who });
        return true;
    }

    /// <summary>The platform's entry for this viewer in a role group's list, when that list counts. Call inside the lock.</summary>
    GroupMember? Listed(ViewerGroup g, string role, string platform, string userIdOrLogin)
    {
        GroupMember? In(string r) => RoleIndex(r) is { } index
            ? index.Find(platform, userIdOrLogin, userIdOrLogin) ?? index.ByLogin(platform, userIdOrLogin) : null;
        if (role == Roles.Moderator && !g.NoBroadcaster && In(Roles.Broadcaster) is { } me) return me;
        return g.NoList ? null : In(role);
    }

    /// <summary>
    /// Keeps a viewer out of a group, whatever puts them in (their badge, the platform's list, its rules). For
    /// someone in only by their chat badge, whom Remove cannot find. False when they were kept out already.
    /// </summary>
    public bool KeepOutOf(string group, string platform, string? userId, string login)
    {
        login = (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
        lock (_gate)
        {
            var g = Need(group, "kept out of");
            if (KeptOut(g, platform, userId, login) is not null) return false;
            var who = new GroupMember { Platform = platform, UserId = userId ?? "", Login = login };
            if (Member(g, platform, userId, login) is { } m) g.Members = Without(g.Members, m);
            g.KeptOut = (g.KeptOut ?? new()).Append(who).ToList();
            Save();
        }
        _activity.Info("groups", $"{login} stays out of {group} until you let them back in.");
        Raise();
        TellGroup("users-removed", group, new GroupMember { Platform = platform, UserId = userId ?? "", Login = login });
        return true;
    }

    /// <summary>Lets someone who was kept out back in: their badge, the platform's list or the rules can put them in again.</summary>
    public bool LetBackIn(string group, string platform, string userIdOrLogin)
    {
        GroupMember? back;
        lock (_gate)
        {
            var g = Mine(group);
            back = g is null ? null : KeptOut(g, platform, userIdOrLogin, userIdOrLogin);
            if (back is null) return false;
            g!.KeptOut = Without(g.KeptOut!, back);
            Save();
        }
        _activity.Info("groups", $"{(back.Login.Length > 0 ? back.Login : userIdOrLogin)} can be in {group} again.");
        Raise();
        return true;
    }

    /// <summary>A group's settings as they are now, for its settings window. Null for Everyone and unknown names.</summary>
    public GroupSettings? SettingsOf(string group)
    {
        lock (_gate)
            return Mine(group) is not { } g ? null
                : new GroupSettings(g.Name, g.Icon, g.Color, g.Platforms?.ToList(), g.StayWhenUnmatched, !g.NoList, !g.NoBadge, !g.NoBroadcaster);
    }

    /// <summary>Saves a group's settings. A role group keeps its name.</summary>
    public void Set(string group, GroupSettings settings)
    {
        var name = (settings.Name ?? "").Trim();
        string? renamedFrom = null;
        lock (_gate)
        {
            var g = Need(group, "changed in");
            if (g.Role is null && name.Length == 0) throw new ArgumentException("Type a name.");
            if (g.Role is null && !string.Equals(name, g.Name, StringComparison.Ordinal))
            {
                if (!string.Equals(name, g.Name, StringComparison.OrdinalIgnoreCase) && Find(name) is not null) throw new ArgumentException($"There is already a group called {name}.");
                renamedFrom = g.Name;
                g.Name = name;
            }
            g.Icon = string.IsNullOrWhiteSpace(settings.Icon) ? null : settings.Icon;
            g.Color = string.IsNullOrWhiteSpace(settings.Color) ? null : settings.Color;
            var platforms = settings.Platforms?.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim().ToLowerInvariant()).Distinct().ToList();
            if (platforms is { Count: 0 }) throw new ArgumentException("Pick at least one platform.");
            g.Platforms = platforms;
            g.StayWhenUnmatched = settings.StayWhenUnmatched;
            if (g.Role is not null)
            {
                g.NoList = !settings.UseList;
                g.NoBadge = !settings.UseBadge;
                g.NoBroadcaster = !settings.UseBroadcaster;
            }
            Save();
        }
        Raise();
        if (renamedFrom is not null) Renamed?.Invoke(renamedFrom, name);
    }

    // ------------------------------------------------------------------ rules

    /// <summary>Saves a group's rules. None turns them off: everyone stays, and who was kept out is remembered. Use <see cref="GroupRules.Save"/>, which also fills the group.</summary>
    internal void SetRules(string group, IReadOnlyList<GroupRule> rules, string inWords)
    {
        lock (_gate)
        {
            var g = Mine(group) ?? throw new ArgumentException($"{group} is not one of your groups any more.");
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
            var g = Mine(group);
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
            var g = Mine(group);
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
        if (!g.StayWhenUnmatched) plan.Leaves.AddRange(g.Members.Where(m => m.ByRule && !staying.Contains(m)));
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
                if (_list.FirstOrDefault(x => ReferenceEquals(x.Rules, r.Rules)) is not { } g) continue;
                List<GroupMember> joins, leaves;
                if (r.Only is { } only)
                {
                    var member = g.MemberIndex.Find(only);
                    joins = r.Matches.Count > 0 && member is null && g.KeptOutIndex.Find(only) is null ? new() { only } : new();
                    leaves = r.Matches.Count == 0 && member is { ByRule: true } && !g.StayWhenUnmatched ? new() { member } : new();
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
            foreach (var g in _list)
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
        List<ViewerGroup>? list = null;
        try { list = AtomicFile.ReadJson<List<ViewerGroup>>(_path) ?? new(); }
        catch (JsonException ex) { _activity.Error("groups", $"Groups/groups.json could not be read: {ex.Message}"); }
        lock (_gate)
        {
            // Unreadable: keep what is open, but never go without the role groups.
            if (list is null) { if (_list.Count == 0) _list = RoleGroups(new()).ToList(); }
            // Your groups, then one of each role group: as saved, or new. A group of yours with a role group's name is left out.
            else _list = list.Where(g => g.Role is null && !string.IsNullOrWhiteSpace(g.Name) && !Automatic.Any(a => string.Equals(a.Name, g.Name, StringComparison.OrdinalIgnoreCase)))
                .Concat(RoleGroups(list)).ToList();
        }
        Raise();
    }

    static IEnumerable<ViewerGroup> RoleGroups(List<ViewerGroup> saved) => Automatic.Where(a => a.Role != "*").Select(a =>
    {
        var g = saved.FirstOrDefault(x => string.Equals(x.Role, a.Role, StringComparison.OrdinalIgnoreCase)) ?? new ViewerGroup();
        g.Name = a.Name;
        g.Role = a.Role;
        return g;
    });

    /// <summary>Your groups, then the role groups you changed. A role group left as it came is not written, so old files stay the same.</summary>
    void Save() => AtomicFile.WriteJson(_path, _list.Where(g => g.Role is null || IsSet(g)).ToList());

    static bool IsSet(ViewerGroup g) => g.Members.Count > 0 || g.KeptOut is { Count: > 0 } || g.Rules is not null || g.Icon is not null || g.Color is not null
        || g.Platforms is not null || g.StayWhenUnmatched || g.NoList || g.NoBadge || g.NoBroadcaster;

    void Raise() { try { Changed?.Invoke(); } catch { } }
}
