using System.Diagnostics;
using System.Text.Json.Nodes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>
/// Finds Cuetra.CSharpWorker, the program that compiles and runs Run C# code. It ships next to
/// Cuetra; CUETRA_CSHARP_WORKER points somewhere else (tests, development).
/// </summary>
public static class CSharpWorker
{
    public const string NotFound = "Run C#: Cuetra's C# runner (Cuetra.CSharpWorker) is missing from Cuetra's folder. Reinstall Cuetra.";

    /// <summary>Namespaces every Run C# script has without a using line. The C# runner's Compiler.Usings must match (a test checks).</summary>
    public static readonly IReadOnlyList<string> Namespaces = new[]
    {
        "System", "System.Collections.Generic", "System.Globalization", "System.IO", "System.Linq", "System.Net.Http",
        "System.Text", "System.Text.Json", "System.Text.RegularExpressions", "System.Threading", "System.Threading.Tasks", "Cuetra.Scripting",
    };

    /// <summary>The CPH methods a class CPHInline script can call. Must match the C# runner's CphMethods (a test checks).</summary>
    public static readonly IReadOnlyList<string> CphMethods = new[]
    {
        "SetArgument", "TryGetArg", "GetGlobalVar", "SetGlobalVar", "UnsetGlobalVar",
        "LogInfo", "LogWarn", "LogError", "LogDebug", "LogVerbose",
        "SendMessage", "RunAction", "RunActionById", "Wait", "PlaySound",
        "ObsSetSourceVisibility", "ObsSetFilterState",
        "WebsocketBroadcastJson", "WebsocketBroadcastString",
        "EnableAction", "DisableAction", "EnableActionById", "DisableActionById",
        "EnableReward", "DisableReward", "UpdateRewardTitle", "UpdateRewardCost", "UpdateRewardBackgroundColor",
        "ObsSendRaw", "ObsSetGdiText", "ObsSetColorSourceColor",
        "TwitchGetUserInfoByLogin", "TwitchGetUserInfoById", "TwitchGetExtendedUserInfoByLogin", "TwitchGetExtendedUserInfoById", "TwitchGetBroadcaster",
        "EnableCommand", "DisableCommand", "CommandGetCounter", "CommandResetCounter", "CommandResetAllUserCounters",
        "EnableTimer", "DisableTimer", "EnableTimerById", "DisableTimerById",
        "GetActions", "TwitchGetRewards", "UsersInGroup", "SetTwitchUserVarById",
        "TwitchAddVip", "TwitchRemoveVip", "SetChannelTitle",
        "TwitchPollCreate", "TwitchPollTerminate", "TwitchPollArchive",
        "TwitchPredictionCreate", "TwitchPredictionLock", "TwitchPredictionCancel", "TwitchPredictionResolve",
        "DiscordPostTextToWebhook",
        "TtsSpeak",
        "GetViewerStats", "GetTopViewers",
        "SetTwitchUserVar", "GetTwitchUserVar", "GetTwitchUserVarById", "UnsetTwitchUserVar", "UnsetTwitchUserVarById",
        "SendAction", "TwitchReplyToMessage", "TwitchAnnounce", "TwitchTimeoutUser", "TwitchBanUser", "TwitchUnbanUser", "Between",
        "ObsSetScene", "ObsGetCurrentScene", "ObsIsStreaming", "ObsIsRecording", "ObsStartRecording", "ObsStopRecording",
        "ObsStartStreaming", "ObsStopStreaming", "ObsShowSource", "ObsHideSource",
    };

    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable("CUETRA_CSHARP_WORKER") is { Length: > 0 } custom && File.Exists(custom)) return custom;
        var name = OperatingSystem.IsWindows() ? "Cuetra.CSharpWorker.exe" : "Cuetra.CSharpWorker";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Compiled code is kept here by its text, so a recipe that runs often compiles once.</summary>
    public static string CacheFolder => Path.Combine(Path.GetTempPath(), "Cuetra", "csharp-cache");

    /// <summary>The DLL paths a step lists under References, one per line.</summary>
    public static IReadOnlyList<string> ReferencesOf(string? text) =>
        (text ?? "").Split('\n').Select(l => l.Trim().Trim('"')).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)).ToList();

    /// <summary>Runs the worker in check or format mode: code in, one answer out.</summary>
    internal static async Task<string> AskAsync(string mode, string code, Func<string?>? find, CancellationToken ct, IReadOnlyList<string>? references = null)
    {
        var file = (find ?? Find)() ?? throw new StepException(NotFound);
        var info = new ProcessStartInfo(file)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        info.ArgumentList.Add(mode);
        foreach (var r in references ?? Array.Empty<string>()) { info.ArgumentList.Add("--ref"); info.ArgumentList.Add(r); }
        using var process = Process.Start(info) ?? throw new StepException("Run C#: the C# runner did not start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var stderr = process.StandardError.ReadToEndAsync(limit.Token);
            await process.StandardInput.WriteAsync(code.AsMemory(), limit.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new StepException($"Run C#: the C# runner stopped (exit code {process.ExitCode}): {(await stderr.ConfigureAwait(false)).Trim().Split('\n').LastOrDefault()}");
            return output;
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } }
        }
    }
}

/// <summary>Checks C# code for mistakes by compiling it, without running it.</summary>
public static class CSharpCheck
{
    public static async Task<CodeProblem?> RunAsync(string code, Func<string?>? find = null, CancellationToken ct = default, IReadOnlyList<string>? references = null)
    {
        var answer = JsonNode.Parse(await CSharpWorker.AskAsync("check", code, find, ct, references).ConfigureAwait(false)) as JsonObject;
        if (answer?["message"] is not { } message) return null;
        return new CodeProblem(answer["line"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null, (string?)message ?? "");
    }
}

/// <summary>
/// Run C#: compiles the step's code with Roslyn in Cuetra.CSharpWorker and runs it there, one
/// process per run, over the same script contract as Run Python. The code is either statements
/// with args and cuetra in reach, or a Streamer.bot style class CPHInline with CPH and args
/// (the CPH methods Cuetra has are listed in docs/scripting.md).
/// </summary>
internal sealed class CSharpStep(Func<string?>? find = null) : ScriptStep
{
    public const string KindName = "code.csharp";

    public static readonly StepInfo Info = new(KindName, "Code", "Run C#",
        "Runs C# code with the recipe's variables in args. Console.WriteLine writes to Activity.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "Shown in the step list, like \"Wheel spin\"."),
            new("code", "C# code", ArgKind.LongText, true,
                "args holds the variables: args.Get<int>(\"viewers\"), args[\"total\"] = 5. cuetra.Say(\"hi\") sends chat, cuetra.Step(\"twitch.marker\") runs any step, cuetra.Stop() ends the recipe."),
            new("timeout", "Stop after (seconds)", ArgKind.Number, Default: "10", Help: "The code is stopped if it runs longer. Up to 600. The first run of new code takes about 2 seconds to compile."),
            new("references", "References", ArgKind.LongText, Help: "Your own DLLs the code uses, one full path per line. Newtonsoft.Json is always there."),
            new("result", "Save result as", ArgKind.Text, Help: "For a class CPHInline: a variable name, like ok. What Execute gives back (true or false) goes in it, and false no longer stops the recipe. Empty: false stops the recipe, like Streamer.bot."),
        });

    readonly Func<string?> _find = find ?? CSharpWorker.Find;

    public override string Kind => KindName;
    public override string Summary => Info.Description;
    protected override string StepTitle => "Run C#";
    protected override string Language => "C#";

    protected override ProcessStartInfo StartInfo()
    {
        var info = NewStartInfo(_find() ?? throw new StepException(CSharpWorker.NotFound));
        info.ArgumentList.Add("run");
        return info;
    }

    protected override void AddToJob(JsonObject job, Step step)
    {
        job["cache"] = CSharpWorker.CacheFolder;
        job["references"] = new JsonArray(CSharpWorker.ReferencesOf(step.Arg("references")).Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
        if (step.Arg("method") is { Length: > 0 } method) job["method"] = method;
        if (step.Arg("result") is { Length: > 0 } result) job["resultVar"] = result;
    }
}

/// <summary>
/// Run C# method: runs one method of a class CPHInline script kept in a Run C# step (this
/// recipe's or another's), found by the step's Name, like Streamer.bot's Execute C# Method. The
/// code runs with this recipe's variables, the same way Run C# does.
/// </summary>
internal sealed class CSharpMethodStep(CSharpStep run) : IStepHandler
{
    public const string KindName = "code.csharp-method";

    public static readonly StepInfo Info = new(KindName, "Code", "Run C# method",
        "Runs one method of a class CPHInline script in a Run C# step, picked by that step's Name, so recipes can share code. The method takes nothing and gives back true or false (or nothing, which counts as true).", new ArgSpec[]
        {
            new("code", "Run C# step", ArgKind.Text, true, "The Name of a Run C# step, like Wheel spin."),
            new("recipe", "In recipe", ArgKind.Recipe, Help: "The recipe that has that step. Empty: this recipe first, then every other recipe."),
            new("method", "Method", ArgKind.Text, true, "Like Execute or SpinWheel, without the brackets.", Default: "Execute"),
            new("result", "Save result as", ArgKind.Text, Help: "A variable name. The method's true or false goes in it, and false no longer stops the recipe."),
        });

    public string Kind => KindName;
    public string Summary => Info.Description;

    public IEnumerable<string> Validate(Step step) => Info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name)))
        .Select(a => $"{Info.Title}: fill in {a.Label}.");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
        var name = ctx.RequireArg(step, "code").Trim();
        var where = ctx.OptionalArg(step, "recipe")?.Trim() is { Length: > 0 } w ? w : null;
        IEnumerable<Recipe> recipes;
        if (where is null) recipes = new[] { ctx.Recipe }.Concat(ctx.Runtime.Recipes.Where(r => r.Id != ctx.Recipe.Id).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase));
        else
        {
            var one = ctx.Runtime.Recipes.FirstOrDefault(r => r.Id == where)
                ?? ctx.Runtime.Recipes.FirstOrDefault(r => string.Equals(r.Name, where, StringComparison.OrdinalIgnoreCase))
                ?? throw new StepException($"{Info.Title}: there is no recipe {where}. Pick one in In recipe.");
            recipes = new[] { one };
        }
        var code = recipes.Select(r => Find(r.Steps, name)).FirstOrDefault(s => s is not null)
            ?? throw new StepException($"{Info.Title}: no Run C# step is called {name}{(where is null ? "" : " in that recipe")}. Give the Run C# step that Name in its settings.");
        var copy = new Step { Kind = CSharpStep.KindName, Args = new(code.Args, StringComparer.OrdinalIgnoreCase) };
        copy.Args["method"] = ctx.RequireArg(step, "method").Trim();
        if (ctx.OptionalArg(step, "result")?.Trim() is { Length: > 0 } result) copy.Args["result"] = result;
        else copy.Args.Remove("result");
        return run.ExecuteAsync(copy, ctx);
    }

    static Step? Find(IEnumerable<Step>? steps, string name)
    {
        if (steps is null) return null;
        foreach (var s in steps)
        {
            if (string.Equals(s.Kind, CSharpStep.KindName, StringComparison.OrdinalIgnoreCase) && string.Equals(s.Arg("name")?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                return s;
            if ((Find(s.Then, name) ?? Find(s.Else, name) ?? Find(s.Steps, name)) is { } inner) return inner;
        }
        return null;
    }
}
