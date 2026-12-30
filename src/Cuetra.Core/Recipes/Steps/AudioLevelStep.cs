using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>If audio level: is an OBS audio input louder (or quieter) than a level right now. Sets %audioLevel%.</summary>
public sealed class AudioLevelStep(AudioLevels? levels, string kind = AudioLevels.IfStep) : IStepHandler
{
    public static readonly string[] Compare = ["louder than", "quieter than"];

    public static readonly StepInfo[] Definitions =
    [
        new(AudioLevels.IfStep, "OBS Studio", "If audio level", "Checks how loud an OBS audio input is right now, like your mic. True runs when it is louder than the level (or quieter, if you pick that), False otherwise. Sets %audioLevel% in dB, where 0 is the loudest and -100 is silence.", [
            new("input", "Audio input", ArgKind.Text, true, "Its name in OBS's audio mixer, like Mic/Aux."),
            new("compare", "Is", ArgKind.Choice, Default: Compare[0], Choices: Compare) { Segmented = true },
            new("level", "Level (dB)", ArgKind.Number, Default: "-20", Help: "0 is the loudest. Talking is often around -20, a quiet room below -50.") { Min = -60, Max = 0 },
        ], StepChildren.ThenElse),
        new(AudioLevels.GetStep, "OBS Studio", "Get audio level", "Reads how loud an OBS audio input is right now, like your mic. Sets %audioLevel% in dB, where 0 is the loudest and -100 is silence. %audioLevel.Mic-Aux% also reads it anywhere, with the input's name and a dash for spaces and slashes.", [
            new("input", "Audio input", ArgKind.Text, true, "Its name in OBS's audio mixer, like Mic/Aux."),
        ]),
    ];

    public string Kind => kind;
    public string Summary => kind == AudioLevels.GetStep ? "Read how loud an OBS audio input is" : "Check how loud an OBS audio input is";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "input");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = kind == AudioLevels.GetStep ? "Get audio level" : "If audio level";
        var input = ctx.RequireArg(step, "input").Trim();
        if (kind == AudioLevels.GetStep)
        {
            ctx.Vars["audioLevel"] = Level(input, title, ctx);
            ctx.Vars["audioInput"] = input;
            return StepOutcome.Continue;
        }
        var raw = ctx.OptionalArg(step, "level")?.Trim();
        var level = string.IsNullOrEmpty(raw) ? AudioLevels.DefaultLevel
            : double.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var l) && l <= 0 && l >= AudioLevels.Silence ? l
            : throw new StepException($"{title}: Level should be a number of dB from -100 to 0, like -20, not \"{raw}\".");
        var compare = (ctx.OptionalArg(step, "compare") ?? Compare[0]).Trim().ToLowerInvariant();
        var quieter = compare switch
        {
            "louder than" or "louder" or "above" or "" => false,
            "quieter than" or "quieter" or "below" => true,
            _ => throw new StepException($"{title}: Is should be louder than or quieter than, not \"{compare}\"."),
        };
        var db = Level(input, title, ctx);
        ctx.Vars["audioLevel"] = db;
        ctx.Vars["audioInput"] = input;
        var yes = quieter ? db < level : db >= level;
        return await ToolSteps.Branch(yes, step, ctx).ConfigureAwait(false);
    }

    double Level(string input, string title, RunContext ctx)
    {
        if (levels?.Db(input) is { } now) return now;
        if (!ctx.Simulated)
            throw new StepException($"{title}: OBS is not sending a level for \"{input}\". Connect OBS on Connections, and check the name matches an input in OBS's audio mixer.");
        ctx.Activity.Info("recipe", $"{title} in {ctx.Recipe.Name}: no level from OBS for {input} right now, so the practice run counts it as silent.", ctx.RunId);
        return AudioLevels.Silence;
    }
}
