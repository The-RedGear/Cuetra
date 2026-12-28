using System.Globalization;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>While, Repeat and For each share this: run the inside steps, honor Break loop and Continue loop, keep a safety limit.</summary>
static class Loops
{
    public const int DefaultLimit = 100, MaxLimit = 10000;

    internal static int Limit(RunContext ctx, Step step, string title)
    {
        var text = ctx.OptionalArg(step, "limit")?.Trim();
        if (string.IsNullOrEmpty(text)) return DefaultLimit;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 1 || n > MaxLimit)
            throw new StepException($"{title}: the most times to go round must be a whole number from 1 to {MaxLimit}, not \"{text}\".");
        return n;
    }

    /// <summary>
    /// Inside another loop, puts back the outer loop's %loopIndex% and %loopCount% when this one ends, so the
    /// outer loop's steps after it still see their own count. A loop on its own leaves its last count.
    /// </summary>
    internal static async Task<StepOutcome> Nested(RunContext ctx, Func<Task<StepOutcome>> loop)
    {
        if (ctx.LoopDepth == 0) return await loop().ConfigureAwait(false);
        var index = ctx.Vars.GetValueOrDefault("loopIndex");
        var count = ctx.Vars.GetValueOrDefault("loopCount");
        try { return await loop().ConfigureAwait(false); }
        finally { ctx.Vars["loopIndex"] = index; ctx.Vars["loopCount"] = count; }
    }

    /// <summary>One time round. Returns false when the loop should end (Break loop), and passes Stop up.</summary>
    internal static async Task<(bool Again, StepOutcome Outcome)> Round(Step step, RunContext ctx, int index)
    {
        ctx.Vars["loopIndex"] = index;
        ctx.Vars["loopCount"] = index + 1;
        if (step.Steps is not { Count: > 0 } inside) return (true, StepOutcome.Continue);
        ctx.LoopDepth++;
        try
        {
            var outcome = await ctx.Runtime.ExecuteStepsAsync(inside, ctx).ConfigureAwait(false);
            return outcome switch
            {
                StepOutcome.Stop => (false, StepOutcome.Stop),
                StepOutcome.BreakLoop => (false, StepOutcome.Continue),
                _ => (true, StepOutcome.Continue),
            };
        }
        finally { ctx.LoopDepth--; }
    }
}

/// <summary>while: runs the inside steps again and again while a condition (like If / else) is true, up to a limit.</summary>
sealed class WhileStep : IStepHandler
{
    public string Kind => "while";
    public string Summary => "Repeat steps while something is true";
    public IEnumerable<string> Validate(Step step) => new IfStep().Validate(step);

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => Loops.Nested(ctx, () => Loop(step, ctx));

    async Task<StepOutcome> Loop(Step step, RunContext ctx)
    {
        const string title = "While";
        var limit = Loops.Limit(ctx, step, title);
        for (var i = 0; ; i++)
        {
            // The condition is filled in again each time, so a variable the steps change is seen.
            var left = ctx.Render(step.Arg("left"));
            var right = ctx.Render(step.Arg("right"));
            if (!IfStep.Evaluate(left, step.Arg("op")!, right)) return StepOutcome.Continue;
            if (i >= limit)
                throw new StepException($"{title}: \"{left}\" {step.Arg("op")} \"{right}\" was still true after {limit} times round, so Cuetra stopped the loop. Check that a step inside changes it, or raise the limit.");
            var (again, outcome) = await Loops.Round(step, ctx, i).ConfigureAwait(false);
            if (!again) return outcome;
        }
    }
}

/// <summary>repeat: runs the inside steps a number of times.</summary>
sealed class RepeatStep : IStepHandler
{
    public string Kind => "repeat";
    public string Summary => "Repeat steps a number of times";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "times");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => Loops.Nested(ctx, () => Loop(step, ctx));

    async Task<StepOutcome> Loop(Step step, RunContext ctx)
    {
        var text = ctx.RequireArg(step, "times").Trim();
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var times) || times < 0 || times > Loops.MaxLimit)
            throw new StepException($"Repeat: times must be a whole number from 0 to {Loops.MaxLimit}, not \"{text}\".");
        for (var i = 0; i < times; i++)
        {
            var (again, outcome) = await Loops.Round(step, ctx, i).ConfigureAwait(false);
            if (!again) return outcome;
        }
        return StepOutcome.Continue;
    }
}

/// <summary>foreach: runs the inside steps once for each entry of a list, with the entry in %item%.</summary>
sealed class ForEachStep : IStepHandler
{
    public string Kind => "foreach";
    public string Summary => "Repeat steps for each entry in a list";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "items");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => Loops.Nested(ctx, () => Loop(step, ctx));

    async Task<StepOutcome> Loop(Step step, RunContext ctx)
    {
        var raw = ctx.RequireArg(step, "items");
        var by = ctx.OptionalArg(step, "separator") ?? "";
        var items = (by.Length > 0 ? raw.Split(by) : raw.Split('\n', ',')).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var name = (ctx.OptionalArg(step, "name") ?? "").Trim().Trim('%');
        if (name.Length == 0) name = "item";
        var limit = Loops.Limit(ctx, step, "For each");
        if (items.Count > limit)
            throw new StepException($"For each: the list has {items.Count} entries, more than the limit of {limit}. Raise the limit if that is expected.");
        ctx.Vars[name + "Total"] = items.Count;
        for (var i = 0; i < items.Count; i++)
        {
            ctx.Vars[name] = items[i];
            var (again, outcome) = await Loops.Round(step, ctx, i).ConfigureAwait(false);
            if (!again) return outcome;
        }
        return StepOutcome.Continue;
    }
}

/// <summary>loop.break and loop.continue: leave the nearest loop, or go to its next time round.</summary>
sealed class LoopJumpStep(bool leave) : IStepHandler
{
    public string Kind => leave ? "loop.break" : "loop.continue";
    public string Summary => leave ? "Leave the loop" : "Go to the next time round";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (ctx.LoopDepth == 0)
            throw new StepException($"{(leave ? "Break loop" : "Continue loop")} only works inside While, Repeat or For each. To end the whole recipe, use Stop.");
        return Task.FromResult(leave ? StepOutcome.BreakLoop : StepOutcome.NextLoop);
    }
}

/// <summary>
/// switch: compares one value with the Case steps inside it and runs the first that matches,
/// or the Case marked Otherwise. Steps inside a Switch that are not cases are not allowed.
/// </summary>
sealed class SwitchStep : IStepHandler
{
    public string Kind => "switch";
    public string Summary => "Run the case that matches a value";
    public IEnumerable<string> Validate(Step step)
    {
        if (step.Arg("value") is null) yield return "missing 'value'.";
        foreach (var inner in step.Steps ?? new())
            if (inner.Kind != "case") yield return $"only Case steps go inside a Switch, not '{inner.Kind}'.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var value = ctx.Render(step.Arg("value")).Trim();
        var cases = (step.Steps ?? new()).Where(s => s.Enabled).ToList();
        if (cases.FirstOrDefault(c => c.Kind != "case") is { } stray)
            throw new StepException($"Switch: only Case steps go inside a Switch. Move the {stray.Kind} step into a Case.");
        Step? chosen = null;
        foreach (var c in cases)
        {
            if (KitSteps.Bool(ctx, c, "otherwise", false)) continue;
            var values = ctx.Render(c.Arg("values")).Split(',', '\n').Select(v => v.Trim()).Where(v => v.Length > 0);
            if (values.Any(v => IfStep.Evaluate(value, "equals", v))) { chosen = c; break; }
        }
        chosen ??= cases.FirstOrDefault(c => KitSteps.Bool(ctx, c, "otherwise", false));
        ctx.Vars["switchMatched"] = chosen is not null;
        ctx.Activity.Info("recipe", chosen is null ? $"switch \"{value}\": no case matched" : $"switch \"{value}\": case {(KitSteps.Bool(ctx, chosen, "otherwise", false) ? "otherwise" : chosen.Arg("values"))}", ctx.RunId, simulated: ctx.Simulated);
        if (chosen?.Steps is not { Count: > 0 } run) return StepOutcome.Continue;
        ctx.StepsRun++;
        return await ctx.Runtime.ExecuteStepsAsync(run, ctx).ConfigureAwait(false);
    }
}

/// <summary>case: one branch of a Switch. On its own it is an error, so a misplaced case is not silently skipped.</summary>
sealed class CaseStep : IStepHandler
{
    public string Kind => "case";
    public string Summary => "One case of a Switch";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) =>
        throw new StepException("Case only works inside a Switch. Drag it into one.");
}
