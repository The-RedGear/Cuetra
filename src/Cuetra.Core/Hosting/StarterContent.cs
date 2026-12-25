using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Hosting;

/// <summary>
/// First-run content: Cog Coins plus a few recipes that prove the whole loop works
/// (chat in, recipe, points, chat out). Written as plain JSON files so people can learn the
/// format by opening them. Only installed when the Recipes folder has no recipes yet.
/// </summary>
public static class StarterContent
{
    public static bool InstallIfEmpty(UserDataPaths paths, PointsLedger points, TimerService? timers = null)
    {
        if (timers is not null && timers.All().Count == 0)
        {
            timers.Upsert(new TimerDefinition { Id = "brb", Name = "Be right back", Mode = TimerMode.Countdown, DurationSeconds = 300 });
            timers.Upsert(new TimerDefinition { Id = "uptime", Name = "Stream uptime", Mode = TimerMode.Stopwatch });
        }

        if (points.GetCurrency("cogCoins") is null)
            points.UpsertCurrency(new Currency { Id = "cogCoins", Name = "Cog Coin", PluralName = "Cog Coins", Icon = "mdi:cog" });

        if (GroupFiles.RecipeFiles(paths.Recipes).Any())
            return false;

        AtomicFile.WriteJson(Path.Combine(paths.Recipes, RecipeStore.QueuesFile), new List<QueueDefinition>
        {
            new() { Name = "default", Blocking = false },
            new() { Name = "alerts", Blocking = true },
        });

        foreach (var g in Recipes().GroupBy(r => r.Group))
            GroupFiles.WriteGroup(Path.Combine(paths.Recipes, GroupFiles.FileNameFor(g.Key)), g.Key, g);
        return true;
    }

    /// <summary>Adds any starter recipe whose id is missing. Never overwrites. Returns how many were added.</summary>
    public static int InstallMissing(UserDataPaths paths)
    {
        var added = 0;
        var have = GroupFiles.ReadIds(paths.Recipes);
        foreach (var r in Recipes())
        {
            if (have.Contains(r.Id)) continue;
            GroupFiles.Upsert(GroupFiles.PathForGroup(paths.Recipes, r.Group), r.Group, r);
            added++;
        }
        var queues = Path.Combine(paths.Recipes, RecipeStore.QueuesFile);
        if (!File.Exists(queues))
            AtomicFile.WriteJson(queues, new List<QueueDefinition> { new() { Name = "default" }, new() { Name = "alerts", Blocking = true } });
        return added;
    }

    static IEnumerable<Recipe> Recipes()
    {
        yield return new Recipe
        {
            Id = "hello",
            Name = "Say hello",
            Icon = "wave",
            Group = "Chat commands",
            Color = "#FF7A59",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!hello", Aliases = new() { "!hi" } } },
            Cooldown = new Cooldown { UserSeconds = 30 },
            Steps = { Step("chat.send", ("text", "Hi %user%, welcome in!"), ("reply", "true")) },
        };

        yield return new Recipe
        {
            Id = "earn-for-chatting",
            Name = "Earn Cog Coins for chatting",
            Icon = "coin",
            Group = "Points",
            LogSkips = false,
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = "chat.message" } },
            Cooldown = new Cooldown { UserSeconds = 60, ModsBypass = false },
            Steps = { Step("points.add", ("currency", "cogCoins"), ("amount", "5")) },
        };

        yield return new Recipe
        {
            Id = "coins",
            Name = "Check Cog Coins",
            Icon = "shop",
            Group = "Points",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!coins" } },
            Cooldown = new Cooldown { UserSeconds = 10 },
            Steps =
            {
                Step("points.get", ("currency", "cogCoins")),
                Step("chat.send", ("text", "%user%, you have %balance% Cog Coins."), ("reply", "true")),
            },
        };

        yield return new Recipe
        {
            Id = "top",
            Name = "Cog Coins leaderboard",
            Icon = "trophy",
            Group = "Points",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!top" } },
            Cooldown = new Cooldown { GlobalSeconds = 30 },
            Steps =
            {
                Step("points.top", ("currency", "cogCoins"), ("count", "5")),
                Step("chat.send", ("text", "Top Cog Coins: %top%")),
            },
        };

        yield return new Recipe
        {
            Id = "hydrate",
            Name = "Buy a hydrate reminder",
            Icon = "heart",
            Group = "Points",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!hydrate" } },
            Cooldown = new Cooldown { GlobalSeconds = 120 },
            Steps =
            {
                Step("points.spend", ("currency", "cogCoins"), ("amount", "50")),
                new Step
                {
                    Kind = "if",
                    Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "%spent%", ["op"] = "isTrue" },
                    Then = new() { Step("chat.send", ("text", "%user% spent 50 Cog Coins: drink some water! (%balance% left)")) },
                    Else = new() { Step("chat.send", ("text", "%user%, that costs 50 Cog Coins and you have %balance%."), ("reply", "true")) },
                },
            },
        };

        yield return new Recipe
        {
            Id = "brb",
            Name = "Start the BRB countdown",
            Icon = "timer",
            Group = "Timers",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!brb", Roles = new() { "moderator" } } },
            Steps =
            {
                Step("timer.reset", ("timer", "brb")),
                Step("timer.start", ("timer", "brb")),
                Step("chat.send", ("text", "Be right back! Back in %timerDisplay%.")),
            },
        };

        yield return new Recipe
        {
            Id = "brb-over",
            Name = "BRB countdown finished",
            Icon = "clock",
            Group = "Timers",
            Triggers = { new Trigger { Kind = TriggerKind.Timer, Timer = "brb" } },
            Steps = { Step("chat.send", ("text", "And we're back!")) },
        };

        yield return new Recipe
        {
            Id = "quote",
            Name = "Show a quote",
            Icon = "chat",
            Group = "Chat commands",
            Color = "#FF7A59",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!quote" } },
            Cooldown = new Cooldown { GlobalSeconds = 10 },
            Steps =
            {
                Step("quote.get", ("which", "%input0%")),
                new Step
                {
                    Kind = "if",
                    Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "%quoteFound%", ["op"] = "isTrue" },
                    Then = new()
                    {
                        new Step
                        {
                            Kind = "if",
                            Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "%quoteGame%", ["op"] = "notEmpty" },
                            Then = new() { Step("chat.send", ("text", "Quote #%quoteId%: \"%quote%\" (%quoteGame%, %quoteDate%)")) },
                            Else = new() { Step("chat.send", ("text", "Quote #%quoteId%: \"%quote%\" (%quoteDate%)")) },
                        },
                    },
                    Else = new() { Step("chat.send", ("text", "No quote matches that. Try !quote for a random one."), ("reply", "true")) },
                },
            },
        };

        yield return new Recipe
        {
            Id = "addquote",
            Name = "Add a quote",
            Icon = "chat",
            Group = "Chat commands",
            Color = "#FF7A59",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!addquote", Roles = new() { "moderator" } } },
            Steps =
            {
                new Step
                {
                    Kind = "if",
                    Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "%rawInput%", ["op"] = "isEmpty" },
                    Then = new() { Step("chat.send", ("text", "Type the quote after the command, like !addquote I never miss."), ("reply", "true")) },
                    Else = new()
                    {
                        Step("quote.add", ("text", "%rawInput%"), ("game", "%game%"), ("by", "%user%")),
                        Step("chat.send", ("text", "Added quote #%quoteId%."), ("reply", "true")),
                    },
                },
            },
        };

        yield return new Recipe
        {
            Id = "raid-thanks",
            Name = "Thank raiders",
            Icon = "users",
            Group = "Alerts",
            Queue = "alerts",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid", IgnoreBots = false } },
            Steps =
            {
                Step("wait", ("ms", "2000")),
                Step("chat.send", ("text", "Thank you %user% for the raid with %viewers% viewers! Go give them a follow.")),
            },
        };
    }

    static Step Step(string kind, params (string Key, string Value)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }
}
