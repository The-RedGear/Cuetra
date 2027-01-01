using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Twitch;

/// <summary>
/// Start raid and Cancel raid through Helix, and the Raid Start and Raid Cancelled triggers they fire.
/// https://dev.twitch.tv/docs/api/reference/#start-a-raid (read 31 December 2026). Twitch's EventSub has
/// no event for a raid that is starting or was cancelled (channel.raid only says when it went out), so
/// these fire when Cuetra starts or cancels the raid: a Start raid or Cancel raid step, or /raid and
/// /unraid typed in Cuetra's Chat window. A raid started on Twitch's own site does not fire them.
/// </summary>
public sealed partial class TwitchApi
{
    /// <summary>Raid Start and Raid Cancelled, for the show's event bus. Set by the integration.</summary>
    public Action<ShowEvent>? RaidChanged { get; set; }

    /// <summary>Twitch waits up to 90 seconds before the raid goes; after this a cancel no longer names who it was for.</summary>
    static readonly TimeSpan RaidPendingFor = TimeSpan.FromMinutes(5);

    sealed record PendingRaid(TwitchUser To, int Viewers, DateTimeOffset At);
    PendingRaid? _raid;
    readonly object _raidGate = new();

    async Task<IReadOnlyDictionary<string, string>> RaidAsync(string kind, Dictionary<string, string> a, TwitchAccount me, string id, CancellationToken ct)
    {
        if (kind == "twitch.raid")
        {
            var to = await FindUser(a["channel"], ct).ConfigureAwait(false);
            await Send(HttpMethod.Post, $"raids?from_broadcaster_id={id}&to_broadcaster_id={Uri.EscapeDataString(to.Id)}", null, ct).ConfigureAwait(false);
            var viewers = await ViewersAsync(id, ct).ConfigureAwait(false);
            lock (_raidGate) _raid = new PendingRaid(to, viewers, DateTimeOffset.UtcNow);
            RaidChanged?.Invoke(RaidEvent("raid.start", me, to, viewers));
            return new Dictionary<string, string> { ["raidTarget"] = to.DisplayName };
        }

        await Send(HttpMethod.Delete, $"raids?broadcaster_id={id}", null, ct).ConfigureAwait(false);
        PendingRaid? was;
        lock (_raidGate) { was = _raid; _raid = null; }
        if (was is not null && DateTimeOffset.UtcNow - was.At > RaidPendingFor) was = null;
        RaidChanged?.Invoke(RaidEvent("raid.cancelled", me, was?.To, was?.Viewers));
        return Nothing;
    }

    /// <summary>The raid went out (EventSub's channel.raid), so a later cancel is not for it.</summary>
    public void RaidWentOut()
    {
        lock (_raidGate) _raid = null;
    }

    /// <summary>Your viewers right now, which is who goes along. 0 when you are not live or Twitch does not say.</summary>
    async Task<int> ViewersAsync(string id, CancellationToken ct)
    {
        try
        {
            var stream = First(await Send(HttpMethod.Get, $"streams?user_id={id}", null, ct).ConfigureAwait(false));
            return int.TryParse(Str(stream, "viewer_count"), out var n) ? n : 0;
        }
        // The raid already started: a missing count must not turn it into a failed step.
        catch (Exception ex) when (ex is StepException or HttpRequestException or JsonException) { return 0; }
    }

    /// <summary>The same variables Streamer.bot gives for Raid Start and Raid Cancelled. Blank when Cuetra did not start the raid.</summary>
    static ShowEvent RaidEvent(string type, TwitchAccount me, TwitchUser? to, int? viewers)
    {
        var image = to is null ? "" : Str(to.Raw, "profile_image_url");
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["broadcastUser"] = me.ShownName, ["broadcastUserName"] = me.Login, ["broadcastUserId"] = me.UserId,
            ["raidUser"] = to?.DisplayName ?? "", ["raidUserName"] = to?.Login ?? "", ["raidUserId"] = to?.Id ?? "",
            ["raidUserProfileImageURL"] = image, ["raidUserProfileImageEscaped"] = Uri.EscapeDataString(image),
        };
        if (type == "raid.start" || viewers is not null) data["viewers"] = viewers ?? 0;
        return new ShowEvent
        {
            Source = TwitchChatConnection.PlatformName,
            Type = type,
            Channel = me.Login,
            Actor = to is null ? null : new Actor(TwitchChatConnection.PlatformName, to.Id, to.Login, to.DisplayName.Length > 0 ? to.DisplayName : to.Login, System.Array.Empty<string>()),
            Data = data,
        };
    }
}
