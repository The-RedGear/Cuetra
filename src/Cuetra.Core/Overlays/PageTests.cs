using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Overlays;

/// <summary>
/// A page's own test buttons, from a cuetra-tests.json file beside it (or page-name.tests.json, for a
/// folder with more than one page). Each test sends an overlay event (cuetra.js), a WebSocket broadcast
/// (General.Custom, for Streamer.bot style pages), or runs one of your recipes simulated, or more than
/// one of those. Arguments are fields the streamer fills in before running it, and %name% anywhere in
/// the test is filled from them, then from global variables and the test user.
/// </summary>
public sealed class PageTestFile
{
    public const string FileName = "cuetra-tests.json";

    public List<PageTest> Tests { get; set; } = new();
}

public sealed class PageTest
{
    public string Name { get; set; } = "";

    /// <summary>Tests with the same group are listed together, like Attacks or Bounty.</summary>
    public string? Group { get; set; }

    /// <summary>What it does, shown under the picker.</summary>
    public string? Tip { get; set; }

    /// <summary>The overlay event to send, like Send to overlay does. The page listens with Cuetra.on(name, ...).</summary>
    public string? Event { get; set; }

    /// <summary>The data for Event: JSON, or key: value lines as text.</summary>
    public JsonNode? Data { get; set; }

    /// <summary>A WebSocket broadcast, which a Streamer.bot style page gets as General.Custom.</summary>
    public JsonNode? Broadcast { get; set; }

    /// <summary>A recipe to run, simulated, with the arguments as its variables.</summary>
    public string? Recipe { get; set; }

    public List<PageTestArg> Args { get; set; } = new();

    public string Label => string.IsNullOrWhiteSpace(Group) ? Name : $"{Group.Trim()}: {Name}";
}

public sealed class PageTestArg
{
    /// <summary>The variable name, used as %name% in the test.</summary>
    public string Name { get; set; } = "";

    /// <summary>The field's label. The name when it has none.</summary>
    public string? Title { get; set; }

    /// <summary>The value it starts with. It can use %variables%, like %user%.</summary>
    public string? Value { get; set; }

    /// <summary>Values to pick from. The field still takes anything typed.</summary>
    public List<string>? Choices { get; set; }

    public string? Tip { get; set; }
}

/// <summary>A test with every %name% filled in, ready to send.</summary>
public sealed record PageTestRun(
    string? Event,
    JsonNode? Data,
    string? Broadcast,
    string? Recipe,
    IReadOnlyDictionary<string, object?> Args,
    IReadOnlyList<string> Missing);

public static class PageTests
{
    static readonly JsonSerializerOptions Read = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The tests file for a page: page-name.tests.json beside it, else cuetra-tests.json in its folder. Null when there is none.</summary>
    public static string? FileFor(string pagePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(pagePath));
        if (dir is null) return null;
        var own = Path.Combine(dir, Path.GetFileNameWithoutExtension(pagePath) + ".tests.json");
        if (File.Exists(own)) return own;
        var shared = Path.Combine(dir, PageTestFile.FileName);
        return File.Exists(shared) ? shared : null;
    }

    /// <summary>
    /// The page's tests. A file that can not be read gives no tests and a problem that names the file;
    /// a test with a mistake is left out, with a problem that names it.
    /// </summary>
    public static IReadOnlyList<PageTest> Load(string pagePath, out IReadOnlyList<string> problems)
    {
        var list = new List<string>();
        problems = list;
        var file = FileFor(pagePath);
        if (file is null) return Array.Empty<PageTest>();
        var name = Path.GetFileName(file);
        PageTestFile? parsed;
        try { parsed = JsonSerializer.Deserialize<PageTestFile>(File.ReadAllText(file), Read); }
        catch (JsonException ex)
        {
            list.Add($"{name} could not be read, so this page has no test buttons: {ex.Message}");
            return Array.Empty<PageTest>();
        }
        catch (IOException ex)
        {
            list.Add($"{name} could not be opened: {ex.Message}");
            return Array.Empty<PageTest>();
        }
        var tests = new List<PageTest>();
        foreach (var (t, i) in (parsed?.Tests ?? new()).Select((t, i) => (t, i)))
        {
            if (t is null) continue;
            var called = string.IsNullOrWhiteSpace(t.Name) ? $"Test {i + 1}" : $"\"{t.Name.Trim()}\"";
            var wrong = Problem(t);
            if (wrong is not null) { list.Add($"{name}: {called} {wrong}, so it was left out."); continue; }
            t.Name = t.Name.Trim();
            t.Args = t.Args.Where(a => a is not null).ToList();
            var noName = t.Args.FirstOrDefault(a => string.IsNullOrWhiteSpace(a.Name));
            if (noName is not null) { list.Add($"{name}: {called} has an argument with no name, so it was left out. Give it a name, used as %name%."); continue; }
            tests.Add(t);
        }
        return tests;
    }

    static string? Problem(PageTest t)
    {
        if (string.IsNullOrWhiteSpace(t.Name)) return "has no name";
        if (t.Data is not null && string.IsNullOrWhiteSpace(t.Event)) return "has data but no event to send it as";
        if (string.IsNullOrWhiteSpace(t.Event) && t.Broadcast is null && string.IsNullOrWhiteSpace(t.Recipe))
            return "does nothing: give it an event (with data), a broadcast, or a recipe";
        return null;
    }

    /// <summary>
    /// Fills the test in. Values typed into the fields come first, then each argument's own value, and
    /// %name% not an argument comes from lookup (global variables, the test user). A text value that is
    /// only one argument, like "%count%", keeps that argument's type, so 3 arrives as the number 3, and
    /// is left out when that argument is empty.
    /// </summary>
    public static PageTestRun Fill(PageTest t, IReadOnlyDictionary<string, string>? typed, Func<string, (bool Found, object? Value)> lookup)
    {
        var missing = new List<string>();
        void Note(IReadOnlyList<string> m) { foreach (var x in m) if (!missing.Contains(x, StringComparer.OrdinalIgnoreCase)) missing.Add(x); }

        // Arguments first: their values can use variables too, like %user%.
        var args = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in t.Args)
        {
            var raw = typed is not null && typed.TryGetValue(a.Name, out var v) ? v : a.Value ?? "";
            var text = Template.Render(raw, lookup, out var m);
            Note(m);
            args[a.Name.Trim()] = text;
        }
        (bool, object?) All(string n) => args.TryGetValue(n, out var v) ? (true, v) : lookup(n);

        var data = t.Data is null ? null : FillNode(t.Data, All, Note);
        if (data is JsonValue jv && jv.TryGetValue<string>(out var lines))
            data = JsonSerializer.SerializeToNode(OverlaySendStep.Data(lines));
        var broadcast = t.Broadcast is null ? null
            : FillNode(t.Broadcast, All, Note) is { } b ? (b is JsonValue bv && bv.TryGetValue<string>(out var s) ? s : b.ToJsonString()) : null;

        var typedArgs = args.ToDictionary(kv => kv.Key, kv => (object?)OverlaySendStep.Value(kv.Value?.ToString() ?? ""), StringComparer.OrdinalIgnoreCase);
        return new PageTestRun(t.Event?.Trim() is { Length: > 0 } e ? e : null, data, broadcast,
            t.Recipe?.Trim() is { Length: > 0 } r ? r : null, typedArgs, missing);
    }

    static JsonNode? FillNode(JsonNode node, Func<string, (bool, object?)> lookup, Action<IReadOnlyList<string>> note)
    {
        switch (node)
        {
            case JsonObject o:
                var obj = new JsonObject();
                foreach (var (k, v) in o)
                {
                    if (v is not null && LeftEmpty(v, lookup)) continue;
                    obj[k] = v is null ? null : FillNode(v, lookup, note);
                }
                return obj;
            case JsonArray a:
                var arr = new JsonArray();
                foreach (var v in a)
                {
                    if (v is not null && LeftEmpty(v, lookup)) continue;
                    arr.Add(v is null ? null : FillNode(v, lookup, note));
                }
                return arr;
            case JsonValue v when v.TryGetValue<string>(out var s):
                var text = Template.Render(s, lookup, out var m);
                note(m);
                // Only one %name% and nothing else: keep its type, so numbers and true or false stay numbers and true or false.
                if (m.Count == 0 && IsOneName(s)) return JsonSerializer.SerializeToNode(OverlaySendStep.Value(text));
                return JsonValue.Create(text);
            default:
                return node.DeepClone();
        }
    }

    /// <summary>
    /// "%name%" on its own whose value is empty: the setting is left out, so the page uses its own default
    /// instead of getting an empty value.
    /// </summary>
    static bool LeftEmpty(JsonNode v, Func<string, (bool, object?)> lookup) =>
        v is JsonValue jv && jv.TryGetValue<string>(out var s) && IsOneName(s)
        && lookup(s[1..^1]) is (true, var value) && string.IsNullOrEmpty(value?.ToString());

    static bool IsOneName(string s) =>
        s.Length > 2 && s[0] == '%' && s[^1] == '%' && s.IndexOf('%', 1) == s.Length - 1;
}
