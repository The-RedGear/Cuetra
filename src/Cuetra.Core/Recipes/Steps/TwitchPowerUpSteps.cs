using Cuetra.Core.Recipes;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Twitch Custom Power-up steps. The definitions live here; Cuetra.Twitch does the talking.
/// Twitch's public API can read every Custom Power-up, and can create, change and delete only the ones this app made.
/// It has no reset for a power-up counter, and no power-up groups.
/// </summary>
internal static class TwitchPowerUpSteps
{
    const string Cat = "Twitch";
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);
    static ArgSpec Choice(string key, string label, string def, params string[] choices) =>
        new(key, label, ArgKind.Choice, true, null, def, choices);
    static ArgSpec Number(string key, string label, bool required, string? def, string help) =>
        new(key, label, ArgKind.Number, required, help, def);

    static readonly ArgSpec PowerUp = Text("powerUp", "Power-up", help: "The power-up's title, or its id. %powerUpTitle% and %powerUpId% come from a Custom Power Up Redemption.", def: "%powerUpTitle%");
    static ArgSpec LeaveOrSet(string key, string label) => Choice(key, label, "keep", "keep", "on", "off");

    public static readonly StepInfo[] Definitions =
    {
        new("twitch.power-up-get", Cat, "Get Custom Power-up info", "Reads one Custom Power-up, or every one on your channel when Power-up is empty. Sets %powerUpId%, %powerUpTitle%, %powerUpBits%, %powerUpEnabled%, %powerUpPaused%, %powerUpRedeemed%, and the limits. An empty Power-up also sets %powerUpCount% and %powerUps%.",
            [Text("powerUp", "Power-up", required: false, help: "Title or id. Empty lists every Custom Power-up on the channel.")]),
        new("twitch.power-up-create", Cat, "Create Custom Power-up", "Makes a Custom Power-up that Cuetra can change later. Twitch only lets an app change power-ups that app made. Needs a fresh Twitch sign-in. Sets %powerUpId% and %powerUpTitle%.",
        [
            Text("title", "Title", help: "Up to 45 characters. Must be different from your other power-ups."),
            Number("bits", "Bits", true, "100", "10 to 10000."),
            Text("prompt", "Prompt", required: false, help: "Shown when the viewer has to type something. Up to 200 characters."),
            Choice("enabled", "Turned on", "on", "on", "off"),
            Choice("input", "Viewer types a message", "off", "on", "off"),
            Text("color", "Color", required: false, help: "Optional. A hex color like #9147FF. Empty lets Twitch pick one."),
            Text("maxPerStream", "Max per stream", required: false, help: "Empty means no limit. 1 or more caps how many times it can be redeemed this stream."),
            Text("maxPerUser", "Max per viewer this stream", required: false, help: "Empty means no limit."),
            Text("cooldown", "Cooldown seconds", required: false, help: "Empty means no cooldown. 1 to 604800 (7 days)."),
        ]),
        new("twitch.power-up-update", Cat, "Update Custom Power-up", "Changes a Custom Power-up that Cuetra made. Leave a box empty to keep what it has. Twitch will not change a power-up you made on Twitch's own page.",
        [
            PowerUp,
            Text("title", "Title", required: false, help: "Empty keeps the title. Up to 45 characters."),
            Text("bits", "Bits", required: false, help: "Empty keeps the Bits. 10 to 10000."),
            Text("prompt", "Prompt", required: false, help: "Empty keeps the prompt."),
            Text("color", "Color", required: false, help: "Empty keeps the color. A hex color like #9147FF."),
            LeaveOrSet("input", "Viewer types a message"),
            Text("maxPerStream", "Max per stream", required: false, help: "Empty keeps it. 0 turns the limit off. 1 or more sets it."),
            Text("maxPerUser", "Max per viewer this stream", required: false, help: "Empty keeps it. 0 turns the limit off."),
            Text("cooldown", "Cooldown seconds", required: false, help: "Empty keeps it. 0 turns the cooldown off. 1 to 604800."),
        ]),
        new("twitch.power-up-enabled", Cat, "Set Custom Power-up enabled", "Shows or hides a Custom Power-up that Cuetra made. A hidden one does not show to viewers. Twitch will not change a power-up you made on Twitch's own page.",
            [PowerUp, Choice("state", "Turned on", "on", "on", "off", "toggle")]),
        new("twitch.power-up-paused", Cat, "Set Custom Power-up paused", "Pauses or resumes a Custom Power-up that Cuetra made. Viewers cannot redeem a paused one. Twitch will not change a power-up you made on Twitch's own page.",
            [PowerUp, Choice("state", "Paused", "paused", "paused", "resumed", "toggle")]),
        new("twitch.power-up-delete", Cat, "Delete Custom Power-up", "Deletes a Custom Power-up that Cuetra made. Twitch will not delete a power-up you made on Twitch's own page.",
            [PowerUp]),
    };
}
