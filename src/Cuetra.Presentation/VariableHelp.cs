namespace Cuetra.Presentation;

/// <summary>
/// Plain meanings for the variables many triggers share. Others are described by the trigger that
/// sets them ("Set by Twitch > Ads > Ad Run"), so search still finds them by where they come from.
/// </summary>
public static class VariableHelp
{
    static readonly Dictionary<string, string> Meanings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["user"] = "Display name of the viewer",
        ["userName"] = "Their login, lowercase",
        ["userId"] = "Their id on the platform",
        ["isSub"] = "true when they are subscribed",
        ["isMod"] = "true when they are a moderator",
        ["isVip"] = "true when they are a VIP",
        ["isBroadcaster"] = "true when it is you",
        ["broadcastUser"] = "Your display name",
        ["broadcastUserName"] = "Your login, lowercase",
        ["broadcastUserId"] = "Your id on the platform",
        ["message"] = "The whole chat message",
        ["msgId"] = "Id of the chat message, for replying or deleting it",
        ["messageId"] = "Id of the message",
        ["command"] = "The command word, like !so",
        ["rawInput"] = "Everything after the command",
        ["rawInputEscaped"] = "Everything after the command, safe to put in JSON",
        ["rawInputUrlEncoded"] = "Everything after the command, safe to put in a web address",
        ["input0"] = "First word after the command (input1, input2...)",
        ["input#"] = "Each word after the command: input0, input1, input2...",
        ["inputCount"] = "How many words came after the command",
        ["targetUser"] = "First word after the command, without @",
        ["amount"] = "How much: bits, money, points or items, depending on the trigger",
        ["currency"] = "The currency code, like USD",
        ["tier"] = "The sub or membership tier",
        ["months"] = "Months subscribed",
        ["viewers"] = "How many viewers came",
        ["viewerCount"] = "How many viewers",
        ["count"] = "How many",
        ["anonymous"] = "true when the viewer hid their name",
        ["tipMessage"] = "The message sent with the tip",
        ["duration"] = "How long, in seconds",
        ["reason"] = "Why, as given",
        ["status"] = "The new status",
        ["oldStatus"] = "The status before",
        ["createdAt"] = "When it was created",
        ["startedAt"] = "When it started",
        ["endedAt"] = "When it ended",
        ["expiresAt"] = "When it runs out",
        ["timestamp"] = "When it happened",
        ["publishedAt"] = "When it was published",
        ["isLive"] = "true while you are live",
        ["isTest"] = "true when it was a test event",
        ["emote"] = "The emote",
        ["imageUrl"] = "Address of the picture",
        ["rewardName"] = "The reward's name",
        ["rewardId"] = "The reward's id",
        ["rewardCost"] = "What the reward costs",
        ["rewardPrompt"] = "The reward's description",
        ["rewardInput"] = "What the viewer typed with the reward",
        ["redemptionId"] = "Id of this redemption, for refunding or completing it",
        ["counter"] = "How many times this command has run",
        ["userCounter"] = "How many times this viewer has run this command",
        ["platform"] = "Where it happened: twitch, youtube or kick",
        ["eventType"] = "What started the recipe",
        ["simulated"] = "true in a Simulate or test run",
        ["recipient"] = "Who got the gift",
        ["moderatorUserName"] = "The moderator who did it",
        ["reply.msgBody"] = "The message they replied to",
        ["reply.userName"] = "Who wrote the message they replied to",
    };

    public static string? Describe(string name) => Meanings.TryGetValue(name, out var m) ? m : null;
}
