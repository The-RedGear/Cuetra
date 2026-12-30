using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

public enum SpeakPieceKind { Voice, Words, Sound, Filter, FilterOff }

/// <summary>A filter a piece can turn on or off: one of your presets or a built-in filter.</summary>
public sealed record FilterChoice(string Name, string Glyph, string Color, FilterTag Tag)
{
    public override string ToString() => Name;
}

/// <summary>
/// Speak's Advanced tab: the message as pieces, like recipe steps. Pick a voice, words, a sound or a filter,
/// put them in any order and set each one up. It starts empty; before a Voice piece it speaks in your
/// default voice, so a sound or a filter can come first. The pieces are written as tag text ([sfx] [Wallace] [echo 70] HELP ME LAD [/echo]), which is
/// what Speak sends, what Recent keeps and what a recipe or a viewer can paste. Tag text reads back into pieces.
/// </summary>
public sealed class PiecesBuilder : ObservableObject, IDragRows
{
    readonly Func<IReadOnlyList<VoiceAlias>> _voices;
    readonly Func<IReadOnlyList<VoiceSound>> _sounds;
    bool _loading;

    internal PiecesBuilder(Func<IReadOnlyList<VoiceAlias>> voices, Func<IReadOnlyList<VoiceSound>> sounds, AudioFilterPresets? presets)
    {
        _voices = voices;
        _sounds = sounds;
        Presets = presets;
        AddPiece = new RelayCommand(p => { if (p is string k && Enum.TryParse<SpeakPieceKind>(k, out var kind)) Add(kind, null); });
        Pieces.CollectionChanged += (_, _) => { Raise(nameof(IsEmpty)); Touch(); };
        Refresh();
    }

    internal AudioFilterPresets? Presets { get; }
    public ObservableCollection<SpeakPiece> Pieces { get; } = new();
    public bool IsEmpty => Pieces.Count == 0;
    /// <summary>Your voices that are on: a tag can only switch to these.</summary>
    public IReadOnlyList<VoiceChoice> Voices { get => _voiceChoices; private set => Set(ref _voiceChoices, value); }
    IReadOnlyList<VoiceChoice> _voiceChoices = Array.Empty<VoiceChoice>();
    /// <summary>Your sounds that are on.</summary>
    public IReadOnlyList<string> Sounds { get => _soundChoices; private set => Set(ref _soundChoices, value); }
    IReadOnlyList<string> _soundChoices = Array.Empty<string>();
    /// <summary>Your presets, then the built-in filters.</summary>
    public IReadOnlyList<FilterChoice> Filters { get => _filterChoices; private set => Set(ref _filterChoices, value); }
    IReadOnlyList<FilterChoice> _filterChoices = Array.Empty<FilterChoice>();
    public bool HasVoices => _voiceChoices.Count > 0;
    public bool HasSounds => _soundChoices.Count > 0;
    /// <summary>Adds a piece at the end. The parameter is the kind: Voice, Words, Sound, Filter or FilterOff.</summary>
    public RelayCommand AddPiece { get; }
    /// <summary>Enter in a words piece, Copy and Paste under the pieces. Set by the page.</summary>
    public System.Windows.Input.ICommand? Speak { get; set; }
    public System.Windows.Input.ICommand? CopyTags { get; set; }
    public System.Windows.Input.ICommand? PasteTags { get; set; }

    /// <summary>Fires when a piece changes, not while text is being read back into pieces.</summary>
    public event Action? Changed;
    internal void Touch()
    {
        Raise(nameof(TagText));
        if (!_loading) Changed?.Invoke();
    }

    /// <summary>The pieces as tag text: what Speak sends.</summary>
    public string TagText => ToText();

    /// <summary>Reads the voices, sounds and filters again, keeping each piece's pick when it is still there.</summary>
    internal void Refresh()
    {
        Voices = _voices().Select(v => new VoiceChoice(v.Id, v.Name, "")).ToList();
        Sounds = _sounds().Select(s => s.Name).ToList();
        Filters = FilterTag.All(Presets).Select(t => t.IsPreset
            ? new FilterChoice(t.Name, FilterLooks.Glyph(AudioFilter.PresetType), FilterLooks.PresetColor, t)
            : new FilterChoice(AudioFilterKinds.Find(t.Filter.Type)?.Name ?? t.Name, FilterLooks.Glyph(t.Filter.Type), FilterLooks.Color(AudioFilterKinds.Find(t.Filter.Type)?.Group ?? ""), t)).ToList();
        Raise(nameof(HasVoices)); Raise(nameof(HasSounds));
        foreach (var p in Pieces) p.Rebind();
    }

    internal VoiceChoice? Voice(string? id) => id is null ? null : _voiceChoices.FirstOrDefault(c => c.Key == id);
    internal string? VoiceColor(string? id) => id is null ? null : _voices().FirstOrDefault(v => v.Id == id)?.Color;
    internal string? SoundColor(string? name) => name is null ? null : _sounds().FirstOrDefault(s => s.Name == name)?.Color;
    internal FilterChoice? Filter(string? name) => name is null ? null : _filterChoices.FirstOrDefault(f => string.Equals(f.Tag.Name, name, StringComparison.OrdinalIgnoreCase));

    internal SpeakPiece Add(SpeakPieceKind kind, SpeakPiece? after)
    {
        var at = after is null ? Pieces.Count : Pieces.IndexOf(after) + 1;
        var piece = kind switch
        {
            SpeakPieceKind.Voice => SpeakPiece.ForVoice(this, _voiceChoices.FirstOrDefault()),
            SpeakPieceKind.Sound => SpeakPiece.ForSound(this, _soundChoices.FirstOrDefault()),
            SpeakPieceKind.Filter => SpeakPiece.ForFilter(this, _filterChoices.FirstOrDefault(f => !f.Tag.IsPreset) ?? _filterChoices.FirstOrDefault(), null),
            // Stop filter: the last filter turned on before here, so it reads as a pair.
            SpeakPieceKind.FilterOff => SpeakPiece.ForFilterOff(this, Pieces.Take(at).LastOrDefault(p => p.Kind == SpeakPieceKind.Filter)?.FilterPick ?? _filterChoices.FirstOrDefault()),
            _ => SpeakPiece.ForWords(this, ""),
        };
        Pieces.Insert(at, piece);
        return piece;
    }

    internal void Remove(SpeakPiece piece) => Pieces.Remove(piece);

    internal void Move(SpeakPiece piece, int by)
    {
        var i = Pieces.IndexOf(piece);
        var j = i + by;
        if (i < 0 || j < 0 || j >= Pieces.Count) return;
        Pieces.Move(i, j);
    }

    internal void Duplicate(SpeakPiece piece)
    {
        var i = Pieces.IndexOf(piece);
        if (i >= 0) Pieces.Insert(i + 1, piece.Copy());
    }

    // ---- Drag to reorder, like recipe steps.
    public bool CanDrag(object row) => row is SpeakPiece;
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) =>
        dragged is SpeakPiece && target is SpeakPiece && dragged != target ? (wanted == DropPlace.Into ? DropPlace.Before : wanted) : null;
    public void Drop(object dragged, object target, DropPlace place)
    {
        if (dragged is not SpeakPiece d || target is not SpeakPiece t || d == t) return;
        var from = Pieces.IndexOf(d);
        var to = Pieces.IndexOf(t) + (place == DropPlace.After ? 1 : 0);
        if (from < 0 || to < 0) return;
        if (from < to) to--;
        if (from != to) Pieces.Move(from, to);
    }

    /// <summary>
    /// Every piece as tag text, in order. A filter that is already on is written with its value ([echo 50]),
    /// because a plain [echo] again would turn it off. A new voice starts with no filters, apart from the
    /// ones put just before it with nothing said or played between, which apply to that voice.
    /// </summary>
    public string ToText()
    {
        var on = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bits = new List<string>();
        foreach (var p in Pieces)
        {
            if (p.Kind == SpeakPieceKind.Voice) on.IntersectWith(fresh);
            if (p.ToText(on) is not { Length: > 0 } t) continue;
            bits.Add(t);
            if (p.Kind is SpeakPieceKind.Words or SpeakPieceKind.Sound) fresh.Clear();
            else if (p.FilterPick is { } f) { if (p.Kind == SpeakPieceKind.Filter) fresh.Add(f.Tag.Name); else fresh.Remove(f.Tag.Name); }
        }
        return string.Join(" ", bits);
    }

    /// <summary>Tag text back into pieces, one per tag or stretch of words.</summary>
    public void Load(string text)
    {
        _loading = true;
        try
        {
            Pieces.Clear();
            var parts = text.Trim().Length == 0 ? [] : VoiceTags.Read(text, _voices(), _sounds(), FilterTag.All(Presets));
            foreach (var p in parts)
                Pieces.Add(p.Kind switch
                {
                    TagPieceKind.Voice => SpeakPiece.ForVoice(this, Voice(p.Voice!.Id)),
                    TagPieceKind.Sound => SpeakPiece.ForSound(this, p.Sound!.Name),
                    TagPieceKind.Filter => SpeakPiece.ForFilter(this, Filter(p.Filter!.Name), p.Filter.Filter),
                    TagPieceKind.FilterOff => SpeakPiece.ForFilterOff(this, Filter(p.Filter!.Name)),
                    _ => SpeakPiece.ForWords(this, p.Text),
                });
        }
        finally { _loading = false; }
        Raise(nameof(TagText));
    }

    /// <summary>
    /// A filter as a tag: [echo] with its defaults, [echo 50] when only its main setting changed,
    /// [echo delay=300 mix=40] otherwise. A preset is [Its name]. With withValue, a filter at its defaults
    /// is still written with its main value, so it changes a filter that is on instead of turning it off.
    /// </summary>
    internal static string? TagFor(AudioFilter f, AudioFilterPresets? presets, bool withValue = false)
    {
        if (string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase))
        {
            var key = f.Settings.GetValueOrDefault("preset") ?? "";
            return "[" + (presets?.Find(key)?.Name ?? key) + "]";
        }
        if (AudioFilterKinds.Find(f.Type) is not { } kind) return null;
        var name = kind.Name.ToLowerInvariant();
        var changed = kind.Settings.Where(s => f.Settings.GetValueOrDefault(s.Key)?.Trim() is { Length: > 0 } v && !IsDefault(s, v)).ToList();
        if (changed.Count == 0)
            return withValue && FilterTag.Main(kind) is { } main ? $"[{name} {f.Settings.GetValueOrDefault(main.Key)?.Trim() ?? main.DefaultText}]" : $"[{name}]";
        if (changed.Count == 1 && changed[0] == FilterTag.Main(kind)) return $"[{name} {f.Settings[changed[0].Key].Trim()}]";
        return $"[{name} {string.Join(" ", changed.Select(s => s.Key + "=" + f.Settings[s.Key].Trim()))}]";
    }

    static bool IsDefault(AudioFilterSetting s, string value) =>
        AudioFilterChain.ParseRange(value) is { } r && r.Low == s.Default && r.High == s.Default;
}

/// <summary>One piece of a spoken message: a voice to switch to, words, a sound, or a filter turned on or off.</summary>
public sealed class SpeakPiece : ObservableObject
{
    readonly PiecesBuilder _owner;
    VoiceChoice? _voice;
    string _words = "";
    string? _sound;
    FilterChoice? _filter;
    FiltersEditor? _editor;
    bool _expanded;

    SpeakPiece(PiecesBuilder owner, SpeakPieceKind kind)
    {
        _owner = owner;
        Kind = kind;
        Remove = new RelayCommand(() => _owner.Remove(this));
        Toggle = new RelayCommand(() => Expanded = !Expanded);
    }

    internal static SpeakPiece ForVoice(PiecesBuilder o, VoiceChoice? v) => new(o, SpeakPieceKind.Voice) { _voice = v };
    internal static SpeakPiece ForWords(PiecesBuilder o, string words) => new(o, SpeakPieceKind.Words) { _words = words };
    internal static SpeakPiece ForSound(PiecesBuilder o, string? sound) => new(o, SpeakPieceKind.Sound) { _sound = sound };
    internal static SpeakPiece ForFilterOff(PiecesBuilder o, FilterChoice? f) => new(o, SpeakPieceKind.FilterOff) { _filter = f };
    internal static SpeakPiece ForFilter(PiecesBuilder o, FilterChoice? f, AudioFilter? values)
    {
        var p = new SpeakPiece(o, SpeakPieceKind.Filter) { _filter = f };
        p.MakeEditor(values);
        return p;
    }

    internal SpeakPiece Copy() => Kind switch
    {
        SpeakPieceKind.Voice => ForVoice(_owner, _voice),
        SpeakPieceKind.Sound => ForSound(_owner, _sound),
        SpeakPieceKind.Filter => ForFilter(_owner, _filter, _editor?.ToList().FirstOrDefault()),
        SpeakPieceKind.FilterOff => ForFilterOff(_owner, _filter),
        _ => ForWords(_owner, _words),
    };

    public PiecesBuilder Owner => _owner;
    public SpeakPieceKind Kind { get; }
    public bool IsVoice => Kind == SpeakPieceKind.Voice;
    public bool IsWords => Kind == SpeakPieceKind.Words;
    public bool IsSound => Kind == SpeakPieceKind.Sound;
    public bool IsFilter => Kind is SpeakPieceKind.Filter or SpeakPieceKind.FilterOff;
    public string Title => Kind switch
    {
        SpeakPieceKind.Voice => "Voice",
        SpeakPieceKind.Sound => "Sound",
        SpeakPieceKind.Filter => "Filter",
        SpeakPieceKind.FilterOff => "Stop filter",
        _ => "Words",
    };
    public string Glyph => Kind switch
    {
        SpeakPieceKind.Voice => Glyphs.Microphone,
        SpeakPieceKind.Sound => Glyphs.Sound,
        SpeakPieceKind.Filter => _filter?.Glyph ?? Glyphs.Sliders,
        SpeakPieceKind.FilterOff => "\uE711",
        _ => "\uE8D2",
    };
    public string Color => Kind switch
    {
        SpeakPieceKind.Voice => _owner.VoiceColor(_voice?.Key) ?? "#F27A54",
        SpeakPieceKind.Sound => _owner.SoundColor(_sound) ?? "#5BC0DE",
        SpeakPieceKind.Filter or SpeakPieceKind.FilterOff => _filter?.Color ?? "#9A9AA3",
        _ => "#9A9AA3",
    };

    public VoiceChoice? Voice { get => _voice; set { if (Set(ref _voice, value)) { Raise(nameof(Color)); _owner.Touch(); } } }
    public string Words { get => _words; set { if (Set(ref _words, value ?? "")) _owner.Touch(); } }
    public string? Sound { get => _sound; set { if (Set(ref _sound, value)) { Raise(nameof(Color)); _owner.Touch(); } } }
    /// <summary>The filter this piece turns on or off. Picking another one starts it at its defaults.</summary>
    public FilterChoice? FilterPick
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value)) return;
            if (Kind == SpeakPieceKind.Filter) MakeEditor(null);
            Raise(nameof(Glyph)); Raise(nameof(Color)); Raise(nameof(Summary));
            _owner.Touch();
        }
    }

    /// <summary>A filter piece's settings: the same sliders as Voice > Audio filters. A preset has none here.</summary>
    public FilterRow? Settings => _editor?.Rows.FirstOrDefault();
    public bool HasSettings => Settings is { Settings.Count: > 0 };
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value && HasSettings)) Raise(nameof(Chevron)); } }
    public string Chevron => _expanded ? "\uE70D" : "\uE76C";
    /// <summary>A filter's values in a few words, like "Echo 70", next to its picker.</summary>
    public string Summary
    {
        get
        {
            if (Kind != SpeakPieceKind.Filter || _editor?.ToList().FirstOrDefault() is not { } f || PiecesBuilder.TagFor(f, _owner.Presets) is not { } tag) return "";
            var body = tag.Trim('[', ']');
            var space = body.IndexOf(' ');
            return space < 0 ? "" : body[(space + 1)..];   // "echo 70" gives "70", "echo delay=500 mix=40" gives "delay=500 mix=40"
        }
    }
    public bool HasSummary => Summary.Length > 0;
    public RelayCommand Remove { get; }
    public RelayCommand Toggle { get; }

    void MakeEditor(AudioFilter? values)
    {
        _editor = null;
        _expanded = false;
        if (_filter is not null)
        {
            var start = values?.Copy() ?? _filter.Tag.Filter.Copy();
            _editor = new FiltersEditor([start], _owner.Presets, variables: false, offerPresets: false, weights: false);
            _editor.Changed += () => { Raise(nameof(Summary)); Raise(nameof(HasSummary)); _owner.Touch(); };
        }
        Raise(nameof(Settings)); Raise(nameof(HasSettings)); Raise(nameof(Expanded)); Raise(nameof(Chevron)); Raise(nameof(Summary)); Raise(nameof(HasSummary));
    }

    internal void Rebind()
    {
        if (_voice is not null) _voice = _owner.Voice(_voice.Key) ?? _voice;
        if (_filter is not null) _filter = _owner.Filter(_filter.Tag.Name) ?? _filter;
        Raise(nameof(Voice)); Raise(nameof(FilterPick)); Raise(nameof(Color)); Raise(nameof(Glyph));
    }

    /// <summary>This piece as tag text. On is the filters turned on before it, kept up to date as pieces are written.</summary>
    internal string ToText(HashSet<string> on)
    {
        switch (Kind)
        {
            case SpeakPieceKind.Voice: return _voice is null ? "" : "[" + _voice.Name + "]";
            case SpeakPieceKind.Sound: return _sound is { Length: > 0 } ? "[" + _sound + "]" : "";
            case SpeakPieceKind.Words: return _words.Trim();
            case SpeakPieceKind.FilterOff:
                if (_filter is null) return "";
                on.Remove(_filter.Tag.Name);
                return "[/" + (_filter.Tag.IsPreset ? _filter.Tag.Name : _filter.Tag.Name.ToLowerInvariant()) + "]";
            default:
                if (_filter is null || _editor?.ToList().FirstOrDefault() is not { } f) return "";
                var already = !on.Add(_filter.Tag.Name);
                // A preset that is already on stays on: its tag again would turn it off.
                if (already && _filter.Tag.IsPreset) return "";
                return PiecesBuilder.TagFor(f, _owner.Presets, withValue: already) ?? "";
        }
    }
}
