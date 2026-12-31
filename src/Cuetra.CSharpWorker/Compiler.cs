using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace Cuetra.Scripting.Worker;

/// <summary>
/// Compiles Run C# code with Roslyn, in one of two ways:
/// statements (the body of an async method with args and cuetra in reach, its own using lines at
/// the top, #line keeping every error on the line the streamer sees), or a Streamer.bot style
/// script that declares class CPHInline, compiled as written with CPH and args given to it.
/// </summary>
public static class Compiler
{
    public const string ClassName = "CuetraScript";
    public const string MethodName = "RunAsync";
    public const string FileName = "<recipe>";

    /// <summary>Changes when the wrapping changes, so old compiled code is not reused.</summary>
    public const string Version = "2";

    /// <summary>
    /// This runner's build: its module version id, which the compiler changes whenever the runner's code
    /// does. Every cached DLL's name starts with it. The cache in the temp folder is shared by every Cuetra
    /// on the PC, and code compiled against another runner's CPH or mod API would load and then fail on a
    /// method this one does not have, so each build only ever loads what it compiled itself.
    /// </summary>
    public static readonly string Build = typeof(Compiler).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];

    /// <summary>The class a Streamer.bot style script declares.</summary>
    public const string InlineClass = "CPHInline";

    public static readonly string[] Usings =
    {
        "System", "System.Collections.Generic", "System.Globalization", "System.IO", "System.Linq", "System.Net.Http",
        "System.Text", "System.Text.Json", "System.Text.RegularExpressions", "System.Threading", "System.Threading.Tasks", "Cuetra.Scripting",
    };

    static readonly Regex UsingLine = new(@"^\s*using\s+(static\s+)?([A-Za-z_][\w]*\s*=\s*)?[A-Za-z_][\w.]*(<[^;]*>)?\s*;\s*(//.*)?$", RegexOptions.Compiled);

    internal readonly record struct Result(byte[]? Image, byte[]? Symbols, (int? Line, string Message)? Problem, bool Inline = false);

    /// <summary>True when the code declares class CPHInline, like a script written for Streamer.bot.</summary>
    public static bool IsInline(string code) =>
        code.Contains(InlineClass, StringComparison.Ordinal) &&
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Any(c => c.Identifier.Text == InlineClass);

    /// <summary>
    /// Gives class CPHInline the base class that holds CPH and args. The base list goes on the
    /// class's own line, so every line number stays where the streamer wrote it.
    /// </summary>
    static SyntaxTree InlineTree(string code)
    {
        var tree = CSharpSyntaxTree.ParseText(code.Replace("\r\n", "\n"), new CSharpParseOptions(LanguageVersion.Latest), path: FileName, encoding: Encoding.UTF8);
        var root = tree.GetRoot();
        var classes = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == InlineClass).ToList();
        root = root.ReplaceNodes(classes, (_, c) =>
        {
            var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName("global::Cuetra.Scripting.InlineScript"));
            if (c.BaseList is null)
            {
                var name = c.TypeParameterList is null ? c.WithIdentifier(c.Identifier.WithTrailingTrivia()) : c;
                var list = SyntaxFactory.BaseList(SyntaxFactory.SingletonSeparatedList<BaseTypeSyntax>(baseType))
                    .WithColonToken(SyntaxFactory.Token(SyntaxKind.ColonToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space))
                    .WithTrailingTrivia(c.Identifier.TrailingTrivia);
                return name.WithBaseList(list);
            }
            return c.WithBaseList(c.BaseList.WithTypes(c.BaseList.Types.Insert(0, baseType)));
        });
        return tree.WithRootAndOptions(root, tree.Options);
    }

    public static string Wrap(string code)
    {
        var lines = code.Replace("\r\n", "\n").Split('\n');
        var directives = new List<(int Line, string Text)>();
        var bodyStart = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal)) continue;
            if (UsingLine.IsMatch(lines[i])) { directives.Add((i, lines[i])); bodyStart = i + 1; continue; }
            break;
        }

        var sb = new StringBuilder();
        foreach (var u in Usings) sb.Append("using ").Append(u).AppendLine(";");
        foreach (var (line, text) in directives)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"#line {line + 1} \"{FileName}\"");
            sb.AppendLine(text);
        }
        sb.AppendLine("#line hidden");
        sb.AppendLine(CultureInfo.InvariantCulture, $"public static class {ClassName} {{ public static async Task {MethodName}(Args args, CuetraApi cuetra) {{");
        sb.AppendLine(CultureInfo.InvariantCulture, $"#line {bodyStart + 1} \"{FileName}\"");
        for (var i = bodyStart; i < lines.Length; i++) sb.AppendLine(lines[i]);
        sb.AppendLine("#line hidden");
        sb.AppendLine("await Task.CompletedTask; } }");
        return sb.ToString();
    }

    internal static Result Compile(string code, IReadOnlyList<string>? references = null)
    {
        var inline = IsInline(code);
        var tree = inline ? InlineTree(code) : CSharpSyntaxTree.ParseText(Wrap(code), new CSharpParseOptions(LanguageVersion.Latest), path: FileName, encoding: Encoding.UTF8);
        List<MetadataReference> refs;
        try { refs = References(references); }
        catch (ReferenceMissing missing) { return new Result(null, null, (null, missing.Message), inline); }
        var compilation = CSharpCompilation.Create("CuetraScript" + Guid.NewGuid().ToString("n"), new[] { tree }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, nullableContextOptions: NullableContextOptions.Disable)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS0162"] = ReportDiagnostic.Suppress, ["CS1998"] = ReportDiagnostic.Suppress }));
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (emitted.Success) return new Result(image.ToArray(), symbols.ToArray(), null, inline);

        var first = emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)
            .OrderBy(d => d.Location.SourceSpan.Start).First();
        var span = first.Location.GetMappedLineSpan();
        int? line = span.Path == FileName && (inline || span.HasMappedPath) ? span.StartLinePosition.Line + 1 : null;
        return new Result(null, null, (line, Explain(first)), inline);
    }

    /// <summary>A CPH method Cuetra does not have is named plainly instead of in compiler words.</summary>
    static string Explain(Diagnostic d)
    {
        if (d.Id == "CS1061" && d.GetMessage(CultureInfo.InvariantCulture) is var m && m.StartsWith("'" + nameof(Cuetra.Scripting.CphMethods) + "'", StringComparison.Ordinal))
        {
            var name = Regex.Match(m, "definition for '([^']+)'").Groups[1].Value;
            return $"CPH.{name} is not in Cuetra yet. The References tab lists the CPH methods Cuetra has.";
        }
        return $"{d.Id}: {d.GetMessage(CultureInfo.InvariantCulture)}";
    }

    /// <summary>A DLL the step lists under References that is not there.</summary>
    public sealed class ReferenceMissing(string message) : Exception(message);

    static List<MetadataReference>? _references;

    /// <summary>All of .NET, the args and cuetra types, Newtonsoft.Json, plus the step's own DLLs.</summary>
    static List<MetadataReference> References(IReadOnlyList<string>? own)
    {
        var list = new List<MetadataReference>(BaseReferences());
        foreach (var path in own ?? Array.Empty<string>())
        {
            if (!File.Exists(path)) throw new ReferenceMissing($"The DLL {path} under References is not there. Fix the path or remove it.");
            list.Add(MetadataReference.CreateFromFile(path));
        }
        return list;
    }

    internal static List<MetadataReference> BaseReferences()
    {
        if (_references is not null) return _references;
        var runtime = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
        var list = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.StartsWith(runtime, StringComparison.OrdinalIgnoreCase))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        list.Add(MetadataReference.CreateFromFile(typeof(Cuetra.Scripting.Args).Assembly.Location));
        list.Add(MetadataReference.CreateFromFile(typeof(Newtonsoft.Json.JsonConvert).Assembly.Location));
        return _references = list;
    }
}

/// <summary>Format Document: Roslyn's own formatter, the rules Visual Studio uses.</summary>
static class Formatter
{
    public static string Format(string code)
    {
        var tree = CSharpSyntaxTree.ParseText(code.Replace("\r\n", "\n"), new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script));
        using var workspace = new AdhocWorkspace();
        var options = workspace.Options
            .WithChangedOption(Microsoft.CodeAnalysis.Formatting.FormattingOptions.NewLine, LanguageNames.CSharp, "\n")
            .WithChangedOption(Microsoft.CodeAnalysis.Formatting.FormattingOptions.UseTabs, LanguageNames.CSharp, false)
            .WithChangedOption(Microsoft.CodeAnalysis.Formatting.FormattingOptions.IndentationSize, LanguageNames.CSharp, 4);
        var formatted = Microsoft.CodeAnalysis.Formatting.Formatter.Format(tree.GetRoot(), workspace, options).ToFullString();
        return formatted.TrimEnd() + "\n";
    }
}
