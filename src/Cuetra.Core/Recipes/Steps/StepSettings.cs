namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Every step setting can take a %variable%, switches and choices too (the {x} button in the step
/// editor). Text settings are filled in by each step as it reads them. Switches, choices and numbers
/// are filled in here, just before the step runs, and checked: a value that does not fit stops the
/// step with a message naming the setting, what it came out as and what it needs to be.
/// </summary>
public static class StepSettings
{
    static readonly string[] Yes = { "true", "yes", "on", "1" };
    static readonly string[] No = { "false", "no", "off", "0" };

    /// <summary>The step with its switch, choice and number settings filled in. The same step when none use a variable.</summary>
    public static Step Resolve(Step step, RunContext ctx)
    {
        if (!step.Args.Values.Any(v => v.Contains('%')) || Catalog.Step(step.Kind) is not { } info) return step;
        Step? copy = null;
        foreach (var spec in info.Args)
        {
            if (spec.Kind is not (ArgKind.Bool or ArgKind.Choice or ArgKind.Number)) continue;
            if (step.Arg(spec.Name) is not { } raw || !raw.Contains('%')) continue;
            var value = Fill(spec, raw, ctx.Render(raw).Trim(), info.Title);
            copy ??= new Step { Kind = step.Kind, Weight = step.Weight, Enabled = step.Enabled, Then = step.Then, Else = step.Else, Steps = step.Steps, Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
            copy.Args[spec.Name] = value;
        }
        return copy ?? step;
    }

    static string Fill(ArgSpec spec, string raw, string value, string step)
    {
        string Came() => value.Length == 0 ? $"{raw} came out empty"
            : value == raw.Trim() ? $"{raw} is not a variable this recipe has"
            : $"{raw} came out as \"{value}\"";
        switch (spec.Kind)
        {
            case ArgKind.Bool:
                if (Yes.Contains(value, StringComparer.OrdinalIgnoreCase)) return "true";
                if (No.Contains(value, StringComparer.OrdinalIgnoreCase)) return "false";
                throw new StepException($"{step}: {spec.Label}: {Came()}. It needs to be true or false (yes/no, on/off and 1/0 work too).");
            case ArgKind.Choice when spec.Choices is { Count: > 0 } choices:
                return choices.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase))
                    ?? throw new StepException($"{step}: {spec.Label}: {Came()}. It needs to be one of {string.Join(", ", choices)}.");
            case ArgKind.Number:
                if (value.Length == 0 && !spec.Required && !spec.EmptyVariableStops) return value;
                return decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _)
                    ? value
                    : throw new StepException($"{step}: {spec.Label}: {Came()}. It needs to be a number.");
            default:
                return value;
        }
    }
}
