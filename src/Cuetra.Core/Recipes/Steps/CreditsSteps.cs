using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>credits.reset, credits.add, credits.get and credits.roll.</summary>
internal sealed class CreditsStep(StepInfo info, CreditsService? credits, AlertOverlay? overlay) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new("credits.reset", "Credits", "Reset credits", "Empties the credits and starts counting again. They also clear by themselves when you go live, unless that is turned off in the Credits widget.", []),
        new("credits.add", "Credits", "Add to credits", "Puts a name in a credits section. A built-in section like Cheers adds to that one; any other name makes a section of its own, like Thanks or Artists.", [
            new("section", "Section", ArgKind.Text, true, "Like Thanks, Artists or Cheers.", "Thanks"),
            new("name", "Name", ArgKind.Text, true, null, "%user%"),
            new("amount", "Amount", ArgKind.Text, false, "Adds to what they already have, like bits. Empty or 0 just lists the name.", "")]),
        new("credits.get", "Credits", "Get credits", "Puts a section's names in %credits% (with amounts, like Bo (500 bits)) and how many in %creditsCount%. Empty section: every section, one line each.", [
            new("section", "Section", ArgKind.Text, false, "Like Subscribers, Cheers or Chat. Empty for all.", ""),
            new("separator", "Between names", ArgKind.Text, false, "What goes between names. Default a comma and a space; \\n puts one name a line, for a Set text step.", "")]),
        new("credits.roll", "Credits", "Roll credits", "Starts the rolling credits from the top on every browser source showing /credits.", []),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var book = credits ?? throw new StepException($"{info.Title}: credits are not available here.");
        switch (Kind)
        {
            case "credits.reset":
                if (ctx.Simulated) ToolSteps.Say(ctx, "Would clear the credits (simulated: nothing changed).");
                else book.Reset("by recipe " + ctx.Recipe.Name);
                break;
            case "credits.add":
            {
                var section = ctx.OptionalArg(step, "section")?.Trim() ?? "";
                var name = ctx.OptionalArg(step, "name")?.Trim() ?? "";
                if (section.Length == 0) throw new StepException("Add to credits: say which section, like Thanks.");
                if (name.Length == 0) throw new StepException("Add to credits: there is no name. Check the name and the variables it uses.");
                var amountText = ctx.OptionalArg(step, "amount")?.Trim() ?? "";
                long amount = 0;
                if (amountText.Length > 0 && !long.TryParse(amountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount))
                    throw new StepException($"Add to credits: \"{amountText}\" is not a whole number.");
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would add {name} to the {section} credits (simulated: nothing saved).");
                else book.Add(section, name, amount, ctx.Viewer?.Key.Platform);
                break;
            }
            case "credits.get":
            {
                var section = ctx.OptionalArg(step, "section")?.Trim() ?? "";
                var sep = ctx.OptionalArg(step, "separator") is { Length: > 0 } given ? given.Replace("\\n", "\n") : ", ";
                if (section.Length == 0)
                {
                    var all = book.Sections();
                    ctx.Vars["credits"] = string.Join("\n", all.Select(s => $"{s.Title}: {Names(s.Entries, s.AmountWord, sep)}"));
                    ctx.Vars["creditsCount"] = all.Sum(s => s.Entries.Count);
                }
                else
                {
                    var key = CreditsService.KeyFor(section);
                    var word = CreditsService.BuiltIn.FirstOrDefault(b => b.Key == key).AmountWord;
                    var names = book.Section(section);
                    ctx.Vars["credits"] = Names(names, word, sep);
                    ctx.Vars["creditsCount"] = names.Count;
                }
                break;
            }
            case "credits.roll":
                if (overlay is null) throw new StepException("Roll credits: the browser alerts server is not running.");
                if (ctx.Simulated) ToolSteps.Say(ctx, "Would roll the credits on browser sources (simulated).");
                else overlay.RollCredits();
                break;
        }
        return Task.FromResult(StepOutcome.Continue);
    }

    static string Names(IEnumerable<CreditEntry> entries, string? word, string sep) =>
        string.Join(sep, entries.Select(e => word is not null && e.Amount > 0 ? $"{e.Name} ({e.Amount.ToString("N0", CultureInfo.InvariantCulture)} {word})" : e.Name));
}
