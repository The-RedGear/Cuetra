using System.Globalization;

namespace Cuetra.Core.Recipes.Steps;

internal sealed class UtilitySteps : IStepHandler
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static readonly UtilitySteps[] All =
    {
        new("text.upper", "Uppercase", "text", a => a[0].ToUpperInvariant()),
        new("text.lower", "Lowercase", "text", a => a[0].ToLowerInvariant()),
        new("text.trim", "Trim surrounding spaces", "text", a => a[0].Trim()),
        new("text.length", "Count text characters", "text", a => new StringInfo(a[0]).LengthInTextElements.ToString(Invariant)),
        new("text.replace", "Replace matching text", "text find replacement", Replace),
        new("math.add", "Add", (x,y) => x+y),
        new("math.subtract", "Subtract", (x,y) => x-y),
        new("math.multiply", "Multiply", (x,y) => x*y),
        new("math.divide", "Divide", (x,y) => x/y),
        new("math.mod", "Remainder", (x,y) => x%y),
        new("math.min", "Smaller number", Math.Min),
        new("math.max", "Larger number", Math.Max),
        new("math.round", "Round to nearest integer", "value", a => Format(Math.Round(Number(a[0]), MidpointRounding.AwayFromZero))),
        new("math.abs", "Absolute value", "value", a => Format(Math.Abs(Number(a[0])))),
        new("random.integer", "Random whole number including both limits", "min max", Roll),
        new("variable.default", "Use fallback for blank text", "value fallback", a => string.IsNullOrWhiteSpace(a[0]) ? a[1] : a[0]),
        new("variable.append", "Append to run variable", "value", a => a[0]),
        new("variable.increment", "Change run variable by amount", "amount", a => a[0]),
    };

    readonly Func<string[], string> compute;
    public StepInfo Info { get; }
    public string Kind => Info.Kind;
    public string Summary => Info.Title;

    UtilitySteps(string kind, string title, Func<decimal, decimal, decimal> operation)
        : this(kind, title, "left right", a => Format(operation(Number(a[0]), Number(a[1])))) { }

    UtilitySteps(string kind, string title, string fields, Func<string[], string> operation)
    {
        compute = operation;
        var category = Invariant.TextInfo.ToTitleCase(kind.Split('.')[0]);
        var args = fields.Split(' ').Select(f => new ArgSpec(f, Invariant.TextInfo.ToTitleCase(f), ArgKind.Text, f != "replacement"))
            .Append(new ArgSpec("into", "Save as", ArgKind.Text, true, "Run variable name without percent signs."));
        Info = new(kind, category == "Variable" ? "Variables" : category, title, title + ". Saves the result for this run.", args.ToArray());
    }

    static string Format(decimal n) => n.ToString("0.############################", Invariant);
    static decimal Number(string s) => decimal.TryParse(s, NumberStyles.Float, Invariant, out var n)
        ? n : throw new StepException("Enter a number using a decimal point.");

    static string Roll(string[] a)
    {
        if (!int.TryParse(a[0], NumberStyles.Integer, Invariant, out var min) ||
            !int.TryParse(a[1], NumberStyles.Integer, Invariant, out var max) || min > max)
            throw new StepException("Enter whole numbers with min no greater than max.");
        return Random.Shared.NextInt64(min, (long)max + 1).ToString(Invariant);
    }

    static string Replace(string[] a)
    {
        if (a[1].Length == 0) throw new StepException("Enter text to find.");
        return a[0].Replace(a[1], a[2], StringComparison.Ordinal);
    }

    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, Info.Args.Where(f => f.Required).Select(f => f.Name).ToArray());

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = ctx.RequireArg(step, "into").Trim();
        if (name.Length == 0) throw new StepException("Choose a run variable to save into.");
        var args = Info.Args.SkipLast(1).Select(f => f.Required ? ctx.RequireArg(step, f.Name) : ctx.OptionalArg(step, f.Name) ?? "").ToArray();
        var old = Convert.ToString(ctx.Vars.GetValueOrDefault(name), Invariant);
        try
        {
            ctx.Vars[name] = Kind switch
            {
                "variable.append" => old + args[0],
                "variable.increment" => Format((string.IsNullOrEmpty(old) ? 0 : Number(old)) + Number(args[0])),
                _ => compute(args)
            };
        }
        catch (DivideByZeroException) { throw new StepException("Cannot divide by zero."); }
        catch (OverflowException) { throw new StepException("Result is too large."); }
        return Task.FromResult(StepOutcome.Continue);
    }
}
