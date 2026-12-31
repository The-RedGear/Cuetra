namespace Cuetra.Core.PngTuber;

/// <summary>
/// PNG Tuber filters: the lists saved in the avatar, and the ones steps add on top for a while (a red
/// flash for a big donation). Step filters live until their time runs out, a step takes them off, or
/// Cuetra restarts; they are never written to avatar.json.
/// </summary>
public sealed partial class PngTuberService
{
    sealed record Added(string Part, string Expression, PngFilter Filter, int Gen);

    readonly List<Added> _added = new();
    int _addedGen;

    /// <summary>The filters showing now, on the whole avatar (key "") and each part, for the expression on show.</summary>
    public Dictionary<string, List<PngFilter>> FiltersNow()
    {
        lock (_gate) return PngFilters.Showing(_avatar, ShownNow(), _added.Select(x => (x.Part, x.Expression, x.Filter)));
    }

    /// <summary>The filters steps added that are still on, with where they apply.</summary>
    public IReadOnlyList<(string Part, string Expression, PngFilter Filter)> AddedFilters()
    {
        lock (_gate) return _added.Select(x => (x.Part, x.Expression, x.Filter)).ToList();
    }

    /// <summary>For /pngtuber/live: each target's filters as the browser source draws them.</summary>
    object FiltersLive() => PngFilters.Showing(_avatar, ShownNow(), _added.Select(x => (x.Part, x.Expression, x.Filter)))
        .Select(x => new { part = x.Key, filters = x.Value.Select(FilterData) }).ToList();

    static object FilterData(PngFilter f) => new { kind = f.Kind, amount = f.Amount, color = f.Color, softness = f.Softness };

    /// <summary>For /pngtuber.json: the saved lists.</summary>
    object FiltersSaved() => _avatar.Filters.Select(l => new { part = l.Part, expression = l.Expression, filters = l.Filters.Select(f => PngFilters.Clean(f)).Where(f => f is not null).Select(f => FilterData(f!)) }).ToList();

    string FilterSummary() => PngFilters.Summary(_avatar, FiltersNow());

    /// <summary>
    /// Adds a filter on top for every browser source, not saved. It comes off after <paramref name="seconds"/>,
    /// or stays until a step takes it off when 0. <paramref name="part"/> empty is the whole avatar,
    /// <paramref name="expression"/> empty is every expression.
    /// </summary>
    public void AddFilter(string part, string expression, PngFilter filter, double seconds, string by = "")
    {
        var clean = PngFilters.Clean(filter) ?? throw new ArgumentException($"There is no filter called {filter.Kind}.", nameof(filter));
        int gen;
        lock (_gate)
        {
            if (_added.Count >= PngFilters.MostFilters * 4) _added.RemoveAt(0);
            gen = ++_addedGen;
            _added.Add(new Added(part, expression, clean, gen));
        }
        Bump();
        if (seconds > 0)
            _ = Task.Delay(TimeSpan.FromSeconds(Math.Min(seconds, 24 * 3600))).ContinueWith(_ =>
            {
                bool gone;
                lock (_gate) gone = !_disposed && _added.RemoveAll(x => x.Gen == gen) > 0;
                if (gone) Bump();
            }, TaskScheduler.Default);
    }

    /// <summary>
    /// Takes filters off: the ones steps added, and the saved ones too when <paramref name="saved"/> (then
    /// saves). Null part, expression or kind matches any. Returns how many came off.
    /// </summary>
    public int RemoveFilters(string? part, string? expression, string? kind, bool saved)
    {
        bool Is(string? want, string have) => want is null || string.Equals(want, have, StringComparison.OrdinalIgnoreCase);
        int count;
        lock (_gate) count = _added.RemoveAll(x => Is(part, x.Part) && Is(expression, x.Expression) && Is(kind, x.Filter.Kind));
        var fromFile = 0;
        if (saved)
        {
            foreach (var l in _avatar.Filters.Where(l => Is(part, l.Part) && Is(expression, l.Expression)))
                fromFile += l.Filters.RemoveAll(f => Is(kind, PngFilters.Kind(f.Kind)?.Id ?? f.Kind));
            _avatar.Filters.RemoveAll(l => l.Filters.Count == 0);
        }
        if (fromFile > 0) Save();
        else if (count > 0) Bump();
        return count + fromFile;
    }

    /// <summary>
    /// Sets the amount of every filter of this kind on the target: the ones steps added, and the saved
    /// ones (then saves). Null expression matches any. Returns how many changed.
    /// </summary>
    public int SetFilterAmount(string part, string? expression, string kind, double amount)
    {
        var k = PngFilters.Kind(kind) ?? throw new ArgumentException($"There is no filter called {kind}.", nameof(kind));
        amount = Math.Clamp(amount, k.Min, k.Max);
        bool Is(string? want, string have) => want is null || string.Equals(want, have, StringComparison.OrdinalIgnoreCase);
        int live = 0, fromFile = 0;
        lock (_gate)
            foreach (var x in _added.Where(x => string.Equals(x.Part, part, StringComparison.OrdinalIgnoreCase) && Is(expression, x.Expression) && x.Filter.Kind == k.Id))
            { x.Filter.Amount = amount; live++; }
        foreach (var l in _avatar.Filters.Where(l => string.Equals(l.Part, part, StringComparison.OrdinalIgnoreCase) && Is(expression, l.Expression)))
            foreach (var f in l.Filters.Where(f => PngFilters.Kind(f.Kind) == k))
            { f.Amount = amount; fromFile++; }
        if (fromFile > 0) Save();
        else if (live > 0) Bump();
        return live + fromFile;
    }

    /// <summary>A part or expression went away: its filter lists go too. Call before saving.</summary>
    void ForgetFilters(Func<PngFilterList, bool> gone)
    {
        _avatar.Filters.RemoveAll(l => gone(l));
        lock (_gate) _added.RemoveAll(x => gone(new PngFilterList { Part = x.Part, Expression = x.Expression }));
    }

    /// <summary>Warns about filters in avatar.json that Cuetra does not know, once, as it loads.</summary>
    void CheckFilters(PngAvatar a)
    {
        foreach (var l in a.Filters)
            foreach (var f in l.Filters.Where(f => PngFilters.Kind(f.Kind) is null))
            {
                var on = l.Part.Length == 0 ? "the whole avatar" : a.FindPart(l.Part)?.Name ?? l.Part;
                _activity.Warn(Category, $"PNG Tuber: avatar.json in UserData/PngTuber/default has a filter Cuetra does not know, \"{f.Kind}\", on {on}. It is skipped. Take it off in the PNG Tuber widget.");
            }
        a.FadeMs = Math.Clamp(a.FadeMs, 0, PngFilters.LongestFadeMs);
    }
}
