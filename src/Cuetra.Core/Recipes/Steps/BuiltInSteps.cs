using System.Globalization;

namespace Cuetra.Core.Recipes.Steps;

internal static class BuiltInSteps
{
    public static IEnumerable<IStepHandler> All() => new IStepHandler[]
    {
        new ChatSendStep(),
        new LogStep(),
        new WaitStep(),
        new SetStep(),
        new IfStep(),
        new GroupStep(),
        new WhileStep(), new RepeatStep(), new ForEachStep(), new LoopJumpStep(true), new LoopJumpStep(false), new SwitchStep(), new CaseStep(),
        new StopStep(),
        new RunRecipeStep(),
        new VariableStep("global.set", "Remember a value for every recipe"),
        new VariableStep("global.add", "Add to a number every recipe can see"),
        new VariableStep("viewer.set", "Remember a value for this viewer"),
        new VariableStep("viewer.add", "Add to a number for this viewer"),
        new TimerControlStep("timer.start", "Start or resume a timer"),
        new TimerChangeStep("timer.add"), new TimerChangeStep("timer.set"), new TimerCreateStep(),
        new TimerControlStep("timer.pause", "Pause a timer"),
        new TimerControlStep("timer.reset", "Reset a timer to the start"),
    };

    internal static IEnumerable<string> Need(Step step, params string[] names) =>
        names.Where(n => string.IsNullOrWhiteSpace(step.Arg(n))).Select(n => $"missing '{n}'.");
}

/// <summary>chat.send: text, optional platform/channel (default: where the trigger came from), reply=true to thread it.</summary>
sealed class ChatSendStep : IStepHandler
{
    public string Kind => "chat.send";
    public string Summary => "Send a message in chat";

    static bool On(Step step, string name, bool fallback) =>
        step.Arg(name) is { Length: > 0 } v ? !v.Equals("false", StringComparison.OrdinalIgnoreCase) : fallback;

    /// <summary>Bot or broadcaster, and the pin. Values came through StepSettings, so a %variable% is filled in already.</summary>
    internal static Chat.SendOptions Options(Step step, RunContext ctx)
    {
        var pin = On(step, "pin", false);
        int? seconds = null;
        if (pin && !On(step, "pinUntilEnd", false))
        {
            var raw = ctx.OptionalArg(step, "pinFor") is { Length: > 0 } p ? p : "300";
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) || n != Math.Floor(n))
                throw new StepException($"Send message: Pin for must be a whole number of seconds, not \"{raw}\".");
            if (n is < Chat.SendOptions.MinPin or > Chat.SendOptions.MaxPin)
                throw new StepException($"Send message: Pin for is {n} seconds. Twitch pins for {Chat.SendOptions.MinPin} to {Chat.SendOptions.MaxPin} seconds (30 minutes), or turn on Until the stream ends.");
            seconds = (int)n;
        }
        return new Chat.SendOptions(On(step, "bot", true), On(step, "fallback", true), pin, seconds);
    }
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "text");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var text = ctx.RequireArg(step, "text");
        var (platform, channel) = Target(step, ctx);

        string? replyTo = null;
        if (string.Equals(ctx.OptionalArg(step, "reply"), "true", StringComparison.OrdinalIgnoreCase))
            replyTo = ctx.Vars.GetValueOrDefault("msgId")?.ToString();

        var result = await ctx.Chat.SendAsync(platform, channel, text, replyTo, ctx.Simulated, ctx.CancellationToken, ctx.RunId, Options(step, ctx)).ConfigureAwait(false);
        ctx.Vars["sent"] = result.Ok;
        ctx.Vars["messageId"] = result.MessageId ?? "";
        ctx.Vars["sentAs"] = result.SentAs ?? "";
        ctx.Vars["pinnedUntil"] = !result.Pinned ? "" : result.PinnedUntil is { } end ? end.ToLocalTime().ToString("HH:mm:ss") : "stream end";
        if (!result.Ok && !string.Equals(step.Arg("optional"), "true", StringComparison.OrdinalIgnoreCase))
            throw new StepException($"Chat send failed: {result.Error}");
        return StepOutcome.Continue;
    }

    /// <summary>Where to send: the step's platform and channel, the chat that started the recipe, or the joined channel.</summary>
    internal static (string Platform, string Channel) Target(Step step, RunContext ctx)
    {
        var platform = ctx.OptionalArg(step, "platform") ?? ctx.Vars.GetValueOrDefault("platform")?.ToString();
        var channel = ctx.OptionalArg(step, "channel") ?? ctx.Vars.GetValueOrDefault("channel")?.ToString();
        if (string.IsNullOrEmpty(platform) || string.IsNullOrEmpty(channel))
        {
            // Not triggered from chat (Test button, timer): use the joined channel, or a simulated one for dry runs.
            var fallback = ctx.Chat.DefaultTarget ?? (ctx.Simulated ? ("twitch", "simulated") : null);
            if (fallback is null)
                throw new StepException("chat.send does not know where to send. Connect to a channel, or set 'platform' and 'channel'.");
            platform ??= fallback.Value.Platform;
            channel ??= fallback.Value.Channel;
            if (string.IsNullOrEmpty(platform)) platform = fallback.Value.Platform;
            if (string.IsNullOrEmpty(channel)) channel = fallback.Value.Channel;
        }
        return (platform, channel);
    }
}

/// <summary>log: message. Writes a line to Activity.</summary>
sealed class LogStep : IStepHandler
{
    public string Kind => "log";
    public string Summary => "Write a note to Activity";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        ctx.Activity.Info("recipe.log", ctx.RequireArg(step, "message"), ctx.RunId, simulated: ctx.Simulated);
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>
/// wait (shown as Delay): amount and unit (milliseconds, seconds, minutes, hours), up to 24 hours.
/// Older recipes that only have ms still wait that many milliseconds.
/// Empty and zero go straight to the next step. Cancelling the run stops the wait.
/// </summary>
sealed class WaitStep : IStepHandler
{
    public const long MaxMs = 24L * 60 * 60 * 1000;
    public static readonly string[] Units = { "milliseconds", "seconds", "minutes", "hours" };

    public string Kind => "wait";
    public string Summary => "Pause the recipe for a chosen time";

    public static bool UpgradeAll(IEnumerable<Step>? steps)
    {
        var changed = false;
        foreach (var s in steps ?? Enumerable.Empty<Step>())
        {
            changed |= Upgrade(s);
            changed |= UpgradeAll(s.Then);
            changed |= UpgradeAll(s.Else);
            changed |= UpgradeAll(s.Steps);
        }
        return changed;
    }

    /// <summary>A Wait saved with only ms opens as Delay in milliseconds, so the editor shows the same time.</summary>
    public static bool Upgrade(Step step)
    {
        if (!string.Equals(step.Kind, "wait", StringComparison.OrdinalIgnoreCase)) return false;
        if (step.Arg("amount") is not null) return false;
        if (step.Arg("ms") is not { } ms) return false;
        step.Args["amount"] = ms;
        step.Args["unit"] = "milliseconds";
        step.Args.Remove("ms");
        return true;
    }

    public IEnumerable<string> Validate(Step step)
    {
        if (UsesAmount(step))
        {
            if (step.Arg("amount") is { } amount && !string.IsNullOrWhiteSpace(amount) && !amount.Contains('%')
                && (!TryNumber(amount, out var n) || n < 0))
                yield return "'amount' must be a number that is 0 or more.";
            if (step.Arg("unit") is { } unit && !string.IsNullOrWhiteSpace(unit) && !unit.Contains('%') && Factor(unit) is null)
                yield return "'unit' must be milliseconds, seconds, minutes or hours.";
        }
        else if (step.Arg("ms") is { } ms && !string.IsNullOrWhiteSpace(ms) && !ms.Contains('%')
            && (!TryNumber(ms, out var n) || n < 0))
            yield return "'ms' must be a number that is 0 or more.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var ms = DurationMs(step, ctx);
        if (ms > 0) await Task.Delay(TimeSpan.FromMilliseconds(ms), ctx.CancellationToken).ConfigureAwait(false);
        return StepOutcome.Continue;
    }

    internal static long DurationMs(Step step, RunContext ctx)
    {
        decimal amount;
        double factor;
        if (UsesAmount(step))
        {
            var raw = ctx.OptionalArg(step, "amount")?.Trim() ?? "";
            if (raw.Length == 0) return 0;
            if (!TryNumber(raw, out amount))
                throw new StepException($"Delay: How long must be a number, got \"{raw}\".");
            var unit = ctx.OptionalArg(step, "unit")?.Trim();
            if (string.IsNullOrEmpty(unit)) unit = "seconds";
            factor = Factor(unit) ?? throw new StepException($"Delay: Unit must be milliseconds, seconds, minutes or hours, not \"{unit}\".");
        }
        else
        {
            var raw = ctx.OptionalArg(step, "ms")?.Trim() ?? "";
            if (raw.Length == 0) return 0;
            if (!TryNumber(raw, out amount))
                throw new StepException($"Delay: How long must be a number, got \"{raw}\".");
            factor = 1;
        }

        if (amount < 0) throw new StepException($"Delay: How long must be 0 or more, not {amount.ToString(CultureInfo.InvariantCulture)}.");
        return Convert(amount, factor);
    }

    /// <summary>Turns an amount in the picked unit into milliseconds, capped at 24 hours.</summary>
    internal static long Convert(decimal amount, double factorMs)
    {
        var ms = (long)Math.Round((double)amount * factorMs, MidpointRounding.AwayFromZero);
        return Math.Clamp(ms, 0, MaxMs);
    }

    internal static double? Factor(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "milliseconds" or "millisecond" or "ms" => 1,
        "seconds" or "second" or "s" => 1000,
        "minutes" or "minute" or "m" => 60_000,
        "hours" or "hour" or "h" => 3_600_000,
        _ => null,
    };

    static bool UsesAmount(Step step) => step.Arg("amount") is not null || step.Arg("unit") is not null;

    static bool TryNumber(string text, out decimal n) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out n);
}

/// <summary>
/// set: name, value, autoType. Sets a run variable usable as %name% in later steps, like Streamer.bot's
/// Set Argument. With autoType (on unless turned off) a value that reads as a number or true/false is
/// stored as one, but only when it prints back exactly as typed, so 007 and 1.50 stay text.
/// </summary>
sealed class SetStep : IStepHandler
{
    public string Kind => "set";
    public string Summary => "Set a variable";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "name");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        // %greeting% on its own means the name greeting; score_%user% still fills in the viewer.
        var raw = (step.Arg("name") ?? "").Trim();
        var name = (IsWrapped(raw) ? raw[1..^1] : ctx.RequireArg(step, "name")).Trim();
        if (name.Length == 0) throw new StepException("Set run variable needs a name, like greeting.");
        var value = ctx.OptionalArg(step, "value") ?? "";
        var autoType = KitSteps.Bool(ctx, step, "autoType", true);
        ctx.Vars[name] = autoType ? AutoType(value) : value;
        return Task.FromResult(StepOutcome.Continue);
    }

    static bool IsWrapped(string s) => s.Length > 2 && s[0] == '%' && s[^1] == '%' && s.IndexOf('%', 1) == s.Length - 1;

    internal static object AutoType(string text)
    {
        var t = text.Trim();
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)
            && whole.ToString(CultureInfo.InvariantCulture) == t) return whole;
        if (double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)
            && double.IsFinite(d) && d.ToString(CultureInfo.InvariantCulture) == t) return d;
        return text;
    }
}

/// <summary>
/// if: left, op, right. Runs Then when true, Else otherwise.
/// ops: equals, notEquals, contains, startsWith, greaterThan, lessThan, atLeast, atMost, isEmpty, notEmpty, isTrue.
/// Number ops compare as numbers; text ops ignore case.
/// </summary>
sealed class IfStep : IStepHandler
{
    static readonly HashSet<string> Ops = new(StringComparer.OrdinalIgnoreCase)
        { "equals", "notEquals", "contains", "startsWith", "greaterThan", "lessThan", "atLeast", "atMost", "isEmpty", "notEmpty", "isTrue" };

    public string Kind => "if";
    public string Summary => "Do something only when a condition is true";

    public IEnumerable<string> Validate(Step step)
    {
        var op = step.Arg("op");
        if (string.IsNullOrWhiteSpace(op)) yield return "missing 'op'.";
        else if (!Ops.Contains(op)) yield return $"unknown op '{op}'. Use one of: {string.Join(", ", Ops)}.";
        if (step.Arg("left") is null) yield return "missing 'left'.";
        // Empty branches are allowed: in the app you add the if first, then fill it.
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var left = ctx.Render(step.Arg("left"));
        var right = ctx.Render(step.Arg("right"));
        var op = step.Arg("op")!;
        var result = Evaluate(left, op, right);
        ctx.Activity.Info("recipe", $"if \"{left}\" {op} \"{right}\" is {(result ? "true" : "false")}", ctx.RunId, simulated: ctx.Simulated);
        var branch = result ? step.Then : step.Else;
        return branch is null ? StepOutcome.Continue : await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
    }

    internal static bool Evaluate(string left, string op, string right)
    {
        static bool Num(string s, out decimal d) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out d);

        switch (op.ToLowerInvariant())
        {
            case "equals": return string.Equals(left, right, StringComparison.OrdinalIgnoreCase) || (Num(left, out var a) && Num(right, out var b) && a == b);
            case "notequals": return !Evaluate(left, "equals", right);
            case "contains": return left.Contains(right, StringComparison.OrdinalIgnoreCase);
            case "startswith": return left.StartsWith(right, StringComparison.OrdinalIgnoreCase);
            case "isempty": return string.IsNullOrWhiteSpace(left);
            case "notempty": return !string.IsNullOrWhiteSpace(left);
            case "istrue": return left.Equals("true", StringComparison.OrdinalIgnoreCase) || left == "1" || left.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        if (!Num(left, out var l) || !Num(right, out var r))
            throw new StepException($"if {op} needs two numbers, got \"{left}\" and \"{right}\".");
        return op.ToLowerInvariant() switch
        {
            "greaterthan" => l > r,
            "lessthan" => l < r,
            "atleast" => l >= r,
            "atmost" => l <= r,
            _ => throw new StepException($"Unknown op '{op}'.")
        };
    }
}

/// <summary>
/// group: runs its Steps, exactly as if they sat in the list without it. Its name and fold are for the
/// editor only. Useful to fold, move or turn several steps off at once. With random on, it runs one of
/// them instead, picked by weight.
/// </summary>
public sealed class GroupStep : IStepHandler
{
    public const string RandomArg = "random";

    public string Kind => "group";
    public string Summary => "Group steps together";
    // An empty group is allowed (it does nothing), so it can be added first and filled afterwards.
    public IEnumerable<string> Validate(Step step)
    {
        if (step.Arg(RandomArg) is { Length: > 0 } r && !r.Contains('%') && !bool.TryParse(r, out _))
            yield return $"Random should be true or false, not \"{r}\".";
    }

    public const string NameArg = "name";

    public static bool IsRandom(Step step) => string.Equals(step.Arg(RandomArg)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name the streamer gave the group, or null. Display only: it never changes how the group runs.</summary>
    public static string? NameOf(Step step) => step.Kind == "group" && step.Arg(NameArg)?.Trim() is { Length: > 0 } n ? n : null;

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (step.Steps is null) return Task.FromResult(StepOutcome.Continue);
        var random = ctx.OptionalArg(step, RandomArg)?.Trim();
        if (!string.Equals(random, "true", StringComparison.OrdinalIgnoreCase)) return ctx.Runtime.ExecuteStepsAsync(step.Steps, ctx);
        var on = step.Steps.Where(s => s.Enabled).ToList();
        if (on.Count == 0) return Task.FromResult(StepOutcome.Continue);
        var pick = ctx.Runtime.PickWeighted(on);
        var which = NameOf(step) is { } name ? $"group {name}" : "group";
        ctx.Runtime.Activity.Info("recipe", $"{ctx.Recipe.Name}: {which} picked step {pick + 1} of {on.Count} at random ({on[pick].Kind}).", ctx.RunId, simulated: ctx.Simulated);
        return ctx.Runtime.ExecuteStepsAsync(new[] { on[pick] }, ctx);
    }
}

/// <summary>stop: ends the run here. Not an error.</summary>
sealed class StopStep : IStepHandler
{
    public string Kind => "stop";
    public string Summary => "Stop the recipe here";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => Task.FromResult(StepOutcome.Stop);
}

/// <summary>run: recipe. Runs another recipe's steps inline with the same variables.</summary>
sealed class RunRecipeStep : IStepHandler
{
    public string Kind => "run";
    public string Summary => "Run another recipe";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "recipe");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var id = ctx.RequireArg(step, "recipe");
        var to = ctx.OptionalArg(step, "to")?.Trim() is { Length: > 0 } t ? t : null;
        await ctx.Runtime.RunInlineAsync(id, ctx, to, mustHaveStates: to is not null).ConfigureAwait(false);
        return StepOutcome.Continue;
    }
}

abstract class PointsStepBase : IStepHandler
{
    public abstract string Kind { get; }
    public abstract string Summary { get; }
    public virtual IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "currency", "amount");
    public abstract Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx);

    protected static (Points.ViewerKey Key, string? Login) RequireViewer(RunContext ctx, Step step) =>
        ctx.Viewer ?? throw new StepException($"{step.Kind} needs a viewer. Trigger it from chat or pass platform and userId.");

    protected static string Reason(RunContext ctx) => ctx.Simulated ? $"recipe {ctx.Recipe.Name} (simulated)" : $"recipe {ctx.Recipe.Name}";
}

/// <summary>timer.start / timer.pause / timer.reset: timer (id). Sets %timerDisplay%.</summary>
sealed class TimerControlStep(string kind, string summary) : IStepHandler
{
    public string Kind { get; } = kind;
    public string Summary { get; } = summary;
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "timer");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var timers = ctx.Runtime.Timers ?? throw new StepException("Timers are not available in this host.");
        var id = ctx.RequireArg(step, "timer");
        // By id, or by the name shown on the Timers page (Streamer.bot scripts name their timers).
        if (timers.Get(id) is null)
            id = timers.All().FirstOrDefault(t => string.Equals(t.Name, id.Trim(), StringComparison.OrdinalIgnoreCase))?.Id
                 ?? throw new StepException($"{Kind}: no timer with id or name '{id}'. Check the Timers page.");
        if (ctx.Simulated)
        {
            ctx.Activity.Info("timer", $"[simulated] would {Kind[6..]} {id}", ctx.RunId, simulated: true);
            ctx.Vars["timerDisplay"] = timers.Get(id)!.Display;
            return Task.FromResult(StepOutcome.Continue);
        }
        var snap = Kind switch
        {
            "timer.start" => timers.Start(id),
            "timer.pause" => timers.Pause(id),
            _ => timers.Reset(id),
        };
        ctx.Vars["timerDisplay"] = snap.Display;
        ctx.Activity.Info("timer", $"{Kind} {id}: {snap.State}, {snap.Display}", ctx.RunId);
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>
/// global.set / global.add: name, value or amount, optional remember (default true).
/// viewer.set / viewer.add: name, value or amount, optional remember (default true), for the viewer this run is about.
/// Sets %value% to the new value.
/// </summary>
sealed class VariableStep(string kind, string summary) : IStepHandler
{
    public string Kind { get; } = kind;
    public string Summary { get; } = summary;
    bool IsAdd => Kind.EndsWith(".add", StringComparison.Ordinal);
    bool IsViewer => Kind.StartsWith("viewer.", StringComparison.Ordinal);

    public IEnumerable<string> Validate(Step step)
    {
        foreach (var p in BuiltInSteps.Need(step, "name")) yield return p;
        if (IsAdd) foreach (var p in BuiltInSteps.Need(step, "amount")) yield return p;
        if (step.Arg("name") is { } n && !n.Contains('%') && !Variables.VariableStore.IsValidName(n))
            yield return $"'{n}' cannot be a variable name. Use letters, digits and _ - . :";
    }

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var store = ctx.Runtime.Variables ?? throw new StepException("Variables are not available in this host.");
        var name = ctx.RequireArg(step, "name");
        bool? remember = ctx.OptionalArg(step, "remember") is { Length: > 0 } r ? !r.Equals("false", StringComparison.OrdinalIgnoreCase) : null;

        decimal amount = 0;
        if (IsAdd)
        {
            var text = ctx.RequireArg(step, "amount");
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
                throw new StepException($"{Kind}: 'amount' must be a number, got \"{text}\".");
        }

        (Points.ViewerKey Key, string? Login) who = (default!, null); // only read when IsViewer, after the check below
        if (IsViewer)
            who = ctx.Viewer ?? throw new StepException($"{Kind} needs a viewer. Trigger it from chat or an event with a viewer.");

        if (ctx.StatsFrozen)
        {
            var current = IsViewer ? store.GetViewer(who.Key, name)?.Value : store.GetGlobal(name)?.Value;
            var preview = IsAdd ? (Variables.VariableStore.Num(current) + amount).ToString(CultureInfo.InvariantCulture) : ctx.OptionalArg(step, "value") ?? "";
            ctx.Vars["value"] = preview;
            ctx.Activity.Info("variable", $"[simulated] would set {(IsViewer ? "viewer" : "global")}.{name} = {preview}", ctx.RunId, simulated: true);
            return Task.FromResult(StepOutcome.Continue);
        }

        ctx.Vars["value"] = (IsViewer, IsAdd) switch
        {
            (false, false) => store.SetGlobal(name, ctx.OptionalArg(step, "value") ?? "", remember, ctx.RunId).Value,
            (false, true) => store.AddGlobal(name, amount, remember, ctx.RunId).ToString(CultureInfo.InvariantCulture),
            (true, false) => store.SetViewer(who.Key, who.Login, name, ctx.OptionalArg(step, "value") ?? "", ctx.RunId, remember).Value,
            (true, true) => store.AddViewer(who.Key, who.Login, name, amount, ctx.RunId, remember).ToString(CultureInfo.InvariantCulture),
        };
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>timer.add (amount, cap) and timer.set (left or endsAt): change a countdown's time left for this run.</summary>
sealed class TimerChangeStep(string kind) : IStepHandler
{
    public string Kind { get; } = kind;
    public string Summary => Kind == "timer.add" ? "Add time to a countdown" : "Set a countdown's time left";
    public IEnumerable<string> Validate(Step step) => Kind == "timer.add" ? BuiltInSteps.Need(step, "timer", "amount") : BuiltInSteps.Need(step, "timer");

    internal static TimeSpan Duration(string raw, string title, bool signed)
    {
        var t = raw.Trim();
        var minus = signed && t.StartsWith('-');
        if (signed && (t.StartsWith('-') || t.StartsWith('+'))) t = t[1..].Trim();
        var secs = Timers.TimerSnapshot.ParseDuration(t)
            ?? throw new StepException($"{title}: \"{raw}\" is not a length of time. Try 5m, 90, 1:30{(signed ? " or -30s" : "")}.");
        return TimeSpan.FromSeconds(minus ? -secs : secs);
    }

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = Kind == "timer.add" ? "Add time to timer" : "Set timer";
        var timers = ctx.Runtime.Timers ?? throw new StepException("Timers are not available in this host.");
        var raw = ctx.RequireArg(step, "timer");
        var id = timers.Find(raw) ?? throw new StepException($"{title}: no timer called '{raw}'. Check the Timers page, or make it first with Create timer.");
        var start = !bool.TryParse(ctx.OptionalArg(step, "start"), out var s) || s;
        Func<Timers.TimerSnapshot> change;
        string what;
        if (Kind == "timer.add")
        {
            var amount = Duration(ctx.RequireArg(step, "amount"), title, signed: true);
            var capRaw = ctx.OptionalArg(step, "cap");
            TimeSpan? cap = string.IsNullOrWhiteSpace(capRaw) ? null : Duration(capRaw, title, signed: false);
            change = () => timers.AddTime(id, amount, cap, start);
            what = $"add {ctx.RequireArg(step, "amount").Trim()}";
        }
        else
        {
            var endsAt = ctx.OptionalArg(step, "endsAt")?.Trim();
            var left = ctx.OptionalArg(step, "left")?.Trim();
            if (!string.IsNullOrEmpty(endsAt))
            {
                if (!DateTimeOffset.TryParse(endsAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at))
                    throw new StepException($"{title}: \"{endsAt}\" is not a date and time.");
                change = () => timers.EndAt(id, at, start);
                what = $"end at {at:u}";
            }
            else if (!string.IsNullOrEmpty(left))
            {
                var span = Duration(left, title, signed: false);
                change = () => timers.SetRemaining(id, span, start);
                what = $"set to {left}";
            }
            else throw new StepException($"{title}: fill in Time left or Ends at.");
        }
        Timers.TimerSnapshot snap;
        if (ctx.Simulated)
        {
            ctx.Activity.Info("timer", $"[simulated] would {what} on {id}", ctx.RunId, simulated: true);
            snap = timers.Get(id)!;
        }
        else
        {
            try { snap = change(); }
            catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        }
        ctx.Vars["timerId"] = id;
        ctx.Vars["timerDisplay"] = snap.Display;
        ctx.Vars["timerLeft"] = (long)Math.Ceiling((snap.Remaining ?? TimeSpan.Zero).TotalSeconds);
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>timer.create: makes a countdown or stopwatch if none has this name. Never makes a second one.</summary>
sealed class TimerCreateStep : IStepHandler
{
    public string Kind => "timer.create";
    public string Summary => "Make a timer if it does not exist";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "name");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Create timer";
        var timers = ctx.Runtime.Timers ?? throw new StepException("Timers are not available in this host.");
        var name = ctx.RequireArg(step, "name").Trim();
        var mode = (ctx.OptionalArg(step, "mode") ?? "countdown").Trim().ToLowerInvariant() switch
        {
            "countdown" or "" => Timers.TimerMode.Countdown,
            "stopwatch" => Timers.TimerMode.Stopwatch,
            var other => throw new StepException($"{title}: \"{other}\" is not countdown or stopwatch."),
        };
        var length = (int)TimerChangeStep.Duration(ctx.OptionalArg(step, "length") is { Length: > 0 } l ? l : "5:00", title, signed: false).TotalSeconds;
        if (mode == Timers.TimerMode.Countdown && length <= 0) throw new StepException($"{title}: a countdown needs a length above zero.");
        var start = bool.TryParse(ctx.OptionalArg(step, "start"), out var s) && s;
        var existing = timers.Find(name);
        string id;
        bool created;
        if (ctx.Simulated)
        {
            id = existing ?? Timers.TimerService.IdFor(name);
            created = existing is null;
            ctx.Activity.Info("timer", $"[simulated] {(created ? "would make" : "keeps")} the timer {name}", ctx.RunId, simulated: true);
        }
        else
        {
            if (existing is not null) { id = existing; created = false; }
            else
            {
                id = Timers.TimerService.IdFor(name);
                (_, created) = timers.Ensure(id, name, mode, Math.Max(length, 1));
            }
            if (start) timers.Start(id);
        }
        ctx.Vars["timerId"] = id;
        ctx.Vars["timerCreated"] = created;
        ctx.Vars["timerDisplay"] = timers.Get(id)?.Display ?? Timers.TimerSnapshot.Format(TimeSpan.FromSeconds(length));
        return Task.FromResult(StepOutcome.Continue);
    }
}
