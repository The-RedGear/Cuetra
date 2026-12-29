using System.Globalization;
using System.Text.Json.Nodes;

namespace Cuetra.Mods;

/// <summary>A button on your page. Pressing it calls OnButton with its Id and Arg.</summary>
public sealed record Button(string Id, string Label, string? Arg = null, bool Primary = false, string? Confirm = null)
{
    internal JsonObject ToJson() => new()
    {
        ["id"] = Id, ["label"] = Label, ["arg"] = Arg, ["primary"] = Primary, ["confirm"] = Confirm,
    };
}

/// <summary>
/// A page you give back from GetPage. Cuetra draws it in its own style. Add parts top to bottom:
/// new Page().Stats(("Vouchers out", 12)).Table("Vouchers", "Viewer", "Item").Row("bo", "Hydrate").
/// </summary>
public sealed class Page
{
    readonly JsonArray _blocks = new();

    public Page(string? title = null, string? text = null)
    {
        Title = title;
        Text = text;
    }

    /// <summary>Empty keeps the title from mod.json.</summary>
    public string? Title { get; set; }

    /// <summary>One line under the title.</summary>
    public string? Text { get; set; }

    /// <summary>A paragraph.</summary>
    public Page Paragraph(string text, string? title = null)
    {
        _blocks.Add(new JsonObject { ["type"] = "text", ["title"] = title, ["text"] = text });
        return this;
    }

    /// <summary>A row of numbers with labels, like ("Vouchers out", 12).</summary>
    public Page Stats(params (string Label, object? Value)[] items)
    {
        _blocks.Add(new JsonObject
        {
            ["type"] = "stats",
            ["items"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["label"] = i.Label, ["value"] = Convert.ToString(i.Value, CultureInfo.InvariantCulture) ?? "" }).ToArray()),
        });
        return this;
    }

    /// <summary>A table. Add rows to what this gives back.</summary>
    public Table Table(string title, params string[] columns)
    {
        var t = new Table(title, columns);
        _blocks.Add(t.Json);
        return t;
    }

    /// <summary>A form with boxes and one button. Add boxes to what this gives back.</summary>
    public Form Form(string title, string buttonId, string buttonLabel)
    {
        var f = new Form(title, new Button(buttonId, buttonLabel, Primary: true));
        _blocks.Add(f.Json);
        return f;
    }

    /// <summary>A row of buttons.</summary>
    public Page Buttons(params Button[] buttons)
    {
        _blocks.Add(new JsonObject { ["type"] = "buttons", ["items"] = new JsonArray(buttons.Select(b => (JsonNode)b.ToJson()).ToArray()) });
        return this;
    }

    internal JsonObject ToJson() => new() { ["title"] = Title, ["text"] = Text, ["blocks"] = _blocks.DeepClone() };
}

public sealed class Table
{
    readonly JsonArray _rows = new();

    internal Table(string title, string[] columns)
    {
        Json = new JsonObject
        {
            ["type"] = "table", ["title"] = title,
            ["columns"] = new JsonArray(columns.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["rows"] = _rows,
        };
    }

    internal JsonObject Json { get; }

    /// <summary>What the table says when it has no rows.</summary>
    public Table Empty(string text)
    {
        Json["empty"] = text;
        return this;
    }

    /// <summary>A row. Give buttons for it with Row(...).With(new Button(...)).</summary>
    public Row Row(params object?[] cells)
    {
        var row = new Row(cells.Select(c => Convert.ToString(c, CultureInfo.InvariantCulture) ?? "").ToArray());
        _rows.Add(row.Json);
        return row;
    }
}

public sealed class Row
{
    readonly JsonArray _buttons = new();

    internal Row(string[] cells)
    {
        Json = new JsonObject { ["cells"] = new JsonArray(cells.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()), ["buttons"] = _buttons };
    }

    internal JsonObject Json { get; }

    public Row With(params Button[] buttons)
    {
        foreach (var b in buttons) _buttons.Add(b.ToJson());
        return this;
    }
}

public sealed class Form
{
    readonly JsonArray _fields = new();

    internal Form(string title, Button submit)
    {
        Json = new JsonObject { ["type"] = "form", ["title"] = title, ["fields"] = _fields, ["submit"] = submit.ToJson() };
    }

    internal JsonObject Json { get; }

    Form Add(string type, string name, string label, string? value, string? help, IEnumerable<string>? choices = null)
    {
        var o = new JsonObject { ["name"] = name, ["label"] = label, ["type"] = type, ["value"] = value, ["help"] = help };
        if (choices is not null) o["choices"] = new JsonArray(choices.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray());
        _fields.Add(o);
        return this;
    }

    public Form Text(string name, string label, string? value = null, string? help = null) => Add("text", name, label, value, help);
    public Form LongText(string name, string label, string? value = null, string? help = null) => Add("longtext", name, label, value, help);
    public Form Number(string name, string label, long? value = null, string? help = null) => Add("number", name, label, value?.ToString(CultureInfo.InvariantCulture), help);
    public Form Switch(string name, string label, bool value = false, string? help = null) => Add("switch", name, label, value ? "true" : "false", help);
    public Form Choice(string name, string label, IEnumerable<string> choices, string? value = null, string? help = null) => Add("choice", name, label, value, help, choices);
}
