using System.Diagnostics;
using System.Text;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>
/// code.program: starts any program or script on this PC (an exe, a .bat, PowerShell, Node) with
/// arguments. It is a code step, so imported recipes with it are turned off until the streamer reads
/// them. Waiting runs have a time limit and give back the output and exit code. Simulated runs start nothing.
/// </summary>
internal sealed class ProgramStep : IStepHandler
{
    public const string KindName = "code.program";
    const int MaxOutput = 10_000;

    public static readonly StepInfo Info = new(KindName, "Code", "Run program",
        "Starts a program or script on this PC, like a .bat file, PowerShell or an exe. When it waits, it gives back %programOutput%, %programError% and %programExitCode%. Simulated runs start nothing.", new ArgSpec[]
        {
            new("program", "Program", ArgKind.Text, true, "A full path, like C:\\Tools\\lights.exe, or a program on PATH, like powershell."),
            new("arguments", "Arguments", ArgKind.Text, Help: "Like -File C:\\Scripts\\scene.ps1 %user%. Viewer text goes in as it is, so never hand %rawInput% to a shell."),
            new("folder", "Start in", ArgKind.Text, Help: "The working folder. Empty: the program's own folder."),
            new("wait", "Wait for it to finish", ArgKind.Bool, Default: "true", Help: "On: the recipe waits, then reads its output. Off: it starts and the recipe carries on."),
            new("timeout", "Stop after (seconds)", ArgKind.Number, Default: "10", Help: "Only when waiting. The program is stopped if it runs longer. Up to 600.") { ShownWhen = "wait" },
            new("failOnError", "Stop the recipe if it fails", ArgKind.Bool, Default: "true", Help: "A program fails when its exit code is not 0.") { ShownWhen = "wait" },
            new("hidden", "Hide its window", ArgKind.Bool, Default: "true"),
        });

    public string Kind => KindName;
    public string Summary => "Run a program";

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg("program"))) yield return "Run program: pick the program to start.";
        if (step.Arg("timeout") is { Length: > 0 } t && !t.Contains('%') && (!int.TryParse(t, out var s) || s < 1 || s > ScriptStep.MaxTimeoutSeconds))
            yield return $"Run program: stop after must be a whole number of seconds from 1 to {ScriptStep.MaxTimeoutSeconds}.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Run program";
        if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
        var program = ctx.RequireArg(step, "program").Trim().Trim('"');
        var arguments = ctx.OptionalArg(step, "arguments") ?? "";
        var folder = ctx.OptionalArg(step, "folder")?.Trim().Trim('"') ?? "";
        var wait = KitSteps.Bool(ctx, step, "wait", true);
        var hidden = KitSteps.Bool(ctx, step, "hidden", true);
        var failOnError = KitSteps.Bool(ctx, step, "failOnError", true);
        var raw = ctx.OptionalArg(step, "timeout")?.Trim();
        var seconds = string.IsNullOrEmpty(raw) ? ScriptStep.DefaultTimeoutSeconds
            : int.TryParse(raw, out var s) && s is >= 1 and <= ScriptStep.MaxTimeoutSeconds ? s
            : throw new StepException($"{title}: stop after is \"{raw}\". Use a whole number of seconds from 1 to {ScriptStep.MaxTimeoutSeconds}.");
        if (folder.Length > 0 && !Directory.Exists(folder)) throw new StepException($"{title}: the folder {folder} does not exist.");
        if (folder.Length == 0 && Path.IsPathRooted(program)) folder = Path.GetDirectoryName(program) ?? "";

        var shown = arguments.Length == 0 ? program : $"{program} {arguments}";
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would run {shown} (simulated: nothing was started).");
            SetResult(ctx, "", "", 0);
            return StepOutcome.Continue;
        }

        var info = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = !wait && !hidden,
            CreateNoWindow = hidden,
            WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        if (wait)
        {
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
        }

        Process? process;
        try { process = Process.Start(info); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new StepException($"{title}: could not start {program} ({ex.Message}). Check the path, or use the full path to the program.");
        }
        if (!wait)
        {
            process?.Dispose();
            ToolSteps.Say(ctx, $"Started {shown}.");
            return StepOutcome.Continue;
        }
        if (process is null) throw new StepException($"{title}: {program} did not start.");

        using (process)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                if (ctx.CancellationToken.IsCancellationRequested) throw;
                throw new StepException($"{title}: {program} ran longer than {seconds} second{(seconds == 1 ? "" : "s")} and was stopped. Make it finish sooner, raise \"Stop after\", or turn off \"Wait for it to finish\".");
            }
            var outText = Clip((await output.ConfigureAwait(false)).TrimEnd());
            var errText = Clip((await error.ConfigureAwait(false)).TrimEnd());
            SetResult(ctx, outText, errText, process.ExitCode);
            if (process.ExitCode != 0 && failOnError)
            {
                var first = errText.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                throw new StepException($"{title}: {program} failed with exit code {process.ExitCode}{(first is null ? "." : $": {first}")}");
            }
            ToolSteps.Say(ctx, $"Ran {shown}, exit code {process.ExitCode}.");
            return StepOutcome.Continue;
        }
    }

    static void SetResult(RunContext ctx, string output, string error, int code)
    {
        ctx.Vars["programOutput"] = output;
        ctx.Vars["programError"] = error;
        ctx.Vars["programExitCode"] = code;
    }

    static string Clip(string text) => text.Length > MaxOutput ? text[..MaxOutput] : text;
}
