using Cuetra.Core.Events;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Viewer group steps: put a viewer in one of your groups, take them out, branch on whether they
/// are in one, list or empty a group. "Viewer" is the one who started the recipe, or any name
/// (a %variable% like %input0% works), so a recipe can sort people automatically: on a sub,
/// a reward, a points total or anything an If can check.
/// </summary>
static class GroupSteps
{
    public static IEnumerable<IStepHandler> All(ViewerGroups? groups) => new IStepHandler[]
    {
        new GroupAddStep(groups), new GroupRemoveStep(groups), new GroupIfStep(groups), new GroupListStep(groups), new GroupClearStep(groups),
    };

    internal static ViewerGroups Need(ViewerGroups? groups, string title) =>
        groups ?? throw new StepException($"{title}: viewer groups are not available here.");

    /// <summary>The group to use. Fails, naming the group, for a missing one or one that fills itself by role.</summary>
    internal static string Group(ViewerGroups groups, Step step, RunContext ctx, string title, bool allowAutomatic = false, bool create = false)
    {
        var name = ctx.RequireArg(step, "group").Trim();
        var g = groups.Find(name);
        if (g is null)
        {
            if (!create) throw new StepException($"{title}: there is no viewer group called {name}. Make it on Viewers > Viewer Groups, or turn on Create the group if it is missing.");
            if (ctx.StatsFrozen) return name;
            groups.Create(name);
            return name;
        }
        if (g.IsEveryone && !allowAutomatic)
            throw new StepException($"{title}: Everyone has every viewer in it, so recipes cannot change it. Use another group, like Regulars.");
        return g.Name;
    }

    /// <summary>
    /// Who the step is about: the name typed (with @ and spaces dropped), or the viewer who
    /// started the recipe. The id is known only for the run's own viewer.
    /// </summary>
    internal static (string Platform, string? UserId, string Login, bool IsRunViewer) Who(Step step, RunContext ctx, string title)
    {
        var platform = ctx.Vars.GetValueOrDefault("platform")?.ToString() is { Length: > 0 } p ? p : "twitch";
        var runLogin = ctx.Vars.GetValueOrDefault("userName")?.ToString() ?? ctx.Vars.GetValueOrDefault("user")?.ToString() ?? "";
        var runId = ctx.Vars.GetValueOrDefault("userId")?.ToString();
        var typed = ctx.OptionalArg(step, "user")?.Trim().TrimStart('@').Trim();
        if (string.IsNullOrEmpty(typed))
        {
            if (string.IsNullOrEmpty(runLogin) && string.IsNullOrEmpty(runId))
                throw new StepException($"{title}: this run has no viewer. Trigger it from chat or an event with a viewer, or type a name in Viewer.");
            return (platform, runId, runLogin.ToLowerInvariant(), true);
        }
        if (IsYouTubeChannelId(typed))
        {
            var sameId = string.Equals(typed, runId, StringComparison.Ordinal);
            return ("youtube", typed, typed, sameId);
        }
        if (typed.Contains(' ')) throw new StepException($"{title}: \"{typed}\" is not one viewer name. Names have no spaces. For a YouTube viewer, use their channel id (it starts with UC).");
        var same = string.Equals(typed, runLogin, StringComparison.OrdinalIgnoreCase);
        return (platform, same ? runId : null, typed.ToLowerInvariant(), same);
    }

    /// <summary>
    /// YouTube channel ids start with UC and are 24 characters. Group steps keep those as YouTube
    /// members even when this run started on another platform, so a recipe can add someone by id.
    /// </summary>
    internal static bool IsYouTubeChannelId(string value)
    {
        if (value.Length != 24 || !value.StartsWith("UC", StringComparison.Ordinal)) return false;
        for (var i = 2; i < value.Length; i++)
            if (!char.IsAsciiLetterOrDigit(value[i]) && value[i] is not '-' and not '_') return false;
        return true;
    }

    /// <summary>The viewer as groups see them: the run's own viewer with their roles, anyone else by name.</summary>
    internal static Actor Actor((string Platform, string? UserId, string Login, bool IsRunViewer) who, RunContext ctx) =>
        who.IsRunViewer && ctx.Event?.Actor is { } a ? a : new Actor(who.Platform, who.UserId ?? "", who.Login, who.Login, Array.Empty<string>());

    internal static void Say(RunContext ctx, string text) =>
        ctx.Activity.Info("groups", (ctx.StatsFrozen ? "[simulated] would have " : "") + text, ctx.RunId, simulated: ctx.Simulated);
}

sealed class GroupAddStep(ViewerGroups? groups) : IStepHandler
{
    public string Kind => "group.add";
    public string Summary => "Put a viewer in one of your groups";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var g = GroupSteps.Need(groups, "Add viewer to group");
        var create = ctx.OptionalArg(step, "create") is { } c && c.Equals("true", StringComparison.OrdinalIgnoreCase);
        var name = GroupSteps.Group(g, step, ctx, "Add viewer to group", create: create);
        var who = GroupSteps.Who(step, ctx, "Add viewer to group");
        bool added;
        if (ctx.StatsFrozen)
        {
            added = !g.HasMember(name, who.Platform, who.UserId, who.Login);
            GroupSteps.Say(ctx, added ? $"added {who.Login} to {name}." : $"left {who.Login} in {name}: already a member.");
        }
        else
        {
            added = g.Add(name, who.Platform, who.UserId, who.Login);
            if (!added) GroupSteps.Say(ctx, $"{who.Login} is already in {name}.");
        }
        ctx.Vars["groupName"] = name;
        ctx.Vars["groupUser"] = who.Login;
        ctx.Vars["added"] = added;
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class GroupRemoveStep(ViewerGroups? groups) : IStepHandler
{
    public string Kind => "group.remove";
    public string Summary => "Take a viewer out of one of your groups";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var g = GroupSteps.Need(groups, "Remove viewer from group");
        var name = GroupSteps.Group(g, step, ctx, "Remove viewer from group");
        var who = GroupSteps.Who(step, ctx, "Remove viewer from group");
        bool removed;
        if (ctx.StatsFrozen)
        {
            removed = g.HasMember(name, who.Platform, who.UserId, who.Login);
            GroupSteps.Say(ctx, removed ? $"taken {who.Login} out of {name}." : $"done nothing: {who.Login} is not in {name}.");
        }
        else
        {
            removed = (who.UserId is { Length: > 0 } id && g.Remove(name, who.Platform, id)) || g.Remove(name, who.Platform, who.Login);
            if (!removed) GroupSteps.Say(ctx, $"{who.Login} was not in {name}.");
        }
        ctx.Vars["groupName"] = name;
        ctx.Vars["groupUser"] = who.Login;
        ctx.Vars["removed"] = removed;
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>An If / else on group membership. Works for role groups too, for the run's own viewer.</summary>
sealed class GroupIfStep(ViewerGroups? groups) : IStepHandler
{
    public string Kind => "group.if";
    public string Summary => "Do something only for viewers in a group";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var g = GroupSteps.Need(groups, "If viewer is in group");
        var name = GroupSteps.Group(g, step, ctx, "If viewer is in group", allowAutomatic: true);
        var who = GroupSteps.Who(step, ctx, "If viewer is in group");
        // The run's own viewer brings their chat badges. Anyone else is checked by the platform's lists and who was added by hand.
        var inGroup = g.IsIn(GroupSteps.Actor(who, ctx), name);
        ctx.Vars["inGroup"] = inGroup;
        ctx.Vars["groupName"] = name;
        ctx.Vars["groupUser"] = who.Login;
        ctx.Activity.Info("recipe", $"{who.Login} is {(inGroup ? "" : "not ")}in {name}", ctx.RunId, simulated: ctx.Simulated);
        var branch = inGroup ? step.Then : step.Else;
        return branch is null ? StepOutcome.Continue : await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
    }
}

sealed class GroupListStep(ViewerGroups? groups) : IStepHandler
{
    public string Kind => "group.list";
    public string Summary => "List the viewers in one of your groups";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var g = GroupSteps.Need(groups, "List group members");
        var name = GroupSteps.Group(g, step, ctx, "List group members");
        var members = g.MembersOf(name);
        ctx.Vars["groupName"] = name;
        ctx.Vars["groupCount"] = members.Count;
        ctx.Vars["groupMembers"] = string.Join(", ", members.Select(m => m.Login));
        for (var i = 0; i < members.Count; i++) ctx.Vars[$"groupMember{i}"] = members[i].Login;
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class GroupClearStep(ViewerGroups? groups) : IStepHandler
{
    public string Kind => "group.clear";
    public string Summary => "Take everyone out of one of your groups";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var g = GroupSteps.Need(groups, "Empty group");
        var name = GroupSteps.Group(g, step, ctx, "Empty group");
        int count;
        if (ctx.StatsFrozen)
        {
            count = g.MembersOf(name).Count;
            GroupSteps.Say(ctx, $"taken all {count} viewer(s) out of {name}.");
        }
        else count = g.Clear(name);
        ctx.Vars["groupName"] = name;
        ctx.Vars["groupCount"] = count;
        return Task.FromResult(StepOutcome.Continue);
    }
}
