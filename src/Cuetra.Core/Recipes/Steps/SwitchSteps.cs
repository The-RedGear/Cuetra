using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Steps that turn recipes, triggers, commands and queues on and off, or check them.</summary>
static class SwitchSteps
{
    internal static ShowSwitches Need(ShowSwitches? s, string title) =>
        s ?? throw new StepException($"{title} needs Cuetra's recipe list, which this run does not have.");

    internal static string Word(bool on) => on ? "on" : "off";

    internal static IEnumerable<IStepHandler> All(ShowSwitches? s) => new IStepHandler[]
    {
        new RecipeStateStep(s), new RecipeGroupStateStep(s), new TriggerStateStep(s), new CommandStateStep(s, group: false),
        new CommandStateStep(s, group: true), new QueueStateStep(), new RecipeIfStep(s), new CommandIfStep(s), new QueueIfStep(), new SetStateStep(s), new StateIfStep(s),
    };

    internal static Task<StepOutcome> Done(RunContext ctx, string text)
    {
        ToolSteps.Say(ctx, ctx.Simulated ? $"Would turn {text} (simulated: nothing changed)." : $"Turned {text}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class RecipeStateStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "recipe.state";
    public string Summary => "Turn a recipe on or off";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Turn recipe on or off";
        var s = SwitchSteps.Need(switches, title);
        var recipe = s.FindRecipe(ctx.RequireArg(step, "recipe"), title);
        var on = s.SetRecipe(recipe, ShowSwitches.Wanted(ctx.OptionalArg(step, "turn"), title), ctx.Simulated);
        ctx.Vars["recipeEnabled"] = on;
        return SwitchSteps.Done(ctx, $"{SwitchSteps.Word(on)} the recipe {recipe.Name}");
    }
}

sealed class RecipeGroupStateStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "recipe.group.state";
    public string Summary => "Turn a recipe group on or off";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Turn recipe group on or off";
        var group = ctx.RequireArg(step, "group");
        var (count, on) = SwitchSteps.Need(switches, title).SetRecipeGroup(group, ShowSwitches.Wanted(ctx.OptionalArg(step, "turn"), title), ctx.Simulated, title);
        ctx.Vars["recipeCount"] = count;
        return SwitchSteps.Done(ctx, $"{SwitchSteps.Word(on > 0)} the {count} recipe{(count == 1 ? "" : "s")} in {group.Trim()}");
    }
}

sealed class TriggerStateStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "trigger.state";
    public string Summary => "Turn a trigger on or off";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe", "trigger");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Turn trigger on or off";
        var s = SwitchSteps.Need(switches, title);
        var recipe = s.FindRecipe(ctx.RequireArg(step, "recipe"), title);
        var (trigger, on) = s.SetTrigger(recipe, ctx.RequireArg(step, "trigger"), ShowSwitches.Wanted(ctx.OptionalArg(step, "turn"), title), ctx.Simulated, title);
        ctx.Vars["triggerEnabled"] = on;
        var what = trigger.Kind == TriggerKind.Command && trigger.Command is { } c ? c : trigger.Name ?? trigger.Kind.ToString();
        return SwitchSteps.Done(ctx, $"{SwitchSteps.Word(on)} the {what} trigger of {recipe.Name}");
    }
}

sealed class CommandStateStep(ShowSwitches? switches, bool group) : IStepHandler
{
    public string Kind => group ? "command.group.state" : "command.state";
    public string Summary => group ? "Turn a command group on or off" : "Turn a command on or off";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, group ? "group" : "command");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = group ? "Turn command group on or off" : "Turn command on or off";
        var name = ctx.RequireArg(step, group ? "group" : "command").Trim();
        var (count, on) = SwitchSteps.Need(switches, title).SetCommands(
            group ? ShowSwitches.CommandGroup(name) : ShowSwitches.Command(name), ShowSwitches.Wanted(ctx.OptionalArg(step, "turn"), title), ctx.Simulated,
            group ? $"{title}: no commands are in the group \"{name}\"." : $"{title}: there is no command {name}. Write it as it is typed in chat, like !hello.");
        ctx.Vars["commandEnabled"] = on > 0;
        ctx.Vars["commandCount"] = count;
        return SwitchSteps.Done(ctx, group ? $"{SwitchSteps.Word(on > 0)} the {count} command{(count == 1 ? "" : "s")} in {name}" : $"{SwitchSteps.Word(on > 0)} {name}");
    }
}

sealed class QueueStateStep : IStepHandler
{
    public string Kind => "queue.state";
    public string Summary => "Pause or resume a queue";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "queue");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Pause or resume queue";
        var queue = ctx.RequireArg(step, "queue").Trim();
        var known = ctx.Runtime.QueueDefinitions.Select(q => q.Name).Concat(ctx.Runtime.Recipes.Select(r => r.Queue)).Append("default");
        if (!known.Contains(queue, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"{title}: there is no queue \"{queue}\". Check its name on the Queues page.");
        queue = known.First(q => string.Equals(q, queue, StringComparison.OrdinalIgnoreCase));
        var action = (ctx.OptionalArg(step, "action") ?? "pause").Trim().ToLowerInvariant();
        var pause = action switch
        {
            "pause" or "" => true,
            "resume" => false,
            "toggle" => !ctx.Runtime.IsPaused(queue),
            _ => throw new StepException($"{title}: action must be pause, resume or toggle, not \"{action}\"."),
        };
        if (!ctx.Simulated)
        {
            if (pause) ctx.Runtime.PauseQueue(queue);
            else ctx.Runtime.ResumeQueue(queue);
        }
        ctx.Vars["queuePaused"] = pause;
        ToolSteps.Say(ctx, ctx.Simulated ? $"Would {(pause ? "pause" : "resume")} the queue {queue} (simulated: nothing changed)." : $"{(pause ? "Paused" : "Resumed")} the queue {queue}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class RecipeIfStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "recipe.if";
    public string Summary => "If a recipe is on";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var recipe = SwitchSteps.Need(switches, "If recipe is on").FindRecipe(ctx.RequireArg(step, "recipe"), "If recipe is on");
        ctx.Vars["recipeEnabled"] = recipe.Enabled;
        return ToolSteps.Branch(recipe.Enabled, step, ctx);
    }
}

sealed class CommandIfStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "command.if";
    public string Summary => "If a command is on";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "command");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "If command is on";
        var command = ctx.RequireArg(step, "command").Trim();
        var on = SwitchSteps.Need(switches, title).CommandIsOn(command)
            ?? throw new StepException($"{title}: there is no command {command}. Write it as it is typed in chat, like !hello.");
        ctx.Vars["commandEnabled"] = on;
        return ToolSteps.Branch(on, step, ctx);
    }
}

/// <summary>state.set: moves a switch, cycle, hold or momentary recipe to a state and runs that state's steps, inside this run.</summary>
sealed class SetStateStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "state.set";
    public string Summary => "Set a recipe's state";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Set state";
        var recipe = SwitchSteps.Need(switches, title).FindRecipe(ctx.RequireArg(step, "recipe"), title);
        if (!RecipeStates.HasStates(recipe))
            throw new StepException($"{title}: {recipe.Name} is a normal recipe with no states. Use Run recipe, or make it a switch or cycle recipe.");
        var to = ctx.OptionalArg(step, "to")?.Trim() is { Length: > 0 } t ? t : RecipeStates.DefaultDoes(recipe.Type);
        await ctx.Runtime.RunInlineAsync(recipe.Id, ctx, to).ConfigureAwait(false);
        return StepOutcome.Continue;
    }
}

/// <summary>state.if: branches on the state a recipe with states is in.</summary>
sealed class StateIfStep(ShowSwitches? switches) : IStepHandler
{
    public string Kind => "state.if";
    public string Summary => "If a recipe is in a state";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe", "state");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "If state";
        var recipe = SwitchSteps.Need(switches, title).FindRecipe(ctx.RequireArg(step, "recipe"), title);
        if (!RecipeStates.HasStates(recipe))
            throw new StepException($"{title}: {recipe.Name} is a normal recipe, so it has no state. Use If recipe is on to check its switch on the Recipes page.");
        if (!RecipeStates.RemembersState(recipe.Type))
            throw new StepException($"{title}: {recipe.Name} is a {RecipeStates.Title(recipe.Type).ToLowerInvariant()} recipe, which does not stay in a state between runs.");
        var want = ctx.RequireArg(step, "state").Trim();
        if (!recipe.States!.Any(s => s.Name.Equals(want, StringComparison.OrdinalIgnoreCase)))
            throw new StepException($"{title}: {recipe.Name} has no state \"{want}\". Its states are {string.Join(", ", recipe.States!.Select(s => s.Name))}.");
        var now = ctx.Runtime.StateBook.NameOf(recipe) ?? "";
        ctx.Vars["recipeState"] = now;
        return ToolSteps.Branch(now.Equals(want, StringComparison.OrdinalIgnoreCase), step, ctx);
    }
}

sealed class QueueIfStep : IStepHandler
{
    public string Kind => "queue.if";
    public string Summary => "If a queue is paused";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "queue");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var paused = ctx.Runtime.IsPaused(ctx.RequireArg(step, "queue").Trim());
        ctx.Vars["queuePaused"] = paused;
        return ToolSteps.Branch(paused, step, ctx);
    }
}
