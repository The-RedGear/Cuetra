using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cuetra.Core.Recipes;
using Cuetra.Core.Variables;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Reads a Streamer.bot export and turns it into a Cuetra package you can preview and import.
/// Accepts the import string Streamer.bot copies (it starts with U0JBRR, which is "SBAE" in base64,
/// followed by gzipped JSON), the same JSON unpacked, or Streamer.bot's own actions.json.
///
/// Actions become recipes. Everything Cuetra can do the same way is converted. Anything it cannot
/// do yet is kept as a turned-off note step that says exactly what it was, so nothing vanishes
/// without a trace, and the preview lists every such note.
/// </summary>
public static class StreamerBotImport
{
    const string Magic = "SBAE";

    /// <summary>True when the text looks like something this importer reads.</summary>
    public static bool Looks(string? text)
    {
        var t = (text ?? "").TrimStart();
        if (t.StartsWith("U0JBRR", StringComparison.Ordinal)) return true;
        return t.StartsWith('{') && t.Contains("\"subActions\"", StringComparison.Ordinal);
    }

    /// <summary>The import string Streamer.bot copies, for tests and for sharing back.</summary>
    public static string Pack(string json)
    {
        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(Magic));
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(Encoding.UTF8.GetBytes(json));
        return Convert.ToBase64String(ms.ToArray());
    }

    public static string Unpack(string text)
    {
        var t = (text ?? "").Trim();
        if (t.StartsWith('{')) return t;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(t); }
        catch (FormatException) { throw new PackageException("The Streamer.bot import string is damaged. Copy it again, all of it."); }
        if (bytes.Length < 4 || Encoding.ASCII.GetString(bytes, 0, 4) != Magic)
            throw new PackageException("That is not a Streamer.bot import string.");
        try
        {
            using var gz = new GZipStream(new MemoryStream(bytes, 4, bytes.Length - 4), CompressionMode.Decompress);
            using var r = new StreamReader(gz, Encoding.UTF8);
            return r.ReadToEnd();
        }
        catch (InvalidDataException) { throw new PackageException("The Streamer.bot import string is damaged. Copy it again, all of it."); }
    }

    public static PackageContents Read(string text)
    {
        JsonObject root;
        try { root = JsonNode.Parse(Unpack(text)) as JsonObject ?? throw new PackageException("This Streamer.bot export is empty."); }
        catch (JsonException ex) { throw new PackageException($"This Streamer.bot export could not be read: {ex.Message}"); }
        return new Converter(root).Run();
    }

    // ------------------------------------------------------------------ names

    static readonly Lazy<(Dictionary<int, string> Steps, Dictionary<int, string> Triggers)> Names = new(LoadNames);

    /// <summary>Streamer.bot's own name for a sub-action, like "Core > Sounds > Play Sound".</summary>
    public static string SubActionName(int code) => Names.Value.Steps.TryGetValue(code, out var n) ? n : $"sub-action type {code}";

    public static string TriggerName(int code) => Names.Value.Triggers.TryGetValue(code, out var n) ? n : $"trigger type {code}";

    static (Dictionary<int, string>, Dictionary<int, string>) LoadNames()
    {
        var steps = new Dictionary<int, string>();
        var triggers = new Dictionary<int, string>();
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Cuetra.Core.Hosting.StreamerBotNames.tsv");
        if (s is null) return (steps, triggers);
        using var r = new StreamReader(s);
        while (r.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            var p = line.Split('\t');
            if (p.Length < 3 || !int.TryParse(p[1], out var code)) continue;
            var map = p[0] == "t" ? triggers : steps;
            map.TryAdd(code, p[2]);
        }
        return (steps, triggers);
    }

    // ------------------------------------------------------------------ conversion

    sealed class Converter(JsonObject root)
    {
        readonly JsonObject _data = root["data"] as JsonObject ?? root;
        readonly Dictionary<string, string> _recipeIds = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _notes = new(StringComparer.OrdinalIgnoreCase);
        List<string> _current = new();

        public PackageContents Run()
        {
            var actions = (_data["actions"] as JsonArray)?.OfType<JsonObject>().ToList()
                          ?? throw new PackageException("This Streamer.bot export has no actions in it.");
            var queues = (_data["queues"] as JsonArray)?.OfType<JsonObject>()
                .Where(q => Str(q, "id") is { Length: > 0 })
                .ToDictionary(q => Str(q, "id")!, q => q, StringComparer.OrdinalIgnoreCase) ?? new();
            var commands = (_data["commands"] as JsonArray)?.OfType<JsonObject>()
                .Where(c => Str(c, "id") is { Length: > 0 })
                .ToDictionary(c => Str(c, "id")!, c => c, StringComparer.OrdinalIgnoreCase) ?? new();

            // Ids first, so Run Action steps can point at recipes later in the list.
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                var id = RecipeStore.Slug(Str(a, "name") ?? "action");
                var unique = id;
                for (var n = 2; !taken.Add(unique); n++) unique = $"{id}-{n}";
                if (Str(a, "id") is { Length: > 0 } sbId) _recipeIds[sbId] = unique;
                a["__cuetraId"] = unique;
            }

            var recipes = new List<Recipe>();
            var usedQueues = new Dictionary<string, QueueDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                _current = new List<string>();
                var r = new Recipe
                {
                    Id = (string)a["__cuetraId"]!,
                    Name = (Str(a, "name") ?? "Action").Trim(),
                    Enabled = Bool(a, "enabled", true),
                    Group = Str(a, "group") is { Length: > 0 } g ? g.Trim() : null,
                    AlwaysRun = Bool(a, "alwaysRun"),
                    Random = Bool(a, "randomAction"),
                    Concurrent = Bool(a, "concurrent"),
                    ExcludeFromHistory = Bool(a, "excludeFromHistory"),
                    StreamerBotId = Str(a, "id") is { Length: > 0 } actionId ? actionId : null,
                };
                a.Remove("__cuetraId");

                if (Str(a, "queue") is { Length: > 0 } qid)
                {
                    if (queues.TryGetValue(qid, out var q) && Str(q, "name") is { Length: > 0 } qname)
                    {
                        r.Queue = qname.Trim();
                        usedQueues.TryAdd(r.Queue, new QueueDefinition { Name = r.Queue, Blocking = Bool(q, "blocking") });
                    }
                    else _current.Add("Its queue was not in the export, so it uses the default queue.");
                }

                var flaggedTriggers = new List<Step>();
                foreach (var t in Items(a, "triggers")) ConvertTrigger(t, r, commands, flaggedTriggers);

                var steps = ConvertSteps(Items(a, "subActions"));
                r.Steps = flaggedTriggers.Concat(steps).ToList();
                if (r.Steps.Count == 0) r.Steps.Add(new Step { Kind = "log", Args = { ["message"] = $"{r.Name} ran (it had no sub-actions in Streamer.bot)." } });

                if (_current.Count > 0) _notes["Recipe:" + r.Id] = string.Join(" ", _current.Distinct());
                recipes.Add(r);
            }

            var general = new List<string>();
            if ((_data["timers"] as JsonArray)?.Count is > 0 and var timers)
                general.Add($"{timers} Streamer.bot timer(s) were not imported. Make them on the Timers page and add a Timer trigger.");
            foreach (var key in new[] { "websocketServers", "websocketClients" })
                if ((_data[key] as JsonArray)?.Count is > 0) general.Add("WebSocket servers and clients were not imported.");
            if (general.Count > 0) _notes[""] = string.Join(" ", general.Distinct());

            var meta = root["meta"] as JsonObject;
            var name = meta is not null && Str(meta, "name") is { Length: > 0 } n2 ? n2 : "Streamer.bot import";
            return new PackageContents(name, DateTimeOffset.Now, recipes, usedQueues.Values.ToList(),
                Array.Empty<Timers.TimerDefinition>(), Array.Empty<Points.Currency>(), null, _notes);
        }

        void ConvertTrigger(JsonObject t, Recipe r, Dictionary<string, JsonObject> commands, List<Step> flagged)
        {
            var code = Int(t, "type");
            var enabled = Bool(t, "enabled", true);
            if (code == 401)
            {
                if (CommandTrigger(t, r, commands) is not { } command) return;   // it explained why
                command.Enabled = enabled && command.Enabled;
                r.Triggers.Add(command);
                return;
            }
            // Timed actions point at Streamer.bot timers, which are not imported.
            var info = code == 701 ? null : Catalog.ForStreamerBot(code);
            if (info is null)
            {
                var what = TriggerName(code);
                flagged.Add(Placeholder($"Streamer.bot trigger \"{what}\" is not supported yet, so this recipe will not fire from it."));
                _current.Add($"Trigger \"{what}\" is not supported yet.");
                return;
            }
            if (!info.Live) _current.Add($"Trigger {info.Path} came over, but Cuetra does not receive it live yet. It runs from Simulate.");
            // Streamer.bot does not document these fields, so any smallest or largest amount counts.
            if (Events.TipEvents.Is(info.Source, info.Type) && t.Any(p => (p.Key.StartsWith("min", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("max", StringComparison.OrdinalIgnoreCase))
                    && p.Value is JsonValue v && v.TryGetValue<decimal>(out var limit) && limit > 0))
                _current.Add($"Its {info.Title} trigger had a smallest or largest amount in Streamer.bot. In Cuetra it runs for every tip. Add an If step on %{info.AllVariables.First(v => v.EndsWith("Amount", StringComparison.Ordinal))}% to keep the limit.");
            var made = info.Create();
            made.Enabled = enabled;
            r.Triggers.Add(made);
        }

        Trigger? CommandTrigger(JsonObject t, Recipe r, Dictionary<string, JsonObject> commands)
        {
            if (Str(t, "commandId") is not { Length: > 0 } cid || !commands.TryGetValue(cid, out var c))
            {
                _current.Add("A command trigger points at a command that was not in the export. Export the command with the action.");
                return null;
            }
            var words = (Str(c, "command") ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(w => w.Length > 0).ToList();
            if (words.Count == 0) { _current.Add($"Command \"{Str(c, "name")}\" has no command text."); return null; }

            if (Int(c, "mode") != 0) _current.Add($"Command {words[0]} is a regex command in Streamer.bot. Cuetra matched it as plain text.");
            if (Int(c, "location") != 0) _current.Add($"Command {words[0]} could be anywhere in a message in Streamer.bot. Cuetra only matches the first word.");
            if (Bool(c, "caseSensitive")) _current.Add($"Command {words[0]} was case sensitive. Cuetra commands ignore case.");
            if ((c["permittedGroups"] as JsonArray)?.Count > 0 || (c["permittedUsers"] as JsonArray)?.Count > 0)
                _current.Add($"Command {words[0]} had permitted users or groups. Set Roles on the trigger if you need that.");
            if (!Bool(c, "enabled", true)) _current.Add($"Command {words[0]} was turned off in Streamer.bot, so its trigger is off.");

            var global = Int(c, "globalCooldown");
            var user = Int(c, "userCooldown");
            if (global > 0 || user > 0)
            {
                r.Cooldown ??= new Cooldown();
                r.Cooldown.GlobalSeconds = Math.Max(r.Cooldown.GlobalSeconds, global);
                r.Cooldown.UserSeconds = Math.Max(r.Cooldown.UserSeconds, user);
            }

            return new Trigger
            {
                Kind = TriggerKind.Command,
                Command = words[0],
                Aliases = words.Count > 1 ? words.Skip(1).ToList() : null,
                IgnoreBots = Bool(c, "ignoreBotAccount", true),
                Enabled = Bool(t, "enabled", true) && Bool(c, "enabled", true),
                StreamerBotId = cid,
            };
        }

        List<Step> ConvertSteps(IEnumerable<JsonObject> subActions) =>
            subActions.OrderBy(s => Int(s, "index", int.MaxValue)).Select(ConvertStep).ToList();

        Step ConvertStep(JsonObject s)
        {
            var step = ConvertStepCore(s);
            if (!Bool(s, "enabled", true)) step.Enabled = false;
            return step;
        }

        Step ConvertStepCore(JsonObject s)
        {
            var code = Int(s, "type");
            switch (code)
            {
                case 10: // Send Message to Channel
                    return Make("chat.send", ("text", Text(Str(s, "text"))));

                case 1002: // Delay
                {
                    var ms = Math.Max(0, Int(s, "value"));
                    if (Bool(s, "random") && Int(s, "maxValue") > ms)
                        _current.Add($"A random delay ({ms} to {Int(s, "maxValue")} ms) waits {ms} ms in Cuetra.");
                    if (ms > Cuetra.Core.Recipes.Steps.WaitStep.MaxMs)
                    {
                        _current.Add($"A {ms} ms delay was shortened to 24 hours, the longest Cuetra waits.");
                        ms = (int)Math.Min(int.MaxValue, Cuetra.Core.Recipes.Steps.WaitStep.MaxMs);
                    }
                    return Make("wait", ("amount", ms.ToString()), ("unit", "milliseconds"));
                }

                case 123: // Set Argument
                    return Make("set", ("name", Str(s, "variableName")?.Trim('%') ?? "value"), ("value", Text(Str(s, "value"))));

                case 120: // If/Else
                {
                    var (op, right) = IfOp(s);
                    if (op is null) return Placeholder(s);
                    var step = Make("if", ("left", Text(Str(s, "input"))), ("op", op), ("right", right));
                    var children = Items(s, "subActions").ToList();
                    step.Then = ConvertSteps(children.Where(c => Int(c, "type") == 99901).SelectMany(c => Items(c, "subActions")));
                    step.Else = ConvertSteps(children.Where(c => Int(c, "type") == 99902).SelectMany(c => Items(c, "subActions")));
                    return step;
                }

                case 121: // Global Get
                {
                    var name = VarName(Str(s, "variableName"));
                    var source = Int(s, "source");
                    if (source > 1) return Placeholder(s, "it reads another viewer's variable");
                    if (!Bool(s, "persisted", true)) _current.Add($"Global {name} was a temporary global. Cuetra reads the same name either way.");
                    if (Str(s, "defaultValue") is { Length: > 0 }) _current.Add($"The default value for global {name} was not kept. An unset global reads as empty.");
                    var dest = Str(s, "destinationVariable")?.Trim('%') is { Length: > 0 } d ? d : name;
                    return Make("set", ("name", dest), ("value", source == 0 ? $"%global.{name}%" : $"%viewer.{name}%"));
                }

                case 122: // Global Set
                {
                    var name = VarName(Str(s, "variableName"));
                    var dest = Int(s, "destination");
                    if (dest > 1) return Placeholder(s, "it changes another viewer's variable");
                    var scope = dest == 0 ? "global" : "viewer";
                    var value = Text(Str(s, "value"));
                    var remember = Bool(s, "persisted", true) ? "true" : "false";
                    var step = Int(s, "source") switch
                    {
                        0 => Make(scope + ".set", ("name", name), ("value", value)),
                        1 => Make(scope + ".add", ("name", name), ("amount", value)),
                        2 => Make(scope + ".add", ("name", name), ("amount", Negate(value))),
                        _ => Make(scope + ".set", ("name", name), ("value", "")),
                    };
                    if (Int(s, "source") == 3) _current.Add($"Removing {scope} {name} became setting it to empty.");
                    if (scope == "global") step.Args["remember"] = remember;
                    return step;
                }

                case 124: // Break
                    return Make("stop");

                case 4: // Run Action
                    if (Str(s, "actionId") is { Length: > 0 } aid && _recipeIds.TryGetValue(aid, out var rid))
                        return Make("run", ("recipe", rid));
                    return Placeholder(s, "the action it runs was not in the export");

                case 1020: // Log
                    return Make("log", ("message", Text(Str(s, "message"))));

                case 1009: // Comment
                {
                    var note = Make("log", ("message", "Comment: " + (Str(s, "value") ?? "")));
                    note.Enabled = false;
                    return note;
                }

                // The Twitch sub-actions without settings of their own. Their neighbors with settings
                // (550, 552, 573, 577) stay notes until an export shows what those settings are called.
                case 509: // Get Latest Subscriber
                    _current.Add("Get Latest Subscriber gives the last sub Cuetra saw itself, so it is empty until someone subscribes while Cuetra runs.");
                    return Make("twitch.latest-subscriber");
                case 551: // Get Twitch Sub Counter Count
                    _current.Add("The sub counter starts at 0 in Cuetra. Use Set sub counter once to bring your count over.");
                    return Make("twitch.sub-counter-get");
                case 575: // Get Pinned Chat Message
                    _current.Add("Get Pinned Chat Message sets %pinnedMessage%, %pinnedUser% and more in Cuetra. Check the names where this recipe uses them.");
                    return Make("twitch.pin-get");
                case 578: // Unpin Chat Message
                    return Make("twitch.unpin");

                case 99900: // Group
                {
                    var g = Make("group");
                    g.Steps = ConvertSteps(Items(s, "subActions"));
                    return g;
                }

                default:
                    return Placeholder(s);
            }
        }

        (string? Op, string Right) IfOp(JsonObject s)
        {
            var value = Text(Str(s, "value"));
            switch (Int(s, "operation"))
            {
                case 0: _current.Add("If/Else Equals ignores case in Cuetra."); return ("equals", value);
                case 7: return ("equals", value);
                case 1: _current.Add("If/Else Not Equals ignores case in Cuetra."); return ("notEquals", value);
                case 8: return ("notEquals", value);
                case 2: return ("contains", value);
                case 4: return ("lessThan", value);
                case 5: return ("greaterThan", value);
                case 6: _current.Add("If/Else Does Not Exist became Is Empty."); return ("isEmpty", "");
                case 9: return ("isEmpty", "");
                default: return (null, "");
            }
        }

        Step Placeholder(JsonObject s, string? why = null)
        {
            var code = Int(s, "type");
            var what = SubActionName(code);
            var fields = s.Where(kv => kv.Key is not ("id" or "type" or "parentId" or "enabled" or "index" or "weight" or "subActions" or "random"))
                .Where(kv => kv.Value is not null && kv.Value.ToJsonString() is not ("\"\"" or "null" or "[]" or "{}"))
                .Select(kv => $"{kv.Key}: {Short(kv.Value)}")
                .ToList();
            var message = $"Not imported from Streamer.bot: {what}" + (why is null ? "" : $" ({why})")
                          + (fields.Count > 0 ? ". " + string.Join(", ", fields) : ".");
            _current.Add(why is null ? $"\"{what}\" is not supported yet." : $"\"{what}\" was not imported because {why}.");
            var step = Placeholder(message);
            // Children are still worth keeping, for example the steps inside an unsupported loop.
            // The whole group stays off, so nothing inside runs without the part that was not imported.
            if (Items(s, "subActions").Any())
            {
                step.Kind = "group";
                step.Args.Clear();
                step.Steps = new() { Placeholder(message) };
                step.Steps.AddRange(ConvertSteps(Items(s, "subActions")));
            }
            return step;
        }

        static Step Placeholder(string message) => new() { Kind = "log", Enabled = false, Args = { ["message"] = message } };

        string VarName(string? raw)
        {
            var name = (raw ?? "").Trim().Trim('%', '~');
            if (VariableStore.IsValidName(name)) return name;
            var fixedName = new string(name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
            if (fixedName.Length == 0) fixedName = "value";
            _current.Add($"Variable \"{name}\" became \"{fixedName}\" (Cuetra names use letters, digits, _ and -).");
            return fixedName;
        }

        /// <summary>Streamer.bot writes globals in text as ~name~. Cuetra writes %global.name%.</summary>
        static string Text(string? s) =>
            Regex.Replace(s ?? "", @"~([A-Za-z0-9_\-]+)~", m => $"%global.{m.Groups[1].Value}%");

        static string Negate(string value) => value.StartsWith('-') ? value[1..] : "-" + value;

        static string Short(JsonNode? v)
        {
            var t = v is JsonValue jv && jv.TryGetValue<string>(out var str) ? str : v?.ToJsonString() ?? "";
            t = t.Replace("\r", " ").Replace("\n", " ");
            return t.Length > 80 ? t[..77] + "..." : t;
        }

        static Step Make(string kind, params (string Key, string Value)[] args)
        {
            var s = new Step { Kind = kind };
            foreach (var (k, v) in args) s.Args[k] = v;
            return s;
        }

        static IEnumerable<JsonObject> Items(JsonObject o, string key) => (o[key] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>();

        static string? Str(JsonObject o, string key) => o[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : null;

        static bool Bool(JsonObject o, string key, bool fallback = false) =>
            o[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

        static int Int(JsonObject o, string key, int fallback = 0)
        {
            if (o[key] is not JsonValue v) return fallback;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d)) return (int)d;
            if (v.TryGetValue<long>(out var l)) return (int)l;
            return v.TryGetValue<string>(out var s) && int.TryParse(s, out var p) ? p : fallback;
        }
    }
}
