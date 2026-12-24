using Cuetra.Core.Timers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Where the subathon steps find the subathon. The host sets Engine once the subathon exists.</summary>
public sealed class SubathonControl
{
    public Subathon? Engine { get; set; }
}

/// <summary>
/// Steps that run a subathon from a recipe: start, pause, add time, end, happy hour, change a rule
/// and read it. Each one has a Subathon setting for which one; empty means the only one there is.
/// Every one sets the %subathon...% variables. Simulated runs say what they would do.
/// </summary>
public static class SubathonSteps
{
    const string Area = "Subathon";

    static readonly string Outputs = "Sets %subathonName%, %subathonDisplay%, %subathonLeft% (seconds), %subathonState%, %subathonEndsAt% and %subathonTotalAdded%.";

    /// <summary>Which subathon. Every step has it first.</summary>
    static ArgSpec Which() => new("subathon", "Subathon", ArgKind.Subathon, Help: "Which subathon timer. Empty uses your only one. Takes a %variable% with its id or name.");

    public static readonly StepInfo[] Definitions =
    {
        new("subathon.start", Area, "Start subathon", "Starts a subathon at its starting length, or resumes it when paused. One that is running keeps going. " + Outputs, new[] { Which() }),
        new("subathon.pause", Area, "Pause subathon", "Pauses or resumes a subathon. While paused, subs and bits still add time. " + Outputs, new ArgSpec[]
        {
            Which(),
            new("action", "Do", ArgKind.Choice, Default: "pause", Choices: new[] { "pause", "resume", "toggle" }),
        }),
        new("subathon.add", Area, "Add time to subathon", "Adds time, or takes it away with a minus like -5m. The cap applies. Sets %subathonAdded% (seconds, after the cap) too. " + Outputs, new ArgSpec[]
        {
            Which(),
            new("amount", "Amount", ArgKind.Text, true, "Like 5m, 90, 1:30 or -10m. Use %variables%, like %rawInput%."),
            new("reason", "Shown as", ArgKind.Text, Default: "Added by a recipe", Help: "In the recent list and %subathonReason%, like %user% won the wheel."),
            new("happy", "Happy hour counts", ArgKind.Bool, Default: "false", Help: "On: during happy hour, time added is multiplied."),
        }),
        new("subathon.end", Area, "End subathon", "Ends a subathon now: the time left goes to zero and Subathon ended fires. " + Outputs, new[] { Which() }),
        new("subathon.happy", Area, "Happy hour", "Starts happy hour on a subathon for some minutes, or ends it with 0. " + Outputs, new ArgSpec[]
        {
            Which(),
            new("minutes", "Minutes", ArgKind.Number, Default: "30", Help: "0 ends happy hour.") { Min = 0, Max = 1440, Step = 5, SliderTo = 120 },
            new("multiplier", "Time added x", ArgKind.Text, Help: "Like 2 or 1.5. Empty keeps the subathon's own multiplier."),
        }),
        new("subathon.rule", Area, "Set subathon rule", "Changes how much time something adds, like making Tier 1 subs worth 10 minutes for the rest of the stream. Saved like a change in the subathon's window. " + Outputs, new ArgSpec[]
        {
            Which(),
            new("rule", "Rule", ArgKind.Choice, true, Default: "tier1", Choices: Subathon.RuleNames),
            new("time", "Time", ArgKind.Text, true, "Like 5:00 or 10m. 0 turns the rule off. bits is per 100 bits, raid is per viewer."),
        }),
        new("subathon.get", Area, "Get subathon", "Reads a subathon without changing it. " + Outputs + " Also %subathonId%, %subathonRunning%, %subathonElapsed% (seconds), %subathonElapsedDisplay%, %subathonHappyHour% and %subathonHappyLeft%.", new[] { Which() }),
    };

    public static IEnumerable<IStepHandler> All(SubathonControl? control) => Definitions.Select(d => (IStepHandler)new Handler(d, control));

    sealed class Handler(StepInfo info, SubathonControl? control) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) => info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name)))
            .Select(a => $"{info.Title}: fill in {a.Label}.");

        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var sub = control?.Engine ?? throw new StepException($"{info.Title}: subathons are not available here. Run it in Cuetra.");
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            string id;
            try { id = sub.Resolve(ctx.OptionalArg(step, "subathon")); }
            catch (InvalidOperationException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            var name = sub.Timer(id)?.Name ?? id;
            try
            {
                switch (Kind)
                {
                    case "subathon.start": Do(ctx, $"start {name}", () => sub.Start(id)); break;
                    case "subathon.pause":
                        var action = (ctx.OptionalArg(step, "action") ?? "pause").Trim().ToLowerInvariant();
                        if (action is not ("pause" or "resume" or "toggle")) throw new StepException($"{info.Title}: Do is pause, resume or toggle, not \"{action}\".");
                        Need(sub, id, info.Title);
                        if (action == "toggle") action = sub.Timer(id)!.State == TimerState.Running ? "pause" : "resume";
                        Do(ctx, $"{action} {name}", () => { if (action == "pause") sub.Pause(id); else sub.Resume(id); });
                        break;
                    case "subathon.add":
                        var raw = ctx.RequireArg(step, "amount");
                        var amount = TimerChangeStep.Duration(raw, info.Title, signed: true);
                        var reason = ctx.OptionalArg(step, "reason") is { Length: > 0 } r ? r.Trim() : "Added by a recipe";
                        var happy = bool.TryParse(ctx.OptionalArg(step, "happy"), out var h) && h;
                        Need(sub, id, info.Title);
                        if (ctx.Simulated) { Simulated(ctx, $"add {raw.Trim()} to {name} ({reason})"); ctx.Vars["subathonAdded"] = (long)amount.TotalSeconds; }
                        else ctx.Vars["subathonAdded"] = (long)sub.Add(id, amount, reason, happy).Real.TotalSeconds;
                        break;
                    case "subathon.end": Need(sub, id, info.Title); Do(ctx, $"end {name}", () => sub.End(id)); break;
                    case "subathon.happy":
                        var minutesRaw = ctx.OptionalArg(step, "minutes") ?? "30";
                        if (!int.TryParse(minutesRaw.Trim(), out var minutes) || minutes is < 0 or > 1440)
                            throw new StepException($"{info.Title}: Minutes is a whole number from 0 to 1440, not \"{minutesRaw}\".");
                        var multRaw = ctx.OptionalArg(step, "multiplier")?.Trim().TrimStart('x', 'X');
                        decimal? mult = null;
                        if (!string.IsNullOrEmpty(multRaw))
                            mult = decimal.TryParse(multRaw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var m) && m is > 0 and <= 10 ? m
                                : throw new StepException($"{info.Title}: Time added x is a number from 0.1 to 10, like 2, not \"{multRaw}\".");
                        Do(ctx, minutes > 0 ? $"start happy hour on {name} for {minutes} min" : $"end happy hour on {name}", () =>
                        {
                            if (mult is { } x) { var s = sub.Settings(id); s.HappyMultiplier = x; sub.Save(id, s); }
                            sub.SetHappyHour(id, minutes);
                        });
                        break;
                    case "subathon.rule":
                        var rule = ctx.RequireArg(step, "rule").Trim().ToLowerInvariant();
                        if (!Subathon.RuleNames.Contains(rule)) throw new StepException($"{info.Title}: there is no rule called \"{rule}\". Use one of: {string.Join(", ", Subathon.RuleNames)}.");
                        var time = TimerChangeStep.Duration(ctx.RequireArg(step, "time"), info.Title, signed: false);
                        Do(ctx, $"set {rule} on {name} to {TimerSnapshot.Format(time)}", () => sub.SetRule(id, rule, (int)time.TotalSeconds));
                        break;
                    case "subathon.get": break;
                }
            }
            catch (InvalidOperationException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            catch (ArgumentException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            foreach (var (k, v) in sub.Vars(id)) ctx.Vars[k] = v;
            return Task.FromResult(StepOutcome.Continue);
        }

        static void Need(Subathon sub, string id, string title)
        {
            if (sub.Timer(id) is not { State: TimerState.Running or TimerState.Paused } )
                throw new StepException($"{title}: {sub.Timer(id)?.Name ?? id} is not running. Start it first with Start subathon or on Triggers > Timers.");
        }

        static void Do(RunContext ctx, string what, Action act)
        {
            if (ctx.Simulated) Simulated(ctx, what);
            else act();
        }

        static void Simulated(RunContext ctx, string what) =>
            ctx.Activity.Info("subathon", $"[simulated] would {what}. Nothing changed.", ctx.RunId, simulated: true);
    }
}
