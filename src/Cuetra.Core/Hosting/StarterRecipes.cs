using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Goals;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Timers;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Hosting;

/// <summary>
/// A ready-made recipe a page offers with one click. Icon is for the card on the page only: the recipe
/// it adds has no icon or color, so it looks like any recipe the streamer made. Make may set things up
/// the recipe needs (a timer, a reward, a currency) and throws InvalidOperationException with what to
/// do first when it cannot be made yet.
/// </summary>
public sealed record StarterRecipe(string Id, string Page, string Title, string Blurb, string Icon, string Group, Func<ShowHost, Recipe> Make);

/// <summary>
/// Starter recipes for beginners, by page: Voice, Sounds, Points, Timers, Quotes, Rewards, Commands, Goals and Ads.
/// Each one is an ordinary recipe once added. Adding never overwrites a recipe that is already there,
/// and Settings > Show starter recipes hides them all.
/// </summary>
public static class StarterRecipes
{
    public const string Voice = "voice", Sounds = "sounds", Points = "points", Timers = "timers", Quotes = "quotes", Rewards = "rewards", Commands = "commands", Goals = "goals", Ads = "ads";

    /// <summary>The currency points starters use: Cog Coins when it is there, else your first currency.</summary>
    public const string DefaultCurrency = "cogCoins";

    /// <summary>The timer the BRB starters use.</summary>
    public const string BrbTimer = "brb";

    /// <summary>The reward the hydrate reward starter makes.</summary>
    public const string HydrateReward = "Hydrate";

    /// <summary>The voice command and recipe group the Talk to your AI starter uses.</summary>
    public const string VoiceAiCommand = "Talk to AI", VoiceAiGroup = "Voice AI";

    public static IReadOnlyList<StarterRecipe> All { get; } = Build().ToList();

    public static IReadOnlyList<StarterRecipe> For(string page) => All.Where(s => s.Page == page).ToList();

    public static StarterRecipe? Find(string id) => All.FirstOrDefault(s => s.Id == id);

    /// <summary>Which starters are already in your recipes, by id.</summary>
    public static HashSet<string> Added(Storage.UserDataPaths paths)
    {
        var have = GroupFiles.ReadIds(paths.Recipes);
        return All.Where(s => have.Contains(s.Id)).Select(s => s.Id).ToHashSet();
    }

    /// <summary>
    /// Adds one starter to Recipes and reloads them. False when a recipe with its id is already there.
    /// Throws InvalidOperationException when it cannot be made yet, saying what to do first.
    /// </summary>
    public static bool Add(ShowHost host, string id)
    {
        var starter = Find(id) ?? throw new InvalidOperationException($"There is no starter recipe called {id}.");
        if (GroupFiles.ReadIds(host.Paths.Recipes).Contains(id)) return false;
        var recipe = starter.Make(host);
        recipe.Id = starter.Id;
        recipe.Group = starter.Group;
        recipe.Icon = null;
        recipe.Color = null;
        GroupFiles.Upsert(GroupFiles.PathForGroup(host.Paths.Recipes, starter.Group), starter.Group, recipe);
        host.ReloadRecipes();
        host.Activity.Info("recipe", $"Added the starter recipe {recipe.Name} to Recipes, in {starter.Group}.");
        return true;
    }

    static IEnumerable<StarterRecipe> Build()
    {
        // ---------------------------------------------------------------- Voice
        yield return new("voice-pick", Voice, "!voice: viewers pick their voice",
            "!voice list shows the voices you allow on the Viewer voices page, !voice Plankton picks one, !voice reset goes back to normal.", "users", "Voice", _ => new Recipe
            {
                Name = "!voice: viewers pick their voice",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!voice" } },
                Cooldown = new Cooldown { UserSeconds = 5 },
                Steps =
                {
                    If("%rawInput%", "isEmpty", ListVoices(),
                    [
                        If("%rawInput%", "equals", "list", ListVoices(),
                        [
                            If("%rawInput%", "equals", "reset",
                            [
                                S("tts.viewer-voice", ("action", "clear")),
                                Reply("You are back to the normal voice."),
                            ],
                            [
                                S("tts.viewer-voice", ("action", "set"), ("voice", "%rawInput%")),
                                If("%viewerVoiceOk%", "isTrue",
                                    [Reply("You now talk as %viewerVoice%.")],
                                    [Reply("%viewerVoiceProblem%")]),
                            ]),
                        ]),
                    ]),
                },
            });

        yield return new("voice-read-chat", Voice, "Read chat aloud",
            "Every chat message, in each viewer's own voice. Commands are skipped, and it holds back when 5 are waiting.", "chat", "Voice", _ => new Recipe
            {
                Name = "Read chat aloud", LogSkips = false,
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage } },
                Steps = { S("tts.read-chat", ("maxWaiting", "5")) },
            });

        yield return new("voice-tts", Voice, "!tts message",
            "Viewers type !tts and a message to have it read aloud in their voice. 30 second cooldown each.", "volume", "Voice", _ => new Recipe
            {
                Name = "!tts message",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!tts" } },
                Cooldown = new Cooldown { UserSeconds = 30 },
                Steps =
                {
                    If("%rawInput%", "isEmpty",
                        [Reply("Type !tts and what to say, like !tts hello chat")],
                        [S("tts.speak", ("text", "%rawInput%"), ("who", "%userName%"), ("maxWaiting", "5"))]),
                },
            });

        yield return new("voice-skip", Voice, "!skip for mods", "Mods type !skip to cut off what is being read aloud.", "stop", "Voice", _ => new Recipe
        {
            Name = "!skip for mods",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!skip", Roles = new() { Roles.Moderator } } },
            Steps = { S("tts.control", ("action", "skip")) },
        });

        yield return new("voice-swap", Voice, "!voiceswap for mods", "Everyone talks in one random voice for 2 minutes, then it goes back.", "refresh", "Voice", _ => new Recipe
        {
            Name = "!voiceswap for mods",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!voiceswap", Roles = new() { Roles.Moderator } } },
            Steps =
            {
                S("tts.voice-for", ("action", "start"), ("voice", SpeechQueue.RandomVoiceName), ("for", "2m")),
                S("chat.send", ("text", "Everyone talks as %swapVoice% for 2 minutes!")),
            },
        });

        yield return new("voice-ai", Voice, "Talk to your AI",
            "Say Hey Cuetra, then what you want, like lightning strike on sniper. The AI runs one of your recipes tagged Voice AI (or in a Voice AI group) on that viewer, or just answers you out loud.", "mic", "Voice", host =>
            {
                // The wake word: a Start voice command, so the words after it are %spokenTextInput%.
                if (!host.VoiceControl.Settings.Commands.Any(c => string.Equals(c.Name, VoiceAiCommand, StringComparison.OrdinalIgnoreCase)))
                {
                    try { host.VoiceControl.SaveCommand(null, new Tools.VoiceCommand { Name = VoiceAiCommand, Phrases = "Hey Cuetra", Location = Tools.VoiceControl.Start }); }
                    catch (ArgumentException ex) { throw new InvalidOperationException($"Could not add the voice command {VoiceAiCommand}: {ex.Message}"); }
                }
                return new Recipe
                {
                    Name = "Talk to your AI",
                    Triggers = { new Trigger { Kind = TriggerKind.Event, Source = Tools.VoiceControl.Source, Type = Tools.VoiceControl.CommandType, EventName = VoiceAiCommand } },
                    Steps =
                    {
                        S("ai.command", ("recipes", VoiceAiGroup)),
                        S("tts.speak", ("text", "%aiCommandReply%")),
                    },
                };
            });

        // ---------------------------------------------------------------- Ads
        yield return new("ads-warn-chat", Ads, "Warn chat before an ad",
            "A minute before your next scheduled ad, tells chat it is coming.", "chat", "Ads", _ => new Recipe
            {
                Name = "Warn chat before an ad",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = Core.Ads.AdService.CountdownType, At = "1m" } },
                Steps = { S("chat.send", ("text", "Ad break in 1 minute. Grab a drink, we will be right back!")) },
            });

        yield return new("ads-thanks", Ads, "Thank chat after an ad",
            "When an ad break ends, thanks everyone for sticking around.", "smile", "Ads", _ => new Recipe
            {
                Name = "Thank chat after an ad",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = Core.Ads.AdService.EndedType } },
                Steps = { S("chat.send", ("text", "Thanks for sticking through the ads, we are back!")) },
            });

        yield return new("ads-hype-snooze", Ads, "Snooze ads during a hype train",
            "If an ad is a minute away while a hype train runs, snoozes it when you have a snooze left.", "clock", "Ads", _ => new Recipe
            {
                Name = "Snooze ads during a hype train",
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "hype-train.start" },
                    new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "hype-train.end" },
                    new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = Core.Ads.AdService.CountdownType, At = "1m" },
                },
                Steps =
                {
                    If("%eventType%", "equals", "hype-train.start",
                        [S("global.set", ("name", "hypeTrainRunning"), ("value", "true"), ("remember", "false"))],
                        [
                            If("%eventType%", "equals", "hype-train.end",
                                [S("global.set", ("name", "hypeTrainRunning"), ("value", "false"), ("remember", "false"))],
                                [
                                    If("%global.hypeTrainRunning%", "isTrue",
                                        [new Step { Kind = "twitch.ad-if-snoozes", Args = { ["count"] = "1" },
                                            Then = [S("twitch.ad-snooze"), S("chat.send", ("text", "Hype train! The ad is snoozed for 5 minutes."))] }],
                                        []),
                                ]),
                        ]),
                },
            });

        // ---------------------------------------------------------------- Sounds
        yield return new("sound-follow", Sounds, "Sound when someone follows",
            "Plays your first sound for each new follower. Pick another sound in the recipe.", "music", "Sounds", host => new Recipe
            {
                Name = "Sound when someone follows",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "channel.follow" } },
                Steps = { S("sound.play", ("sound", FirstSound(host))) },
            });

        yield return new("sound-raid", Sounds, "Sound when someone raids",
            "Plays your first sound when a raid comes in, then thanks the raider in chat.", "music", "Sounds", host => new Recipe
            {
                Name = "Sound when someone raids",
                Queue = "alerts",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = EventTypes.Raid, IgnoreBots = false } },
                Steps =
                {
                    S("sound.play", ("sound", FirstSound(host))),
                    S("chat.send", ("text", "Thank you %user% for the raid with %viewers% viewers!")),
                },
            });

        // ---------------------------------------------------------------- Points
        yield return new("earn-for-chatting", Points, "Points for chatting",
            "Viewers get 5 points for chatting, at most once a minute.", "coin", "Points", host => new Recipe
            {
                Name = "Points for chatting", LogSkips = false,
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.ChatMessage } },
                Cooldown = new Cooldown { UserSeconds = 60, ModsBypass = false },
                Steps = { S("points.add", ("currency", Currency(host)), ("amount", "5")) },
            });

        yield return new("coins", Points, "!coins balance", "Viewers type !coins to see how many points they have.", "shop", "Points", host => new Recipe
        {
            Name = "!coins balance",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!coins", Aliases = new() { "!points" } } },
            Cooldown = new Cooldown { UserSeconds = 10 },
            Steps =
            {
                S("points.get", ("currency", Currency(host))),
                Reply($"You have %balance% {CurrencyName(host)}."),
            },
        });

        yield return new("top", Points, "!top leaderboard", "Shows the 5 viewers with the most points.", "trophy", "Points", host => new Recipe
        {
            Name = "!top leaderboard",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!top" } },
            Cooldown = new Cooldown { GlobalSeconds = 30 },
            Steps =
            {
                S("points.top", ("currency", Currency(host)), ("count", "5")),
                S("chat.send", ("text", "Top 5: %top%")),
            },
        });

        yield return new("daily-bonus", Points, "!daily bonus", "Once a day each viewer can claim 10 to 50 free points.", "star", "Points", host => new Recipe
        {
            Name = "!daily bonus",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!daily" } },
            Steps =
            {
                new Step
                {
                    Kind = "random.daily",
                    Args = new(StringComparer.OrdinalIgnoreCase) { ["min"] = "10", ["max"] = "50" },
                    Then = new()
                    {
                        S("points.add", ("currency", Currency(host)), ("amount", "%daily%")),
                        Reply($"You got %daily% {CurrencyName(host)} today. Come back tomorrow!"),
                    },
                    Else = new() { Reply("You already got your bonus today. Next one in %dailyResetsIn%.") },
                },
            },
        });

        // ---------------------------------------------------------------- Timers
        yield return new("brb", Timers, "!brb countdown", "Mods type !brb to start a 5 minute Be right back countdown.", "timer", "Timers", host =>
        {
            EnsureBrbTimer(host);
            return new Recipe
            {
                Name = "!brb countdown",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!brb", Roles = new() { Roles.Moderator } } },
                Steps =
                {
                    S("timer.reset", ("timer", BrbTimer)),
                    S("timer.start", ("timer", BrbTimer)),
                    S("chat.send", ("text", "Be right back! Back in %timerDisplay%.")),
                },
            };
        });

        yield return new("brb-over", Timers, "Say when BRB is over", "Posts in chat when the Be right back countdown reaches zero.", "clock", "Timers", host =>
        {
            EnsureBrbTimer(host);
            return new Recipe
            {
                Name = "Say when BRB is over",
                Triggers = { new Trigger { Kind = TriggerKind.Timer, Timer = BrbTimer } },
                Steps = { S("chat.send", ("text", "And we're back!")) },
            };
        });

        // ---------------------------------------------------------------- Goals
        yield return new("goal-reached", Goals, "Cheer when a goal is reached", "Posts in chat when any of your goals reaches its target.", "flag", "Goals", _ => new Recipe
        {
            Name = "Goal reached",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = GoalService.Source, Type = GoalService.ReachedType, Timer = "*" } },
            Steps = { S("chat.send", ("text", "We did it! %goalName%: %goalDisplay%. Thank you all!")) },
        });

        yield return new("goal-halfway", Goals, "Say when a goal is halfway", "Posts in chat when any of your goals passes 50%.", "flag", "Goals", _ => new Recipe
        {
            Name = "Goal halfway",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = GoalService.Source, Type = GoalService.MilestoneType, Timer = "*", At = "50" } },
            Steps = { S("chat.send", ("text", "%goalName% is past halfway: %goalDisplay%, %goalLeft% to go!")) },
        });

        yield return new("goal-command", Goals, "!goal", "Viewers type !goal to see how far your first goal is.", "chat", "Goals", host => new Recipe
        {
            Name = "!goal",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!goal" } },
            Steps =
            {
                S("goals.get", ("goal", host.Goals.All().FirstOrDefault()?.Id ?? throw new InvalidOperationException("Make a goal first, then add this."))),
                Reply("%goalName%: %goalDisplay%, %goalPercent%%"),
            },
        });

        // ---------------------------------------------------------------- Quotes
        yield return new("quote", Quotes, "!quote", "!quote shows a random quote, !quote 5 shows quote 5, !quote word finds one.", "chat", "Quotes", _ => new Recipe
        {
            Name = "!quote",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!quote" } },
            Cooldown = new Cooldown { GlobalSeconds = 10 },
            Steps =
            {
                S("quote.get", ("which", "%input0%")),
                If("%quoteFound%", "isTrue",
                [
                    If("%quoteGame%", "notEmpty",
                        [S("chat.send", ("text", "Quote #%quoteId%: \"%quote%\" (%quoteGame%, %quoteDate%)"))],
                        [S("chat.send", ("text", "Quote #%quoteId%: \"%quote%\" (%quoteDate%)"))]),
                ],
                [Reply("No quote matches that. Try !quote for a random one.")]),
            },
        });

        yield return new("addquote", Quotes, "!addquote for mods", "Mods type !addquote and the words to save a quote, with today's game.", "chat", "Quotes", _ => new Recipe
        {
            Name = "!addquote for mods",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!addquote", Roles = new() { Roles.Moderator } } },
            Steps =
            {
                If("%rawInput%", "isEmpty",
                    [Reply("Type the quote after the command, like !addquote I never miss.")],
                    [
                        S("quote.add", ("text", "%rawInput%"), ("game", "%game%"), ("by", "%user%")),
                        Reply("Added quote #%quoteId%."),
                    ]),
            },
        });

        // ---------------------------------------------------------------- Rewards
        yield return new("reward-hydrate", Rewards, "Hydrate reward",
            "Makes a Hydrate reward for 100 points. Viewers type !redeem Hydrate and chat tells you to drink water.", "heart", "Rewards", host =>
            {
                var reward = host.Rewards.Find(HydrateReward) ?? host.Rewards.Save(new Reward
                {
                    Name = HydrateReward, Prompt = "Make the streamer drink some water.", PointsCost = 100, Currency = Currency(host), CooldownSeconds = 300,
                });
                return new Recipe
                {
                    Name = "Hydrate reward",
                    Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = RewardService.RedeemedType, Reward = reward.Id } },
                    Steps = { S("chat.send", ("text", "%user% says: time to drink some water!")) },
                };
            });

        // ---------------------------------------------------------------- Commands
        yield return new("hello", Commands, "!hello", "Viewers type !hello or !hi and get a welcome back.", "wave", "Chat commands", _ => new Recipe
        {
            Name = "!hello",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!hello", Aliases = new() { "!hi" } } },
            Cooldown = new Cooldown { UserSeconds = 30 },
            Steps = { Reply("Hi %user%, welcome in!") },
        });

        yield return new("lurk", Commands, "!lurk", "Viewers type !lurk to say they are watching quietly.", "users", "Chat commands", _ => new Recipe
        {
            Name = "!lurk",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!lurk" } },
            Cooldown = new Cooldown { UserSeconds = 300 },
            Steps = { S("chat.send", ("text", "%user% is lurking. Enjoy the stream!")) },
        });

        yield return new("dice", Commands, "!dice", "Viewers type !dice or !roll to roll a number from 1 to 6.", "game", "Chat commands", _ => new Recipe
        {
            Name = "!dice",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!dice", Aliases = new() { "!roll" } } },
            Cooldown = new Cooldown { UserSeconds = 10 },
            Steps =
            {
                S("random.integer", ("min", "1"), ("max", "6"), ("into", "roll")),
                Reply("You rolled a %roll%."),
            },
        });
    }

    static List<Step> ListVoices() =>
    [
        S("tts.viewer-voice", ("action", "get")),
        If("%viewerVoiceCount%", "equals", "0",
            [Reply("There are no voices to pick yet.")],
            [
                If("%viewerHasVoice%", "isTrue",
                    [Reply("You talk as %viewerVoice%. Pick another with !voice and a name: %viewerVoices%. !voice reset goes back.")],
                    [Reply("Pick a voice with !voice and a name: %viewerVoices%")]),
            ]),
    ];

    static string Currency(ShowHost host)
    {
        if (host.Points.GetCurrency(DefaultCurrency) is not null) return DefaultCurrency;
        if (host.Points.Currencies.FirstOrDefault() is { } first) return first.Id;
        host.Points.UpsertCurrency(new Currency { Id = DefaultCurrency, Name = "Cog Coin", PluralName = "Cog Coins", Icon = "mdi:cog" });
        return DefaultCurrency;
    }

    static string CurrencyName(ShowHost host) => host.Points.GetCurrency(Currency(host)) is { } c ? (c.PluralName is { Length: > 0 } p ? p : c.Name) : "points";

    static string FirstSound(ShowHost host) =>
        host.Voices.Sounds.FirstOrDefault(s => s.Enabled)?.Name
        ?? throw new InvalidOperationException("Add a sound on Voice > Sounds first, then add this.");

    static void EnsureBrbTimer(ShowHost host)
    {
        if (host.Timers.Find(BrbTimer) is null)
            host.Timers.Upsert(new TimerDefinition { Id = BrbTimer, Name = "Be right back", Mode = TimerMode.Countdown, DurationSeconds = 300 });
    }

    static Step Reply(string text) => S("chat.send", ("text", text), ("reply", "true"));

    static Step S(string kind, params (string Key, string Value)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    static Step If(string left, string op, List<Step> then, List<Step> otherwise) => If(left, op, "", then, otherwise);

    static Step If(string left, string op, string right, List<Step> then, List<Step> otherwise)
    {
        var s = new Step { Kind = "if", Then = then, Else = otherwise };
        s.Args["left"] = left;
        s.Args["op"] = op;
        if (right.Length > 0) s.Args["right"] = right;
        return s;
    }
}
