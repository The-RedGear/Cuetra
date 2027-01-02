namespace Cuetra.Core.Recipes;

/// <summary>Voice: a voice from the Voice page or a service, in a searchable list. AudioDevice: where sound plays.</summary>
public enum ArgKind { Text, LongText, Number, Bool, Choice, Recipe, Currency, Timer, Group, Subathon, Personality, Webhook, Voice, AudioDevice, Sound, RewardMode, RewardScene, RewardTag, Goal, Filters, FolderSounds, Color, Icon }

/// <summary>One setting of a step, with what the editor needs to show it.</summary>
public sealed record ArgSpec(string Name, string Label, ArgKind Kind, bool Required = false, string? Help = null, string? Default = null, IReadOnlyList<string>? Choices = null)
{
    /// <summary>Numbers with both set show as a slider in the step editor (still a %variable% with {x}).</summary>
    public int? Min { get; init; }
    public int? Max { get; init; }
    /// <summary>
    /// Where the slider stops when the setting allows more: the slider covers Min to SliderTo, and a
    /// value up to Max (or any, with no Max) can still be typed in the box beside it.
    /// </summary>
    public int? SliderTo { get; init; }
    /// <summary>Slider steps, like 30 for seconds in half minutes.</summary>
    public int Step { get; init; } = 1;
    /// <summary>
    /// For an optional number where leaving it empty means something. A %variable% that comes out
    /// empty then stops the step, so a mistake is never taken for that meaning.
    /// </summary>
    public bool EmptyVariableStops { get; init; }
    /// <summary>"seconds": the slider reads 5 min, 1 min 30 s.</summary>
    public string? Unit { get; init; }
    /// <summary>Only shown in the editor while this switch is on, like Pin for under Pin it.</summary>
    public string? ShownWhen { get; init; }
    /// <summary>
    /// Hidden in the editor while this switch is on, like Pin for while Until the stream ends is on.
    /// Several rules split by ; hide it when any of them holds. A setting that is itself hidden never holds.
    /// </summary>
    public string? HiddenWhen { get; init; }
    /// <summary>A short choice shown as side-by-side buttons instead of a list.</summary>
    public bool Segmented { get; init; }
    /// <summary>"file" or "folder": a Browse button beside the box.</summary>
    public string? Browse { get; init; }
    /// <summary>A small heading above this setting in the step editor, like Sound, so a long step reads in parts.</summary>
    public string? Section { get; init; }
}

public enum StepChildren { None, ThenElse, Inside }

/// <summary>
/// A step as people pick it from the Add menu or search. Category is the area (Twitch), Group the
/// second level (Moderation) for areas big enough to need one. Catalog.Steps sets both from its
/// Places table, so the whole menu is laid out in one spot.
/// </summary>
public sealed record StepInfo(string Kind, string Category, string Title, string Description, IReadOnlyList<ArgSpec> Args, StepChildren Children = StepChildren.None)
{
    public string? Group { get; init; }

    /// <summary>Other names people search for, like Streamer.bot's (argument for Set run variable). Not shown.</summary>
    public string? Also { get; init; }

    public string Path => Group is null ? $"{Category} > {Title}" : $"{Category} > {Group} > {Title}";
}

/// <summary>A kind of trigger people can add.</summary>
/// <summary>Event types Cuetra publishes for what AI apps do, source "cuetra".</summary>
public static class AiEvents
{
    public const string ToolUsed = "ai.tool-used";
    public const string TurnedAway = "ai.turned-away";
    public const string RecipeSaved = "ai.recipe-saved";
}

public sealed record TriggerInfo(string Id, string Category, string Title, string Description, TriggerKind Kind, string? Type = null, string? Source = null)
{
    /// <summary>A second level in the Add menu, like Twitch > Ads.</summary>
    public string? Group { get; init; }

    /// <summary>
    /// True when Cuetra receives this from a real platform today. False ones can be added, edited,
    /// simulated and imported, and they fire as soon as something publishes their source and type.
    /// </summary>
    public bool Live { get; init; } = true;

    /// <summary>
    /// How it arrives live: "twitch-chat" (the Twitch chat connection), "twitch-eventsub" (Twitch
    /// EventSub, needs the streamer signed in) or "cuetra" (Cuetra itself). Null for the built-in ones.
    /// </summary>
    public string? Via { get; init; }

    /// <summary>The run variables this trigger gives a recipe, without percent signs.</summary>
    public IReadOnlyList<string> Variables { get; init; } = Array.Empty<string>();

    /// <summary>Named sets of variables many triggers share, like TwitchUser.</summary>
    public IReadOnlyList<string> Shared { get; init; } = Array.Empty<string>();

    /// <summary>The Streamer.bot version that added it, where known.</summary>
    public string? Since { get; init; }

    /// <summary>Streamer.bot's number for this trigger, so imports land on it.</summary>
    public int? StreamerBotCode { get; init; }

    public string Path => Group is null ? $"{Category} > {Title}" : $"{Category} > {Group} > {Title}";

    /// <summary>Every variable, own ones first, then the shared sets.</summary>
    public IReadOnlyList<string> AllVariables =>
        Variables.Concat(Shared.SelectMany(Catalog.SharedVariables)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public Trigger Create() => new() { Kind = Kind, Type = Type, Source = Source, Command = Kind == TriggerKind.Command ? "!" : null, Timer = Kind == TriggerKind.Timer ? "*" : null };
}

/// <summary>
/// Everything the Add menus and the search boxes offer. Every built-in step has an entry here
/// (a test makes sure), so a new step cannot be added to the engine without showing up in the app.
/// </summary>
public static class Catalog
{
    static readonly string[] OnOff = { "on", "off", "toggle" };
    static readonly string[] WaitUnits = { "milliseconds", "seconds", "minutes", "hours" };

    const string FileHelp = "A full path like C:\\Stream\\raids.txt, or a name like raids.txt for UserData\\Files. Keep viewer text out of paths.";

    public static readonly IReadOnlyList<string> IfOps = new[]
    {
        "equals", "notEquals", "contains", "startsWith", "greaterThan", "lessThan", "atLeast", "atMost", "isEmpty", "notEmpty", "isTrue",
    };

    /// <summary>
    /// Where every step sits in the Add menu: area, then group (null puts it straight in the area,
    /// for areas small enough not to need groups). The order here is the order in the menu. A test
    /// fails if a step is missing, so a new step cannot land loose at the bottom.
    /// </summary>
    const string ViewerHelp = "Leave empty for the viewer who started the recipe, or type a name. %input0% works, for a command like !regular bob.";

    static readonly (string Kind, string Area, string? Group)[] Places =
    [
        ("chat.send", "Chat", null),
        ("chat.wait", "Chat", null),
        ("chat.header.show", "Chat", null),
        ("chat.header.done", "Chat", null),
        ("chat.header.clear", "Chat", null),
        ("discord.send", "Chat", null),


        ("ai.reply", "AI", null),
        ("ai.ask", "AI", null),
        ("ai.summarize", "AI", null),
        ("ai.moderate", "AI", null),
        ("ai.command", "AI", null),

        ("if", "Flow", null),
        ("switch", "Flow", null),
        ("case", "Flow", null),
        ("repeat", "Flow", null),
        ("foreach", "Flow", null),
        ("while", "Flow", null),
        ("loop.break", "Flow", null),
        ("loop.continue", "Flow", null),
        ("group", "Flow", null),
        ("wait", "Flow", null),
        ("cooldown.if", "Flow", null),
        ("cooldown.reset", "Flow", null),
        ("run", "Flow", null),
        ("event.fire", "Flow", null),
        ("stop", "Flow", null),
        ("log", "Flow", null),
        ("comment", "Flow", null),
        ("signal.send", "Flow", null),
        ("signal.wait", "Flow", null),
        ("udp.send", "Flow", null),
        ("command.list", "On and off", null),
        ("command.group.if", "On and off", null),
        ("recipe.group.if", "On and off", null),
        ("step.state", "On and off", null),
        ("step.weight", "On and off", null),

        ("recipe.state", "On and off", null),
        ("recipe.group.state", "On and off", null),
        ("trigger.state", "On and off", null),
        ("command.state", "On and off", null),
        ("command.group.state", "On and off", null),
        ("queue.state", "On and off", null),
        ("recipe.if", "On and off", null),
        ("command.if", "On and off", null),
        ("queue.if", "On and off", null),
        ("queue.count", "On and off", null),
        ("queue.clear", "On and off", null),
        ("queue.force", "On and off", null),
        ("queue.shuffle", "On and off", null),
        ("queue.blocking", "On and off", null),
        ("state.set", "On and off", null),
        ("state.if", "On and off", null),

        ("set", "Variables", "Run variables"),
        ("variable.append", "Variables", "Run variables"),
        ("variable.increment", "Variables", "Run variables"),
        ("variable.default", "Variables", "Run variables"),
        ("input.get", "Variables", "Run variables"),
        ("global.set", "Variables", "Global variables"),
        ("global.add", "Variables", "Global variables"),
        ("global.get", "Variables", "Global variables"),
        ("global.clear-temp", "Variables", "Global variables"),
        ("viewer.set", "Variables", "Viewer variables"),
        ("viewer.add", "Variables", "Viewer variables"),
        ("viewer.clear-temp", "Variables", "Viewer variables"),

        ("group.add", "Viewers", "Groups"),
        ("group.remove", "Viewers", "Groups"),
        ("group.if", "Viewers", "Groups"),
        ("group.list", "Viewers", "Groups"),
        ("group.clear", "Viewers", "Groups"),
        ("watchtime.if", "Viewers", "Watch time"),
        ("watchtime.get", "Viewers", "Watch time"),
        ("watchtime.add", "Viewers", "Watch time"),
        ("watchtime.reset", "Viewers", "Watch time"),
        ("viewer.stats", "Viewers", "Stats"),
        ("viewer.top", "Viewers", "Stats"),
        ("live.get", "Viewers", "Stats"),
        ("summary.get", "Viewers", "Stats"),
        ("viewer.remove", "Viewers", "Stats"),
        ("viewer.profile-image", "Viewers", "Stats"),

        ("text.replace", "Text and math", "Text"),
        ("text.upper", "Text and math", "Text"),
        ("text.lower", "Text and math", "Text"),
        ("text.trim", "Text and math", "Text"),
        ("text.length", "Text and math", "Text"),
        ("math.add", "Text and math", "Math"),
        ("math.subtract", "Text and math", "Math"),
        ("math.multiply", "Text and math", "Math"),
        ("math.divide", "Text and math", "Math"),
        ("math.mod", "Text and math", "Math"),
        ("math.min", "Text and math", "Math"),
        ("math.max", "Text and math", "Math"),
        ("math.round", "Text and math", "Math"),
        ("math.abs", "Text and math", "Math"),
        ("random.integer", "Text and math", "Math"),
        ("random.pick", "Text and math", "Random"),
        ("random.daily", "Text and math", "Random"),

        ("points.add", "Points and timers", "Points"),
        ("points.remove", "Points and timers", "Points"),
        ("points.spend", "Points and timers", "Points"),
        ("points.reserve", "Points and timers", "Points"),
        ("points.refund", "Points and timers", "Points"),
        ("points.keep", "Points and timers", "Points"),
        ("points.get", "Points and timers", "Points"),
        ("points.check", "Points and timers", "Points"),
        ("points.set", "Points and timers", "Points"),
        ("points.reset", "Points and timers", "Points"),
        ("points.transfer", "Points and timers", "Points"),
        ("points.give-all", "Points and timers", "Points"),
        ("points.give-group", "Points and timers", "Points"),
        ("points.multiplier", "Points and timers", "Points"),
        ("points.group-multiplier", "Points and timers", "Points"),
        ("points.currency", "Points and timers", "Points"),
        ("points.top", "Points and timers", "Points"),
        ("rewards.done", "Points and timers", "Rewards"),
        ("rewards.refund", "Points and timers", "Rewards"),
        ("rewards.change", "Points and timers", "Rewards"),
        ("rewards.get", "Points and timers", "Rewards"),
        ("rewards.group", "Points and timers", "Rewards"),
        ("rewards.tag", "Points and timers", "Rewards"),
        ("rewards.mode", "Points and timers", "Rewards"),
        ("rewards.scene", "Points and timers", "Rewards"),
        ("rewards.reset-counts", "Points and timers", "Rewards"),
        ("timer.start", "Points and timers", "Timers"),
        ("timer.pause", "Points and timers", "Timers"),
        ("timer.reset", "Points and timers", "Timers"),
        ("timer.add", "Points and timers", "Timers"),
        ("timer.set", "Points and timers", "Timers"),
        ("timer.create", "Points and timers", "Timers"),
        ("subathon.start", "Points and timers", "Subathon"),
        ("subathon.pause", "Points and timers", "Subathon"),
        ("subathon.add", "Points and timers", "Subathon"),
        ("subathon.end", "Points and timers", "Subathon"),
        ("subathon.happy", "Points and timers", "Subathon"),
        ("subathon.rule", "Points and timers", "Subathon"),
        ("subathon.get", "Points and timers", "Subathon"),
        ("goals.add", "Points and timers", "Goals"),
        ("goals.subtract", "Points and timers", "Goals"),
        ("goals.set", "Points and timers", "Goals"),
        ("goals.target", "Points and timers", "Goals"),
        ("goals.start", "Points and timers", "Goals"),
        ("goals.pause", "Points and timers", "Goals"),
        ("goals.finish", "Points and timers", "Goals"),
        ("goals.reset", "Points and timers", "Goals"),
        ("goals.get", "Points and timers", "Goals"),

        ("giveaway.open", "Giveaways and lists", "Giveaways"),
        ("giveaway.enter", "Giveaways and lists", "Giveaways"),
        ("giveaway.pause", "Giveaways and lists", "Giveaways"),
        ("giveaway.draw", "Giveaways and lists", "Giveaways"),
        ("giveaway.end", "Giveaways and lists", "Giveaways"),
        ("list.add", "Giveaways and lists", "Request lists"),
        ("list.next", "Giveaways and lists", "Request lists"),
        ("list.pass", "Giveaways and lists", "Request lists"),
        ("list.undo", "Giveaways and lists", "Request lists"),
        ("list.show", "Giveaways and lists", "Request lists"),
        ("list.clear", "Giveaways and lists", "Request lists"),
        ("list.skip", "Giveaways and lists", "Request lists"),
        ("vote.open", "Giveaways and lists", "Chat votes"),
        ("vote.close", "Giveaways and lists", "Chat votes"),
        ("vote.show", "Giveaways and lists", "Chat votes"),
        ("score.add", "Giveaways and lists", "Scoreboards"),
        ("score.get", "Giveaways and lists", "Scoreboards"),
        ("score.top", "Giveaways and lists", "Scoreboards"),
        ("score.reset", "Giveaways and lists", "Scoreboards"),
        ("quote.add", "Giveaways and lists", "Quotes"),
        ("quote.get", "Giveaways and lists", "Quotes"),
        ("quote.delete", "Giveaways and lists", "Quotes"),
        ("quote.count", "Giveaways and lists", "Quotes"),
        ("credits.add", "Giveaways and lists", "Credits"),
        ("credits.get", "Giveaways and lists", "Credits"),
        ("credits.roll", "Giveaways and lists", "Credits"),
        ("credits.reset", "Giveaways and lists", "Credits"),

        ("twitch.title", "Twitch", "Channel"),
        ("twitch.category", "Twitch", "Channel"),
        ("twitch.tags", "Twitch", "Channel"),
        ("twitch.branded", "Twitch", "Channel"),
        ("twitch.marker", "Twitch", "Channel"),
        ("twitch.clip", "Twitch", "Channel"),
        ("twitch.clip-download", "Twitch", "Channel"),
        ("twitch.announce", "Twitch", "Chat"),
        ("twitch.chat-mode", "Twitch", "Chat"),
        ("twitch.shield", "Twitch", "Chat"),
        ("twitch.delete-message", "Twitch", "Chat"),
        ("twitch.clear-chat", "Twitch", "Chat"),
        ("twitch.pin", "Twitch", "Chat"),
        ("twitch.pin-get", "Twitch", "Chat"),
        ("twitch.pin-time", "Twitch", "Chat"),
        ("twitch.unpin", "Twitch", "Chat"),
        ("twitch.timeout", "Twitch", "Moderation"),
        ("twitch.ban", "Twitch", "Moderation"),
        ("twitch.unban", "Twitch", "Moderation"),
        ("twitch.warn", "Twitch", "Moderation"),
        ("twitch.vip", "Twitch", "Moderation"),
        ("twitch.mod", "Twitch", "Moderation"),
        ("twitch.suspicious", "Twitch", "Moderation"),
        ("twitch.guest-settings-get", "Twitch", "Guest Star"),
        ("twitch.guest-settings", "Twitch", "Guest Star"),
        ("twitch.guest-session-get", "Twitch", "Guest Star"),
        ("twitch.guest-session-create", "Twitch", "Guest Star"),
        ("twitch.guest-session-end", "Twitch", "Guest Star"),
        ("twitch.guest-invites", "Twitch", "Guest Star"),
        ("twitch.guest-invite", "Twitch", "Guest Star"),
        ("twitch.guest-invite-delete", "Twitch", "Guest Star"),
        ("twitch.guest-slot", "Twitch", "Guest Star"),
        ("twitch.guest-slot-move", "Twitch", "Guest Star"),
        ("twitch.guest-slot-delete", "Twitch", "Guest Star"),
        ("twitch.guest-slot-settings", "Twitch", "Guest Star"),
        ("twitch.power-up-get", "Twitch", "Power-ups"),
        ("twitch.power-up-create", "Twitch", "Power-ups"),
        ("twitch.power-up-update", "Twitch", "Power-ups"),
        ("twitch.power-up-enabled", "Twitch", "Power-ups"),
        ("twitch.power-up-paused", "Twitch", "Power-ups"),
        ("twitch.power-up-delete", "Twitch", "Power-ups"),
        ("twitch.shoutout", "Twitch", "Raids and shoutouts"),
        ("twitch.raid", "Twitch", "Raids and shoutouts"),
        ("twitch.raid-cancel", "Twitch", "Raids and shoutouts"),
        ("twitch.ad", "Twitch", "Ads"),
        ("twitch.ad-snooze", "Twitch", "Ads"),
        ("twitch.ad-schedule", "Twitch", "Ads"),
        ("twitch.ad-if-running", "Twitch", "Ads"),
        ("twitch.ad-if-snoozes", "Twitch", "Ads"),
        ("twitch.ad-if-soon", "Twitch", "Ads"),
        ("twitch.ad-wait", "Twitch", "Ads"),
        ("twitch.poll-create", "Twitch", "Polls and predictions"),
        ("twitch.poll-end", "Twitch", "Polls and predictions"),
        ("twitch.poll-get", "Twitch", "Polls and predictions"),
        ("twitch.prediction-create", "Twitch", "Polls and predictions"),
        ("twitch.prediction-lock", "Twitch", "Polls and predictions"),
        ("twitch.prediction-resolve", "Twitch", "Polls and predictions"),
        ("twitch.prediction-cancel", "Twitch", "Polls and predictions"),
        ("twitch.prediction-get", "Twitch", "Polls and predictions"),
        ("youtube.title", "YouTube", "Channel"),
        ("youtube.description", "YouTube", "Channel"),
        ("youtube.broadcaster", "YouTube", "Look up"),
        ("youtube.poll-create", "YouTube", "Polls"),
        ("youtube.poll-end", "YouTube", "Polls"),
        ("youtube.delete-message", "YouTube", "Moderation"),
        ("youtube.timeout", "YouTube", "Moderation"),
        ("youtube.ban", "YouTube", "Moderation"),
        ("kick.title", "Kick", "Channel"),
        ("kick.category", "Kick", "Channel"),
        ("kick.delete-message", "Kick", "Moderation"),
        ("kick.timeout", "Kick", "Moderation"),
        ("kick.ban", "Kick", "Moderation"),
        ("kick.unban", "Kick", "Moderation"),
        ("kick.broadcaster", "Kick", "Look up"),
        ("kick.random-viewers", "Kick", "Look up"),
        ("kick.user-info", "Kick", "Look up"),
        ("twitch.followers", "Twitch", "Look up"),
        ("twitch.follow-age", "Twitch", "Look up"),
        ("twitch.subscribers", "Twitch", "Look up"),
        ("twitch.latest-subscriber", "Twitch", "Look up"),
        ("twitch.sub-counter-get", "Twitch", "Look up"),
        ("twitch.sub-counter-set", "Twitch", "Look up"),
        ("twitch.broadcaster", "Twitch", "Look up"),
        ("twitch.stream-info", "Twitch", "Look up"),
        ("twitch.team", "Twitch", "Look up"),
        ("twitch.random-viewers", "Twitch", "Look up"),
        ("twitch.present-viewer", "Twitch", "Look up"),
        ("twitch.charity", "Twitch", "Look up"),
        ("twitch.user-info", "Twitch", "Look up"),
        ("pronouns.get", "Twitch", "Look up"),

        ("obs.scene", "OBS Studio", null),
        ("obs.source", "OBS Studio", null),
        ("obs.filter", "OBS Studio", null),
        ("obs.text", "OBS Studio", null),
        ("obs.mute", "OBS Studio", null),
        ("obs.stream", "OBS Studio", null),
        ("obs.record", "OBS Studio", null),
        ("obs.replay", "OBS Studio", null),
        ("obs.transition", "OBS Studio", null),
        ("obs.studio-mode", "OBS Studio", null),
        ("obs.preview-scene", "OBS Studio", null),
        ("obs.transition-now", "OBS Studio", null),
        ("obs.chapter", "OBS Studio", null),
        ("obs.screenshot", "OBS Studio", null),
        ("obs.get-scene", "OBS Studio", null),
        ("obs.status", "OBS Studio", null),
        ("obs.item-properties", "OBS Studio", null),
        ("obs.raw", "OBS Studio", null),
        ("obs.hide-all", "OBS Studio", null),
        ("obs.random-source", "OBS Studio", null),
        ("obs.flip", "OBS Studio", null),
        ("obs.rotate", "OBS Studio", null),
        ("obs.browser-url", "OBS Studio", null),
        ("obs.image", "OBS Studio", null),
        ("obs.color", "OBS Studio", null),
        ("obs.media-file", "OBS Studio", null),
        ("obs.media", "OBS Studio", null),
        ("obs.volume", "OBS Studio", null),
        ("obs.monitor", "OBS Studio", null),
        ("obs.audio-track", "OBS Studio", null),
        ("obs.audio-if", "OBS Studio", null),
        ("obs.audio-get", "OBS Studio", null),
        ("obs.random-filter", "OBS Studio", null),
        ("obs.filters-off", "OBS Studio", null),
        ("slobs.scene", "Streamlabs Desktop", null),
        ("slobs.source", "Streamlabs Desktop", null),
        ("slobs.mute", "Streamlabs Desktop", null),
        ("slobs.unmute", "Streamlabs Desktop", null),
        ("slobs.stream", "Streamlabs Desktop", null),
        ("slobs.record", "Streamlabs Desktop", null),
        ("slobs.get-scene", "Streamlabs Desktop", null),
        ("slobs.filter", "Streamlabs Desktop", null),
        ("slobs.scene-filter", "Streamlabs Desktop", null),
        ("slobs.random-filter", "Streamlabs Desktop", null),
        ("slobs.filters-off", "Streamlabs Desktop", null),
        ("slobs.hide-group", "Streamlabs Desktop", null),
        ("slobs.random-source", "Streamlabs Desktop", null),
        ("slobs.flip", "Streamlabs Desktop", null),
        ("slobs.rotate", "Streamlabs Desktop", null),
        ("slobs.browser-url", "Streamlabs Desktop", null),
        ("slobs.text", "Streamlabs Desktop", null),
        ("meld.scene", "Meld Studio", null),
        ("meld.layer", "Meld Studio", null),
        ("meld.mute", "Meld Studio", null),
        ("meld.stream", "Meld Studio", null),
        ("meld.record", "Meld Studio", null),
        ("meld.get-scene", "Meld Studio", null),
        ("meld.status", "Meld Studio", null),
        ("meld.clip", "Meld Studio", null),
        ("meld.screenshot", "Meld Studio", null),
        ("meld.screenshot-vertical", "Meld Studio", null),
        ("meld.effect", "Meld Studio", null),
        ("meld.browser-url", "Meld Studio", null),
        ("meld.media", "Meld Studio", null),
        ("meld.layer-mute", "Meld Studio", null),

        ("tts.speak", "Voice", null),
        ("tts.read-chat", "Voice", null),
        ("tts.viewer-voice", "Voice", null),
        ("tts.voice-for", "Voice", null),
        ("tts.wait", "Voice", null),
        ("tts.save", "Voice", null),
        ("tts.control", "Voice", null),
        ("tts.stop", "Voice", null),
        ("tts.voices", "Voice", null),
        ("tts.queue", "Voice", null),
        ("sound.play", "Sound", null),
        ("sound.stop", "Sound", null),
        ("sound.keyword", "Sound", null),
        ("overlay.send", "Overlays", null),
        (global::Cuetra.Core.Recipes.Steps.WebSocketBroadcastStep.StepKind, "Overlays", null),
        ("canvas.show", "Overlays", null),
        ("canvas.place", "Overlays", null),
        ("canvas.text", "Overlays", null),
        ("canvas.play", "Overlays", null),
        ("canvas.stop", "Overlays", null),
        ("canvas.reset", "Overlays", null),
        ("widget.turn", "Overlays", null),
        ("pngtuber.avatar", "PNG Tuber", null),
        ("pngtuber.visible", "PNG Tuber", null),
        ("pngtuber.show-animation", "PNG Tuber", null),
        ("pngtuber.expression", "PNG Tuber", null),
        ("pngtuber.reset", "PNG Tuber", null),
        ("pngtuber.talk", "PNG Tuber", null),
        ("pngtuber.next", "PNG Tuber", null),
        ("pngtuber.setting", "PNG Tuber", null),
        ("pngtuber.expression-setting", "PNG Tuber", null),
        ("pngtuber.add-expression", "PNG Tuber", null),
        ("pngtuber.remove-expression", "PNG Tuber", null),
        ("pngtuber.picture", "PNG Tuber", null),
        ("pngtuber.voice-look", "PNG Tuber", null),
        ("pngtuber.get", "PNG Tuber", null),
        ("pngtuber.part-show", "PNG Tuber", null),
        ("pngtuber.part-picture", "PNG Tuber", null),
        ("pngtuber.part-place", "PNG Tuber", null),
        ("pngtuber.move-play", "PNG Tuber", null),
        ("pngtuber.move-stop", "PNG Tuber", null),
        ("pngtuber.motion", "PNG Tuber", null),
        ("pngtuber.motion-tune", "PNG Tuber", null),
        ("pngtuber.blink", "PNG Tuber", null),
        ("pngtuber.filter-add", "PNG Tuber", null),
        ("pngtuber.filter-remove", "PNG Tuber", null),
        ("pngtuber.filter-amount", "PNG Tuber", null),

        ("web.fetch", "Files and web", null),
        ("file.read", "Files and web", null),
        ("file.write", "Files and web", null),
        ("ifttt.send", "Files and web", null),
        ("ifttt.send-json", "Files and web", null),
        ("file.exists", "Files and web", null),
        ("file-tail.state", "Files and web", null),
        ("file-watcher.state", "Files and web", null),
        ("process-watcher.state", "Files and web", null),
        ("websocket-client.send", "Files and web", null),
        ("websocket-client.state", "Files and web", null),
        ("websocket-server.send", "Files and web", null),
        ("websocket-server.state", "Files and web", null),
        ("streamdeck.set-title", "Stream Deck", null),
        ("streamdeck.set-background", "Stream Deck", null),
        ("streamdeck.set-state", "Stream Deck", null),
        ("streamdeck.toggle-state", "Stream Deck", null),
        ("streamdeck.set-value", "Stream Deck", null),
        ("streamdeck.show-ok", "Stream Deck", null),
        ("streamdeck.show-alert", "Stream Deck", null),
        ("lumia.command", "Lumia Stream", null),
        ("lumia.color", "Lumia Stream", null),
        ("lumia.default", "Lumia Stream", null),
        ("vts.hotkey", "VTube Studio", null),
        ("vts.expression", "VTube Studio", null),
        ("vts.model", "VTube Studio", null),
        ("vts.move", "VTube Studio", null),
        ("vts.tint", "VTube Studio", null),
        ("vts.get-model", "VTube Studio", null),

        ("midi.note-on", "This PC", null),
        ("midi.control-change", "This PC", null),
        ("midi.send", "This PC", null),
        ("voice-control.listen", "This PC", null),
        ("voice-control.command-state", "This PC", null),

        ("keys.press", "This PC", null),
        ("window.get", "This PC", null),
        ("stt.listen", "This PC", null),
        ("stt.stop", "This PC", null),
        ("stt.captions", "This PC", null),
        ("notify.show", "This PC", null),

        ("code.python", "Code", null),
        ("code.csharp", "Code", null),
        ("code.csharp-method", "Code", null),
        ("code.javascript", "Code", null),
        ("code.program", "Code", null),
    ];

    /// <summary>The area steps go to when Places forgets them. A test keeps it empty.</summary>
    public const string Unplaced = "Other";

    /// <summary>Every step, in menu order, with its area and group from Places.</summary>
    public static readonly IReadOnlyList<StepInfo> Steps = Place(Definitions());

    /// <summary>The kinds Places lists that no step has, for the test.</summary>
    internal static IEnumerable<string> PlacesWithoutStep => Places.Select(p => p.Kind).Except(Definitions().Select(s => s.Kind), StringComparer.OrdinalIgnoreCase);

    static IReadOnlyList<StepInfo> Place(IReadOnlyList<StepInfo> defined)
    {
        var order = Places.Select((p, i) => (p, i)).ToDictionary(x => x.p.Kind, x => x, StringComparer.OrdinalIgnoreCase);
        return defined
            .Select(s => order.TryGetValue(s.Kind, out var at)
                ? (Info: s with { Category = at.p.Area, Group = at.p.Group }, Index: at.i)
                : (Info: s with { Category = Unplaced, Group = null }, Index: int.MaxValue))
            .OrderBy(x => x.Index)
            .Select(x => x.Info)
            .ToArray();
    }

    static IReadOnlyList<StepInfo> Definitions() => new StepInfo[]
    {
        new("chat.send", "Chat", "Send message", "Says something in chat, as your bot or as you, and can pin it. Sets %messageId%, %sentAs% and %pinnedUntil%.", new ArgSpec[]
        {
            new("text", "Message", ArgKind.LongText, true, "Use %variables%, like Hi %user%!") { Max = 500 },
            new("bot", "Send as bot", ArgKind.Bool, Default: "true", Help: "Off: sends as you, the broadcaster."),
            new("fallback", "Fall back to broadcaster", ArgKind.Bool, Default: "true", Help: "With no bot signed in, send as you instead of failing.") { ShownWhen = "bot" },
            new("pin", "Pin it", ArgKind.Bool, Help: "Twitch only. Whoever sends it must be you or a mod."),
            new("pinUntilEnd", "Until the stream ends", ArgKind.Bool) { ShownWhen = "pin" },
            new("pinFor", "Pin for", ArgKind.Number, Default: "300") { Min = Chat.SendOptions.MinPin, Max = Chat.SendOptions.MaxPin, Step = 30, Unit = "seconds", ShownWhen = "pin", HiddenWhen = "pinUntilEnd" },
            new("reply", "Reply to the viewer", ArgKind.Bool, Help: "Shows as a reply to the message that started the recipe."),
            new("optional", "Keep going if sending fails", ArgKind.Bool),
            new("channel", "Channel", ArgKind.Text, Help: "Leave empty for your own channel."),
        }),
        new("ai.reply", "AI", "AI reply", "Asks Claude or ChatGPT to answer in your bot's personality and sends it to chat. It knows your variables, the viewer's stats, the leaderboards and recent chat, and works them into its answer. Only runs when a recipe gets here, like on !ask. Read it aloud can wait until the answer has been said. Sets %aiReply%.", new ArgSpec[]
        {
            new("ask", "What to answer", ArgKind.Text, Help: "Empty: what the viewer typed after the command (%rawInput%).", Default: "%rawInput%"),
            new("service", "AI service", ArgKind.Choice, Help: "Claude, ChatGPT or OpenRouter. Default: the one picked on Connections > AI services.", Default: "Default", Choices: new[] { "Default", "Claude", "ChatGPT", "OpenRouter" }),
            new("personality", "Personality", ArgKind.Personality, Help: "A saved personality from Connections > AI services. Empty: your default. Takes a %variable% with its name."),
            new("extra", "Add for this step", ArgKind.LongText, Help: "Added to the personality for this step only, like Mention the raid count."),
            new("longest", "Longest reply", ArgKind.Number, Help: "Characters, 50 to 500. Empty: the personality's limit."),
            new("knowVars", "Let it see your variables", ArgKind.Bool, Default: "true", Help: "The AI gets your global variables, like the song playing, so it can answer \"what song is this?\". Names with token, secret or password in them are never sent."),
            new("onlyVars", "Only these variables", ArgKind.Text, Help: "Names, comma separated, like song, artist. Empty: all of them (the newest 80).") { ShownWhen = "knowVars" },
            new("knowStats", "Let it see viewer stats", ArgKind.Bool, Default: "true", Help: "The AI gets what the Leaderboard knows about the viewer asking (points, watch time, how many times they redeemed each reward or used each command, their place on each board) and the top 5 of each board, so it can answer \"how many times have I redeemed Hydrate?\" or \"who has the most points?\"."),
            new("chatMemory", "Recent chat to remember", ArgKind.Number, Default: "20", Help: "The last chat messages from the past 2 hours, so it knows what chat is talking about. 0: none.") { Min = 0, Max = Ai.AiContext.MaxChatLines, Step = 5, Unit = "messages" },
            new("send", "Send it to chat", ArgKind.Bool, Default: "true", Help: "Off: only sets %aiReply% for a later step."),
            new("bot", "Send as bot", ArgKind.Bool, Default: "true") { ShownWhen = "send" },
            new("reply", "Reply to the viewer", ArgKind.Bool) { ShownWhen = "send" },
            new("speak", "Read it aloud", ArgKind.Bool, Help: "Also says the answer in the speech queue on the Voice page."),
            new("speakVoice", "Read it aloud with", ArgKind.Text, Help: "A voice from Voice > Voices. Empty: your default voice.") { ShownWhen = "speak" },
            new("wait", "Wait until it ends", ArgKind.Bool, Default: "false", Help: "On: the next step waits until the answer has been said. Off: the recipe carries on while it is read.") { ShownWhen = "speak" },
            new("waitAll", "Wait for its whole queue", ArgKind.Bool, Default: "false", Help: global::Cuetra.Core.Recipes.Steps.SpeechStep.WaitAllHelp) { ShownWhen = "wait" },
        }),
        new("ai.ask", "AI", "Ask AI", "Asks Claude or ChatGPT anything and keeps the answer in a variable for later steps. Sends nothing by itself. Sets %aiReply% (or the name you pick).", new ArgSpec[]
        {
            new("prompt", "Ask", ArgKind.LongText, true, "Use %variables%, like Write a one line welcome for %user%, who plays %game%."),
            new("service", "AI service", ArgKind.Choice, Help: "Claude, ChatGPT or OpenRouter. Default: the one picked on Connections > AI services.", Default: "Default", Choices: new[] { "Default", "Claude", "ChatGPT", "OpenRouter" }),
            new("personality", "Personality", ArgKind.Personality, Help: "A saved personality to answer as. Empty: a plain answer. Default: your default personality."),
            new("instructions", "Instructions", ArgKind.LongText, Help: "How to answer this question, added after the personality."),
            new("longest", "Longest answer", ArgKind.Number, Help: "Characters, 20 to 4000.", Default: "500"),
            new("saveAs", "Save the answer as", ArgKind.Text, Help: "A variable name. Empty: aiReply."),
        }),
        new("ai.summarize", "AI", "Summarize chat", "Sums up the last chat messages, for a recap when you come back from a break or for a mod. Sets %aiSummary% and %aiMessages%.", new ArgSpec[]
        {
            new("last", "Messages to read", ArgKind.Number, Default: "50") { Min = 5, Max = 300, Step = 5, Unit = "messages" },
            new("focus", "Focus on", ArgKind.LongText, Help: "Optional, like questions people asked or anything about the giveaway."),
            new("service", "AI service", ArgKind.Choice, Help: "Claude, ChatGPT or OpenRouter. Default: the one picked on Connections > AI services.", Default: "Default", Choices: new[] { "Default", "Claude", "ChatGPT", "OpenRouter" }),
            new("personality", "Personality", ArgKind.Personality, Help: "Write the summary in a saved personality's voice. Empty: plain."),
            new("longest", "Longest summary", ArgKind.Number, Help: "Characters. Up to 500 when it goes to chat, 4000 otherwise."),
            new("send", "Send it to chat", ArgKind.Bool, Default: "false"),
        }),
        new("ai.moderate", "AI", "If AI flags a message", "Claude or ChatGPT checks a message against your rules. The True result runs when it breaks them: put a timeout or delete step there. Sets %aiFlagged% and %aiReason%.", new ArgSpec[]
        {
            new("service", "AI service", ArgKind.Choice, Help: "Claude, ChatGPT or OpenRouter. Default: the one picked on Connections > AI services.", Default: "Default", Choices: new[] { "Default", "Claude", "ChatGPT", "OpenRouter" }),
            new("message", "Message", ArgKind.Text, Help: "Empty: the chat message that started the recipe (%rawInput%)."),
            new("rules", "Your rules", ArgKind.LongText, Help: "Empty: no hate, slurs, harassment, sexual content, spam or scam links."),
        }, StepChildren.ThenElse),
        new("ai.command", "AI", "AI: do what I said", "Say or type what you want, like lightning strike on sniper, or give bob 500 coins then play the airhorn, and Claude or ChatGPT picks up to 5 of the recipes you allow, in order, with the viewer each is about and anything else it needs, like an amount. Cuetra checks them all before any runs: only recipes on your list, and a viewer in chat or on the Leaderboard whose name fits. Each recipe runs as if its chat command was typed: %targetUser% and %input0% are the viewer, %input1% on are the other words, like 500. Recipes on Ask first wait for you to say yes. Put it in a recipe with a Voice control Command trigger set to Start, like Hey Cuetra, or after Listen for speech in a recipe a Stream Deck button or hotkey runs, for push to talk. Sets %aiCommandReply% (what to say back), %aiCommandRan%, %aiCommandWaiting% (it asked you to say yes), %aiCommandCount%, %aiCommandRecipe%, %aiCommandViewer%, %aiCommandInput% and %aiCommandProblem%.", new ArgSpec[]
        {
            new("recipes", "Recipes it may run", ArgKind.Text, true, "Group, tag or recipe names, comma separated, like Combat, Voice AI. A tag picks every recipe that has it, in any group. Turned-off recipes are never picked."),
            new("confirm", "Ask first", ArgKind.Text, Help: "Group, tag or recipe names, comma separated, or all. Before one of these runs it asks \"Are you sure?\" and waits 30 seconds for you to say yes, through this same recipe. Empty: never asks."),
            new("heard", "What was said", ArgKind.Text, Help: "Empty: what Listen for speech heard (%speechText%), else the words after the voice command (%spokenTextInput%), else what was typed after a chat command (%rawInput%)."),
            new("service", "AI service", ArgKind.Choice, Help: "Claude, ChatGPT or OpenRouter. Default: the one picked on Connections > AI services.", Default: "Default", Choices: new[] { "Default", "Claude", "ChatGPT", "OpenRouter" }),
            new("personality", "Personality", ArgKind.Personality, Help: "The voice it answers in. Empty: your default personality."),
        }),
        new("log", "Core", "Write to Activity", "Adds a note to Activity. Handy for checking what a recipe is doing.", new ArgSpec[]
        {
            new("message", "Note", ArgKind.LongText, true),
        }),
        new("wait", "Core", "Delay", "Pauses the recipe for a chosen time before the next step. Empty or 0 goes straight on.", new ArgSpec[]
        {
            new("amount", "How long", ArgKind.Number, Help: "A number, or a %variable%. Empty or 0: no pause. Up to 24 hours.", Default: "1"),
            new("unit", "Unit", ArgKind.Choice, Default: "seconds", Choices: WaitUnits) { Segmented = true },
        }),
        new("run", "Core", "Run another recipe", "Runs a recipe right here, with the same variables, then carries on. A recipe that is turned off is skipped.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("to", "Switch to", ArgKind.Text, Help: "For a switch, cycle or other recipe with states: on, off, flip, next, previous or a state's name. Empty does what its triggers do."),
        }),
        new("event.fire", "Core", "Fire custom event", "Starts every recipe with a Custom event trigger for this name, at the same time as this one carries on. They get this run's variables, %eventName% and any values you add.", new ArgSpec[]
        {
            new("name", "Event name", ArgKind.Text, true, "Like round-won. The Custom event trigger listens for the same name."),
            new("values", "Add values", ArgKind.LongText, Help: "One per line, like winner=%user%. Each becomes a variable in the recipes that start."),
            new("pass", "Pass this run's variables on", ArgKind.Bool, Default: "true"),
        }),
        new("discord.send", "Discord", "Post to Discord", "Posts a message to a Discord channel through a webhook you saved on Connections > Discord, like a going-live note or a raid shout. Simulated runs post nothing.", new ArgSpec[]
        {
            new("webhook", "Webhook", ArgKind.Webhook, true, "A webhook saved on Connections > Discord. Takes a %variable% with its name."),
            new("message", "Message", ArgKind.LongText, true, "Up to 2000 characters. %variables% work, like %user% just raided with %viewers% viewers."),
            new("username", "Post as", ArgKind.Text, Help: "A name to show instead of the webhook's own. Empty: the webhook's name."),
            new("avatar", "Picture address", ArgKind.Text, Help: "An https:// image address to show instead of the webhook's picture. Empty: its own."),
            new("pings", "Allow @everyone and pings", ArgKind.Bool, Help: "Off: @everyone, @here and role pings in the message stay plain text, so a viewer's words cannot ping your server.", Default: "false"),
        }),
        new("stop", "Core", "Stop", "Ends the recipe here. Not an error.", Array.Empty<ArgSpec>()),
        new("if", "Logic", "If / else", "Runs one set of steps when something is true, another when it is not.", new ArgSpec[]
        {
            new("left", "Value", ArgKind.Text, true, "Usually a variable, like %input0% or %balance%."),
            new("op", "Is", ArgKind.Choice, true, Default: "equals", Choices: IfOps),
            new("right", "Compared to", ArgKind.Text, Help: "Not needed for isEmpty, notEmpty and isTrue."),
        }, StepChildren.ThenElse),
        new("switch", "Logic", "Switch", "Compares one value with the Case steps inside it and runs the first case that matches, ignoring capitals. A case marked Otherwise runs when none match. Sets %switchMatched%.", new ArgSpec[]
        {
            new("value", "Value", ArgKind.Text, true, "Usually a variable, like %input0%."),
        }, StepChildren.Inside),
        new("case", "Logic", "Case", "One case inside a Switch. Its steps run when the Switch value is one of these.", new ArgSpec[]
        {
            new("values", "Matches", ArgKind.Text, Help: "One or more, separated by commas, like red, blue. Numbers match as numbers.") { HiddenWhen = "otherwise" },
            new("otherwise", "Otherwise: runs when no other case matches", ArgKind.Bool, Default: "false"),
        }, StepChildren.Inside),
        new("repeat", "Logic", "Repeat", "Runs the steps inside a number of times. %loopIndex% counts from 0, %loopCount% from 1.", new ArgSpec[]
        {
            new("times", "Times", ArgKind.Number, true, Default: "3"),
        }, StepChildren.Inside),
        new("foreach", "Logic", "For each", "Runs the steps inside once for each entry in a list, like %groupMembers%, with the entry in %item%. Also sets %itemTotal%, %loopIndex% and %loopCount%.", new ArgSpec[]
        {
            new("items", "List", ArgKind.LongText, true, "Entries separated by commas or one per line."),
            new("separator", "Separated by", ArgKind.Text, Help: "Empty: commas and new lines. Or something like | or ;"),
            new("name", "Variable name", ArgKind.Text, Help: "Empty: item, so %item%. Without percent signs.", Default: ""),
            new("limit", "Most entries", ArgKind.Number, Default: "100"),
        }, StepChildren.Inside),
        new("while", "Logic", "While", "Runs the steps inside again and again while the condition is true. It is checked before each time round, with the latest variables. %loopIndex% counts from 0.", new ArgSpec[]
        {
            new("left", "Value", ArgKind.Text, true, "Usually a variable that a step inside changes, like %tries%."),
            new("op", "Is", ArgKind.Choice, true, Default: "lessThan", Choices: IfOps),
            new("right", "Compared to", ArgKind.Text),
            new("limit", "Most times round", ArgKind.Number, Default: "100", Help: "A safety limit. Past it the loop stops with an error in Activity."),
        }, StepChildren.Inside),
        new("file.read", "Files", "Read file", "Reads a text file: all of it into %fileText%, every line into %fileLine1% and on, one line by number, or a random line into %fileLine%. Always sets %fileLineCount%.", new ArgSpec[]
        {
            new("path", "File", ArgKind.Text, true, FileHelp),
            new("read", "Read", ArgKind.Choice, Default: "whole file", Choices: new[] { "whole file", "every line", "random line", "line number" }),
            new("line", "Line number", ArgKind.Number, Default: "1") { ShownWhen = "read=line number" },
        }),
        new("file.write", "Files", "Write file", "Adds a line to a text file, like a log of every raid, or replaces what is in it, like a now-playing file for OBS. Simulated runs write nothing.", new ArgSpec[]
        {
            new("path", "File", ArgKind.Text, true, FileHelp),
            new("text", "Text", ArgKind.LongText),
            new("mode", "How", ArgKind.Choice, Default: "add a line", Choices: new[] { "add a line", "add text", "replace" }),
            new("createFolders", "Make the folder if it is missing", ArgKind.Bool, Default: "true"),
        }),
        new("file.exists", "Files", "If file exists", "Runs one set of steps when the file or folder is there, another when it is not. Sets %fileExists% and %folderExists%.", new ArgSpec[]
        {
            new("path", "File or folder", ArgKind.Text, true, FileHelp),
            new("kind", "Look for", ArgKind.Choice, Default: "file or folder", Choices: new[] { "file or folder", "file", "folder" }),
        }, StepChildren.ThenElse),
        new("rewards.done", "Rewards", "Mark redemption done", "Marks a redemption from the Rewards page done, like the check mark in its queue. For Twitch redemptions Twitch is told too. %redemptionId% is the one that started this recipe.", new ArgSpec[]
        {
            new("redemption", "Redemption", ArgKind.Text, true, "Its id. %redemptionId% is the one that started a Reward redeemed recipe.", "%redemptionId%"),
        }),
        new("rewards.refund", "Rewards", "Refund redemption", "Gives the points back for a redemption: Cuetra points to the viewer's balance, Channel Points through Twitch. Use it when a reward can't happen, like a song that isn't allowed.", new ArgSpec[]
        {
            new("redemption", "Redemption", ArgKind.Text, true, "Its id. %redemptionId% is the one that started a Reward redeemed recipe.", "%redemptionId%"),
        }),
        new("rewards.change", "Rewards", "Change reward", "Turns a reward on or off, pauses or resumes it, or changes its price, name, description, color, cooldown or limits. Twitch follows when the reward is on Twitch. Sets %rewardEnabled% and %rewardPaused%.", new ArgSpec[]
        {
            new("reward", "Reward", ArgKind.Text, true, "Its name on the Rewards page."),
            new("change", "Change", ArgKind.Choice, true, Default: "pause", Choices: global::Cuetra.Core.Recipes.Steps.RewardSteps.Changes),
            new("value", "New value", ArgKind.Text, false, "A price of at least 1; a name; a description; a color like #9146FF; seconds for a cooldown; or a limit, where 0 means none.") { ShownWhen = "change=Twitch price|points price|rename|description|color|cooldown|max per stream|max per viewer" },
        }),
        new("rewards.get", "Rewards", "Get reward info", "Sets %rewardName%, %rewardDescription%, %rewardEnabled%, %rewardPaused%, %rewardTwitchPrice%, %rewardPointsPrice%, %rewardCooldown%, %rewardMaxPerStream%, %rewardMaxPerViewer%, %rewardRedeemed% (this stream), %rewardCounter%, %rewardColor% and %rewardGroup%.", new ArgSpec[]
        {
            new("reward", "Reward", ArgKind.Text, true, "Its name on the Rewards page."),
        }),
        new("rewards.group", "Rewards", "Change reward group", "Turns on, turns off, pauses or resumes every reward in a group from the Rewards page, like all game rewards when you switch games. Sets %rewardCount%.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Text, true, "The group set on the rewards."),
            new("change", "Change", ArgKind.Choice, true, Default: "pause", Choices: global::Cuetra.Core.Recipes.Steps.RewardSteps.Switches),
        }),
        new("rewards.tag", "Rewards", "Change reward tag", "Turns on, turns off, pauses or resumes every reward with a tag, once, the same as doing each one by hand. To turn them off only for a while, pick the tag in a stream mode instead. Sets %rewardCount%.", new ArgSpec[]
        {
            new("tag", "Tag", ArgKind.RewardTag, true, "A tag from Modes > Tags."),
            new("change", "Change", ArgKind.Choice, true, Default: "pause", Choices: global::Cuetra.Core.Recipes.Steps.RewardSteps.TagChanges),
        }),
        new("rewards.mode", "Rewards", "Set stream mode", "Puts the stream in a mode from Modes, or back in Normal. The mode turns off the rewards and commands you picked for it. Sets %streamMode%.", new ArgSpec[]
        {
            new("mode", "Mode", ArgKind.RewardMode, true, "A mode from Modes, or Normal."),
        }),
        new("rewards.scene", "Rewards", "Set reward scene", "Sets the current scene on Rewards > Scenes, using a scene you created. Empty means no scene. Rewards follow their scene rules. Sets %rewardScene%.", new ArgSpec[]
        {
            new("scene", "Scene", ArgKind.RewardScene, false, "A scene from Rewards > Scenes. Leave empty for no scene."),
        }),
        new("rewards.reset-counts", "Rewards", "Start reward counts over", "Every reward's per-stream count starts over, as if you just went live, so max per stream and max per viewer count from now. Counts a reward keeps between streams stay. Name one reward to start all of its counts over, kept ones too.", new ArgSpec[]
        {
            new("reward", "Reward", ArgKind.Text, false, "Empty: every reward. Or its name on the Rewards page."),
        }),
        new("recipe.state", "Recipes", "Turn recipe on or off", "Turns a recipe on or off, like the switch on the Recipes page. It stays that way after a restart. A run already going finishes. Sets %recipeEnabled%.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: OnOff),
        }),
        new("recipe.group.state", "Recipes", "Turn recipe group on or off", "Turns every recipe in a group on or off at once. Toggle turns them all off when any is on. Sets %recipeCount%.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Text, true, "The group name from the Recipes page, like Games."),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: OnOff),
        }),
        new("trigger.state", "Recipes", "Turn trigger on or off", "Turns one trigger of a recipe on or off, and keeps the rest. Sets %triggerEnabled%.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("trigger", "Trigger", ArgKind.Text, true, "Its number in the recipe (1 is the first), its command like !hello, or its name."),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: OnOff),
        }),
        new("command.state", "Recipes", "Turn command on or off", "Turns a chat command on or off wherever it is, by what viewers type. Sets %commandEnabled%.", new ArgSpec[]
        {
            new("command", "Command", ArgKind.Text, true, "As typed in chat, like !hello. Aliases work too."),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: OnOff),
        }),
        new("command.group.state", "Recipes", "Turn command group on or off", "Turns every command in a group from the Commands page on or off, like all game commands when you switch games. Sets %commandCount%.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Text, true, "The group name from the Commands page."),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: OnOff),
        }),
        new("queue.state", "Recipes", "Pause or resume queue", "Pauses a queue, so its recipes wait, or lets it go again. Recipes set to Always Run still run. Sets %queuePaused%.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
            new("action", "Action", ArgKind.Choice, Default: "pause", Choices: new[] { "pause", "resume", "toggle" }),
        }),
        new("queue.count", "Recipes", "Count queue", "Sets %queueWaiting% (runs waiting their turn or for a resume), %queueRunning%, %queuePaused% and %queueBlocking% for a queue.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
        }),
        new("queue.clear", "Recipes", "Clear queue", "Drops every run waiting on a queue, like a backlog of alerts after a raid. Runs already going finish. Sets %queueCleared%.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
        }),
        new("queue.force", "Recipes", "Start a waiting run now", "Starts one run waiting on a queue right away, even when the queue is busy or paused: the next in line, or one at random. Sets %queueStarted% to its recipe's name, empty when nothing waited.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
            new("which", "Which", ArgKind.Choice, Default: "next", Choices: new[] { "next", "random" }),
        }),
        new("queue.shuffle", "Recipes", "Shuffle queue", "Puts the runs waiting on a queue in a random order.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
        }),
        new("queue.blocking", "Recipes", "One at a time on or off", "Makes a queue run one recipe at a time (on) or side by side (off) until Cuetra closes. The Queues page keeps its saved setting for next time. Sets %queueBlocking%.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true, "Its name from the Queues page, like default."),
            new("turn", "One at a time", ArgKind.Choice, Default: "on", Choices: new[] { "on", "off", "toggle" }),
        }),
        new("recipe.if", "Recipes", "If recipe is on", "Runs one set of steps when the recipe is on, another when it is off.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
        }, StepChildren.ThenElse),
        new("command.if", "Recipes", "If command is on", "Runs one set of steps when the command (and its recipe) is on, another when it is off.", new ArgSpec[]
        {
            new("command", "Command", ArgKind.Text, true, "As typed in chat, like !hello."),
        }, StepChildren.ThenElse),
        new("queue.if", "Recipes", "If queue is paused", "Runs one set of steps when the queue is paused, another when it is running. Sets %queuePaused%.", new ArgSpec[]
        {
            new("queue", "Queue", ArgKind.Text, true),
        }, StepChildren.ThenElse),
        new("state.set", "Recipes", "Set state", "Moves a switch, cycle, hold or momentary recipe to a state and runs that state's steps, as part of this run. Sets %state% and %previousState%.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("to", "To", ArgKind.Text, Default: "flip", Help: "flip, on or off for a switch; next, previous or a state's name for a cycle."),
        }),
        new("state.if", "Recipes", "If state", "Runs one set of steps when a switch, cycle, hold or momentary recipe is in a state, another when it is not. Sets %recipeState%.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("state", "State", ArgKind.Text, true, "On or Off for a switch, or a cycle state's name."),
        }, StepChildren.ThenElse),
        new("loop.break", "Logic", "Break loop", "Leaves the nearest While, Repeat or For each and carries on after it.", Array.Empty<ArgSpec>()),
        new("loop.continue", "Logic", "Continue loop", "Skips the rest of this time round and goes to the next one.", Array.Empty<ArgSpec>()),
        new("group", "Logic", "Group", "Keeps a few steps together so you can fold or turn them off as one. With Random on, it runs one of its steps instead, picked by weight.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "Shown on the group's line, like Sounds. It never changes how the steps run."),
            new("random", "Random", ArgKind.Bool, Default: "false", Help: "Runs one step inside, picked at random. Right-click a step inside to set its weight."),
        }, StepChildren.Inside),
        new("set", "Variables", "Set run variable", "Sets %name% for the rest of this run.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true, "Like greeting. Percent signs are fine too."),
            new("value", "Value", ArgKind.LongText),
            new("autoType", "Auto type", ArgKind.Bool, Default: "true", Help: "Stores 5 as a number and true as yes or no, so code and math get the real thing. Off keeps it as text."),
        }) { Also = "argument arg set argument" },
        new("global.set", "Variables", "Set global variable", "Sets %global.name%, shared by every recipe.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true, "Without percent signs, like deaths."),
            new("value", "Value", ArgKind.LongText),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true"),
        }),
        new("global.add", "Variables", "Add to global variable", "Adds to a number in %global.name%. Negative takes away.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "1"),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true"),
        }),
        new("viewer.set", "Variables", "Set viewer variable", "Sets %viewer.name% for the viewer who started the recipe.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("value", "Value", ArgKind.LongText),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true", Help: "Off: it lasts until Cuetra closes or Clear temporary viewer variables runs, like a count for this stream only."),
        }),
        new("group.add", "Viewers", "Add viewer to group", "Puts a viewer in one of your groups, like Regulars. Sets %added% (false when they were already in it).", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Group, true),
            new("user", "Viewer", ArgKind.Text, Help: ViewerHelp),
            new("create", "Create the group if it is missing", ArgKind.Bool, Default: "false"),
        }),
        new("group.remove", "Viewers", "Remove viewer from group", "Takes a viewer out of one of your groups. Sets %removed% (false when they were not in it).", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Group, true),
            new("user", "Viewer", ArgKind.Text, Help: ViewerHelp),
        }),
        new("group.if", "Viewers", "If viewer is in group", "Runs one set of steps for viewers in the group, another for everyone else. Role groups like Moderators work for the viewer who started the recipe. Sets %inGroup%.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Group, true),
            new("user", "Viewer", ArgKind.Text, Help: ViewerHelp),
        }, StepChildren.ThenElse),
        new("group.list", "Viewers", "List group members", "Sets %groupCount%, %groupMembers% (names with commas) and %groupMember0%, %groupMember1% and so on.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Group, true),
        }),
        new("group.clear", "Viewers", "Empty group", "Takes everyone out of one of your groups, for example at the start of a stream. Sets %groupCount% to how many left.", new ArgSpec[]
        {
            new("group", "Group", ArgKind.Group, true),
        }),
        new("viewer.add", "Variables", "Add to viewer variable", "Adds to a number in %viewer.name% for this viewer.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "1"),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true", Help: "Off: it lasts until Cuetra closes or Clear temporary viewer variables runs."),
        }),
        new("points.reserve", "Points", "Hold points", "Takes points now and keeps them only if the recipe finishes. If a later step fails, the viewer gets them back by themselves. The True result runs when they can afford it, the False result when they cannot. Sets %reserved%, %reservation% and %balance%.", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "100"),
        }, StepChildren.ThenElse),
        new("points.refund", "Points", "Give held points back", "Gives back what Hold points took, for when it did not work out (the sound is off, the queue is full). Sets %refunded%.", new ArgSpec[]
        {
            new("reservation", "Held points", ArgKind.Text, Help: "Leave empty for the last Hold points in this recipe (%reservation%)."),
        }),
        new("points.keep", "Points", "Keep held points", "Keeps what Hold points took right now, so a later failure no longer gives it back. Without this step they are kept when the recipe finishes. Sets %kept%.", new ArgSpec[]
        {
            new("reservation", "Held points", ArgKind.Text, Help: "Leave empty for the last Hold points in this recipe (%reservation%)."),
        }),
        new("cooldown.if", "Flow", "If cooldown is ready", "The True result runs when the cooldown has run out, and starts it again. The False result runs otherwise, with %cooldownLeftText% like 12s. Use it to give one part of a recipe its own cooldown, or share one between recipes by giving them the same name.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "Recipes with the same name share the cooldown. Empty: this recipe only."),
            new("everyone", "For everyone, seconds", ArgKind.Number, Default: "30"),
            new("each", "For each viewer, seconds", ArgKind.Number, Default: "0"),
            new("modsSkip", "Moderators skip it", ArgKind.Bool, Default: "true"),
        }, StepChildren.ThenElse),
        new("cooldown.reset", "Flow", "Reset cooldown", "Clears an If cooldown is ready cooldown early, for everyone and every viewer.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, Help: "The name used in If cooldown is ready. Empty: this recipe's own."),
        }),
        new("giveaway.open", "Giveaways", "Open giveaway", "Opens a giveaway for entries. Sets %giveawayName% and %entryCount%.", new ArgSpec[]
        {
            new("giveaway", "Giveaway", ArgKind.Text, Default: "giveaway", Help: "Name it to run more than one at a time."),
            new("currency", "Entry cost currency", ArgKind.Currency),
            new("cost", "Entry cost", ArgKind.Number, Default: "0", Help: "0: free to enter."),
            new("fresh", "Start fresh (forget earlier entries and winners)", ArgKind.Bool, Default: "true"),
        }),
        new("giveaway.enter", "Giveaways", "Enter giveaway", "Puts the viewer who started the recipe in the giveaway, charging the entry cost. The True result runs when they got in, the False result otherwise, with %giveawayWhy% like already entered. Sets %entered% and %entryCount%.", new ArgSpec[]
        {
            new("giveaway", "Giveaway", ArgKind.Text, Default: "giveaway"),
        }, StepChildren.ThenElse),
        new("giveaway.pause", "Giveaways", "Pause or close giveaway", "Pause and resume entries, or close them for good before the draw.", new ArgSpec[]
        {
            new("giveaway", "Giveaway", ArgKind.Text, Default: "giveaway"),
            new("action", "Do", ArgKind.Choice, true, Default: "pause", Choices: new[] { "pause", "resume", "close" }),
        }),
        new("giveaway.draw", "Giveaways", "Draw giveaway winner", "Closes entries and picks a winner at random. Draw again to reroll: earlier winners are left out. The True result runs with %winner% and %winnerUserName%, the False result when no one is left.", new ArgSpec[]
        {
            new("giveaway", "Giveaway", ArgKind.Text, Default: "giveaway"),
        }, StepChildren.ThenElse),
        new("giveaway.end", "Giveaways", "End giveaway", "Clears the entries and winners. Can give everyone their entry cost back, for a giveaway you call off. Sets %refundedCount%.", new ArgSpec[]
        {
            new("giveaway", "Giveaway", ArgKind.Text, Default: "giveaway"),
            new("refund", "Give entry costs back", ArgKind.Bool, Default: "false"),
        }),
        new("list.add", "Request lists", "Add to list", "Adds a request from the viewer who started the recipe, like a song or a level code. The True result runs when it went on, the False result otherwise, with %listWhy%. Sets %listPosition% and %listCount%.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests", Help: "Name it to keep more than one list."),
            new("item", "Request", ArgKind.Text, Default: "%rawInput%", Help: "%rawInput% is what they typed after the command."),
            new("perViewer", "Most per viewer", ArgKind.Number, Default: "1", Help: "0: no limit."),
            new("paid", "Points paid", ArgKind.Number, false, "What a command took for it, so Skip request can give it back. A reward's redemption is remembered by itself."),
            new("currency", "Currency", ArgKind.Currency, false, "The currency of Points paid."),
        }, StepChildren.ThenElse),
        new("list.next", "Request lists", "Pick next from list", "Takes the next request off the list. The True result runs with %listItem%, %listUser% and %listUserName%, the False result when the list is empty.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
            new("how", "Pick", ArgKind.Choice, true, Default: "first", Choices: new[] { "first", "random" }),
        }, StepChildren.ThenElse),
        new("list.pass", "Request lists", "Pass and pick again", "For when the picked viewer is away: their request goes to the back of the list and the next one is picked. Same results as Pick next.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
            new("how", "Pick", ArgKind.Choice, true, Default: "first", Choices: new[] { "first", "random" }),
        }, StepChildren.ThenElse),
        new("list.undo", "Request lists", "Undo pick", "Puts the last picked request back where it was. Sets %undone%.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
        }),
        new("list.show", "Request lists", "Show list", "Sets %listCount%, %listItems% like 1. Song (Ava), 2. Level (Bob), and %listItem% for the first.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
            new("count", "How many", ArgKind.Number, Default: "5"),
        }),
        new("list.skip", "Request lists", "Skip request", "Takes a request off without playing it, and gives back what it cost: the reward redemption (Cuetra points or Channel Points) or the points Add to list was told about. The True result runs when one was skipped. Sets %listItem%, %listUser%, %skipped% and %refunded%.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
            new("which", "Which", ArgKind.Choice, true, Default: "picked", Choices: new[] { "picked", "position", "viewer" }),
            new("target", "Position or viewer", ArgKind.Text, false, "A number from 1, or a viewer's name.") { ShownWhen = "which=position|viewer" },
            new("refund", "Refund it", ArgKind.Bool, Default: "true"),
        }, StepChildren.ThenElse),
        new("list.clear", "Request lists", "Clear list", "Empties a list. Sets %listCleared% to how many were on it.", new ArgSpec[]
        {
            new("list", "List", ArgKind.Text, Default: "requests"),
        }),
        new("random.pick", "Random", "Pick from list", "Picks one entry. Write Pizza:3 to make an entry three times as likely. Sets %picked%, %pickedPosition% (1 is the first entry), %pickedCount% and %pickedLeft%. Build a wheel by sending %picked% to your overlay.", new ArgSpec[]
        {
            new("items", "Entries", ArgKind.LongText, true, "One per line, or separated by commas. Add :weight to change the odds, like Pizza:3."),
            new("noRepeat", "No repeats until every entry came up", ArgKind.Bool, Default: "false"),
            new("round", "Round name", ArgKind.Text, Help: "Recipes with the same round name share which entries are used up. Empty: this recipe only."),
        }),
        new("random.daily", "Random", "Daily roll", "Rolls once a day and gives the same answer until midnight, like a daily fortune or today's luck. Per viewer, or one for everyone. The True result runs on the first roll today, the False result after that. Sets %daily%, %dailyNew% and %dailyResetsIn%.", new ArgSpec[]
        {
            new("items", "Entries", ArgKind.LongText, Help: "One per line, or separated by commas; Lucky:3 makes an entry three times as likely. Empty: a number from Lowest to Highest."),
            new("min", "Lowest", ArgKind.Number, Default: "1"),
            new("max", "Highest", ArgKind.Number, Default: "100"),
            new("per", "Who", ArgKind.Choice, Default: "each viewer", Choices: new[] { "each viewer", "everyone" }),
            new("name", "Roll name", ArgKind.Text, Help: "Recipes with the same roll name share today's answer. Empty: this recipe only."),
        }, StepChildren.ThenElse),
        new("overlay.send", "Overlays", "Send to overlay", "Sends an event to your own browser source pages in UserData/Overlays. A page reacts with Cuetra.on(\"name\", data => ...). See docs/overlays.md.", new ArgSpec[]
        {
            new("event", "Event name", ArgKind.Text, true, "Your page listens for this name, like wheel."),
            new("data", "Data", ArgKind.LongText, Help: "Lines like picked: %picked%, or JSON. Plain text arrives as text."),
        }),
        new("vote.open", "Chat votes", "Open vote", "Starts a chat vote. Viewers type !1, !2 or the option's text, one vote each. Your overlay gets a vote event on every vote. Sets %voteOptions% like 1. Pizza, 2. Tacos.", new ArgSpec[]
        {
            new("vote", "Vote name", ArgKind.Text, Default: "vote"),
            new("options", "Options", ArgKind.LongText, true, "One per line, or separated by commas. 2 to 20."),
            new("seconds", "Close after (seconds)", ArgKind.Number, Default: "0", Help: "0: stays open until Close vote. When time runs out, the Vote ended trigger fires."),
            new("allowChange", "Viewers can change their vote", ArgKind.Bool, Default: "false"),
        }),
        new("vote.close", "Chat votes", "Close vote", "Ends the vote and fires Vote ended. The True result runs when one option won, the False result on a tie or no votes. Sets %voteWinner%, %voteTotal%, %voteTie%, %voteTied% and %voteResults% like Pizza 3 (60%), Tacos 2 (40%).", new ArgSpec[]
        {
            new("vote", "Vote name", ArgKind.Text, Default: "vote"),
        }, StepChildren.ThenElse),
        new("vote.show", "Chat votes", "Get vote counts", "Reads a vote without closing it. Sets %voteResults%, %voteTotal%, %voteWinner% (empty on a tie) and %voteOpen%.", new ArgSpec[]
        {
            new("vote", "Vote name", ArgKind.Text, Default: "vote"),
        }),
        new("chat.wait", "Chat", "Wait for chat", "Pauses the recipe until someone answers in chat. The True result runs when a matching message came in, the False result when time ran out. Sets %waitMessage%, %waitUser% and %waitUserName%.", new ArgSpec[]
        {
            new("seconds", "Wait up to (seconds)", ArgKind.Number, Default: "30"),
            new("match", "Message has", ArgKind.Text, Help: "Empty: any message."),
            new("how", "Match", ArgKind.Choice, Default: "contains", Choices: new[] { "contains", "whole message", "starts with" }),
            new("from", "Only from", ArgKind.Text, Help: "A viewer's name, like %user%. Empty: anyone."),
        }, StepChildren.ThenElse),
        new("score.add", "Scoreboards", "Add to score", "Adds points on a scoreboard, for the viewer or a team. Use a minus amount to take some away. Saved until you reset it. Sets %score% and %scoreRank% (1 is the top).", new ArgSpec[]
        {
            new("board", "Scoreboard", ArgKind.Text, Default: "score"),
            new("who", "Who", ArgKind.Text, Help: "A team or a name, like Red team. Empty: the viewer who started the recipe."),
            new("amount", "Amount", ArgKind.Number, Default: "1"),
            new("set", "Set the score to the amount instead", ArgKind.Bool, Default: "false"),
        }),
        new("score.get", "Scoreboards", "Get score", "Reads one score. Sets %score%, %scoreRank% (0 when not on the board) and %scoreCount%.", new ArgSpec[]
        {
            new("board", "Scoreboard", ArgKind.Text, Default: "score"),
            new("who", "Who", ArgKind.Text, Help: "Empty: the viewer who started the recipe."),
        }),
        new("score.top", "Scoreboards", "Top scores", "Sets %scoreTop% like 1. Ava 12, 2. Sam 9, plus %scoreLeader% and %scoreLeaderScore%.", new ArgSpec[]
        {
            new("board", "Scoreboard", ArgKind.Text, Default: "score"),
            new("count", "How many", ArgKind.Number, Default: "5") { Min = 1, Max = 50 },
        }),
        new("score.reset", "Scoreboards", "Reset scores", "Empties a scoreboard. Sets %scoreCleared% to how many were on it.", new ArgSpec[]
        {
            new("board", "Scoreboard", ArgKind.Text, Default: "score"),
        }),
        new("sound.keyword", "Sound", "Keyword sounds", "Plays a sound when a chat message has one of your keywords. The True result runs when one played, the False result otherwise, with %keywordWhy% like on cooldown. Sets %keyword%.",
        [
            new("keywords", "Keywords", ArgKind.LongText, true, "One per line: keyword = C:\\Sounds\\file.mp3"),
            new("cooldown", "Cooldown (seconds)", ArgKind.Number, Default: "0", Help: "Each keyword has its own."),
            new("perViewer", "Cooldown is per viewer", ArgKind.Bool, Default: "false"),
            new("currency", "Cost currency", ArgKind.Currency),
            new("cost", "Cost", ArgKind.Number, Default: "0", Help: "0: free."),
            new("volume", "Volume (%)", ArgKind.Number, Default: "100") { Min = 0, Max = 100 },
            .. Cuetra.Core.Recipes.Steps.SoundStep.VaryArgs("Off: plays the file as it is. On: plays through Cuetra, where speech plays.", "Off: plays the file as it is. On: plays through Cuetra, where speech plays."),
            new("text", "Message", ArgKind.Text, Help: "Empty: the chat message that started the recipe."),
        ], StepChildren.ThenElse),
        new("timer.start", "Timers", "Start timer", "Starts or resumes a timer. Turns a schedule on.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
        new("timer.pause", "Timers", "Pause timer", "Pauses a timer. Turns a schedule off.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
        new("timer.reset", "Timers", "Reset timer", "Puts a timer back to the start, stopped.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
        new("timer.add", "Timers", "Add time to timer", "Adds time to a countdown, or takes it away with a minus, like -1:00. Only this run changes, not the timer's saved length. Sets %timerDisplay% and %timerLeft% (seconds).", new ArgSpec[]
        {
            new("timer", "Timer", ArgKind.Timer, true),
            new("amount", "Time", ArgKind.Text, true, "Like 5m, 90, 1:30 or -30s."),
            new("cap", "Never more than", ArgKind.Text, Help: "Like 12h. Empty: no limit."),
            new("start", "Start it if it is stopped", ArgKind.Bool, Default: "true"),
        }),
        new("timer.set", "Timers", "Set timer", "Sets how long a countdown has left, or the exact time it ends, like a hype train's %expiresAt%. Sets %timerDisplay% and %timerLeft%.", new ArgSpec[]
        {
            new("timer", "Timer", ArgKind.Timer, true),
            new("left", "Time left", ArgKind.Text, Help: "Like 10:00. Use this or Ends at."),
            new("endsAt", "Ends at", ArgKind.Text, Help: "A date and time, like %expiresAt%."),
            new("start", "Start it if it is stopped", ArgKind.Bool, Default: "true"),
        }),
        new("timer.create", "Timers", "Create timer", "Makes a countdown or stopwatch if there is none with this name yet. One that exists is kept as it is. Sets %timerId%, %timerCreated% and %timerDisplay%.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("mode", "Kind", ArgKind.Choice, Default: "countdown", Choices: new[] { "countdown", "stopwatch" }),
            new("length", "Length", ArgKind.Text, Default: "5:00", Help: "For a countdown, like 5:00 or 1h."),
            new("start", "Start it", ArgKind.Bool, Default: "false"),
        }),
    }.Concat(global::Cuetra.Core.Recipes.Steps.ObsStep.MeldDefinitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.ObsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.AudioLevelStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.ActiveWindowStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.LiveStatsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.StreamSummaryStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.PronounsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SpeechToTextStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.LightsAndAppsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.VTubeStudioStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SoundStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SpeechStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.CoreStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.QuoteStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.CreditsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.PngTuberSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.CanvasSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.WatcherStep.Definitions)
     .Concat([global::Cuetra.Core.Recipes.Steps.ProcessWatcherStep.Definition])
     .Concat(global::Cuetra.Core.Recipes.Steps.CustomWebSocketSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.MidiSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.StreamDeckSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.VoiceControlSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SubathonSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.GoalSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.ChatHeaderSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.WatchTimeSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.ViewerStatsSteps.Definitions)
     .Append(global::Cuetra.Core.Recipes.Steps.ProfileImageStep.Definition)
     .Concat(global::Cuetra.Core.Recipes.Steps.PointsSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.UtilitySteps.All.Select(h => h.Info))
     .Concat(global::Cuetra.Core.Recipes.Steps.TwitchStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.TwitchGuestStarSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.TwitchPowerUpSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.AdSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SubCounterStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.PlatformSteps.YouTube)
     .Concat(global::Cuetra.Core.Recipes.Steps.YouTubeSteps.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.PlatformSteps.Kick)
     .Concat(global::Cuetra.Core.Recipes.Steps.KickStep.Definitions)
     .Append(global::Cuetra.Core.Recipes.Scripting.PythonStep.Info).Append(global::Cuetra.Core.Recipes.Scripting.CSharpStep.Info).Append(global::Cuetra.Core.Recipes.Scripting.CSharpMethodStep.Info).Append(global::Cuetra.Core.Recipes.Scripting.JavaScriptStep.Info).Append(global::Cuetra.Core.Recipes.Scripting.ProgramStep.Info).Append(global::Cuetra.Core.Recipes.Steps.KeyboardStep.Info).Append(global::Cuetra.Core.Recipes.Steps.NotifyStep.Info).Append(global::Cuetra.Core.Recipes.Steps.FetchStep.Info).Append(global::Cuetra.Core.Recipes.Steps.WebSocketBroadcastStep.Info).ToArray();

    /// <summary>
    /// Every trigger: the built-in ones Cuetra receives live, then every other trigger Streamer.bot has
    /// (from Triggers.tsv, which follows docs/streamerbot-triggers.md). Those are marked not live.
    /// </summary>
    public static readonly IReadOnlyList<TriggerInfo> Triggers = BuiltInTriggers().Concat(LoadTriggerFile()).ToList();

    static IEnumerable<TriggerInfo> BuiltInTriggers()
    {
        string[] user = { "TwitchUser" }, chat = { "TwitchUser", "TwitchChat" };
        yield return new("command", "Core", "Command", "A chat command like !hello.", TriggerKind.Command)
            { Variables = new[] { "command", "rawInput", "input0", "inputCount", "targetUser", "msgId" }, Shared = user, StreamerBotCode = 401 };
        yield return new("timer", "Core", "Timer finished", "A countdown reaches zero or a schedule fires.", TriggerKind.Timer)
            { Variables = new[] { "timerId", "timerName" }, StreamerBotCode = 701 };
        yield return new("any", "Core", "Any event", "Everything that happens. Use with care.", TriggerKind.Event, "*");
        yield return new(Simulation.TestType, "Core", "Test", "Never fires by itself. It holds arguments for trying the recipe out, like rawInput = Mowbrizzle_: right-click it > Simulate this trigger, or Run this test for real. Add one per case you want to try.", TriggerKind.Event, Simulation.TestType, Simulation.TestSource);
        yield return new("chat.message", "Chat", "Chat message", "Every chat message, on every platform.", TriggerKind.Event, "chat.message")
            { Variables = global::Cuetra.Core.Chat.ChatGifs.VariableNames, Shared = chat, StreamerBotCode = 133 };
        yield return new("chat.first", "Chat", "First Words", "A viewer's first message this session.", TriggerKind.Event, "chat.first")
            { Variables = new[] { "firstWordsGroup" }.Concat(global::Cuetra.Core.Chat.ChatGifs.VariableNames).ToArray(), Shared = chat, StreamerBotCode = 120 };
        yield return new("spam.caught", "Chat", "Spam caught", "The spam filter caught a message. It never reaches your other recipes.", TriggerKind.Event, Moderation.SpamFilter.CaughtEvent)
            { Variables = new[] { "spamRule", "spamMatch", "spamStrike", "spamAction", "msgId" }, Shared = chat };
        yield return new(Tools.ShowKit.VoteEnded, "Core", "Vote ended", "A chat vote from Open vote closed, by Close vote or when its time ran out.", TriggerKind.Event, Tools.ShowKit.VoteEnded, "cuetra")
            { Variables = new[] { "voteName", "voteWinner", "voteWinnerVotes", "voteTotal", "voteTie", "voteTied", "voteResults" } };
        yield return new(global::Cuetra.Core.Chat.ChatHeader.DoneType, "Chat", "Chat header done", "Text in your Chat window header strip was marked done: you clicked its check mark, or Mark chat header done ended it. %headerDoneBy% is you or recipe.", TriggerKind.Event, global::Cuetra.Core.Chat.ChatHeader.DoneType, "cuetra")
            { Variables = new[] { "headerText", "headerName", "headerDoneBy", "headerReminder" } };
        yield return new(global::Cuetra.Core.Modes.StreamModeService.ChangedType, "Core", "Stream mode changed", "The stream went into another mode on Modes, or back to Normal. Post a note in chat, change a scene or turn on an overlay to match.", TriggerKind.Event, global::Cuetra.Core.Modes.StreamModeService.ChangedType, global::Cuetra.Core.Modes.StreamModeService.Source)
            { Group = "Stream", Variables = new[] { "streamMode", "previousStreamMode" } };
        yield return new(global::Cuetra.Core.Overlays.WidgetTypes.TurnedType, "Core", "Widget turned on or off", "A widget on Overlays > Widgets was turned on or off, by the switch on its card or a Turn widget on or off step. Pick one widget or any. %widgetOn% is true or false, %widgetTurnedBy% is switch or recipe.", TriggerKind.Event, global::Cuetra.Core.Overlays.WidgetTypes.TurnedType, global::Cuetra.Core.Overlays.WidgetTypes.Source)
            { Group = "Overlays", Variables = new[] { "widget", "widgetId", "widgetOn", "widgetTurnedBy" } };
        yield return new(global::Cuetra.Core.Rewards.RewardService.RedeemedType, "Core", "Reward redeemed", "A viewer redeemed a reward from the Rewards page, with Twitch Channel Points or with Cuetra points from any chat. Pick one reward or any.", TriggerKind.Event, global::Cuetra.Core.Rewards.RewardService.RedeemedType, "cuetra")
            { Group = "Rewards", Variables = new[] { "rewardName", "rewardId", "rewardPrompt", "rewardCost", "rewardInput", "rawInput", "redeemedWith", "redemptionSource", "redemptionId", "redemptionStatus", "currency", "platform", "rewardCounter", "rewardViewerCounter" }, Shared = user };
        // Buttons in the Chat window. The trigger's name is the button's label. Cuetra's own, so no Streamer.bot code.
        string[] clicked = { "quickAction", "targetUser", "targetUserName", "targetUserId", "targetPlatform" };
        yield return new(global::Cuetra.Core.Chat.QuickActions.Global, "Chat", "Quick action: chat bar", "A button under the Chat window's message box, and a slash command by the same name. Name the trigger to set the button's label.", TriggerKind.Event, global::Cuetra.Core.Chat.QuickActions.Global, "cuetra")
            { Group = "Quick actions", Variables = new[] { "quickAction" } };
        yield return new(global::Cuetra.Core.Chat.QuickActions.Viewer, "Chat", "Quick action: on a viewer", "A button on the viewer card when you click a name in the Chat window. %targetUser% is that viewer.", TriggerKind.Event, global::Cuetra.Core.Chat.QuickActions.Viewer, "cuetra")
            { Group = "Quick actions", Variables = clicked, Shared = user };
        yield return new(global::Cuetra.Core.Chat.QuickActions.Message, "Chat", "Quick action: on a message", "A choice when you hover or right-click a chat message. %message% and %msgId% are that message.", TriggerKind.Event, global::Cuetra.Core.Chat.QuickActions.Message, "cuetra")
            { Group = "Quick actions", Variables = clicked.Concat(new[] { "message", "msgId" }).ToArray(), Shared = user };
        yield return new(global::Cuetra.Core.Chat.QuickActions.Event, "Chat", "Quick action: on an event", "A choice when you hover an event in the Chat window, like a raid or a sub. The event's own variables come along, plus %clickedEventType%.", TriggerKind.Event, global::Cuetra.Core.Chat.QuickActions.Event, "cuetra")
            { Group = "Quick actions", Variables = clicked.Concat(new[] { "clickedEventType", "clickedEventSource" }).ToArray(), Shared = user };
        yield return new(global::Cuetra.Core.Tools.WebhookInbox.ReceivedType, "Core", "Webhook received", "Another app or service called one of your webhook addresses from Dev tools > Webhooks: Stream Deck, a script, Ko-fi, Patreon, IFTTT, Zapier. Pick one webhook or any. Its fields become variables, like %amount% or %data.from_name%.", TriggerKind.Event, global::Cuetra.Core.Tools.WebhookInbox.ReceivedType, global::Cuetra.Core.Tools.WebhookInbox.Source)
            { Variables = new[] { "webhookName", "webhookMethod", "webhookFrom", "webhookBody", "webhookQuery", "webhookContentType" } };
        yield return new(global::Cuetra.Core.Hosting.UdpApi.ReceivedType, "Core", "UDP message received", "A message reached the UDP server on Dev tools > UDP server, from a game, a lighting desk or a script. %udpMessage% is the text; a JSON message also gives its fields, like %score%.", TriggerKind.Event, global::Cuetra.Core.Hosting.UdpApi.ReceivedType, global::Cuetra.Core.Hosting.UdpApi.Source)
            { Group = "UDP server", Variables = new[] { "udpMessage", "udpFrom", "udpFromPort" } };
        yield return new(global::Cuetra.Core.Hosting.WebSocketApi.ConnectedType, "Core", "WebSocket app connected", "An app connected to Cuetra's WebSocket server, like Stream Deck or a script.", TriggerKind.Event, global::Cuetra.Core.Hosting.WebSocketApi.ConnectedType, "cuetra")
            { Group = "WebSocket server", Variables = new[] { "websocketClient", "websocketFrom" } };
        yield return new(global::Cuetra.Core.Hosting.WebSocketApi.DisconnectedType, "Core", "WebSocket app left", "An app disconnected from Cuetra's WebSocket server.", TriggerKind.Event, global::Cuetra.Core.Hosting.WebSocketApi.DisconnectedType, "cuetra")
            { Group = "WebSocket server", Variables = new[] { "websocketClient", "websocketFrom" } };
        yield return new("obs.audio-level", "OBS Studio", "Audio level", "An OBS audio input, like your mic, gets louder than a level you pick (or quieter, with Goes below) and stays there for a moment. Fires once, then again only after the level crosses back.", TriggerKind.Event, global::Cuetra.Core.Hosting.AudioLevels.Type, global::Cuetra.Core.Hosting.AudioLevels.Source)
            { Group = "General", Via = "obs-websocket", Live = true, Variables = new[] { "audioInput", "audioLevel", "audioThreshold", "audioDirection", "obs.name" } };
        foreach (var t in WatchTriggers()) yield return t;
        yield return new(global::Cuetra.Core.Hosting.StreamSummary.EndedType, "Core", "Stream summary", "Your stream ended. %summaryText% says how it went in one line: post it to Discord, put it in chat or thank your top chatters. Each part has its own variable too.", TriggerKind.Event, global::Cuetra.Core.Hosting.StreamSummary.EndedType, global::Cuetra.Core.Hosting.StreamSummary.Source)
            { Group = "Stream", Variables = new[] { "summaryText", "summaryDuration", "summaryMinutes", "summaryPeakViewers", "summaryFollows", "summarySubs", "summaryGiftSubs", "summaryBits", "summaryTips", "summaryRaids", "summaryRaiders", "summaryMessages", "summaryChatters", "summaryTopChatter", "summaryTopChatters", "summaryFirstTimers", "summaryFirstTimerNames" } };
        yield return new(global::Cuetra.Core.Voice.SpeechToText.HeardType, "Core", "Speech heard", "Listen for speech turned what you said into text. Use it for captions, a chat message or a command you say out loud. %speechFrom% is the recipe that listened.", TriggerKind.Event, global::Cuetra.Core.Voice.SpeechToText.HeardType, global::Cuetra.Core.Voice.SpeechToText.Source)
            { Group = "This PC", Variables = new[] { "speechText", "speechFrom" } };
        yield return new(global::Cuetra.Core.Hosting.ActiveWindow.ChangedType, "Core", "Active window changed", "You switched to another program on your PC, like from your browser to a game. Pick one program or any. Change the scene, the category or your PNG Tuber's look to match.", TriggerKind.Event, global::Cuetra.Core.Hosting.ActiveWindow.ChangedType, global::Cuetra.Core.Hosting.ActiveWindow.Source)
            { Group = "This PC", Variables = new[] { "windowProgram", "windowName", "windowTitle", "previousWindowProgram", "previousWindowTitle" } };
        foreach (var t in SubathonTriggers()) yield return t;
        foreach (var t in GoalTriggers()) yield return t;
        foreach (var t in PngTuberTriggers()) yield return t;
        foreach (var t in SpeechTriggers()) yield return t;
        foreach (var t in AdTriggers()) yield return t;
        string[] watch = { "milestone", "milestoneSeconds", "watchTime", "watchTimeDisplay", "watchTimeHours", "streamWatchTime", "streamWatchTimeDisplay" };
        yield return new(global::Cuetra.Core.Viewers.WatchTimeService.ReachedType, "Core", "Watch time reached", "A viewer's watch time, all time, reached a milestone you pick, like 10h. Once per viewer: your own drops and rewards for regulars.", TriggerKind.Event, global::Cuetra.Core.Viewers.WatchTimeService.ReachedType, global::Cuetra.Core.Viewers.WatchTimeService.Source)
            { Group = "Watch time", Variables = watch, Shared = user };
        yield return new(global::Cuetra.Core.Viewers.WatchTimeService.StreamReachedType, "Core", "Watch time reached this stream", "A viewer has watched this stream for a time you pick, like 2h. Once per viewer per stream.", TriggerKind.Event, global::Cuetra.Core.Viewers.WatchTimeService.StreamReachedType, global::Cuetra.Core.Viewers.WatchTimeService.Source)
            { Group = "Watch time", Variables = watch, Shared = user };
        yield return new(global::Cuetra.Core.Viewers.AchievementService.UnlockedType, "Core", "Achievement unlocked", "A viewer reached one of your achievements on Leaderboard > Achievements and got its reward. %achievement% is its name, %user% the viewer, %reward% what they got, like 500 Cog Coins. Once per viewer per day, week or month, or once ever for all time ones.", TriggerKind.Event, global::Cuetra.Core.Viewers.AchievementService.UnlockedType, global::Cuetra.Core.Viewers.AchievementService.Source)
            { Group = "Leaderboard", Variables = new[] { "achievement", "achievementId", "achievementGoal", "achievementPeriod", "achievementValue", "achievementTarget", "reward", "rewardAmount", "rewardCurrency" }, Shared = user };
        yield return new("sub", "Twitch", "Subscription", "A new sub.", TriggerKind.Event, "sub", "twitch")
            { Group = "Subscriptions", Variables = new[] { "tier", "months" }, Shared = user, StreamerBotCode = 103 };
        yield return new("resub", "Twitch", "Resubscription", "Someone shares their sub months.", TriggerKind.Event, "resub", "twitch")
            { Group = "Subscriptions", Variables = new[] { "tier", "months" }, Shared = chat, StreamerBotCode = 104 };
        yield return new("subgift", "Twitch", "Gift sub", "Someone gifts a sub.", TriggerKind.Event, "subgift", "twitch")
            { Group = "Subscriptions", Variables = new[] { "recipient", "recipientUserName", "tier" }, Shared = user, StreamerBotCode = 105 };
        yield return new("raid", "Twitch", "Raid", "Another channel raids you.", TriggerKind.Event, "raid", "twitch")
            { Group = "Raid", Variables = new[] { "viewers" }, Shared = user, StreamerBotCode = 107 };

        // What AI apps do through Connections > AI apps. Cuetra's own, so no Streamer.bot code.
        yield return new("ai.tool-used", "AI", "AI app did something", "An AI app on this PC used one of Cuetra's tools, like reading or saving a recipe.", TriggerKind.Event, AiEvents.ToolUsed, "cuetra")
            { Variables = new[] { "aiApp", "aiTool", "aiAction" } };
        yield return new("ai.turned-away", "AI", "AI app was turned away", "An AI app asked for something you have switched off on Connections > AI apps.", TriggerKind.Event, AiEvents.TurnedAway, "cuetra")
            { Variables = new[] { "aiApp", "aiTool", "aiAction", "aiSwitch" } };
        yield return new("ai.recipe-saved", "AI", "AI app saved a recipe", "An AI app created or changed a recipe. New ones start turned off.", TriggerKind.Event, AiEvents.RecipeSaved, "cuetra")
            { Variables = new[] { "aiApp", "aiRecipeId", "aiRecipeName", "isNew" } };
    }

    /// <summary>Triggers that watch the show over time (Hosting.ShowWatch). Cuetra's own, so no Streamer.bot code.</summary>
    static IEnumerable<TriggerInfo> WatchTriggers()
    {
        const string w = global::Cuetra.Core.Hosting.ShowWatch.Source;
        yield return new(global::Cuetra.Core.Hosting.ShowWatch.ChatQuietType, "Chat", "Chat went quiet", "Nobody has chatted for a time you pick while you are live, like 5m. Ask a question or start a vote. Fires once, then again after someone chats.", TriggerKind.Event, global::Cuetra.Core.Hosting.ShowWatch.ChatQuietType, w)
            { Group = "Chat activity", Variables = new[] { "quietFor", "quietSeconds" } };
        yield return new(global::Cuetra.Core.Hosting.ShowWatch.ChatBusyType, "Chat", "Chat is busy", "Chat gets at least the number of messages a minute you pick. Good for hype alerts or a clip reminder. Fires once, then again after chat calms down below that.", TriggerKind.Event, global::Cuetra.Core.Hosting.ShowWatch.ChatBusyType, w)
            { Group = "Chat activity", Variables = new[] { "chatPerMinute", "chatBusyAt" } };
        yield return new(global::Cuetra.Core.Hosting.ShowWatch.ViewersReachedType, "Core", "Viewer count reached", "Your viewer count, added up across Twitch and Kick, reaches a number you pick. Fires once, then again after it drops below and comes back.", TriggerKind.Event, global::Cuetra.Core.Hosting.ShowWatch.ViewersReachedType, w)
            { Group = "Viewer count", Variables = new[] { "viewerCount", "viewerMark" } };
        yield return new(global::Cuetra.Core.Hosting.ShowWatch.ViewersBelowType, "Core", "Viewer count dropped below", "Your viewer count drops below a number you pick after it was at or above it. Fires once, then again after it comes back up.", TriggerKind.Event, global::Cuetra.Core.Hosting.ShowWatch.ViewersBelowType, w)
            { Group = "Viewer count", Variables = new[] { "viewerCount", "viewerMark" } };
        yield return new(global::Cuetra.Core.Hosting.ShowWatch.SceneOnForType, "Core", "Scene on for a while", "A scene in OBS, Streamlabs Desktop or Meld has been showing for a time you pick, like Starting Soon for 10m. Pick one scene or any. Fires once each time the scene comes on.", TriggerKind.Event, global::Cuetra.Core.Hosting.ShowWatch.SceneOnForType, w)
            { Group = "Scenes", Variables = new[] { "sceneName", "sceneApp", "sceneOnFor", "sceneOnSeconds" } };
    }

    static IEnumerable<TriggerInfo> LoadTriggerFile()
    {
        using var s = typeof(Catalog).Assembly.GetManifestResourceStream("Cuetra.Core.Recipes.Triggers.tsv");
        if (s is null) yield break;
        using var r = new StreamReader(s);
        static string[] List(string v) => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var c = line.Split('\t');
            if (c.Length < 9) continue;
            yield return new TriggerInfo($"{c[3]}:{c[4]}", c[0], c[2], c[8], TriggerKind.Event, c[4], c[3])
            {
                Group = c[1],
                Via = c.Length > 10 && c[10].Length > 0 ? c[10] : null,
                Live = c.Length > 10 && c[10].Length > 0,
                Since = c[5].Length > 0 ? c[5] : null,
                Variables = List(c[6]),
                Shared = List(c[7]),
                StreamerBotCode = c.Length > 9 && int.TryParse(c[9], out var code) ? code : null,
            };
        }
    }

    /// <summary>The variables in a shared set, like TwitchUser: who did it.</summary>
    public static IReadOnlyList<string> SharedVariables(string set) => set switch
    {
        "TwitchUser" or "YouTubeUser" or "KickUser" => new[] { "user", "userName", "userId", "isSub", "isMod", "isVip" },
        "TwitchBroadcaster" or "YouTubeBroadcaster" or "KickBroadcaster" => new[] { "broadcastUser", "broadcastUserName", "broadcastUserId" },
        "TwitchChat" or "KickChat" => new[] { "message", "msgId" },
        "TwitchReply" => new[] { "reply.msgId", "reply.msgBody", "reply.userName" },
        "TwitchSharedChatSource" => new[] { "sharedChat.sourceRoom", "sharedChat.sourceUserName" },
        "YouTubeBroadcast" => new[] { "broadcastId", "broadcastTitle" },
        "CustomWebsocketServer" => new[] { "wsServerName", "wsSessionId" },
        "WebsocketClient" => new[] { "wsClientName" },
        "MeldStudioEvent" => new[] { "meld.event" },
        "VTubeModel" => new[] { "modelName", "modelId" },
        "PatreonUser" or "PatreonUserAttributes" or "PatreonMemberAttributes" => new[] { "patreon.userName", "patreon.userId", "patreon.tier" },
        "PatreonEventId" => new[] { "patreon.eventId" },
        _ => Array.Empty<string>(),
    };

    /// <summary>The catalog entry for a Streamer.bot trigger number, if Cuetra has one.</summary>
    public static TriggerInfo? ForStreamerBot(int code) => Triggers.FirstOrDefault(t => t.StreamerBotCode == code);

    public static StepInfo? Step(string kind) => Steps.FirstOrDefault(s => string.Equals(s.Kind, kind, StringComparison.OrdinalIgnoreCase))
        ?? ModSteps.FirstOrDefault(s => string.Equals(s.Kind, kind, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ steps and triggers from mods

    static readonly object ModGate = new();
    static Dictionary<string, (IReadOnlyList<StepInfo> Steps, IReadOnlyList<TriggerInfo> Triggers)> _mods = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Steps installed mods add (Mods/&lt;mod&gt;/mod.json), under Modded in the Add menu. Kept apart from the built-in Steps.</summary>
    public static IReadOnlyList<StepInfo> ModSteps { get { lock (ModGate) return _mods.Values.SelectMany(m => m.Steps).ToArray(); } }

    /// <summary>Triggers installed mods add, under Modded in the Add menu.</summary>
    public static IReadOnlyList<TriggerInfo> ModTriggers { get { lock (ModGate) return _mods.Values.SelectMany(m => m.Triggers).ToArray(); } }

    /// <summary>The built-in steps, then the ones mods add: what the Add menu and search list.</summary>
    public static IReadOnlyList<StepInfo> AllSteps => Steps.Concat(ModSteps).ToArray();

    /// <summary>The built-in triggers, then the ones mods add.</summary>
    public static IReadOnlyList<TriggerInfo> AllTriggers => Triggers.Concat(ModTriggers).ToArray();

    /// <summary>Sets what one mod adds, replacing what it added before. ModHost calls it for each mod it reads.</summary>
    public static void SetModEntries(string mod, IReadOnlyList<StepInfo> steps, IReadOnlyList<TriggerInfo> triggers)
    {
        lock (ModGate) _mods = new(_mods, StringComparer.OrdinalIgnoreCase) { [mod] = (steps, triggers) };
    }

    public static void RemoveModEntries(string mod)
    {
        lock (ModGate)
        {
            var copy = new Dictionary<string, (IReadOnlyList<StepInfo>, IReadOnlyList<TriggerInfo>)>(_mods, StringComparer.OrdinalIgnoreCase);
            copy.Remove(mod);
            _mods = copy;
        }
    }

    /// <summary>Which catalog entry a trigger is (null for one written by hand that matches none).</summary>
    /// <summary>True for triggers that fire at a time they name in At, like Subathon time left reached.</summary>
    public static bool NeedsAt(string? type) => type is Timers.Subathon.TimeLeftType or Timers.Subathon.RunningForType
        or global::Cuetra.Core.Viewers.WatchTimeService.ReachedType or global::Cuetra.Core.Viewers.WatchTimeService.StreamReachedType
        or Ads.AdService.CountdownType;

    /// <summary>
    /// Twitch ad triggers Cuetra works out itself, on top of Twitch's Ad Run and Upcoming Ad. Twitch says
    /// when an ad starts and what the schedule is; the end, the countdown and the changes come from Cuetra.
    /// </summary>
    static IEnumerable<TriggerInfo> AdTriggers()
    {
        string[] user = { "TwitchBroadcaster" };
        TriggerInfo T(string type, string title, string description, params string[] vars) =>
            new(type, "Twitch", title, description, TriggerKind.Event, type, Ads.AdService.Source) { Group = "Ads", Variables = vars, Shared = user };
        yield return T(Ads.AdService.EndedType, "Ad ended", "An ad break finished. Twitch does not send this: Cuetra works it out from when the ad started and how long it was.",
            "adLength", "adLengthMs", "adStartedAt", "adEndedAt", "adScheduled");
        yield return T(Ads.AdService.CountdownType, "Ad coming up", "Your next scheduled ad is a time you pick away, like 1m or 30s. Cuetra counts down from Twitch's schedule, so it fires again after a snooze.",
            "adCountdownMark", "nextAdIn", "nextAdInText", "nextAdAt", "adLength", "snoozesLeft");
        yield return T(Ads.AdService.ScheduleChangedType, "Ad schedule changed", "Your next ad moved: a snooze, an ad that just ran, or a change in Twitch's Ads Manager. %adMovedSeconds% is how far.",
            "nextAdAt", "oldNextAdAt", "adMovedSeconds", "nextAdIn", "nextAdInText", "adLength", "snoozed", "snoozesLeft");
        yield return T(Ads.AdService.SnoozesChangedType, "Ad snoozes changed", "You used a snooze, or Twitch gave you another one.",
            "snoozesLeft", "oldSnoozesLeft", "snoozeUsed", "snoozeRefreshAt");
        yield return T(Ads.AdService.PrerollChangedType, "Preroll free time changed", "You earned pre-roll free time by running an ad, or it ran out. %prerollFree% is false when it ran out.",
            "prerollFreeSeconds", "prerollFreeText", "oldPrerollFreeSeconds", "prerollFree");
    }

    static IEnumerable<TriggerInfo> SpeechTriggers()
    {
        string[] common = { "speechId", "speechText", "speechVoice", "speechUser", "speechPlatform", "speechOrigin", "speechFrom", "speechWaiting" };
        TriggerInfo T(string type, string title, string description, params string[] more) =>
            new(type, "Core", title, description, TriggerKind.Event, type, Voice.SpeechQueue.Source) { Group = "Voice", Variables = more.Concat(common).ToArray() };
        yield return T(Voice.SpeechQueue.QueuedType, "Speech queued", "A message joined the speech queue on the Voice page. %speechWaiting% is how many were already waiting.");
        yield return T(Voice.SpeechQueue.StartedType, "Speech started", "A message started being read aloud.");
        yield return T(Voice.SpeechQueue.FinishedType, "Speech finished", "A message was read all the way through.");
        yield return T(Voice.SpeechQueue.FailedType, "Speech failed", "A message could not be read aloud. %speechError% says why.", "speechError");
        yield return T(Voice.SpeechQueue.SkippedType, "Speech skipped by a spam rule", "The spam filter kept a message from being read aloud. %speechRule% is the rule, %speechError% says what happened.", "speechRule", "speechError");
        TriggerInfo Q(string type, string title, string description, params string[] vars) =>
            new(type, "Core", title, description, TriggerKind.Event, type, Voice.SpeechQueue.Source) { Group = "Voice", Variables = vars };
        yield return Q(Voice.SpeechQueue.EmptiedType, "Speech queue emptied", "The last message finished, was skipped or was cleared, and nothing is waiting.", "speechWaiting", "speechPaused");
        yield return Q(Voice.SpeechQueue.PausedType, "Speech paused", "The speech queue paused, from the player, a recipe, or Pause after this.", "speechWaiting", "speechPaused");
        yield return Q(Voice.SpeechQueue.ResumedType, "Speech resumed", "The speech queue started again after a pause.", "speechWaiting", "speechPaused");
        yield return Q(Voice.SpeechQueue.ViewerChangedType, "Viewer voice changed", "A viewer got their own voice, or lost it, from Voice > Viewer voices or a Viewer voice step.", "viewerVoiceUser", "viewerVoice", "viewerVoiceBefore", "viewerVoiceBy");
        yield return Q(Voice.SpeechQueue.SwapStartedType, "Voice for a while started", "Everyone, or one viewer, started talking in another voice for a while.", "swapVoice", "swapViewer", "swapEveryone", "swapUntil");
        yield return Q(Voice.SpeechQueue.SwapEndedType, "Voice for a while ended", "A voice for a while ran out or was ended, and voices went back.", "swapVoice", "swapViewer", "swapEveryone");
        string[] sound = { "soundName", "soundFile", "soundPause", "soundError", "soundPitch", "soundSpeed" };
        TriggerInfo S(string type, string title, string description) => T(type, title, description, sound);
        yield return S(Voice.SpeechQueue.SoundStartedType, "Sound played", "A sound from Voice > Sounds started in something read aloud: a [tag], a word it replaces, or a spam rule. Pick one sound or any. Replays are left out unless you pick Replays.");
        yield return S(Voice.SpeechQueue.SoundFinishedType, "Sound finished", "A sound from Voice > Sounds played to the end.");
        yield return S(Voice.SpeechQueue.SoundFailedType, "Sound failed", "A sound could not play its file: it was moved, too big or too long. %soundError% says why. The message carried on without it.");
        yield return S(Voice.SpeechQueue.SoundCancelledType, "Sound cut off", "A sound was skipped or stopped before it ended.");
        yield return Q(Voice.SpeechQueue.ServiceProblemType, "Voice service problem", "An online voice service failed: a key that stopped working, no credits left, or the service is down. %voiceService% is which, %speechError% says why.", "voiceService", "voiceServiceId", "speechError");
    }

    /// <summary>True for Goal milestone, which fires at a percentage it names in At.</summary>
    public static bool NeedsPercent(string? type) => string.Equals(type, Goals.GoalService.MilestoneType, StringComparison.OrdinalIgnoreCase);

    static IEnumerable<TriggerInfo> PngTuberTriggers()
    {
        TriggerInfo T(string type, string title, string description, params string[] vars) =>
            new(type, "Core", title, description, TriggerKind.Event, type, "cuetra") { Group = "PNG Tuber", Variables = vars.Contains("pngAvatar") ? vars : [.. vars, "pngAvatar"] };
        yield return T(PngTuber.PngTuberAvatars.SwitchedType, "PNG Tuber avatar switched", "Another of your PNG Tuber avatars came on show: from the page, its hotkey, a recipe, or the one on show being deleted. %pngAvatarBy% says which.",
            "pngAvatar", "pngAvatarFolder", "pngAvatarBefore", "pngAvatarBy", "pngAvatarCount");
        yield return T(PngTuber.PngTuberAvatars.VisibleType, "PNG Tuber avatar shown or hidden", "One of your PNG Tuber avatars was shown or hidden on stream: from the page, its hotkey or a recipe. %pngAvatarShown% is true or false.",
            "pngAvatar", "pngAvatarFolder", "pngAvatarShown", "pngAvatarBy");
        yield return T(PngTuber.PngTuberService.ExpressionType, "PNG Tuber expression changed", "Your PNG Tuber switched expression: from the page, a hotkey, a recipe, a voice with its own look, or going back after a while. %pngExpressionBy% says which.",
            "pngExpression", "pngExpressionId", "pngExpressionBefore", "pngExpressionBy");
        yield return T(PngTuber.PngTuberService.StartedTalkingType, "PNG Tuber started talking", "Your PNG Tuber's mouth opened. %pngTalkingFrom% is mic, voice, sound or test. It fires often, once a sentence or so.", "pngExpression", "pngTalkingFrom");
        yield return T(PngTuber.PngTuberService.StoppedTalkingType, "PNG Tuber stopped talking", "Your PNG Tuber's mouth shut after Stay open.", "pngExpression", "pngTalkingFrom");
        yield return T(PngTuber.PngTuberService.PartType, "PNG Tuber part shown or hidden", "A part of your PNG Tuber was shown or hidden, by a recipe or the page. %pngPartShown% is true or false.", "pngPart", "pngPartId", "pngPartShown", "pngPartBy");
        yield return T(PngTuber.PngTuberService.MoveStartedType, "PNG Tuber move started", "One of your PNG Tuber moves started, from a hotkey, a recipe, an expression or the page. %pngMoveBy% says which.", "pngMove", "pngMoveId", "pngMoveBy", "pngMoveLoop");
        yield return T(PngTuber.PngTuberService.MoveFinishedType, "PNG Tuber move finished", "A PNG Tuber move played to its end, or was stopped. %pngMoveStopped% is true when it was stopped. Looping moves only finish when stopped.", "pngMove", "pngMoveId", "pngMoveBy", "pngMoveStopped");
    }

    static IEnumerable<TriggerInfo> GoalTriggers()
    {
        string[] common = { "goalId", "goalName", "goalType", "goalValue", "goalTarget", "goalLeft", "goalPercent", "goalDisplay", "goalState", "goalReached", "goalTimesReached" };
        TriggerInfo T(string type, string title, string description, params string[] more) =>
            new(type, "Core", title, description, TriggerKind.Event, type, Goals.GoalService.Source) { Group = "Goals", Variables = more.Concat(common).ToArray(), Shared = new[] { "TwitchUser" } };
        yield return T(Goals.GoalService.ProgressType, "Goal progress", "A goal moved. %goalAdded% is by how much. %user% is who did it, when it was a viewer. Pick one goal, or any.", "goalAdded", "goalReason");
        yield return T(Goals.GoalService.MilestoneType, "Goal milestone", "A goal got to a percentage you pick, like 50. Once per target.", "goalMilestone");
        yield return T(Goals.GoalService.ReachedType, "Goal reached", "A goal got to its target. %goalNextTarget% is what comes next, empty when nothing does.", "goalNextTarget");
        yield return T(Goals.GoalService.ResetType, "Goal reset", "A goal started over: a new day, week or stream, or by hand. %goalLastValue% is what it got to.", "goalLastValue", "goalLastTarget", "goalLastReached", "goalReason");
    }

    static IEnumerable<TriggerInfo> SubathonTriggers()
    {
        string[] common = { "subathonId", "subathonName", "subathonDisplay", "subathonLeft", "subathonState", "subathonEndsAt", "subathonElapsed", "subathonElapsedDisplay", "subathonTotalAdded", "subathonHappyHour" };
        TriggerInfo T(string type, string title, string description, params string[] more) =>
            new(type, "Core", title, description, TriggerKind.Event, type, Timers.Subathon.Source) { Group = "Subathon", Variables = more.Concat(common).ToArray() };
        yield return T(Timers.Subathon.StartedType, "Subathon started", "A subathon started, from the Timers page or Start subathon. Pick one subathon, or any.");
        yield return T(Timers.Subathon.PausedType, "Subathon paused", "The subathon was paused.");
        yield return T(Timers.Subathon.ResumedType, "Subathon resumed", "The subathon went on after a pause.");
        yield return T(Timers.Subathon.EndedType, "Subathon ended", "The subathon's time ran out, or End subathon ended it.");
        yield return T(Timers.Subathon.TimeAddedType, "Subathon time added", "Time was added or taken away, by a sub, bits, a recipe or by hand. %subathonAdded% is the seconds, after the cap.", "subathonAdded", "subathonAddedDisplay", "subathonReason");
        yield return T(Timers.Subathon.TimeLeftType, "Subathon time left reached", "The time left counted down to a time you pick, like 1:00:00. Fires again if time is added and it comes back down.", "subathonMark");
        yield return T(Timers.Subathon.RunningForType, "Subathon running for", "The subathon has run for a time you pick, like 12:00:00, not counting pauses. Once per subathon.", "subathonMark");
        yield return T(Timers.Subathon.HappyStartedType, "Happy hour started", "Happy hour started on the subathon.", "happyMinutes", "happyMultiplier");
        yield return T(Timers.Subathon.HappyEndedType, "Happy hour ended", "Happy hour ran out or was ended.");
    }

    public static TriggerInfo? TriggerFor(Trigger t) => t.Kind switch
    {
        TriggerKind.Command => Triggers[0],
        TriggerKind.Timer => Triggers[1],
        _ => EventEntry(t),
    };

    static TriggerInfo? EventEntry(Trigger t)
    {
        // Many platforms use the same type names (chat.message on YouTube and Kick), so the source decides.
        var same = AllTriggers.Where(i => i.Kind == TriggerKind.Event && string.Equals(i.Type, t.Type, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.FirstOrDefault(i => string.Equals(i.Source, t.Source, StringComparison.OrdinalIgnoreCase))
               ?? same.FirstOrDefault(i => i.Source is null)
               ?? same.FirstOrDefault();
    }

    /// <summary>Search by words, matching title, category, kind and description. Best matches first.</summary>
    public static IReadOnlyList<StepInfo> SearchSteps(string query) => Search(AllSteps, query, s => (s.Title, s.Group is null ? s.Category : $"{s.Category} {s.Group}", s.Also is null ? s.Kind : $"{s.Kind} {s.Also}", s.Description));

    public static IReadOnlyList<TriggerInfo> SearchTriggers(string query) =>
        Search(AllTriggers, query, t => (t.Title, t.Group is null ? t.Category : $"{t.Category} {t.Group}", t.Type ?? t.Id, t.Description));

    static IReadOnlyList<T> Search<T>(IEnumerable<T> items, string query, Func<T, (string Title, string Category, string Kind, string Description)> text)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return items.ToList();
        return items
            .Select(i => (Item: i, Score: Score(text(i), words)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Item)
            .ToList();
    }

    static int Score((string Title, string Category, string Kind, string Description) t, string[] words)
    {
        var total = 0;
        foreach (var w in words)
        {
            int s = t.Title.StartsWith(w, StringComparison.OrdinalIgnoreCase) ? 8
                : t.Title.Contains(w, StringComparison.OrdinalIgnoreCase) ? 6
                : t.Kind.Contains(w, StringComparison.OrdinalIgnoreCase) ? 5
                : t.Category.Contains(w, StringComparison.OrdinalIgnoreCase) ? 3
                : t.Description.Contains(w, StringComparison.OrdinalIgnoreCase) ? 1
                : 0;
            if (s == 0) return 0;      // every word must match somewhere
            total += s;
        }
        // Typing a whole title puts that one first: "delay" is Delay before Wait for chat.
        return string.Equals(t.Title, string.Join(' ', words), StringComparison.OrdinalIgnoreCase) ? total + 4 : total;
    }
}
