using System.Globalization;
using Cuetra.Core.Events;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// event.fire: fires a custom event by name. Every recipe with a Custom event trigger for that name
/// starts, with this run's variables plus any values the step adds.
/// </summary>
public sealed class CustomEventStep(EventBus? bus) : IStepHandler
{
    public const string Source = "custom";
    public const string Type = "custom";
    public const string NameKey = "eventName";

    /// <summary>How many custom events may set each other off in a row, so a recipe that fires its own event stops.</summary>
    public const int MaxChain = 8;
    internal const string ChainKey = "customEventChain";

    public string Kind => "event.fire";
    public string Summary => "Fire a custom event";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "name");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Fire custom event";
        if (bus is null) throw new StepException($"{title}: events are not available here.");
        var name = ctx.RequireArg(step, "name").Trim();
        if (name.Length == 0) throw new StepException($"{title}: type the event's name.");
        var chain = ctx.Event?.Data.GetValueOrDefault(ChainKey) is { } c && int.TryParse(c.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        if (chain >= MaxChain)
            throw new StepException($"{title}: \"{name}\" was not fired, because {MaxChain} custom events already set each other off in a row. Check for a recipe that fires the event it listens to.");

        var data = KitSteps.Bool(ctx, step, "pass", true)
            ? new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (ctx.OptionalArg(step, "values") ?? "").Split('\n'))
        {
            var text = line.Trim();
            if (text.Length == 0) continue;
            var eq = text.IndexOf('=');
            if (eq <= 0) throw new StepException($"{title}: \"{text}\" needs a name and a value, like score=10.");
            data[text[..eq].Trim().Trim('%')] = text[(eq + 1)..].Trim();
        }
        data[NameKey] = name;
        data[ChainKey] = chain + 1;

        await bus.PublishAsync(new ShowEvent
        {
            Source = Source, Type = Type, Actor = ctx.Event?.Actor, Channel = ctx.Event?.Channel, Simulated = ctx.Simulated, Practice = ctx.Practice, Data = data,
        }, ctx.CancellationToken).ConfigureAwait(false);
        ToolSteps.Say(ctx, $"Fired custom event \"{name}\".");
        return StepOutcome.Continue;
    }
}
