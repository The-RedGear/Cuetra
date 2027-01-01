namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Set by a platform integration (Twitch, YouTube, Kick). Runs one of that platform's steps and
/// returns the variables it produced (a clip link, a follower count), or nothing.
/// </summary>
public class PlatformControl
{
    public volatile Func<string, Dictionary<string, string>, CancellationToken, Task<IReadOnlyDictionary<string, string>>>? Execute;

    /// <summary>
    /// Why a step or a kind of event (like channel.follow) does not work right now, as a sentence that says
    /// what to do, or null when it does. Goals show it, so a goal never waits for something that cannot come.
    /// </summary>
    public volatile Func<string, string?>? WhyNot;
}

/// <summary>Set by the Twitch integration while the streamer is signed in.</summary>
public sealed class TwitchControl : PlatformControl
{
    /// <summary>The ad tracker, for the ad If and Wait steps. Set by the host.</summary>
    public Ads.AdService? Ads { get; set; }
}

/// <summary>
/// Steps that change your Twitch channel through Twitch's API: title and category, clips and
/// markers, announcements, chat modes, moderation, raids, ads, and looking things up. The
/// definitions live here; Cuetra.Twitch does the talking.
/// </summary>
internal sealed class TwitchStep(StepInfo info, PlatformControl? control) : IStepHandler
{
    const string Cat = "Twitch";
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);
    static ArgSpec Choice(string key, string label, string def, params string[] choices) =>
        new(key, label, ArgKind.Choice, true, null, def, choices);
    static ArgSpec Number(string key, string label, string def, string help) => new(key, label, ArgKind.Number, true, help, def);
    static readonly ArgSpec User = Text("user", "Viewer", help: "Their Twitch name. %userName% is whoever started this recipe, %targetUser% the name after a command.", def: "%userName%");
    static ArgSpec PollOrPrediction(string what, string variable) =>
        Text("id", $"Which {what}", required: false, help: $"Optional. A {what} id, like {variable} from the step that started it. Empty means your latest {what}.");
    static readonly ArgSpec Reason = Text("reason", "Reason", required: false, help: "Shown to your moderators. Optional.");

    public static readonly StepInfo[] Definitions =
    {
        // Channel
        new("twitch.title", Cat, "Set stream title", "Change your stream title.", [Text("title", "Title")]),
        new("twitch.category", Cat, "Set category", "Change the game or category you are streaming in.", [Text("category", "Category", help: "Its name as Twitch shows it, like Just Chatting.")]),
        new("twitch.tags", Cat, "Change tags", "Add, remove, replace or clear your stream tags.",
            [Choice("action", "Action", "add", "add", "remove", "set", "clear"), Text("tags", "Tags", required: false, help: "Separate tags with commas. Not needed for clear.")]),
        new("twitch.branded", Cat, "Branded content", "Turn the branded content label on or off.", [Choice("state", "Label", "on", "on", "off")]),
        new("twitch.marker", Cat, "Add stream marker", "Mark this moment in your VOD. Sets %markerId%.", [Text("description", "Description", required: false)]),
        new("twitch.clip", Cat, "Create clip", "Clip the last moments of your stream. Sets %clipId% and %clipUrl%.", []),
        new("twitch.clip-download", Cat, "Get clip download links", "Links to the video file of a clip from your channel. Twitch's links stop working after a while, so use them right away. Sets %clipDownloadUrl% (wide) and %clipPortraitUrl% (tall, empty when the clip has none).",
            [Text("clip", "Clip", help: "A clip's id or its link. %clipId% is the clip from Create clip; give Twitch a few seconds to finish it first.", def: "%clipId%")]),
        // Chat
        new("twitch.pin-get", Cat, "Get pinned message", "The message your mods or you pinned in chat. Sets %pinnedFound%, %pinnedMessage%, %pinnedMessageId%, %pinnedUser%, %pinnedUserName%, %pinnedUserId%, %pinnedBy% and %pinnedUntil% (a time, or stream end).", []),
        new("twitch.pin", Cat, "Pin message", "Pins any chat message, a viewer's too, at the top of your chat. %msgId% is the message that started this recipe. Sets %pinnedUntil% (a time, or stream end).",
            [Text("message", "Message id", def: "%msgId%"),
             new("seconds", "Seconds", ArgKind.Number, false, "From 30 to 1800 (30 minutes). Empty keeps it pinned until the stream ends.") { EmptyVariableStops = true }]),
        new("twitch.pin-time", Cat, "Change pinned message time", "How much longer the pinned message stays, counted from now. Sets %pinnedUntil%.",
            [new("seconds", "Seconds", ArgKind.Number, false, "From 30 to 1800 (30 minutes). Empty keeps it pinned until the stream ends.") { EmptyVariableStops = true }]),
        new("twitch.unpin", Cat, "Unpin message", "Takes the pinned message down. Sets %unpinned%, which is false when nothing was pinned.", []),
        new("twitch.announce", Cat, "Send announcement", "Post a highlighted announcement in your chat.",
            [Text("message", "Message"), Choice("color", "Color", "primary", "primary", "blue", "green", "orange", "purple")]),
        new("twitch.clear-chat", Cat, "Clear chat", "Remove every message in your chat.", []),
        new("twitch.delete-message", Cat, "Delete message", "Remove one chat message. %msgId% is the message that started this recipe.", [Text("message", "Message id", def: "%msgId%")]),
        new("twitch.chat-mode", Cat, "Chat mode", "Turn emote-only, followers-only, slow, subscribers-only or unique chat on or off.",
            [Choice("mode", "Mode", "emote-only", "emote-only", "followers-only", "slow", "subscribers-only", "unique"), Choice("state", "State", "on", "on", "off"),
             new("value", "Minutes or seconds", ArgKind.Number, false, "Followers-only: minutes they must have followed. Slow: seconds between messages.")]),
        new("twitch.shield", Cat, "Shield mode", "Turn shield mode on or off.", [Choice("state", "State", "on", "on", "off")]),
        // Moderation
        new("twitch.timeout", Cat, "Timeout viewer", "Stop a viewer chatting for a while.", [User, Number("seconds", "Seconds", "600", "From 1 to 1209600 (two weeks)."), Reason]),
        new("twitch.ban", Cat, "Ban viewer", "Ban a viewer from your chat.", [User, Reason]),
        new("twitch.unban", Cat, "Unban viewer", "Lift a ban or a timeout.", [User]),
        new("twitch.warn", Cat, "Warn viewer", "Send a viewer a warning they must acknowledge before chatting again.", [User, Text("reason", "Reason")]),
        new("twitch.vip", Cat, "Add or remove VIP", "Give or take away VIP.", [User, Choice("action", "Action", "add", "add", "remove")]),
        new("twitch.mod", Cat, "Add or remove moderator", "Make a viewer a moderator, or stop them being one.", [User, Choice("action", "Action", "add", "add", "remove")]),
        new("twitch.suspicious", Cat, "Mark viewer suspicious", "Twitch's suspicious viewer tools. Monitor watches their messages. Restrict holds them back for your mods to approve. Clear takes the mark off. Sets %suspiciousStatus% and %targetUser%.",
            [User, Choice("action", "Do", "monitor", "monitor", "restrict", "clear")]),
        new("twitch.shoutout", Cat, "Send shoutout", "Twitch's own shoutout card for another channel.", [Text("channel", "Channel", def: "%targetUser%")]),
        // Raids and ads
        new("twitch.raid", Cat, "Start raid", "This sends your viewers to another channel. Twitch shows the raid countdown.", [Text("channel", "Channel")]),
        new("twitch.raid-cancel", Cat, "Cancel raid", "Stop a raid that has not gone yet.", []),
        new("twitch.ad", Cat, "Run ad break", "Start an ad break now. Twitch gets as close to the length as it can, up to your channel's most. Sets %adLength% (what Twitch ran), %adRetryAfter% (seconds before you can run another) and %adMessage%.",
            [new("length", "Seconds", ArgKind.Number, true, "1 to 180. 30, 60, 90, 120, 150 or 180 work best. Takes a %variable%.", "60") { Min = 30, Max = 180, SliderTo = 180, Step = 30, Unit = "seconds" }]),
        new("twitch.ad-snooze", Cat, "Snooze next ad", "Push your next scheduled ad back five minutes. Uses one snooze. Sets %adSnoozes% (snoozes left), %nextAdAt%, %nextAdIn% (seconds), %nextAdInText% (like 9:30) and %adSnoozeRefreshAt%.", []),
        new("twitch.ad-schedule", Cat, "Get ad schedule", "Reads your ad schedule from Twitch. Sets %nextAdAt%, %nextAdIn% (seconds, 0 when none is scheduled), %nextAdInText% (like 4:30), %adDuration% (seconds), %lastAdAt%, %prerollFreeSeconds%, %prerollFreeText%, %adSnoozes% (snoozes left) and %adSnoozeRefreshAt% (when you get another). Times are ISO 8601, empty when there is none.", []),
        // Polls and predictions
        new("twitch.poll-create", Cat, "Start poll", "Start a Twitch poll in your chat. Sets %pollId%.",
            [Text("title", "Question", help: "Up to 60 characters."),
             Text("choices", "Choices", help: "2 to 5, separated by commas (or one per line), each up to 25 characters. Like: Pizza, Tacos, Sushi."),
             Number("seconds", "Seconds", "120", "How long it is open, from 15 to 1800."),
             new("points", "Extra votes for Channel Points", ArgKind.Number, false, "Optional. Viewers can buy extra votes for this many points each, 1 to 1000000.")]),
        new("twitch.poll-end", Cat, "End poll", "End the poll that is open now. Show results keeps them on screen; Hide results removes the poll.",
            [Choice("show", "Results", "show", "show", "hide"), PollOrPrediction("poll", "%pollId%")]),
        new("twitch.poll-get", Cat, "Get poll", "Your latest poll. Sets %pollId%, %pollTitle%, %pollStatus% (active, completed, terminated or archived), %pollVotes%, %pollWinner%, %pollWinnerVotes% and %pollResults% (like Pizza: 12, Tacos: 4).", []),
        new("twitch.prediction-create", Cat, "Start prediction", "Start a Twitch prediction. Viewers bet Channel Points on an outcome. Sets %predictionId%.",
            [Text("title", "Question", help: "Up to 45 characters."),
             Text("outcomes", "Outcomes", help: "2 to 10, separated by commas (or one per line), each up to 25 characters. Like: Win, Lose."),
             Number("seconds", "Seconds to bet", "120", "How long viewers can bet, from 30 to 1800.")]),
        new("twitch.prediction-lock", Cat, "Lock prediction", "Stop new bets on the open prediction. It waits for you to pick the winner.", [PollOrPrediction("prediction", "%predictionId%")]),
        new("twitch.prediction-resolve", Cat, "Pick prediction winner", "Pay out your latest prediction (open or locked) to the people who bet on the winner.",
            [Text("winner", "Winning outcome", help: "Its name, like Win, its number, like 1 for the first outcome, or its Twitch outcome id. %rawInput% works for a !winner command."), PollOrPrediction("prediction", "%predictionId%")]),
        new("twitch.prediction-cancel", Cat, "Cancel prediction", "Cancel your latest prediction (open or locked) and give everyone their Channel Points back.", [PollOrPrediction("prediction", "%predictionId%")]),
        new("twitch.prediction-get", Cat, "Get prediction", "Your latest prediction. Sets %predictionId%, %predictionTitle%, %predictionStatus% (active, locked, resolved or canceled), %predictionWinner%, %predictionPoints%, %predictionUsers% and %predictionResults% (like Win: 1200 points from 5 people).", []),
        // Look up
        new("twitch.followers", Cat, "Get follower count", "Sets %followerCount% and %latestFollower%.", []),
        new("twitch.follow-age", Cat, "Get follow age", "When a viewer followed you. Sets %followedAt% and %followDays% (empty if they do not follow).", [User]),
        new("twitch.subscribers", Cat, "Get subscriber count", "Sets %subscriberCount% and %subscriberPoints%.", []),
        new("twitch.user-info", Cat, "Get viewer info", "Sets %targetUser%, %targetUserName%, %targetUserId%, %targetDescription%, %targetCreatedAt%, %targetProfileImage%, %targetType% (partner, affiliate or empty), their channel's %targetGame%, %targetGameId%, %targetTitle% and %targetTags%, and, for your channel, %targetIsFollowing%, %targetIsModerator%, %targetIsVip%, %targetIsSubscribed% and %targetSubscriptionTier%. What your Twitch sign-in may not check is listed in %targetNotChecked%.",
            [User, Choice("by", "Look up by", "name", "name", "id")]),
        new("twitch.broadcaster", Cat, "Get my channel info", "Your own Twitch account. Sets %broadcastUser%, %broadcastUserName%, %broadcastUserId%, %broadcasterIsAffiliate%, %broadcasterIsPartner%, %broadcastUserProfileImage% and %broadcastDescription%.", []),
        new("twitch.stream-info", Cat, "Get stream info", "Whether a channel is live and how many are watching. Sets %isLive%, %viewerCount%, %streamTitle%, %streamGame% and %streamStartedAt%.",
            [Text("channel", "Channel", required: false, help: "Empty is your own channel.")]),
        new("twitch.team", Cat, "Get team info", "The Twitch teams a channel is in. Sets %teamName% and %teamDisplayName% (the first team), %teams% (every team) and %teamCount%.",
            [Text("channel", "Channel", help: "A Twitch name. %targetUser% is the name after a command.", def: "%targetUser%")]),
        new("twitch.random-viewers", Cat, "Pick random viewers", "Picks viewers at random from everyone in your chat right now (not you). Sets %randomUsers% (names, comma separated), %randomUserCount%, and %randomUser0%, %randomUserName0%, %randomUserId0% one by one.",
            [Number("count", "How many", "1", "1 to 100. Fewer come back when fewer are in chat.")]),
        new("twitch.present-viewer", Cat, "Get viewer by number", "One viewer from Twitch's list of who is in your chat right now. The list can include you and your bots. Sets %presentUser% (false when there is no viewer with that number), %presentUserName%, %presentUserId%, %presentUserType% and %presentUsersCount%.",
            [Number("index", "Number in the list", "0", "0 is the first viewer, 1 the second. Works with a variable like %randomNumber%.")]),
        new("twitch.charity", Cat, "Get charity campaign", "Your charity campaign running now. Sets %charityActive%, %charityName%, %charityWebsite%, %charityRaised%, %charityGoal% and %charityCurrency%.", []),
    };

    public string Kind => info.Kind;
    public string Summary => info.Description;

    public IEnumerable<string> Validate(Step step) =>
        BuiltInSteps.Need(step, info.Args.Where(a => a.Required && a.Default is null).Select(a => a.Name).ToArray());

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var args = new Dictionary<string, string>();
        foreach (var spec in info.Args)
        {
            var raw = ctx.OptionalArg(step, spec.Name);
            if (string.IsNullOrWhiteSpace(raw) && spec.Default is { } def && step.Arg(spec.Name) is null) raw = ctx.Render(def);
            raw = raw?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                if (spec.Required) throw new StepException($"{info.Title}: {spec.Label} is empty. Fill it in, or check the variable it uses.");
                continue;
            }
            if (spec.Choices is { } choices && !choices.Contains(raw, StringComparer.OrdinalIgnoreCase))
                throw new StepException($"{info.Title}: {spec.Label} must be one of {string.Join(", ", choices)}.");
            if (spec.Kind == ArgKind.Number && !long.TryParse(raw, out _))
                throw new StepException($"{info.Title}: {spec.Label} must be a whole number, not \"{raw}\".");
            args[spec.Name] = spec.Choices is null ? raw : raw.ToLowerInvariant();
        }
        if (Kind == "twitch.random-viewers" && long.Parse(args["count"]) is < 1 or > 100)
            throw new StepException("Pick random viewers: choose from 1 to 100.");
        if (Kind == "twitch.present-viewer" && long.Parse(args["index"]) is < 0 or > int.MaxValue)
            throw new StepException("Get viewer by number: Number in the list must be 0 or more.");
        if (Kind == "twitch.pin" && args.TryGetValue("seconds", out var pinFor) && long.Parse(pinFor) is < 30 or > 1800)
            throw new StepException("Pin message: Seconds must be from 30 to 1800, or empty for until the stream ends.");
        if (Kind == "twitch.pin-time" && args.TryGetValue("seconds", out var pin) && long.Parse(pin) is < 30 or > 1800)
            throw new StepException("Change pinned message time: Seconds must be from 30 to 1800, or empty for until the stream ends.");
        if (Kind == "twitch.ad" && long.Parse(args["length"]) is < 1 or > Ads.AdService.MaxLength)
            throw new StepException($"Run ad break: Seconds must be from 1 to {Ads.AdService.MaxLength}, not {args["length"]}.");
        if (Kind == "twitch.timeout" && long.Parse(args["seconds"]) is < 1 or > 1209600)
            throw new StepException("Timeout viewer: choose from 1 to 1209600 seconds (two weeks).");
        if (Kind == "twitch.tags" && args["action"] != "clear" && !args.ContainsKey("tags"))
            throw new StepException("Change tags: list the tags, separated by commas.");
        if (Kind == "youtube.timeout" && long.Parse(args["seconds"]) is < 1 or > 86400)
            throw new StepException("YouTube timeout: choose from 1 to 86400 seconds (one day).");
        if (Kind == "kick.timeout" && long.Parse(args["minutes"]) is < 1 or > 10080)
            throw new StepException("Kick timeout: choose from 1 to 10080 minutes (one week).");
        if (Kind.StartsWith("kick.", StringComparison.Ordinal) && args.GetValueOrDefault("reason") is { Length: > 100 } longReason)
            throw new StepException($"{info.Title}: Kick takes a reason of up to 100 characters; this one is {longReason.Length}.");
        if (ctx.Simulated) return StepOutcome.Continue;

        var execute = control?.Execute ?? throw new StepException($"{info.Title}: {SignIn(info.Category)}");
        var produced = await execute(Kind, args, ctx.CancellationToken);
        foreach (var (name, value) in produced) ctx.Vars[name] = value;
        return StepOutcome.Continue;
    }

    static string SignIn(string category) => category switch
    {
        "YouTube" => "sign in to YouTube on Connections > YouTube first.",
        "Kick" => "connect Kick on Connections > Kick first.",
        _ => "sign in with Twitch on Connections > Twitch first.",
    };
}

/// <summary>
/// YouTube and Kick steps. Same handler as the Twitch ones; Cuetra.YouTube and Cuetra.Kick do the
/// talking through ShowHost.YouTube and ShowHost.Kick.
/// </summary>
internal static class PlatformSteps
{
    static ArgSpec Text(string key, string label, bool required = true, string? help = null, string? def = null) =>
        new(key, label, ArgKind.Text, required, help, def);
    static ArgSpec Number(string key, string label, string def, string help) => new(key, label, ArgKind.Number, true, help, def);

    static readonly ArgSpec YouTubeUser = Text("user", "Viewer", help: "Their name as it shows in YouTube chat, or their channel id (starts with UC). %userName% is whoever started this recipe.", def: "%userName%");
    static readonly ArgSpec KickUser = Text("user", "Viewer", help: "Their Kick name. %userName% is whoever started this recipe, %targetUser% the name after a command.", def: "%userName%");
    static readonly ArgSpec KickReason = Text("reason", "Reason", required: false, help: "Shown to your moderators. Up to 100 characters. Optional.");

    public static readonly StepInfo[] YouTube =
    {
        new("youtube.ban", "YouTube", "Ban viewer", "Ban a viewer from your live chat.", [YouTubeUser]),
        new("youtube.timeout", "YouTube", "Timeout viewer", "Stop a viewer chatting in your live chat for a while.", [YouTubeUser, Number("seconds", "Seconds", "300", "From 1 to 86400 (one day).")]),
        new("youtube.delete-message", "YouTube", "Delete message", "Remove one live chat message. %msgId% is the message that started this recipe.", [Text("message", "Message id", def: "%msgId%")]),
        new("youtube.title", "YouTube", "Set stream title", "Change the title of your live broadcast.", [Text("title", "Title", help: "Up to 100 characters.")]),
        new("youtube.description", "YouTube", "Set stream description", "Change the description of your live broadcast.", [Text("description", "Description", help: "Up to 5000 characters.")]),
    };

    public static readonly StepInfo[] Kick =
    {
        new("kick.ban", "Kick", "Ban viewer", "Ban a viewer from your Kick chat.", [KickUser, KickReason]),
        new("kick.timeout", "Kick", "Timeout viewer", "Stop a viewer chatting on Kick for a while.", [KickUser, Number("minutes", "Minutes", "10", "From 1 to 10080 (one week)."), KickReason]),
        new("kick.unban", "Kick", "Unban viewer", "Lift a ban or a timeout on Kick.", [KickUser]),
        new("kick.delete-message", "Kick", "Delete message", "Remove one Kick chat message. %msgId% is the message that started this recipe.", [Text("message", "Message id", def: "%msgId%")]),
        new("kick.title", "Kick", "Set stream title", "Change your Kick stream title.", [Text("title", "Title")]),
        new("kick.category", "Kick", "Set category", "Change your Kick category. Sets %kickCategory% to the name Kick uses.", [Text("category", "Category", help: "Its name as Kick shows it, like Just Chatting. At least 3 letters.")]),
    };
}
