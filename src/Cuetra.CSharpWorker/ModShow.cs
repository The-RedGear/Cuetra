using System.Globalization;
using System.Text.Json.Nodes;
using Cuetra.Scripting;

namespace Cuetra.Mods;

/// <summary>
/// What a mod can ask Cuetra for, reached as Show in your mod. Chat, variables, points and viewers
/// work only when mod.json's "needs" lists them; your triggers and your saved data always work.
/// Each one waits for Cuetra's answer. A refusal throws ModFailed with the reason.
/// </summary>
public sealed class ModShow
{
    readonly Protocol _protocol;
    int _nextId;

    internal ModShow(Protocol protocol, string id, string name)
    {
        _protocol = protocol;
        Id = id;
        Name = name;
        Data = new ModData(this);
        Secrets = new ModSecrets(this);
    }

    /// <summary>The mod's id and name from mod.json.</summary>
    public string Id { get; }
    public string Name { get; }

    /// <summary>The time now, from Cuetra's clock. Use it instead of DateTimeOffset.UtcNow so tests can move time.</summary>
    public DateTimeOffset Now { get; internal set; } = DateTimeOffset.UtcNow;

    /// <summary>True while Cuetra is running a test of one of your steps: nothing you ask for changes anything for real.</summary>
    public bool Simulated { get; internal set; }

    /// <summary>Your saved data: files in UserData/ModData/your mod, written safely by Cuetra.</summary>
    public ModData Data { get; }

    /// <summary>Sign-ins and keys, kept encrypted for your Windows account in UserData/Secrets. Never in your saved data or in Activity.</summary>
    public ModSecrets Secrets { get; }

    /// <summary>Writes a line to Activity, like Console.WriteLine.</summary>
    public void Log(object? text) => Write("info", text);
    public void Warn(object? text) => Write("warn", text);
    public void Error(object? text) => Write("error", text);

    void Write(string level, object? text) =>
        _protocol.Send(new JsonObject { ["op"] = "log", ["level"] = level, ["text"] = Convert.ToString(text, CultureInfo.InvariantCulture) ?? "" });

    /// <summary>Sends a chat message as your bot (needs "chat"). False when it could not be sent; Activity says why.</summary>
    public bool Say(string text) => Call("chat.say", new JsonObject { ["text"] = text }) is JsonValue v && v.TryGetValue<bool>(out var ok) && ok;

    /// <summary>A global variable's value, or null (needs "variables").</summary>
    public string? GetGlobal(string name) => (string?)Call("global.get", new JsonObject { ["name"] = name });

    /// <summary>Sets a global variable; null removes it (needs "variables").</summary>
    public void SetGlobal(string name, object? value, bool remember = true) =>
        Call("global.set", new JsonObject { ["name"] = name, ["value"] = value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture), ["remember"] = remember });

    /// <summary>A global variable as a whole number, or fallback.</summary>
    public long GetGlobalNumber(string name, long fallback = 0) =>
        long.TryParse(GetGlobal(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    /// <summary>A viewer's own variable, or null (needs "variables").</summary>
    public string? GetViewerVar(Viewer viewer, string name) => (string?)Call("viewer.get", Who(viewer, new JsonObject { ["name"] = name }));

    public void SetViewerVar(Viewer viewer, string name, object? value) =>
        Call("viewer.set", Who(viewer, new JsonObject { ["name"] = name, ["value"] = value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture) }));

    /// <summary>A viewer's balance. Currency empty means your first currency (needs "points").</summary>
    public long GetPoints(Viewer viewer, string? currency = null) =>
        Call("points.get", Who(viewer, new JsonObject { ["currency"] = currency ?? "" })) is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;

    /// <summary>Adds points (negative takes them, and fails when the viewer has too few). Gives back the new balance (needs "points").</summary>
    public long AddPoints(Viewer viewer, long amount, string? currency = null, string? reason = null) =>
        Call("points.add", Who(viewer, new JsonObject { ["currency"] = currency ?? "", ["amount"] = amount, ["reason"] = reason ?? "" })) is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;

    /// <summary>Everyone in chat right now, as far as Cuetra knows (needs "viewers").</summary>
    public IReadOnlyList<Viewer> PresentViewers() =>
        (Call("viewers.present", new JsonObject()) as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(ToViewer).OfType<Viewer>().ToList();

    /// <summary>A viewer by their name, if Cuetra has seen them (needs "viewers").</summary>
    public Viewer? FindViewer(string login, string platform = "twitch") =>
        Call("viewers.find", new JsonObject { ["login"] = login, ["platform"] = platform }) is JsonObject o ? ToViewer(o) : null;

    /// <summary>
    /// Fires one of your triggers from mod.json, so recipes can react. Data becomes the recipe's
    /// variables: an object like new { voucherItem = "Hydrate" } or a dictionary.
    /// </summary>
    public void Trigger(string id, object? data = null, Viewer? viewer = null)
    {
        var args = new JsonObject { ["id"] = id, ["data"] = ToObject(data) };
        if (viewer is not null) Who(viewer, args);
        Call("trigger", args);
    }

    /// <summary>
    /// Runs one PNG Tuber step, like Show.PngTuber("pngtuber.expression", new { expression = "Happy" }).
    /// Settings are the step's own, plus avatar for one that is not on show. Needs "pngtuber".
    /// Throws ModFailed with the step's message when it did not work.
    /// </summary>
    public void PngTuber(string step, object? settings = null) =>
        Call("pngtuber.step", new JsonObject { ["step"] = step, ["settings"] = ToObject(settings) });

    /// <summary>The PNG Tuber now: pngAvatar, pngAvatars, pngExpression, pngTalking and every other PNG Tuber variable. Needs "pngtuber".</summary>
    public IReadOnlyDictionary<string, string> PngTuberNow() =>
        (Call("pngtuber.get", new JsonObject()) as JsonObject ?? new JsonObject())
            .Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => (string?)kv.Value ?? "");

    /// <summary>Your chat commands, like !spin, with the recipe each one runs and its tags (needs "library").</summary>
    public IReadOnlyList<LibraryCommand> Commands() =>
        List("library.commands").Select(o => new LibraryCommand((string?)o["command"] ?? "", (string?)o["recipe"] ?? "", Tags(o), Bool(o, "enabled"))).ToList();

    /// <summary>Your rewards, with their tags and cost. Currency is a currency's name, or Channel Points (needs "library").</summary>
    public IReadOnlyList<LibraryReward> Rewards() =>
        List("library.rewards").Select(o => new LibraryReward((string?)o["name"] ?? "", Tags(o),
            o["cost"] is JsonValue c && c.TryGetValue<long>(out var cost) ? cost : null, (string?)o["currency"], Bool(o, "enabled"))).ToList();

    /// <summary>Your recipes that something starts, with what starts them, like "command !spin" (needs "library").</summary>
    public IReadOnlyList<LibraryRecipe> Recipes() =>
        List("library.recipes").Select(o => new LibraryRecipe((string?)o["name"] ?? "", (string?)o["trigger"] ?? "", Bool(o, "enabled"))).ToList();

    /// <summary>Every tag your rewards and commands can have (needs "library").</summary>
    public IReadOnlyList<string> Tags() =>
        (Call("library.tags", new JsonObject()) as JsonArray ?? new JsonArray()).Select(n => (string?)n).OfType<string>().ToList();

    IEnumerable<JsonObject> List(string fn) => (Call(fn, new JsonObject()) as JsonArray ?? new JsonArray()).OfType<JsonObject>();
    static IReadOnlyList<string> Tags(JsonObject o) => (o["tags"] as JsonArray ?? new JsonArray()).Select(n => (string?)n).OfType<string>().ToList();
    static bool Bool(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    static JsonObject Who(Viewer viewer, JsonObject args)
    {
        args["platform"] = viewer.Platform;
        args["userId"] = viewer.UserId;
        args["login"] = viewer.Login;
        return args;
    }

    static Viewer? ToViewer(JsonObject o) =>
        (string?)o["platform"] is { Length: > 0 } p && (string?)o["userId"] is { Length: > 0 } id ? new Viewer(p, id, (string?)o["login"] ?? id) : null;

    static JsonObject ToObject(object? data)
    {
        var o = new JsonObject();
        if (data is null) return o;
        IEnumerable<(string, object?)> pairs = data switch
        {
            IDictionary<string, object?> d => d.Select(kv => (kv.Key, kv.Value)),
            IDictionary<string, string> d => d.Select(kv => (kv.Key, (object?)kv.Value)),
            _ => data.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0).Select(p => (p.Name, p.GetValue(data))),
        };
        foreach (var (k, v) in pairs) o[k] = Json.ToNode(v);
        return o;
    }

    /// <summary>One call to Cuetra: sends it and waits for the answer.</summary>
    internal JsonNode? Call(string fn, JsonObject args)
    {
        var id = ++_nextId;
        _protocol.Send(new JsonObject { ["op"] = "call", ["id"] = id, ["fn"] = fn, ["args"] = args });
        while (true)
        {
            var reply = _protocol.Receive() ?? throw new ModClosing();
            var op = (string?)reply["op"];
            if (op == "stop") throw new ModClosing();
            if (op != "reply" || reply["id"] is not JsonValue v || !v.TryGetValue<int>(out var got) || got != id) continue;
            if (reply["ok"]?.GetValue<bool>() != true) throw new ModFailed((string?)reply["error"] ?? $"Cuetra could not do {fn}.");
            return reply["value"];
        }
    }
}

/// <summary>Cuetra is closing the mod while it waited for an answer.</summary>
internal sealed class ModClosing : Exception;

/// <summary>
/// Your mod's secrets: sign-in tokens and keys. Cuetra keeps each one encrypted for the streamer's
/// Windows account, apart from every other mod's. In a test run nothing is saved or forgotten.
/// </summary>
public sealed class ModSecrets
{
    readonly ModShow _show;

    internal ModSecrets(ModShow show) => _show = show;

    /// <summary>The secret, or null when none is kept under that name.</summary>
    public string? Load(string name) => (string?)_show.Call("secret.load", new JsonObject { ["name"] = name });

    /// <summary>Keeps a secret under a name of letters, digits, - and _. Null forgets it.</summary>
    public void Save(string name, string? value)
    {
        if (value is null) Delete(name);
        else _show.Call("secret.save", new JsonObject { ["name"] = name, ["value"] = value });
    }

    /// <summary>Forgets the secret, like signing out.</summary>
    public void Delete(string name) => _show.Call("secret.delete", new JsonObject { ["name"] = name });
}

/// <summary>
/// Your mod's saved data: one JSON file per name in UserData/ModData/your mod. Cuetra writes it
/// safely, so a crash never leaves half a file. In a test run nothing is saved.
/// </summary>
public sealed class ModData
{
    readonly ModShow _show;
    static readonly Newtonsoft.Json.JsonSerializerSettings Settings = new() { Formatting = Newtonsoft.Json.Formatting.Indented };

    internal ModData(ModShow show) => _show = show;

    /// <summary>The saved text, or null when nothing is saved under that name yet.</summary>
    public string? LoadText(string name) => (string?)_show.Call("data.load", new JsonObject { ["name"] = name });

    public void SaveText(string name, string text) => _show.Call("data.save", new JsonObject { ["name"] = name, ["text"] = text });

    /// <summary>What was saved under the name, read with Newtonsoft.Json, or a new T when nothing is saved yet.</summary>
    public T Load<T>(string name) where T : new()
    {
        var text = LoadText(name);
        if (string.IsNullOrWhiteSpace(text)) return new T();
        try { return Newtonsoft.Json.JsonConvert.DeserializeObject<T>(text, Settings) ?? new T(); }
        catch (Newtonsoft.Json.JsonException ex) { throw new ModFailed($"the saved data \"{name}\" could not be read: {ex.Message}"); }
    }

    public void Save<T>(string name, T value) => SaveText(name, Newtonsoft.Json.JsonConvert.SerializeObject(value, Settings));

    /// <summary>The names you have saved data under.</summary>
    public IReadOnlyList<string> List() =>
        (_show.Call("data.list", new JsonObject()) as JsonArray ?? new JsonArray()).Select(n => (string?)n).OfType<string>().ToList();
}
