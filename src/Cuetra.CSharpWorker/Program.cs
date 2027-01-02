using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Scripting;

namespace Cuetra.Scripting.Worker;

/// <summary>
/// Cuetra.CSharpWorker run     reads one job line, then speaks script contract version 1.
/// Cuetra.CSharpWorker check   reads code, writes {"line", "message"} for the first mistake, or {}.
///                             Each "--ref path" after check adds a DLL the code may use.
/// Cuetra.CSharpWorker format  reads code, writes it formatted.
/// Cuetra.CSharpWorker mod     runs one mod over mod contract version 1 (docs/mods.md) until Cuetra stops it.
/// </summary>
static class Program
{
    static async Task<int> Main(string[] argv)
    {
        var utf8 = new UTF8Encoding(false);
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };
        switch (argv.FirstOrDefault() ?? "run")
        {
            case "check":
                var refs = argv.Skip(1).Chunk(2).Where(p => p.Length == 2 && p[0] == "--ref").Select(p => p[1]).ToList();
                var problem = Compiler.Compile(await input.ReadToEndAsync(), refs).Problem;
                output.WriteLine(problem is null ? "{}" : new JsonObject { ["line"] = problem.Value.Line, ["message"] = problem.Value.Message }.ToJsonString());
                return 0;
            case "format":
                output.Write(Formatter.Format(await input.ReadToEndAsync()));
                return 0;
            case "run":
                return await RunAsync(input, output);
            case "mod":
                return ModRunner.Run(input, output);
            default:
                Console.Error.WriteLine("Use run, check, format or mod.");
                return 2;
        }
    }

    static async Task<int> RunAsync(StreamReader input, StreamWriter output)
    {
        var protocol = new Protocol(input, output);
        var job = protocol.Receive() ?? throw new InvalidOperationException("No job.");
        var args = new Args(job["vars"] as JsonObject);
        var cuetra = new CuetraApi(args, protocol, job["simulated"]?.GetValue<bool>() == true, (string?)job["recipe"] ?? "");

        // Streamer code writes to Console like any program; Cuetra's own messages keep the real output.
        var stdout = new LineWriter(protocol, "out");
        var stderr = new LineWriter(protocol, "err");
        Console.SetOut(stdout);
        Console.SetError(stderr);
        Console.SetIn(TextReader.Null);

        var code = (string?)job["code"] ?? "";
        var references = (job["references"] as JsonArray)?.Select(n => (string?)n).OfType<string>().Where(p => p.Length > 0).ToList() ?? new();
        LoadFrom(references);
        var (assembly, problem) = Load(code, (string?)job["cache"], references);
        if (assembly is null)
        {
            protocol.Send(new JsonObject { ["op"] = "error", ["line"] = problem?.Line, ["message"] = problem?.Message ?? "The code did not compile." });
            return 0;
        }

        // Compiled: Stop after counts from here, so a slow start on a busy PC is not the code's time.
        protocol.Send(new JsonObject { ["op"] = "start" });
        var stopped = false;
        // Execute C# Method names another method of class CPHInline; Save result as keeps the true
        // or false it gives back in a variable, and then false no longer stops the recipe.
        var method = ((string?)job["method"])?.Trim().TrimEnd(')').TrimEnd('(').Trim() is { Length: > 0 } m ? m : "Execute";
        var resultVar = ((string?)job["resultVar"])?.Trim().Trim('%') is { Length: > 0 } r ? r : null;
        try
        {
            if (assembly.GetTypes().FirstOrDefault(t => t.Name == Compiler.InlineClass && typeof(InlineScript).IsAssignableFrom(t)) is { } inline)
            {
                var ok = RunInline(inline, args, cuetra, protocol, job["simulated"]?.GetValue<bool>() == true, method);
                if (resultVar is not null) args[resultVar] = ok;
                else stopped = !ok;
            }
            else if (method != "Execute")
                throw new StepFailed($"{method}() can only be run from a class CPHInline script. This code is plain statements, so it has no methods to pick.");
            else
            {
                var run = assembly.GetType(Compiler.ClassName)!.GetMethod(Compiler.MethodName)!;
                await (Task)run.Invoke(null, new object[] { args, cuetra })!;
            }
        }
        catch (Exception ex)
        {
            var real = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            if (real is StopRecipe) stopped = true;
            else
            {
                stdout.Flush();
                stderr.Flush();
                protocol.Send(new JsonObject { ["op"] = "error", ["line"] = LineOf(real), ["message"] = Describe(real) });
                return 0;
            }
        }
        stdout.Flush();
        stderr.Flush();
        protocol.Send(new JsonObject { ["op"] = "done", ["vars"] = args.TakeChanges(), ["stop"] = stopped });
        return 0;
    }

    /// <summary>
    /// A Streamer.bot style script: CPH and args are filled in, then Init, Execute and Dispose run
    /// (each only if the script has it). Returns what Execute (or the method asked for) returned:
    /// false stops the recipe unless Save result as is set. A method that returns nothing counts as true.
    /// Each run is its own process, so Init runs before every run and static fields start fresh.
    /// </summary>
    static bool RunInline(Type type, Args vars, CuetraApi cuetra, Protocol protocol, bool simulated, string method = "Execute")
    {
        var script = (InlineScript)Activator.CreateInstance(type)!;
        foreach (var name in vars.Keys.ToList())
            if (vars[name] is { } value) script.args[name] = value is long l && l is >= int.MinValue and <= int.MaxValue ? (int)l : value;
        script.CPH = new CphMethods(script.args, vars, cuetra, protocol, simulated);

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo? Method(string name) => type.GetMethod(name, Any, Type.EmptyTypes);
        var execute = method == "Execute"
            ? Method("Execute") ?? throw new StepFailed("class CPHInline needs a public bool Execute() method. Cuetra runs it.")
            : Method(method) ?? throw new StepFailed($"class CPHInline has no method {method}() that takes nothing. Check the name, and that the method has no parameters.");
        Method("Init")?.Invoke(script, null);
        try
        {
            var result = execute.Invoke(script, null);
            return result is not bool ok || ok;
        }
        finally
        {
            Method("Dispose")?.Invoke(script, null);
        }
    }

    /// <summary>The step's own DLLs, and anything next to them, load when the code first needs them.</summary>
    static void LoadFrom(IReadOnlyList<string> references)
    {
        if (references.Count == 0) return;
        var folders = references.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, name.Name + ".dll");
                if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
            }
            return null;
        };
    }

    /// <summary>Compiled code is kept by its text (and its DLLs), so a recipe that runs often compiles once.</summary>
    static (Assembly? Assembly, (int? Line, string Message)? Problem) Load(string code, string? cacheDir, IReadOnlyList<string> references)
    {
        string? dll = null, pdb = null;
        if (cacheDir is { Length: > 0 })
        {
            var stamp = string.Join("\n", references.Select(r => r + "|" + (File.Exists(r) ? File.GetLastWriteTimeUtc(r).Ticks : 0)));
            var key = Compiler.Build + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Compiler.Version + "\n" + stamp + "\n" + code)))[..32];
            dll = Path.Combine(cacheDir, key + ".dll");
            pdb = Path.Combine(cacheDir, key + ".pdb");
            if (File.Exists(dll) && File.Exists(pdb))
            {
                try { return (Assembly.Load(File.ReadAllBytes(dll), File.ReadAllBytes(pdb)), null); }
                catch (Exception ex) when (ex is IOException or BadImageFormatException) { }
            }
        }
        var result = Compiler.Compile(code, references);
        if (result.Image is null) return (null, result.Problem);
        if (dll is not null && pdb is not null) Save(dll, pdb, result.Image, result.Symbols!);
        return (Assembly.Load(result.Image, result.Symbols), null);
    }

    /// <summary>Written to a temporary name, then moved, so a half-written file is never loaded.</summary>
    internal static void Save(string dll, string pdb, byte[] image, byte[] symbols)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
            foreach (var (path, bytes) in new[] { (pdb, symbols), (dll, image) })
            {
                var temp = path + "." + Environment.ProcessId + ".tmp";
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static int? LineOf(Exception ex) => new StackTrace(ex, true).GetFrames()
        .FirstOrDefault(f => f.GetFileName() == Compiler.FileName && f.GetFileLineNumber() > 0)?.GetFileLineNumber();

    static string Describe(Exception ex) => ex switch
    {
        StepFailed => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };
}
