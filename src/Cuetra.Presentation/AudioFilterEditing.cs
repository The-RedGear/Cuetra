using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>The look of a filter kind: its glyph and tile color, by picker group.</summary>
public static class FilterLooks
{
    public const string PresetColor = "#E8B64C";

    public static string Glyph(string id) => id switch
    {
        AudioFilterKinds.PitchId => Glyphs.Music,
        AudioFilterKinds.SpeedId => Glyphs.Stopwatch,
        "reverb" => Glyphs.HomeOutline,
        "echo" => Glyphs.Reload,
        "lowpass" => "\uE74B",
        "highpass" => "\uE74A",
        "telephone" => "\uE717",
        "distortion" => "\uE945",
        "robot" => Glyphs.Ai,
        "lofi" => Glyphs.Gamepad,
        AudioFilter.PresetType => Glyphs.Star,
        _ => Glyphs.Sliders,
    };

    public static string Color(string group) => group switch
    {
        "Pitch and speed" => "#7FB4FF",
        "Space" => "#B6A3FF",
        "Tone" => "#4CC38A",
        "Character" => "#F2695C",
        _ => "#9A9AA3",
    };
}

/// <summary>
/// The Filters section on Edit sound, Edit voice, the Play sound and Speak steps, and a preset on
/// Voice > Audio filters: empty until a filter is added, each filter folds open to its few settings,
/// with on/off, remove and move up or down.
/// </summary>
public sealed class FiltersEditor : ObservableObject
{
    readonly AudioFilterPresets? _presets;
    bool _pickerOpen;
    string _search = "";

    /// <param name="presets">Presets to offer in Add filter, or null for none (inside a preset).</param>
    /// <param name="variables">Settings get {x} for a %variable% (steps).</param>
    /// <param name="weights">Filters can get a weight. Off for one line of a spoken message, where every filter runs.</param>
    public FiltersEditor(IEnumerable<AudioFilter>? start, AudioFilterPresets? presets, bool variables, bool offerPresets = true, bool weights = true)
    {
        _presets = offerPresets ? presets : null;
        AllowsVariables = variables;
        AllowsWeights = weights;
        foreach (var f in start ?? [])
        {
            if (f.IsOriginal) { _original = string.IsNullOrWhiteSpace(f.Weight) ? "0" : f.Weight.Trim(); continue; }
            Rows.Add(new FilterRow(this, f.Copy(), expanded: false));
        }
        _originalVar = variables && !int.TryParse(_original, out _);
        OriginalMore = new RelayCommand(() => OriginalNumber += 1);
        OriginalLess = new RelayCommand(() => OriginalNumber -= 1);
        Rows.CollectionChanged += (_, _) => Touch();
        AddFilter = new RelayCommand(() => { Search = ""; PickerOpen = !PickerOpen; });
        RaiseChances();
    }

    public ObservableCollection<FilterRow> Rows { get; } = new();
    public bool AllowsVariables { get; }
    public bool AllowsWeights { get; }
    public bool IsEmpty => Rows.Count == 0;
    public bool HasRows => Rows.Count > 0;
    public string CountText => Rows.Count switch { 0 => "", 1 => "1", var n => $"{n}, run top to bottom" };
    public RelayCommand AddFilter { get; }
    public bool PickerOpen { get => _pickerOpen; set => Set(ref _pickerOpen, value); }
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Raise(nameof(PickGroups)); } }

    /// <summary>Fires on any change, so the owner can save or write the step setting.</summary>
    public event Action? Changed;
    internal void Touch()
    {
        RaiseChances();
        Raise(nameof(IsEmpty)); Raise(nameof(HasRows)); Raise(nameof(CountText)); Raise(nameof(PickGroups)); Raise(nameof(HasWeights));
        Changed?.Invoke();
    }

    /// <summary>Some filter has a weight: a line under the chain says how weights work, and Original sound gets a weight too.</summary>
    public bool HasWeights => Rows.Any(r => r.HasWeight);

    // ---- Original sound: takes turns with the weighted filters. Picked, none of them runs. 0, the default, is never.
    string _original = "0";
    bool _originalVar;
    string _originalChance = "";
    public string OriginalWeight
    {
        get => _original;
        set
        {
            if (value is null || value == _original) return;
            _original = value;
            Raise(); Raise(nameof(OriginalNumber));
            Touch();
        }
    }
    public int OriginalNumber
    {
        get => int.TryParse(_original.Trim(), out var w) ? Math.Clamp(w, 0, AudioFilterChain.MaxWeight) : 0;
        set => OriginalWeight = Math.Clamp(value, 0, AudioFilterChain.MaxWeight).ToString(CultureInfo.InvariantCulture);
    }
    public bool OriginalVariable
    {
        get => _originalVar;
        set
        {
            if (!AllowsVariables || !Set(ref _originalVar, value)) return;
            if (!value && !int.TryParse(_original.Trim(), out _)) OriginalWeight = "0";
            Raise(nameof(OriginalIsStepper));
        }
    }
    public bool OriginalIsStepper => !_originalVar;
    public RelayCommand OriginalMore { get; }
    public RelayCommand OriginalLess { get; }
    /// <summary>Chance the clean sound plays this time, like "33%", "never" or "?".</summary>
    public string OriginalChance { get => _originalChance; private set => Set(ref _originalChance, value); }
    /// <summary>The Original sound weight as saved: only when some filter has a weight and it is not 0.</summary>
    bool SavesOriginal => HasWeights && _original.Trim() is { Length: > 0 } w && w != "0";

    /// <summary>Each weighted filter's chance this time: its weight over the weights of the weighted filters that are on.</summary>
    void RaiseChances()
    {
        static double? Number(string text) => double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? w : null;
        var weighted = Rows.Where(r => r.HasWeight && r.On).ToList();
        var numbers = weighted.Select(r => Number(r.Weight)).ToList();
        var original = Number(_original);
        var known = numbers.All(n => n is not null) && original is not null;
        var total = known ? numbers.Sum(n => n!.Value) + original!.Value : 0;
        string Chance(double? n) => !known ? "?" : n is 0 or null || total <= 0 ? "never" : (100 * n.Value / total).ToString("0", CultureInfo.InvariantCulture) + "%";
        foreach (var r in Rows)
        {
            var at = weighted.IndexOf(r);
            r.SetChance(at < 0 ? null : Chance(numbers[at]));
        }
        OriginalChance = weighted.Count == 0 ? "" : Chance(original);
    }

    public List<AudioFilter> ToList()
    {
        var list = Rows.Select(r => r.ToFilter()).ToList();
        if (SavesOriginal) list.Add(AudioFilter.Original(_original.Trim()));
        return list;
    }
    public string ToJson() => AudioFilter.ToJson(ToList());

    /// <summary>The picker: your presets first, then the built-in filters by group. Already added ones are grayed.</summary>
    public IReadOnlyList<FilterPickGroup> PickGroups
    {
        get
        {
            var q = _search.Trim();
            bool Match(string name, string blurb) => q.Length == 0 || name.Contains(q, StringComparison.OrdinalIgnoreCase) || blurb.Contains(q, StringComparison.OrdinalIgnoreCase);
            var groups = new List<FilterPickGroup>();
            if (_presets is not null)
            {
                var mine = _presets.All.Where(p => Match(p.Name, AudioFilterChain.Names(p.Filters)))
                    .Select(p => new FilterPick(p.Name, AudioFilterChain.Names(p.Filters) is { Length: > 0 } n ? n : "No filters yet", FilterLooks.Glyph(AudioFilter.PresetType), FilterLooks.PresetColor,
                        Rows.Any(r => r.IsPreset && _presets.Find(r.PresetKey)?.Id == p.Id), new RelayCommand(() => Add(AudioFilter.Preset(p.Id)))))
                    .ToList();
                if (mine.Count > 0) groups.Add(new FilterPickGroup("Your presets", mine));
            }
            foreach (var g in AudioFilterKinds.All.GroupBy(k => k.Group))
            {
                var items = g.Where(k => Match(k.Name, k.Blurb))
                    .Select(k => new FilterPick(k.Name, k.Blurb, FilterLooks.Glyph(k.Id), FilterLooks.Color(k.Group), Rows.Any(r => r.Type == k.Id), new RelayCommand(() => Add(AudioFilter.New(k)))))
                    .ToList();
                if (items.Count > 0) groups.Add(new FilterPickGroup(g.Key, items));
            }
            return groups;
        }
    }

    /// <summary>Adds a filter at the bottom, opened, and closes the picker.</summary>
    public void Add(AudioFilter filter)
    {
        PickerOpen = false;
        Rows.Add(new FilterRow(this, filter, expanded: true));
    }

    internal void Remove(FilterRow row) => Rows.Remove(row);

    internal void Move(FilterRow row, int by)
    {
        var at = Rows.IndexOf(row);
        var to = at + by;
        if (at < 0 || to < 0 || to >= Rows.Count) return;
        Rows.Move(at, to);
    }

    internal AudioFilterPresets? Presets => _presets;
}

public sealed record FilterPickGroup(string Title, IReadOnlyList<FilterPick> Items);

/// <summary>One choice in Add filter.</summary>
public sealed record FilterPick(string Name, string Blurb, string Glyph, string Color, bool Used, RelayCommand Pick)
{
    public bool CanPick => !Used;
}

/// <summary>One filter in a Filters section.</summary>
public sealed class FilterRow : ObservableObject, IHasMenu
{
    readonly FiltersEditor _owner;
    readonly AudioFilter _filter;
    readonly AudioFilterKind? _kind;
    bool _expanded;

    internal FilterRow(FiltersEditor owner, AudioFilter filter, bool expanded)
    {
        _owner = owner;
        _filter = filter;
        _kind = AudioFilterKinds.Find(filter.Type);
        _expanded = expanded && (_kind is not null || string.Equals(filter.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase));
        if (_kind is not null)
            foreach (var s in _kind.Settings)
            {
                if (s.Range)
                {
                    Settings.Add(new FilterSettingRow(this, s, "Lowest", owner.AllowsVariables, RangePart(s, low: true)));
                    Settings.Add(new FilterSettingRow(this, s, "Highest", owner.AllowsVariables, RangePart(s, low: false)));
                }
                else Settings.Add(new FilterSettingRow(this, s, s.Label, owner.AllowsVariables, filter.Settings.GetValueOrDefault(s.Key) ?? s.DefaultText));
            }
        Toggle = new RelayCommand(() => Expanded = !Expanded);
        Remove = new RelayCommand(() => _owner.Remove(this));
        More = new RelayCommand(() => WeightNumber += 1);
        Less = new RelayCommand(() => WeightNumber -= 1);
        _weightVar = owner.AllowsVariables && HasWeight && !int.TryParse(_filter.Weight!.Trim(), out _);
    }

    // ---- Weight: off by default, so the filter always runs. On, it joins the weighted filters and one of them is picked each time.
    bool _weightVar;
    string? _chance;

    public bool HasWeight
    {
        get => !string.IsNullOrWhiteSpace(_filter.Weight);
        set
        {
            if (value == HasWeight) return;
            _filter.Weight = value ? "1" : null;
            if (!value) _weightVar = false;
            Raise(); Raise(nameof(Weight)); Raise(nameof(WeightNumber)); Raise(nameof(WeightVariable)); Raise(nameof(WeightIsStepper)); Raise(nameof(WeightChip)); Raise(nameof(WeightTakesVariable));
            _owner.Touch();
        }
    }
    public string Weight
    {
        get => _filter.Weight ?? "";
        set
        {
            if (!HasWeight || value is null || value == _filter.Weight) return;
            _filter.Weight = value;
            Raise(); Raise(nameof(WeightNumber)); Raise(nameof(WeightChip));
            _owner.Touch();
        }
    }
    public int WeightNumber
    {
        get => int.TryParse(Weight.Trim(), out var w) ? Math.Clamp(w, 0, AudioFilterChain.MaxWeight) : 1;
        set => Weight = Math.Clamp(value, 0, AudioFilterChain.MaxWeight).ToString(CultureInfo.InvariantCulture);
    }
    public bool CanUseVariable => _owner.AllowsVariables;
    /// <summary>The {x} beside the weight shows only in a step, and only once the weight is on.</summary>
    public bool WeightTakesVariable => CanUseVariable && HasWeight;
    public bool WeightVariable
    {
        get => _weightVar;
        set
        {
            if (!CanUseVariable || !Set(ref _weightVar, value)) return;
            if (!value && !int.TryParse(Weight.Trim(), out _)) Weight = "1";
            Raise(nameof(WeightIsStepper));
        }
    }
    public bool WeightIsStepper => HasWeight && !_weightVar;
    public RelayCommand More { get; }
    public RelayCommand Less { get; }
    /// <summary>Chance it is the weighted filter picked this time, like "40%", "never" or "?" for a %variable%. Empty without a weight.</summary>
    public string Chance => _chance ?? "";
    internal void SetChance(string? chance) { if (_chance == chance) return; _chance = chance; Raise(nameof(Chance)); Raise(nameof(WeightChip)); }
    /// <summary>On the folded header: "weight 2, 40%". Empty without a weight.</summary>
    public string WeightChip => !HasWeight ? "" : $"weight {(int.TryParse(Weight.Trim(), out var w) ? w.ToString(CultureInfo.InvariantCulture) : Weight.Trim())}" + (Chance.Length > 0 ? ", " + Chance : "");

    /// <summary>One end of a saved range ("-3 to 3"), or the whole value when it is one number or a %variable%.</summary>
    string RangePart(AudioFilterSetting s, bool low)
    {
        var raw = _filter.Settings.GetValueOrDefault(s.Key)?.Trim() ?? "";
        if (raw.Length == 0) return s.DefaultText;
        var parts = raw.Split(" to ", 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2 ? (low ? parts[0] : parts[1]) : raw;
    }

    public string Type => _filter.Type;
    public bool IsPreset => string.Equals(_filter.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase);
    /// <summary>What the preset filter saves: the preset's id (so a new name reaches it), or a name or %variable% typed in a step.</summary>
    public string? PresetKey => IsPreset ? _filter.Settings.GetValueOrDefault("preset") : null;
    public string Name => IsPreset ? _owner.Presets?.Find(PresetKey)?.Name ?? PresetKey ?? "Preset" : _kind?.Name ?? _filter.Type;
    public string Glyph => FilterLooks.Glyph(IsPreset ? AudioFilter.PresetType : _filter.Type);
    public string Color => IsPreset ? FilterLooks.PresetColor : FilterLooks.Color(_kind?.Group ?? "");
    /// <summary>Every filter Cuetra knows folds open, a preset too, for its weight.</summary>
    public bool CanExpand => _kind is not null || IsPreset;
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value && CanExpand)) Raise(nameof(Chevron)); } }
    public string Chevron => _expanded ? "\uE70D" : "\uE76C";
    public RelayCommand Toggle { get; }
    public RelayCommand Remove { get; }
    public ObservableCollection<FilterSettingRow> Settings { get; } = new();

    /// <summary>On/off. A %variable% on switch saved in a step stays as it is while the switch shows on.</summary>
    public bool On
    {
        get => !string.Equals(_filter.On?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        set { _filter.On = value ? "true" : "false"; Raise(); Raise(nameof(Dim)); _owner.Touch(); }
    }
    public bool Dim => !On;

    /// <summary>One line for the folded filter: "300 ms, 40% repeats", "Your preset: Reverb, Low-pass".</summary>
    public string Summary
    {
        get
        {
            if (IsPreset)
                return _owner.Presets?.Find(PresetKey) is { } p ? "Your preset: " + (AudioFilterChain.Names(p.Filters) is { Length: > 0 } n ? n : "no filters yet")
                    : PresetKey?.Contains('%') == true ? "Preset from a variable" : "Preset not found. Make it on Voice > Audio filters.";
            if (_kind is null) return "Not a filter Cuetra knows. Remove it.";
            return _kind.Summary(ToFilter().Settings);
        }
    }

    internal void Changed() { Raise(nameof(Summary)); _owner.Touch(); }

    public AudioFilter ToFilter()
    {
        var f = _filter.Copy();
        if (_kind is null) return f;
        foreach (var s in _kind.Settings)
        {
            var rows = Settings.Where(r => r.Spec.Key == s.Key).ToList();
            var text = rows.Count == 2
                ? (rows[0].Value.Trim() == rows[1].Value.Trim() ? rows[0].Value.Trim() : $"{rows[0].Value.Trim()} to {rows[1].Value.Trim()}")
                : rows[0].Value.Trim();
            f.Settings[s.Key] = text;
        }
        return f;
    }

    public IReadOnlyList<MenuEntry> BuildMenu() =>
    [
        MenuEntry.Do("Move up", () => _owner.Move(this, -1), "\uE74A"),
        MenuEntry.Do("Move down", () => _owner.Move(this, 1), "\uE74B"),
        MenuEntry.Do(On ? "Turn off" : "Turn on", () => On = !On),
        .. (_owner.AllowsWeights ? [MenuEntry.Do(HasWeight ? "Remove weight" : "Give it a weight", () => { HasWeight = !HasWeight; if (HasWeight) Expanded = true; })] : Array.Empty<MenuEntry>()),
        MenuEntry.Do("Remove", () => _owner.Remove(this), Glyphs.Delete),
    ];
    /// <summary>The Weight line shows in the open filter only where weights make sense.</summary>
    public bool CanWeigh => _owner.AllowsWeights;
}

/// <summary>One slider of a filter. With {x} on it is a box for a %variable%.</summary>
public sealed class FilterSettingRow : ObservableObject
{
    readonly FilterRow _row;
    string _value;
    bool _useVariable;

    internal FilterSettingRow(FilterRow row, AudioFilterSetting spec, string label, bool variables, string value)
    {
        _row = row;
        Spec = spec;
        Label = label;
        CanUseVariable = variables;
        _value = value;
        _useVariable = variables && value.Contains('%') && AudioFilterChain.ParseRange(value) is null;
    }

    public AudioFilterSetting Spec { get; }
    public string Label { get; }
    public bool CanUseVariable { get; }
    public double Min => Spec.Min;
    public double Max => Spec.Max;
    public double Step => Spec.Step;

    public string Value
    {
        get => _value;
        set { if (Set(ref _value, value ?? "")) { Raise(nameof(SliderValue)); Raise(nameof(Shown)); _row.Changed(); } }
    }

    public double SliderValue
    {
        get => double.TryParse(_value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, Min, Max) : Spec.Default;
        set => Value = Spec.Format(Math.Clamp(Math.Round(value / Step) * Step, Min, Max));
    }

    /// <summary>"300 ms", "+2", "45%".</summary>
    public string Shown => double.TryParse(_value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Spec.Show(n) : _value;

    public bool UseVariable
    {
        get => _useVariable;
        set
        {
            if (!CanUseVariable || !Set(ref _useVariable, value)) return;
            if (!value && AudioFilterChain.ParseRange(_value) is null) Value = Spec.DefaultText;
            Raise(nameof(IsSlider));
        }
    }
    public bool IsSlider => !_useVariable;
}

/// <summary>
/// The sounds inside a folder, each with play/stop, a volume and a weight: on Edit sound under a
/// folder, and on Play sound when it plays a folder. Kept in step with the folder each time it opens.
/// </summary>
public sealed class FolderSoundsEditor : ObservableObject
{
    readonly Func<string, int, CancellationToken, Task>? _play;
    readonly Action<string>? _onError;
    string _folder = "";
    bool _subfolders;
    string? _note;
    CancellationTokenSource? _playing;

    /// <param name="play">Plays one file at a volume on the preview output, until the token stops it.</param>
    public FolderSoundsEditor(IEnumerable<FolderSound>? saved, bool variables, Func<string, int, CancellationToken, Task>? play, Action<string>? onError = null)
    {
        AllowsVariables = variables;
        _play = play;
        _onError = onError;
        foreach (var s in saved ?? []) Rows.Add(new FolderSoundRow(this, s.Copy()));
        DismissNote = new RelayCommand(() => Note = null);
    }

    public ObservableCollection<FolderSoundRow> Rows { get; } = new();
    public bool AllowsVariables { get; }
    public bool HasRows => Rows.Count > 0;
    public bool CanPlay => _play is not null;
    /// <summary>"1 sound is no longer in the folder and was taken off the list: boom.wav". Null when nothing changed.</summary>
    public string? Note { get => _note; private set => Set(ref _note, value); }
    public RelayCommand DismissNote { get; }
    public string Folder => _folder;

    public event Action? Changed;
    internal void Touch() { RaiseChances(); Changed?.Invoke(); }

    /// <summary>Reads the folder again: saved settings stay, new files join at 100% and weight 1, gone ones leave with a note.</summary>
    public void Load(string folder, bool subfolders)
    {
        _folder = folder.Trim().Trim('"');
        _subfolders = subfolders;
        Raise(nameof(Folder));
        var saved = Rows.Select(r => r.ToSound()).ToList();
        List<string> files;
        try
        {
            if (_folder.Length == 0 || _folder.Contains('%') || !SoundFolders.IsLocalPath(_folder.TrimEnd('\\') + "\\") || !Directory.Exists(_folder)) files = new();
            else files = SoundFolders.Files(_folder, subfolders);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { files = new(); }
        if (files.Count == 0 && saved.Count > 0 && !Directory.Exists(_folder)) { Raise(nameof(HasRows)); return; }  // keep the list while the folder is missing
        var (list, _, gone) = FolderSounds.Sync(saved, _folder, files);
        Rows.Clear();
        foreach (var s in list) Rows.Add(new FolderSoundRow(this, s));
        Note = gone.Count == 0 ? null : gone.Count == 1
            ? $"1 sound is no longer in the folder and was taken off the list: {gone[0]}"
            : $"{gone.Count} sounds are no longer in the folder and were taken off the list: {string.Join(", ", gone)}";
        Raise(nameof(HasRows));
        Touch();
    }

    /// <summary>The sounds with their own settings. One at 100% and weight 1 plays like a file that is not listed, so it is left out.</summary>
    public List<FolderSound> ToList() => Rows.Select(r => r.ToSound()).Where(s => !(s.Volume.Trim() is "100" or "100%" && s.Weight.Trim() == "1")).ToList();
    public string ToJson() => FolderSounds.ToJson(ToList());

    void RaiseChances()
    {
        var chances = FolderSounds.Chances(Rows.Select(r => r.ToSound()).ToList());
        for (var i = 0; i < Rows.Count; i++) Rows[i].SetChance(chances[i]);
    }

    internal async Task PlayAsync(FolderSoundRow row)
    {
        var was = row.Playing;
        StopAll();
        if (was || _play is null) return;
        var cts = _playing = new CancellationTokenSource();
        row.Playing = true;
        try
        {
            var vol = int.TryParse(row.Volume.Trim().TrimEnd('%'), out var v) ? Math.Clamp(v, 0, VoiceAlias.MaxVolume) : 100;
            await _play(Path.Combine(_folder, row.File), vol, cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { _onError?.Invoke(ex.Message); }
        finally { if (_playing == cts) row.Playing = false; }
    }

    public void StopAll()
    {
        _playing?.Cancel();
        _playing = null;
        foreach (var r in Rows) r.Playing = false;
    }
}

/// <summary>One sound inside a folder.</summary>
public sealed class FolderSoundRow : ObservableObject
{
    readonly FolderSoundsEditor _owner;
    string _volume, _weight;
    bool _playing, _volumeVar, _weightVar;
    string _chance = "";

    internal FolderSoundRow(FolderSoundsEditor owner, FolderSound s)
    {
        _owner = owner;
        File = s.File;
        _volume = string.IsNullOrWhiteSpace(s.Volume) ? "100" : s.Volume.Trim();
        _weight = string.IsNullOrWhiteSpace(s.Weight) ? "1" : s.Weight.Trim();
        _volumeVar = owner.AllowsVariables && !int.TryParse(_volume.TrimEnd('%'), out _);
        _weightVar = owner.AllowsVariables && !int.TryParse(_weight, out _);
        Play = new RelayCommand(() => _ = _owner.PlayAsync(this));
        More = new RelayCommand(() => WeightNumber += 1);
        Less = new RelayCommand(() => WeightNumber -= 1);
    }

    public string File { get; }
    public bool CanUseVariable => _owner.AllowsVariables;
    public bool CanPlay => _owner.CanPlay;
    public RelayCommand Play { get; }
    public RelayCommand More { get; }
    public RelayCommand Less { get; }
    public bool Playing { get => _playing; set { if (Set(ref _playing, value)) Raise(nameof(PlayGlyph)); } }
    public string PlayGlyph => _playing ? "\uE71A" : Glyphs.Play;

    public string Volume { get => _volume; set { if (Set(ref _volume, value ?? "")) { Raise(nameof(VolumeSlider)); Raise(nameof(VolumeText)); _owner.Touch(); } } }
    public double VolumeSlider
    {
        get => int.TryParse(_volume.TrimEnd('%'), out var v) ? Math.Clamp(v, 0, VoiceAlias.MaxVolume) : 100;
        set => Volume = ((int)Math.Round(Math.Clamp(value, 0, VoiceAlias.MaxVolume))).ToString(CultureInfo.InvariantCulture);
    }
    public string VolumeText => int.TryParse(_volume.TrimEnd('%'), out var v) ? v + "%" : _volume;
    public double MaxVolume => VoiceAlias.MaxVolume;
    public bool VolumeVariable
    {
        get => _volumeVar;
        set { if (CanUseVariable && Set(ref _volumeVar, value)) { if (!value && !int.TryParse(_volume.TrimEnd('%'), out _)) Volume = "100"; Raise(nameof(VolumeIsSlider)); } }
    }
    public bool VolumeIsSlider => !_volumeVar;

    public string Weight { get => _weight; set { if (Set(ref _weight, value ?? "")) { Raise(nameof(WeightNumber)); Raise(nameof(Off)); _owner.Touch(); } } }
    public int WeightNumber
    {
        get => int.TryParse(_weight, out var w) ? Math.Clamp(w, 0, FolderSounds.MaxWeight) : 1;
        set => Weight = Math.Clamp(value, 0, FolderSounds.MaxWeight).ToString(CultureInfo.InvariantCulture);
    }
    public bool WeightVariable
    {
        get => _weightVar;
        set { if (CanUseVariable && Set(ref _weightVar, value)) { if (!value && !int.TryParse(_weight, out _)) Weight = "1"; Raise(nameof(WeightIsStepper)); } }
    }
    public bool WeightIsStepper => !_weightVar;
    /// <summary>Weight 0: it never plays, so the row is dimmed.</summary>
    public bool Off => _weight.Trim() == "0";

    public string Chance => _chance;
    internal void SetChance(double? percent) { _chance = percent is null ? "?" : percent == 0 ? "never" : percent.Value.ToString("0", CultureInfo.InvariantCulture) + "%"; Raise(nameof(Chance)); }

    public FolderSound ToSound() => new() { File = File, Volume = _volume.Trim(), Weight = _weight.Trim() };
}
