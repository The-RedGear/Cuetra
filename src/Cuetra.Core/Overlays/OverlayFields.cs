using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Overlays;

/// <summary>
/// One setting a widget asks for, from its fields JSON (docs.streamelements.com/overlays/custom-widget;
/// Streamlabs uses the same shape). A type Cuetra does not know is a text box, as StreamElements does.
/// </summary>
public sealed record OverlayField(string Key, string Type, string Label, string Group, JsonNode? Default, IReadOnlyList<(string Value, string Label)> Options, double? Min, double? Max, double? Step)
{
    /// <summary>What goes after the number in the page's code, like px. Only Cuetra's own settings use it.</summary>
    public string Unit { get; init; } = "";

    /// <summary>A key or a password typed into a widget's settings. It is kept with your sign-ins, not in the overlay list or a backup.</summary>
    public bool IsSecret => Type is "text" or "password" && Regex.IsMatch(Key + " " + Label, @"token|secret|passw|api.?key|jwt|client.?id", RegexOptions.IgnoreCase);
}

public static class OverlayFields
{
    static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
        { "text", "checkbox", "colorpicker", "number", "slider", "dropdown", "image-input", "video-input", "sound-input", "googleFont", "button", "hidden", "password" };

    /// <summary>Reads a fields file, comments and trailing commas too. Throws ArgumentException with where it goes wrong.</summary>
    public static IReadOnlyList<OverlayField> Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<OverlayField>();
        JsonNode? node;
        try { node = JsonNode.Parse(json, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new ArgumentException($"its fields JSON has a mistake on line {ex.LineNumber + 1}. Fix it, or leave the fields out.", ex); }
        if (node is not JsonObject all) throw new ArgumentException("its fields JSON is not a list of fields. It should start with { and name each field.");
        var list = new List<OverlayField>();
        foreach (var (key, v) in all)
        {
            if (v is not JsonObject f) { list.Add(new(key, "hidden", key, "", v?.DeepClone(), Array.Empty<(string, string)>(), null, null, null)); continue; }
            string Text(string name) => f[name] is JsonValue s ? s.ToString() : "";
            double? Number(string name) => double.TryParse(Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
            var type = Known.FirstOrDefault(k => k.Equals(Text("type"), StringComparison.OrdinalIgnoreCase)) ?? "text";
            var options = f["options"] switch
            {
                JsonObject o => o.Select(p => (p.Key, p.Value?.ToString() ?? p.Key)).ToList(),
                JsonArray a => a.Select(x => (x?.ToString() ?? "", x?.ToString() ?? "")).ToList(),
                _ => new List<(string, string)>(),
            };
            list.Add(new(key, type, Text("label") is { Length: > 0 } l ? l : key, Text("group"), f["value"]?.DeepClone(), options, Number("min"), Number("max"), Number("step")) { Unit = Text("cuetraUnit") });
        }
        return list;
    }

    /// <summary>What a field is set to: the saved value, its own default, or the empty value for its type.</summary>
    public static JsonNode? ValueOf(OverlayField f, IReadOnlyDictionary<string, JsonNode?>? saved) =>
        saved is not null && saved.TryGetValue(f.Key, out var v) ? v?.DeepClone()
        : f.Default?.DeepClone() ?? f.Type switch { "checkbox" => false, "number" or "slider" => f.Min ?? 0, "dropdown" when f.Options.Count > 0 => f.Options[0].Value, _ => "" };

    /// <summary>The value as it goes into the page's code.</summary>
    public static string AsText(OverlayField f, JsonNode? v)
    {
        var text = v switch
        {
            null => "",
            JsonValue j when j.TryGetValue<bool>(out var b) => b ? "true" : "false",
            JsonValue j when j.TryGetValue<string>(out var s) => s,
            JsonArray a => string.Join(',', a.Select(x => x?.ToString())),
            _ => v.ToJsonString(),
        };
        return text.Length == 0 ? "" : text + f.Unit;
    }

    /// <summary>Fills {{field}} and {field} in a widget's code. Names that are not fields stay as they are.</summary>
    public static string Fill(string code, IReadOnlyDictionary<string, string> values) =>
        values.Count == 0 ? code : Regex.Replace(code, @"\{\{\s*([\w\-.$]+)\s*\}\}|\{([\w\-.$]+)\}", m =>
            values.TryGetValue(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var v) ? v : m.Value);

    /// <summary>What Streamlabs lets you set for its chat box, by the names its code uses.</summary>
    public const string StreamlabsChat = """
        {
          "text_color": { "type": "colorpicker", "label": "Text color", "value": "#ffffff" },
          "background_color": { "type": "colorpicker", "label": "Background", "value": "transparent" },
          "font_size": { "type": "slider", "label": "Text size", "value": 24, "min": 10, "max": 80, "step": 1, "cuetraUnit": "px" },
          "message_hide_delay": { "type": "slider", "label": "Seconds a message stays", "value": 30, "min": 3, "max": 600, "step": 1, "cuetraUnit": "s" }
        }
        """;

    /// <summary>What Streamlabs sets outside the alert's code: the message for each kind, the picture, the sound and the time.</summary>
    public const string StreamlabsAlerts = """
        {
          "seconds": { "type": "slider", "label": "Seconds on screen", "value": 6, "min": 2, "max": 60, "step": 1 },
          "image": { "type": "image-input", "label": "Picture or video", "value": "" },
          "sound": { "type": "sound-input", "label": "Sound", "value": "" },
          "volume": { "type": "slider", "label": "Volume", "value": 60, "min": 0, "max": 100, "step": 1 },
          "font": { "type": "googleFont", "label": "Font", "value": "Open Sans" },
          "font_size": { "type": "slider", "label": "Text size", "value": 48, "min": 12, "max": 160, "step": 1, "cuetraUnit": "px" },
          "text_color": { "type": "colorpicker", "label": "Text color", "value": "#ffffff" },
          "highlight_color": { "type": "colorpicker", "label": "Name and amount color", "value": "#32c3a6" },
          "follow": { "type": "text", "label": "Follow", "group": "Messages. Empty shows no alert", "value": "{name} is now following!" },
          "sub": { "type": "text", "label": "New sub", "group": "Messages. Empty shows no alert", "value": "{name} just subscribed!" },
          "resub": { "type": "text", "label": "Resub", "group": "Messages. Empty shows no alert", "value": "{name} subscribed for {months} months!" },
          "gift": { "type": "text", "label": "Gifted sub", "group": "Messages. Empty shows no alert", "value": "{gifter} gifted a sub to {name}!" },
          "bomb": { "type": "text", "label": "Gift bomb", "group": "Messages. Empty shows no alert", "value": "{gifter} gifted {amount} subs!" },
          "bits": { "type": "text", "label": "Bits", "group": "Messages. Empty shows no alert", "value": "{name} cheered {amount} bits!" },
          "raid": { "type": "text", "label": "Raid", "group": "Messages. Empty shows no alert", "value": "{name} is raiding with {count} viewers!" },
          "tip": { "type": "text", "label": "Tip", "group": "Messages. Empty shows no alert", "value": "{name} donated {amount}!" }
        }
        """;

    /// <summary>The settings a Streamlabs kind has besides the widget's own fields.</summary>
    public static string? BuiltIn(OverlayPageKind kind) => kind switch { OverlayPageKind.StreamlabsChat => StreamlabsChat, OverlayPageKind.StreamlabsAlerts => StreamlabsAlerts, _ => null };
}
