using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using Cuetra.Mods;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Cuetra.Scripting.Worker;

/// <summary>
/// Cuetra.CSharpWorker mod: runs one mod for as long as it is on, over mod contract version 1
/// (docs/mods.md). The first line holds the mod's .cs files. They are compiled as written, the
/// one class deriving from CuetraMod is made, Start runs, and then each line is a request (a step,
/// an event, a page or a button) answered with one result line. Calls the mod makes go out as call
/// lines and wait for Cuetra's reply.
/// </summary>
static class ModRunner
{
    /// <summary>Changes when how mods are compiled changes, so old compiled mods are not reused.</summary>
    const string Version = "mod1";

    static readonly string[] Usings =
    {
        "System", "System.Collections.Generic", "System.Globalization", "System.IO", "System.Linq",
        "System.Text", "System.Threading", "System.Threading.Tasks", "Cuetra.Mods",
    };

    public static int Run(StreamReader input, StreamWriter output)
    {
        var protocol = new Protocol(input, output);
        var job = protocol.Receive();
        if (job is null) return 0;
        Console.SetOut(new LineWriter(protocol, "out"));
        Console.SetError(new LineWriter(protocol, "err"));
        Console.SetIn(TextReader.Null);

        var files = (job["files"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(f => (Name: (string?)f["name"] ?? "mod.cs", Code: (string?)f["code"] ?? "")).ToList();
        var (assembly, problem) = Load(files, (string?)job["cache"]);
        if (assembly is null)
        {
            protocol.Send(new JsonObject { ["op"] = "error", ["file"] = problem!.Value.File, ["line"] = problem.Value.Line, ["message"] = problem.Value.Message, ["newer"] = problem.Value.Newer });
            return 0;
        }

        var types = assembly.GetTypes().Where(t => typeof(CuetraMod).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        if (types.Count != 1)
        {
            protocol.Send(new JsonObject
            {
                ["op"] = "error",
                ["message"] = types.Count == 0 ? "no class derives from CuetraMod. Write one, like: public class MyMod : CuetraMod { }"
                    : $"{types.Count} classes derive from CuetraMod ({string.Join(", ", types.Select(t => t.Name))}). A mod has exactly one.",
            });
            return 0;
        }

        var names = files.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var show = new ModShow(protocol, (string?)job["mod"] ?? "", (string?)job["name"] ?? "");
        CuetraMod mod;
        try
        {
            Clock(show, job);
            mod = (CuetraMod)Activator.CreateInstance(types[0])!;
            mod.Show = show;
            mod.Start();
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            if (real is ModClosing) return 0;
            var (file, line) = Where(real, names);
            protocol.Send(new JsonObject { ["op"] = "error", ["file"] = file, ["line"] = line, ["message"] = "Start failed: " + Describe(real) });
            return 0;
        }
        Console.Out.Flush();
        protocol.Send(new JsonObject { ["op"] = "ready" });

        while (protocol.Receive() is { } request)
        {
            var op = (string?)request["op"];
            if (op == "stop")
            {
                try { mod.Stop(); } catch (Exception) { }
                Console.Out.Flush();
                return 0;
            }
            if (op is "reply") continue;
            var reply = new JsonObject { ["op"] = "result", ["id"] = request["id"]?.DeepClone() };
            show.Simulated = false;
            try
            {
                Clock(show, request);
                switch (op)
                {
                    case "step":
                    {
                        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (request["settings"] is JsonObject s) foreach (var (k, v) in s) settings[k] = v is JsonValue jv ? jv.ToString() : "";
                        var vars = new Args(request["vars"] as JsonObject);
                        var simulated = request["simulated"] is JsonValue sv && sv.TryGetValue<bool>(out var sim) && sim;
                        show.Simulated = simulated;
                        var call = new StepCall((string?)request["step"] ?? "", settings, vars, simulated, (string?)request["recipe"] ?? "");
                        try { mod.RunStep(call); }
                        finally { reply["vars"] = vars.TakeChanges(); }
                        reply["stop"] = call.Stopped;
                        break;
                    }
                    case "event":
                    {
                        var ev = new ModEvent(request["event"] as JsonObject ?? new JsonObject());
                        show.Simulated = ev.Simulated;
                        mod.OnEvent(ev);
                        break;
                    }
                    case "tick":
                        mod.OnTick();
                        break;
                    case "page":
                    {
                        var page = mod.GetPage(new PageCall((string?)request["page"] ?? "", null, null, new Dictionary<string, string>()))
                            ?? throw new ModFailed("GetPage gave back nothing. Give back a new Page().");
                        reply["page"] = page.ToJson();
                        break;
                    }
                    case "action":
                    {
                        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (request["values"] is JsonObject v) foreach (var (k, val) in v) values[k] = val is JsonValue jv ? jv.ToString() : "";
                        reply["message"] = mod.OnButton(new PageCall((string?)request["page"] ?? "", (string?)request["action"], (string?)request["arg"], values));
                        break;
                    }
                    default:
                        throw new ModFailed($"Cuetra asked for \"{op}\", which this C# runner does not know. Update Cuetra.");
                }
                reply["ok"] = true;
            }
            catch (Exception ex)
            {
                var real = Unwrap(ex);
                if (real is ModClosing) return 0;
                reply["ok"] = false;
                reply["error"] = Describe(real);
                // A button's ModFailed is the mod speaking to the streamer: no file and line under it.
                if (!(real is ModFailed && op == "action"))
                {
                    var (file, line) = Where(real, names);
                    reply["file"] = file;
                    reply["line"] = line;
                }
            }
            Console.Out.Flush();
            Console.Error.Flush();
            protocol.Send(reply);
        }
        try { mod.Stop(); } catch (Exception) { }
        return 0;
    }

    static void Clock(ModShow show, JsonObject message)
    {
        if ((string?)message["now"] is { } now && DateTimeOffset.TryParse(now, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)) show.Now = at;
        else show.Now = DateTimeOffset.UtcNow;
    }

    static Exception Unwrap(Exception ex) => ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;

    static string Describe(Exception ex) => ex switch
    {
        ModFailed => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };

    static (string? File, int? Line) Where(Exception ex, HashSet<string> files)
    {
        var frame = new StackTrace(ex, true).GetFrames().FirstOrDefault(f => f.GetFileName() is { } n && files.Contains(n) && f.GetFileLineNumber() > 0);
        return frame is null ? (null, null) : (frame.GetFileName(), frame.GetFileLineNumber());
    }

    /// <summary>A compiled mod is kept by its files' text, so a mod that has not changed starts without compiling.</summary>
    /// <summary>
    /// True when a compile error is the mod using a part of the mod API this runner does not have: a
    /// member missing on one of its types (Show.Secrets on an older Cuetra), or overriding a CuetraMod
    /// method it does not know (OnTick). The streamer is then told to update Cuetra, not shown compiler words.
    /// </summary>
    static bool NeedsNewerCuetra(Diagnostic d, Compilation compilation)
    {
        if (d.Id is "CS1061" or "CS0117")
        {
            var type = Regex.Match(d.GetMessage(CultureInfo.InvariantCulture), "^'([^']+)'").Groups[1].Value;
            return ApiTypes.Contains(type);
        }
        if (d.Id == "CS0115" && d.Location.SourceTree is { } tree)
        {
            var node = tree.GetRoot().FindNode(d.Location.SourceSpan);
            var owner = node.AncestorsAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().FirstOrDefault();
            var symbol = owner is null ? null : compilation.GetSemanticModel(tree).GetDeclaredSymbol(owner) as INamedTypeSymbol;
            for (var t = symbol?.BaseType; t is not null; t = t.BaseType)
                if (t.Name == nameof(CuetraMod) && t.ContainingNamespace?.ToDisplayString() == typeof(CuetraMod).Namespace) return true;
        }
        return false;
    }

    /// <summary>
    /// What this runner's mod API has, as #if symbols, so one mod can use a feature where Cuetra has it and
    /// do without on an older Cuetra: #if CUETRA_MOD_TICK ... #endif. Only ever add to this list.
    /// </summary>
    public static readonly string[] Features = { "CUETRA_MOD_TICK", "CUETRA_MOD_SECRETS", "CUETRA_MOD_MEDIA", "CUETRA_MOD_LIBRARY" };

    /// <summary>The public types of the mod API, as the compiler names them in its messages.</summary>
    static readonly HashSet<string> ApiTypes = typeof(CuetraMod).Assembly.GetExportedTypes()
        .Where(t => t.Namespace == typeof(CuetraMod).Namespace).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

    static (Assembly? Assembly, (string? File, int? Line, string Message, bool Newer)? Problem) Load(IReadOnlyList<(string Name, string Code)> files, string? cacheDir)
    {
        string? dll = null, pdb = null;
        if (cacheDir is { Length: > 0 })
        {
            var text = new StringBuilder(Version + "\n" + Compiler.Version);
            foreach (var (name, code) in files) text.Append('\n').Append(name).Append('\n').Append(code);
            var key = Compiler.Build + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
            dll = Path.Combine(cacheDir, key + ".dll");
            pdb = Path.Combine(cacheDir, key + ".pdb");
            if (File.Exists(dll) && File.Exists(pdb))
            {
                try { return (Assembly.Load(File.ReadAllBytes(dll), File.ReadAllBytes(pdb)), null); }
                catch (Exception ex) when (ex is IOException or BadImageFormatException) { }
            }
        }

        var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: Features);
        var trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Code.Replace("\r\n", "\n"), parse, path: f.Name, encoding: Encoding.UTF8)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText(string.Concat(Usings.Select(u => $"global using {u};\n")), new CSharpParseOptions(LanguageVersion.Latest), path: "<usings>", encoding: Encoding.UTF8));
        var compilation = CSharpCompilation.Create("CuetraMod" + Guid.NewGuid().ToString("n"), trees, Compiler.BaseReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, nullableContextOptions: NullableContextOptions.Disable)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS0162"] = ReportDiagnostic.Suppress, ["CS1998"] = ReportDiagnostic.Suppress, ["CS8019"] = ReportDiagnostic.Suppress }));
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (!emitted.Success)
        {
            var first = emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).OrderBy(d => d.Location.SourceTree?.FilePath).ThenBy(d => d.Location.SourceSpan.Start).First();
            var span = first.Location.GetLineSpan();
            var path = span.Path is { Length: > 0 } p && p != "<usings>" ? p : null;
            return (null, (path, path is null ? null : span.StartLinePosition.Line + 1, $"{first.Id}: {first.GetMessage(CultureInfo.InvariantCulture)}", NeedsNewerCuetra(first, compilation)));
        }
        if (dll is not null && pdb is not null) Program.Save(dll, pdb, image.ToArray(), symbols.ToArray());
        return (Assembly.Load(image.ToArray(), symbols.ToArray()), null);
    }
}
