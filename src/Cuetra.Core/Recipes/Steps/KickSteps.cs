namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Kick look-up steps: your channel, a viewer's info, and random people who have chatted.
/// Definitions live here; Cuetra.Kick does the talking through ShowHost.Kick. Chat reply is
/// chat.send with Reply to the viewer. Viewer groups reuse group.add, group.remove and group.if.
/// </summary>
internal sealed class KickStep(StepInfo info, PlatformControl? control) : IStepHandler
{
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);
    static ArgSpec Choice(string key, string label, string def, params string[] choices) =>
        new(key, label, ArgKind.Choice, true, null, def, choices);
    static ArgSpec Number(string key, string label, string def, string help) => new(key, label, ArgKind.Number, true, help, def);
    static readonly ArgSpec KickUser = Text("user", "Viewer", help: "Their Kick name. %userName% is whoever started this recipe, %targetUser% the name after a command.", def: "%userName%");

    public static readonly StepInfo[] Definitions =
    {
        new("kick.broadcaster", "Kick", "Get my channel info", "Your own Kick account. Sets %broadcastUser%, %broadcastUserName%, %broadcastUserId%, %broadcastUserProfileImage%, %broadcastDescription%, %broadcastTitle%, %broadcastGame%, %isLive%, %viewerCount% and %subscriberCount%.", []),
        new("kick.random-viewers", "Kick", "Pick random viewers", "Picks viewers at random from everyone who has chatted in Kick since Cuetra connected (not you). Kick has no chatters list in its official API, so lurkers who have not spoken are left out. Sets %randomUsers% (names, comma separated), %randomUserCount%, and %randomUser0%, %randomUserName0%, %randomUserId0% one by one.",
            [Number("count", "How many", "1", "1 to 100. Fewer come back when fewer people have chatted.")]),
        new("kick.user-info", "Kick", "Get viewer info", "Sets %targetUser%, %targetUserName%, %targetUserId%, %targetDescription%, %targetProfileImage%, their channel's %targetGame%, %targetGameId%, %targetTitle% and %targetTags%. Kick's official API does not say whether they follow, mod, VIP or subscribe, listed in %targetNotChecked%.",
            [KickUser, Choice("by", "Look up by", "name", "name", "id")]),
    };

    public string Kind => info.Kind;
    public string Summary => info.Description;

    public IEnumerable<string> Validate(Step step) =>
        BuiltInSteps.Need(step, info.Args.Where(a => a.Required && a.Default is null).Select(a => a.Name).ToArray());

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var args = new Dictionary<string, string>();
        foreach (var spec in info.Args)
        {
            var raw = ctx.OptionalArg(step, spec.Name);
            if (string.IsNullOrWhiteSpace(raw) && spec.Default is { } def && step.Arg(spec.Name) is null) raw = ctx.Render(def);
            raw = raw?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                if (spec.Required) throw new StepException($"{info.Title}: {spec.Label} is empty. Fill it in, or check the variable it uses.");
                continue;
            }
            if (spec.Choices is { } choices && !choices.Contains(raw, StringComparer.OrdinalIgnoreCase))
                throw new StepException($"{info.Title}: {spec.Label} must be one of {string.Join(", ", choices)}.");
            if (spec.Kind == ArgKind.Number && !long.TryParse(raw, out _))
                throw new StepException($"{info.Title}: {spec.Label} must be a whole number, not \"{raw}\".");
            args[spec.Name] = spec.Choices is null ? raw : raw.ToLowerInvariant();
        }
        if (Kind == "kick.random-viewers" && long.Parse(args["count"]) is < 1 or > 100)
            throw new StepException("Pick random viewers: How many must be from 1 to 100.");
        if (ctx.Simulated) return StepOutcome.Continue;

        var execute = control?.Execute ?? throw new StepException($"{info.Title}: connect Kick on Connections > Kick first.");
        var produced = await execute(Kind, args, ctx.CancellationToken);
        foreach (var (name, value) in produced) ctx.Vars[name] = value;
        return StepOutcome.Continue;
    }
}
