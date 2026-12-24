namespace Cuetra.Core.Recipes.Steps;

public sealed class SoundControl
{
    public Func<string?, int, bool, CancellationToken, Task>? Execute { get; set; }
}

internal sealed class SoundStep(StepInfo info, SoundControl? control) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new("sound.play", "Sound", "Play Sound", "Replace the current sound with a trusted local audio file.", [
            new("path", "Full local file path", ArgKind.Text, true, "WAV, MP3, WMA or M4A. No variables or links."),
            new("volume", "Volume (%)", ArgKind.Number, Default: "100") { Min = 0, Max = 100 },
            new("wait", "Wait until finished", ArgKind.Bool, Default: "false")]),
        new("sound.folder", "Sound", "Play sound from folder", "Plays one audio file from a folder: at random, shuffled so none repeats until all have played, or in order. Add or remove files any time; the folder is read each run. Sets %soundFile% (the file name) and %soundPath%.", [
            new("folder", "Folder", ArgKind.Text, true, "A fixed local folder like C:\\Sounds\\Hype. No variables or links."),
            new("order", "Pick", ArgKind.Choice, Default: "shuffle", Choices: ["shuffle", "random", "in order"], Help: "Shuffle plays each file once before any repeats."),
            new("subfolders", "Include subfolders", ArgKind.Bool, Default: "false"),
            new("volume", "Volume (%)", ArgKind.Number, Default: "100") { Min = 0, Max = 100 },
            new("wait", "Wait until finished", ArgKind.Bool, Default: "false")]),
        new("sound.stop", "Sound", "Stop Sound", "Stop the current recipe sound.", [])
    ];

    static readonly string[] Audio = [".wav", ".mp3", ".wma", ".m4a"];
    readonly object _gate = new();
    // Per folder: the files still to come this shuffle round, and where in order is.
    readonly Dictionary<string, List<string>> _rounds = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _next = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A fixed local path with nothing that could take a file from an event: no variables, links or odd characters.</summary>
    static bool IsFixedPath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1..3] == @":\" &&
        path[3..].IndexOfAny([':', '{', '}', '%', '$', '<', '>', '"', '|', '?', '*', '\0']) < 0;

    static void CheckLocal(string path, string title)
    {
        if (new DriveInfo(path[..1]).DriveType != DriveType.Fixed)
            throw new StepException($"{title}: choose a file on a local fixed drive.");
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
            if (File.Exists(item) || Directory.Exists(item))
                if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
                    throw new StepException($"{title}: choose a local file without links or junctions.");
    }

    static bool TryVolume(Step step, out int volume) => int.TryParse(step.Arg("volume") ?? "100", out volume) && volume is >= 0 and <= 100;

    /// <summary>The file Play sound from folder plays next. Public for tests.</summary>
    internal string Pick(string folder, string order, bool subfolders)
    {
        var files = Directory.EnumerateFiles(folder, "*", subfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(f => Audio.Contains(Path.GetExtension(f).ToLowerInvariant()) && !File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) throw new StepException($"Play sound from folder: {folder} has no WAV, MP3, WMA or M4A files.");
        lock (_gate)
        {
            switch (order)
            {
                case "random": return files[Random.Shared.Next(files.Count)];
                case "in order":
                    var i = _next.GetValueOrDefault(folder) % files.Count;
                    _next[folder] = i + 1;
                    return files[i];
                default:
                    // Shuffle: what is left of this round, minus files that were removed since.
                    var left = _rounds.TryGetValue(folder, out var round) ? round.Where(files.Contains).ToList() : new();
                    if (left.Count == 0) left = files.OrderBy(_ => Random.Shared.Next()).ToList();
                    var pick = left[0];
                    left.RemoveAt(0);
                    _rounds[folder] = left;
                    return pick;
            }
        }
    }
    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step)
    {
        if (Kind == "sound.stop") yield break;
        if (Kind == "sound.folder")
        {
            var folder = (step.Arg("folder") ?? "").TrimEnd('\\');
            if (!IsFixedPath(folder.Length == 2 ? folder + "\\" : folder))
                yield return "Play sound from folder: enter a fixed local folder like C:\\Sounds\\Hype, without variables.";
            if ((step.Arg("order") ?? "shuffle") is not ("shuffle" or "random" or "in order"))
                yield return "Play sound from folder: Pick is shuffle, random or in order.";
            if (!TryVolume(step, out _)) yield return "Play sound from folder: choose a whole volume from 0 to 100.";
            if (!bool.TryParse(step.Arg("wait") ?? "false", out _) || !bool.TryParse(step.Arg("subfolders") ?? "false", out _))
                yield return "Play sound from folder: set the switches to true or false.";
            yield break;
        }
        var path = step.Arg("path") ?? "";
        if (path.Length < 4 || !IsFixedPath(path) || !Audio.Contains(Path.GetExtension(path).ToLowerInvariant()))
            yield return "Play Sound: enter a fixed local audio path like C:\\Sounds\\alert.wav, without variables.";
        if (!TryVolume(step, out _))
            yield return "Play Sound: choose a whole volume from 0 to 100.";
        if (!bool.TryParse(step.Arg("wait") ?? "false", out _))
            yield return "Play Sound: set wait to true or false.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        ctx.CancellationToken.ThrowIfCancellationRequested();
        if (Validate(step).FirstOrDefault() is string error) throw new StepException(error);
        if (Kind == "sound.folder")
        {
            const string title = "Play sound from folder";
            var folder = Path.GetFullPath(step.Arg("folder")!.TrimEnd('\\') + "\\");
            CheckLocal(folder, title);
            if (!Directory.Exists(folder)) throw new StepException($"{title}: cannot find the folder {folder}.");
            var file = Pick(folder, step.Arg("order") ?? "shuffle", bool.Parse(step.Arg("subfolders") ?? "false"));
            CheckLocal(file, title);
            ctx.Vars["soundFile"] = Path.GetFileName(file);
            ctx.Vars["soundPath"] = file;
            if (ctx.Simulated) { ctx.Activity.Info("sound", $"[simulated] would play {Path.GetFileName(file)}", ctx.RunId, simulated: true); return StepOutcome.Continue; }
            var play = control?.Execute ?? throw new StepException("Run sound steps in Cuetra Desktop.");
            await play(file, int.Parse(step.Arg("volume") ?? "100"), bool.Parse(step.Arg("wait") ?? "false"), ctx.CancellationToken);
            return StepOutcome.Continue;
        }
        if (!ctx.Simulated)
        {
            var execute = control?.Execute ?? throw new StepException("Run sound steps in Cuetra Desktop.");
            if (Kind == "sound.stop") await execute(null, 0, false, ctx.CancellationToken);
            else
            {
                // Never expand tokens or take a file from the event.
                var path = Path.GetFullPath(step.Arg("path")!);
                CheckLocal(path, "Play Sound");
                if (!File.Exists(path)) throw new StepException($"Play Sound: cannot find or read {path}.");
                await execute(path, int.Parse(step.Arg("volume") ?? "100"), bool.Parse(step.Arg("wait") ?? "false"), ctx.CancellationToken);
            }
        }
        return StepOutcome.Continue;
    }
}
