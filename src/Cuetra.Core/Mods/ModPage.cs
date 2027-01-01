using System.Text.Json.Nodes;

namespace Cuetra.Core.Mods;

/// <summary>
/// A button on a mod page. Pressing it sends Id (and Arg, like the row it sits on) back to the mod.
/// With an Icon (a name from ModIcons) it is drawn as that icon, with Label as its tooltip. Active: lit, like shuffle on.
/// </summary>
public sealed record ModButton(string Id, string Label, string? Arg = null, bool Primary = false, string? Confirm = null, string? Icon = null, bool Active = false);

/// <summary>The icon names a mod page can use. Cuetra draws them in its own icon font.</summary>
public static class ModIcons
{
    public static readonly IReadOnlyList<string> Names = new[]
    {
        "play", "pause", "next", "previous", "shuffle", "repeat", "repeat-one", "heart", "heart-filled", "add", "queue",
        "volume", "mute", "search", "device", "link", "remove", "refresh", "music", "list", "history", "star", "settings", "account",
    };
}

/// <summary>A slider on a mod page. Letting go sends Id with the value as Arg.</summary>
public sealed record ModSlider(string Id, string Label, int Value, int Min, int Max, string? Icon);

/// <summary>A drop-down on a mod page. Picking sends Id with the choice as Arg.</summary>
public sealed record ModChoice(string Id, string Label, IReadOnlyList<string> Choices, string? Value);

/// <summary>
/// What is playing: a picture, a name and two lines, a progress bar (moving by itself while Running;
/// dragging it sends SeekId with milliseconds), a row of control buttons, a slider and a drop-down.
/// </summary>
public sealed record ModMediaBlock(string? Title, string Name, string? Subtitle, string? Detail, string? Image, string? Link,
    long AtMs, long LengthMs, bool Running, string? SeekId, IReadOnlyList<ModButton> Controls, ModSlider? Slider, ModChoice? Choice, string? Empty) : ModBlock(Title);

/// <summary>Tabs across the page. Picking one sends Id with the tab's id as Arg; the mod then draws that tab.</summary>
public sealed record ModTab(string Id, string Label);
public sealed record ModTabsBlock(string? Title, string Id, IReadOnlyList<ModTab> Tabs, string? Selected) : ModBlock(Title);

/// <summary>A list of things with a picture, two lines, a note on the right and buttons, like songs in a queue.</summary>
public sealed record ModItem(string Name, string? Subtitle, string? Detail, string? Image, IReadOnlyList<ModButton> Buttons, bool Current);
public sealed record ModListBlock(string? Title, IReadOnlyList<ModItem> Items, string Empty) : ModBlock(Title);

/// <summary>A search box, with an optional drop-down beside it. Enter or the button sends Submit with the words in Name.</summary>
public sealed record ModSearchBlock(string? Title, string Name, string? Value, string? Hint, ModButton Submit, ModChoice? Choice) : ModBlock(Title)
{
    /// <summary>Sends the words as they are typed (after a short pause), so a list under it filters live.</summary>
    public bool Live { get; init; }
}

/// <summary>A drop-down on its own line.</summary>
public sealed record ModChoiceBlock(string? Title, ModChoice Choice) : ModBlock(Title);

/// <summary>A box in a mod page form.</summary>
public sealed record ModField(string Name, string Label, string Type, string? Value, string? Help, IReadOnlyList<string>? Choices);

public sealed record ModStat(string Label, string Value);

public sealed record ModRow(IReadOnlyList<string> Cells, IReadOnlyList<ModButton> Buttons);

/// <summary>One part of a mod page, drawn by Cuetra in its own style.</summary>
public abstract record ModBlock(string? Title);
public sealed record ModTextBlock(string? Title, string Text) : ModBlock(Title);
public sealed record ModStatsBlock(string? Title, IReadOnlyList<ModStat> Items) : ModBlock(Title);
public sealed record ModTableBlock(string? Title, IReadOnlyList<string> Columns, IReadOnlyList<ModRow> Rows, string Empty) : ModBlock(Title);
public sealed record ModFormBlock(string? Title, IReadOnlyList<ModField> Fields, ModButton Submit) : ModBlock(Title);
public sealed record ModButtonsBlock(string? Title, IReadOnlyList<ModButton> Buttons) : ModBlock(Title);

/// <summary>
/// A page a mod describes: stats, tables with row buttons, forms and buttons. Cuetra draws it, so
/// a mod page follows the theme, the accent color and the window size like every other page.
/// </summary>
public sealed record ModPage(string Title, string? Text, IReadOnlyList<ModBlock> Blocks, int? Refresh = null)
{
    /// <summary>Blocks in a panel on the right of the page, beside the main ones. Null: the page is one column.</summary>
    public ModPanel? Side { get; init; }

    public const int MaxRows = 500;
    public const int MinRefresh = 1, MaxRefresh = 300;
    static readonly string[] FieldTypes = { "text", "longtext", "number", "switch", "choice", "duration" };

    /// <summary>The units a duration box can offer, smallest first, with their length in seconds.</summary>
    public static readonly IReadOnlyList<(string Unit, long Seconds)> DurationUnits = new[] { ("seconds", 1L), ("minutes", 60L), ("hours", 3600L), ("days", 86400L) };

    /// <summary>Reads what the mod sent. Throws ModProblem naming the part that is wrong.</summary>
    public static ModPage Parse(JsonObject o, string fallbackTitle)
    {
        string? Str(JsonObject x, string key) => x[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : null;
        ModButton Button(JsonObject? b, string where)
        {
            if (b is null) throw new ModProblem($"{where} needs a button.");
            var id = Str(b, "id") is { Length: > 0 } i ? i : throw new ModProblem($"a button in {where} has no id.");
            var icon = Str(b, "icon") is { Length: > 0 } ic ? ic.ToLowerInvariant() : null;
            if (icon is not null && !ModIcons.Names.Contains(icon))
                throw new ModProblem($"the button \"{id}\" in {where} has the icon \"{icon}\". Use one of: {string.Join(", ", ModIcons.Names)}.");
            return new ModButton(id, Str(b, "label") is { Length: > 0 } l ? l : id, Str(b, "arg"), Bool(b, "primary"), Str(b, "confirm"), icon, Bool(b, "active"));
        }
        static bool Bool(JsonObject x, string key) => x[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        static long Long(JsonObject x, string key) => x[key] is JsonValue v && v.TryGetValue<long>(out var n) ? n : x[key] is JsonValue d && d.TryGetValue<double>(out var f) ? (long)f : 0;
        ModChoice? Choice(JsonNode? n, string where)
        {
            if (n is not JsonObject c) return null;
            var id = Str(c, "id") is { Length: > 0 } i ? i : throw new ModProblem($"a drop-down in {where} has no id.");
            var choices = (c["choices"] as JsonArray ?? new JsonArray()).Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).Take(MaxRows).ToList();
            return new ModChoice(id, Str(c, "label") ?? id, choices, Str(c, "value"));
        }
        ModSlider? Slider(JsonNode? n, string where)
        {
            if (n is not JsonObject c) return null;
            var id = Str(c, "id") is { Length: > 0 } i ? i : throw new ModProblem($"a slider in {where} has no id.");
            var min = (int)Long(c, "min");
            var max = c["max"] is null ? 100 : (int)Long(c, "max");
            if (max <= min) throw new ModProblem($"the slider \"{id}\" in {where} goes from {min} to {max}. Its max must be more than its min.");
            var icon = Str(c, "icon") is { Length: > 0 } ic && ModIcons.Names.Contains(ic.ToLowerInvariant()) ? ic.ToLowerInvariant() : null;
            return new ModSlider(id, Str(c, "label") ?? id, (int)Math.Clamp(Long(c, "value"), min, max), min, max, icon);
        }
        IReadOnlyList<ModButton> Buttons(JsonNode? n, string where) =>
            n is JsonArray a ? a.Select(x => Button(x as JsonObject, where)).ToList() : Array.Empty<ModButton>();

        List<ModBlock> Blocks(JsonNode? node, string part)
        {
            var blocks = new List<ModBlock>();
            if (node is not JsonArray list) return blocks;
            var index = 0;
            foreach (var item in list)
            {
                index++;
                if (item is not JsonObject b) throw new ModProblem($"{part} {index} is not an object.");
                var title = Str(b, "title");
                var where = title is { Length: > 0 } ? $"\"{title}\"" : $"{part} {index}";
                switch (Str(b, "type"))
                {
                    case "text":
                        blocks.Add(new ModTextBlock(title, Str(b, "text") ?? ""));
                        break;
                    case "stats":
                        blocks.Add(new ModStatsBlock(title, (b["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                            .Select(s => new ModStat(Str(s, "label") ?? "", Str(s, "value") ?? "")).ToList()));
                        break;
                    case "table":
                    {
                        var columns = (b["columns"] as JsonArray ?? new JsonArray()).Select(c => c is JsonValue v ? v.ToString() : "").ToList();
                        if (columns.Count == 0) throw new ModProblem($"the table {where} has no columns.");
                        var rows = (b["rows"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Take(MaxRows).Select(r =>
                        {
                            var cells = (r["cells"] as JsonArray ?? new JsonArray()).Select(c => c is JsonValue v ? v.ToString() : "").ToList();
                            while (cells.Count < columns.Count) cells.Add("");
                            return new ModRow(cells.Take(columns.Count).ToList(), Buttons(r["buttons"], where));
                        }).ToList();
                        blocks.Add(new ModTableBlock(title, columns, rows, Str(b, "empty") ?? "Nothing here yet."));
                        break;
                    }
                    case "form":
                    {
                        var fields = (b["fields"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(f =>
                        {
                            var name = Str(f, "name") is { Length: > 0 } nm ? nm : throw new ModProblem($"a box in the form {where} has no name.");
                            var type = (Str(f, "type") ?? "text").ToLowerInvariant();
                            if (!FieldTypes.Contains(type)) throw new ModProblem($"the box \"{name}\" in {where} has type \"{type}\". Use one of: {string.Join(", ", FieldTypes)}.");
                            var choices = (f["choices"] as JsonArray)?.Select(c => c?.ToString() ?? "").ToList();
                            if (type == "duration")
                            {
                                // A duration is whole seconds; its choices are the units it offers, like the Delay step's.
                                choices = (choices ?? new List<string> { "minutes", "hours" }).Select(c => c.Trim().ToLowerInvariant()).Distinct().ToList();
                                var bad = choices.FirstOrDefault(c => DurationUnits.All(u => u.Unit != c));
                                if (bad is not null || choices.Count == 0)
                                    throw new ModProblem($"the duration box \"{name}\" in {where} offers the unit \"{bad}\". Use seconds, minutes, hours or days.");
                                choices = DurationUnits.Select(u => u.Unit).Where(choices.Contains).ToList();
                            }
                            return new ModField(name, Str(f, "label") ?? name, type, Str(f, "value"), Str(f, "help"), choices);
                        }).ToList();
                        blocks.Add(new ModFormBlock(title, fields, Button(b["submit"] as JsonObject, $"the form {where}")));
                        break;
                    }
                    case "buttons":
                        blocks.Add(new ModButtonsBlock(title, Buttons(b["items"], where)));
                        break;
                    case "media":
                    {
                        var length = Math.Max(0, Long(b, "length"));
                        blocks.Add(new ModMediaBlock(title, Str(b, "name") ?? "", Str(b, "subtitle"), Str(b, "detail"), Url(Str(b, "image")), Url(Str(b, "link")),
                            Math.Clamp(Long(b, "at"), 0, length), length, Bool(b, "running"), Str(b, "seek"),
                            Buttons(b["controls"], where), Slider(b["slider"], where), Choice(b["choice"], where), Str(b, "empty")));
                        break;
                    }
                    case "tabs":
                    {
                        var id = Str(b, "id") is { Length: > 0 } i ? i : throw new ModProblem($"the tabs {where} have no id.");
                        var tabs = (b["tabs"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                            .Select(t => new ModTab(Str(t, "id") is { Length: > 0 } ti ? ti : throw new ModProblem($"a tab in {where} has no id."), Str(t, "label") ?? Str(t, "id")!)).ToList();
                        if (tabs.Count == 0) throw new ModProblem($"the tabs {where} have no tabs.");
                        blocks.Add(new ModTabsBlock(title, id, tabs, Str(b, "selected") is { } sel && tabs.Any(t => t.Id == sel) ? sel : tabs[0].Id));
                        break;
                    }
                    case "list":
                    {
                        var items = (b["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Take(MaxRows)
                            .Select(x => new ModItem(Str(x, "name") ?? "", Str(x, "subtitle"), Str(x, "detail"), Url(Str(x, "image")), Buttons(x["buttons"], where), Bool(x, "current"))).ToList();
                        blocks.Add(new ModListBlock(title, items, Str(b, "empty") ?? "Nothing here yet."));
                        break;
                    }
                    case "search":
                    {
                        var name = Str(b, "name") is { Length: > 0 } nm ? nm : "words";
                        blocks.Add(new ModSearchBlock(title, name, Str(b, "value"), Str(b, "hint"), Button(b["submit"] as JsonObject, $"the search {where}"), Choice(b["choice"], where)) { Live = Bool(b, "live") });
                        break;
                    }
                    case "choice":
                        blocks.Add(new ModChoiceBlock(title, Choice(b["choice"], where) ?? throw new ModProblem($"{where} needs a drop-down.")));
                        break;
                    case var other:
                        throw new ModProblem($"{part} {index} has type \"{other}\". Use text, stats, table, form, buttons, media, tabs, list, search or choice.");
                }
            }
            return blocks;
        }

        var blocks = Blocks(o["blocks"], "page part");
        ModPanel? side = null;
        if (o["side"] is JsonObject so)
        {
            var sideBlocks = Blocks(so["blocks"], "side panel part");
            if (sideBlocks.Count > 0 || Str(so, "text") is { Length: > 0 })
                side = new ModPanel(Str(so, "title"), Str(so, "text"), sideBlocks);
        }
        else if (o["side"] is not null)
            throw new ModProblem("the side panel is not an object. Give it title, text and blocks.");
        int? refresh = o["refresh"] is JsonValue rv && rv.TryGetValue<int>(out var r) && r > 0 ? Math.Clamp(r, MinRefresh, MaxRefresh) : null;
        return new ModPage(Str(o, "title") is { Length: > 0 } t ? t : fallbackTitle, Str(o, "text"), blocks, refresh) { Side = side };
    }


/// <summary>Only web pictures and links: a mod page never opens a file on this PC from a picture.</summary>
    static string? Url(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : null;
}

/// <summary>A panel on the right of a mod page, with its own title, line and blocks, like an editor beside a table.</summary>
public sealed record ModPanel(string? Title, string? Text, IReadOnlyList<ModBlock> Blocks);

/// <summary>What the mod said back after a button: a line to show under the page, and whether it is a problem.</summary>
public sealed record ModActionResult(string? Message, bool Failed);
