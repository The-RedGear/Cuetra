using System.Globalization;
using System.Text.Json;

namespace Cuetra.Core.Overlays;

/// <summary>What a console line is about. Sent and Received are messages between Cuetra and the page.</summary>
public enum OverlayLineKind { Log, Info, Warning, Error, Sent, Received, Note }

/// <summary>One line in the Overlays workspace console.</summary>
/// <param name="Where">The file and line it came from, like alert-cog.js:351, or null.</param>
/// <param name="Detail">More to show when the line is opened: a stack, or the whole message.</param>
public sealed record OverlayConsoleLine(DateTimeOffset At, OverlayLineKind Kind, string Text, string? Where = null, string? Detail = null)
{
    public bool IsProblem => Kind is OverlayLineKind.Error or OverlayLineKind.Warning;
}

/// <summary>
/// Turns what the preview browser reports over its DevTools protocol (console calls, script errors,
/// failed loads) into console lines. The desktop app passes each message on as it arrives.
/// </summary>
public static class OverlayConsole
{
    /// <summary>The DevTools events to listen to. Runtime.enable and Log.enable turn them on.</summary>
    public static readonly string[] Events = { "Runtime.consoleAPICalled", "Runtime.exceptionThrown", "Log.entryAdded" };

    /// <summary>A line for one DevTools event, or null when it is not one to show.</summary>
    public static OverlayConsoleLine? FromDevTools(string method, string json, DateTimeOffset at)
    {
        JsonElement p;
        try { p = JsonDocument.Parse(json).RootElement; }
        catch (JsonException) { return new(at, OverlayLineKind.Warning, $"The preview sent a {method} message Cuetra could not read."); }
        return method switch
        {
            "Runtime.consoleAPICalled" => Console(p, at),
            "Runtime.exceptionThrown" => Exception(p, at),
            "Log.entryAdded" => Log(p, at),
            _ => null,
        };
    }

    static OverlayConsoleLine? Console(JsonElement p, DateTimeOffset at)
    {
        var type = Str(p, "type") ?? "log";
        if (type is "startGroupCollapsed" or "endGroup" or "clear" or "profile" or "profileEnd") return null;
        var kind = type switch
        {
            "error" or "assert" => OverlayLineKind.Error,
            "warning" => OverlayLineKind.Warning,
            "info" => OverlayLineKind.Info,
            _ => OverlayLineKind.Log,
        };
        var parts = new List<string>();
        if (p.TryGetProperty("args", out var args) && args.ValueKind == JsonValueKind.Array)
            foreach (var a in args.EnumerateArray()) parts.Add(Value(a));
        var text = string.Join(" ", parts);
        if (type == "assert") text = "Assertion failed" + (text.Length > 0 ? ": " + text : "");
        var (where, stack) = Frames(p);
        return new(at, kind, text.Length == 0 ? "(empty)" : text, where, kind == OverlayLineKind.Error ? stack : null);
    }

    static OverlayConsoleLine Exception(JsonElement p, DateTimeOffset at)
    {
        var d = p.TryGetProperty("exceptionDetails", out var x) ? x : p;
        var description = d.TryGetProperty("exception", out var ex) ? Str(ex, "description") : null;
        // The description is "TypeError: message\n    at ...": the first line says it best, the rest is the stack.
        var first = description?.Split('\n')[0].Trim();
        var text = first is { Length: > 0 } ? first : Str(d, "text") ?? "A script error";
        string? where = null;
        if (Str(d, "url") is { Length: > 0 } url)
            where = $"{FileOf(url)}:{Int(d, "lineNumber") + 1}";
        var (stackWhere, stack) = Frames(d);
        where ??= stackWhere;
        var detail = description is not null && description.Contains('\n') ? description : stack;
        return new(at, OverlayLineKind.Error, text, where, detail);
    }

    static OverlayConsoleLine? Log(JsonElement p, DateTimeOffset at)
    {
        if (!p.TryGetProperty("entry", out var e)) return null;
        var level = Str(e, "level") ?? "info";
        if (level == "verbose") return null;
        var kind = level switch { "error" => OverlayLineKind.Error, "warning" => OverlayLineKind.Warning, _ => OverlayLineKind.Info };
        var text = Str(e, "text") ?? "";
        var url = Str(e, "url");
        // A file that would not load: say which one, as the browser's own text often does not.
        if (Str(e, "source") == "network" && url is { Length: > 0 } && !text.Contains(FileOf(url), StringComparison.OrdinalIgnoreCase))
            text = $"{text} ({FileOf(url)})";
        string? where = url is { Length: > 0 } && e.TryGetProperty("lineNumber", out _) ? $"{FileOf(url)}:{Int(e, "lineNumber") + 1}" : null;
        return new(at, kind, text.Length == 0 ? "(empty)" : text, where, url);
    }

    /// <summary>The first stack frame as file:line, and the whole stack as text.</summary>
    static (string? Where, string? Stack) Frames(JsonElement p)
    {
        if (!p.TryGetProperty("stackTrace", out var st) || !st.TryGetProperty("callFrames", out var frames) || frames.ValueKind != JsonValueKind.Array) return (null, null);
        var lines = new List<string>();
        string? first = null;
        foreach (var f in frames.EnumerateArray())
        {
            var url = Str(f, "url") ?? "";
            if (url.Length == 0) continue;
            var spot = $"{FileOf(url)}:{Int(f, "lineNumber") + 1}";
            first ??= spot;
            var fn = Str(f, "functionName");
            lines.Add($"at {(string.IsNullOrEmpty(fn) ? "(anonymous)" : fn)} ({spot})");
        }
        return (first, lines.Count == 0 ? null : string.Join("\n", lines));
    }

    /// <summary>How a console argument reads: text as is, numbers and objects as short JSON.</summary>
    static string Value(JsonElement a)
    {
        if (a.TryGetProperty("value", out var v))
            return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText();
        var type = Str(a, "type");
        if (type == "undefined") return "undefined";
        if (a.TryGetProperty("preview", out var pv) && pv.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
        {
            var array = Str(pv, "subtype") == "array";
            var items = props.EnumerateArray().Select(pr =>
            {
                var val = Str(pr, "value") ?? "";
                if (Str(pr, "type") == "string") val = "\"" + val + "\"";
                return array ? val : $"{Str(pr, "name")}: {val}";
            });
            var more = pv.TryGetProperty("overflow", out var o) && o.ValueKind == JsonValueKind.True ? ", ..." : "";
            return array ? $"[{string.Join(", ", items)}{more}]" : $"{{{string.Join(", ", items)}{more}}}";
        }
        return Str(a, "description") ?? Str(a, "unserializableValue") ?? type ?? "";
    }

    /// <summary>alert-cog.js from file:///R:/.../Alert%20Cog/alert-cog.js or http://127.0.0.1:18764/o/wheel.html?x=1.</summary>
    public static string FileOf(string url)
    {
        var u = url;
        var cut = u.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) u = u[..cut];
        var name = u.TrimEnd('/');
        name = name[(name.LastIndexOf('/') + 1)..];
        try { name = Uri.UnescapeDataString(name); } catch (UriFormatException) { }
        return name.Length == 0 ? url : name;
    }

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => v.GetRawText(),
        } : null;

    static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    /// <summary>A line as Copy puts it on the clipboard.</summary>
    public static string Format(OverlayConsoleLine l)
    {
        var kind = l.Kind switch
        {
            OverlayLineKind.Error => "ERROR", OverlayLineKind.Warning => "WARN", OverlayLineKind.Sent => "SENT", OverlayLineKind.Received => "PAGE",
            OverlayLineKind.Note => "NOTE", OverlayLineKind.Info => "INFO", _ => "LOG",
        };
        var line = $"{l.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {kind} {(l.Where is null ? "" : l.Where + " ")}{l.Text}";
        return l.Detail is { Length: > 0 } d && d != l.Text ? line + "\n" + d : line;
    }
}
