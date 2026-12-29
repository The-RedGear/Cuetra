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
        new("viewer.remove", Area, "Remove viewer from the Leaderboard", "Takes a viewer off the Leaderboard for good: their history, totals, watch time and points. It cannot be undone. A test run only says who it would remove. Sets %viewerRemoved% (true or false).", new ArgSpec[]
        {
            new("user", "Viewer", ArgKind.Text, true, "A name, like %input0% for a command like !forget bob. The viewer who started the recipe works too, with %user%."),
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

    /// <summary>The Rank by choice for a title or key, like Bits or bits. Null when it names none.</summary>
    public static (string Title, string Key)? RankOf(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        foreach (var r in Ranks)
            if (r.Title.Equals(t, StringComparison.OrdinalIgnoreCase) || r.Key.Equals(t, StringComparison.OrdinalIgnoreCase))
                return r;
        return null;
    }

    /// <summary>How a ranked value is shown: watch time as 1h 2m, everything else as 1,200.</summary>
    public static string FormatValue(string rankKey, long n) =>
        rankKey == "watch" ? WatchTimeService.Format(n) : n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The top viewers for one Leaderboard stat, highest first, zeros left out. Shared by the step, CPH and the on-stream overlay.</summary>
    public static IReadOnlyList<(BoardRow Row, long Value)> Rank(IEnumerable<BoardRow> rows, string rankKey, string usesName, int count, IReadOnlyList<BoardStat> stats)
    {
        Func<BoardRow, long> value = rankKey == "uses"
            ? r => Uses(r.Stats, usesName)
            : r => stats.FirstOrDefault(s => s.Key == rankKey)?.Value(r) ?? 0;
        return rows.Select(r => (Row: r, Value: value(r))).Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value).ThenBy(x => x.Row.Name, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(count, 1, 25)).ToList();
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
            else if (Kind == "viewer.remove") Remove(step, ctx, h);
            else Top(step, ctx, h);
            return Task.FromResult(StepOutcome.Continue);
        }

        void Remove(Step step, RunContext ctx, ViewerHistory h)
        {
            var who = GroupSteps.Who(step, ctx, info.Title);
            var row = ViewerBoard.Build(h, ctx.Points, watch, groups, h.Now)
                .FirstOrDefault(r => who.UserId is { Length: > 0 } id ? r.Key == new ViewerKey(who.Platform, id)
                    : r.Key.Platform == who.Platform && string.Equals(r.Login, who.Login, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                ctx.Vars["viewerRemoved"] = false;
                ctx.Activity.Info("recipe", $"{info.Title}: {who.Login} is not on the Leaderboard, so nothing was removed.", ctx.RunId, simulated: ctx.Simulated);
                return;
            }
            if (ctx.Simulated)
            {
                ctx.Vars["viewerRemoved"] = true;
                ctx.Activity.Info("recipe", $"{info.Title}: would remove {row.Name} from the Leaderboard. A test run removes nobody.", ctx.RunId, simulated: true);
                return;
            }
            var remove = h.RemoveEverywhere ?? throw new StepException($"{info.Title}: removing viewers is not available here. Run it in Cuetra.");
            remove(new[] { row.Key }, ctx.RunId);
            ctx.Vars["viewerRemoved"] = true;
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
            var rank = RankOf(statText);
            if (rank is not { } picked)
                throw new StepException($"{info.Title}: \"{statText}\" is not a stat. Pick one in Rank by, like Messages, Bits or Watch time.");
            var name = ctx.OptionalArg(step, "name")?.Trim() ?? "";
            if (picked.Key == "uses" && name.Length == 0)
                throw new StepException($"{info.Title}: fill in Command, reward or recipe, like !hydrate, to rank by its uses.");
            var count = step.Arg("count") is null ? 5 : (int)Math.Clamp(ctx.RequireLong(step, "count"), 1, 25);
            var present = bool.TryParse(ctx.OptionalArg(step, "present"), out var p) && p;
            var into = ctx.OptionalArg(step, "into") is { Length: > 0 } i ? i.Trim().Trim('%') : "top";

            var rows = ViewerBoard.Build(h, ctx.Points, watch, groups, h.Now, Period(step, ctx)).Where(r => !present || r.Present);
            var top = Rank(rows, picked.Key, name, count, ViewerBoard.Stats(ctx.Points.Currencies));

            ctx.Vars[into] = top.Count == 0 ? "nobody yet" : string.Join(", ", top.Select((x, n) => $"{n + 1}. {x.Row.Name} ({FormatValue(picked.Key, x.Value)})"));
            ctx.Vars[into + "Count"] = top.Count;
            for (var n = 0; n < top.Count; n++)
            {
                ctx.Vars[$"{into}{n + 1}User"] = top[n].Row.Name;
                ctx.Vars[$"{into}{n + 1}Value"] = FormatValue(picked.Key, top[n].Value);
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
