namespace Cuetra.Presentation;

/// <summary>
/// A category or folder line in a list that folds. Lists are rebuilt when one folds, so the window uses
/// FoldKey to find the same line again and animate it (its arrow turns, the lines under it settle in).
/// </summary>
public interface IFoldRow
{
    bool IsCollapsed { get; }

    /// <summary>The same for a category or folder across rebuilds: its name, and its category's for a folder.</summary>
    string FoldKey { get; }
}
