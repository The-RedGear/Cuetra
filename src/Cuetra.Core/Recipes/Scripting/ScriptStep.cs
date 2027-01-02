using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>
/// What every code step shares: one process per run that speaks script contract version 1
/// (docs/scripting.md) over JSON lines, a time limit, print() to Activity, steps run inside the
/// same recipe run, and variables flowing back. A language only says how to start its process.
/// </summary>
internal abstract class ScriptStep : IStepHandler
{
    public const int DefaultTimeoutSeconds = 10;
    public const int MaxTimeoutSeconds = 600;
    /// <summary>
    /// How long starting the language and compiling may take, before Stop after counts. A busy PC can take
    /// many seconds to start a process, and that time is not the code running.
    /// </summary>
    public const int StartSeconds = 60;
    const int MaxPrintLines = 200;
    const int MaxLineLength = 2000;

    public abstract string Kind { get; }
    public abstract string Summary { get; }

    /// <summary>"Run Python", "Run C#": starts every message about the step.</summary>
    protected abstract string StepTitle { get; }

    /// <summary>"Python", "C#": names the language in errors.</summary>
    protected abstract string Language { get; }

    /// <summary>How to start the process. Throw StepException with a helpful message when it cannot be.</summary>
    protected abstract ProcessStartInfo StartInfo();

    /// <summary>Extra fields for the first line, like where C# keeps compiled code.</summary>
    protected virtual void AddToJob(JsonObject job, Step step) { }

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg("code"))) yield return $"{StepTitle}: write some code.";
        if (step.Arg("timeout") is { Length: > 0 } t && (!int.TryParse(t, out var s) || s < 1 || s > MaxTimeoutSeconds))
            yield return $"{StepTitle}: stop after must be a whole number of seconds from 1 to {MaxTimeoutSeconds}.";
    }

    protected static ProcessStartInfo NewStartInfo(string file) => new(file)
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        StandardInputEncoding = new UTF8Encoding(false),
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
        var seconds = int.TryParse(step.Arg("timeout"), out var s) ? s : DefaultTimeoutSeconds;
        var info = StartInfo();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        // Stop after counts from the runner's "start" message, when the code itself begins. Until then the
        // runner has StartSeconds to start and compile.
        var clock = new RunClock(limit, seconds);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Max(seconds, StartSeconds)));
        using var process = Start(info);
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            var job = new JsonObject
            {
                ["v"] = 1,
                ["code"] = step.Arg("code"),
                ["vars"] = ToJson(ctx.Vars),
                ["simulated"] = ctx.Simulated,
                ["recipe"] = ctx.Recipe.Name,
            };
            AddToJob(job, step);
            await Write(process, job, limit.Token).ConfigureAwait(false);
            return await Converse(process, ctx, clock, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ctx.CancellationToken.IsCancellationRequested && !clock.Started)
        {
            throw new StepException($"{StepTitle}: {Language} took longer than {Math.Max(seconds, StartSeconds)} seconds to start, so Cuetra stopped it. Your PC may be very busy; try again in a moment.");
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ctx.CancellationToken.IsCancellationRequested)
        {
            throw new StepException($"{StepTitle}: the code ran longer than {seconds} seconds and was stopped. Make it finish sooner, or raise \"Stop after\".");
        }
        catch (IOException) when (process.HasExited)
        {
            throw Crashed(process, await stderr.ConfigureAwait(false));
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        }
    }

    Process Start(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info) ?? throw new StepException($"{StepTitle}: {Language} did not start.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new StepException($"{StepTitle}: could not start {Language} ({info.FileName}): {ex.Message}");
        }
    }

    /// <summary>Starts the Stop after clock when the code begins.</summary>
    sealed class RunClock(CancellationTokenSource limit, int seconds)
    {
        public bool Started { get; private set; }
        public void Start()
        {
            if (Started) return;
            Started = true;
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        }
    }

    async Task<StepOutcome> Converse(Process process, RunContext ctx, RunClock clock, CancellationToken ct)
    {
        var printed = 0;
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                throw Crashed(process, await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false));
            }
            JsonObject message;
            try { message = JsonNode.Parse(line) as JsonObject ?? throw new JsonException(); }
            catch (JsonException) { throw new StepException($"{StepTitle}: {Language} sent something Cuetra could not read. This is a bug in Cuetra; please report it."); }

            switch ((string?)message["op"])
            {
                case "start":
                    clock.Start();
                    break;
                case "print":
                case "log":
                    if (++printed <= MaxPrintLines)
                    {
                        var text = Clip((string?)message["text"] ?? "");
                        var who = $"{ctx.Recipe.Name}: {text}";
                        if ((string?)message["stream"] == "err") ctx.Activity.Warn("recipe.code", who, ctx.RunId, simulated: ctx.Simulated);
                        else ctx.Activity.Info("recipe.code", who, ctx.RunId, simulated: ctx.Simulated);
                    }
                    else if (printed == MaxPrintLines + 1)
                        ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: more than {MaxPrintLines} lines printed; the rest are left out of Activity.", ctx.RunId, simulated: ctx.Simulated);
                    break;
                case "step":
                    await Write(process, await RunStep(message, ctx).ConfigureAwait(false), ct).ConfigureAwait(false);
                    break;
                case "call":
                    await Write(process, await RunCall(message, ctx).ConfigureAwait(false), ct).ConfigureAwait(false);
                    break;
                case "done":
                    Apply(message["vars"] as JsonObject, ctx.Vars);
                    return message["stop"]?.GetValue<bool>() == true ? StepOutcome.Stop : StepOutcome.Continue;
                case "error":
                    var at = message["line"] is JsonValue v && v.TryGetValue<int>(out var n) ? $" on line {n}" : "";
                    throw new StepException($"{Language} error{at}: {(string?)message["message"]}");
                default:
                    throw new StepException($"{StepTitle}: {Language} sent a message Cuetra does not know. This is a bug in Cuetra; please report it.");
            }
        }
    }

    /// <summary>A step the code asked for, run inside this recipe run so simulation and variables apply.</summary>
    static async Task<JsonObject> RunStep(JsonObject message, RunContext ctx)
    {
        var reply = new JsonObject { ["id"] = message["id"]?.DeepClone() };
        Apply(message["vars"] as JsonObject, ctx.Vars);
        var kind = (string?)message["kind"] ?? "";
        var step = new Step { Kind = kind };
        if (message["args"] is JsonObject args)
            foreach (var (k, v) in args) step.Args[k] = (string?)v ?? "";

        var before = new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (CodeSteps.IsCode(kind))
                throw new StepException("code cannot start another code step. Put the code in this step instead.");
            var outcome = await ctx.Runtime.ExecuteStepsAsync(new[] { step }, ctx).ConfigureAwait(false);
            reply["ok"] = true;
            reply["stop"] = outcome == StepOutcome.Stop;
        }
        catch (StepException ex)
        {
            reply["ok"] = false;
            reply["error"] = $"{kind}: {ex.Message}";
        }
        var changed = new JsonObject();
        foreach (var (name, value) in ctx.Vars)
            if (!before.TryGetValue(name, out var old) || !Equals(old, value)) changed[name] = ToJson(value);
        reply["vars"] = changed;
        return reply;
    }

    /// <summary>Something the code asked for that has an answer, like a global variable (ScriptCalls).</summary>
    static async Task<JsonObject> RunCall(JsonObject message, RunContext ctx)
    {
        var reply = new JsonObject { ["id"] = message["id"]?.DeepClone() };
        Apply(message["vars"] as JsonObject, ctx.Vars);
        var before = new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase);
        try
        {
            reply["value"] = await ScriptCalls.RunAsync((string?)message["fn"] ?? "", message["args"] as JsonObject ?? new JsonObject(), ctx).ConfigureAwait(false);
            reply["ok"] = true;
        }
        catch (StepException ex)
        {
            reply["ok"] = false;
            reply["error"] = ex.Message;
        }
        var changed = new JsonObject();
        foreach (var (name, value) in ctx.Vars)
            if (!before.TryGetValue(name, out var old) || !Equals(old, value)) changed[name] = ToJson(value);
        foreach (var name in before.Keys.Where(k => !ctx.Vars.ContainsKey(k))) changed[name] = null;
        reply["vars"] = changed;
        return reply;
    }

    static async Task Write(Process process, JsonObject message, CancellationToken ct)
    {
        await process.StandardInput.WriteLineAsync(message.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    StepException Crashed(Process process, string stderr)
    {
        var last = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        var code = process.HasExited ? process.ExitCode.ToString(CultureInfo.InvariantCulture) : "unknown";
        return new StepException($"{StepTitle}: {Language} stopped before the code finished (exit code {code}){(last is null ? "." : ": " + Clip(last))}");
    }

    static JsonObject ToJson(Dictionary<string, object?> vars)
    {
        var o = new JsonObject();
        foreach (var (name, value) in vars) o[name] = ToJson(value);
        return o;
    }

    static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        string t => JsonValue.Create(t),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        double d when double.IsFinite(d) => JsonValue.Create(d),
        decimal m => JsonValue.Create(m),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };

    /// <summary>Variables the code changed. Null removes the variable. Whole numbers come back as long.</summary>
    static void Apply(JsonObject? changed, Dictionary<string, object?> vars)
    {
        if (changed is null) return;
        foreach (var (name, node) in changed)
        {
            if (node is null) { vars.Remove(name); continue; }
            var el = node.GetValue<JsonElement>();
            vars[name] = el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when el.TryGetInt64(out var l) => l,
                JsonValueKind.Number => el.GetDouble(),
                _ => el.GetRawText(),
            };
        }
    }

    static string Clip(string text) => text.Length <= MaxLineLength ? text : text[..MaxLineLength] + "...";
}
