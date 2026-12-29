using System.Text.Json.Nodes;

namespace Cuetra.Core.Mods;

/// <summary>A button on a mod page. Pressing it sends Id (and Arg, like the row it sits on) back to the mod.</summary>
public sealed record ModButton(string Id, string Label, string? Arg = null, bool Primary = false, string? Confirm = null);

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
public sealed record ModPage(string Title, string? Text, IReadOnlyList<ModBlock> Blocks)
{
    public const int MaxRows = 500;
    static readonly string[] FieldTypes = { "text", "longtext", "number", "switch", "choice" };

    /// <summary>Reads what the mod sent. Throws ModProblem naming the part that is wrong.</summary>
    public static ModPage Parse(JsonObject o, string fallbackTitle)
    {
        string? Str(JsonObject x, string key) => x[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : null;
        ModButton Button(JsonObject? b, string where)
        {
            if (b is null) throw new ModProblem($"{where} needs a button.");
            var id = Str(b, "id") is { Length: > 0 } i ? i : throw new ModProblem($"a button in {where} has no id.");
            return new ModButton(id, Str(b, "label") is { Length: > 0 } l ? l : id, Str(b, "arg"), b["primary"] is JsonValue p && p.TryGetValue<bool>(out var pr) && pr, Str(b, "confirm"));
        }
        IReadOnlyList<ModButton> Buttons(JsonNode? n, string where) =>
            n is JsonArray a ? a.Select(x => Button(x as JsonObject, where)).ToList() : Array.Empty<ModButton>();

        var blocks = new List<ModBlock>();
        if (o["blocks"] is JsonArray list)
        {
            var index = 0;
            foreach (var node in list)
            {
                index++;
                if (node is not JsonObject b) throw new ModProblem($"page part {index} is not an object.");
                var title = Str(b, "title");
                var where = title is { Length: > 0 } ? $"\"{title}\"" : $"page part {index}";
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
                            return new ModField(name, Str(f, "label") ?? name, type, Str(f, "value"), Str(f, "help"), choices);
                        }).ToList();
                        blocks.Add(new ModFormBlock(title, fields, Button(b["submit"] as JsonObject, $"the form {where}")));
                        break;
                    }
                    case "buttons":
                        blocks.Add(new ModButtonsBlock(title, Buttons(b["items"], where)));
                        break;
                    case var other:
                        throw new ModProblem($"page part {index} has type \"{other}\". Use text, stats, table, form or buttons.");
                }
            }
        }
        return new ModPage(Str(o, "title") is { Length: > 0 } t ? t : fallbackTitle, Str(o, "text"), blocks);
    }
}

/// <summary>What the mod said back after a button: a line to show under the page, and whether it is a problem.</summary>
public sealed record ModActionResult(string? Message, bool Failed);
