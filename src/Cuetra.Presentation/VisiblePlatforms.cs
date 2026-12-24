namespace Cuetra.Presentation;

/// <summary>
/// Which streaming platforms the streamer uses. A platform that is off is left out of menus,
/// editors and lists, so a Twitch-only streamer never sees YouTube or Kick. Saved in preferences.json.
/// </summary>
public sealed class VisiblePlatforms
{
    public sealed record Platform(string Id, string Label, bool Supported);

    /// <summary>Every platform Cuetra knows. Only Twitch chat and events are received today.</summary>
    public static readonly IReadOnlyList<Platform> All = new[]
    {
        new Platform("twitch", "Twitch", true),
        new Platform("youtube", "YouTube", false),
        new Platform("kick", "Kick", false),
    };

    readonly HashSet<string> _on = new(StringComparer.OrdinalIgnoreCase) { "twitch" };
    Action<IReadOnlyCollection<string>>? _save;

    /// <summary>Called once the preferences are read. An empty list falls back to Twitch only.</summary>
    public void Load(IEnumerable<string>? on, Action<IReadOnlyCollection<string>> save)
    {
        _save = save;
        var ids = (on ?? Array.Empty<string>()).Where(id => All.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))).ToList();
        if (ids.Count == 0) return;
        _on.Clear();
        foreach (var id in ids) _on.Add(id);
    }

    public event Action? Changed;

    public bool IsOn(string id) => _on.Contains(id);

    /// <summary>The platforms that are on, in the fixed order of <see cref="All"/>.</summary>
    public IReadOnlyList<Platform> On => All.Where(p => _on.Contains(p.Id)).ToList();

    /// <summary>More than one platform: only then do editors offer a platform choice.</summary>
    public bool Several => _on.Count > 1;

    /// <summary>Turns a platform on or off. The last one cannot be turned off.</summary>
    public bool Set(string id, bool on)
    {
        if (on ? !_on.Add(id) : _on.Count == 1 && _on.Contains(id) || !_on.Remove(id)) return false;
        _save?.Invoke(_on.ToList());
        Changed?.Invoke();
        return true;
    }

    /// <summary>True for a trigger or step area that belongs to a platform that is off.</summary>
    public bool Hides(string area) => All.Any(p => string.Equals(p.Label, area, StringComparison.OrdinalIgnoreCase) && !_on.Contains(p.Id));
}

/// <summary>One row of Settings > Platforms.</summary>
public sealed class PlatformSwitch(VisiblePlatforms.Platform platform, VisiblePlatforms all, Action<string> say) : ObservableObject
{
    public string Id => platform.Id;
    public string Label => platform.Label;
    public string? Note => platform.Supported ? null : "Not supported yet";

    public bool On
    {
        get => all.IsOn(platform.Id);
        set
        {
            if (value == all.IsOn(platform.Id)) return;
            if (!all.Set(platform.Id, value)) { say("Keep at least one platform on."); Raise(); return; }
            say(value ? $"{platform.Label} now shows in menus and editors."
                : $"{platform.Label} is hidden. Recipes that use it still work; turn it back on to edit them.");
        }
    }
}
