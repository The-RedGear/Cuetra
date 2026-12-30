using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Get pronouns: a Twitch viewer's pronouns from alejo.io, like Streamer.bot's Add Pronouns for User.</summary>
public sealed class PronounsStep(Pronouns? pronouns) : IStepHandler
{
    public const string KindName = "pronouns.get";

    public static readonly StepInfo[] Definitions =
    [
        new(KindName, "Twitch", "Get pronouns", "Looks up a Twitch viewer's pronouns, the ones they set at pronouns.alejo.io. Sets %pronouns% like (She/Her), %pronounSubject%, %pronounObject%, %pronounPossessive%, %pronounReflexive% and lower case versions like %pronounSubjectLower%. %userFound% is false when they set none, so you can fall back to their name.", [
            new("user", "Viewer", ArgKind.Text, false, "Their Twitch login, like %targetUser%. Empty is the viewer who started this run."),
            new("prefix", "Variable prefix", ArgKind.Text, false, "Put in front of the variables, so two viewers can be looked up: target gives %target.pronounSubject%."),
        ]),
    ];

    public string Kind => KindName;
    public string Summary => "Look up a viewer's pronouns";
    public IEnumerable<string> Validate(Step step) => [];

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Get pronouns";
        var p = pronouns ?? throw new StepException($"{title}: pronouns cannot be looked up here.");
        var user = ctx.OptionalArg(step, "user")?.Trim().TrimStart('@');
        if (string.IsNullOrEmpty(user)) user = ctx.Vars.GetValueOrDefault("userName")?.ToString() ?? ctx.Vars.GetValueOrDefault("user")?.ToString();
        if (string.IsNullOrWhiteSpace(user)) throw new StepException($"{title}: this run has no viewer. Type a Twitch login in Viewer, like %targetUser%.");
        var prefix = ctx.OptionalArg(step, "prefix")?.Trim() ?? "";
        if (prefix.Length > 0 && !prefix.EndsWith('.')) prefix += ".";
        try
        {
            var (found, at) = await p.ForAsync(user, ctx.CancellationToken).ConfigureAwait(false);
            foreach (var (k, v) in Pronouns.Variables(found, at, prefix)) ctx.Vars[k] = v;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            throw new StepException($"{title}: could not reach pronouns.alejo.io to look up {user}. Try again in a moment. ({ex.Message})");
        }
        return StepOutcome.Continue;
    }
}
