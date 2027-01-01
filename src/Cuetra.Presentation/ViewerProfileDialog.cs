using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

public sealed class ViewerProfileDialog : DialogViewModel
{
    readonly UserDataPaths _paths;
    readonly ViewerKey _key;
    readonly bool _loaded;
    public override string Title { get; }
    public string Details { get; }
    public string Notes { get; set; } = "";
    public string Fields { get; set; } = "";
    /// <summary>Broadcaster, Moderator, VIP, Subscriber, at the top.</summary>
    public IReadOnlyList<BadgeView> Badges { get; }
    public bool HasBadges => Badges.Count > 0;

    public ViewerProfileDialog(AppSession session, ViewerRow row)
    {
        var host = session.Host;
        _paths = host.Paths;
        _key = new(row.Platform, row.UserId);
        Title = $"Viewer profile: {row.Name}";
        var stats = host.ViewerHistory.Find(_key);
        // Their roles from their last chat line, so the badge groups count them too.
        var actor = new Actor(row.Platform, row.UserId, row.Name, row.Name, stats?.Roles ?? new List<string>());
        Badges = ViewerBadges.For(host, _key, row.Name, stats);
        var balances = host.Points.Currencies.Select(c => $"{c.Id}: {host.Points.Get(_key, c.Id)}");
        var variables = host.Variables.ViewerVariables.Where(v => v.Viewer == _key).Select(v => $"{v.Name}: {v.Value}");
        Details = $"{row.Platform} / {row.UserId}\n" + string.Join("\n", balances) +
            "\nGroups: " + string.Join(", ", host.Groups.GroupsOf(actor)) +
            "\nViewer variables:\n" + string.Join("\n", variables.DefaultIfEmpty("None"));
        try
        {
            var profile = ViewerProfile.Load(_paths, _key);
            Notes = profile.Notes;
            Fields = string.Join(Environment.NewLine, profile.Fields.Select(f => $"{f.Key}: {f.Value}"));
            _loaded = true;
        }
        catch (Exception) { Error = "Could not read this profile. Check ViewerProfiles before editing."; }
    }

    protected override bool TryAccept()
    {
        if (!_loaded) return false;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Fields.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0 || !fields.TryAdd(parts[0], parts[1]))
            {
                Error = "Use Name: Value on each line. Each name must be unique.";
                return false;
            }
        }
        try { new ViewerProfile(Notes, fields).Save(_paths, _key); return true; }
        catch (Exception) { Error = "Could not save this profile. Check access to ViewerProfiles."; return false; }
    }
}
