using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>discord.send: posts a message to a channel through a webhook saved on Connections > Discord.</summary>
sealed class DiscordStep(DiscordWebhooks? hooks) : IStepHandler
{
    public string Kind => "discord.send";
    internal DiscordWebhooks? Hooks => hooks;
    public string Summary => "Post to Discord";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "webhook", "message");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Post to Discord";
        if (hooks is null) throw new StepException($"{title}: Discord is not available here.");
        var name = ctx.RequireArg(step, "webhook").Trim();
        var message = ctx.RequireArg(step, "message");
        var username = ctx.OptionalArg(step, "username");
        var avatar = ctx.OptionalArg(step, "avatar");
        var pings = KitSteps.Bool(ctx, step, "pings", false);
        if (hooks.Find(name) is null)
            throw new StepException(hooks.All.Count == 0
                ? $"{title}: there is no webhook called \"{name}\". Add one on Connections > Discord."
                : $"{title}: there is no webhook called \"{name}\". Saved ones: {string.Join(", ", hooks.All.Select(h => h.Name))}.");
        if (message.Length > DiscordWebhooks.LongestMessage)
            throw new StepException($"{title}: Discord takes at most {DiscordWebhooks.LongestMessage} characters, and this message has {message.Length}.");
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would post to {name} (simulated: nothing was posted): {message}");
            return StepOutcome.Continue;
        }
        try { await hooks.SendAsync(name, message, username, avatar, pings, ctx.CancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ToolSteps.Say(ctx, $"Posted to {name} on Discord.");
        return StepOutcome.Continue;
    }
}
