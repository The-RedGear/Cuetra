using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>If audio level: is an OBS audio input louder (or quieter) than a level right now. Sets %audioLevel%.</summary>
public sealed class AudioLevelStep(AudioLevels? levels) : IStepHandler
{
    public static readonly string[] Compare = ["louder than", "quieter than"];

    public static readonly StepInfo[] Definitions =
    [
        new(AudioLevels.IfStep, "OBS Studio", "If audio level", "Checks how loud an OBS audio input is right now, like your mic. True runs when it is louder than the level (or quieter, if you pick that), False otherwise. Sets %audioLevel% in dB, where 0 is the loudest and -100 is silence.", [
            new("input", "Audio input", ArgKind.Text, true, "Its name in OBS's audio mixer, like Mic/Aux."),
            new("compare", "Is", ArgKind.Choice, Default: Compare[0], Choices: Compare) { Segmented = true },
            new("level", "Level (dB)", ArgKind.Number, Default: "-20", Help: "0 is the loudest. Talking is often around -20, a quiet room below -50.") { Min = -60, Max = 0 },
        ], StepChildren.ThenElse),
    ];

    public string Kind => AudioLevels.IfStep;
    public string Summary => "Check how loud an OBS audio input is";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "input");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "If audio level";
        var input = ctx.RequireArg(step, "input").Trim();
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
        double db;
        if (levels?.Db(input) is { } now) db = now;
        else if (ctx.Simulated)
        {
            db = AudioLevels.Silence;
            ctx.Activity.Info("recipe", $"{title} in {ctx.Recipe.Name}: no level from OBS for {input} right now, so the practice run counts it as silent.", ctx.RunId);
        }
        else throw new StepException($"{title}: OBS is not sending a level for \"{input}\". Connect OBS on Connections, and check the name matches an input in OBS's audio mixer.");
        ctx.Vars["audioLevel"] = db;
        ctx.Vars["audioInput"] = input;
        var yes = quieter ? db < level : db >= level;
        return await ToolSteps.Branch(yes, step, ctx).ConfigureAwait(false);
    }
}
