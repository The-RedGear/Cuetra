using System.Globalization;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Listen for speech and Stop listening: speech to text on demand.</summary>
public sealed class SpeechToTextStep(SpeechToText? stt, string kind) : IStepHandler
{
    public const string PracticeText = "This is what you would have said.";

    public static readonly StepInfo[] Definitions =
    [
        new(SpeechToText.ListenStep, "This PC", "Listen for speech", "Turns what you say next into text, with Windows speech recognition. It listens until you stop talking or the time runs out, then sets %speechText% and %speechHeard%. For push to talk, put it in a recipe with a Hotkey trigger. What you said also fires Speech heard and shows in Overlays/Text/speech-to-text.txt.", [
            new("seconds", "Listen for up to (seconds)", ArgKind.Number, Default: "10") { Min = 1, Max = 120 },
            new("language", "Language", ArgKind.Text, false, "Like en-US. Empty uses Windows' own language."),
        ]),
        new(SpeechToText.StopStep, "This PC", "Stop listening", "Ends Listen for speech right away. What you said so far still counts. Pair it with a second hotkey to let go of push to talk.", []),
    ];

    public string Kind => kind;
    public string Summary => kind == SpeechToText.StopStep ? "Stop listening for speech" : "Turn what you say into text";
    public IEnumerable<string> Validate(Step step) => [];

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = kind == SpeechToText.StopStep ? "Stop listening" : "Listen for speech";
        var s = stt ?? throw new StepException($"{title}: speech to text is not available here.");
        if (kind == SpeechToText.StopStep)
        {
            ctx.Vars["speechStopped"] = !ctx.Simulated && s.Stop();
            return StepOutcome.Continue;
        }
        var raw = ctx.OptionalArg(step, "seconds")?.Trim();
        var seconds = string.IsNullOrEmpty(raw) ? 10
            : double.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 120 ? n
            : throw new StepException($"{title}: Listen for up to should be 1 to 120 seconds, not \"{raw}\".");
        string text;
        if (ctx.Simulated)
        {
            text = PracticeText;   // a practice run never opens your mic
            ctx.Activity.Info("recipe", $"{title} in {ctx.Recipe.Name}: a practice run does not listen, so it pretends you said \"{text}\".", ctx.RunId);
        }
        else
        {
            try { text = await s.ListenAsync(TimeSpan.FromSeconds(seconds), ctx.OptionalArg(step, "language") ?? "", ctx.Recipe.Name).WaitAsync(ctx.CancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (ex is InvalidOperationException or CultureNotFoundException or PlatformNotSupportedException or System.Runtime.InteropServices.COMException)
            { throw new StepException($"{title}: {ex.Message}"); }
        }
        ctx.Vars["speechText"] = text;
        ctx.Vars["speechHeard"] = text.Length > 0;
        return StepOutcome.Continue;
    }
}
