namespace Cuetra.Presentation;

/// <summary>
/// The platform chips at the top of a page that only some platforms can do, like Ads, Polls and
/// Predictions. Only platforms turned on in Settings > Platforms show, and only when there is more than
/// one. Picking a platform that cannot do it says so in place of the page's controls, so the page never
/// pretends every platform is Twitch.
/// </summary>
public sealed class PlatformChips : ObservableObject
{
    readonly VisiblePlatforms _platforms;
    readonly HashSet<string> _can;
    readonly string _what;
    string _selected;

    /// <param name="what">What the page does, for the message: "run ads", "run polls".</param>
    /// <param name="can">The platforms Cuetra can do it on.</param>
    public PlatformChips(VisiblePlatforms platforms, string what, params string[] can)
    {
        _platforms = platforms;
        _what = what;
        _can = new HashSet<string>(can, StringComparer.OrdinalIgnoreCase);
        _selected = can[0];
        Chips = Build();
        platforms.Changed += () =>
        {
            if (!_platforms.IsOn(_selected)) _selected = _platforms.On.FirstOrDefault(p => _can.Contains(p.Id))?.Id ?? _platforms.On[0].Id;
            Chips = Build();
            RaiseAll();
        };
    }

    public IReadOnlyList<PlatformChip> Chips { get; private set; }

    /// <summary>Chips show only when more than one platform is on.</summary>
    public bool Show => _platforms.Several;

    public string Selected
    {
        get => _selected;
        set
        {
            if (string.Equals(value, _selected, StringComparison.OrdinalIgnoreCase) || !_platforms.IsOn(value)) return;
            _selected = value;
            foreach (var c in Chips) c.Refresh();
            RaiseAll();
        }
    }

    /// <summary>True when Cuetra can do it on the picked platform, so the page shows its own controls.</summary>
    public bool CanHere => _can.Contains(_selected);
    public bool CannotHere => !CanHere;

    public string CannotText
    {
        get
        {
            var name = VisiblePlatforms.All.FirstOrDefault(p => p.Id.Equals(_selected, StringComparison.OrdinalIgnoreCase))?.Label ?? _selected;
            return $"Cuetra can't {_what} on {name} yet. Use {name}'s own site for that.";
        }
    }

    List<PlatformChip> Build() => _platforms.On.Select(p => new PlatformChip(this, p.Id, p.Label)).ToList();

    void RaiseAll()
    {
        Raise(nameof(Chips));
        Raise(nameof(Show));
        Raise(nameof(Selected));
        Raise(nameof(CanHere));
        Raise(nameof(CannotHere));
        Raise(nameof(CannotText));
    }
}

/// <summary>One platform chip.</summary>
public sealed class PlatformChip(PlatformChips owner, string id, string label) : ObservableObject
{
    public string Id => id;
    public string Label => label;
    public bool IsSelected
    {
        get => string.Equals(owner.Selected, id, StringComparison.OrdinalIgnoreCase);
        set { if (value) owner.Selected = id; else Raise(nameof(IsSelected)); }   // a chip cannot be turned off, only another picked
    }
    internal void Refresh() => Raise(nameof(IsSelected));
}
