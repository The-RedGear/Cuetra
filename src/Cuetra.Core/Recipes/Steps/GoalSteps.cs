using System.Globalization;
using Cuetra.Core.Goals;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Steps for the Goals page: add, subtract, set, change the target, start, pause, finish, start over and
/// read. Every one sets the %goal...% variables. Simulated runs say what they would do.
/// </summary>
public static class GoalSteps
{
    const string Area = "Goals";
    const string Outputs = "Sets %goalName%, %goalValue%, %goalTarget%, %goalLeft%, %goalPercent%, %goalDisplay% (like 12 / 15 subs), %goalState% and %goalReached%.";

    static ArgSpec Which() => new("goal", "Goal", ArgKind.Goal, Help: "Which goal. Empty uses your only one. Takes a %variable% with its id or name.");
    static ArgSpec Amount(string label, string help) => new("amount", label, ArgKind.Text, true, help, "1");

    public static readonly StepInfo[] Definitions =
    {
        new("goals.add", Area, "Add to goal", "Adds to a goal by hand, like a push-up done or a tip you got outside your platforms. " + Outputs, new[] { Which(), Amount("Amount", "A number, like 5 or %amount%.") }),
        new("goals.subtract", Area, "Take from goal", "Takes away from a goal. It never goes under 0. " + Outputs, new[] { Which(), Amount("Amount", "A number, like 5 or %amount%.") }),
        new("goals.set", Area, "Set goal", "Sets how far a goal is. " + Outputs, new ArgSpec[] { Which(), new("amount", "To", ArgKind.Text, true, "A number, like 0, 250 or %amount%.", "0") }),
        new("goals.target", Area, "Change goal target", "Changes what a goal is going for. A goal that already moved on to a later target gets its first one back when it starts over. " + Outputs,
            new ArgSpec[]
            {
                Which(),
                new("how", "Do", ArgKind.Choice, true, Default: "set to", Choices: new[] { "set to", "raise by", "lower by" }),
                new("amount", "Amount", ArgKind.Text, true, "A number, like 100."),
            }),
        new("goals.start", Area, "Start goal", "Goes on with a paused goal, or starts a finished one over. A running goal keeps going. " + Outputs, new[] { Which() }),
        new("goals.pause", Area, "Pause goal", "Stops counting until Start goal. What comes in meanwhile is not counted later. " + Outputs, new[] { Which() }),
        new("goals.finish", Area, "Finish goal", "Ends a goal now and keeps it in the goal's history. It stays finished until someone starts it. " + Outputs, new[] { Which() }),
        new("goals.reset", Area, "Reset goal", "Starts a goal over at 0 and its first target. What it got to is kept in its history. " + Outputs, new[] { Which() }),
        new("goals.get", Area, "Get goal", "Reads a goal without changing it. " + Outputs + " Any recipe can also read one without this step, like %goals.sub-goal.value%.", new[] { Which() }),
    };

    public static IEnumerable<IStepHandler> All(GoalService? goals) => Definitions.Select(d => (IStepHandler)new Handler(d, goals));

    sealed class Handler(StepInfo info, GoalService? goals) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) => info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name) ?? a.Default))
            .Select(a => $"{info.Title}: fill in {a.Label}.");

        decimal Number(Step step, RunContext ctx)
        {
            var raw = (ctx.OptionalArg(step, "amount") ?? info.Args.First(a => a.Name == "amount").Default ?? "").Trim();
            return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n
                : throw new StepException($"{info.Title}: \"{raw}\" is not a number.");
        }

        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var g = goals ?? throw new StepException($"{info.Title}: goals are not available here. Run it in Cuetra.");
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            try
            {
                var id = g.Resolve(ctx.OptionalArg(step, "goal"));
                var name = g.Get(id)!.Name;
                switch (Kind)
                {
                    case "goals.add": { var n = Number(step, ctx); Do(ctx, $"add {GoalMath.Plain(n)} to {name}", () => g.Add(id, n, true, ctx.Event?.Actor)); break; }
                    case "goals.subtract": { var n = Number(step, ctx); Do(ctx, $"take {GoalMath.Plain(n)} from {name}", () => g.Add(id, -n, true, ctx.Event?.Actor)); break; }
                    case "goals.set": { var n = Number(step, ctx); Do(ctx, $"set {name} to {GoalMath.Plain(n)}", () => g.Set(id, n, true, ctx.Event?.Actor)); break; }
                    case "goals.target":
                    {
                        var n = Number(step, ctx);
                        var how = (ctx.OptionalArg(step, "how") ?? "set to").Trim().ToLowerInvariant();
                        var target = how switch
                        {
                            "set to" => n,
                            "raise by" => g.Get(id)!.Target + n,
                            "lower by" => g.Get(id)!.Target - n,
                            _ => throw new StepException($"{info.Title}: Do is set to, raise by or lower by, not \"{how}\"."),
                        };
                        Do(ctx, $"change the target of {name} to {GoalMath.Plain(target)}", () => g.SetTarget(id, target, true, ctx.Event?.Actor));
                        break;
                    }
                    case "goals.start": Do(ctx, $"start {name}", () => g.Start(id)); break;
                    case "goals.pause": Do(ctx, $"pause {name}", () => g.Pause(id)); break;
                    case "goals.finish": Do(ctx, $"finish {name}", () => g.Finish(id)); break;
                    case "goals.reset": Do(ctx, $"start {name} over", () => g.Reset(id, true, ctx.Event?.Actor)); break;
                }
                foreach (var (k, v) in g.Vars(id)) ctx.Vars[k] = v;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException) { throw new StepException($"{info.Title}: {ex.Message}"); }
            return Task.FromResult(StepOutcome.Continue);
        }

        static void Do(RunContext ctx, string what, Action act)
        {
            if (ctx.StatsFrozen) ctx.Activity.Info("goals", $"[simulated] would {what}. Nothing changed.", ctx.RunId, simulated: true);
            else act();
        }
    }
}
