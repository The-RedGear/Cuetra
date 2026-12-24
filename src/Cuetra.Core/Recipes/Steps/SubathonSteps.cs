using Cuetra.Core.Timers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Where the subathon steps find the subathon. The host sets Engine once the subathon exists.</summary>
public sealed class SubathonControl
{
    public Subathon? Engine { get; set; }
}

/// <summary>
/// Steps that run the subathon from a recipe: start, pause, add time, end, happy hour, change a rule
/// and read it. Every one sets the %subathon...% variables. Simulated runs say what they would do.
/// </summary>
public static class SubathonSteps
{
    const string Area = "Subathon";

    static readonly string Outputs = "Sets %subathonDisplay%, %subathonLeft% (seconds), %subathonState%, %subathonEndsAt% and %subathonTotalAdded%.";

    public static readonly StepInfo[] Definitions =
    {
        new("subathon.start", Area, "Start subathon", "Starts the subathon at its starting length, or resumes it when paused. One that is running keeps going. " + Outputs, Array.Empty<ArgSpec>()),
        new("subathon.pause", Area, "Pause subathon", "Pauses or resumes the subathon. While paused, subs and bits still add time. " + Outputs, new ArgSpec[]
        {
            new("action", "Do", ArgKind.Choice, Default: "pause", Choices: new[] { "pause", "resume", "toggle" }),
        }),
        new("subathon.add", Area, "Add time to subathon", "Adds time, or takes it away with a minus like -5m. The cap applies. Sets %subathonAdded% (seconds, after the cap) too. " + Outputs, new ArgSpec[]
        {
            new("amount", "Amount", ArgKind.Text, true, "Like 5m, 90, 1:30 or -10m. Use %variables%, like %rawInput%."),
            new("reason", "Shown as", ArgKind.Text, Default: "Added by a recipe", Help: "In the recent list and %subathonReason%, like %user% won the wheel."),
            new("happy", "Happy hour counts", ArgKind.Bool, Default: "false", Help: "On: during happy hour, time added is multiplied."),
        }),
        new("subathon.end", Area, "End subathon", "Ends the subathon now: the time left goes to zero and Subathon ended fires. " + Outputs, Array.Empty<ArgSpec>()),
        new("subathon.happy", Area, "Happy hour", "Starts happy hour for some minutes, or ends it with 0. " + Outputs, new ArgSpec[]
        {
            new("minutes", "Minutes", ArgKind.Number, Default: "30", Help: "0 ends happy hour.") { Min = 0, Max = 1440, Step = 5, SliderTo = 120 },
            new("multiplier", "Time added x", ArgKind.Text, Help: "Like 2 or 1.5. Empty keeps the multiplier on the Subathon page."),
        }),
        new("subathon.rule", Area, "Set subathon rule", "Changes how much time something adds, like making Tier 1 subs worth 10 minutes for the rest of the stream. Saved like a change on the Subathon page. " + Outputs, new ArgSpec[]
        {
            new("rule", "Rule", ArgKind.Choice, true, Default: "tier1", Choices: Subathon.RuleNames),
            new("time", "Time", ArgKind.Text, true, "Like 5:00 or 10m. 0 turns the rule off. bits is per 100 bits, raid is per viewer."),
        }),
        new("subathon.get", Area, "Get subathon", "Reads the subathon without changing it. " + Outputs + " Also %subathonRunning%, %subathonElapsed% (seconds), %subathonElapsedDisplay%, %subathonHappyHour% and %subathonHappyLeft%.", Array.Empty<ArgSpec>()),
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
            var sub = control?.Engine ?? throw new StepException($"{info.Title}: the subathon is not available here. Run it in Cuetra.");
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            try
            {
                switch (Kind)
                {
                    case "subathon.start": Do(ctx, "start the subathon", () => { if (sub.Timer?.State == TimerState.Paused) sub.Resume(); else sub.Start(); }); break;
                    case "subathon.pause":
                        var action = (ctx.OptionalArg(step, "action") ?? "pause").Trim().ToLowerInvariant();
                        if (action is not ("pause" or "resume" or "toggle")) throw new StepException($"{info.Title}: Do is pause, resume or toggle, not \"{action}\".");
                        Need(sub, info.Title);
                        if (action == "toggle") action = sub.Timer!.State == TimerState.Running ? "pause" : "resume";
                        Do(ctx, action + " the subathon", () => { if (action == "pause") sub.Pause(); else sub.Resume(); });
                        break;
                    case "subathon.add":
                        var raw = ctx.RequireArg(step, "amount");
                        var amount = TimerChangeStep.Duration(raw, info.Title, signed: true);
                        var reason = ctx.OptionalArg(step, "reason") is { Length: > 0 } r ? r.Trim() : "Added by a recipe";
                        var happy = bool.TryParse(ctx.OptionalArg(step, "happy"), out var h) && h;
                        Need(sub, info.Title);
                        if (ctx.Simulated) { Simulated(ctx, $"add {raw.Trim()} to the subathon ({reason})"); ctx.Vars["subathonAdded"] = (long)amount.TotalSeconds; }
                        else ctx.Vars["subathonAdded"] = (long)sub.Add(amount, reason, happy).Real.TotalSeconds;
                        break;
                    case "subathon.end": Need(sub, info.Title); Do(ctx, "end the subathon", () => sub.End()); break;
                    case "subathon.happy":
                        var minutesRaw = ctx.OptionalArg(step, "minutes") ?? "30";
                        if (!int.TryParse(minutesRaw.Trim(), out var minutes) || minutes is < 0 or > 1440)
                            throw new StepException($"{info.Title}: Minutes is a whole number from 0 to 1440, not \"{minutesRaw}\".");
                        var multRaw = ctx.OptionalArg(step, "multiplier")?.Trim().TrimStart('x', 'X');
                        decimal? mult = null;
                        if (!string.IsNullOrEmpty(multRaw))
                            mult = decimal.TryParse(multRaw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var m) && m is > 0 and <= 10 ? m
                                : throw new StepException($"{info.Title}: Time added x is a number from 0.1 to 10, like 2, not \"{multRaw}\".");
                        Do(ctx, minutes > 0 ? $"start happy hour for {minutes} min" : "end happy hour", () =>
                        {
                            if (mult is { } x) { var s = sub.Settings; s.HappyMultiplier = x; sub.Save(s); }
                            sub.SetHappyHour(minutes);
                        });
                        break;
                    case "subathon.rule":
                        var rule = ctx.RequireArg(step, "rule").Trim().ToLowerInvariant();
                        if (!Subathon.RuleNames.Contains(rule)) throw new StepException($"{info.Title}: there is no rule called \"{rule}\". Use one of: {string.Join(", ", Subathon.RuleNames)}.");
                        var time = TimerChangeStep.Duration(ctx.RequireArg(step, "time"), info.Title, signed: false);
                        Do(ctx, $"set {rule} to {TimerSnapshot.Format(time)}", () => sub.SetRule(rule, (int)time.TotalSeconds));
                        break;
                    case "subathon.get": break;
                }
            }
            catch (InvalidOperationException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            catch (ArgumentException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            foreach (var (k, v) in sub.Vars()) ctx.Vars[k] = v;
            return Task.FromResult(StepOutcome.Continue);
        }

        static void Need(Subathon sub, string title)
        {
            if (sub.Timer is not { State: TimerState.Running or TimerState.Paused })
                throw new StepException($"{title}: the subathon is not running. Start it first with Start subathon or on the Subathon page.");
        }

        static void Do(RunContext ctx, string what, Action act)
        {
            if (ctx.Simulated) Simulated(ctx, what);
            else act();
        }

        static void Simulated(RunContext ctx, string what) =>
            ctx.Activity.Info("subathon", $"[simulated] would {what}. The subathon did not change.", ctx.RunId, simulated: true);
    }
}
