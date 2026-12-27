using System.Text.Json;
using Cuetra.Core.Recipes;

namespace Cuetra.Twitch;

public sealed partial class TwitchApi
{
    async Task<IReadOnlyDictionary<string, string>> GuestStarAsync(string kind, Dictionary<string, string> a, string id, string mod, CancellationToken ct)
    {
        switch (kind)
        {
            case "twitch.guest-settings-get":
            {
                var settings = First(await Send(HttpMethod.Get, $"guest_star/channel_settings?{mod}", null, ct));
                if (settings.ValueKind != JsonValueKind.Object)
                    throw new StepException("Get Guest Star settings: Twitch did not send your Guest Star settings. Check that Guest Star is available on this channel.");
                return SettingsVars(settings);
            }
            case "twitch.guest-settings":
            {
                var body = new Dictionary<string, object>();
                if (a.TryGetValue("slots", out var slots))
                {
                    if (!int.TryParse(slots, out var count) || count is < 1 or > 6)
                        throw new StepException($"Change Guest Star settings: Slots must be from 1 to 6, not \"{slots}\".");
                    body["slot_count"] = count;
                }
                if (a.GetValueOrDefault("layout") is "tiled" or "screenshare")
                    body["group_layout"] = a["layout"] == "screenshare" ? "SCREENSHARE" : "TILED";
                if (a.GetValueOrDefault("modsLive") is "on" or "off") body["is_moderator_send_live_enabled"] = a["modsLive"] == "on";
                if (a.GetValueOrDefault("browserAudio") is "on" or "off") body["is_browser_source_audio_enabled"] = a["browserAudio"] == "on";
                if (a.GetValueOrDefault("newLinks") == "yes") body["regenerate_browser_sources"] = true;
                if (body.Count == 0)
                    throw new StepException("Change Guest Star settings: every setting is on Keep, so nothing would change. Pick at least one thing to change.");
                await Send(HttpMethod.Patch, $"guest_star/channel_settings?broadcaster_id={id}", body, ct);
                return Nothing;
            }
            case "twitch.guest-session-get":
                return await SessionVars(await FindSession(a, mod, required: false, ct), ct);
            case "twitch.guest-session-create":
            {
                var made = First(await Send(HttpMethod.Post, $"guest_star/session?broadcaster_id={id}", null, ct));
                var sessionId = Str(made, "id");
                if (sessionId.Length == 0)
                    throw new StepException("Start Guest Star session: Twitch did not open a session. Open Guest Star on Twitch and try again.");
                return new Dictionary<string, string> { ["guestSessionId"] = sessionId, ["guestSession"] = "true" };
            }
            case "twitch.guest-session-end":
            {
                var session = await FindSession(a, mod, required: true, ct);
                await Send(HttpMethod.Delete, $"guest_star/session?broadcaster_id={id}&session_id={Uri.EscapeDataString(Str(session, "id"))}", null, ct);
                return new Dictionary<string, string> { ["guestSession"] = "false", ["guestSessionId"] = Str(session, "id") };
            }
            case "twitch.guest-invites":
            {
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                var reply = await Send(HttpMethod.Get, $"guest_star/invites?{mod}&session_id={Uri.EscapeDataString(sessionId)}", null, ct);
                var invites = Data(reply).ToList();
                var names = await Names(invites.Select(i => Str(i, "user_id")), ct);
                var vars = new Dictionary<string, string>
                {
                    ["guestSessionId"] = sessionId,
                    ["guestInviteCount"] = invites.Count.ToString(),
                    ["guestInvites"] = string.Join(", ", invites.Select(i => names.GetValueOrDefault(Str(i, "user_id"), Str(i, "user_id")))),
                };
                for (var i = 0; i < invites.Count; i++)
                {
                    var userId = Str(invites[i], "user_id");
                    vars[$"guestInvite{i}"] = names.GetValueOrDefault(userId, userId);
                    vars[$"guestInviteName{i}"] = names.GetValueOrDefault(userId, userId);
                    vars[$"guestInviteId{i}"] = userId;
                }
                return vars;
            }
            case "twitch.guest-invite":
            case "twitch.guest-invite-delete":
            {
                var user = await FindUser(a["user"], ct);
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                var path = $"guest_star/invites?{mod}&session_id={Uri.EscapeDataString(sessionId)}&guest_id={Uri.EscapeDataString(user.Id)}";
                await Send(kind == "twitch.guest-invite" ? HttpMethod.Post : HttpMethod.Delete, path, null, ct);
                return new Dictionary<string, string> { ["targetUser"] = user.DisplayName, ["targetUserName"] = user.Login, ["guestSessionId"] = sessionId };
            }
            case "twitch.guest-slot":
            {
                var user = await FindUser(a["user"], ct);
                var slot = Slot(a["slot"], "Put guest in a slot");
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                await Send(HttpMethod.Post, $"guest_star/slot?{mod}&session_id={Uri.EscapeDataString(sessionId)}&guest_id={Uri.EscapeDataString(user.Id)}&slot_id={slot}", null, ct);
                return new Dictionary<string, string> { ["targetUser"] = user.DisplayName, ["guestSlot"] = slot, ["guestSessionId"] = sessionId };
            }
            case "twitch.guest-slot-move":
            {
                var from = Slot(a["from"], "Move guest to another slot", "From slot");
                var to = Slot(a["to"], "Move guest to another slot", "To slot");
                if (from == to) throw new StepException("Move guest to another slot: From slot and To slot are the same.");
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                await Send(HttpMethod.Patch, $"guest_star/slot?{mod}&session_id={Uri.EscapeDataString(sessionId)}&source_slot_id={from}&destination_slot_id={to}", null, ct);
                return new Dictionary<string, string> { ["guestSessionId"] = sessionId };
            }
            case "twitch.guest-slot-delete":
            {
                var user = await FindUser(a["user"], ct);
                var slot = Slot(a["slot"], "Remove guest from slot");
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                var again = a.GetValueOrDefault("reinvite") == "yes" ? "true" : "false";
                await Send(HttpMethod.Delete, $"guest_star/slot?{mod}&session_id={Uri.EscapeDataString(sessionId)}&guest_id={Uri.EscapeDataString(user.Id)}&slot_id={slot}&should_reinvite_guest={again}", null, ct);
                return new Dictionary<string, string> { ["targetUser"] = user.DisplayName, ["guestSessionId"] = sessionId };
            }
            case "twitch.guest-slot-settings":
            {
                var slot = Slot(a["slot"], "Change guest slot");
                var query = new List<string>();
                if (a.GetValueOrDefault("audio") is "on" or "off") query.Add($"is_audio_enabled={(a["audio"] == "on" ? "true" : "false")}");
                if (a.GetValueOrDefault("video") is "on" or "off") query.Add($"is_video_enabled={(a["video"] == "on" ? "true" : "false")}");
                if (a.GetValueOrDefault("live") is "on" or "off") query.Add($"is_live={(a["live"] == "on" ? "true" : "false")}");
                if (query.Count == 0)
                    throw new StepException("Change guest slot: Audio, Video and Live are all on Keep, so nothing would change. Pick at least one.");
                var session = await FindSession(a, mod, required: true, ct);
                var sessionId = Str(session, "id");
                await Send(HttpMethod.Patch, $"guest_star/slot_settings?{mod}&session_id={Uri.EscapeDataString(sessionId)}&slot_id={slot}&{string.Join("&", query)}", null, ct);
                return new Dictionary<string, string> { ["guestSlot"] = slot, ["guestSessionId"] = sessionId };
            }
            default:
                throw new StepException($"Guest Star: Cuetra does not know the step {kind}.");
        }
    }

    static Dictionary<string, string> SettingsVars(JsonElement settings) => new()
    {
        ["guestSlotsAllowed"] = Str(settings, "slot_count"),
        ["guestLayout"] = Str(settings, "group_layout"),
        ["guestModsCanSendLive"] = Flag(settings, "is_moderator_send_live_enabled"),
        ["guestBrowserAudio"] = Flag(settings, "is_browser_source_audio_enabled"),
    };

    async Task<JsonElement> FindSession(Dictionary<string, string> a, string mod, bool required, CancellationToken ct)
    {
        var reply = await Send(HttpMethod.Get, $"guest_star/session?{mod}", null, ct);
        var session = First(reply);
        var wanted = a.GetValueOrDefault("session")?.Trim() ?? "";
        if (session.ValueKind != JsonValueKind.Object)
        {
            if (!required) return default;
            throw new StepException("No Guest Star session is open. Start one with Start Guest Star session, and be in the Guest Star window on Twitch.");
        }
        if (wanted.Length > 0 && !string.Equals(Str(session, "id"), wanted, StringComparison.Ordinal))
            throw new StepException($"The open Guest Star session is {Str(session, "id")}, not {wanted}. Leave Session empty to use the one that is open.");
        return session;
    }

    async Task<IReadOnlyDictionary<string, string>> SessionVars(JsonElement session, CancellationToken ct)
    {
        if (session.ValueKind != JsonValueKind.Object)
            return new Dictionary<string, string> { ["guestSession"] = "false", ["guestSessionId"] = "", ["guestCount"] = "0", ["guestSlots"] = "" };
        var guests = Array(session, "guests").ToList();
        var names = await Names(guests.Select(g => Str(g, "user_id")), ct);
        var vars = new Dictionary<string, string>
        {
            ["guestSession"] = "true",
            ["guestSessionId"] = Str(session, "id"),
            ["guestCount"] = guests.Count.ToString(),
        };
        var lines = new List<string>();
        for (var i = 0; i < guests.Count; i++)
        {
            var slot = Str(guests[i], "slot_id");
            var userId = Str(guests[i], "user_id");
            var name = names.GetValueOrDefault(userId, userId.Length > 0 ? userId : slot);
            var live = Flag(guests[i], "is_live");
            vars[$"guestSlot{i}"] = slot;
            vars[$"guestUser{i}"] = name;
            vars[$"guestUserName{i}"] = name;
            vars[$"guestUserId{i}"] = userId;
            vars[$"guestLive{i}"] = live;
            vars[$"guestVolume{i}"] = Str(guests[i], "volume");
            lines.Add($"{slot}: {name}{(live == "true" ? " live" : "")}");
        }
        vars["guestSlots"] = string.Join(", ", lines);
        return vars;
    }

    async Task<Dictionary<string, string>> Names(IEnumerable<string> ids, CancellationToken ct)
    {
        var wanted = ids.Where(id => id.Length > 0 && id.All(char.IsDigit)).Distinct().ToList();
        var names = new Dictionary<string, string>();
        if (wanted.Count == 0) return names;
        var query = string.Join("&", wanted.Select(id => "id=" + Uri.EscapeDataString(id)));
        foreach (var user in Data(await Send(HttpMethod.Get, $"users?{query}", null, ct)))
            names[Str(user, "id")] = Str(user, "display_name") is { Length: > 0 } display ? display : Str(user, "login");
        return names;
    }

    static IEnumerable<JsonElement> Data(JsonElement reply) =>
        reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray() : [];

    static string Slot(string raw, string step, string label = "Slot")
    {
        if (!int.TryParse(raw, out var slot) || slot is < 1 or > 6)
            throw new StepException($"{step}: {label} must be from 1 to 6, not \"{raw}\".");
        return slot.ToString();
    }

    static string Flag(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (v.GetBoolean() ? "true" : "false") : "";
}
