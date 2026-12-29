using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Ai;

/// <summary>
/// A tool call Cuetra refused or could not do. The message goes back to the AI app as is, and to
/// Activity. Details go to the AI app only: long lists that help it try again but not the streamer.
/// </summary>
public sealed class AiToolException(string message, string? details = null) : Exception(message)
{
    public string ForApp => details is null ? Message : $"{Message}\n{details}";
}

/// <summary>One thing an AI app can ask Cuetra to do, with the permission it needs.</summary>
public sealed record AiTool(string Name, string Title, string Description, AiPermission Needs, JsonObject InputSchema,
    Func<JsonObject, string, CancellationToken, Task<string>> Run)
{
    /// <summary>Tools that change nothing, so AI apps can call them without asking their user.</summary>
    public bool ReadOnly => Needs is AiPermission.Read or AiPermission.Simulate;
}

/// <summary>
/// What AI apps (Claude, ChatGPT, Cursor...) can do in Cuetra, through the same code the app's own
/// pages use. The transport (Cuetra.Mcp) only carries calls here. Every call leaves an Activity line
/// in the "ai" category, refused ones too, naming the app that made it.
/// </summary>
public sealed class AiTools
{
    readonly ShowHost _host;
    readonly Func<AiSettings> _settings;

    public AiTools(ShowHost host, Func<AiSettings> settings)
    {
        _host = host;
        _settings = settings;
        All = Build().ToList();
    }

    public IReadOnlyList<AiTool> All { get; }

    /// <summary>Runs a tool for the app named <paramref name="caller"/>. Throws AiToolException with a readable reason.</summary>
    public async Task<string> CallAsync(string name, JsonObject? args, string caller, CancellationToken ct = default)
    {
        var tool = All.FirstOrDefault(t => t.Name == name)
            ?? throw new AiToolException($"Cuetra has no tool called {name}. Ask for the tool list again.");
        if (!_settings().Allows(tool.Needs))
        {
            _host.Activity.Warn("ai", $"{caller} asked to {Verb(tool)}. Turned away: \"{AiSettings.Label(tool.Needs)}\" is off on Connections > AI apps.");
            _ = _host.PublishCuetraAsync(AiEvents.TurnedAway, new() { ["aiApp"] = caller, ["aiTool"] = tool.Name, ["aiAction"] = tool.Title, ["aiSwitch"] = AiSettings.Label(tool.Needs) });
            throw new AiToolException($"Not allowed. The streamer has \"{AiSettings.Label(tool.Needs)}\" turned off in Cuetra (Connections > AI apps). Ask them to turn it on if they want you to do this.");
        }
        try
        {
            var result = await tool.Run(args ?? new JsonObject(), caller, ct).ConfigureAwait(false);
            _ = _host.PublishCuetraAsync(AiEvents.ToolUsed, new() { ["aiApp"] = caller, ["aiTool"] = tool.Name, ["aiAction"] = tool.Title });
            return result;
        }
        catch (AiToolException ex)
        {
            _host.Activity.Warn("ai", $"{caller} tried to {Verb(tool)}: {ex.Message}");
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _host.Activity.Error("ai", $"{caller} tried to {Verb(tool)}, and it failed: {ex.Message}");
            throw new AiToolException(ex.Message);
        }
    }

    static string Verb(AiTool t) => char.ToLowerInvariant(t.Title[0]) + t.Title[1..];

    // ---------- the tools ----------

    IEnumerable<AiTool> Build()
    {
        yield return new("list_recipes", "List recipes",
            "Every recipe in Cuetra: id, name, group, whether it is on, its triggers and how many steps it has. Pass query to narrow it down.",
            AiPermission.Read, Schema(("query", "string", "Words to look for in names and groups. Optional.", false)), ListRecipes);
        yield return new("get_recipe", "Read a recipe",
            "One recipe as JSON, exactly as Cuetra saves it: triggers, steps with their args, code steps with their code. Edit this JSON and pass it to save_recipe.",
            AiPermission.Read, Schema(("id", "string", "The recipe id from list_recipes.", true)), GetRecipe);
        yield return new("find_steps", "Look up steps",
            "Step kinds you can use in a recipe, with what each one does and its args. Search like \"chat send\", \"obs scene\", \"python\".",
            AiPermission.Read, Schema(("query", "string", "What the step should do.", true)), FindSteps);
        yield return new("find_triggers", "Look up triggers",
            "Triggers a recipe can start from (chat commands, raids, subs, OBS events...), with the JSON to put in a recipe's triggers list.",
            AiPermission.Read, Schema(("query", "string", "What should start the recipe, like \"raid\" or \"follow\".", true)), FindTriggers);
        yield return new("read_activity", "Read Activity",
            "The newest Activity lines: what Cuetra did, problems, chat sends, recipe runs. Newest last.",
            AiPermission.Read, Schema(("count", "integer", "How many lines, up to 200. 50 if left out.", false), ("query", "string", "Only lines containing this text. Optional.", false)), ReadActivity);
        yield return new("list_variables", "List variables",
            "Global variables and their values.", AiPermission.Read, Schema(), ListVariables);
        yield return new("simulate_recipe", "Simulate a recipe",
            "Runs a recipe as a simulation, as if its first trigger fired. Overlays, sounds, speech and OBS, Meld and Streamlabs steps that stay on this PC really run. Chat, Twitch and going live do not. Returns whether it worked and what it did.",
            AiPermission.Simulate, Schema(("id", "string", "The recipe id.", true)), SimulateRecipe);
        yield return new("check_code", "Check code",
            "Checks C# or Python code for mistakes without running it, the same check the code editor does. C# may be plain statements (args and cuetra are ready) or a Streamer.bot style public class CPHInline with bool Execute().",
            AiPermission.Simulate, CodeSchema(withVars: false), CheckCode);
        yield return new("save_recipe", "Save a recipe",
            "Creates a recipe or replaces one with the same id. Pass the whole recipe JSON, in the shape get_recipe returns. New recipes start turned off. To write code, use a step of kind code.csharp or code.python with args name and code. Whether a recipe is on only changes with set_recipe_enabled.",
            AiPermission.Edit, new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["recipe"] = new JsonObject { ["type"] = "object", ["description"] = "The recipe: id (optional for a new one), name, group, triggers, steps." } },
                ["required"] = new JsonArray("recipe"),
            }, SaveRecipe);
        yield return new("set_recipe_enabled", "Turn a recipe on or off",
            "Turns a recipe on (its triggers fire during the show) or off.",
            AiPermission.Edit, Schema(("id", "string", "The recipe id.", true), ("enabled", "boolean", "True to turn it on.", true)), SetEnabled);
        yield return new("test_code", "Test code",
            "Runs C# or Python code once on this PC, the way the code editor's Test button does. Steps the code calls are simulated, the code itself really runs. Returns its log and any error with the line.",
            AiPermission.TestCode, CodeSchema(withVars: true), TestCode);
        yield return new("run_recipe", "Run a recipe for real",
            "Runs a recipe now, for real: chat messages are sent, OBS changes. Waits up to 30 seconds for it to finish.",
            AiPermission.Run, Schema(("id", "string", "The recipe id.", true)), RunRecipe);
        yield return new("send_chat", "Send a chat message",
            "Sends a message to the streamer's chat as them.",
            AiPermission.Chat, Schema(("message", "string", "The message. Sent as written.", true)), SendChat);
        yield return new("set_variable", "Set a variable",
            "Sets a global variable that recipes can read as %name%.",
            AiPermission.Variables, Schema(("name", "string", "Letters, digits and _ - . : only.", true), ("value", "string", "The new value.", true)), SetVariable);
    }

    Task<string> ListRecipes(JsonObject a, string caller, CancellationToken ct)
    {
        var query = Str(a, "query");
        var recipes = _host.Runtime.Recipes
            .Where(r => query is null || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || (r.Group ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) || r.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Group ?? "").ThenBy(r => r.Name)
            .Select(r => new JsonObject
            {
                ["id"] = r.Id, ["name"] = r.Name, ["group"] = r.Group, ["enabled"] = r.Enabled,
                ["triggers"] = new JsonArray(r.Triggers.Select(t => (JsonNode)JsonValue.Create(Describe(t))!).ToArray()),
                ["steps"] = Count(RecipeStates.TopSteps(r)),
            })
            .ToArray();
        _host.Activity.Info("ai", $"{caller} read the recipe list ({recipes.Length}).");
        return Task.FromResult(new JsonArray(recipes).ToJsonString(Json.Pretty));
    }

    Task<string> GetRecipe(JsonObject a, string caller, CancellationToken ct)
    {
        var recipe = Find(Need(a, "id"));
        _host.Activity.Info("ai", $"{caller} read the recipe \"{recipe.Name}\".");
        return Task.FromResult(JsonSerializer.Serialize(recipe, Json.Pretty));
    }

    Task<string> FindSteps(JsonObject a, string caller, CancellationToken ct)
    {
        var hits = Catalog.SearchSteps(Need(a, "query")).Take(15).Select(s => new JsonObject
        {
            ["kind"] = s.Kind, ["title"] = s.Title, ["where"] = s.Path, ["does"] = s.Description,
            ["args"] = new JsonArray(s.Args.Select(arg => (JsonNode)new JsonObject
            {
                ["name"] = arg.Name, ["label"] = arg.Label, ["type"] = arg.Kind.ToString(), ["required"] = arg.Required,
                ["help"] = arg.Help, ["default"] = arg.Default,
                ["choices"] = arg.Choices is null ? null : new JsonArray(arg.Choices.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            }).ToArray()),
            ["hasInsideSteps"] = s.Children != StepChildren.None,
        }).ToArray();
        return Task.FromResult(hits.Length == 0 ? "No steps match. Try fewer or different words." : new JsonArray(hits).ToJsonString(Json.Pretty));
    }

    Task<string> FindTriggers(JsonObject a, string caller, CancellationToken ct)
    {
        var hits = Catalog.SearchTriggers(Need(a, "query")).Take(15).Select(t => new JsonObject
        {
            ["title"] = t.Title, ["where"] = t.Group is null ? t.Category : $"{t.Category} > {t.Group}", ["does"] = t.Description,
            ["live"] = t.Live,
            ["json"] = JsonSerializer.SerializeToNode(t.Create(), Json.Pretty),
        }).ToArray();
        return Task.FromResult(hits.Length == 0 ? "No triggers match. Try fewer or different words." : new JsonArray(hits).ToJsonString(Json.Pretty));
    }

    Task<string> ReadActivity(JsonObject a, string caller, CancellationToken ct)
    {
        var count = Math.Clamp(Int(a, "count") ?? 50, 1, 200);
        var query = Str(a, "query");
        var lines = _host.Activity.Snapshot()
            .Where(e => query is null || e.Message.Contains(query, StringComparison.OrdinalIgnoreCase) || e.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
            .TakeLast(count)
            .Select(Line);
        var text = string.Join("\n", lines);
        return Task.FromResult(text.Length == 0 ? "Activity has nothing that matches." : text);
    }

    Task<string> ListVariables(JsonObject a, string caller, CancellationToken ct)
    {
        var globals = _host.Variables.Globals.OrderBy(g => g.Name)
            .Select(g => new JsonObject { ["name"] = g.Name, ["value"] = g.Value, ["remembered"] = g.Remembered }).ToArray();
        return Task.FromResult(globals.Length == 0 ? "There are no global variables yet." : new JsonArray(globals).ToJsonString(Json.Pretty));
    }

    async Task<string> SimulateRecipe(JsonObject a, string caller, CancellationToken ct)
    {
        var recipe = Find(Need(a, "id"));
        var trigger = recipe.Triggers.FirstOrDefault(t => t.Enabled) ?? recipe.Triggers.FirstOrDefault();
        var result = await (trigger is null
            ? _host.Runtime.SimulateAsync(recipe.Id, new SimScenario { Name = "Quick run" })
            : _host.Runtime.SimulateTriggerAsync(recipe.Id, trigger)).WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        _host.Activity.Info("ai", result.Success
            ? $"{caller} simulated \"{recipe.Name}\": {result.StepsRun} step(s), no problems."
            : $"{caller} simulated \"{recipe.Name}\": {result.Error}");
        return Report(result, recipe.Name, simulated: true);
    }

    async Task<string> CheckCode(JsonObject a, string caller, CancellationToken ct)
    {
        var (csharp, code) = Code(a);
        var problem = csharp
            ? await CSharpCheck.RunAsync(code, ct: ct, references: CSharpWorker.ReferencesOf(Str(a, "references") ?? "")).ConfigureAwait(false)
            : await PythonCheck.RunAsync(code, ct: ct).ConfigureAwait(false);
        var language = csharp ? "C#" : "Python";
        _host.Activity.Info("ai", problem is null ? $"{caller} checked {language} code: no problems." : $"{caller} checked {language} code: {problem.Text}");
        return problem is null ? "No problems found. Nothing was run." : problem.Text;
    }

    async Task<string> TestCode(JsonObject a, string caller, CancellationToken ct)
    {
        var (csharp, code) = Code(a);
        var step = new Step { Kind = csharp ? CSharpStep.KindName : PythonStep.KindName, Args = { ["code"] = code, ["timeout"] = "10" } };
        if (Str(a, "references") is { } refs) step.Args["references"] = refs;
        var problems = _host.Steps.Find(step.Kind)?.Validate(step).ToList() ?? new();
        if (problems.Count > 0) throw new AiToolException(problems[0]);
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["user"] = "tester", ["userName"] = "tester" };
        if (a["vars"] is JsonObject given)
            foreach (var (k, v) in given) vars[k] = v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v?.ToJsonString();
        var name = $"AI test ({caller})";
        var result = await _host.Runtime.TestAsync(name, new[] { step }, vars).WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        _host.Activity.Info("ai", result.Success
            ? $"{caller} tested {(csharp ? "C#" : "Python")} code: it ran in {result.Duration.TotalSeconds:0.0} s."
            : $"{caller} tested {(csharp ? "C#" : "Python")} code: {result.Error}");
        return Report(result, name, simulated: true);
    }

    Task<string> SaveRecipe(JsonObject a, string caller, CancellationToken ct)
    {
        if (a["recipe"] is not JsonObject json) throw new AiToolException("Pass the recipe as a JSON object under \"recipe\".");
        Recipe recipe;
        try { recipe = json.Deserialize<Recipe>(Json.Pretty) ?? throw new AiToolException("The recipe JSON is empty."); }
        catch (JsonException ex) { throw new AiToolException($"The recipe JSON does not fit Cuetra's recipe format: {ex.Message}"); }
        if (string.IsNullOrWhiteSpace(recipe.Name)) throw new AiToolException("The recipe needs a name.");

        var existing = string.IsNullOrWhiteSpace(recipe.Id) ? null : _host.Runtime.Find(recipe.Id);
        if (existing is null)
        {
            if (string.IsNullOrWhiteSpace(recipe.Id)) recipe.Id = RecipeStore.Slug(recipe.Name);
            var id = recipe.Id;
            for (var n = 2; _host.Runtime.Find(recipe.Id) is not null; n++) recipe.Id = $"{id}-{n}";
            recipe.Enabled = false;
        }
        else
        {
            recipe.SourceFile = existing.SourceFile;
            recipe.Enabled = existing.Enabled;
            if (!json.ContainsKey("group")) recipe.Group = existing.Group;
        }

        var issues = _host.Store.Validate(recipe);
        if (issues.Count > 0)
        {
            var unknown = Count(RecipeStates.TopSteps(recipe), s => string.IsNullOrWhiteSpace(s.Kind) || _host.Steps.Find(s.Kind) is null) > 0;
            throw new AiToolException("Cuetra did not save it:\n" + string.Join("\n", issues),
                unknown ? $"Known step kinds: {string.Join(", ", _host.Steps.All.Select(h => h.Kind))}. Call find_steps to see what each one does and its args." : null);
        }
        _host.Store.Save(recipe);
        _host.ReloadRecipes();
        var code = Count(RecipeStates.TopSteps(recipe), s => s.Kind is CSharpStep.KindName or PythonStep.KindName);
        var codeNote = code > 0 ? $" with {code} code step(s)" : "";
        _ = _host.PublishCuetraAsync(AiEvents.RecipeSaved, new() { ["aiApp"] = caller, ["aiRecipeId"] = recipe.Id, ["aiRecipeName"] = recipe.Name, ["isNew"] = existing is null });
        _host.Activity.Info("ai", existing is null
            ? $"{caller} created the recipe \"{recipe.Name}\"{codeNote}. It starts turned off."
            : $"{caller} changed the recipe \"{recipe.Name}\"{codeNote}.");
        return Task.FromResult(existing is null
            ? $"Saved as a new recipe, id \"{recipe.Id}\". It is turned off until the streamer (or set_recipe_enabled) turns it on."
            : $"Saved \"{recipe.Name}\" (id \"{recipe.Id}\"). It is still {(recipe.Enabled ? "on" : "off")}.");
    }

    Task<string> SetEnabled(JsonObject a, string caller, CancellationToken ct)
    {
        var recipe = Find(Need(a, "id"));
        var on = a["enabled"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : throw new AiToolException("Say enabled: true or false.");
        recipe.Enabled = on;
        _host.Store.Save(recipe);
        _host.ReloadRecipes();
        _host.Activity.Info("ai", $"{caller} turned {(on ? "on" : "off")} the recipe \"{recipe.Name}\".");
        return Task.FromResult($"\"{recipe.Name}\" is now {(on ? "on" : "off")}.");
    }

    async Task<string> RunRecipe(JsonObject a, string caller, CancellationToken ct)
    {
        var recipe = Find(Need(a, "id"));
        _host.Activity.Info("ai", $"{caller} ran the recipe \"{recipe.Name}\" for real.");
        var result = await _host.Runtime.RunAsync(recipe.Id).WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return Report(result, recipe.Name, simulated: false);
    }

    async Task<string> SendChat(JsonObject a, string caller, CancellationToken ct)
    {
        var message = Need(a, "message");
        var target = _host.Chat.DefaultTarget ?? throw new AiToolException("Cuetra is not in a chat yet. The streamer signs in to Twitch on Connections > Twitch.");
        var sent = await _host.Chat.SendAsync(target.Platform, target.Channel, message, ct: ct).ConfigureAwait(false);
        if (!sent.Ok) throw new AiToolException($"Not sent: {sent.Error}");
        _host.Activity.Info("ai", $"{caller} sent a chat message to {target.Channel}.");
        return "Sent.";
    }

    Task<string> SetVariable(JsonObject a, string caller, CancellationToken ct)
    {
        var name = Need(a, "name").Trim().Trim('%');
        var value = Str(a, "value") ?? "";
        if (!Variables.VariableStore.IsValidName(name)) throw new AiToolException($"\"{name}\" is not a variable name Cuetra accepts. Use letters, digits and _ - . : only.");
        _host.Variables.SetGlobal(name, value);
        _host.Activity.Info("ai", $"{caller} set %{name}% to \"{Short(value)}\".");
        return Task.FromResult($"%{name}% is now \"{value}\".");
    }

    // ---------- helpers ----------

    Recipe Find(string id) =>
        _host.Runtime.Find(id)
        ?? _host.Runtime.Recipes.FirstOrDefault(r => string.Equals(r.Name, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new AiToolException($"There is no recipe with id \"{id}\". Call list_recipes to see them.");

    string Report(RunResult result, string name, bool simulated)
    {
        var sb = new StringBuilder();
        sb.AppendLine(result.Success
            ? $"{(simulated ? "Simulated" : "Ran")} \"{name}\": {result.StepsRun} step(s) in {result.Duration.TotalSeconds:0.0} s{(result.Stopped ? ", stopped by a step" : "")}."
            : $"\"{name}\" failed: {result.Error}");
        var lines = _host.Activity.ForRun(result.RunId);
        if (lines.Count > 0)
        {
            sb.AppendLine("What it did:");
            foreach (var e in lines.TakeLast(60)) sb.AppendLine(Line(e));
        }
        return sb.ToString().TrimEnd();
    }

    static string Line(ActivityEntry e) =>
        $"{e.At.ToLocalTime():HH:mm:ss} {(e.Level == ActivityLevel.Info ? "" : e.Level.ToString().ToLowerInvariant() + " ")}{e.Category}{(e.Simulated ? " (simulated)" : "")}: {e.Message}";

    static string Describe(Trigger t) => t.Kind switch
    {
        TriggerKind.Command => $"command {t.Command}",
        TriggerKind.Timer => $"timer {t.Timer}",
        _ => $"event {t.Type}{(t.Source is { } s ? " from " + s : "")}",
    } + (t.Enabled ? "" : " (off)");

    static int Count(IEnumerable<Step> steps, Func<Step, bool>? match = null)
    {
        var n = 0;
        foreach (var s in steps)
        {
            if (match is null || match(s)) n++;
            foreach (var inner in new[] { s.Then, s.Else, s.Steps }) if (inner is not null) n += Count(inner, match);
        }
        return n;
    }

    static (bool CSharp, string Code) Code(JsonObject a)
    {
        var language = Need(a, "language").Trim().ToLowerInvariant();
        var csharp = language is "csharp" or "c#" or "cs";
        if (!csharp && language is not ("python" or "py")) throw new AiToolException("language must be csharp or python.");
        return (csharp, Need(a, "code"));
    }

    static string Need(JsonObject a, string key) =>
        Str(a, key) is { Length: > 0 } s ? s : throw new AiToolException($"{key} is missing.");

    static string? Str(JsonObject a, string key) =>
        a[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : null;

    static int? Int(JsonObject a, string key) =>
        a[key] is JsonValue v && (v.TryGetValue<int>(out var n) || (v.TryGetValue<string>(out var s) && int.TryParse(s, out n))) ? n : null;

    static string Short(string s) => s.Length <= 60 ? s : s[..57] + "...";

    static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject(props.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)new JsonObject { ["type"] = p.Type, ["description"] = p.Description }))),
        ["required"] = new JsonArray(props.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
    };

    static JsonObject CodeSchema(bool withVars)
    {
        var s = Schema(("language", "string", "csharp or python.", true), ("code", "string", "The code.", true),
            ("references", "string", "C# only: full paths of your own DLLs, one per line. Optional.", false));
        if (withVars) ((JsonObject)s["properties"]!)["vars"] = new JsonObject { ["type"] = "object", ["description"] = "Values for args, like {\"user\": \"ava\"}. user is \"tester\" if left out." };
        s["properties"]!["language"]!["enum"] = new JsonArray("csharp", "python");
        return s;
    }
}
