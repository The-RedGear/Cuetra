using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cuetra.Core.Recipes;

/// <summary>
/// A recipe: when one of its triggers matches, run its steps on its queue.
/// Stored as one JSON file per recipe in UserData/Recipes.
/// </summary>
public sealed class Recipe
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Labels like Voice AI, from the same list rewards and commands use. AI: do what I said can run every
    /// recipe with a tag. Null when it has none, so older files stay as they were.
    /// </summary>
    public List<string>? Tags { get; set; }

    /// <summary>Queue name. Recipes on a blocking queue run one at a time in arrival order.</summary>
    public string Queue { get; set; } = "default";

    public List<Trigger> Triggers { get; set; } = new();

    /// <summary>The steps of a normal recipe. A recipe with states keeps its steps in States instead.</summary>
    public List<Step> Steps { get; set; } = new();

    /// <summary>Normal runs its steps every time. The others remember a state and run that state's steps.</summary>
    public RecipeType Type { get; set; } = RecipeType.Normal;

    /// <summary>
    /// Switch, Hold and Momentary: On then Off. Cycle: two or more named states, in order.
    /// Null for a normal recipe. See RecipeStates.
    /// </summary>
    public List<RecipeState>? States { get; set; }

    /// <summary>Hold: how long it stays on before it turns itself off.</summary>
    public int HoldSeconds { get; set; } = 60;

    /// <summary>Hold: what turning it on again does while it is already on.</summary>
    public HoldAgain HoldAgain { get; set; } = HoldAgain.Restart;

    /// <summary>Router and Variants: the value that picks a case or variant, with %variables%, like %rewardName% or %input0%.</summary>
    public string? RouteOn { get; set; }

    /// <summary>Deck: any card each time, or no repeats until every card is drawn.</summary>
    public DeckDraw Draw { get; set; } = DeckDraw.Shuffle;

    /// <summary>Counter: how much one trigger adds or takes away, with %variables%, like 1 or %bits%.</summary>
    public string? CountBy { get; set; }

    /// <summary>Counter: after the highest goal is reached, the count starts again at 0.</summary>
    public bool CountResets { get; set; }
    public Cooldown? Cooldown { get; set; }

    /// <summary>Write "skipped (cooldown, role)" lines to Activity. Turn off for recipes that fire on every chat message.</summary>
    public bool LogSkips { get; set; } = true;

    /// <summary>Run even while its queue is paused.</summary>
    public bool AlwaysRun { get; set; }

    /// <summary>Run one of its top-level steps, picked at random, instead of all of them.</summary>
    public bool Random { get; set; }

    /// <summary>Start all top-level steps at once instead of one after another.</summary>
    public bool Concurrent { get; set; }

    /// <summary>Leave its runs out of Run History and the queue counts. Activity still shows them.</summary>
    public bool ExcludeFromHistory { get; set; }

    /// <summary>
    /// Counts toward the Leaderboard's recipe stats (Recipes ran, Commands, top recipe and command, uses).
    /// Off unless the streamer picks it, so a recipe that runs for everyone, like a points earner, does
    /// not swamp the board. Runs are recorded either way, so turning it on later counts past runs too.
    /// </summary>
    public bool TrackOnLeaderboards { get; set; }

    /// <summary>Situations for the Simulate button, in the order they fire. Optional.</summary>
    public List<SimScenario>? Scenarios { get; set; }

    /// <summary>How Simulate picks among the scenarios.</summary>
    public SimulateMode SimulateMode { get; set; } = SimulateMode.Selected;

    /// <summary>Group shown in the Recipes list, like "Chat commands". Empty means "No group". Display only.</summary>
    public string? Group { get; set; }

    /// <summary>A folder inside the group, to tuck away recipes you rarely open. Display only.</summary>
    public string? Folder { get; set; }

    /// <summary>Icon name from RecipeIcons, for example "bolt", or "custom:name" for an imported icon. Display only.</summary>
    public string? Icon { get; set; }

    /// <summary>Highlight color as #RRGGBB. Display only.</summary>
    public string? Color { get; set; }

    [JsonIgnore] public string? SourceFile { get; set; }
}

/// <summary>What kind of recipe it is. Every kind but Normal remembers a state between runs.</summary>
public enum RecipeType
{
    /// <summary>Runs its steps every time a trigger fires.</summary>
    Normal,
    /// <summary>On or off. Each side has its own steps; triggers flip it, or turn it on or off.</summary>
    Switch,
    /// <summary>Steps through named states in order, like scenes, each with its own steps.</summary>
    Cycle,
    /// <summary>A switch that turns itself off after a set time.</summary>
    Hold,
    /// <summary>A switch for things that start and end, like a hype train: one trigger turns it on, its partner turns it off.</summary>
    Momentary,
    /// <summary>A general state machine: named stages, triggers that only work in some stages, and stages that move on by themselves.</summary>
    Stages,
    /// <summary>Each run picks one case by a value, like the reward name, and runs that case's steps. Remembers nothing.</summary>
    Router,
    /// <summary>Cues at set times after it starts, like an intro: 0 s, 5 s, 12 s. A stop trigger ends it early.</summary>
    Timeline,
    /// <summary>Draws one card each run, at random or shuffled with no repeats, and runs that card's steps.</summary>
    Deck,
    /// <summary>A running number, like a sub goal. Triggers add to it; goal tabs run when the count reaches them.</summary>
    Counter,
    /// <summary>One list of steps on the Base tab. Each variant tab changes some of their settings when its values match, like a different animation for one artist.</summary>
    Variants,
}

/// <summary>Deck: how a card is drawn.</summary>
public enum DeckDraw
{
    /// <summary>Any card each time; a card can come up twice in a row.</summary>
    Random,
    /// <summary>No repeats until every card has been drawn, then it shuffles again.</summary>
    Shuffle,
}

/// <summary>Hold: turning it on while it is already on.</summary>
public enum HoldAgain
{
    /// <summary>Starts the time again from the beginning.</summary>
    Restart,
    /// <summary>Adds the hold time to what is left.</summary>
    AddTime,
    /// <summary>Changes nothing.</summary>
    Ignore,
}

/// <summary>One state of a recipe with states: its name and the steps that run on entering it.</summary>
public sealed class RecipeState
{
    public string Name { get; set; } = "";
    public List<Step> Steps { get; set; } = new();

    /// <summary>Stages: after this many seconds in this stage it moves on by itself. Null means it waits for a trigger.</summary>
    public int? AfterSeconds { get; set; }

    /// <summary>Stages: where it moves on to by itself. Empty means the next stage.</summary>
    public string? Then { get; set; }

    /// <summary>
    /// Router: the values this case runs for, separated by commas. A number range like 1-5 matches
    /// numbers in it, * matches anything. Empty means the case's own name.
    /// </summary>
    public string? Match { get; set; }

    /// <summary>Timeline: seconds after the start that this cue runs. Null counts as 0. Counter: the goal; null runs on every change.</summary>
    public double? At { get; set; }

    /// <summary>Deck: how likely this card is next to the others. Null counts as 1.</summary>
    public int? Weight { get; set; }

    /// <summary>
    /// Variants: the settings this variant changes, by step id, then setting name, then the value it
    /// uses instead of the Base tab's. Null on the Base tab and on every other type. See RecipeVariants.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>>? Changes { get; set; }

    /// <summary>Variants: what this variant looks at, with %variables%, like %artist% or %userName%.</summary>
    public string? Watch { get; set; }

    /// <summary>Variants: how the value is compared with Match: is (the default), is not, contains, starts with or ends with.</summary>
    public string? How { get; set; }

    /// <summary>
    /// True: switched off. A router, variants recipe, deck, timeline or counter skips it when it picks
    /// by itself; Test and a trigger or Set state that names it still run it. Null means on.
    /// </summary>
    public bool? Off { get; set; }
}

/// <summary>
/// A situation the Simulate button fires: which kind of trigger, who caused it, their roles, what
/// they typed, and extra variables (like viewers for a raid). Always simulated: chat is never
/// posted, and points or variables change only when the host lets simulations update stats.
/// </summary>
public sealed class SimScenario
{
    public string Name { get; set; } = "Scenario";
    public bool Enabled { get; set; } = true;

    /// <summary>A Catalog trigger id: command, chat.message, chat.first, sub, resub, subgift, raid, timer, any.</summary>
    public string Trigger { get; set; } = "chat.message";
    public string User { get; set; } = "Tester";
    public List<string> Roles { get; set; } = new();
    public string? Message { get; set; }
    public Dictionary<string, string> Args { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>How the Simulate button picks a scenario.</summary>
public enum SimulateMode
{
    /// <summary>The one picked in the drop-down.</summary>
    Selected,
    /// <summary>Each press fires the next enabled scenario, top to bottom, then starts over.</summary>
    InOrder,
    /// <summary>Each press fires a random enabled scenario.</summary>
    Random,
}

/// <summary>A folder in the Recipes list. Saved in Recipes/_groups.json so empty groups and colors survive.</summary>
public sealed class RecipeGroup
{
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public bool Collapsed { get; set; }

    /// <summary>Folders inside the group, in order. Kept here so empty folders and folding survive.</summary>
    public List<RecipeFolder>? Folders { get; set; }
}

public sealed class RecipeFolder
{
    public string Name { get; set; } = "";
    public bool Collapsed { get; set; }

    /// <summary>Optional, display only: an icon name or custom:name. Empty shows the folder icon.</summary>
    public string? Icon { get; set; }

    /// <summary>Optional, display only: #RRGGBB for the folder icon. Empty uses the folder color.</summary>
    public string? Color { get; set; }
}

/// <summary>The icons a recipe or group can show. The app maps each name to a glyph.</summary>
public static class RecipeIcons
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "bolt", "chat", "wave", "coin", "shop", "star", "trophy", "heart", "users", "user",
        "timer", "clock", "calendar", "bell", "mail", "music", "volume", "camera", "video", "game",
        "shield", "flag", "pin", "link", "globe", "search", "lock", "home", "play", "pause",
        "stop", "refresh", "code", "settings", "alert", "info", "megaphone", "check", "mic", "live", "lightbulb",
    };

    public static bool IsKnown(string? name) => name is not null && All.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// An icon id as everything with an icon stores it: "" for none (or "none"), a built-in name from
    /// <see cref="All"/>, or an icon you added (custom:name). Null when there is no such icon. With a
    /// library, an added icon must still be in it. "person" and "smile" are names Cuetra 0.1.0-alpha.13
    /// gave the chat header; they mean user and wave.
    /// </summary>
    public static string? Usable(string? id, Icons.IconLibrary? library)
    {
        var n = (id ?? "").Trim();
        if (n.Length == 0 || n.Equals("none", StringComparison.OrdinalIgnoreCase)) return "";
        if (n.Equals("person", StringComparison.OrdinalIgnoreCase)) return "user";
        if (n.Equals("smile", StringComparison.OrdinalIgnoreCase)) return "wave";
        if (All.FirstOrDefault(a => a.Equals(n, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        if (n.StartsWith(Icons.IconLibrary.Prefix, StringComparison.OrdinalIgnoreCase) && n.Length > Icons.IconLibrary.Prefix.Length)
            return library is null ? n : library.Get(n)?.Id;
        return null;
    }

    /// <summary>
    /// The Segoe Fluent Icons character for a name, for the app and for Cuetra's web pages (the OBS
    /// dock). Unknown names (like old "mdi:" ids) get the lightning bolt.
    /// </summary>
    public static string Glyph(string? name) => (name ?? "").ToLowerInvariant() switch
    {
        "chat" => "\uE8BD",
        "wave" => "\uE76E",
        "coin" => "\uE8C7",
        "shop" => "\uE719",
        "star" => "\uE734",
        "trophy" => "\uE735",
        "heart" => "\uEB51",
        "users" => "\uE716",
        "user" => "\uE77B",
        "timer" => "\uE916",
        "clock" => "\uE823",
        "calendar" => "\uE787",
        "bell" => "\uEA8F",
        "mail" => "\uE715",
        "music" => "\uE8D6",
        "volume" => "\uE767",
        "camera" => "\uE722",
        "video" => "\uE714",
        "game" => "\uE7FC",
        "shield" => "\uEA18",
        "flag" => "\uE7C1",
        "pin" => "\uE718",
        "link" => "\uE71B",
        "globe" => "\uE774",
        "search" => "\uE721",
        "lock" => "\uE72E",
        "home" => "\uE80F",
        "play" => "\uE768",
        "pause" => "\uE769",
        "stop" => "\uE71A",
        "refresh" => "\uE72C",
        "code" => "\uE943",
        "settings" => "\uE713",
        "folder" => "\uE8B7",
        "alert" => "\uE7BA",
        "info" => "\uE946",
        "megaphone" => "\uE789",
        "check" => "\uE73E",
        "mic" => "\uE720",
        "live" => "\uE93E",
        "lightbulb" => "\uEA80",
        _ => "\uE945",
    };
}

public enum TriggerKind
{
    /// <summary>A chat command like !hello. Matches the first word of a chat message.</summary>
    Command,

    /// <summary>Any ShowEvent by Source and Type, for example twitch/raid.</summary>
    Event,

    /// <summary>A timer finished. Set Timer to the timer id, or "*" for any timer.</summary>
    Timer,
}

public sealed class Trigger
{
    /// <summary>Command triggers, display only: a name for the Commands page, like "Spam bot catcher". Empty shows the command.</summary>
    public string? Name { get; set; }

    /// <summary>
    /// Core > Test triggers: the arguments a test run gets, by name, like rawInput = Mowbrizzle_. A test
    /// trigger never fires by itself; Simulate and Run for real use these. Null on every other trigger.
    /// </summary>
    public Dictionary<string, string>? TestArgs { get; set; }

    /// <summary>
    /// A cooldown for this trigger alone, on top of the recipe's own. Null or zero seconds means none.
    /// Kept apart per trigger, so !hi and !hello on one recipe cool down separately, and a Follow trigger
    /// can wait 30 seconds between alerts while the recipe's other triggers do not.
    /// </summary>
    public Cooldown? Cooldown { get; set; }

    /// <summary>Only fires while a platform says you are live. Off by default.</summary>
    public bool OnlyLive { get; set; }

    /// <summary>The number AtLeast and AtMost compare: a variable the trigger gives, like bits or viewers. Empty is amount.</summary>
    public string? Amount { get; set; }
    /// <summary>Only fires when Amount is at least this.</summary>
    public double? AtLeast { get; set; }
    /// <summary>Only fires when Amount is at most this.</summary>
    public double? AtMost { get; set; }

    /// <summary>"stream": only each viewer's first time this stream. "ever": only their first time ever. Empty is every time.</summary>
    public string? FirstTime { get; set; }

    /// <summary>1 to 99: fires only this percent of the time. Empty is always.</summary>
    public int? Chance { get; set; }

    /// <summary>2 or more: fires only on every Nth match, like every 10th follow.</summary>
    public int? EveryNth { get; set; }

    /// <summary>Only between these local times, "18:00" to "23:30". A To before From runs past midnight.</summary>
    public string? FromTime { get; set; }
    public string? ToTime { get; set; }

    /// <summary>Sub triggers: only these tiers, "1", "2", "3" or "prime". Empty is any tier.</summary>
    public List<string>? Tiers { get; set; }

    /// <summary>Only on these days: Monday to Sunday. Empty is every day.</summary>
    public List<string>? Days { get; set; }

    /// <summary>Only viewers in one of these groups.</summary>
    public List<string>? InGroups { get; set; }
    /// <summary>Never viewers in any of these groups.</summary>
    public List<string>? SkipGroups { get; set; }

    /// <summary>Only these viewers, by name (no @).</summary>
    public List<string>? OnlyViewers { get; set; }
    /// <summary>Never these viewers, by name.</summary>
    public List<string>? SkipViewers { get; set; }
    /// <summary>Never you: the broadcaster's own account.</summary>
    public bool SkipSelf { get; set; }
    /// <summary>Only viewers who follow you (as far as Cuetra knows).</summary>
    public bool FollowersOnly { get; set; }
    /// <summary>Only viewers who watched at least this many minutes; WatchScope "stream" counts this stream, else all time.</summary>
    public double? MinWatchMinutes { get; set; }
    public string? WatchScope { get; set; }
    /// <summary>Only viewers with at least this many points of Currency (empty is your first currency).</summary>
    public long? MinPoints { get; set; }
    public string? Currency { get; set; }
    /// <summary>Only when a variable compares: VarCompare is "is", "is not", "contains", "at least" or "at most".</summary>
    public string? VarName { get; set; }
    public string? VarCompare { get; set; }
    public string? VarValue { get; set; }
    /// <summary>Only while OBS is on one of these scenes.</summary>
    public List<string>? Scenes { get; set; }
    /// <summary>Only while your live viewer count is in this range.</summary>
    public int? MinViewers { get; set; }
    public int? MaxViewers { get; set; }
    /// <summary>Minutes into the stream: LiveMode "within" runs only in the first that many, "after" only after them.</summary>
    public int? LiveMinutes { get; set; }
    public string? LiveMode { get; set; }
    /// <summary>At most this many times a stream, in all and for each viewer.</summary>
    public int? MaxPerStream { get; set; }
    public int? MaxPerViewer { get; set; }
    /// <summary>Only between these dates each year, "12-01" to "12-31" (month-day). A To before From runs over New Year.</summary>
    public string? FromDate { get; set; }
    public string? ToDate { get; set; }
    /// <summary>Never when the message has one of these words, comma separated.</summary>
    public string? SkipWords { get; set; }
    /// <summary>Never while a Twitch ad is running.</summary>
    public bool SkipDuringAds { get; set; }
    /// <summary>
    /// The block list: not while one of these is going. "recipe:&lt;id&gt;", "category:&lt;name&gt;", "any" (any other
    /// recipe) or "alert" (the built-in alert overlay is showing). See <see cref="TriggerBlocks"/>.
    /// </summary>
    public List<string>? NotWhile { get; set; }
    /// <summary>When the block list holds it back: true waits until the activity ends, false skips it.</summary>
    public bool NotWhileWait { get; set; }

    /// <summary>Command triggers, display only: the group it is listed under on the Commands page it is listed under. Empty means no group.</summary>
    public string? Group { get; set; }

    /// <summary>Display only: the folder inside its group. Empty means no folder.</summary>
    public string? Folder { get; set; }

    /// <summary>Display only: an icon name from RecipeIcons or custom:name. Empty shows the default icon.</summary>
    public string? Icon { get; set; }

    /// <summary>Display only: #RRGGBB for the icon. Empty uses the usual color.</summary>
    public string? Color { get; set; }

    public TriggerKind Kind { get; set; } = TriggerKind.Command;

    /// <summary>
    /// Command triggers brought in from Streamer.bot: that command's id there, so a script's
    /// CPH.EnableCommand(id) and DisableCommand(id) still find it. Empty for commands made in Cuetra.
    /// </summary>
    public string? StreamerBotId { get; set; }

    /// <summary>
    /// For recipes with states: what this trigger does. Empty means the type's usual one: flip for a
    /// switch, next for a cycle, on for hold and momentary. Also on, off, next, previous or a state's name.
    /// </summary>
    public string? Does { get; set; }

    /// <summary>
    /// For recipes that remember a state: this trigger only works while the recipe is in one of these
    /// states (names, separated by commas). Empty means any state.
    /// </summary>
    public string? OnlyIn { get; set; }

    /// <summary>A turned-off trigger is kept but never fires.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>For Command triggers: "!hello". Aliases also match.</summary>
    public string? Command { get; set; }

    /// <summary>
    /// For Command triggers that share a command made elsewhere: that command's id (its Options.Id).
    /// The recipe runs whenever that command runs, with its cooldown, who can use it and counters.
    /// Such a trigger has no command words of its own.
    /// </summary>
    public string? UsesCommand { get; set; }

    /// <summary>True for a Command trigger that shares another recipe's command.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SharesCommand => Kind == TriggerKind.Command && !string.IsNullOrWhiteSpace(UsesCommand);
    public List<string>? Aliases { get; set; }
    public CommandOptions? Options { get; set; }
    public CommandMode Mode { get; set; } = CommandMode.Basic;
    public CommandLocation Location { get; set; } = CommandLocation.Start;
    public bool CaseSensitive { get; set; }

    /// <summary>Quick action triggers: show the button only on this platform's messages, viewers and events ("twitch", "youtube", "kick"). Empty means every platform.</summary>
    public string? Platform { get; set; }

    /// <summary>Quick action triggers: in the ⋮ menu when you hover, instead of a button of its own.</summary>
    public bool Collapse { get; set; }

    /// <summary>Quick action triggers: where the button sits among the others, set by dragging it. Lower comes first. Buttons without one follow, in recipe order.</summary>
    public int? Order { get; set; }

    /// <summary>Platform filter. "*" or empty means any platform.</summary>
    public string? Source { get; set; }

    /// <summary>For Event triggers: the event type, for example "raid" or "chat.message". "*" means any.</summary>
    public string? Type { get; set; }

    /// <summary>For Timer triggers: the timer id, or "*" for any.</summary>
    public string? Timer { get; set; }

    /// <summary>For triggers that fire at a time, like Subathon time left reached: a length like 1:00:00 or 30m.</summary>
    public string? At { get; set; }
    public string? Gesture { get; set; }

    /// <summary>For Custom event triggers: the event name from Fire custom event. Empty or * is any.</summary>
    public string? EventName { get; set; }

    /// <summary>For Audio level triggers (the input is in EventName): the level in dB, like -20.</summary>
    public double? Level { get; set; }
    /// <summary>For Audio level triggers: true fires when the input goes quiet, below Level, instead of loud.</summary>
    public bool LevelBelow { get; set; }
    /// <summary>For Audio level triggers: how long the level has to stay there first, in milliseconds.</summary>
    public int? HoldMs { get; set; }

    /// <summary>For Reward redeemed triggers: the reward's id on the Rewards page. Empty or * is any reward.</summary>
    public string? Reward { get; set; }

    /// <summary>For Voice triggers: only messages in this voice (one of the voices it uses). Empty is any voice.</summary>
    public string? Voice { get; set; }
    /// <summary>For Voice triggers: only messages from these, comma separated: speak page, recipe, ai reply, script, replay. Empty is any.</summary>
    public string? SpeechFrom { get; set; }
    /// <summary>For Voice triggers: only messages read as this viewer. Empty is anyone.</summary>
    public string? Viewer { get; set; }
    /// <summary>Only match when the actor has at least one of these roles (broadcaster, moderator, vip, subscriber).</summary>
    public List<string>? Roles { get; set; }

    /// <summary>For chat-based triggers: only match when the message contains this text (case-insensitive).</summary>
    public string? TextContains { get; set; }

    /// <summary>For chat message triggers: "with" matches only messages with a GIF, "without" only ones without. Empty is any.</summary>
    public string? Gif { get; set; }

    /// <summary>Ignore events whose actor login is in the host's bot list. Default true.</summary>
    public bool IgnoreBots { get; set; } = true;

    /// <summary>Where the node view shows this trigger, once someone moved it there. Display only.</summary>
    public NodeSpot? Node { get; set; }
}

public sealed class Cooldown
{
    /// <summary>Seconds before the recipe can fire again for anyone.</summary>
    public int GlobalSeconds { get; set; }

    /// <summary>Seconds before the same viewer can fire it again.</summary>
    public int UserSeconds { get; set; }

    /// <summary>Broadcaster and moderators skip cooldowns. Default true.</summary>
    public bool ModsBypass { get; set; } = true;
}

/// <summary>
/// One step. Kind picks the behavior (see StepRegistry). Args values are strings and support
/// %variables%. Then/Else are used by "if"; Steps by "group".
/// </summary>
public sealed class Step
{
    /// <summary>
    /// A short id that stays with the step when it moves. Given only when something has to point at
    /// the step, like a variant that changes its settings. Null for most steps.
    /// </summary>
    public string? Id { get; set; }

    public int Weight { get; set; } = 1;
    public string Kind { get; set; } = "";
    public bool Enabled { get; set; } = true;

    [JsonConverter(typeof(LenientStringDictionaryConverter))]
    public Dictionary<string, string> Args { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<Step>? Then { get; set; }
    public List<Step>? Else { get; set; }
    public List<Step>? Steps { get; set; }

    public string? Arg(string name) => Args.TryGetValue(name, out var v) ? v : null;

    /// <summary>Where the node view shows this step, once someone moved it there. Display only: never changes how it runs.</summary>
    public NodeSpot? Node { get; set; }

    /// <summary>A group folded shut in the steps list. Display only: saved so it stays folded, never changes how it runs.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Collapsed { get; set; }
}

/// <summary>
/// A box's place in the node view, in canvas pixels. A step inside a group counts from the group's
/// top left corner, so moving the group takes its steps along. Display only.
/// </summary>
public sealed class NodeSpot
{
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class QueueDefinition
{
    public string Name { get; set; } = "default";

    /// <summary>Display only: the group it is listed under. Empty means no group.</summary>
    public string? Group { get; set; }

    /// <summary>Display only: the folder inside its group. Empty means no folder.</summary>
    public string? Folder { get; set; }

    /// <summary>Display only: an icon name from RecipeIcons or custom:name. Empty shows the default icon.</summary>
    public string? Icon { get; set; }

    /// <summary>Display only: #RRGGBB for the icon. Empty uses the usual color.</summary>
    public string? Color { get; set; }

    public const int DefaultMaxRunning = 25;
    public const int DefaultMaxWaiting = 500;

    /// <summary>True: one run at a time, in order. False: runs start immediately and overlap.</summary>
    public bool Blocking { get; set; }

    /// <summary>
    /// How many runs may go at the same time on a non-blocking queue. Further runs wait their turn.
    /// Blocking queues always run one. Empty means 25.
    /// </summary>
    public int? MaxRunning { get; set; }

    /// <summary>
    /// How many runs may wait their turn, or wait while the queue is paused. Past this, new runs are
    /// turned away with an Activity warning instead of piling up. 0 means "skip it if the queue is busy".
    /// Empty means 500.
    /// </summary>
    public int? MaxWaiting { get; set; }

    [JsonIgnore] public int RunningLimit => Blocking ? 1 : Math.Max(1, MaxRunning ?? DefaultMaxRunning);
    [JsonIgnore] public int WaitingLimit => Math.Max(0, MaxWaiting ?? DefaultMaxWaiting);
}

/// <summary>Lets people write "amount": 5 or "enabled": true in step args without quoting.</summary>
public sealed class LenientStringDictionaryConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Step args must be an object.");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) return result;
            var key = reader.GetString()!;
            reader.Read();
            result[key] = reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString()!,
                JsonTokenType.Number => System.Text.Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                JsonTokenType.Null => "",
                _ => throw new JsonException($"Step arg '{key}' must be a string, number or true/false.")
            };
        }
        throw new JsonException("Unterminated step args.");
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var kv in value) writer.WriteString(kv.Key, kv.Value);
        writer.WriteEndObject();
    }
}
