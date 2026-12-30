using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>
/// The PNG Tuber page's filters: the Filters panel (on the whole avatar or the picked part, in every
/// expression or the one picked above), Fade between, and the filters the stage draws, easing from one
/// expression's to the next like the browser source.
/// </summary>
public sealed partial class PngTuberPage : IListMenus
{
    public const string AddFilterMenu = "pngtuber.filters";
    /// <summary>The kinds in the order the panel lists them, under the filter rows.</summary>
    public static string FilterKindsText => string.Join(", ", PngFilters.Kinds.Select(k => k.Name)) + ". Top to bottom, in order.";

    sealed class Fade
    {
        public List<PngFilter> From = new(), To = new(), Now = new();
        public double Start;
        public string Look = "none";
    }

    readonly Dictionary<string, Fade> _fades = new(StringComparer.OrdinalIgnoreCase);
    bool _filterOnPart, _filterInOne, _filtersPreview = true, _stageColorsWork = true, _snapFilters;
    IReadOnlyList<PngFilter> _stageFilters = [];
    string _savedFilters = "";

    string SavedFilters() => System.Text.Json.JsonSerializer.Serialize(Tuber.Avatar.Filters);

    /// <summary>A step changed the saved filters: the panel and the parts list follow.</summary>
    void FiltersMaybeChanged()
    {
        if (SavedFilters() != _savedFilters) RaiseFilters();
    }

    // ------------------------------------------------------------------ the panel: on and in

    /// <summary>On picks the whole avatar or the picked part. Simple has only the whole avatar.</summary>
    public bool ShowFilterOn => IsParts;

    public bool FilterOnWhole
    {
        get => !FilterOnPart;
        set { if (value && _filterOnPart) { _filterOnPart = false; RaiseFilters(); } }
    }

    public bool FilterOnPart
    {
        get => IsParts && _filterOnPart;
        set { if (value && !_filterOnPart) { _filterOnPart = true; RaiseFilters(); } }
    }

    public string FilterPartName => Part.Name;

    /// <summary>In picks every expression or the one picked above. With one expression there is nothing to pick.</summary>
    public bool ShowFilterIn => Tuber.Avatar.Expressions.Count > 1;

    public bool FilterInEvery
    {
        get => !FilterInOne;
        set { if (value && _filterInOne) { _filterInOne = false; RaiseFilters(); } }
    }

    public bool FilterInOne
    {
        get => ShowFilterIn && _filterInOne;
        set { if (value && !_filterInOne) { _filterInOne = true; RaiseFilters(); } }
    }

    public string FilterExpressionName => Editing.Name;

    string FilterPart => FilterOnPart ? Part.Id : "";
    string FilterExpression => FilterInOne ? Editing.Id : "";
    PngFilterList? FilterListNow => Tuber.Avatar.FilterList(FilterPart, FilterExpression);

    // ------------------------------------------------------------------ the panel: the filters

    public ObservableCollection<PngFilterRow> FilterRows { get; } = new();
    public bool HasNoFilters => FilterRows.Count == 0;

    /// <summary>"None on the whole avatar in every expression yet."</summary>
    public string NoFiltersText => $"No filters on {(FilterOnPart ? Part.Name : "the whole avatar")}{(ShowFilterIn ? FilterInOne ? " in " + Editing.Name : " in every expression" : "")} yet.";

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key == AddFilterMenu
        ? PngFilters.Kinds.Select(k => MenuEntry.Do(k.Name, () => AddFilter(k))).ToList()
        : null;

    /// <summary>Adds a filter of this kind to the bottom of the list shown, and saves.</summary>
    public void AddFilter(PngFilterKind kind)
    {
        var list = FilterListNow;
        if (list is null) Tuber.Avatar.Filters.Add(list = new PngFilterList { Part = FilterPart, Expression = FilterExpression });
        if (list.Filters.Count >= PngFilters.MostFilters) { Message = $"That is {PngFilters.MostFilters} filters here, the most there can be."; return; }
        list.Filters.Add(PngFilters.New(kind));
        Tuber.Save();
        _snapFilters = true;
        RaiseFilters();
    }

    internal void RemoveFilter(PngFilter f)
    {
        if (FilterListNow is not { } list) return;
        list.Filters.Remove(f);
        if (list.Filters.Count == 0) Tuber.Avatar.Filters.Remove(list);
        Tuber.Save();
        _snapFilters = true;
        RaiseFilters();
    }

    internal void NudgeFilter(PngFilter f, bool up)
    {
        if (FilterListNow is not { } list) return;
        var i = list.Filters.IndexOf(f);
        var to = i + (up ? -1 : 1);
        if (i < 0 || to < 0 || to >= list.Filters.Count) return;
        (list.Filters[i], list.Filters[to]) = (list.Filters[to], list.Filters[i]);
        Tuber.Save();
        _snapFilters = true;
        RaiseFilters();
    }

    /// <summary>A slider moved: the stage follows at once, and it is saved soon after.</summary>
    internal void FilterEdited()
    {
        _snapFilters = true;
        _savedFilters = SavedFilters();
        SaveSoon();
        if (_clock >= 0) StepFilters(_clock);
    }

    /// <summary>Opens the same color window as everywhere else, color only.</summary>
    internal void PickFilterColor(PngFilterRow row)
    {
        var d = new LookDialog($"{row.Name} color", row.Name, null, row.Color, "", _s.Host.Icons, _s.Host.Iconify, _ui) { OnlyColor = true };
        _ui.ShowDialog(d);
        if (!d.Accepted) return;
        row.SetColor(d.Result.Color ?? PngFilters.Kind(row.Filter.Kind)?.StartColor ?? "#FFFFFF");
        Tuber.Save();
        _snapFilters = true;
    }

    void RaiseFilters()
    {
        if (FilterRows is null) return;   // while the page is being made
        _savedFilters = SavedFilters();
        FilterRows.Clear();
        foreach (var f in FilterListNow?.Filters ?? []) if (PngFilters.Kind(f.Kind) is { } k) FilterRows.Add(new PngFilterRow(this, f, k));
        Raise(nameof(ShowFilterOn)); Raise(nameof(FilterOnWhole)); Raise(nameof(FilterOnPart)); Raise(nameof(FilterPartName));
        Raise(nameof(ShowFilterIn)); Raise(nameof(FilterInEvery)); Raise(nameof(FilterInOne)); Raise(nameof(FilterExpressionName));
        Raise(nameof(HasNoFilters)); Raise(nameof(NoFiltersText));
        Raise(nameof(FadeMs)); Raise(nameof(FadeText));
        Raise(nameof(ShowsBrowserPreview));
        RebuildParts();
    }

    /// <summary>A short tag for the parts list: the part's one filter, or how many it has.</summary>
    internal string FilterTag(PngPart p)
    {
        var all = Tuber.Avatar.Filters.Where(l => string.Equals(l.Part, p.Id, StringComparison.OrdinalIgnoreCase)).SelectMany(l => l.Filters).ToList();
        return all.Count switch { 0 => "", 1 => PngFilters.Kind(all[0].Kind)?.Name ?? all[0].Kind, var n => $"{n} filters" };
    }

    // ------------------------------------------------------------------ fade between

    /// <summary>How long filters ease from one expression's to the next, in ms. 0 switches at once.</summary>
    public double FadeMs
    {
        get => Tuber.Avatar.FadeMs;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 2000) / 50) * 50;
            if (v == Tuber.Avatar.FadeMs) return;
            Tuber.Avatar.FadeMs = v;
            Raise(); Raise(nameof(FadeText));
            SaveSoon();
        }
    }

    public string FadeText => Tuber.Avatar.FadeMs.ToString(CultureInfo.InvariantCulture) + " ms";

    // ------------------------------------------------------------------ the stage

    /// <summary>The stage draws filters. Off to see the pictures as they are; never changes the stream.</summary>
    public bool FiltersPreview
    {
        get => _filtersPreview;
        set { if (Set(ref _filtersPreview, value)) { _snapFilters = true; StepFilters(_clock >= 0 ? _clock : 0); } }
    }

    /// <summary>The whole avatar's filters on the stage now, mid-fade too.</summary>
    public IReadOnlyList<PngFilter> StageFilters { get => _stageFilters; private set => Set(ref _stageFilters, value); }

    /// <summary>The stage could not make its color filter shader: the color filters only show in the browser.</summary>
    public bool StageColorsWork => _stageColorsWork;

    /// <summary>The desktop app says the stage can not draw color filters, and why. Said once in Activity.</summary>
    public void StageColorsFailed(string why)
    {
        if (!_stageColorsWork) return;
        _stageColorsWork = false;
        _s.Host.Activity.Warn(PngTuberService.Category, $"PNG Tuber: the stage can not show color filters ({why}). They still show in OBS; press Preview in browser to see them.");
        Raise(nameof(StageColorsWork)); Raise(nameof(ShowsBrowserPreview));
    }

    /// <summary>A color filter is on but the stage can not draw it: offer the browser instead.</summary>
    public bool ShowsBrowserPreview => !_stageColorsWork && _fades.Values.Any(f => f.To.Any(x => PngFilters.Kind(x.Kind)?.IsColor == true));

    /// <summary>
    /// One frame of filters at <paramref name="now"/> seconds: what shows for the expression on show, easing
    /// over Fade between when it changes. A slider edit shows at once.
    /// </summary>
    void StepFilters(double now)
    {
        var showing = _filtersPreview ? Tuber.FiltersNow() : new Dictionary<string, List<PngFilter>>();
        var fade = _snapFilters ? 0 : Tuber.Avatar.FadeMs / 1000.0;
        _snapFilters = false;
        var changed = false;
        foreach (var key in _fades.Keys.Union(showing.Keys, StringComparer.OrdinalIgnoreCase).ToList())
        {
            var to = showing.TryGetValue(key, out var l) ? l : new List<PngFilter>();
            if (!_fades.TryGetValue(key, out var f)) _fades[key] = f = new Fade();
            var look = PngFilters.Css(to);
            if (look != f.Look) { (f.From, f.To, f.Look, f.Start) = (f.Now, to, look, now); changed = true; }
            if (f.Now != f.To)
            {
                var at = fade <= 0 ? 1 : (now - f.Start) / fade;
                f.Now = at >= 1 ? f.To : PngFilters.Blend(f.From, f.To, at * at * (3 - 2 * Math.Clamp(at, 0, 1)));
                changed = true;
            }
            if (f.Now.Count == 0 && f.To.Count == 0) _fades.Remove(key);
        }
        if (changed) ApplyStageFilters();
    }

    void ApplyStageFilters()
    {
        StageFilters = _fades.TryGetValue("", out var whole) ? whole.Now : [];
        foreach (var sp in StageParts) sp.Filters = StageFiltersFor(sp.Part);
        Raise(nameof(ShowsBrowserPreview));
    }

    /// <summary>A part's filters on the stage: its own, then each group's it sits in, inside out, like the browser source.</summary>
    IReadOnlyList<PngFilter> StageFiltersFor(PngPart p)
    {
        if (!IsParts || _fades.Count == 0) return [];
        var list = new List<PngFilter>();
        if (_fades.TryGetValue(p.Id, out var own)) list.AddRange(own.Now);
        for (var at = Tuber.Avatar.ParentOf(p); at is not null; at = Tuber.Avatar.ParentOf(at))
            if (at.IsGroup && _fades.TryGetValue(at.Id, out var g)) list.AddRange(g.Now);
        return list;
    }
}

/// <summary>One filter in the Filters panel: its slider, a color where it needs one, and a cross.</summary>
public sealed class PngFilterRow : ObservableObject
{
    readonly PngTuberPage _page;

    internal PngFilterRow(PngTuberPage page, PngFilter filter, PngFilterKind kind)
    {
        _page = page;
        Filter = filter;
        Kind = kind;
        Remove = new RelayCommand(() => page.RemoveFilter(filter));
        PickColor = new RelayCommand(() => page.PickFilterColor(this));
        MoveUp = new RelayCommand(() => page.NudgeFilter(filter, up: true));
        MoveDown = new RelayCommand(() => page.NudgeFilter(filter, up: false));
    }

    public PngFilter Filter { get; }
    public PngFilterKind Kind { get; }
    public string Name => Kind.Name;
    public double Min => Kind.Min;
    public double Max => Kind.Max;
    public double SmallChange => Kind.Max - Kind.Min > 100 ? 5 : 1;

    public double Amount
    {
        get => Filter.Amount;
        set
        {
            var v = Math.Round(Math.Clamp(value, Kind.Min, Kind.Max));
            if (v == Filter.Amount) return;
            Filter.Amount = v;
            Raise(); Raise(nameof(AmountText));
            _page.FilterEdited();
        }
    }

    public string AmountText => PngFilters.AmountText(Filter);
    public bool HasColor => Kind.HasColor;
    public string Color => PngFilters.Color(Filter.Color) ?? Kind.StartColor;

    internal void SetColor(string color)
    {
        Filter.Color = PngFilters.Color(color) ?? Kind.StartColor;
        Raise(nameof(Color));
    }

    /// <summary>Shadow has a second slider: how soft its edge is.</summary>
    public bool HasSoftness => Kind.Id == "shadow";

    public double Softness
    {
        get => Filter.Softness;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0, PngFilters.MostSoftness));
            if (v == Filter.Softness) return;
            Filter.Softness = v;
            Raise(); Raise(nameof(SoftnessText));
            _page.FilterEdited();
        }
    }

    public string SoftnessText => Filter.Softness.ToString("0", CultureInfo.InvariantCulture) + " px";
    public string RemoveName => $"Remove {Name}";
    public string ColorName => $"{Name} color";
    public RelayCommand Remove { get; }
    public RelayCommand PickColor { get; }
    public RelayCommand MoveUp { get; }
    public RelayCommand MoveDown { get; }
}

public sealed partial class PngStagePart
{
    IReadOnlyList<PngFilter> _filters = [];

    /// <summary>The filters the stage draws on this part now: its own and its groups'.</summary>
    public IReadOnlyList<PngFilter> Filters { get => _filters; internal set => Set(ref _filters, value); }
}
