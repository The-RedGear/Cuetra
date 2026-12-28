namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Extra YouTube steps (polls and channel lookup). Ban, timeout, delete, title and description stay
/// in PlatformSteps.YouTube. Cuetra.YouTube does the talking through ShowHost.YouTube.
/// </summary>
internal static class YouTubeSteps
{
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);

    public static readonly StepInfo[] Definitions =
    {
        new("youtube.broadcaster", "YouTube", "Get my channel info",
            "Your own YouTube channel. Sets %broadcastUser%, %broadcastUserName%, %broadcastUserId%, %broadcastUserProfileImage% and %broadcastDescription%.",
            []),
        new("youtube.poll-create", "YouTube", "Start poll",
            "Start a poll in your YouTube live chat. Sets %pollId%. YouTube allows one open poll at a time. Viewers vote in chat; there is no timer in YouTube's public API, so End poll closes it.",
            [
                Text("title", "Question", help: "Up to 100 characters."),
                Text("choices", "Choices", help: "2 to 4, separated by commas or one per line, each up to 35 characters. Like: Pizza, Tacos, Sushi."),
            ]),
        new("youtube.poll-end", "YouTube", "End poll",
            "Close the poll that is open now. Empty uses the last poll this Cuetra started. Sets %pollId%, %pollTitle%, %pollStatus% and %pollResults%.",
            [Text("id", "Which poll", required: false, help: "Optional. A poll message id, like %pollId% from Start poll. Empty means the last poll Cuetra started this session.")]),
    };
}
