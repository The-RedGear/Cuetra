using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Goals;
using Cuetra.Core.Templating;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Overlays;

/// <summary>One place in a top list, as a data widget shows it.</summary>
public sealed record DataItem(int Rank, string Name, string Value, string Text);

/// <summary>
/// What a data widget shows right now: its number and most (for bars, rings and blocks), the words, and
/// its look. An empty Fill or TextColor follows the overlay theme. Note says what is missing, like a goal
/// that was deleted; the editor's preview shows it.
/// </summary>
public sealed record DataState(
    string Look, decimal? Value, decimal? Max, int? Percent, string Text, string Label, bool Done,
    IReadOnlyList<DataItem> Items, string Fill, string TextColor, double Size, bool Square, string Change, string DoneFx, string? Note);

/// <summary>
/// Reads what data widgets show from what Cuetra already has: goals, timers, live stats, the leaderboard and
/// global variables. /widget/{id}/data.json serves it; the widget's page draws it in its look.
/// </summary>
public sealed class DataWidgets
{
    /// <summary>The live stats a Viewers widget can show, with what Cuetra calls them.</summary>
    public static readonly IReadOnlyList<(string Key, string Title)> LiveStats =
    [
        ("viewers", "Viewers now"), ("peakViewers", "Most viewers this stream"), ("chatPerMinute", "Chat messages a minute"),
        ("viewers.twitch", "Viewers on Twitch"), ("viewers.youtube", "Viewers on YouTube"), ("viewers.kick", "Viewers on Kick"),
    ];

    readonly ConcurrentDictionary<string, decimal> _try = new();

    public GoalService? Goals { get; init; }
    public TimerService? Timers { get; init; }
    /// <summary>Live stats by name without the live. prefix, like viewers or viewers.twitch.</summary>
    public Func<IReadOnlyDictionary<string, object?>>? Live { get; init; }
    /// <summary>The leaderboard for a query like stat=messages&amp;count=5, as /leaderboard.json gives it.</summary>
    public Func<string, object>? Board { get; init; }
    /// <summary>Global variables and Cuetra's own values, as %variables% read them anywhere.</summary>
    public Func<string, (bool Found, object? Value)>? Lookup { get; init; }

    // ------------------------------------------------------------------ Try buttons: the preview only

    /// <summary>Moves the preview's number by this much. The real goal, timer or stat is left alone.</summary>
    public void TryAdd(string widgetId, decimal amount) => _try.AddOrUpdate(widgetId, amount, (_, v) => v + amount);
    public void TryReset(string widgetId) => _try.TryRemove(widgetId, out _);

    /// <summary>Fills the preview to its most, to see what done looks like.</summary>
    public void TryFill(CanvasFile widget)
    {
        TryReset(widget.Id);
        var s = Read(widget);
        if (s.Max is { } max) _try[widget.Id] = max - (s.Value ?? 0);
    }

    // ------------------------------------------------------------------ reading

    /// <summary>The widget's state now. Preview adds what the Try buttons moved.</summary>
    public DataState Read(CanvasFile widget, bool preview = false)
    {
        var d = widget.Data ?? new WidgetData();
        var type = widget.Type ?? "";
        var look = WidgetData.LookFor(type, d.Look);
        var shift = preview && _try.TryGetValue(widget.Id, out var t) ? t : 0;
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        decimal? value = null, max = null;
        string label = "", fill = "", text, usual;
        string? note = null;
        bool done = false;
        var items = new List<DataItem>();

        switch (type)
        {
            case WidgetTypes.Goal:
            {
                var goals = Goals?.All() ?? [];
                var g = goals.FirstOrDefault(x => x.Id == d.Source) ?? (string.IsNullOrEmpty(d.Source) ? goals.FirstOrDefault() : null);
                if (g is null) { note = !string.IsNullOrEmpty(d.Source) ? "That goal is gone. Pick another one." : "No goals yet. Make one on Activities > Goals."; usual = ""; break; }
                value = g.Value + shift; max = g.Target; label = g.Name;
                fill = g.Definition.Color ?? GoalDefinition.UsualColor(g.Definition.Type);
                done = g.Reached || value >= max && max > 0;
                vars["current"] = GoalMath.Amount(value.Value, g.Currency);
                vars["target"] = g.TargetText;
                vars["left"] = GoalMath.Amount(Math.Max(0, g.Target - value.Value), g.Currency);
                vars["name"] = g.Name;
                usual = "%current% / %target%";
                break;
            }
            case WidgetTypes.Timer:
            {
                var timers = Timers?.All().Where(x => x.Mode != TimerMode.Schedule).ToList() ?? [];
                var tm = timers.FirstOrDefault(x => x.Id == d.Source) ?? (string.IsNullOrEmpty(d.Source) ? timers.FirstOrDefault() : null);
                if (tm is null) { note = !string.IsNullOrEmpty(d.Source) ? "That timer is gone. Pick another one." : "No timers yet. Make one on Timers."; usual = ""; break; }
                var counts = tm.Mode.CountsDown();
                var seconds = (decimal)Math.Max(0, Math.Round((counts ? tm.Remaining ?? TimeSpan.Zero : tm.Elapsed).TotalSeconds)) + shift;
                value = Math.Max(0, seconds);
                max = counts && tm.Length is { } l ? (decimal)Math.Round(l.TotalSeconds) : null;
                label = tm.Name;
                fill = tm.Color ?? "";
                done = tm.State == TimerState.Finished || counts && value <= 0 && tm.State != TimerState.Stopped;
                vars["time"] = Clock(value.Value);
                vars["name"] = tm.Name;
                vars["current"] = vars["time"];
                usual = "%time%";
                break;
            }
            case WidgetTypes.Viewers:
            {
                var key = string.IsNullOrWhiteSpace(d.Source) ? "viewers" : d.Source.Trim();
                var stats = Live?.Invoke();
                value = (stats is not null && stats.TryGetValue(key, out var v) && Number(v) is { } n ? n : 0) + shift;
                label = LiveStats.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Title ?? key;
                vars["current"] = value.Value.ToString("#,0", CultureInfo.InvariantCulture);
                vars["name"] = label;
                usual = "%current%";
                break;
            }
            case WidgetTypes.Counter:
            case WidgetTypes.Variable:
            {
                var name = (d.Source ?? "").Trim().Trim('%');
                if (name.Length == 0) { note = type == WidgetTypes.Counter ? "Name the counter, like deaths." : "Pick a variable to show."; usual = ""; break; }
                var found = Lookup?.Invoke(name) ?? (false, null);
                var raw = found.Found ? found.Value : null;
                var number = Number(raw);
                if (number is { } num) value = num + shift;
                else if (type == WidgetTypes.Counter) value = shift;
                if (!found.Found && type == WidgetTypes.Variable) note = $"%{name}% has no value yet. It shows as soon as something sets it.";
                max = Number(Render(d.Max, vars, out _));
                done = max is { } m && m > 0 && value >= m;
                label = name;
                vars["current"] = value is { } cur ? cur.ToString("#,0.##", CultureInfo.InvariantCulture) : raw?.ToString() ?? "";
                vars["name"] = name;
                usual = "%current%";
                break;
            }
            case WidgetTypes.TopList:
            {
                var stat = string.IsNullOrWhiteSpace(d.Source) ? "messages" : d.Source.Trim();
                var count = Math.Clamp(d.Count, 1, 10);
                usual = "%rank%. %user%  %value%";
                if (Board is null) { note = "The leaderboard is not running."; break; }
                using var doc = JsonDocument.Parse(JsonSerializer.Serialize(Board($"stat={Uri.EscapeDataString(stat)}&count={count}")));
                var root = doc.RootElement;
                label = root.TryGetProperty("statTitle", out var st) ? st.GetString() ?? stat : stat;
                vars["name"] = label;
                if (root.TryGetProperty("entries", out var entries))
                    foreach (var e in entries.EnumerateArray())
                    {
                        var rank = e.GetProperty("rank").GetInt32();
                        var user = e.GetProperty("user").GetString() ?? "";
                        var shown = e.GetProperty("display").GetString() ?? "";
                        var line = new Dictionary<string, object?>(vars, StringComparer.OrdinalIgnoreCase) { ["rank"] = rank, ["user"] = user, ["value"] = shown };
                        items.Add(new DataItem(rank, user, shown, Render(string.IsNullOrWhiteSpace(d.Text) ? usual : d.Text, line, out _)));
                    }
                if (items.Count == 0) note = "Nobody on this list yet. It fills in as chat talks.";
                break;
            }
            default:
                usual = "";
                note = "This widget does not show data.";
                break;
        }

        int? percent = value is { } val && max is { } most && most > 0 ? (int)Math.Clamp(Math.Floor(val * 100 / most), 0, 100) : null;
        vars["percent"] = percent?.ToString(CultureInfo.InvariantCulture) ?? "";
        text = type == WidgetTypes.TopList ? label
            : done && !string.IsNullOrWhiteSpace(d.DoneText) ? Render(d.DoneText, vars, out _)
            : note is not null && usual.Length == 0 ? ""
            : Render(string.IsNullOrWhiteSpace(d.Text) ? usual : d.Text, vars, out _);
        var pickedFill = Render(d.Fill, vars, out _).Trim();
        var pickedText = Render(d.TextColor, vars, out _).Trim();
        return new DataState(look, value, max, percent, text, label, done, items,
            Color(pickedFill) ?? Color(fill) ?? "", Color(pickedText) ?? "",
            Math.Clamp(d.Size, 8, 400), d.Square, d.Change, d.Done, note);
    }

    /// <summary>/widget/{id}/data.json.</summary>
    public string Json(CanvasFile widget, bool preview)
    {
        var s = Read(widget, preview);
        return JsonSerializer.Serialize(new
        {
            look = s.Look, value = s.Value, max = s.Max, percent = s.Percent, text = s.Text, label = s.Label, done = s.Done,
            items = s.Items.Select(i => new { rank = i.Rank, name = i.Name, value = i.Value, text = i.Text }),
            fill = s.Fill, textColor = s.TextColor, size = s.Size, square = s.Square, change = s.Change, doneFx = s.DoneFx,
            note = preview ? s.Note : null,
            // Turned off: the page fades out (only on stream: the preview in the editor keeps showing it).
            on = preview || !widget.Off,
            fade = Math.Round(widget.Fade, 2),
        });
    }

    /// <summary>Fills in this widget's own %current% and the rest first, then global variables.</summary>
    string Render(string? template, IReadOnlyDictionary<string, object?> vars, out IReadOnlyList<string> missing)
    {
        if (string.IsNullOrEmpty(template)) { missing = []; return ""; }
        return Template.Render(template, name => vars.TryGetValue(name, out var v) ? (true, v) : Lookup?.Invoke(name) ?? (false, null), out missing);
    }

    static decimal? Number(object? v) => v switch
    {
        null => null,
        decimal d => d,
        int i => i,
        long l => l,
        double x => (decimal)x,
        float f => (decimal)f,
        _ => decimal.TryParse(v.ToString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null,
    };

    /// <summary>A color the page can use: #RGB, #RRGGBB or #RRGGBBAA. Anything else is ignored.</summary>
    static string? Color(string? c) =>
        c is { Length: 4 or 7 or 9 } && c[0] == '#' && c[1..].All(Uri.IsHexDigit) ? c : null;

    /// <summary>Like 2:14:09, or 4:05 under an hour.</summary>
    public static string Clock(decimal seconds)
    {
        var t = TimeSpan.FromSeconds((double)Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
