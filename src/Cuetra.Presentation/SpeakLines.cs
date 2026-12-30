using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>A sound a line can end with. The empty name is "No sound".</summary>
public sealed record SoundChoice(string Name)
{
    public string Label => Name.Length == 0 ? "No sound" : Name;
    public override string ToString() => Label;
}

/// <summary>
/// Speak's line builder: a message as lines, each with its voice, its words, a sound at the end and
/// its filters. The lines are written as tag text ([Wallace] [echo 50] Help me lad [Fart]), which is
/// what Speak sends, what Recent keeps and what a recipe can use. Tag text read back turns into lines.
/// </summary>
public sealed class SpeakBuilder : ObservableObject
{
    readonly Func<IReadOnlyList<VoiceAlias>> _voices;
    readonly Func<IReadOnlyList<VoiceSound>> _sounds;
    bool _loading;

    internal SpeakBuilder(Func<IReadOnlyList<VoiceAlias>> voices, Func<IReadOnlyList<VoiceSound>> sounds, AudioFilterPresets? presets)
    {
        _voices = voices;
        _sounds = sounds;
        Presets = presets;
        AddLine = new RelayCommand(() => Add(null));
        Lines.CollectionChanged += (_, _) => { Number(); Touch(); };
        Refresh();
        Add(null);
    }

    internal AudioFilterPresets? Presets { get; }
    public ObservableCollection<SpeakLine> Lines { get; } = new();
    /// <summary>Your voices that are on: a tag can only switch to these.</summary>
    public IReadOnlyList<VoiceChoice> Voices { get => _voiceChoices; private set => Set(ref _voiceChoices, value); }
    IReadOnlyList<VoiceChoice> _voiceChoices = Array.Empty<VoiceChoice>();
    /// <summary>No sound, then your sounds that are on.</summary>
    public IReadOnlyList<SoundChoice> Sounds { get => _soundChoices; private set => Set(ref _soundChoices, value); }
    IReadOnlyList<SoundChoice> _soundChoices = Array.Empty<SoundChoice>();
    public bool HasVoices => _voiceChoices.Count > 0;
    public RelayCommand AddLine { get; }
    /// <summary>Enter in a line's words, Copy and Paste under the lines. Set by the page.</summary>
    public System.Windows.Input.ICommand? Speak { get; set; }
    public System.Windows.Input.ICommand? CopyTags { get; set; }
    public System.Windows.Input.ICommand? PasteTags { get; set; }
    /// <summary>The voice a new line starts with when there is no line before it. Set by the page.</summary>
    public string? StartVoiceId { get; set; }

    /// <summary>Fires when a line changes, not while text is being read back into lines.</summary>
    public event Action? Changed;
    internal void Touch()
    {
        Raise(nameof(TagText));
        if (!_loading) Changed?.Invoke();
    }

    /// <summary>The lines as tag text: what Speak sends.</summary>
    public string TagText => ToText();

    /// <summary>Reads the voices and sounds again, keeping each line's picks when they are still there.</summary>
    internal void Refresh()
    {
        Voices = _voices().Select(v => new VoiceChoice(v.Id, v.Name, "")).ToList();
        Sounds = new[] { new SoundChoice("") }.Concat(_sounds().Select(s => new SoundChoice(s.Name))).ToList();
        Raise(nameof(HasVoices));
        foreach (var l in Lines) l.Rebind();
    }

    internal SpeakLine Add(SpeakLine? after, string? voiceId = null)
    {
        var at = after is null ? Lines.Count : Lines.IndexOf(after) + 1;
        var near = at > 0 ? Lines[at - 1].Voice?.Key : null;
        var line = new SpeakLine(this, Voice(voiceId ?? near ?? StartVoiceId) ?? _voiceChoices.FirstOrDefault(), "", "", null);
        Lines.Insert(at, line);
        return line;
    }

    internal void Remove(SpeakLine line)
    {
        Lines.Remove(line);
        if (Lines.Count == 0) Add(null);
    }

    internal void Move(SpeakLine line, int by)
    {
        var i = Lines.IndexOf(line);
        var j = i + by;
        if (i < 0 || j < 0 || j >= Lines.Count) return;
        Lines.Move(i, j);
    }

    void Number()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].SetNumber(i + 1, Lines.Count > 1);
    }

    internal VoiceChoice? Voice(string? id) => id is null ? null : _voiceChoices.FirstOrDefault(c => c.Key == id);

    /// <summary>Every line written out: "[Voice] [filter tags] words [Sound]", one after another.</summary>
    public string ToText() => string.Join(" ", Lines.Select(l => l.ToText()).Where(t => t.Length > 0));

    /// <summary>
    /// Tag text back into lines. Each stretch in one voice with the same filters is a line; a sound joins
    /// the line before it when that line has none and the same voice and filters, else it is a line of its own.
    /// </summary>
    public void Load(string text, VoiceAlias? start)
    {
        _loading = true;
        try
        {
            Lines.Clear();
            var voices = _voices();
            var first = start ?? voices.FirstOrDefault(v => v.Id == StartVoiceId) ?? voices.FirstOrDefault() ?? new VoiceAlias { Name = "" };
            var parts = text.Trim().Length == 0 ? [] : VoiceTags.Split(text, first, "", voices, _sounds(), FilterTag.All(Presets));
            foreach (var p in parts)
            {
                var last = Lines.Count > 0 ? Lines[^1] : null;
                if (p.Sound is { } sound)
                {
                    if (last is { HasSound: false } && last.Voice?.Key == p.Voice.Id && SameFilters(last.Filters.ToList(), p.Filters)) last.Sound = Sounds.FirstOrDefault(s => s.Name == sound.Name);
                    else Lines.Add(new SpeakLine(this, Voice(p.Voice.Id), "", sound.Name, p.Filters));
                    continue;
                }
                Lines.Add(new SpeakLine(this, Voice(p.Voice.Id), p.Text, "", p.Filters));
            }
            if (Lines.Count == 0) Add(null, start?.Id);
        }
        finally { _loading = false; }
        Raise(nameof(TagText));
    }

    static bool SameFilters(IReadOnlyList<AudioFilter> a, IReadOnlyList<AudioFilter> b) =>
        a.Count == b.Count && a.Zip(b).All(x => x.First.Type == x.Second.Type && x.First.Settings.All(kv => x.Second.Settings.GetValueOrDefault(kv.Key) == kv.Value));

    /// <summary>
    /// A filter as a tag: [echo] with its defaults, [echo 50] when only its main setting changed,
    /// [echo delay=300 mix=40] otherwise. A preset is [Its name]. A filter that is off is left out.
    /// </summary>
    internal static string? TagFor(AudioFilter f, AudioFilterPresets? presets)
    {
        if (string.Equals(f.On?.Trim(), "false", StringComparison.OrdinalIgnoreCase)) return null;
        if (string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase))
        {
            var key = f.Settings.GetValueOrDefault("preset") ?? "";
            return "[" + (presets?.Find(key)?.Name ?? key) + "]";
        }
        if (AudioFilterKinds.Find(f.Type) is not { } kind) return null;
        var name = kind.Name.ToLowerInvariant();
        var changed = kind.Settings.Where(s => f.Settings.GetValueOrDefault(s.Key)?.Trim() is { Length: > 0 } v && !IsDefault(s, v)).ToList();
        if (changed.Count == 0) return $"[{name}]";
        if (changed.Count == 1 && changed[0] == FilterTag.Main(kind)) return $"[{name} {f.Settings[changed[0].Key].Trim()}]";
        return $"[{name} {string.Join(" ", changed.Select(s => s.Key + "=" + f.Settings[s.Key].Trim()))}]";
    }

    static bool IsDefault(AudioFilterSetting s, string value) =>
        AudioFilterChain.ParseRange(value) is { } r && r.Low == s.Default && r.High == s.Default;
}

/// <summary>One line of a spoken message: a voice, its words, a sound at the end, and filters for this line only.</summary>
public sealed class SpeakLine : ObservableObject
{
    readonly SpeakBuilder _owner;
    VoiceChoice? _voice;
    string _words;
    SoundChoice? _sound;
    bool _showFilters;
    int _number = 1;
    bool _numbered;

    internal SpeakLine(SpeakBuilder owner, VoiceChoice? voice, string words, string sound, IEnumerable<AudioFilter>? filters)
    {
        _owner = owner;
        _voice = voice;
        _words = words;
        _sound = owner.Sounds.FirstOrDefault(s => string.Equals(s.Name, sound, StringComparison.OrdinalIgnoreCase)) ?? owner.Sounds.FirstOrDefault();
        Filters = new FiltersEditor(filters, owner.Presets, variables: false, weights: false);
        Filters.Changed += () => { Raise(nameof(FiltersText)); Raise(nameof(HasFilters)); _owner.Touch(); };
        Remove = new RelayCommand(() => _owner.Remove(this));
        ToggleFilters = new RelayCommand(() => ShowFilters = !ShowFilters);
        AddBelow = new RelayCommand(() => _owner.Add(this));
    }

    public SpeakBuilder Owner => _owner;
    public VoiceChoice? Voice { get => _voice; set { if (Set(ref _voice, value)) _owner.Touch(); } }
    public string Words { get => _words; set { if (Set(ref _words, value ?? "")) _owner.Touch(); } }
    public SoundChoice? Sound { get => _sound; set { if (Set(ref _sound, value)) { Raise(nameof(HasSound)); _owner.Touch(); } } }
    public bool HasSound => _sound is { Name.Length: > 0 };
    public FiltersEditor Filters { get; }
    /// <summary>On the Filters button: "Echo 50, Pitch -3", or empty when the line has none.</summary>
    public string FiltersText => string.Join(", ", Filters.ToList().Select(f => SpeakBuilder.TagFor(f, _owner.Presets)).OfType<string>()
        .Select(t => t.Trim('[', ']')).Select(t => char.ToUpper(t[0], CultureInfo.CurrentCulture) + t[1..]));
    public bool HasFilters => FiltersText.Length > 0;
    public bool ShowFilters { get => _showFilters; set => Set(ref _showFilters, value); }
    public RelayCommand Remove { get; }
    public RelayCommand ToggleFilters { get; }
    public RelayCommand AddBelow { get; }
    public string NumberText => _number.ToString(CultureInfo.CurrentCulture);
    /// <summary>With one line there is nothing to number or remove.</summary>
    public bool Numbered => _numbered;
    internal void SetNumber(int n, bool numbered)
    {
        _number = n;
        _numbered = numbered;
        Raise(nameof(NumberText));
        Raise(nameof(Numbered));
    }

    internal void Rebind()
    {
        if (_voice is not null) _voice = _owner.Voice(_voice.Key);
        _sound = _owner.Sounds.FirstOrDefault(s => s.Name == _sound?.Name) ?? _owner.Sounds.FirstOrDefault();
        Raise(nameof(Voice)); Raise(nameof(Sound)); Raise(nameof(HasSound));
    }

    /// <summary>"[Voice] [echo 50] words [Sound]". A line with nothing to say or play is left out.</summary>
    public string ToText()
    {
        var words = _words.Trim();
        if (words.Length == 0 && !HasSound) return "";
        var bits = new List<string>();
        if (_voice is not null) bits.Add("[" + _voice.Name + "]");
        bits.AddRange(Filters.ToList().Select(f => SpeakBuilder.TagFor(f, _owner.Presets)).OfType<string>());
        if (words.Length > 0) bits.Add(words);
        if (HasSound) bits.Add("[" + _sound!.Name + "]");
        return string.Join(" ", bits);
    }
}
