using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Failed runs, shown where the fix goes: a red dot on the recipe in the list, the failed step
/// outlined in red, and Show step in Activity, which opens the recipe at that step.
/// </summary>
public sealed partial class RecipesViewModel
{
    StepItem? _focusedStep;
    RecipeFailure? _shownFailure;

    /// <summary>The step line the outline selects and scrolls to, for Show step.</summary>
    public StepItem? FocusedStep { get => _focusedStep; set => Set(ref _focusedStep, value); }

    internal RecipeFailure? FailureOf(string recipeId) => _s.Host.Runtime.FailureOf(recipeId);

    /// <summary>The last failure of the recipe open on the right, if it has one.</summary>
    internal RecipeFailure? SelectedFailure => _selected is { } r ? FailureOf(r.Id) : null;

    internal bool IsFailedStep(Step step) =>
        _selected is { } row && FailureOf(row.Id)?.StepIn(row.Recipe) is { } failed && ReferenceEquals(failed, step);

    /// <summary>"Failed at 9:41:07 PM in step 2 (Send message): ..." for tooltips and the status line.</summary>
    internal static string FailureLine(RecipeFailure f)
    {
        var where = f.StepPath is null ? "" : $" in {StepPath.Describe(f.StepPath)}{(f.StepTitle is null ? "" : $" ({f.StepTitle})")}";
        return $"{(f.Simulated ? "Simulated run failed" : "Failed")} at {f.At.ToLocalTime():h:mm:ss tt}{where}: {f.Message}";
    }

    void RefreshFailures()
    {
        foreach (var row in _all) row.RaiseFailure();
        var now = SelectedFailure;
        if (ReferenceEquals(now, _shownFailure)) return;
        _shownFailure = now;
        RebuildStepRows();
    }

    /// <summary>Unfolds the category and folder around a recipe, so the list shows it.</summary>
    void Expand(RecipeRow row)
    {
        if (Rows.Contains(row)) return;
        if (row.Group.Length == 0) _noGroupCollapsed = false;
        else EnsureGroup(row.Group).Collapsed = false;
        if (row.Folder.Length > 0) EnsureFolder(row.Group, row.Folder).Collapsed = false;
        TrySaveGroups();
        Rebuild();
    }

    void RebuildStepRows()
    {
        Steps.Clear();
        if (_selected is not null) AddStepRows(Root(_selected.Recipe), 0);
    }

    /// <summary>
    /// Opens a recipe at the step a failed run stopped at: selects the recipe (clearing the
    /// filter if it hides it), unfolds the If / else and Group lines around the step, and
    /// selects the step. When the recipe changed since and the step is gone, says so.
    /// </summary>
    public void ShowStep(string recipeId, string? path, string? kind)
    {
        var row = _all.FirstOrDefault(r => string.Equals(r.Id, recipeId, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            LastResult = $"There is no recipe {recipeId} any more. It may have been deleted or renamed.";
            return;
        }
        if (!Items.Contains(row)) Filter = "";
        Expand(row);
        Selected = row;
        _shownFailure = SelectedFailure;

        var step = StepPath.Resolve(row.Recipe.Steps, path);
        if (step is null || (kind is not null && !string.Equals(step.Kind, kind, StringComparison.OrdinalIgnoreCase)))
        {
            LastResult = path is null
                ? $"{row.Name} failed before any step ran. {FailureOf(row.Id)?.Message}"
                : $"{row.Name} has changed since that run, so {StepPath.Describe(path)} is a different step now. Run it again to see where it fails.";
            FocusedStep = null;
            return;
        }
        foreach (var (owner, slot) in StepPath.Parents(row.Recipe.Steps, path))
        {
            _foldedSteps.Remove((owner, ""));
            _foldedSteps.Remove((owner, slot));
            owner.Collapsed = false;   // opens a folded group for this look; saved with the next change
        }
        RebuildStepRows();
        FocusedStep = Steps.FirstOrDefault(s => ReferenceEquals(s.Step, step));
        LastResult = FailureOf(row.Id) is { } f && f.StepIn(row.Recipe) == step
            ? $"{row.Name}: {FailureLine(f)}"
            : $"{row.Name}: this is {StepPath.Describe(path)}, where that run failed.";
    }
}
