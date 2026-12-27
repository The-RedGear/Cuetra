using System.Globalization;
using Cuetra.Core.Points;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Viewer stats in recipes: read everything the Leaderboard knows about one viewer (a !stats command),
/// or rank viewers by any stat (a !top command). Both only read, so simulated runs behave the same.
/// </summary>
public static class ViewerStatsSteps
{
    const string Area = "Viewers";
    const string UserHelp = "Leave empty for the viewer who started the recipe, or type a name. %input0% works, for a command like !stats bob.";

    /// <summary>What Top viewers can rank by, as shown in its drop-down, and the Leaderboard stat behind each.</summary>
    public static readonly (string Title, string Key)[] Ranks =
    {
        ("Messages", "messages"), ("Words", "words"), ("Commands", "commands"), ("Rewards", "rewards"), ("Recipes ran", "recipes"),
        ("Bits", "bits"), ("Subs", "subs"), ("Sub months", "subMonths"), ("Gifted subs", "gifts"), ("Raids", "raids"),
        ("Raid viewers", "raidViewers"), ("Channel Points spent", "channelPoints"), ("Points earned", "earned"), ("Points spent", "spent"),
        ("Days active", "daysActive"), ("Watch time", "watch"), ("Uses of one command, reward or recipe", "uses"),
    };

    static readonly string StatsOutputs = "Sets %statsFound% (false when Cuetra has no history for them yet), %statsUser%, %statsMessages%, %statsWords%, %statsCommands%, %statsRewards%, "
        + "%statsRecipes%, %statsBits%, %statsCheers%, %statsSubs%, %statsSubMonths%, %statsGiftedSubs%, %statsRaids%, %statsRaidViewers%, %statsChannelPoints%, "
        + "%statsPointsEarned%, %statsPointsSpent%, %statsDaysActive%, %statsFirstSeen%, %statsFirstSeenAgo%, %statsLastSeen%, %statsLastSeenAgo%, %statsFollowed%, "
        + "%statsTopCommand%, %statsTopReward%, %statsTopRecipe% and %statsCount%.";

    public static readonly StepInfo[] Definitions =
    {
        new("viewer.stats", Area, "Get viewer stats", "Reads what the Leaderboard knows about a viewer, for a !stats command. " + StatsOutputs, new ArgSpec[]
        {
            new("user", "Viewer", ArgKind.Text, Help: UserHelp),
            new("name", "Count uses of", ArgKind.Text, Help: "Optional: a command, reward or recipe, like !hydrate. %statsCount% is how many times this viewer used it."),
            new("period", "Counting", ArgKind.Choice, Default: "All time", Choices: BoardPeriod.Choices.Select(c => c.Title).ToArray(), Help: "This stream, today, this week (from Monday), this month or this year count only what happened then. Watch time counts this stream or all time."),
        }),
        new("viewer.top", Area, "Top viewers by a stat", "Ranks viewers by any stat the Leaderboard has. Sets %top% (like 1. alice (120), 2. bob (90)), %topCount%, and %top1User%, %top1Value%, %top2User%... for each place.", new ArgSpec[]
        {
            new("stat", "Rank by", ArgKind.Choice, true, Default: "Messages", Choices: Ranks.Select(r => r.Title).ToArray()),
            new("name", "Command, reward or recipe", ArgKind.Text, Help: "For Uses of one command, reward or recipe: its name, like !hydrate or Hydrate."),
            new("count", "How many", ArgKind.Number, Default: "5") { Min = 1, Max = 25 },
            new("present", "Only who is in chat now", ArgKind.Bool, Default: "false"),
            new("period", "Counting", ArgKind.Choice, Default: "All time", Choices: BoardPeriod.Choices.Select(c => c.Title).ToArray(), Help: "This stream, today, this week (from Monday), this month or this year count only what happened then. Watch time counts this stream or all time."),
            new("into", "Save as", ArgKind.Text, Default: "top", Help: "The variable for the list. The places use the same name, like %top1User%."),
        }),
    };

    public static IEnumerable<IStepHandler> All(ViewerHistory? history, WatchTimeService? watch, ViewerGroups? groups) =>
        Definitions.Select(d => (IStepHandler)new Handler(d, history, watch, groups));

    /// <summary>How many times a viewer used one command, reward or recipe, by its name.</summary>
    public static long Uses(ViewerStats s, string name)
    {
        var n = name.Trim();
        if (n.Length == 0) return 0;
        return Math.Max(s.CommandCounts.GetValueOrDefault(n), Math.Max(s.RewardCounts.GetValueOrDefault(n), s.RecipeCounts.GetValueOrDefault(n)));
    }

    sealed class Handler(StepInfo info, ViewerHistory? history, WatchTimeService? watch, ViewerGroups? groups) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) => info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name)))
            .Select(a => $"{info.Title}: fill in {a.Label}.");

        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var h = history ?? throw new StepException($"{info.Title}: viewer stats are not available here. Run it in Cuetra.");
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            if (Kind == "viewer.stats") Stats(step, ctx, h);
            else Top(step, ctx, h);
            return Task.FromResult(StepOutcome.Continue);
        }

        void Stats(Step step, RunContext ctx, ViewerHistory h)
        {
            var who = GroupSteps.Who(step, ctx, info.Title);
            var key = who.UserId is { Length: > 0 } id ? new ViewerKey(who.Platform, id) : null;
            var now = h.Now;
            var row = ViewerBoard.Build(h, ctx.Points, watch, groups, now, Period(step, ctx))
                .FirstOrDefault(r => key is not null ? r.Key == key : r.Key.Platform == who.Platform && string.Equals(r.Login, who.Login, StringComparison.OrdinalIgnoreCase));
            var s = row?.Stats ?? new ViewerStats();
            var v = ctx.Vars;
            v["statsFound"] = row is not null && s.FirstSeen is not null;
            v["statsUser"] = row?.Name ?? who.Login;
            v["statsMessages"] = s.Messages; v["statsWords"] = s.Words; v["statsCommands"] = s.Commands; v["statsRewards"] = s.Rewards;
            v["statsRecipes"] = s.RecipeRuns; v["statsBits"] = s.Bits; v["statsCheers"] = s.Cheers; v["statsSubs"] = s.Subs; v["statsSubMonths"] = s.SubMonths;
            v["statsGiftedSubs"] = s.GiftedSubs; v["statsRaids"] = s.Raids; v["statsRaidViewers"] = s.RaidViewers; v["statsChannelPoints"] = s.ChannelPointsSpent;
            v["statsPointsEarned"] = s.PointsEarned.Values.Sum(); v["statsPointsSpent"] = s.PointsSpent.Values.Sum(); v["statsDaysActive"] = s.DaysActive;
            v["statsFirstSeen"] = Day(s.FirstSeen); v["statsFirstSeenAgo"] = Ago(s.FirstSeen, now);
            v["statsLastSeen"] = Day(row?.LastSeen); v["statsLastSeenAgo"] = row?.Present == true ? "now" : Ago(row?.LastSeen, now);
            v["statsFollowed"] = Day(s.FollowedAt);
            v["statsTopCommand"] = Best(s.CommandCounts); v["statsTopReward"] = Best(s.RewardCounts); v["statsTopRecipe"] = Best(s.RecipeCounts);
            v["statsCount"] = ctx.OptionalArg(step, "name") is { Length: > 0 } name ? Uses(s, name) : 0;
            ctx.Activity.Info("recipe", row is null ? $"{info.Title}: Cuetra has no history for {who.Login} yet, so every stat is 0." : $"{info.Title}: read {row.Name}'s stats.", ctx.RunId, simulated: ctx.Simulated);
        }

        void Top(Step step, RunContext ctx, ViewerHistory h)
        {
            var statText = ctx.RequireArg(step, "stat").Trim();
            var rank = Ranks.FirstOrDefault(r => r.Title.Equals(statText, StringComparison.OrdinalIgnoreCase) || r.Key.Equals(statText, StringComparison.OrdinalIgnoreCase));
            if (rank.Key is null)
                throw new StepException($"{info.Title}: \"{statText}\" is not a stat. Pick one in Rank by, like Messages, Bits or Watch time.");
            var name = ctx.OptionalArg(step, "name")?.Trim() ?? "";
            if (rank.Key == "uses" && name.Length == 0)
                throw new StepException($"{info.Title}: fill in Command, reward or recipe, like !hydrate, to rank by its uses.");
            var count = step.Arg("count") is null ? 5 : (int)Math.Clamp(ctx.RequireLong(step, "count"), 1, 25);
            var present = bool.TryParse(ctx.OptionalArg(step, "present"), out var p) && p;
            var into = ctx.OptionalArg(step, "into") is { Length: > 0 } i ? i.Trim().Trim('%') : "top";

            var rows = ViewerBoard.Build(h, ctx.Points, watch, groups, h.Now, Period(step, ctx)).Where(r => !present || r.Present);
            var stats = ViewerBoard.Stats(ctx.Points.Currencies);
            Func<BoardRow, long> value = rank.Key == "uses"
                ? r => Uses(r.Stats, name)
                : r => stats.First(s => s.Key == rank.Key).Value(r) ?? 0;
            var top = rows.Select(r => (Row: r, Value: value(r))).Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value).ThenBy(x => x.Row.Name, StringComparer.OrdinalIgnoreCase).Take(count).ToList();

            string Show(long n) => rank.Key == "watch" ? WatchTimeService.Format(n) : n.ToString("N0", CultureInfo.InvariantCulture);
            ctx.Vars[into] = top.Count == 0 ? "nobody yet" : string.Join(", ", top.Select((x, n) => $"{n + 1}. {x.Row.Name} ({Show(x.Value)})"));
            ctx.Vars[into + "Count"] = top.Count;
            for (var n = 0; n < top.Count; n++)
            {
                ctx.Vars[$"{into}{n + 1}User"] = top[n].Row.Name;
                ctx.Vars[$"{into}{n + 1}Value"] = Show(top[n].Value);
            }
        }

        BoardPeriod Period(Step step, RunContext ctx)
        {
            var text = ctx.OptionalArg(step, "period");
            return BoardPeriod.Parse(text) ?? throw new StepException($"{info.Title}: \"{text}\" is not a time to count. Pick All time, This stream, Today, This week, This month or This year.");
        }

        static string Best(Dictionary<string, long> counts) =>
            counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key).FirstOrDefault() ?? "";

        static string Day(DateTimeOffset? at) => at is { } a ? a.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";

        static string Ago(DateTimeOffset? at, DateTimeOffset now)
        {
            if (at is not { } a) return "never";
            var d = now - a;
            return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} minutes ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} hours ago"
                : d.TotalDays < 2 ? "yesterday" : $"{(int)d.TotalDays} days ago";
        }
    }
}
