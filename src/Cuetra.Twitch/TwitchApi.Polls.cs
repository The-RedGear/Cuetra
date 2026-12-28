using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;

namespace Cuetra.Twitch;

/// <summary>Reads polls and predictions for the Polls and predictions page, and explains why Twitch would not start one.</summary>
public sealed partial class TwitchApi
{
    async Task<TwitchPoll?> ITwitchPolls.LatestPollAsync(PollKind kind, CancellationToken ct)
    {
        var me = await AllowedAsync(kind == PollKind.Poll ? "twitch.poll-get" : "twitch.prediction-get", ct).ConfigureAwait(false);
        return await ReadLatestAsync(kind, me, ct).ConfigureAwait(false);
    }

    async Task<TwitchPoll?> ReadLatestAsync(PollKind kind, TwitchAccount me, CancellationToken ct)
    {
        var poll = kind == PollKind.Poll;
        var item = First(await Send(HttpMethod.Get, $"{(poll ? "polls" : "predictions")}?broadcaster_id={Uri.EscapeDataString(me.UserId)}&first=1", null, ct).ConfigureAwait(false));
        if (item.ValueKind != JsonValueKind.Object) return null;
        var options = Array(item, poll ? "choices" : "outcomes")
            .Select(o => new TwitchPollOption(Str(o, "id"), Str(o, "title"), Num(o, poll ? "votes" : "channel_points"), poll ? 0 : Num(o, "users"))).ToList();
        // Twitch gives the start and the length, not the moment it closes.
        DateTimeOffset? closes = DateTimeOffset.TryParse(Str(item, poll ? "started_at" : "created_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)
            && Num(item, poll ? "duration" : "prediction_window") is > 0 and var seconds ? start.AddSeconds(seconds) : null;
        return new TwitchPoll(kind, Str(item, "id"), Str(item, "title"), Str(item, "status").ToLowerInvariant(), options, closes, Str(item, "winning_outcome_id"));
    }

    /// <summary>
    /// Starts a poll or prediction. Twitch runs one of each at a time; when it says no, this looks for
    /// the one in the way and names it, since Twitch's own reason does not.
    /// </summary>
    async Task<JsonElement> StartAsync(PollKind kind, object body, TwitchAccount me, CancellationToken ct)
    {
        var (path, word) = kind == PollKind.Poll ? ("polls", "poll") : ("predictions", "prediction");
        try { return First(await Send(HttpMethod.Post, path, body, ct).ConfigureAwait(false)); }
        catch (StepException)
        {
            TwitchPoll? running = null;
            try { running = await ReadLatestAsync(kind, me, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is StepException or HttpRequestException or JsonException) { }   // the first refusal is the one to report
            if (running is not { IsRunning: true }) throw;
            var finish = kind == PollKind.Poll ? "End or cancel it first" : "Pick its winner or cancel it first";
            throw new StepException($"Start {word}: the {word} \"{running.Title}\" is already running, and Twitch runs one at a time. {finish}, then start this one.");
        }
    }

    /// <summary>Twitch answers 403 here when the channel is not an Affiliate or Partner. Null for any other call.</summary>
    static string? PollsRefused(HttpMethod method, string path, TwitchAccount me, string reason)
    {
        var what = path.StartsWith("polls", StringComparison.Ordinal) ? "polls" : path.StartsWith("predictions", StringComparison.Ordinal) ? "predictions" : null;
        if (what is null || method == HttpMethod.Patch || me.BroadcasterType is "affiliate" or "partner") return null;
        return $"Twitch only lets Affiliate and Partner channels run {what}, and it says {me.ShownName} is not one yet. Twitch's reason: {reason}";
    }
}
