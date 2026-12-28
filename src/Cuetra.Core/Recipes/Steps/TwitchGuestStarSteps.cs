using Cuetra.Core.Recipes;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Twitch Guest Star (Stream Together) steps. The definitions live here; Cuetra.Twitch does the talking.
/// Twitch's public slot settings can turn audio, video and live on or off. They do not change a guest's volume.
/// </summary>
internal static class TwitchGuestStarSteps
{
    const string Cat = "Twitch";
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);
    static ArgSpec Choice(string key, string label, string def, params string[] choices) =>
        new(key, label, ArgKind.Choice, true, null, def, choices);
    static ArgSpec Number(string key, string label, string def, string help) => new(key, label, ArgKind.Number, true, help, def);

    static readonly ArgSpec User = Text("user", "Viewer", help: "Their Twitch name. %userName% is whoever started this recipe, %targetUser% the name after a command.", def: "%userName%");
    static readonly ArgSpec Session = Text("session", "Session", required: false, help: "Optional. A session id, like %guestSessionId%. Empty uses the Guest Star session that is open now.");
    static readonly ArgSpec Slot = Number("slot", "Slot", "1", "1 to 6. Slot 0 is you, the host.");

    static ArgSpec LeaveOrSet(string key, string label) => Choice(key, label, "keep", "keep", "on", "off");

    public static readonly StepInfo[] Definitions =
    {
        new("twitch.guest-settings-get", Cat, "Get Guest Star settings", "Your Guest Star layout and slot count. Sets %guestSlotsAllowed%, %guestLayout%, %guestModsCanSendLive% and %guestBrowserAudio%. Needs a fresh Twitch sign-in.", []),
        new("twitch.guest-settings", Cat, "Change Guest Star settings", "Change how many guest slots you have, the layout, and whether mods can put a guest live. Leave a setting on Keep to leave it as it is.",
        [
            Text("slots", "Slots", required: false, help: "1 to 6. Empty keeps the slot count you have now."),
            Choice("layout", "Layout", "keep", "keep", "tiled", "screenshare"),
            LeaveOrSet("modsLive", "Mods can put a guest live"),
            LeaveOrSet("browserAudio", "Browser source plays guest audio"),
            Choice("newLinks", "New browser source links", "no", "no", "yes"),
        ]),
        new("twitch.guest-session-get", Cat, "Get Guest Star session", "Who is in your Guest Star call. Sets %guestSession% (true or false), %guestSessionId%, %guestCount%, %guestSlots% (like 1: Ava live), and %guestSlot0%, %guestUser0%, %guestUserName0%, %guestUserId0%, %guestLive0%, %guestVolume0% for each guest. Volume is what Twitch reports. This step cannot change it.",
            [Session]),
        new("twitch.guest-session-create", Cat, "Start Guest Star session", "Opens a Guest Star call. You need to be in the Guest Star window on Twitch, or Twitch ends the call when nobody joins. Sets %guestSessionId%.", []),
        new("twitch.guest-session-end", Cat, "End Guest Star session", "Ends the Guest Star call, the same as End Call on Twitch.", [Session]),
        new("twitch.guest-invites", Cat, "Get Guest Star invites", "Who you have invited and who has not joined yet. Sets %guestInviteCount%, %guestInvites% (names, comma separated), and %guestInvite0%, %guestInviteName0%, %guestInviteId0% one by one.",
            [Session]),
        new("twitch.guest-invite", Cat, "Invite to Guest Star", "Sends a Guest Star invite. They still have to accept it on Twitch.", [User, Session]),
        new("twitch.guest-invite-delete", Cat, "Cancel Guest Star invite", "Takes back a Guest Star invite that has not been accepted.", [User, Session]),
        new("twitch.guest-slot", Cat, "Put guest in a slot", "Puts someone who accepted an invite into a Guest Star slot. If that slot is taken, Twitch replaces the person who was there.",
            [User, Slot, Session]),
        new("twitch.guest-slot-move", Cat, "Move guest to another slot", "Moves whoever is in one slot to another. If the other slot is taken, the two guests swap.",
        [
            Number("from", "From slot", "1", "1 to 6."),
            Number("to", "To slot", "2", "1 to 6."),
            Session,
        ]),
        new("twitch.guest-slot-delete", Cat, "Remove guest from slot", "Takes a guest out of their slot. Invite again puts them back in the invite list instead of dropping them.",
            [User, Slot, Session, Choice("reinvite", "Invite again", "no", "no", "yes")]),
        new("twitch.guest-slot-settings", Cat, "Change guest slot", "Mute a guest, hide their video, or put them live on stream. Leave a setting on Keep to leave it as it is. Twitch's public settings do not change volume. Get Guest Star session shows the volume Twitch has.",
        [
            Slot,
            LeaveOrSet("audio", "Audio"),
            LeaveOrSet("video", "Video"),
            LeaveOrSet("live", "Live on stream"),
            Session,
        ]),
    };
}
