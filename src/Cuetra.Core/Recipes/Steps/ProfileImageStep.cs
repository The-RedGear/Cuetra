namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Looks up a viewer's profile picture on Twitch, YouTube or Kick and sets %profileImage%.
/// A missing viewer, or a platform that has no picture, leaves the variable empty and the recipe keeps going.
/// </summary>
internal sealed class ProfileImageStep(TwitchControl? twitch, PlatformControl? youtube, PlatformControl? kick) : IStepHandler
{
    public const string KindName = "viewer.profile-image";

    public static readonly StepInfo Definition = new(
        KindName, "Viewers", "Get profile image",
        "Looks up a viewer's profile picture on Twitch, YouTube or Kick. Leave Viewer and Platform empty to use whoever started the recipe. Sets %profileImage% to the picture's web address. If there is no such viewer, or the platform has no picture, %profileImage% is empty and the recipe keeps going.",
        [
            new("user", "Viewer", ArgKind.Text, Help: "Their name, or an id. Empty uses whoever started the recipe (%userName%). %targetUser% is the name after a command."),
            new("platform", "Platform", ArgKind.Choice, Help: "Twitch, YouTube or Kick. Empty uses the platform that started the recipe.", Choices: new[] { "twitch", "youtube", "kick" }),
        ]);

    public string Kind => KindName;
    public string Summary => Definition.Description;

    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var user = Resolve(ctx, step, "user", "userName", "user");
        var platform = Resolve(ctx, step, "platform", "platform").ToLowerInvariant();
        ctx.Vars["profileImage"] = "";

        if (user.Length == 0)
        {
            ctx.Activity.Info("recipe", "Get profile image: no viewer was given, and this recipe was not started by a viewer. %profileImage% is empty.", ctx.RunId, simulated: ctx.Simulated);
            return StepOutcome.Continue;
        }
        if (platform.Length == 0)
        {
            ctx.Activity.Info("recipe", "Get profile image: no platform was given, and this recipe was not started from Twitch, YouTube or Kick. %profileImage% is empty.", ctx.RunId, simulated: ctx.Simulated);
            return StepOutcome.Continue;
        }
        if (platform is not ("twitch" or "youtube" or "kick"))
            throw new StepException($"Get profile image: Platform must be twitch, youtube or kick, not \"{platform}\".");

        // Simulations look the picture up too: it only reads a web address, and a test run with a real
        // viewer's name should show their picture the way a live one does.
        var (control, signIn) = platform switch
        {
            "youtube" => ((PlatformControl?)youtube, "sign in to YouTube on Connections > YouTube first."),
            "kick" => (kick, "connect Kick on Connections > Kick first."),
            _ => (twitch, "sign in with Twitch on Connections > Twitch first."),
        };
        if (control?.Execute is not { } execute)
        {
            if (!ctx.Simulated) throw new StepException($"Get profile image: {signIn}");
            ctx.Activity.Info("recipe", $"Get profile image: could not look up {user}'s picture in this simulation: {signIn} %profileImage% is empty.", ctx.RunId, simulated: true);
            return StepOutcome.Continue;
        }

        var args = new Dictionary<string, string> { ["user"] = user, ["platform"] = platform };
        // A simulated viewer has a made-up id (sim-name), so the name is what finds them.
        if (SameViewer(ctx, user) && ctx.Vars.GetValueOrDefault("userId")?.ToString() is { Length: > 0 } id && !id.StartsWith(Simulation.IdPrefix, StringComparison.Ordinal))
            args["userId"] = id;

        var produced = await execute(KindName, args, ctx.CancellationToken).ConfigureAwait(false);
        var image = produced.GetValueOrDefault("profileImage") ?? "";
        ctx.Vars["profileImage"] = image;
        if (image.Length == 0)
            ctx.Activity.Info("recipe", $"Get profile image: {platform} has no picture for {user}. %profileImage% is empty.", ctx.RunId, simulated: ctx.Simulated);
        return StepOutcome.Continue;
    }

    static string Resolve(RunContext ctx, Step step, string name, params string[] fallbacks)
    {
        var raw = ctx.OptionalArg(step, name)?.Trim().TrimStart('@');
        if (!string.IsNullOrEmpty(raw) && !(raw.StartsWith('%') && raw.EndsWith('%'))) return raw;
        foreach (var key in fallbacks)
            if (ctx.Vars.GetValueOrDefault(key)?.ToString() is { Length: > 0 } value)
                return value.Trim().TrimStart('@');
        return "";
    }

    static bool SameViewer(RunContext ctx, string user)
    {
        foreach (var key in new[] { "userId", "userName", "user", "displayName" })
        {
            var value = ctx.Vars.GetValueOrDefault(key)?.ToString()?.Trim().TrimStart('@');
            if (!string.IsNullOrEmpty(value) && string.Equals(value, user, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
