using System.Globalization;
using System.Text;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// The file steps share where a path points: a full path like C:\Stream\last-follower.txt, or a
/// name alone, which goes in UserData/Files. Inside UserData they write only to Files and Overlays,
/// so a recipe cannot damage Cuetra's own data, and nothing reads Secrets.
/// </summary>
static class FilePaths
{
    public const long MaxReadBytes = 10 * 1024 * 1024;

    internal static string Resolve(RunContext ctx, Step step, UserDataPaths? paths, string title, bool writing)
    {
        var raw = ctx.RequireArg(step, "path").Trim().Trim('"');
        if (raw.Length == 0) throw new StepException($"{title}: the path is empty. Check the variables in it.");
        if (raw.StartsWith(@"\\", StringComparison.Ordinal) || raw.Contains("://", StringComparison.Ordinal))
            throw new StepException($"{title}: \"{raw}\" is not on this PC. Use a local path like C:\\Stream\\file.txt.");
        string full;
        try
        {
            if (Path.IsPathFullyQualified(raw)) full = Path.GetFullPath(raw);
            else
            {
                var files = paths?.Files ?? throw new StepException($"{title}: \"{raw}\" is not a full path. Write it like C:\\Stream\\file.txt.");
                full = Path.GetFullPath(Path.Combine(files, raw));
                if (!Inside(full, files)) throw new StepException($"{title}: \"{raw}\" leaves the Files folder. Use a full path instead.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new StepException($"{title}: \"{raw}\" is not a valid path.");
        }
        if (paths is not null && Inside(full, paths.Root))
        {
            if (Inside(full, paths.Secrets)) throw new StepException($"{title}: the Secrets folder is off limits to recipes.");
            if (writing && !Inside(full, paths.Files) && !Inside(full, paths.Overlays))
                throw new StepException($"{title}: inside Cuetra's UserData, recipes can only write to the Files and Overlays folders, so Cuetra's own data stays safe.");
        }
        if (writing && paths is not null && Inside(full, paths.Backups))
            throw new StepException($"{title}: recipes cannot write to the Backups folder, so your backups stay safe.");
        return full;
    }

    static bool Inside(string full, string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    internal static string Shown(string full, UserDataPaths? paths) =>
        paths is not null && full.StartsWith(Path.GetFullPath(paths.Files) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? "Files\\" + full[(Path.GetFullPath(paths.Files).Length + 1)..] : full;

    internal static List<string> Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}

/// <summary>file.read: the whole file, one line by number, or a random line.</summary>
sealed class FileReadStep(UserDataPaths? paths) : IStepHandler
{
    public const int MaxLineVars = 1000;
    public string Kind => "file.read";
    public string Summary => "Read a file";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "path");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Read file";
        var full = FilePaths.Resolve(ctx, step, paths, title, writing: false);
        var shown = FilePaths.Shown(full, paths);
        if (!File.Exists(full)) throw new StepException($"{title}: {shown} does not exist. Check the path, or use If file exists first.");
        if (new FileInfo(full).Length > FilePaths.MaxReadBytes) throw new StepException($"{title}: {shown} is bigger than 10 MB.");
        string text;
        try
        {
            // Shared, so a file another program is writing (like a now-playing text) can still be read.
            await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            text = await reader.ReadToEndAsync(ctx.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StepException($"{title}: could not read {shown}: {ex.Message}");
        }
        var lines = FilePaths.Lines(text);
        ctx.Vars["fileText"] = text;
        ctx.Vars["fileLineCount"] = lines.Count;
        var what = (ctx.OptionalArg(step, "read") ?? "whole file").Trim().ToLowerInvariant();
        switch (what)
        {
            case "" or "whole file":
                ToolSteps.Say(ctx, $"Read {shown}: {lines.Count} line{(lines.Count == 1 ? "" : "s")}.");
                break;
            case "every line":
                if (lines.Count > MaxLineVars) throw new StepException($"{title}: {shown} has {lines.Count} lines, more than {MaxLineVars}. Read the whole file instead.");
                for (var i = 0; i < lines.Count; i++) ctx.Vars["fileLine" + (i + 1).ToString(CultureInfo.InvariantCulture)] = lines[i];
                ToolSteps.Say(ctx, $"Read {lines.Count} lines from {shown} into %fileLine1% and on.");
                break;
            case "random line":
            case "line number":
            {
                var nonEmpty = Enumerable.Range(0, lines.Count).Where(i => lines[i].Trim().Length > 0).ToList();
                int index;
                if (what == "random line")
                {
                    if (nonEmpty.Count == 0) throw new StepException($"{title}: {shown} has no lines with text in them.");
                    index = nonEmpty[Random.Shared.Next(nonEmpty.Count)];
                }
                else
                {
                    var n = ctx.OptionalArg(step, "line")?.Trim() ?? "";
                    if (!int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 1)
                        throw new StepException($"{title}: the line number must be 1 or more, not \"{n}\".");
                    if (number > lines.Count) throw new StepException($"{title}: {shown} has {lines.Count} line{(lines.Count == 1 ? "" : "s")}, so there is no line {number}.");
                    index = number - 1;
                }
                ctx.Vars["fileLine"] = lines[index];
                ctx.Vars["fileLineNumber"] = index + 1;
                ToolSteps.Say(ctx, $"Read line {index + 1} of {shown}.");
                break;
            }
            default: throw new StepException($"{title}: read must be whole file, every line, random line or line number, not \"{what}\".");
        }
        return StepOutcome.Continue;
    }
}

/// <summary>file.write: adds a line, adds text, or replaces the file (safely, through a temporary file).</summary>
sealed class FileWriteStep(UserDataPaths? paths) : IStepHandler
{
    public string Kind => "file.write";
    public string Summary => "Write to a file";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "path");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Write file";
        var full = FilePaths.Resolve(ctx, step, paths, title, writing: true);
        var shown = FilePaths.Shown(full, paths);
        var text = ctx.OptionalArg(step, "text") ?? "";
        var mode = (ctx.OptionalArg(step, "mode") ?? "add a line").Trim().ToLowerInvariant();
        if (mode.Length == 0) mode = "add a line";
        if (mode is not ("add a line" or "add text" or "replace"))
            throw new StepException($"{title}: how must be add a line, add text or replace, not \"{mode}\".");
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would {mode} in {shown} (simulated: nothing was written).");
            return StepOutcome.Continue;
        }
        try
        {
            var folder = Path.GetDirectoryName(full)!;
            if (!Directory.Exists(folder))
            {
                if (!KitSteps.Bool(ctx, step, "createFolders", true)) throw new StepException($"{title}: the folder {folder} does not exist.");
                Directory.CreateDirectory(folder);
            }
            if (mode == "replace") AtomicFile.WriteAllText(full, text);
            else
            {
                var add = mode == "add a line" ? text + Environment.NewLine : text;
                // A file whose last line has no line break gets one first, so the new line starts on its own.
                if (mode == "add a line" && File.Exists(full) && new FileInfo(full).Length > 0 && !EndsWithNewline(full)) add = Environment.NewLine + add;
                await File.AppendAllTextAsync(full, add, new UTF8Encoding(false), ctx.CancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StepException($"{title}: could not write {shown}: {ex.Message}");
        }
        ctx.Vars["filePath"] = full;
        ToolSteps.Say(ctx, mode == "replace" ? $"Wrote {shown}." : $"Added to {shown}.");
        return StepOutcome.Continue;
    }

    static bool EndsWithNewline(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        s.Seek(-1, SeekOrigin.End);
        var b = s.ReadByte();
        return b is '\n' or '\r';
    }
}

/// <summary>file.exists: True when the path is a file or a folder.</summary>
sealed class FileExistsStep(UserDataPaths? paths) : IStepHandler
{
    public string Kind => "file.exists";
    public string Summary => "If a file or folder exists";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "path");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var full = FilePaths.Resolve(ctx, step, paths, "If file exists", writing: false);
        var file = File.Exists(full);
        var folder = !file && Directory.Exists(full);
        ctx.Vars["fileExists"] = file;
        ctx.Vars["folderExists"] = folder;
        var want = (ctx.OptionalArg(step, "kind") ?? "file or folder").Trim().ToLowerInvariant();
        var yes = want switch { "file" => file, "folder" => folder, _ => file || folder };
        return ToolSteps.Branch(yes, step, ctx);
    }
}
