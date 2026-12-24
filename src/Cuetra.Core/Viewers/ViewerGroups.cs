using System.Text.Json;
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
}

/// <summary>A viewer group. Role groups are automatic; custom groups list their members.</summary>
public sealed class ViewerGroup
{
    public string Name { get; set; } = "";
    public List<GroupMember> Members { get; set; } = new();

    /// <summary>Set for the automatic groups: the role that puts a viewer in it, or "*" for everyone.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Role { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsAutomatic => Role is not null;
}

/// <summary>
/// Viewer groups: the automatic ones (Broadcaster, Moderators, VIPs, Subscribers, Everyone) and
/// your own (Regulars, Friends...), saved in UserData/Groups/groups.json. A viewer is in a custom
/// group by platform and user id, so a name change does not drop them; you can also add someone by
/// login before they have chatted, and their id is filled in when they do.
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

    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    List<ViewerGroup> _custom = new();

    public ViewerGroups(string directory, ActivityLog activity)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "groups.json");
        _activity = activity;
        Reload();
    }

    public event Action? Changed;

    /// <summary>A group was added or removed, or a viewer joined or left one: (what, group, viewer login or null).</summary>
    public event Action<string, string, string?>? GroupChanged;

    void TellGroup(string what, string group, string? login)
    {
        try { GroupChanged?.Invoke(what, group, login); } catch (Exception ex) { _activity.Warn("groups", $"Reacting to {group} changing failed: {ex.Message}"); }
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
        if (g.Role is { } role) return actor.HasRole(role) || (role == Roles.Moderator && actor.HasRole(Roles.Broadcaster));
        lock (_gate)
            return g.Members.Any(m => m.Platform == actor.Platform
                && (m.UserId == actor.UserId || (m.UserId.Length == 0 && string.Equals(m.Login, actor.Login, StringComparison.OrdinalIgnoreCase))));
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
        TellGroup("added", name, null);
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
    }

    public bool Delete(string name)
    {
        bool removed;
        lock (_gate) { removed = _custom.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) > 0; if (removed) Save(); }
        if (removed) { _activity.Info("groups", $"Deleted the viewer group {name}."); Raise(); TellGroup("removed", name, null); }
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
            return g is not null && g.Members.Any(m => m.Platform == platform
                && ((userId is { Length: > 0 } && m.UserId == userId) || (login.Length > 0 && string.Equals(m.Login, login, StringComparison.OrdinalIgnoreCase))));
        }
    }

    /// <summary>The members of one of your groups, by login, in the order they joined.</summary>
    public IReadOnlyList<GroupMember> MembersOf(string group)
    {
        lock (_gate)
            return _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))?.Members
                .Select(m => new GroupMember { Platform = m.Platform, UserId = m.UserId, Login = m.Login }).ToList() ?? new List<GroupMember>();
    }

    /// <summary>Takes everyone out of one of your groups. Returns how many left.</summary>
    public int Clear(string group)
    {
        int count;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"{group} is automatic: viewers are in it by their role.");
            count = g.Members.Count;
            if (count == 0) return 0;
            g.Members.Clear();
            Save();
        }
        _activity.Info("groups", $"Took all {count} viewer(s) out of {group}.");
        Raise();
        TellGroup("cleared", group, null);
        return count;
    }

    /// <summary>Adds a viewer. With only a login, the id is filled in the first time they chat. False when they were already in it.</summary>
    public bool Add(string group, string platform, string? userId, string login)
    {
        login = (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (login.Length == 0 && string.IsNullOrEmpty(userId)) throw new ArgumentException("Type the viewer's name.");
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"{group} is automatic: viewers join it by their role.");
            if (g.Members.Any(m => m.Platform == platform && ((userId is { Length: > 0 } && m.UserId == userId) || string.Equals(m.Login, login, StringComparison.OrdinalIgnoreCase)))) return false;
            g.Members.Add(new GroupMember { Platform = platform, UserId = userId ?? "", Login = login });
            Save();
        }
        _activity.Info("groups", $"Added {login} to {group}.");
        Raise();
        TellGroup("users-added", group, login);
        return true;
    }

    /// <summary>Takes a viewer out of one of your groups. False when they were not in it.</summary>
    public bool Remove(string group, string platform, string userIdOrLogin)
    {
        GroupMember? gone;
        lock (_gate)
        {
            var g = _custom.FirstOrDefault(x => string.Equals(x.Name, group, StringComparison.OrdinalIgnoreCase));
            gone = g?.Members.FirstOrDefault(m => m.Platform == platform && (m.UserId == userIdOrLogin || string.Equals(m.Login, userIdOrLogin, StringComparison.OrdinalIgnoreCase)));
            if (gone is not null) { g!.Members.Remove(gone); Save(); }
        }
        if (gone is null) return false;
        var who = gone.Login.Length > 0 ? gone.Login : userIdOrLogin;
        _activity.Info("groups", $"Took {who} out of {group}.");
        Raise();
        TellGroup("users-removed", group, who);
        return true;
    }

    /// <summary>Fills in ids for members added by login, once they show up. Called for each chatter.</summary>
    public void Learn(Actor actor)
    {
        var changed = false;
        lock (_gate)
            foreach (var m in _custom.SelectMany(g => g.Members))
                if (m.UserId.Length == 0 && m.Platform == actor.Platform && string.Equals(m.Login, actor.Login, StringComparison.OrdinalIgnoreCase))
                {
                    m.UserId = actor.UserId;
                    changed = true;
                }
        if (changed) { lock (_gate) Save(); Raise(); }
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
