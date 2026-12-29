using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>Code steps: Run Python, Run C#, Run JavaScript and Run program. Anything that runs code shares these rules.</summary>
public static class CodeSteps
{
    public static bool IsCode(string? kind) => kind?.StartsWith("code.", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Code steps written in the code editor. Run program is a code step too, but has plain settings.</summary>
    public static bool UsesCodeEditor(string? kind) => IsCode(kind) && !string.Equals(kind, ProgramStep.KindName, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when any step, at any depth, runs code.</summary>
    public static bool Contain(IEnumerable<Step>? steps) =>
        steps?.Any(s => IsCode(s.Kind) || Contain(s.Then) || Contain(s.Else) || Contain(s.Steps)) == true;
}

/// <summary>How to start Python: the program and the arguments that go before Cuetra's own.</summary>
public sealed record PythonCommand(string File, IReadOnlyList<string> Prefix, string Version);

/// <summary>
/// Finds the streamer's own Python 3: CUETRA_PYTHON if set, then the py launcher, then python.exe
/// on PATH. Skips the Microsoft Store placeholder, which only opens the Store. A found Python is
/// remembered; a missing one is looked for again next time, so installing Python needs no restart.
/// </summary>
public static class PythonFinder
{
    public const string NotFound = PythonStep.NotFound;
    static PythonCommand? _found;

    public static PythonCommand? Find()
    {
        if (_found is { } known && (known.File == "py" || File.Exists(known.File))) return known;
        foreach (var (file, prefix) in Candidates())
            if (Probe(file, prefix) is { } version)
                return _found = new PythonCommand(file, prefix, version);
        return null;
    }

    static IEnumerable<(string File, string[] Prefix)> Candidates()
    {
        if (Environment.GetEnvironmentVariable("CUETRA_PYTHON") is { Length: > 0 } custom) yield return (custom, []);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (OperatingSystem.IsWindows() && File.Exists(Path.Combine(windows, "py.exe"))) yield return (Path.Combine(windows, "py.exe"), ["-3"]);
        var names = OperatingSystem.IsWindows() ? new[] { "python.exe" } : new[] { "python3", "python" };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue; // the Store placeholder
            foreach (var name in names)
            {
                var path = Path.Combine(dir.Trim('"'), name);
                if (File.Exists(path)) yield return (path, []);
            }
        }
    }

    /// <summary>Runs the candidate once and returns its version if it is Python 3.</summary>
    internal static string? Probe(string file, IReadOnlyList<string> prefix)
    {
        try
        {
            var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var p in prefix) info.ArgumentList.Add(p);
            info.ArgumentList.Add("-I");
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("import sys; print('%d.%d.%d' % sys.version_info[:3])");
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            // As long as for Node: a Python that is only slow to start on a busy PC is still installed.
            if (!process.WaitForExit(NodeFinder.ProbeWait)) { try { process.Kill(true); } catch { } return null; }
            var version = output.Result.Trim();
            return process.ExitCode == 0 && version.StartsWith("3.", StringComparison.Ordinal) ? version : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>A mistake found in code before it runs. Line is 1-based, or null when the language does not say.</summary>
public sealed record CodeProblem(int? Line, string Message)
{
    public string Text => Line is { } n ? $"Line {n}: {Message}" : Message;

    /// <summary>Reads "Python error on line 3: NameError: ..." or "C# error on line 2: ..." back into a line and a message.</summary>
    public static CodeProblem FromError(string error)
    {
        var m = System.Text.RegularExpressions.Regex.Match(error, @"^(?:Python|C#|JavaScript) error(?: on line (\d+))?: (.*)$", System.Text.RegularExpressions.RegexOptions.Singleline);
        return m.Success ? new CodeProblem(m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null, m.Groups[2].Value) : new CodeProblem(null, error);
    }
}

/// <summary>Checks Python code for mistakes without running it, so the editor can mark the line.</summary>
public static class PythonCheck
{
    const string Checker = "import sys\nsrc = sys.stdin.read()\ntry:\n    compile(src, '<recipe>', 'exec')\nexcept SyntaxError as e:\n    print(e.lineno or 0)\n    print('SyntaxError: ' + str(e.msg))\n";

    /// <summary>Null when the code is fine. Throws StepException when Python cannot be found.</summary>
    public static async Task<CodeProblem?> RunAsync(string code, Func<PythonCommand?>? find = null, CancellationToken ct = default)
    {
        var python = (find ?? PythonFinder.Find)() ?? throw new StepException(PythonStep.NotFound);
        var info = new ProcessStartInfo(python.File)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var p in python.Prefix) info.ArgumentList.Add(p);
        foreach (var a in new[] { "-I", "-X", "utf8", "-c", Checker }) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new StepException("Run Python: Python did not start.");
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
            var line = int.TryParse(lines[0], out var n) && n > 0 ? n : (int?)null;
            return new CodeProblem(line, lines[1]);
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } }
        }
    }
}

/// <summary>
/// Run Python: runs the step's code in the streamer's own Python, in a process of its own, so a
/// broken or stuck script fails only its own run. Talks script contract version 1 (see
/// cuetra_runner.py and docs/scripting.md). Code is never filled in with %variables%; it reads
/// them from args.
/// </summary>
internal sealed class PythonStep(Func<PythonCommand?>? find = null) : ScriptStep
{
    public const string KindName = "code.python";

    public static readonly StepInfo Info = new(KindName, "Code", "Run Python",
        "Runs Python code with the recipe's variables in args. print() writes to Activity.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "Shown in the step list, like \"Wheel spin\"."),
            new("code", "Python code", ArgKind.LongText, true,
                "args holds the variables: args[\"user\"], args[\"total\"] = 5. cuetra.say(\"hi\") sends chat, cuetra.step(\"twitch.marker\") runs any step, cuetra.stop() ends the recipe."),
            new("timeout", "Stop after (seconds)", ArgKind.Number, Default: "10", Help: "The code is stopped if it runs longer. Up to 600."),
        });

    public const string NotFound = "Run Python: Python 3 is not installed, or Cuetra cannot find it. Get it from python.org and tick \"Add python.exe to PATH\" while installing, then run the recipe again. To use a particular Python, set the CUETRA_PYTHON environment variable to its python.exe.";

    static readonly string Runner = ReadRunner();
    readonly Func<PythonCommand?> _find = find ?? PythonFinder.Find;

    public override string Kind => KindName;
    public override string Summary => Info.Description;
    protected override string StepTitle => "Run Python";
    protected override string Language => "Python";

    protected override ProcessStartInfo StartInfo()
    {
        var python = _find() ?? throw new StepException(NotFound);
        var info = NewStartInfo(python.File);
        foreach (var p in python.Prefix) info.ArgumentList.Add(p);
        foreach (var a in new[] { "-I", "-X", "utf8", "-u", "-c", Runner }) info.ArgumentList.Add(a);
        return info;
    }

    static string ReadRunner()
    {
        using var stream = typeof(PythonStep).Assembly.GetManifestResourceStream("Cuetra.Core.Recipes.Scripting.cuetra_runner.py")
            ?? throw new InvalidOperationException("Cuetra is missing its Python runner. Reinstall Cuetra.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
