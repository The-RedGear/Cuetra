using System.Text.RegularExpressions;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>What to say, and how. Voice is part of a voice's name, or empty for the default.</summary>
public sealed record SpeechRequest(string Text, string? Voice, int Rate, int Volume);

/// <summary>Set by the desktop app: speaks with the voices installed in Windows.</summary>
public sealed class SpeechControl
{
    /// <summary>Queues the request behind anything already speaking. With wait, finishes when it has been said.</summary>
    public Func<SpeechRequest, bool, CancellationToken, Task>? Speak { get; set; }
    /// <summary>Stops what is being said and drops what is waiting.</summary>
    public Action? Stop { get; set; }
    /// <summary>The installed voices, by name.</summary>
    public Func<IReadOnlyList<string>>? Voices { get; set; }
}

/// <summary>Text to speech: Speak, Stop speaking and Get voices.</summary>
internal sealed class SpeechStep(StepInfo info, SpeechControl? control) : IStepHandler
{
    public const int MaxLength = 1000;

    public static readonly StepInfo[] Definitions =
    [
        new("tts.speak", "Sound", "Speak text", "Read text aloud with a voice installed in Windows, like a viewer's message or %user% just followed. Lines wait their turn, so two never talk over each other. Links are read as \"link\".", [
            new("text", "Text", ArgKind.LongText, true, $"Up to {MaxLength} characters."),
            new("voice", "Voice", ArgKind.Text, false, "Part of a voice's name, like Zira or David. Empty uses the Windows default. Get voices lists them."),
            new("rate", "Speed", ArgKind.Number, Default: "0", Help: "From -10 (slow) to 10 (fast). 0 is normal.") { Min = -10, Max = 10 },
            new("volume", "Volume (%)", ArgKind.Number, Default: "100") { Min = 0, Max = 100 },
            new("wait", "Wait until said", ArgKind.Bool, Default: "false")]),
        new("tts.stop", "Sound", "Stop speaking", "Stop what is being read aloud and drop the lines waiting their turn.", []),
        new("tts.voices", "Sound", "Get voices", "Sets %voices% to the voices installed in Windows, comma separated, and %voiceCount%.", []),
    ];

    static readonly Regex Links = new(@"\b(?:https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step) => Kind == "tts.speak" ? BuiltInSteps.Need(step, "text") : [];

    /// <summary>What actually gets read: links as "link", spaces tidied.</summary>
    internal static string Readable(string text) => Regex.Replace(Links.Replace(text, "link"), @"\s+", " ").Trim();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        switch (Kind)
        {
            case "tts.stop":
                if (!ctx.Simulated) control?.Stop?.Invoke();
                return StepOutcome.Continue;
            case "tts.voices":
            {
                var voices = control?.Voices?.Invoke() ?? throw new StepException("Get voices: speech only works in the desktop app on Windows.");
                ctx.Vars["voices"] = string.Join(", ", voices);
                ctx.Vars["voiceCount"] = voices.Count;
                return StepOutcome.Continue;
            }
        }
        var text = Readable(ctx.RequireArg(step, "text"));
        if (text.Length == 0) throw new StepException("Speak text: there is nothing to say. Check the text and the variables it uses.");
        if (text.Length > MaxLength) throw new StepException($"Speak text: {text.Length} characters is too long to read aloud; the most is {MaxLength}.");
        int Number(string key, int def, int min, int max, string what)
        {
            var raw = ctx.OptionalArg(step, key);
            if (string.IsNullOrWhiteSpace(raw)) return def;
            return int.TryParse(raw.Trim(), out var n) && n >= min && n <= max ? n : throw new StepException($"Speak text: {what} goes from {min} to {max}, not \"{raw}\".");
        }
        var rate = Number("rate", 0, -10, 10, "speed");
        var volume = Number("volume", 100, 0, 100, "volume");
        var voice = ctx.OptionalArg(step, "voice")?.Trim();
        var wait = bool.TryParse(ctx.OptionalArg(step, "wait"), out var w) && w;
        ctx.Vars["spokenText"] = text;
        if (ctx.Simulated) return StepOutcome.Continue;
        var speak = control?.Speak ?? throw new StepException("Speak text: speech only works in the desktop app on Windows.");
        await speak(new SpeechRequest(text, string.IsNullOrEmpty(voice) ? null : voice, rate, volume), wait, ctx.CancellationToken);
        return StepOutcome.Continue;
    }
}
