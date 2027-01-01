using System.Globalization;
using Cuetra.Core.Points;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Points steps, Streamer.bot's Points sub-actions and more: give, take, charge, set, reset, move
/// between viewers, give to everyone here or a whole group, group multipliers, a leaderboard and a
/// currency's details. "Viewer" is the one who started the recipe, or any name Cuetra has seen
/// (in points, watch time or a group). Simulated runs read real balances and change none.
/// </summary>
public static class PointsSteps
{
    const string Area = "Points";
    const string UserHelp = "Leave empty for the viewer who started the recipe, or type a name. %input0% works, for a command like !give bob 50.";
    const string MultiplyHelp = "Multiplies the amount by the viewer's group multiplier (the highest of their groups, set with Group multiplier). Viewers in no group with one get the amount as it is.";

    static ArgSpec Currency() => new("currency", "Currency", ArgKind.Currency, true);
    static ArgSpec User(string name = "user", string label = "Viewer") => new(name, label, ArgKind.Text, Help: UserHelp);
    static ArgSpec Multiply() => new("multiply", "Use multipliers", ArgKind.Bool, Default: "false", Help: MultiplyHelp);

    public static readonly StepInfo[] Definitions =
    {
        new("points.add", Area, "Give points", "Gives a viewer points, or takes them with a minus amount like -10. Sets %balance% (their new total), %pointsAdded% (after any multiplier) and %pointsMultiplier%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
            Multiply(),
            User(),
        }),
        new("points.remove", Area, "Take points", "Takes points away (never below zero). Sets %balance%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
            User(),
        }),
        new("points.spend", Area, "Charge points", "Charges the viewer only if they can afford it, and changes nothing when they cannot. Sets %spent% to true or false and %balance%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Amount", ArgKind.Number, true, Default: "50"),
            new("stop", "Stop the recipe when they cannot afford it", ArgKind.Bool, Default: "false"),
            User(),
        }),
        new("points.get", Area, "Get balance", "Puts a viewer's balance in %balance% (or a name you pick).", new ArgSpec[]
        {
            Currency(),
            new("into", "Save as", ArgKind.Text, Help: "Leave empty for %balance%."),
            User(),
        }),
        new("points.check", Area, "If viewer has points", "Runs the True result when the viewer has at least this many points, the False result when they do not. Changes nothing. Sets %balance%, %hasEnough% and %pointsShort% (how many more they need, 0 when they have enough).", new ArgSpec[]
        {
            Currency(),
            new("amount", "At least", ArgKind.Number, true, Default: "100"),
            new("stop", "Stop the recipe when they do not", ArgKind.Bool, Default: "false", Help: "Like Streamer.bot's Break Action on Failure. The False result still runs first."),
            User(),
        }, StepChildren.ThenElse),
        new("points.set", Area, "Set points", "Sets a viewer's balance to an exact number. Sets %balance% and %previousBalance%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Balance", ArgKind.Number, true, Default: "0"),
            User(),
        }),
        new("points.reset", Area, "Reset points", "Sets a viewer's balance back to 0, or everyone's. Sets %balance% and %pointsResetCount% (how many viewers were reset).", new ArgSpec[]
        {
            Currency(),
            new("who", "Reset", ArgKind.Choice, Default: "this viewer", Choices: new[] { "this viewer", "everyone" }) { Segmented = true },
            User(),
        }),
        new("points.transfer", Area, "Move points to a viewer", "Moves points from one viewer to another, only when the giver has enough. Sets %transferred% (true or false), %fromBalance%, %toBalance%, %fromUser% and %toUser%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
            new("to", "To viewer", ArgKind.Text, true, "A name, like %input0% for !give bob 50."),
            User("from", "From viewer"),
        }),
        new("points.give-all", Area, "Give points to everyone", "Gives points to every viewer here now (from the viewer lists and recent chatters, like watch time), or to everyone Cuetra has seen. Sets %pointsGivenCount%.", new ArgSpec[]
        {
            Currency(),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
            new("whom", "Give to", ArgKind.Choice, Default: "viewers here now", Choices: new[] { "viewers here now", "everyone seen" }),
            new("platform", "Platform", ArgKind.Choice, Default: "all", Choices: new[] { "all", "twitch", "youtube", "kick" }),
            Multiply(),
        }),
        new("points.give-group", Area, "Give points to a group", "Gives points to everyone in one of your viewer groups. Sets %pointsGivenCount% and %pointsSkipped% (members Cuetra has no id for yet).", new ArgSpec[]
        {
            Currency(),
            new("group", "Group", ArgKind.Group, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
            Multiply(),
        }),
        new("points.multiplier", Area, "Get viewer multiplier", "Puts the multiplier Use multipliers would use for this viewer in %pointsMultiplier% (1 when none of their groups has one), and the group it came from in %pointsMultiplierGroup%.", new ArgSpec[]
        {
            Currency(),
            User(),
        }),
        new("points.group-multiplier", Area, "Group multiplier", "Sets, removes or reads a viewer group's points multiplier, like 2 for Subscribers. Steps with Use multipliers on give that group's members the amount times this. Sets %groupMultiplier%.", new ArgSpec[]
        {
            Currency(),
            new("group", "Group", ArgKind.Group, true),
            new("action", "Do", ArgKind.Choice, Default: "set", Choices: new[] { "set", "remove", "get" }) { Segmented = true },
            new("multiplier", "Multiplier", ArgKind.Text, Default: "2", Help: "Like 2 or 1.5. Takes a %variable%."),
        }),
        new("points.currency", Area, "Get currency details", "Puts a currency's details in variables: %currencyId%, %currencyName%, %currencyPlural%, %currencyAllowNegative%, %currencyHolders% (viewers with some), %currencyTotal% (all points out there) and %currencyMultipliers% (like Subscribers x2).", new ArgSpec[]
        {
            Currency(),
        }),
        new("points.top", Area, "Leaderboard", "Puts the top viewers in %top%, like 1. alice (120), 2. bob (90), and each one in %topName1%, %topPoints1% and so on. %topCount% is how many there are.", new ArgSpec[]
        {
            Currency(),
            new("count", "How many", ArgKind.Number, Default: "5"),
            new("offset", "Skip the first", ArgKind.Number, Default: "0", Help: "For a second page: 5 starts at the 6th place."),
            new("into", "Save as", ArgKind.Text, Help: "Leave empty for %top%."),
        }),
    };

    public static IEnumerable<IStepHandler> All(ViewerGroups? groups, WatchTimeService? watch) =>
        Definitions.Select(d => (IStepHandler)new Handler(d, groups, watch));

    sealed class Handler(StepInfo info, ViewerGroups? groups, WatchTimeService? watch) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) => info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name)))
            .Select(a => $"{info.Title}: fill in {a.Label}.");

        public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            var ledger = ctx.Points;
            var currency = ledger.GetCurrency(ctx.RequireArg(step, "currency").Trim())
                ?? throw new StepException($"{info.Title}: there is no currency called {ctx.RequireArg(step, "currency").Trim()}. Check the Points page.");
            var reason = ctx.Simulated ? $"recipe {ctx.Recipe.Name} (simulated)" : $"recipe {ctx.Recipe.Name}";
            var frozen = ctx.StatsFrozen;

            switch (Kind)
            {
                case "points.add":
                {
                    var who = Who(step, ctx, "user");
                    var amount = ctx.RequireLong(step, "amount");
                    var (multiplier, _) = On(step, ctx, "multiply") ? Multiplier(currency, who, ctx) : (1d, "");
                    var delta = Scale(amount, multiplier);
                    ctx.Vars["pointsAdded"] = delta;
                    ctx.Vars["pointsMultiplier"] = multiplier;
                    if (frozen)
                    {
                        ctx.Vars["balance"] = Floor(currency, ledger.Get(who.Key, currency.Id) + delta);
                        Say(ctx, $"[simulated] would have given {who.Login} {delta} {currency.Id}.");
                    }
                    else ctx.Vars["balance"] = ledger.Add(who.Key, currency.Id, delta, reason, who.Login, ctx.RunId);
                    break;
                }

                case "points.remove":
                {
                    var who = Who(step, ctx, "user");
                    var amount = Math.Abs(ctx.RequireLong(step, "amount"));
                    ctx.Vars["balance"] = frozen
                        ? Floor(currency, ledger.Get(who.Key, currency.Id) - amount)
                        : ledger.Add(who.Key, currency.Id, -amount, reason, who.Login, ctx.RunId);
                    break;
                }

                case "points.spend":
                {
                    var who = Who(step, ctx, "user");
                    var amount = ctx.RequireLong(step, "amount");
                    if (amount < 0) throw new StepException($"{info.Title}: the amount is {amount}. Charge a number of 0 or more.");
                    bool ok;
                    long balance;
                    if (frozen)
                    {
                        balance = ledger.Get(who.Key, currency.Id);
                        ok = balance >= amount;
                        if (ok) balance -= amount;
                    }
                    else ok = ledger.TrySpend(who.Key, currency.Id, amount, reason, out balance, who.Login, ctx.RunId);
                    ctx.Vars["spent"] = ok;
                    ctx.Vars["balance"] = balance;
                    if (!ok && On(step, ctx, "stop"))
                    {
                        Say(ctx, $"{who.Login} has {balance} {currency.Id}, not the {amount} needed, so the recipe stopped.");
                        return StepOutcome.Stop;
                    }
                    break;
                }

                case "points.get":
                {
                    var who = Who(step, ctx, "user");
                    ctx.Vars[ctx.OptionalArg(step, "into") is { Length: > 0 } into ? into.Trim() : "balance"] = ledger.Get(who.Key, currency.Id);
                    break;
                }

                case "points.check":
                {
                    var who = Who(step, ctx, "user");
                    var need = ctx.RequireLong(step, "amount");
                    var have = ledger.Get(who.Key, currency.Id);
                    var enough = have >= need;
                    ctx.Vars["balance"] = have;
                    ctx.Vars["hasEnough"] = enough;
                    ctx.Vars["pointsShort"] = Math.Max(0, need - have);
                    ctx.Activity.Info("recipe", $"{who.Login} has {have} {currency.Id}: {(enough ? "at least" : "less than")} {need}", ctx.RunId, simulated: ctx.Simulated);
                    var branch = enough ? step.Then : step.Else;
                    if (branch is not null)
                    {
                        var outcome = await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
                        if (outcome != StepOutcome.Continue) return outcome;
                    }
                    if (!enough && On(step, ctx, "stop")) return StepOutcome.Stop;
                    break;
                }

                case "points.set":
                {
                    var who = Who(step, ctx, "user");
                    var value = ctx.RequireLong(step, "amount");
                    ctx.Vars["previousBalance"] = ledger.Get(who.Key, currency.Id);
                    if (frozen)
                    {
                        ctx.Vars["balance"] = Floor(currency, value);
                        Say(ctx, $"[simulated] would have set {who.Login} to {value} {currency.Id}.");
                    }
                    else ctx.Vars["balance"] = ledger.Set(who.Key, currency.Id, value, reason, who.Login, ctx.RunId);
                    break;
                }

                case "points.reset":
                {
                    var everyone = (ctx.OptionalArg(step, "who")?.Trim() ?? "this viewer") switch
                    {
                        var w when w.Length == 0 || w.Equals("this viewer", StringComparison.OrdinalIgnoreCase) => false,
                        var w when w.Equals("everyone", StringComparison.OrdinalIgnoreCase) => true,
                        var w => throw new StepException($"{info.Title}: Reset is \"{w}\". Use this viewer or everyone."),
                    };
                    if (everyone)
                    {
                        var count = frozen ? ledger.Holders(currency.Id).Count : ledger.ResetAll(currency.Id, reason, ctx.RunId);
                        if (frozen) Say(ctx, $"[simulated] would have reset {count} viewer(s) of {currency.Id} to 0.");
                        ctx.Vars["pointsResetCount"] = count;
                        ctx.Vars["balance"] = 0L;
                    }
                    else
                    {
                        var who = Who(step, ctx, "user");
                        var had = ledger.Get(who.Key, currency.Id);
                        if (frozen) Say(ctx, $"[simulated] would have reset {who.Login} to 0 {currency.Id}.");
                        else if (had != 0) ledger.Set(who.Key, currency.Id, 0, reason, who.Login, ctx.RunId);
                        ctx.Vars["pointsResetCount"] = had != 0 ? 1 : 0;
                        ctx.Vars["balance"] = 0L;
                    }
                    break;
                }

                case "points.transfer":
                {
                    var from = Who(step, ctx, "from");
                    var to = Who(step, ctx, "to");
                    var amount = ctx.RequireLong(step, "amount");
                    if (amount <= 0) throw new StepException($"{info.Title}: the amount is {amount}. Move a number above 0.");
                    if (from.Key == to.Key) throw new StepException($"{info.Title}: {from.Login} cannot give points to themselves.");
                    bool ok;
                    long fromBalance, toBalance;
                    if (frozen)
                    {
                        fromBalance = ledger.Get(from.Key, currency.Id);
                        toBalance = ledger.Get(to.Key, currency.Id);
                        ok = fromBalance >= amount;
                        if (ok) { fromBalance -= amount; toBalance += amount; }
                        Say(ctx, ok ? $"[simulated] would have moved {amount} {currency.Id} from {from.Login} to {to.Login}." : $"{from.Login} cannot give {amount} {currency.Id}: they have {fromBalance}.");
                    }
                    else
                    {
                        ok = ledger.TryTransfer(from.Key, to.Key, currency.Id, amount, reason, out fromBalance, out toBalance, from.Login, to.Login, ctx.RunId);
                        if (!ok) Say(ctx, $"{from.Login} cannot give {amount} {currency.Id}: they have {fromBalance}.");
                    }
                    ctx.Vars["transferred"] = ok;
                    ctx.Vars["fromBalance"] = fromBalance;
                    ctx.Vars["toBalance"] = toBalance;
                    ctx.Vars["fromUser"] = from.Login;
                    ctx.Vars["toUser"] = to.Login;
                    ctx.Vars["balance"] = fromBalance;
                    break;
                }

                case "points.give-all":
                {
                    var amount = ctx.RequireLong(step, "amount");
                    var platform = ctx.OptionalArg(step, "platform")?.Trim() is { Length: > 0 } p && !p.Equals("all", StringComparison.OrdinalIgnoreCase) ? p.ToLowerInvariant() : null;
                    var here = !(ctx.OptionalArg(step, "whom")?.Trim() ?? "").Equals("everyone seen", StringComparison.OrdinalIgnoreCase);
                    var multiply = On(step, ctx, "multiply");
                    var people = new Dictionary<ViewerKey, string?>();
                    if (here)
                    {
                        var w = watch ?? throw new StepException($"{info.Title}: Cuetra cannot tell who is here in this host. Pick everyone seen.");
                        foreach (var (pf, id, login) in w.PresentViewers())
                        {
                            var key = id.Length > 0 ? new ViewerKey(pf, id) : ledger.FindByLogin(pf, login);
                            if (key is not null) people.TryAdd(key, login);
                        }
                    }
                    else
                    {
                        foreach (var (key, login) in ledger.KnownViewers()) people.TryAdd(key, login);
                        if (watch is not null)
                            foreach (var v in watch.All().Where(v => v.UserId.Length > 0)) people.TryAdd(new ViewerKey(v.Platform, v.UserId), v.Login);
                    }
                    var changes = people.Where(kv => platform is null || string.Equals(kv.Key.Platform, platform, StringComparison.OrdinalIgnoreCase))
                        .Select(kv => (kv.Key, kv.Value, multiply ? Scale(amount, Multiplier(currency, new Viewer(kv.Key, kv.Value ?? kv.Key.UserId, false), ctx).Value) : amount))
                        .ToList();
                    ctx.Vars["pointsGivenCount"] = changes.Count(c => c.Item3 != 0);
                    if (frozen) Say(ctx, $"[simulated] would have given {amount} {currency.Id} to {changes.Count} viewer(s).");
                    else if (changes.Count == 0) Say(ctx, here ? "Nobody is here right now, so no points were given." : "Cuetra has not seen any viewers yet, so no points were given.");
                    else ledger.AddMany(changes, currency.Id, reason, ctx.RunId);
                    break;
                }

                case "points.give-group":
                {
                    var g = GroupSteps.Need(groups, info.Title);
                    var name = GroupSteps.Group(g, step, ctx, info.Title);
                    var amount = ctx.RequireLong(step, "amount");
                    var multiply = On(step, ctx, "multiply");
                    var changes = new List<(ViewerKey, string?, long)>();
                    var skipped = new List<string>();
                    foreach (var m in g.MembersOf(name))
                    {
                        var key = m.UserId.Length > 0 ? new ViewerKey(m.Platform, m.UserId) : Find(ledger, m.Platform, m.Login);
                        if (key is null) { skipped.Add(m.Login); continue; }
                        var delta = multiply ? Scale(amount, Multiplier(currency, new Viewer(key, m.Login, false), ctx).Value) : amount;
                        changes.Add((key, m.Login, delta));
                    }
                    ctx.Vars["pointsGivenCount"] = changes.Count;
                    ctx.Vars["pointsSkipped"] = string.Join(", ", skipped);
                    if (skipped.Count > 0) ctx.Activity.Warn("points", $"{info.Title}: skipped {string.Join(", ", skipped)} in {name}: Cuetra has no id for them yet. They get points once they have chatted.", ctx.RunId, simulated: ctx.Simulated);
                    if (frozen) Say(ctx, $"[simulated] would have given {amount} {currency.Id} to {changes.Count} viewer(s) in {name}.");
                    else if (changes.Count > 0) ledger.AddMany(changes, currency.Id, reason, ctx.RunId);
                    break;
                }

                case "points.multiplier":
                {
                    var who = Who(step, ctx, "user");
                    var (value, from) = Multiplier(currency, who, ctx);
                    ctx.Vars["pointsMultiplier"] = value;
                    ctx.Vars["pointsMultiplierGroup"] = from;
                    break;
                }

                case "points.group-multiplier":
                {
                    var g = GroupSteps.Need(groups, info.Title);
                    var name = GroupSteps.Group(g, step, ctx, info.Title, allowAutomatic: true);
                    var action = ctx.OptionalArg(step, "action")?.Trim().ToLowerInvariant() is { Length: > 0 } a ? a : "set";
                    switch (action)
                    {
                        case "set":
                        {
                            var raw = ctx.OptionalArg(step, "multiplier")?.Trim() ?? "";
                            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) || m < 0 || double.IsNaN(m) || double.IsInfinity(m))
                                throw new StepException($"{info.Title}: Multiplier is \"{raw}\". Use a number of 0 or more, like 2 or 1.5.");
                            if (frozen) Say(ctx, $"[simulated] would have set {name}'s {currency.Id} multiplier to {m.ToString(CultureInfo.InvariantCulture)}.");
                            else ledger.SetGroupMultiplier(currency.Id, name, m);
                            ctx.Vars["groupMultiplier"] = m;
                            break;
                        }
                        case "remove":
                            if (frozen) Say(ctx, $"[simulated] would have removed {name}'s {currency.Id} multiplier.");
                            else ledger.SetGroupMultiplier(currency.Id, name, null);
                            ctx.Vars["groupMultiplier"] = 1d;
                            break;
                        case "get":
                            ctx.Vars["groupMultiplier"] = currency.MultiplierFor(name) ?? 1d;
                            break;
                        default:
                            throw new StepException($"{info.Title}: Do is \"{action}\". Use set, remove or get.");
                    }
                    break;
                }

                case "points.currency":
                {
                    var holders = ledger.Holders(currency.Id);
                    ctx.Vars["currencyId"] = currency.Id;
                    ctx.Vars["currencyName"] = currency.Name;
                    ctx.Vars["currencyPlural"] = currency.PluralName;
                    ctx.Vars["currencyAllowNegative"] = currency.AllowNegative;
                    ctx.Vars["currencyHolders"] = holders.Count;
                    ctx.Vars["currencyTotal"] = holders.Sum(h => h.Balance);
                    ctx.Vars["currencyMultipliers"] = string.Join(", ", currency.GroupMultipliers.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(kv => $"{kv.Key} x{kv.Value.ToString(CultureInfo.InvariantCulture)}"));
                    break;
                }

                case "points.top":
                {
                    var count = step.Arg("count") is { Length: > 0 } ? (int)Math.Clamp(ctx.RequireLong(step, "count"), 1, 25) : 5;
                    var offset = step.Arg("offset") is { Length: > 0 } ? (int)Math.Clamp(ctx.RequireLong(step, "offset"), 0, 100_000) : 0;
                    var rows = ledger.Leaderboard(currency.Id, offset + count).Skip(offset).ToList();
                    ctx.Vars[ctx.OptionalArg(step, "into") is { Length: > 0 } into ? into.Trim() : "top"] = rows.Count == 0
                        ? "nobody yet"
                        : string.Join(", ", rows.Select(r => $"{r.Rank}. {r.Login ?? r.Viewer.UserId} ({r.Balance})"));
                    ctx.Vars["topCount"] = rows.Count;
                    for (var i = 0; i < rows.Count; i++)
                    {
                        ctx.Vars[$"topName{i + 1}"] = rows[i].Login ?? rows[i].Viewer.UserId;
                        ctx.Vars[$"topPoints{i + 1}"] = rows[i].Balance;
                        ctx.Vars[$"topRank{i + 1}"] = rows[i].Rank;
                    }
                    break;
                }
            }
            return StepOutcome.Continue;
        }

        sealed record Viewer(ViewerKey Key, string Login, bool IsRunViewer);

        /// <summary>The viewer a setting names, or the run's own viewer when it is empty.</summary>
        Viewer Who(Step step, RunContext ctx, string arg)
        {
            var typed = ctx.OptionalArg(step, arg)?.Trim().TrimStart('@').Trim();
            var run = ctx.Viewer;
            if (string.IsNullOrEmpty(typed))
            {
                if (run is not { } r)
                    throw new StepException($"{info.Title} needs a viewer. Trigger it from chat or an event with a viewer, or type a name.");
                return new Viewer(r.Key, r.Login ?? r.Key.UserId, true);
            }
            if (typed.Contains(' ')) throw new StepException($"{info.Title}: \"{typed}\" is not one viewer name. Names have no spaces.");
            if (run is { } me && string.Equals(me.Login, typed, StringComparison.OrdinalIgnoreCase))
                return new Viewer(me.Key, me.Login!, true);
            var platform = ctx.Vars.GetValueOrDefault("platform")?.ToString() is { Length: > 0 } p ? p : "twitch";
            var key = Find(ctx.Points, platform, typed)
                ?? throw new StepException($"{info.Title}: Cuetra does not know a viewer called {typed} on {platform} yet. They need to chat once first.");
            return new Viewer(key, typed.ToLowerInvariant(), false);
        }

        /// <summary>A viewer's key by name: from points, then watch time, then your groups.</summary>
        ViewerKey? Find(PointsLedger ledger, string platform, string login)
        {
            if (ledger.FindByLogin(platform, login) is { } known) return known;
            if (watch?.Find(platform, null, login) is { UserId.Length: > 0 } seen) return new ViewerKey(seen.Platform, seen.UserId);
            if (groups is not null)
                foreach (var g in groups.Custom)
                    if (g.Members.FirstOrDefault(m => m.UserId.Length > 0 && string.Equals(m.Platform, platform, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(m.Login, login, StringComparison.OrdinalIgnoreCase)) is { } member)
                        return new ViewerKey(member.Platform, member.UserId);
            return null;
        }

        /// <summary>
        /// The highest multiplier among the viewer's groups that have one, and that group's name.
        /// A chat badge counts only for the viewer who started the recipe, because those are the only
        /// badges Cuetra has. Anyone else counts by the platform's lists and who was added by hand.
        /// </summary>
        (double Value, string Group) Multiplier(Currency currency, Viewer who, RunContext ctx)
        {
            if (groups is null || currency.GroupMultipliers.Count == 0) return (1d, "");
            var best = (Value: double.MinValue, Group: "");
            foreach (var (group, value) in currency.GroupMultipliers)
            {
                var g = groups.Find(group);
                if (g is null) continue;
                var actor = who.IsRunViewer && ctx.Event?.Actor is { } a ? a : new Cuetra.Core.Events.Actor(who.Key.Platform, who.Key.UserId, who.Login, who.Login, Array.Empty<string>());
                var member = groups.IsIn(actor, g.Name);
                if (member && value > best.Value) best = (value, g.Name);
            }
            return best.Value == double.MinValue ? (1d, "") : best;
        }

        static long Scale(long amount, double multiplier) => multiplier == 1d ? amount : (long)Math.Round(amount * multiplier, MidpointRounding.AwayFromZero);

        static long Floor(Currency c, long value) => value < 0 && !c.AllowNegative ? 0 : value;

        static bool On(Step step, RunContext ctx, string name) =>
            ctx.OptionalArg(step, name)?.Trim() is { Length: > 0 } v && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase));

        static void Say(RunContext ctx, string text) => ctx.Activity.Info("points", text, ctx.RunId, simulated: ctx.Simulated);
    }
}
