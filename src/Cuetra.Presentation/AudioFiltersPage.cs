using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>A preset in the list on Voice > Audio filters. Kept while the page is open, so saving does not drop the one being edited.</summary>
public sealed class FilterPresetRow(AudioFilterPreset preset, string used) : ObservableObject
{
    public AudioFilterPreset Preset { get; private set; } = preset;
    public string Name => Preset.Name;
    public IReadOnlyList<string> Chips => Preset.Filters.Select(f => AudioFilterKinds.Find(f.Type)?.Name ?? f.Type).ToList();
    public string Used { get; private set; } = used;

    internal void Update(AudioFilterPreset preset, string used)
    {
        Preset = preset;
        Used = used;
        Raise(nameof(Preset)); Raise(nameof(Name)); Raise(nameof(Chips)); Raise(nameof(Used));
    }
    public string Glyph => FilterLooks.Glyph(AudioFilter.PresetType);
    public string Color => FilterLooks.PresetColor;
}

/// <summary>
/// One line in the "Hear it on" list: a voice or a sound to hear the preset on, or a title above them
/// (Voices, Sounds, then each category and folder) that cannot be picked.
/// </summary>
public sealed record TrySource(string Id, string Name, bool IsVoice, string? Color = null, string? Header = null, bool IsSection = false)
{
    public bool IsHeader => Header is not null;
    public string Glyph => IsVoice ? Glyphs.Microphone : Glyphs.Sound;

    /// <summary>A section title, then the ones in no category, then each category and its folders, in the order of their page.</summary>
    internal static IEnumerable<TrySource> Section<T>(string title, IReadOnlyList<T> items, bool voice, Func<T, string> id, Func<T, string> name, Func<T, string?> color, Func<T, string?> group, Func<T, string?> folder)
    {
        if (items.Count == 0) yield break;
        yield return new TrySource("", "", voice, Header: title, IsSection: true);
        TrySource Pick(T i) => new(id(i), name(i), voice, color(i));
        foreach (var i in items.Where(i => group(i) is null)) yield return Pick(i);
        foreach (var g in items.Select(group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var inGroup = items.Where(i => string.Equals(group(i), g, StringComparison.OrdinalIgnoreCase)).ToList();
            yield return new TrySource("", "", voice, Header: g);
            foreach (var i in inGroup.Where(i => folder(i) is null)) yield return Pick(i);
            foreach (var f in inGroup.Select(folder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                yield return new TrySource("", "", voice, Header: g + VoiceGroups.FolderSeparator + f);
                foreach (var i in inGroup.Where(i => string.Equals(folder(i), f, StringComparison.OrdinalIgnoreCase))) yield return Pick(i);
            }
        }
    }
}

/// <summary>A built-in filter on Voice > Audio filters.</summary>
public sealed record BuiltInFilterRow(string Name, string Blurb, string Glyph, string Color);

/// <summary>
/// Voice > Audio filters: the built-in filters, and presets the streamer makes (a named chain of
/// filters, like Cave = Reverb + Low-pass) to pick anywhere a filter can be picked. A preset is
/// saved as you change it. Sounds, voices and steps keep its id, so a new name reaches them all.
/// </summary>
public sealed class AudioFiltersPage : VoicePageBase, IPageMenu, IRowMenus
{
    readonly AudioFilterPresets _presets;
    FilterPresetRow? _selected;
    FiltersEditor? _editor;
    string _name = "";
    TrySource? _trySource;
    string _tryText = "";
    bool _loading, _refreshing;
    CancellationTokenSource? _try;

    public AudioFiltersPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        _presets = host.FilterPresets;
        BuiltIns = AudioFilterKinds.All.Select(k => new BuiltInFilterRow(k.Name, k.Blurb, FilterLooks.Glyph(k.Id), FilterLooks.Color(k.Group))).ToList();
        New = new RelayCommand(NewPreset);
        Duplicate = new RelayCommand(() => { if (_selected is { } r) DuplicatePreset(r.Preset); }, () => _selected is not null);
        Delete = new RelayCommand(() => { if (_selected is { } r) DeletePreset(r.Preset); }, () => _selected is not null);
        Hear = new AsyncCommand(TryAsync, ex => ui.Post(() => Note.Error(ex.Message)), () => _selected is not null) { Restartable = true };
        _presets.Changed += () => ui.Post(Refresh);
        Store.Changed += () => ui.Post(() => { Raise(nameof(TrySources)); Raise(nameof(HasTrySources)); Raise(nameof(ManyTrySources)); Raise(nameof(TrySource)); Raise(nameof(TriesVoice)); });
        Refresh();
    }

    public override string Title => "Audio filters";
    public override string? Subtitle => "Save a chain of filters as a preset. Pick it anywhere.";

    public ObservableCollection<FilterPresetRow> Presets { get; } = new();
    public bool HasNone => Presets.Count == 0;
    public IReadOnlyList<BuiltInFilterRow> BuiltIns { get; }

    public FilterPresetRow? Selected
    {
        get => _selected;
        set
        {
            if (_refreshing) return;   // the list on screen lets go of its pick while rows change
            if (!Set(ref _selected, value)) return;
            Load(value?.Preset);
            Duplicate.NotifyCanExecuteChanged(); Delete.NotifyCanExecuteChanged(); Hear.NotifyCanExecuteChanged();
        }
    }
    public bool HasSelected => _selected is not null;

    /// <summary>The selected preset's filters. No presets inside a preset.</summary>
    public FiltersEditor? Editor { get => _editor; private set => Set(ref _editor, value); }

    public string Name
    {
        get => _name;
        set { if (Set(ref _name, value ?? "")) SaveNow(); }
    }

    public string UsedText => _selected is null ? "" : "Changes reach every sound, voice and step that uses " + _selected.Name + ".";

    /// <summary>Your voices, then your sounds, each under its title and by category, to hear the preset on.</summary>
    public IReadOnlyList<TrySource> TrySources =>
        TrySource.Section("Voices", Store.All.Where(v => v.Enabled).ToList(), true, v => v.Id, v => v.Name, v => v.Color, v => v.Group, v => v.Folder)
            .Concat(TrySource.Section("Sounds", Store.Sounds.Where(s => s.Enabled && s.Mode == SoundMode.Sound).ToList(), false, s => s.Id, s => s.Name, s => s.Color, s => s.Group, s => s.Folder))
            .ToList();
    public bool HasTrySources => TrySources.Any(t => !t.IsHeader);
    /// <summary>A long list gets a search box at the top.</summary>
    public bool ManyTrySources => TrySources.Count(t => !t.IsHeader) > 8;

    /// <summary>What Hear plays the preset on. Kept by id, so a list rebuilt after a save keeps the pick.</summary>
    public TrySource? TrySource
    {
        get
        {
            var all = TrySources.Where(t => !t.IsHeader).ToList();
            // The first one shown is kept as the pick, so a sound added later does not take its place.
            return _trySource = (_trySource is { } t ? all.FirstOrDefault(x => x.Id == t.Id && x.IsVoice == t.IsVoice) : null) ?? all.FirstOrDefault();
        }
        set
        {
            if (value is null || value.IsHeader || value == _trySource) return;
            _trySource = value;
            Raise(); Raise(nameof(TriesVoice)); Raise(nameof(TryTextHint));
        }
    }

    /// <summary>A voice was picked: show the line it reads.</summary>
    public bool TriesVoice => TrySource?.IsVoice == true;

    /// <summary>What the voice reads. Empty reads "Hi, I am" and its name.</summary>
    public string TryText { get => _tryText; set => Set(ref _tryText, value ?? ""); }
    public string TryTextHint => TrySource is { IsVoice: true } v ? $"Hi, I am {v.Name}." : "";

    public RelayCommand New { get; }
    public RelayCommand Duplicate { get; }
    public RelayCommand Delete { get; }
    public AsyncCommand Hear { get; }

    void Refresh()
    {
        // Rows are updated in place and only added, moved or taken away as needed, so saving the preset
        // being edited (after adding a filter, say) keeps its row picked and its open filter open.
        var keep = _selected?.Preset.Id;
        var usage = Usage();
        var all = _presets.All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        string Used(AudioFilterPreset p) => usage.GetValueOrDefault(p.Id) is { } u ? "Used by " + u : "Not used yet";
        _refreshing = true;
        try
        {
            for (var i = Presets.Count - 1; i >= 0; i--)
                if (!all.Any(p => p.Id == Presets[i].Preset.Id)) Presets.RemoveAt(i);
            for (var i = 0; i < all.Count; i++)
            {
                var p = all[i];
                var at = Presets.ToList().FindIndex(r => r.Preset.Id == p.Id);
                if (at < 0) Presets.Insert(i, new FilterPresetRow(p, Used(p)));
                else
                {
                    if (at != i) Presets.Move(at, i);
                    Presets[i].Update(p, Used(p));
                }
            }
        }
        finally { _refreshing = false; }
        Raise(nameof(HasNone));
        var again = Presets.FirstOrDefault(r => r.Preset.Id == keep) ?? Presets.FirstOrDefault();
        if (!ReferenceEquals(again, _selected)) Selected = again;
        else { Raise(nameof(Selected)); Raise(nameof(UsedText)); }
    }

    void Load(AudioFilterPreset? p)
    {
        _loading = true;
        _name = p?.Name ?? "";
        Raise(nameof(Name));
        if (p is null) Editor = null;
        else
        {
            var editor = new FiltersEditor(p.Filters, null, variables: false, offerPresets: false);
            editor.Changed += SaveNow;
            Editor = editor;
        }
        Raise(nameof(HasSelected)); Raise(nameof(UsedText));
        _loading = false;
    }

    /// <summary>Saves the selected preset as it stands. A name that cannot be used says why and waits.</summary>
    void SaveNow()
    {
        if (_loading || _selected is null || _editor is null) return;
        var p = _selected.Preset.Copy();
        p.Name = _name.Trim();
        p.Filters = _editor.ToList();
        if (_presets.Problem(p) is { } problem) { Note.Error(problem); return; }
        Note.Clear();
        _loading = true;
        try { _presets.Save(p); }
        catch (InvalidOperationException ex) { Note.Error(ex.Message); }
        catch (IOException ex) { Note.Error("Could not save it: " + ex.Message); }
        finally { _loading = false; }
    }

    void NewPreset()
    {
        var name = Unique("New preset");
        var p = new AudioFilterPreset { Name = name };
        Try(() => _presets.Save(p));
        Selected = Presets.FirstOrDefault(r => r.Preset.Id == p.Id);
    }

    void DuplicatePreset(AudioFilterPreset source)
    {
        var p = source.Copy();
        p.Id = Guid.NewGuid().ToString("N")[..12];
        p.Name = Unique(source.Name + " copy");
        Try(() => _presets.Save(p));
        Selected = Presets.FirstOrDefault(r => r.Preset.Id == p.Id);
    }

    void DeletePreset(AudioFilterPreset p)
    {
        var used = Usage().GetValueOrDefault(p.Id);
        var ask = new ConfirmDialog("Delete preset", used is null ? $"Delete {p.Name}?" : $"{p.Name} is used by {used}. They will play without it until you pick another. Delete it?", "Delete");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        _presets.Delete(p.Id);
        Note.Ok($"Deleted {p.Name}.");
    }

    string Unique(string name)
    {
        bool Taken(string n) => _presets.Find(n) is not null || AudioFilterKinds.Find(n) is not null;
        if (!Taken(name)) return name;
        for (var i = 2; ; i++) if (!Taken($"{name} {i}")) return $"{name} {i}";
    }

    async Task TryAsync()
    {
        _try?.Cancel();
        _try = new CancellationTokenSource();
        if (_selected is null || _editor is null) return;
        var source = TrySource ?? throw new InvalidOperationException("Add a sound on Voice > Sounds or a voice on Voice > Voices to hear the preset on.");
        // A copy with only this preset's filters, so you hear the preset itself, not the preset on top of the sound's or voice's own.
        if (source.IsVoice)
        {
            var voice = Store.Find(source.Id) ?? throw new InvalidOperationException($"There is no voice called {source.Name}.");
            voice.Filters = _editor.ToList();
            var text = string.IsNullOrWhiteSpace(_tryText) ? $"Hi, I am {voice.Name}." : _tryText.Trim();
            await Queue.PreviewAsync(voice, text, _try.Token);
            return;
        }
        var sound = Store.FindSound(source.Id) ?? throw new InvalidOperationException($"There is no sound called {source.Name}.");
        sound.Filters = _editor.ToList();
        (sound.PitchLow, sound.PitchHigh, sound.SpeedLow, sound.SpeedHigh) = (0, 0, 100, 100);
        await Queue.PreviewSoundAsync(sound, _try.Token);
    }

    /// <summary>Who uses each preset, by id: "2 sounds, 1 recipe".</summary>
    Dictionary<string, string> Usage()
    {
        var counts = new Dictionary<string, (int Sounds, int Voices, int Recipes)>();
        void Count(IEnumerable<AudioFilter> filters, int s, int v, int r, HashSet<string>? seen = null)
        {
            foreach (var f in filters.Where(f => string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase)))
                if (_presets.Find(f.Settings.GetValueOrDefault("preset")) is { } p && (seen is null || seen.Add(p.Id)))
                {
                    var c = counts.GetValueOrDefault(p.Id);
                    counts[p.Id] = (c.Sounds + s, c.Voices + v, c.Recipes + r);
                }
        }
        foreach (var s in Store.Sounds) Count(s.Filters, 1, 0, 0);
        foreach (var v in Store.All) Count(v.Filters, 0, 1, 0);
        foreach (var recipe in _host.Runtime.Recipes)
        {
            var seen = new HashSet<string>();
            foreach (var step in Walk(recipe.Steps))
            {
                List<AudioFilter> list;
                try { list = AudioFilter.Parse(step.Arg("filters"), recipe.Name); } catch (InvalidOperationException) { continue; }
                Count(list, 0, 0, 1, seen);
            }
        }
        static string Part(int n, string one) => n == 0 ? "" : n == 1 ? "1 " + one : $"{n} {one}s";
        return counts.ToDictionary(kv => kv.Key, kv => string.Join(", ", new[] { Part(kv.Value.Sounds, "sound"), Part(kv.Value.Voices, "voice"), Part(kv.Value.Recipes, "recipe") }.Where(x => x.Length > 0)));
    }

    static IEnumerable<Step> Walk(IEnumerable<Step>? steps)
    {
        foreach (var s in steps ?? [])
        {
            yield return s;
            foreach (var c in Walk(s.Then).Concat(Walk(s.Else)).Concat(Walk(s.Steps))) yield return c;
        }
    }

    public IReadOnlyList<MenuEntry> PageMenu() => [MenuEntry.Do("New preset", NewPreset, Glyphs.Add)];

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not FilterPresetRow r ? null :
    [
        MenuEntry.Do("Duplicate", () => DuplicatePreset(r.Preset), Glyphs.Copy),
        MenuEntry.Do("Delete...", () => DeletePreset(r.Preset), Glyphs.Delete),
    ];
}
