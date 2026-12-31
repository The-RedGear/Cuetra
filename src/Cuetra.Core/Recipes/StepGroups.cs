namespace Cuetra.Core.Recipes;

/// <summary>
/// Moves steps in and out of Group steps. A group runs its steps exactly as if they sat in the list
/// without it, so these only change how the list looks: the run order of the steps stays the same,
/// except for Move into, which puts the step at the start or end of the group next to it.
/// </summary>
public static class StepGroups
{
    /// <summary>Puts one step in a new, unnamed group, in the step's place.</summary>
    public static Step Wrap(List<Step> list, Step step)
    {
        var at = Index(list, step);
        var group = new Step { Kind = "group", Enabled = true, Steps = new() { step }, Node = step.Node };
        step.Node = null;
        list[at] = group;
        return group;
    }

    /// <summary>Takes the steps out of a group and puts them where the group was, in order. A group that was off turns its steps off.</summary>
    public static void Ungroup(List<Step> list, Step group)
    {
        if (group.Kind != "group") throw new InvalidOperationException("Only a Group step can be ungrouped.");
        var at = Index(list, group);
        var inside = group.Steps ?? new();
        foreach (var s in inside)
        {
            if (!group.Enabled) s.Enabled = false;
            s.Node = null;
        }
        list.RemoveAt(at);
        list.InsertRange(at, inside);
    }

    /// <summary>Moves a step from the list into the group beside it: at the end of the group above, or the start of the group below.</summary>
    public static void MoveInto(List<Step> list, Step step, Step group, bool atEnd)
    {
        if (group.Kind != "group") throw new InvalidOperationException("Steps can only be moved into a Group step.");
        if (ReferenceEquals(step, group)) throw new InvalidOperationException("A group cannot go inside itself.");
        list.RemoveAt(Index(list, step));
        group.Steps ??= new();
        step.Node = null;
        if (atEnd) group.Steps.Add(step); else group.Steps.Insert(0, step);
    }

    /// <summary>Takes a step out of the group that holds it and puts it right after that group.</summary>
    public static void TakeOut(List<Step> root, Step step)
    {
        var holder = HolderOf(root, step) ?? throw new InvalidOperationException("That step is not inside a group.");
        holder.Group.Steps!.Remove(step);
        step.Node = null;
        holder.List.Insert(holder.List.IndexOf(holder.Group) + 1, step);
    }

    /// <summary>The group whose steps are this list, and the list that group sits in. Null when the list is not a group's.</summary>
    public static (Step Group, List<Step> List)? Holder(List<Step> root, List<Step> inside)
    {
        foreach (var s in root)
        {
            if (s.Kind == "group" && ReferenceEquals(s.Steps, inside)) return (s, root);
            foreach (var kids in new[] { s.Then, s.Else, s.Steps })
                if (kids is not null && Holder(kids, inside) is { } found) return found;
        }
        return null;
    }

    static (Step Group, List<Step> List)? HolderOf(List<Step> root, Step step)
    {
        foreach (var s in root)
        {
            if (s.Kind == "group" && s.Steps is { } inside && inside.Any(x => ReferenceEquals(x, step))) return (s, root);
            foreach (var kids in new[] { s.Then, s.Else, s.Steps })
                if (kids is not null && HolderOf(kids, step) is { } found) return found;
        }
        return null;
    }

    static int Index(List<Step> list, Step step)
    {
        var at = list.FindIndex(s => ReferenceEquals(s, step));
        return at >= 0 ? at : throw new InvalidOperationException("That step is not in this list any more.");
    }
}
