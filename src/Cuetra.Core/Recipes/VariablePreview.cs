using Cuetra.Core.Templating;

namespace Cuetra.Core.Recipes;

/// <summary>What a piece of text became, and which variables it used.</summary>
/// <param name="Used">Each known name once, in the order written, with the value it got.</param>
/// <param name="Unknown">Names Cuetra does not know, each once, without percent signs.</param>
public sealed record PreviewResult(string Text, IReadOnlyList<(string Name, string Value)> Used, IReadOnlyList<string> Unknown);

/// <summary>
/// Fills in %variables% the way a run would, without running anything: for Help's Try it box. The run
/// is the one Simulate would start from the trigger (the same sample viewer, Tester, and the same sample
/// values), and %global.x%, %viewer.x% and counters read what they hold right now. Nothing is sent or saved.
/// </summary>
public static class VariablePreview
{
    public static PreviewResult Render(RecipeRuntime runtime, Trigger trigger, string? text, string? typed = null)
    {
        var ev = Simulation.EventFor(trigger);
        // A chat message or command: what the viewer typed, so %message%, %rawInput% and %input0% have something.
        if (!string.IsNullOrWhiteSpace(typed) && ev.Type == Events.EventTypes.ChatMessage) ev = ev with { Text = typed.Trim() };
        var vars = TriggerMatcher.BuildVars(ev, trigger);
        var run = new RunContext("preview", new Recipe { Name = "Try it" }, ev, vars, simulated: true, 0, runtime, CancellationToken.None);
        var used = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = Template.Render(text, name =>
        {
            var found = run.Lookup(name);
            if (found.Found && seen.Add(name)) used.Add(($"%{name}%", Template.Format(found.Value)));
            return found;
        }, out var missing);
        return new PreviewResult(result, used, missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }
}
