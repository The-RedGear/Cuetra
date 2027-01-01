using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// How steps are drawn and duplicated, from Settings > Recipes: the default color of Comment steps,
/// the color of steps that are turned off, and where Duplicate puts the copy. Read each time, so a
/// change in Settings shows as soon as the step list redraws.
/// </summary>
public sealed class StepLooks(Func<string?> commentColor, Func<string?> disabledColor, Func<bool> duplicateAtEnd)
{
    /// <summary>Out of the box: comments in the usual text color, turned-off steps faded, copies right after the original.</summary>
    public static readonly StepLooks Plain = new(() => null, () => null, () => false);

    public string? CommentColor => Appearance.NormalizeHex(commentColor());
    public string? DisabledColor => Appearance.NormalizeHex(disabledColor());
    public bool DuplicateAtEnd => duplicateAtEnd();

    /// <summary>
    /// The color a step's text is drawn in, or null for the usual one. A step that is off takes the
    /// turned-off color when there is one; a Comment takes its own color, else the default comment color.
    /// </summary>
    public string? TextColor(Step? step, bool enabled)
    {
        if (!enabled && DisabledColor is { } off) return off;
        if (step is { Kind: "comment" }) return Appearance.NormalizeHex(step.Arg("color")) ?? CommentColor;
        return null;
    }

    /// <summary>A step that is off fades, unless it has the turned-off color instead.</summary>
    public bool Fades(bool enabled) => !enabled && DisabledColor is null;

    /// <summary>The turned-off color also colors the step's name, so the whole line reads as off.</summary>
    public bool ColorsTitle(bool enabled) => !enabled && DisabledColor is not null;
}

public sealed partial class RecipesViewModel
{
    /// <summary>Set by the shell from Settings > Recipes.</summary>
    public StepLooks StepLook { get; set; } = StepLooks.Plain;

    /// <summary>Settings > Recipes changed a step color: draw the list and the node view again.</summary>
    public void RestyleSteps() => RefreshSteps();

    /// <summary>
    /// Duplicate on steps: the copies go right after the last picked step, or at the end of its list,
    /// as Settings > Recipes says. Copies are deep, with their own node spots cleared.
    /// </summary>
    string? DuplicateSteps(IReadOnlyList<object> rows)
    {
        var picked = rows.OfType<StepItem>().Where(i => i.Step is not null).ToList();
        if (picked.Count == 0) return null;
        if (Selected is not { } row) throw new InvalidOperationException("Pick a recipe first, then duplicate its steps.");
        var copies = Clip.Read(Clip.Write("step", picked.Select(i => (object)i.Step!)))!.As<Step>();
        Walk(copies, s => { s.Node = null; s.Id = null; });
        var last = picked[^1];
        var atEnd = StepLook.DuplicateAtEnd;
        ChangeSelected(_ =>
        {
            var list = last.Parent;
            var index = atEnd ? list.Count : list.IndexOf(last.Step!) + 1;
            list.InsertRange(Math.Clamp(index, 0, list.Count), copies);
        });
        var what = picked.Count == 1 ? picked[0].Title : Clip.Count(picked.Count, "step", "steps");
        return atEnd ? $"Duplicated {what} at the end of {row.Name}'s list." : $"Duplicated {what}.";
    }
}
