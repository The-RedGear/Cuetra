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
            new("volume", "Volume (%)", ArgKind.Number, Default: "100"),
            new("wait", "Wait until finished", ArgKind.Bool, Default: "false")]),
        new("sound.stop", "Sound", "Stop Sound", "Stop the current recipe sound.", [])
    ];
    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step)
    {
        if (Kind == "sound.stop") yield break;
        var path = step.Arg("path") ?? "";
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1..3] != @":\" ||
            path[3..].IndexOfAny([':', '{', '}', '%', '$', '<', '>', '"', '|', '?', '*', '\0']) >= 0 ||
            Path.GetExtension(path).ToLowerInvariant() is not (".wav" or ".mp3" or ".wma" or ".m4a"))
            yield return "Play Sound: enter a fixed local audio path like C:\\Sounds\\alert.wav, without variables.";
        if (!int.TryParse(step.Arg("volume") ?? "100", out var volume) || volume is < 0 or > 100)
            yield return "Play Sound: choose a whole volume from 0 to 100.";
        if (!bool.TryParse(step.Arg("wait") ?? "false", out _))
            yield return "Play Sound: set wait to true or false.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        ctx.CancellationToken.ThrowIfCancellationRequested();
        if (Validate(step).FirstOrDefault() is string error) throw new StepException(error);
        if (!ctx.Simulated)
        {
            var execute = control?.Execute ?? throw new StepException("Run sound steps in Cuetra Desktop.");
            if (Kind == "sound.stop") await execute(null, 0, false, ctx.CancellationToken);
            else
            {
                // Never expand tokens or take a file from the event.
                var path = Path.GetFullPath(step.Arg("path")!);
                if (new DriveInfo(path[..1]).DriveType != DriveType.Fixed)
                    throw new StepException("Play Sound: choose a file on a local fixed drive.");
                for (string? item = path; item != null; item = Path.GetDirectoryName(item))
                    if (File.Exists(item) || Directory.Exists(item))
                        if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
                            throw new StepException("Play Sound: choose a local file without links or junctions.");
                if (!File.Exists(path)) throw new StepException($"Play Sound: cannot find or read {path}.");
                await execute(path, int.Parse(step.Arg("volume") ?? "100"), bool.Parse(step.Arg("wait") ?? "false"), ctx.CancellationToken);
            }
        }
        return StepOutcome.Continue;
    }
}
