using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Show tools as steps: cooldowns you can branch on, points held until a recipe finishes
/// (given back when it fails), giveaways and request lists. The state lives in ShowTools.
/// </summary>
static class ToolSteps
{
    public static IEnumerable<IStepHandler> All(ShowTools? tools) => new IStepHandler[]
    {
        new CooldownIfStep(tools), new CooldownResetStep(tools),
        new ReserveStep(tools), new RefundStep(tools), new KeepStep(tools),
        new GiveawayOpenStep(tools), new GiveawayEnterStep(tools), new GiveawayPauseStep(tools), new GiveawayDrawStep(tools), new GiveawayEndStep(tools),
        new ListAddStep(tools), new ListNextStep(tools, pass: false), new ListNextStep(tools, pass: true), new ListUndoStep(tools), new ListShowStep(tools), new ListClearStep(tools), new ListSkipStep(tools),
    };

    internal static ShowTools Need(ShowTools? tools, string title) =>
        tools ?? throw new StepException($"{title}: show tools are not available here.");

    internal static async Task<StepOutcome> Branch(bool yes, Step step, RunContext ctx)
    {
        var branch = yes ? step.Then : step.Else;
        return branch is null ? StepOutcome.Continue : await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
    }

    /// <summary>The viewer who started the run. Steps that put someone in a giveaway or a list need one.</summary>
    internal static ToolViewer Viewer(RunContext ctx, string title)
    {
        var v = ctx.Viewer ?? throw new StepException($"{title}: this run has no viewer. Trigger it from chat, a command or a reward.");
        var name = ctx.Vars.GetValueOrDefault("user")?.ToString();
        var login = v.Login ?? name ?? v.Key.UserId;
        return new ToolViewer { Platform = v.Key.Platform, UserId = v.Key.UserId, Login = login.ToLowerInvariant(), Name = string.IsNullOrEmpty(name) ? login : name };
    }

    internal static string Name(RunContext ctx, Step step, string key, string fallback)
    {
        var name = ctx.OptionalArg(step, key)?.Trim();
        return string.IsNullOrEmpty(name) ? fallback : name;
    }

    internal static int Seconds(RunContext ctx, Step step, string key, string title)
    {
        var raw = ctx.OptionalArg(step, key)?.Trim();
        if (string.IsNullOrEmpty(raw)) return 0;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) || s < 0 || s > 604800)
            throw new StepException($"{title}: \"{raw}\" is not a number of seconds. Use 0 to 604800.");
        return s;
    }

    internal static string Duration(TimeSpan t)
    {
        var s = (int)Math.Ceiling(t.TotalSeconds);
        return s >= 3600 ? $"{s / 3600}h {s % 3600 / 60}m" : s >= 60 ? (s % 60 == 0 ? $"{s / 60}m" : $"{s / 60}m {s % 60}s") : $"{s}s";
    }

    internal static void Say(RunContext ctx, string text) =>
        ctx.Activity.Info("tools", (ctx.Simulated ? "[simulated] " : "") + text, ctx.RunId, simulated: ctx.Simulated);

    internal static string Reason(RunContext ctx) => ctx.Simulated ? $"recipe {ctx.Recipe.Name} (simulated)" : $"recipe {ctx.Recipe.Name}";
}

// ---------------------------------------------------------------------- cooldowns

/// <summary>cooldown.if: Ready runs (and starts the cooldown) when it has run out; On cooldown runs otherwise.</summary>
sealed class CooldownIfStep(ShowTools? tools) : IStepHandler
{
    public string Kind => "cooldown.if";
    public string Summary => "Run steps only when a cooldown has run out";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "If cooldown is ready";
        var t = ToolSteps.Need(tools, title);
        var name = ToolSteps.Name(ctx, step, "name", ctx.Recipe.Id);
        var everyone = ToolSteps.Seconds(ctx, step, "everyone", title);
        var each = ToolSteps.Seconds(ctx, step, "each", title);
        var modsSkip = !string.Equals(ctx.OptionalArg(step, "modsSkip"), "false", StringComparison.OrdinalIgnoreCase);
        var actor = ctx.Event?.Actor;
        var isMod = actor is not null && (actor.HasRole(Roles.Moderator) || actor.HasRole(Roles.Broadcaster));

        // Simulated runs keep their own cooldowns, so testing never blocks the real thing.
        var prefix = (ctx.Simulated ? "sim|" : "") + "cd|" + name + "|";
        var viewer = ctx.Viewer is { } v ? v.Key.ToString() : null;
        var now = ctx.Now;
        TimeSpan left;
        if (modsSkip && isMod) left = TimeSpan.Zero;
        else
        {
            left = t.Left(prefix + "*", now);
            if (viewer is not null && each > 0) left = left > t.Left(prefix + viewer, now) ? left : t.Left(prefix + viewer, now);
            if (left == TimeSpan.Zero)
            {
                t.TryUse(prefix + "*", TimeSpan.FromSeconds(everyone), now);
                if (viewer is not null) t.TryUse(prefix + viewer, TimeSpan.FromSeconds(each), now);
            }
        }
        var ready = left == TimeSpan.Zero;
        ctx.Vars["cooldownReady"] = ready;
        ctx.Vars["cooldownLeft"] = (int)Math.Ceiling(left.TotalSeconds);
        ctx.Vars["cooldownLeftText"] = ready ? "" : ToolSteps.Duration(left);
        if (!ready) ToolSteps.Say(ctx, $"{name} is on cooldown for {ToolSteps.Duration(left)} more.");
        return ToolSteps.Branch(ready, step, ctx);
    }
}

sealed class CooldownResetStep(ShowTools? tools) : IStepHandler
{
    public string Kind => "cooldown.reset";
    public string Summary => "Clear a cooldown early";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var t = ToolSteps.Need(tools, "Reset cooldown");
        var name = ToolSteps.Name(ctx, step, "name", ctx.Recipe.Id);
        var count = t.ResetCooldowns((ctx.Simulated ? "sim|" : "") + "cd|" + name + "|");
        ctx.Vars["cooldownsReset"] = count;
        ToolSteps.Say(ctx, $"Reset the {name} cooldown ({count} {(count == 1 ? "entry" : "entries")}).");
        return Task.FromResult(StepOutcome.Continue);
    }
}

// ---------------------------------------------------------------------- reserve, refund, keep

/// <summary>points.reserve: takes the points now. Kept when the run finishes, given back when it fails or by Refund points.</summary>
sealed class ReserveStep(ShowTools? tools) : PointsStepBase
{
    public override string Kind => "points.reserve";
    public override string Summary => "Take points, given back if the recipe fails";
    public override IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "currency", "amount");

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var t = ToolSteps.Need(tools, "Hold points");
        var (key, login) = RequireViewer(ctx, step);
        var currency = ctx.RequireArg(step, "currency");
        var amount = ctx.RequireLong(step, "amount");
        if (amount <= 0) throw new StepException($"Hold points: the amount must be more than 0, not {amount}.");
        bool ok;
        long balance;
        var id = Guid.NewGuid().ToString("n")[..10];
        if (ctx.StatsFrozen)
        {
            balance = ctx.Points.Get(key, currency);
            ok = balance >= amount;
            if (ok) balance -= amount;
            id = "sim-" + id;
        }
        else
        {
            ok = ctx.Points.TrySpend(key, currency, amount, ToolSteps.Reason(ctx) + " (held)", out balance, login, ctx.RunId);
            if (ok) t.Reserve(new Reservation
            {
                Id = id, RunId = ctx.RunId, Recipe = ctx.Recipe.Name, Platform = key.Platform, UserId = key.UserId, Login = login,
                Currency = currency, Amount = amount, At = DateTimeOffset.UtcNow,
            });
        }
        ctx.Vars["reserved"] = ok;
        ctx.Vars["reservation"] = ok ? id : "";
        ctx.Vars["balance"] = balance;
        ToolSteps.Say(ctx, ok ? $"Held {amount} {currency} from {login}." : $"{login} cannot afford {amount} {currency} (has {balance}).");
        return await ToolSteps.Branch(ok, step, ctx).ConfigureAwait(false);
    }
}

sealed class RefundStep(ShowTools? tools) : PointsStepBase
{
    public override string Kind => "points.refund";
    public override string Summary => "Give held points back";
    public override IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var t = ToolSteps.Need(tools, "Give held points back");
        var id = ToolSteps.Name(ctx, step, "reservation", ctx.Vars.GetValueOrDefault("reservation")?.ToString() ?? "");
        if (id.Length == 0) throw new StepException("Give held points back: nothing is held in this run. Put Hold points before it.");
        if (id.StartsWith("sim-")) { ctx.Vars["refunded"] = true; ToolSteps.Say(ctx, "would give the held points back."); return Task.FromResult(StepOutcome.Continue); }
        var r = t.Take(id);
        ctx.Vars["refunded"] = r is not null;
        if (r is null) { ToolSteps.Say(ctx, $"Nothing to give back for {id}: it was already kept or given back."); return Task.FromResult(StepOutcome.Continue); }
        ctx.Vars["balance"] = ctx.Points.Add(new ViewerKey(r.Platform, r.UserId), r.Currency, r.Amount, ToolSteps.Reason(ctx) + " (refund)", r.Login, ctx.RunId);
        ToolSteps.Say(ctx, $"Gave {r.Login} back {r.Amount} {r.Currency}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class KeepStep(ShowTools? tools) : PointsStepBase
{
    public override string Kind => "points.keep";
    public override string Summary => "Keep held points now";
    public override IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var t = ToolSteps.Need(tools, "Keep held points");
        var id = ToolSteps.Name(ctx, step, "reservation", ctx.Vars.GetValueOrDefault("reservation")?.ToString() ?? "");
        var kept = id.Length > 0 && (id.StartsWith("sim-") || t.Take(id) is not null);
        ctx.Vars["kept"] = kept;
        ToolSteps.Say(ctx, kept ? "Kept the held points: a later failure no longer gives them back." : "Nothing held to keep.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

// ---------------------------------------------------------------------- giveaways

abstract class GiveawayStep(ShowTools? tools) : IStepHandler
{
    public abstract string Kind { get; }
    public abstract string Summary { get; }
    protected abstract string Title { get; }
    public virtual IEnumerable<string> Validate(Step step) => Array.Empty<string>();
    protected ShowTools Tools => ToolSteps.Need(tools, Title);
    protected static string NameOf(RunContext ctx, Step step) => ToolSteps.Name(ctx, step, "giveaway", "giveaway");
    public abstract Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx);

    protected static void Counts(RunContext ctx, Giveaway g)
    {
        ctx.Vars["giveawayName"] = g.Name;
        ctx.Vars["entryCount"] = g.Entries.Count;
        ctx.Vars["giveawayOpen"] = g.Open && !g.Paused;
    }
}

sealed class GiveawayOpenStep(ShowTools? tools) : GiveawayStep(tools)
{
    public override string Kind => "giveaway.open";
    public override string Summary => "Open a giveaway for entries";
    protected override string Title => "Open giveaway";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var currency = ctx.OptionalArg(step, "currency")?.Trim();
        var cost = string.IsNullOrWhiteSpace(ctx.OptionalArg(step, "cost")) ? 0 : ctx.RequireLong(step, "cost");
        if (cost < 0) throw new StepException($"Open giveaway: the cost cannot be below 0.");
        if (cost > 0 && string.IsNullOrEmpty(currency)) throw new StepException("Open giveaway: pick the currency the entry cost is paid in.");
        var fresh = !string.Equals(ctx.OptionalArg(step, "fresh"), "false", StringComparison.OrdinalIgnoreCase);
        Tools.Giveaway(name, ctx.Simulated, g =>
        {
            if (fresh) { g.Entries.Clear(); g.Winners.Clear(); }
            (g.Open, g.Paused, g.Currency, g.Cost) = (true, false, cost > 0 ? currency : null, cost);
            Counts(ctx, g);
            return 0;
        });
        ToolSteps.Say(ctx, $"Opened the giveaway {name}{(cost > 0 ? $", {cost} {currency} to enter" : "")}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class GiveawayEnterStep(ShowTools? tools) : GiveawayStep(tools)
{
    public override string Kind => "giveaway.enter";
    public override string Summary => "Put the viewer in a giveaway";
    protected override string Title => "Enter giveaway";

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var who = ToolSteps.Viewer(ctx, Title);
        var why = Tools.Giveaway(name, ctx.Simulated, g =>
        {
            Counts(ctx, g);
            if (!g.Open) return "the giveaway is not open";
            if (g.Paused) return "entries are paused";
            if (g.Entries.Any(e => e.Viewer.Same(who))) return "already entered";
            long paid = 0;
            if (g.Cost > 0 && g.Currency is { } cur)
            {
                var key = new ViewerKey(who.Platform, who.UserId);
                if (ctx.StatsFrozen) { if (ctx.Points.Get(key, cur) < g.Cost) return $"cannot afford {g.Cost} {cur}"; }
                else if (!ctx.Points.TrySpend(key, cur, g.Cost, ToolSteps.Reason(ctx) + $" (entered {g.Name})", out _, who.Login, ctx.RunId)) return $"cannot afford {g.Cost} {cur}";
                paid = g.Cost;
            }
            g.Entries.Add(new GiveawayEntry { Viewer = who, Paid = ctx.StatsFrozen ? 0 : paid, At = DateTimeOffset.UtcNow });
            Counts(ctx, g);
            return "";
        }, create: false);
        ctx.Vars["entered"] = why.Length == 0;
        ctx.Vars["giveawayWhy"] = why;
        ToolSteps.Say(ctx, why.Length == 0 ? $"{who.Name} entered {name}." : $"{who.Name} did not enter {name}: {why}.");
        return await ToolSteps.Branch(why.Length == 0, step, ctx).ConfigureAwait(false);
    }
}

sealed class GiveawayPauseStep(ShowTools? tools) : GiveawayStep(tools)
{
    public override string Kind => "giveaway.pause";
    public override string Summary => "Pause, resume or close giveaway entries";
    protected override string Title => "Pause or close giveaway";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var action = (ctx.OptionalArg(step, "action") ?? "pause").Trim().ToLowerInvariant();
        if (action is not ("pause" or "resume" or "close"))
            throw new StepException($"Pause or close giveaway: \"{action}\" is not pause, resume or close.");
        Tools.Giveaway(name, ctx.Simulated, g =>
        {
            if (action == "close") g.Open = false;
            else { if (!g.Open && action == "resume") throw new StepException($"Pause or close giveaway: {name} is closed. Open it again with Open giveaway (turn off Start fresh to keep the entries)."); g.Paused = action == "pause"; }
            Counts(ctx, g);
            return 0;
        }, create: false);
        ToolSteps.Say(ctx, action switch { "close" => $"Closed {name}.", "pause" => $"Paused entries to {name}.", _ => $"Entries to {name} are open again." });
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class GiveawayDrawStep(ShowTools? tools) : GiveawayStep(tools)
{
    public override string Kind => "giveaway.draw";
    public override string Summary => "Draw a winner (draw again to reroll)";
    protected override string Title => "Draw giveaway winner";

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var winner = Tools.Giveaway(name, ctx.Simulated, g =>
        {
            g.Open = false;
            var pool = g.Entries.Where(e => !g.Winners.Any(w => w.Same(e.Viewer))).ToList();
            Counts(ctx, g);
            ctx.Vars["poolCount"] = pool.Count;
            if (pool.Count == 0) return null;
            var w = pool[Random.Shared.Next(pool.Count)].Viewer;
            g.Winners.Add(w);
            ctx.Vars["winnerCount"] = g.Winners.Count;
            return w;
        }, create: false);
        ctx.Vars["drawn"] = winner is not null;
        ctx.Vars["winner"] = winner?.Name ?? "";
        ctx.Vars["winnerUserName"] = winner?.Login ?? "";
        ToolSteps.Say(ctx, winner is null ? $"No one left to draw in {name}." : $"{winner.Name} won {name}.");
        return await ToolSteps.Branch(winner is not null, step, ctx).ConfigureAwait(false);
    }
}

sealed class GiveawayEndStep(ShowTools? tools) : GiveawayStep(tools)
{
    public override string Kind => "giveaway.end";
    public override string Summary => "End a giveaway, giving entry costs back if you like";
    protected override string Title => "End giveaway";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var refund = string.Equals(ctx.OptionalArg(step, "refund"), "true", StringComparison.OrdinalIgnoreCase);
        var given = Tools.Giveaway(name, ctx.Simulated, g =>
        {
            var n = 0;
            if (refund && !ctx.StatsFrozen && g.Currency is { } cur)
                foreach (var e in g.Entries.Where(e => e.Paid > 0))
                {
                    ctx.Points.Add(new ViewerKey(e.Viewer.Platform, e.Viewer.UserId), cur, e.Paid, ToolSteps.Reason(ctx) + $" ({g.Name} ended, refund)", e.Viewer.Login, ctx.RunId);
                    n++;
                }
            else if (refund) n = g.Entries.Count(e => e.Paid > 0);
            (g.Open, g.Paused) = (false, false);
            g.Entries.Clear();
            g.Winners.Clear();
            Counts(ctx, g);
            return n;
        }, create: false);
        ctx.Vars["refundedCount"] = given;
        ToolSteps.Say(ctx, $"Ended {name}{(refund ? $" and gave {given} {(given == 1 ? "viewer" : "viewers")} their entry back" : "")}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

// ---------------------------------------------------------------------- request lists

abstract class ListStep(ShowTools? tools) : IStepHandler
{
    public abstract string Kind { get; }
    public abstract string Summary { get; }
    protected abstract string Title { get; }
    public virtual IEnumerable<string> Validate(Step step) => Array.Empty<string>();
    protected ShowTools Tools => ToolSteps.Need(tools, Title);
    protected static string NameOf(RunContext ctx, Step step) => ToolSteps.Name(ctx, step, "list", "requests");
    public abstract Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx);

    protected static void Item(RunContext ctx, RequestList l, ListItem? item)
    {
        ctx.Vars["listName"] = l.Name;
        ctx.Vars["listCount"] = l.Items.Count;
        ctx.Vars["listItem"] = item?.Text ?? "";
        ctx.Vars["listUser"] = item?.Viewer.Name ?? "";
        ctx.Vars["listUserName"] = item?.Viewer.Login ?? "";
    }
}

sealed class ListAddStep(ShowTools? tools) : ListStep(tools)
{
    public override string Kind => "list.add";
    public override string Summary => "Add a request to a list";
    protected override string Title => "Add to list";

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var text = (ctx.OptionalArg(step, "item") ?? ctx.Vars.GetValueOrDefault("rawInput")?.ToString() ?? "").Trim();
        var who = ToolSteps.Viewer(ctx, Title);
        var max = string.IsNullOrWhiteSpace(ctx.OptionalArg(step, "perViewer")) ? 1 : (int)ctx.RequireLong(step, "perViewer");
        // A Reward redeemed recipe: remember the redemption, so Skip request can refund it.
        var redemption = ctx.Vars.GetValueOrDefault("redemptionId")?.ToString() is { Length: > 0 } r ? r : null;
        var paid = string.IsNullOrWhiteSpace(ctx.OptionalArg(step, "paid")) ? 0 : ctx.RequireLong(step, "paid");
        var currency = ctx.OptionalArg(step, "currency")?.Trim() ?? "";
        if (paid < 0) throw new StepException($"{Title}: Points paid can not be below 0.");
        if (paid > 0 && currency.Length == 0) throw new StepException($"{Title}: pick the currency the {paid} points were paid in, so Skip request can give them back.");
        var why = Tools.List(name, ctx.Simulated, l =>
        {
            Item(ctx, l, null);
            if (text.Length == 0) return "nothing was asked for";
            if (max > 0 && l.Items.Count(i => i.Viewer.Same(who)) >= max) return max == 1 ? "already on the list" : $"already has {max} on the list";
            var item = new ListItem { Text = text, Viewer = who, At = DateTimeOffset.UtcNow, RedemptionId = redemption, Paid = paid, Currency = paid > 0 ? currency : null };
            l.Items.Add(item);
            Item(ctx, l, item);
            ctx.Vars["listPosition"] = l.Items.Count;
            return "";
        });
        ctx.Vars["added"] = why.Length == 0;
        ctx.Vars["listWhy"] = why;
        ToolSteps.Say(ctx, why.Length == 0 ? $"Added \"{text}\" from {who.Name} to {name}." : $"Did not add to {name} for {who.Name}: {why}.");
        return await ToolSteps.Branch(why.Length == 0, step, ctx).ConfigureAwait(false);
    }
}

/// <summary>list.next picks the next item. list.pass first sends the last pick to the back of the list, then picks.</summary>
sealed class ListNextStep(ShowTools? tools, bool pass) : ListStep(tools)
{
    public override string Kind => pass ? "list.pass" : "list.next";
    public override string Summary => pass ? "Send the last pick to the back and pick again" : "Pick the next request";
    protected override string Title => pass ? "Pass and pick again" : "Pick next from list";

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var random = string.Equals(ctx.OptionalArg(step, "how"), "random", StringComparison.OrdinalIgnoreCase);
        string? passed = null;
        var item = Tools.List(name, ctx.Simulated, l =>
        {
            if (pass && l.Picked is { } back) { l.Items.Add(back); passed = back.Text; l.Picked = null; }
            if (l.Items.Count == 0) { Item(ctx, l, null); return null; }
            // A pass never hands the same item straight back while others wait.
            var choices = pass && passed is not null && l.Items.Count > 1 ? l.Items.Count - 1 : l.Items.Count;
            var at = random ? Random.Shared.Next(choices) : 0;
            var it = l.Items[at];
            l.Items.RemoveAt(at);
            (l.Picked, l.PickedFrom) = (it, at);
            Item(ctx, l, it);
            return it;
        });
        ctx.Vars["picked"] = item is not null;
        ToolSteps.Say(ctx, (passed is null ? "" : $"Sent \"{passed}\" to the back of {name}. ")
            + (item is null ? $"{name} is empty." : $"Picked \"{item.Text}\" from {item.Viewer.Name}."));
        return await ToolSteps.Branch(item is not null, step, ctx).ConfigureAwait(false);
    }
}

sealed class ListUndoStep(ShowTools? tools) : ListStep(tools)
{
    public override string Kind => "list.undo";
    public override string Summary => "Put the last pick back where it was";
    protected override string Title => "Undo pick";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var back = Tools.List(name, ctx.Simulated, l =>
        {
            var p = l.Picked;
            if (p is not null) { l.Items.Insert(Math.Min(l.PickedFrom, l.Items.Count), p); l.Picked = null; }
            Item(ctx, l, p);
            return p;
        });
        ctx.Vars["undone"] = back is not null;
        ToolSteps.Say(ctx, back is null ? $"Nothing to undo in {name}." : $"Put \"{back.Text}\" back in {name}.");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class ListShowStep(ShowTools? tools) : ListStep(tools)
{
    public override string Kind => "list.show";
    public override string Summary => "Get what is on a list";
    protected override string Title => "Show list";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var count = string.IsNullOrWhiteSpace(ctx.OptionalArg(step, "count")) ? 5 : (int)Math.Clamp(ctx.RequireLong(step, "count"), 1, 50);
        Tools.List(name, ctx.Simulated, l =>
        {
            Item(ctx, l, l.Items.FirstOrDefault());
            ctx.Vars["listItems"] = string.Join(", ", l.Items.Take(count).Select((i, n) => $"{n + 1}. {i.Text} ({i.Viewer.Name})"));
            return 0;
        });
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>list.skip: takes a request off without playing it, and gives back what it cost.</summary>
sealed class ListSkipStep(ShowTools? tools) : ListStep(tools)
{
    public override string Kind => "list.skip";
    public override string Summary => "Skip a request and refund it";
    protected override string Title => "Skip request";

    public override async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var which = (ctx.OptionalArg(step, "which") ?? "picked").Trim().ToLowerInvariant();
        var target = ctx.OptionalArg(step, "target")?.Trim() ?? "";
        var refund = !string.Equals(ctx.OptionalArg(step, "refund")?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        var position = which switch
        {
            "picked" => 0,
            "position" => int.TryParse(target, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1 ? n
                : throw new StepException($"{Title}: Position should be 1 or more, not \"{target}\"."),
            "viewer" => Tools.List(name, ctx.Simulated, l => l.Items.FindIndex(i => i.Viewer.Login.Equals(target.TrimStart('@'), StringComparison.OrdinalIgnoreCase) || i.Viewer.Name.Equals(target.TrimStart('@'), StringComparison.OrdinalIgnoreCase)) + 1) is var at && at > 0 ? at : -1,
            _ => throw new StepException($"{Title}: Which should be picked, position or viewer, not \"{which}\"."),
        };
        var item = position < 0 ? null : Tools.Take(name, position, ctx.Simulated);
        var refunded = "";
        if (item is not null && refund)
        {
            if (ctx.Simulated) refunded = item.Refundable ? "nothing (simulated)" : "";
            else
            {
                try { refunded = await Tools.RefundAsync(item, ctx.CancellationToken).ConfigureAwait(false); }
                catch (Exception ex) when (ex is InvalidOperationException or Rewards.RewardException)
                { throw new StepException($"{Title}: took \"{item.Text}\" off {name}, but could not refund it: {ex.Message}"); }
            }
        }
        Tools.List(name, ctx.Simulated, l => { Item(ctx, l, item); return 0; });
        ctx.Vars["skipped"] = item is not null;
        ctx.Vars["refunded"] = refunded;
        ToolSteps.Say(ctx, item is null ? $"Nothing to skip in {name}." : $"Skipped \"{item.Text}\" from {item.Viewer.Name}" + (refunded.Length > 0 ? $" and gave back {refunded}." : "."));
        return await ToolSteps.Branch(item is not null, step, ctx).ConfigureAwait(false);
    }
}

sealed class ListClearStep(ShowTools? tools) : ListStep(tools)
{
    public override string Kind => "list.clear";
    public override string Summary => "Empty a list";
    protected override string Title => "Clear list";

    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var name = NameOf(ctx, step);
        var n = Tools.List(name, ctx.Simulated, l => { var c = l.Items.Count; l.Items.Clear(); l.Picked = null; Item(ctx, l, null); return c; });
        ctx.Vars["listCleared"] = n;
        ToolSteps.Say(ctx, $"Cleared {name} ({n} {(n == 1 ? "item" : "items")}).");
        return Task.FromResult(StepOutcome.Continue);
    }
}
