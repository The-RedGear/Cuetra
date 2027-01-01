using System.Globalization;
using System.Text.Json.Nodes;

namespace Cuetra.Mods;

/// <summary>
/// A button on your page. Pressing it calls OnButton with its Id and Arg. Give an Icon (play, pause, next,
/// previous, shuffle, repeat, repeat-one, heart, heart-filled, add, queue, volume, mute, search, device, link,
/// remove, refresh, music, list, history, star, settings, account) to draw it as that icon, with Label as its
/// tooltip. Active lights it up, like shuffle being on.
/// </summary>
public sealed record Button(string Id, string Label, string? Arg = null, bool Primary = false, string? Confirm = null, string? Icon = null, bool Active = false)
{
    internal JsonObject ToJson() => new()
    {
        ["id"] = Id, ["label"] = Label, ["arg"] = Arg, ["primary"] = Primary, ["confirm"] = Confirm, ["icon"] = Icon, ["active"] = Active,
    };
}

/// <summary>A drop-down. Picking a choice calls OnButton with Id, and the choice as Arg.</summary>
public sealed record Choice(string Id, string Label, IEnumerable<string> Choices, string? Value = null)
{
    internal JsonObject ToJson() => new()
    {
        ["id"] = Id, ["label"] = Label, ["value"] = Value,
        ["choices"] = new JsonArray(Choices.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
    };
}

/// <summary>A slider. Letting go calls OnButton with Id, and the value as Arg.</summary>
public sealed record Slider(string Id, string Label, int Value, int Min = 0, int Max = 100, string? Icon = null)
{
    internal JsonObject ToJson() => new() { ["id"] = Id, ["label"] = Label, ["value"] = Value, ["min"] = Min, ["max"] = Max, ["icon"] = Icon };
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

    /// <summary>While the page is open, Cuetra asks for it again this often, in seconds. Empty: only after a button.</summary>
    public int? RefreshEvery { get; set; }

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

    /// <summary>
    /// What is playing: a picture, a name and two lines. Add a progress bar, control buttons, a slider
    /// and a drop-down to what this gives back. Empty name: it says Empty instead.
    /// </summary>
    public Media Media(string name, string? subtitle = null, string? image = null, string? title = null)
    {
        var m = new Media(name, subtitle, image, title);
        _blocks.Add(m.Json);
        return m;
    }

    /// <summary>Tabs. Picking one calls OnButton with Id and the tab's id as Arg; draw what belongs under it.</summary>
    public Page Tabs(string id, string? selected, params (string Id, string Label)[] tabs)
    {
        _blocks.Add(new JsonObject
        {
            ["type"] = "tabs", ["id"] = id, ["selected"] = selected,
            ["tabs"] = new JsonArray(tabs.Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["label"] = t.Label }).ToArray()),
        });
        return this;
    }

    /// <summary>A list with pictures, like songs or playlists. Add items to what this gives back.</summary>
    public ItemList List(string? title = null)
    {
        var l = new ItemList(title);
        _blocks.Add(l.Json);
        return l;
    }

    /// <summary>
    /// A search box. Enter or its button calls OnButton with buttonId; the words are in Values[name].
    /// Live: it also calls OnButton as the streamer types, after a short pause, so a list can filter as they go.
    /// </summary>
    public Page Search(string name, string buttonId, string? value = null, string? hint = null, Choice? choice = null, string? title = null, bool live = false)
    {
        _blocks.Add(new JsonObject
        {
            ["type"] = "search", ["title"] = title, ["name"] = name, ["value"] = value, ["hint"] = hint, ["live"] = live,
            ["submit"] = new Button(buttonId, "Search", Primary: true, Icon: "search").ToJson(), ["choice"] = choice?.ToJson(),
        });
        return this;
    }

    /// <summary>A drop-down on its own line.</summary>
    public Page Choose(Choice choice, string? title = null)
    {
        _blocks.Add(new JsonObject { ["type"] = "choice", ["title"] = title, ["choice"] = choice.ToJson() });
        return this;
    }

    Page? _side;

    /// <summary>
    /// A panel on the right of the page, beside the parts you add to this page. Add parts to what this
    /// gives back, like page.Side("Prize pool").Table(...). Calling it again gives the same panel.
    /// </summary>
    public Page Side(string? title = null, string? text = null)
    {
        _side ??= new Page(title, text);
        if (title is not null) _side.Title = title;
        if (text is not null) _side.Text = text;
        return _side;
    }

    internal JsonObject ToJson() => new()
    {
        ["title"] = Title, ["text"] = Text, ["refresh"] = RefreshEvery, ["blocks"] = _blocks.DeepClone(),
        ["side"] = _side is null ? null : new JsonObject { ["title"] = _side.Title, ["text"] = _side.Text, ["blocks"] = _side._blocks.DeepClone() },
    };
}

public sealed class Media
{
    readonly JsonArray _controls = new();

    internal Media(string name, string? subtitle, string? image, string? title)
    {
        Json = new JsonObject { ["type"] = "media", ["title"] = title, ["name"] = name, ["subtitle"] = subtitle, ["image"] = image, ["controls"] = _controls };
    }

    internal JsonObject Json { get; }

    /// <summary>A smaller line under the subtitle, like the playlist it plays from.</summary>
    public Media Detail(string? text)
    {
        Json["detail"] = text;
        return this;
    }

    /// <summary>Where the picture and name lead when clicked, like the song on open.spotify.com.</summary>
    public Media Link(string? url)
    {
        Json["link"] = url;
        return this;
    }

    /// <summary>What it says when the name is empty.</summary>
    public Media Empty(string text)
    {
        Json["empty"] = text;
        return this;
    }

    /// <summary>A progress bar, in milliseconds. Running moves it along by itself. Dragging it calls OnButton with seekId and the milliseconds as Arg.</summary>
    public Media Progress(long atMs, long lengthMs, bool running, string? seekId = null)
    {
        Json["at"] = atMs;
        Json["length"] = lengthMs;
        Json["running"] = running;
        Json["seek"] = seekId;
        return this;
    }

    /// <summary>Buttons under the name, like previous, play and next. Icons look best here.</summary>
    public Media Controls(params Button[] buttons)
    {
        foreach (var b in buttons) _controls.Add(b.ToJson());
        return this;
    }

    public Media With(Slider slider)
    {
        Json["slider"] = slider.ToJson();
        return this;
    }

    public Media With(Choice choice)
    {
        Json["choice"] = choice.ToJson();
        return this;
    }
}

public sealed class ItemList
{
    readonly JsonArray _items = new();

    internal ItemList(string? title)
    {
        Json = new JsonObject { ["type"] = "list", ["title"] = title, ["items"] = _items };
    }

    internal JsonObject Json { get; }

    /// <summary>What the list says when it has nothing in it.</summary>
    public ItemList Empty(string text)
    {
        Json["empty"] = text;
        return this;
    }

    /// <summary>One thing in the list. Current marks it, like the song playing now. Give buttons with .With(...).</summary>
    public Row Item(string name, string? subtitle = null, string? detail = null, string? image = null, bool current = false)
    {
        var row = new Row(Array.Empty<string>());
        row.Json.Remove("cells");
        row.Json["name"] = name;
        row.Json["subtitle"] = subtitle;
        row.Json["detail"] = detail;
        row.Json["image"] = image;
        row.Json["current"] = current;
        _items.Add(row.Json);
        return row;
    }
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

    /// <summary>
    /// How long something lasts: a number and unit buttons, the same box as the Delay step. Units are any of
    /// seconds, minutes, hours and days (minutes and hours when none are given). OnButton gets whole seconds:
    /// page.Number(name) / 60 for minutes.
    /// </summary>
    public Form Duration(string name, string label, TimeSpan value, string? help = null, params string[] units) =>
        Add("duration", name, label, ((long)value.TotalSeconds).ToString(CultureInfo.InvariantCulture), help, units.Length == 0 ? null : units);
}
