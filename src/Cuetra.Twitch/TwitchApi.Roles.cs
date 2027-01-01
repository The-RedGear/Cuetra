using System.Text.Json;
using Cuetra.Core.Viewers;

namespace Cuetra.Twitch;

/// <summary>
/// Your moderators and VIPs, read from Helix so the Moderators and VIPs groups list them before they chat.
/// https://dev.twitch.tv/docs/api/reference/#get-moderators and #get-vips (read 31 December 2026): up to
/// 100 a page, with a cursor for the next page. Needs moderation:read and channel:read:vips, which the
/// streamer's sign-in already asks for (EventSub uses them too).
/// </summary>
public sealed partial class TwitchApi
{
    /// <summary>Everyone Twitch lists as a moderator of your channel. Your own account is not on it.</summary>
    public Task<IReadOnlyList<GroupMember>> ReadModeratorsAsync(CancellationToken ct = default) => ReadUsersAsync("moderation/moderators", ct);

    /// <summary>Everyone Twitch lists as a VIP of your channel.</summary>
    public Task<IReadOnlyList<GroupMember>> ReadVipsAsync(CancellationToken ct = default) => ReadUsersAsync("channels/vips", ct);

    /// <summary>A safety limit: 100 pages is 10,000 people, more than Twitch allows as mods or VIPs.</summary>
    const int MaxPages = 100;

    async Task<IReadOnlyList<GroupMember>> ReadUsersAsync(string path, CancellationToken ct)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        var list = new List<GroupMember>();
        string? after = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var reply = await Send(HttpMethod.Get, $"{path}?broadcaster_id={Uri.EscapeDataString(me.UserId)}&first=100" +
                (after is null ? "" : $"&after={Uri.EscapeDataString(after)}"), null, ct).ConfigureAwait(false);
            if (reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                list.AddRange(data.EnumerateArray().Select(u => new GroupMember { Platform = TwitchChatConnection.PlatformName, UserId = Str(u, "user_id"), Login = Str(u, "user_login") }));
            after = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("pagination", out var p) ? Str(p, "cursor") : "";
            if (after.Length == 0) return list;
        }
        return list;
    }
}
