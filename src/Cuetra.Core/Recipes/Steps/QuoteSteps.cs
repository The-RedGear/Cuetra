using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>quote.add, quote.get, quote.delete and quote.count.</summary>
internal sealed class QuoteStep(StepInfo info, QuoteBook? quotes) : IStepHandler
{
    const string Sets = "Sets %quote%, %quoteId%, %quoteGame%, %quoteBy% and %quoteDate%.";

    public static readonly StepInfo[] Definitions =
    [
        new("quote.add", "Giveaways and lists", "Add quote", $"Saves a quote with the next number, the game you are playing and who added it. {Sets}", [
            new("text", "Quote", ArgKind.LongText, true, $"Up to {QuoteBook.MaxLength} characters. %rawInput% is what came after the command.", "%rawInput%"),
            new("game", "Game", ArgKind.Text, false, "Empty leaves it out.", "%game%"),
            new("by", "Added by", ArgKind.Text, false, null, "%userName%")]),
        new("quote.get", "Giveaways and lists", "Get quote", $"Picks a quote by number, at random, or at random among those with some words. {Sets} %quoteFound% is false when none matched.", [
            new("which", "Which", ArgKind.Text, false, "A number, words to look for, or empty for a random quote. %input0% is the first word after the command.", "%input0%")]),
        new("quote.delete", "Giveaways and lists", "Delete quote", "Deletes a quote by number. The other quotes keep their numbers. Sets %quoteDeleted% (false when there was no such quote) and %quote%.", [
            new("number", "Number", ArgKind.Text, true, "Like 12, or %input0%.", "%input0%")]),
        new("quote.count", "Giveaways and lists", "Count quotes", "Sets %quoteCount% to how many quotes are saved.", []),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) => [];

    // A setting left out (a recipe written by hand or by an AI) means its usual value, like %rawInput%.
    static string? Arg(Step step, RunContext ctx, string key, string fallbackVar) =>
        step.Args.ContainsKey(key) ? ctx.OptionalArg(step, key) : ctx.Vars.GetValueOrDefault(fallbackVar)?.ToString();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var book = quotes ?? throw new StepException($"{info.Title}: quotes are not available here.");
        switch (Kind)
        {
            case "quote.add":
            {
                var platform = ctx.Viewer is { } v ? v.Key.Platform : null;
                var quote = book.Add(Arg(step, ctx, "text", "rawInput") ?? "", Unfilled(Arg(step, ctx, "game", "game")), Arg(step, ctx, "by", "userName"), platform, ctx.Runtime.Now, ctx.Simulated);
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would add quote #{quote.Id} (simulated: nothing saved).");
                Fill(ctx, quote);
                break;
            }
            case "quote.get":
            {
                var which = (Arg(step, ctx, "which", "input0") ?? "").Trim().TrimStart('#');
                var quote = which.Length == 0 ? book.Random(ctx.Runtime.Rng)
                    : int.TryParse(which, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? book.Get(id)
                    : book.Search(which, ctx.Runtime.Rng);
                Fill(ctx, quote);
                // A Quote Shown recipe that gets a quote would set itself off again, so it does not count.
                if (quote is not null && !ctx.Simulated && ctx.Event?.Type != "quotes.show-quote") book.Shown(quote);
                break;
            }
            case "quote.delete":
            {
                var text = (Arg(step, ctx, "number", "input0") ?? "").Trim().TrimStart('#');
                if (text.Length == 0) throw new StepException("Delete quote: say which quote, like 12.");
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    throw new StepException($"Delete quote: \"{text}\" is not a quote number.");
                var quote = book.Delete(id, ctx.Simulated);
                if (ctx.Simulated && quote is not null) ToolSteps.Say(ctx, $"Would delete quote #{id} (simulated: nothing changed).");
                ctx.Vars["quoteDeleted"] = quote is not null;
                ctx.Vars["quote"] = quote?.Text ?? "";
                ctx.Vars["quoteId"] = id;
                break;
            }
            case "quote.count":
                break;
        }
        ctx.Vars["quoteCount"] = book.Count;
        return Task.FromResult(StepOutcome.Continue);
    }

    // %game% is empty until a platform says what you are playing. Left as written it would be saved as the game.
    static string? Unfilled(string? value) =>
        value is { Length: > 2 } v && v[0] == '%' && v[^1] == '%' && v[1..^1].All(c => char.IsLetterOrDigit(c) || c is '_' or '.') ? null : value;

    static void Fill(RunContext ctx, Quote? quote)
    {
        ctx.Vars["quoteFound"] = quote is not null;
        ctx.Vars["quote"] = quote?.Text ?? "";
        ctx.Vars["quoteId"] = quote?.Id.ToString(CultureInfo.InvariantCulture) ?? "";
        ctx.Vars["quoteGame"] = quote?.Game ?? "";
        ctx.Vars["quoteBy"] = quote?.AddedBy ?? "";
        ctx.Vars["quoteDate"] = quote?.AddedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    }
}
