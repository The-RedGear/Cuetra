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
    }
}
