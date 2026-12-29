using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Code steps as real files: each Run C#, Run Python and Run JavaScript step is also saved as
/// UserData/Scripts/&lt;recipe id&gt;/&lt;name&gt;.cs, .py or .js, so it opens in VS Code. The step remembers its
/// file in its "file" setting. The recipe keeps a full copy of the code, so export, import and backups
/// work as before; when the file was changed outside Cuetra, the file wins.
/// </summary>
public sealed class ScriptFiles
{
    readonly string _dir;
    // What Cuetra itself last wrote, so its own saves do not look like an edit in VS Code.
    readonly Dictionary<string, string> _written = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    public ScriptFiles(string directory) { _dir = directory; }

    public string Folder => _dir;

    public static bool IsCode(Step s) => s.Kind is CSharpStep.KindName or PythonStep.KindName or JavaScriptStep.KindName;
    static string Ext(Step s) => s.Kind switch { CSharpStep.KindName => ".cs", JavaScriptStep.KindName => ".js", _ => ".py" };

    public static IEnumerable<Step> Walk(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            yield return s;
            foreach (var inner in new[] { s.Then, s.Else, s.Steps }.OfType<List<Step>>().SelectMany(Walk)) yield return inner;
        }
    }

    /// <summary>The full path for a step's "file" setting, or null when it points outside the Scripts folder.</summary>
    public string? PathOf(string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        var root = Path.GetFullPath(_dir) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(_dir, file));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>
    /// Before a recipe is saved: gives every code step a file of its own under the recipe's folder
    /// (keeping the one it has when it is still its own) and writes the code to it.
    /// </summary>
    public void Write(Recipe recipe)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folder = RecipeStore.Slug(recipe.Id);
        foreach (var step in Walk(RecipeStates.TopSteps(recipe)).Where(IsCode))
        {
            var file = step.Arg("file")?.Replace('\\', '/');
            var mine = file is not null && file.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
                       && file.EndsWith(Ext(step), StringComparison.OrdinalIgnoreCase) && PathOf(file) is not null && used.Add(file);
            if (!mine)
            {
                var name = RecipeStore.Slug(step.Arg("name") is { Length: > 0 } n ? n : step.Kind == CSharpStep.KindName ? "code" : "script");
                file = $"{folder}/{name}{Ext(step)}";
                for (var i = 2; !used.Add(file); i++) file = $"{folder}/{name}-{i}{Ext(step)}";
                step.Args["file"] = file;
            }
            var path = PathOf(file)!;
            var code = step.Arg("code") ?? "";
            if (File.Exists(path) && File.ReadAllText(path) == code) { lock (_gate) _written[path] = code; continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Noted and written in one go: a change seen in between would read the old text and look like an outside edit.
            lock (_gate)
            {
                _written[path] = code;
                AtomicFile.WriteAllText(path, code);
            }
        }
    }

    /// <summary>
    /// After a recipe is loaded: takes the code from each step's file when the file says something
    /// else (it was changed outside Cuetra). Returns the files it took code from.
    /// </summary>
    public IReadOnlyList<string> Read(Recipe recipe)
    {
        var taken = new List<string>();
        foreach (var step in Walk(RecipeStates.TopSteps(recipe)).Where(IsCode))
        {
            if (PathOf(step.Arg("file")) is not { } path || !File.Exists(path)) continue;
            string text;
            try { text = File.ReadAllText(path); }
            catch (IOException) { continue; }             // VS Code still writing it: the next change picks it up
            if (text == (step.Arg("code") ?? "")) continue;
            step.Args["code"] = text;
            lock (_gate) _written[path] = text;
            taken.Add(step.Arg("file")!);
        }
        return taken;
    }

    /// <summary>True when a code step has no file yet, or its file is gone.</summary>
    public bool Missing(Recipe recipe) =>
        Walk(RecipeStates.TopSteps(recipe)).Where(IsCode).Any(s => PathOf(s.Arg("file")) is not { } path || !File.Exists(path));

    /// <summary>True when the file holds something Cuetra did not write itself: an edit from outside.</summary>
    public bool ChangedOutside(string path)
    {
        // The file can be mid-replace (Cuetra's own save or an editor's) for a moment, so a failed read
        // is tried again before it counts as an outside edit.
        // Read while no save of Cuetra's own is halfway, so the text is either before or after it.
        for (var i = 0; ; i++)
        {
            lock (_gate)
            {
                try
                {
                    var text = File.ReadAllText(path);
                    return !_written.TryGetValue(Path.GetFullPath(path), out var mine) || mine != text;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < 10) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
            }
            Thread.Sleep(25);
        }
    }
}
