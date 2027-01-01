using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Mods;

/// <summary>
/// What a mod may reach through Cuetra. The streamer sees this list before turning a mod on, and
/// Cuetra checks every call the mod makes against it. Its own saved data needs no permission.
/// </summary>
public static class ModNeeds
{
    public const string Chat = "chat";
    public const string Variables = "variables";
    public const string Points = "points";
    public const string Viewers = "viewers";
    public const string Events = "events";
    public const string PngTuber = "pngtuber";
    public const string Library = "library";

    public static readonly IReadOnlyList<string> All = new[] { Chat, Variables, Points, Viewers, Events, PngTuber, Library };

    /// <summary>How the Mods page says each one, for a streamer.</summary>
    public static string Describe(string need) => need switch
    {
        Chat => "Send chat messages",
        Variables => "Read and change your variables",
        Points => "Read and change viewers' points",
        Viewers => "See who is in chat",
        Events => "See everything that happens on stream (chat, subs, raids and more)",
        PngTuber => "Use your PNG Tuber: run every PNG Tuber step and hear its triggers",
        Library => "See your chat commands, rewards, recipes and tags (it cannot change them)",
        _ => need,
    };
}

/// <summary>One setting of a mod step, as mod.json writes it.</summary>
public sealed record ModStepSetting(string Name, string Label, string Type, bool Required, string? Help, string? Default, IReadOnlyList<string>? Choices);

/// <summary>A step a mod adds. Its kind in recipes is mod.&lt;mod id&gt;.&lt;step id&gt;.</summary>
public sealed record ModStepDef(string Id, string Title, string Description, IReadOnlyList<ModStepSetting> Settings);

/// <summary>A trigger a mod adds. Recipes listen for source mod.&lt;mod id&gt; and this id as the type.</summary>
/// <summary>A trigger a mod adds. Viewer: a viewer sets it off, so it also gives %user%, %isMod% and the rest, and Who can use it applies.</summary>
public sealed record ModTriggerDef(string Id, string Title, string Description, IReadOnlyList<string> Variables, bool Viewer = false);

/// <summary>A page a mod adds to the left bar: under Modded, or the place it asks for.</summary>
public sealed record ModPageDef(string Id, string Title, string? Description)
{
    /// <summary>The left-bar place the mod asks for, like "Overlays". Null keeps it under Modded. The streamer can move it.</summary>
    public string? Place { get; init; }

    /// <summary>More words the search bar finds the page by, like "music song".</summary>
    public string? Words { get; init; }
}

/// <summary>
/// A mod's logo from mod.json's "icon": the shapes of an SVG file in its folder, drawn in one color on
/// a colored tile, like the Twitch and OBS logos in the left bar. Colors are #RRGGBB.
/// </summary>
public sealed record ModIcon(Icons.CustomIcon Shapes, string Color, string Tile);

/// <summary>
/// mod.json: who made the mod, what it needs, and the steps, triggers and pages it adds. Read
/// without running any of the mod's code, so the Mods page can show all of it before the mod is on.
/// </summary>
public sealed record ModManifest(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    int Api,
    IReadOnlyList<string> Needs,
    IReadOnlyList<string> Events,
    IReadOnlyList<ModStepDef> Steps,
    IReadOnlyList<ModTriggerDef> Triggers,
    IReadOnlyList<ModPageDef> Pages)
{
    public const string FileName = "mod.json";

    /// <summary>The mod contract version this Cuetra speaks (docs/mods.md). A mod asking for a newer one is refused.</summary>
    public const int ApiVersion = 1;

    /// <summary>The event source of this mod's triggers.</summary>
    public string Source => ModHost.SourcePrefix + Id;

    public string StepKind(string step) => $"mod.{Id}.{step}";

    /// <summary>The oldest Cuetra it works with, from "cuetra", like 0.1.0-alpha.40. Null: any.</summary>
    public Updates.ReleaseVersion? MinCuetra { get; init; }

    /// <summary>Its logo, from "icon". Null: Cuetra's puzzle piece.</summary>
    public ModIcon? Icon { get; init; }

    /// <summary>"icon" as mod.json writes it, before Load reads the file.</summary>
    internal (string File, string Color, string Tile)? IconSpec { get; init; }

    static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    /// <summary>How often the mod wants OnTick, in seconds, from mod.json's "tick". Null: never.</summary>
    public int? TickSeconds { get; init; }

    public const int MaxTickSeconds = 3600;

    static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.Compiled);
    static readonly Regex PartPattern = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.Compiled);
    static readonly Regex SettingPattern = new("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.Compiled);
    static readonly string[] SettingTypes = { "text", "longtext", "number", "switch", "choice" };

    /// <summary>
    /// Reads mod.json from a mod folder. Throws ModProblem with a sentence a streamer can act on,
    /// naming the setting that is wrong.
    /// </summary>
    public static ModManifest Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) throw new ModProblem($"there is no {FileName} in the folder. Every mod needs one: see docs/mods.md.");
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new ModProblem($"{FileName} must be one JSON object, starting with {{.");
        }
        catch (JsonException ex) { throw new ModProblem($"{FileName} is not valid JSON: {ex.Message}"); }
        catch (IOException ex) { throw new ModProblem($"could not read {FileName}: {ex.Message}"); }
        var manifest = Parse(root, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
        if (manifest.IconSpec is not { } spec) return manifest;
        var full = Path.GetFullPath(Path.Combine(folder, spec.File));
        if (!full.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            throw new ModProblem($"\"icon\" names {spec.File}, which is not in the mod's folder. Put the .svg file next to {FileName}.");
        try { return manifest with { Icon = new ModIcon(Icons.IconLibrary.Parse(manifest.Id, File.ReadAllText(full)), spec.Color, spec.Tile) }; }
        catch (Icons.IconException ex) { throw new ModProblem($"its icon {spec.File} cannot be drawn: {ex.Message}"); }
        catch (IOException ex) { throw new ModProblem($"could not read its icon {spec.File}: {ex.Message}"); }
    }

    internal static ModManifest Parse(JsonObject root, string folderName)
    {
        string Text(JsonObject o, string key, string where, bool required = true)
        {
            var value = o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null;
            if (required && string.IsNullOrEmpty(value)) throw new ModProblem($"{where} needs \"{key}\".");
            return value ?? "";
        }
        IReadOnlyList<string> Strings(JsonObject o, string key) =>
            o[key] is JsonArray a ? a.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null).OfType<string>().Where(s => s.Length > 0).ToList() : Array.Empty<string>();
        IEnumerable<JsonObject> Objects(JsonObject o, string key) =>
            o[key] switch
            {
                null => Array.Empty<JsonObject>(),
                JsonArray a => a.Select((n, i) => n as JsonObject ?? throw new ModProblem($"\"{key}\" item {i + 1} must be an object.")),
                _ => throw new ModProblem($"\"{key}\" must be a list."),
            };

        var id = root["id"] is null ? folderName.ToLowerInvariant() : Text(root, "id", FileName);
        if (!IdPattern.IsMatch(id))
            throw new ModProblem($"the id \"{id}\" can only have small letters, digits and dashes, up to 40. Set \"id\" in {FileName}, like \"vouchers\".");
        var api = root["api"] is JsonValue av && av.TryGetValue<int>(out var n) ? n : ApiVersion;
        if (api > ApiVersion)
            throw new ModProblem($"it was made for mod contract {api}, and this Cuetra speaks {ApiVersion}. Update Cuetra to use it.");
        if (api < 1) throw new ModProblem($"\"api\" must be {ApiVersion}.");

        var needs = Strings(root, "needs").Select(s => s.ToLowerInvariant()).Distinct().ToList();
        if (needs.FirstOrDefault(x => !ModNeeds.All.Contains(x)) is { } unknown)
            throw new ModProblem($"\"needs\" lists \"{unknown}\", which Cuetra does not know. Use any of: {string.Join(", ", ModNeeds.All)}.");
        // Motions and filters a mod's script adds to the PNG Tuber browser source: not built yet, so say so instead of leaving them out quietly.
        if (root["pngtuber"] is not null)
            throw new ModProblem("it adds PNG Tuber motions or filters, and this Cuetra can not run those yet. Take \"pngtuber\" out of mod.json to use the rest of the mod.");
        var events = Strings(root, "events");
        if (events.Count > 0 && !needs.Contains(ModNeeds.Events))
            throw new ModProblem($"it listens for events, so \"needs\" must include \"{ModNeeds.Events}\".");

        var steps = new List<ModStepDef>();
        foreach (var s in Objects(root, "steps"))
        {
            var sid = Text(s, "id", "a step");
            if (!PartPattern.IsMatch(sid)) throw new ModProblem($"the step id \"{sid}\" can only have small letters, digits and dashes.");
            if (steps.Any(x => x.Id == sid)) throw new ModProblem($"two steps are called \"{sid}\".");
            var where = $"the step \"{sid}\"";
            var settings = new List<ModStepSetting>();
            foreach (var a in Objects(s, "settings"))
            {
                var name = Text(a, "name", $"a setting of {where}");
                if (!SettingPattern.IsMatch(name)) throw new ModProblem($"the setting \"{name}\" of {where} can only have letters, digits and _, starting with a letter.");
                if (settings.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) throw new ModProblem($"{where} has two settings called \"{name}\".");
                var type = (Text(a, "type", where, required: false) is { Length: > 0 } t ? t : "text").ToLowerInvariant();
                if (!SettingTypes.Contains(type)) throw new ModProblem($"the setting \"{name}\" of {where} has type \"{type}\". Use one of: {string.Join(", ", SettingTypes)}.");
                var choices = Strings(a, "choices");
                if (type == "choice" && choices.Count == 0) throw new ModProblem($"the setting \"{name}\" of {where} is a choice, so it needs \"choices\".");
                settings.Add(new ModStepSetting(name, Text(a, "label", where, required: false) is { Length: > 0 } l ? l : name, type,
                    a["required"] is JsonValue rv && rv.TryGetValue<bool>(out var r) && r,
                    Text(a, "help", where, required: false) is { Length: > 0 } h ? h : null,
                    a["default"] is JsonValue dv ? (dv.TryGetValue<string>(out var ds) ? ds : dv.ToJsonString()) : null,
                    choices.Count > 0 ? choices : null));
            }
            steps.Add(new ModStepDef(sid, Text(s, "title", where), Text(s, "description", where, required: false), settings));
        }

        var triggers = new List<ModTriggerDef>();
        foreach (var t in Objects(root, "triggers"))
        {
            var tid = Text(t, "id", "a trigger");
            if (!PartPattern.IsMatch(tid)) throw new ModProblem($"the trigger id \"{tid}\" can only have small letters, digits and dashes.");
            if (triggers.Any(x => x.Id == tid)) throw new ModProblem($"two triggers are called \"{tid}\".");
            triggers.Add(new ModTriggerDef(tid, Text(t, "title", $"the trigger \"{tid}\""), Text(t, "description", "", required: false), Strings(t, "variables"),
                t["viewer"] is JsonValue vv && vv.TryGetValue<bool>(out var viewer) && viewer));
        }

        var pages = new List<ModPageDef>();
        foreach (var p in Objects(root, "pages"))
        {
            var pid = Text(p, "id", "a page");
            if (!PartPattern.IsMatch(pid)) throw new ModProblem($"the page id \"{pid}\" can only have small letters, digits and dashes.");
            if (pages.Any(x => x.Id == pid)) throw new ModProblem($"two pages are called \"{pid}\".");
            pages.Add(new ModPageDef(pid, Text(p, "title", $"the page \"{pid}\""), Text(p, "description", "", required: false) is { Length: > 0 } d ? d : null)
            {
                Place = Text(p, "place", "", required: false) is { Length: > 0 } place ? place : null,
                Words = Text(p, "words", "", required: false) is { Length: > 0 } words ? words : null,
            });
        }

        Updates.ReleaseVersion? minCuetra = null;
        if (root["cuetra"] is not null)
        {
            var text = Text(root, "cuetra", "\"cuetra\"");
            if (!Updates.ReleaseVersion.TryParse(text, out var parsed))
                throw new ModProblem($"\"cuetra\" is \"{text}\". Write the oldest Cuetra the mod works with, like \"cuetra\": \"0.1.0-alpha.40\".");
            minCuetra = parsed;
        }

        (string, string, string)? icon = null;
        if (root["icon"] is { } iconNode)
        {
            var o = iconNode as JsonObject ?? throw new ModProblem("\"icon\" is an object, like \"icon\": { \"svg\": \"logo.svg\", \"color\": \"#FFFFFF\", \"tile\": \"#000000\" }.");
            var file = Text(o, "svg", "\"icon\"");
            if (!file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) throw new ModProblem("\"icon\" needs an .svg file in \"svg\".");
            string Color(string key, string fallback)
            {
                var value = Text(o, key, "\"icon\"", required: false);
                if (value.Length == 0) return fallback;
                if (!HexColor.IsMatch(value)) throw new ModProblem($"the icon's \"{key}\" is \"{value}\". Write a color like \"#1ED760\".");
                return value.ToUpperInvariant();
            }
            icon = (file, Color("color", "#FFFFFF"), Color("tile", "#302E31"));
        }

        int? tick = null;
        if (root["tick"] is { } tickNode)
        {
            if (tickNode is not JsonValue tv || !tv.TryGetValue<int>(out var seconds) || seconds < 1 || seconds > MaxTickSeconds)
                throw new ModProblem($"\"tick\" is how often the mod checks on things, in whole seconds from 1 to {MaxTickSeconds}, like \"tick\": 5.");
            tick = seconds;
        }

        return new ModManifest(id, Text(root, "name", FileName), Text(root, "version", FileName, required: false) is { Length: > 0 } ver ? ver : "1.0.0",
            Text(root, "author", FileName, required: false), Text(root, "description", FileName, required: false), api, needs, events, steps, triggers, pages)
        {
            TickSeconds = tick,
            IconSpec = icon,
            MinCuetra = minCuetra,
        };
    }

    /// <summary>The steps as the step editor and the Add menu show them: Modded > mod name > step.</summary>
    public IReadOnlyList<StepInfo> StepInfos() => Steps.Select(s => new StepInfo(StepKind(s.Id), ModHost.Area, s.Title,
        (s.Description.Length > 0 ? s.Description + " " : "") + $"From the mod {Name}.",
        s.Settings.Select(a => new ArgSpec(a.Name, a.Label, a.Type switch
        {
            "longtext" => ArgKind.LongText,
            "number" => ArgKind.Number,
            "switch" => ArgKind.Bool,
            "choice" => ArgKind.Choice,
            _ => ArgKind.Text,
        }, a.Required, a.Help, a.Default, a.Choices)).ToList()) { Group = Name }).ToList();

    public IReadOnlyList<TriggerInfo> TriggerInfos() => Triggers.Select(t => new TriggerInfo($"{Source}:{t.Id}", ModHost.Area, t.Title,
        (t.Description.Length > 0 ? t.Description + " " : "") + $"From the mod {Name}.", TriggerKind.Event, t.Id, Source)
    {
        Group = Name, Via = "mod", Variables = t.Variables, Shared = t.Viewer ? new[] { "TwitchUser" } : Array.Empty<string>(),
    }).ToList();
}

/// <summary>Something wrong with a mod, said so a streamer can fix it. The mod's name goes in front.</summary>
public sealed class ModProblem(string message) : Exception(message);
