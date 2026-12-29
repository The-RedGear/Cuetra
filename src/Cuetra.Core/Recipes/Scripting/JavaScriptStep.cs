using System.Diagnostics;
using System.Text;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>How to start Node.js: the program and its version.</summary>
public sealed record NodeCommand(string File, string Version);

/// <summary>
/// Finds the streamer's own Node.js 18 or later: CUETRA_NODE if set, then node.exe on PATH, then the
/// usual install folder. A found Node is remembered; a missing one is looked for again next time.
/// </summary>
public static class NodeFinder
{
    public const int MinMajor = 18;
    /// <summary>
    /// How long node --version may take. Starting Node on a busy PC (a game loading, OBS, a virus scan) can
    /// take several seconds, and a Node that is only slow must not be reported as not installed.
    /// </summary>
    internal static readonly TimeSpan ProbeWait = TimeSpan.FromSeconds(15);
    static NodeCommand? _found;

    public static NodeCommand? Find()
    {
        if (_found is { } known && File.Exists(known.File)) return known;
        foreach (var file in Candidates())
            if (Probe(file) is { } version) return _found = new NodeCommand(file, version);
        return null;
    }

    static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable("CUETRA_NODE") is { Length: > 0 } custom) yield return custom;
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var path = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(path)) yield return path;
        }
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
    }

    internal static string? Probe(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("--version");
            info.Environment.Remove("NODE_OPTIONS");
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(ProbeWait)) { try { process.Kill(true); } catch { } return null; }
            var version = output.Result.Trim().TrimStart('v');
            return process.ExitCode == 0 && int.TryParse(version.Split('.')[0], out var major) && major >= MinMajor ? version : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Node with nothing from the environment that could change how it runs Cuetra's runner.</summary>
    internal static void Clean(ProcessStartInfo info)
    {
        info.Environment.Remove("NODE_OPTIONS");
        info.Environment.Remove("NODE_PATH");
    }
}

/// <summary>Checks JavaScript for mistakes without running it, so the editor can mark the line.</summary>
public static class JavaScriptCheck
{
    const string Checker = "const vm=require('vm');let s='';process.stdin.setEncoding('utf8');process.stdin.on('data',d=>s+=d);process.stdin.on('end',()=>{try{new vm.Script('(async (args, cuetra, StopRecipe, StepFailed) => {'+s+'\\n})',{filename:'<recipe>'});}catch(e){const m=/<recipe>:(\\d+)/.exec(String(e.stack||''));console.log(m?m[1]:'0');console.log('SyntaxError: '+e.message);}});";

    /// <summary>Null when the code is fine. Throws StepException when Node.js cannot be found.</summary>
    public static async Task<CodeProblem?> RunAsync(string code, Func<NodeCommand?>? find = null, CancellationToken ct = default)
    {
        var node = (find ?? NodeFinder.Find)() ?? throw new StepException(JavaScriptStep.NotFound);
        var info = new ProcessStartInfo(node.File)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        NodeFinder.Clean(info);
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add(Checker);
        using var process = Process.Start(info) ?? throw new StepException("Run JavaScript: Node.js did not start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await process.StandardInput.WriteAsync(code.AsMemory(), limit.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            var lines = output.Split('\n', StringSplitOptions.TrimEntries);
            if (lines.Length < 2 || lines[0].Length == 0) return null;
            return new CodeProblem(int.TryParse(lines[0], out var n) && n > 0 ? n : null, lines[1]);
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } }
        }
    }
}

/// <summary>
/// Run JavaScript: runs the step's code in the streamer's own Node.js, in a process of its own, on the
/// same script contract as Run Python (cuetra_runner.js, docs/scripting.md). Code is never filled in
/// with %variables%; it reads them from args.
/// </summary>
internal sealed class JavaScriptStep(Func<NodeCommand?>? find = null) : ScriptStep
{
    public const string KindName = "code.javascript";

    public static readonly StepInfo Info = new(KindName, "Code", "Run JavaScript",
        "Runs JavaScript in Node.js with the recipe's variables in args. console.log() writes to Activity, and await works.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "Shown in the step list, like \"Wheel spin\"."),
            new("code", "JavaScript code", ArgKind.LongText, true,
                "args holds the variables: args.user, args.total = 5. cuetra.say(\"hi\") sends chat, cuetra.step(\"twitch.marker\", { description: \"x\" }) runs any step, cuetra.stop() ends the recipe."),
            new("timeout", "Stop after (seconds)", ArgKind.Number, Default: "10", Help: "The code is stopped if it runs longer. Up to 600."),
        });

    public const string NotFound = "Run JavaScript: Node.js 18 or later is not installed, or Cuetra cannot find it. Get the LTS version from nodejs.org, then run the recipe again. To use a particular Node, set the CUETRA_NODE environment variable to its node.exe.";

    static readonly string Runner = ReadRunner();
    readonly Func<NodeCommand?> _find = find ?? NodeFinder.Find;

    public override string Kind => KindName;
    public override string Summary => Info.Description;
    protected override string StepTitle => "Run JavaScript";
    protected override string Language => "JavaScript";

    protected override ProcessStartInfo StartInfo()
    {
        var node = _find() ?? throw new StepException(NotFound);
        var info = NewStartInfo(node.File);
        NodeFinder.Clean(info);
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add(Runner);
        return info;
    }

    static string ReadRunner()
    {
        using var stream = typeof(JavaScriptStep).Assembly.GetManifestResourceStream("Cuetra.Core.Recipes.Scripting.cuetra_runner.js")
            ?? throw new InvalidOperationException("Cuetra is missing its JavaScript runner. Reinstall Cuetra.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
