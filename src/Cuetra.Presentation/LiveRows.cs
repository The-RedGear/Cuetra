using System.Globalization;
using System.Windows.Input;

namespace Cuetra.Presentation;

public sealed record SceneButton(string Name, bool IsCurrent, ICommand Show);

public sealed record AudioButton(string Name, bool Muted, ICommand Toggle)
{
    public string State => Muted ? "Muted" : "On";
}

/// <summary>
/// One scene on Live: click to switch, right-click to group, icon and color. The row stays the same
/// object while the scene list stays the same, so a scene change only moves the On air mark.
/// </summary>
public sealed class LiveSceneRow : ObservableObject, IGroupedItem, IHasMenu
{
    readonly LiveRoomViewModel _page;
    bool _current;

    public LiveSceneRow(LiveRoomViewModel page, string name, bool current, bool nested, string group, string folder, string? color, IconImage image, ICommand show)
    {
        _page = page;
        Name = name;
        _current = current;
        Nested = nested;
        Group = group;
        Folder = folder;
        Color = color;
        Image = image;
        Show = show;
    }

    public string Name { get; }
    public bool IsCurrent { get => _current; internal set { if (Set(ref _current, value)) Raise(nameof(State)); } }
    /// <summary>Shown under the scene that contains it.</summary>
    public bool Nested { get; }
    public string Group { get; }
    public string Folder { get; }
    public string? Color { get; }
    public IconImage Image { get; }
    public ICommand Show { get; }
    public double Indent { get; set; }
    public ListLook Look => ListLook.Of(Group, Image.IsNone ? null : Image.Id, Color, Folder);
    public string State => IsCurrent ? "On air" : Nested ? "Inside another scene" : "";
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.MenuFor(this) ?? [];

    int _kids;
    bool _kidsOpen;

    /// <summary>How many scenes inside this one are listed under it. They show only once it is opened.</summary>
    public int Kids { get => _kids; internal set { if (Set(ref _kids, value)) { Raise(nameof(HasKids)); Raise(nameof(KidsText)); } } }
    public bool HasKids => _kids > 0;
    public bool KidsOpen { get => _kidsOpen; internal set { if (Set(ref _kidsOpen, value)) Raise(nameof(KidsText)); } }
    public string KidsText => _kidsOpen ? $"Hide the {Plural(_kids)} inside" : $"Show the {Plural(_kids)} inside";
    static string Plural(int n) => n == 1 ? "scene" : $"{n} scenes";
    public ICommand ToggleKids => _toggle ??= new RelayCommand(() => _page.ToggleNested(this));
    ICommand? _toggle;
}

/// <summary>
/// One audio input on Live: whether it is on air, its level, volume, mute and who hears it. The row
/// stays the same object while the inputs stay the same; a change from the app updates it in place.
/// </summary>
public sealed class LiveAudioRow : ObservableObject, IGroupedItem, IHasMenu
{
    /// <summary>The meters show -60 dB to 0 dB, like OBS's mixer.</summary>
    const double Floor = -60;
    /// <summary>How far a level falls per meter tick when the sound drops, and how long a peak line holds.</summary>
    const double Fall = 0.04;
    const int Hold = 15;

    readonly LiveRoomViewModel _page;
    AudioSource _source;
    double _left, _right, _peak;
    int _holding;
    bool _onScreen;

    public LiveAudioRow(LiveRoomViewModel page, AudioSource source, bool hasMixer, string group, string folder, string? color, IconImage image, ICommand toggle, ICommand setMonitor)
    {
        _page = page;
        _source = source;
        HasMixer = hasMixer;
        Group = group;
        Folder = folder;
        Color = color;
        Image = image;
        Toggle = toggle;
        SetMonitor = setMonitor;
    }

    public string Name => _source.Name;
    public AudioSource Source
    {
        get => _source;
        internal set
        {
            if (value == _source) return;
            var was = _source;
            _source = value;
            if (was.Muted != value.Muted) { Raise(nameof(Muted)); Raise(nameof(MuteText)); }
            if (was.Active != value.Active) { Raise(nameof(Active)); Raise(nameof(InUse)); }
            if (was.Monitor != value.Monitor) { Raise(nameof(Monitor)); Raise(nameof(MonitorOff)); Raise(nameof(MonitorOnly)); Raise(nameof(MonitorAndOutput)); Raise(nameof(Hearing)); }
            if (was.VolumeDb != value.VolumeDb && !Sending) RaiseVolume();
            Raise(nameof(State));
            Raise(nameof(StateKind));
        }
    }

    public bool Muted => _source.Muted;
    public string MuteText => Muted ? "Unmute" : "Mute";
    /// <summary>The app sends levels, volume and monitoring (OBS). Without it only mute shows.</summary>
    public bool HasMixer { get; }
    /// <summary>True while it is in a scene on air, null when the app does not say.</summary>
    public bool? Active => _source.Active;
    public bool InUse => _source.Active == true;
    public string State => Muted ? "Muted" : _source.Active switch { true => "In use", false => "Not on air", null => "On" };
    /// <summary>muted, on or idle: the color of the dot by the state.</summary>
    public string StateKind => Muted ? "muted" : _source.Active == false ? "idle" : "on";

    public AudioMonitor? Monitor => _source.Monitor;
    public bool MonitorOff => _source.Monitor == AudioMonitor.Off;
    public bool MonitorOnly => _source.Monitor == AudioMonitor.MonitorOnly;
    public bool MonitorAndOutput => _source.Monitor == AudioMonitor.MonitorAndOutput;
    /// <summary>You hear it in your headphones.</summary>
    public bool Hearing => _source.Monitor is AudioMonitor.MonitorOnly or AudioMonitor.MonitorAndOutput;

    /// <summary>The volume slider, 0 to 1, shaped like OBS's fader: 1 is 0 dB, 0.5 is about -18 dB, 0 is silent.</summary>
    public double VolumePosition
    {
        get => PositionOf(PendingDb ?? _source.VolumeDb ?? 0);
        set
        {
            var db = Math.Round(DbOf(Math.Clamp(value, 0, 1)), 1);
            if (Math.Abs(db - (PendingDb ?? _source.VolumeDb ?? 0)) < 0.05) return;
            _page.QueueVolume(this, db);
            RaiseVolume();
        }
    }
    public string VolumeText
    {
        get
        {
            var db = PendingDb ?? _source.VolumeDb;
            return db is null ? "" : db <= -100 ? "Silent" : db.Value.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
        }
    }

    public static double DbOf(double position) => position <= 0.001 ? -100 : Math.Max(-100, 60 * Math.Log10(position));
    public static double PositionOf(double db) => db <= -100 ? 0 : Math.Clamp(Math.Pow(10, db / 60), 0, 1);

    /// <summary>A volume waiting to go to the app, and whether one is on its way. While either is set, the app's echo does not move the slider.</summary>
    internal double? PendingDb { get; set; }
    internal bool Sending { get; set; }
    internal void RaiseVolume() { Raise(nameof(VolumePosition)); Raise(nameof(VolumeText)); }

    /// <summary>Set by the list while the row is on screen. Meters draw only for rows on screen.</summary>
    public bool OnScreen { get => _onScreen; set { if (_onScreen == value) return; _onScreen = value; if (!value) Silence(); } }
    /// <summary>Levels, 0 to 1 across the meter, and the peak line that holds for a moment.</summary>
    public double LevelLeft => _left;
    public double LevelRight => _right;
    public double Peak => _peak;

    /// <summary>One meter tick: the new levels (app scale), falling smoothly and holding the peak. True when anything moved.</summary>
    internal bool ShowLevels(float left, float right)
    {
        var l = Math.Max(Scale(left), _left - Fall);
        var r = Math.Max(Scale(right), _right - Fall);
        var top = Math.Max(l, r);
        double peak;
        if (top >= _peak) { peak = top; _holding = Hold; }
        else if (_holding > 0) { peak = _peak; _holding--; }
        else peak = Math.Max(top, _peak - Fall / 2);
        var moved = false;
        if (Math.Abs(l - _left) >= 0.004) { _left = l; Raise(nameof(LevelLeft)); moved = true; }
        if (Math.Abs(r - _right) >= 0.004) { _right = r; Raise(nameof(LevelRight)); moved = true; }
        if (Math.Abs(peak - _peak) >= 0.004) { _peak = peak; Raise(nameof(Peak)); moved = true; }
        return moved;
    }

    internal void Silence()
    {
        if (_left == 0 && _right == 0 && _peak == 0) return;
        _left = _right = _peak = 0;
        _holding = 0;
        Raise(nameof(LevelLeft));
        Raise(nameof(LevelRight));
        Raise(nameof(Peak));
    }

    static double Scale(float level) => level <= 0 ? 0 : Math.Clamp((20 * Math.Log10(level) - Floor) / -Floor, 0, 1);

    public string Group { get; }
    public string Folder { get; }
    public string? Color { get; }
    public IconImage Image { get; }
    public ICommand Toggle { get; }
    /// <summary>Takes "off", "monitor" or "both".</summary>
    public ICommand SetMonitor { get; }
    public double Indent { get; set; }
    public ListLook Look => ListLook.Of(Group, Image.IsNone ? null : Image.Id, Color, Folder);
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.MenuFor(this) ?? [];
}
