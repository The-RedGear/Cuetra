using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cuetra.Core.Mods;

/// <summary>A mod stopped working: its process ended, it did not answer in time, or its code failed to compile.</summary>
public sealed class ModStopped(string message) : Exception(message);

/// <summary>
/// One running mod: a Cuetra.CSharpWorker process in mod mode, kept running, spoken to over mod
/// contract version 1 (docs/mods.md) in JSON lines. Cuetra sends one request at a time (a step, an
/// event, a page, a button) and answers the calls the mod makes while it works on it. A crash, a
/// hang or bad output stops this process only, never Cuetra.
/// </summary>
internal sealed class ModProcess : IAsyncDisposable
{
    const int StderrLines = 20;

    readonly Process _process;
    readonly SemaphoreSlim _turn = new(1, 1);
    readonly SemaphoreSlim _write = new(1, 1);
    readonly Func<string, JsonObject, ModCallScope?, Task<JsonNode?>> _call;
    readonly Action<string, string> _log;
    readonly Queue<string> _stderr = new();
    readonly TaskCompletionSource<JsonObject> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource<JsonObject>? _pending;
    ModCallScope? _scope;
    int _nextId;
    string? _stopReason;
    Task? _reader;

    /// <summary>Raised once when the process is gone for any reason other than Cuetra stopping it, with a sentence saying why.</summary>
    public event Action<string>? Stopped;

    ModProcess(Process process, Func<string, JsonObject, ModCallScope?, Task<JsonNode?>> call, Action<string, string> log)
    {
        _process = process;
        _call = call;
        _log = log;
    }

    /// <param name="call">Answers a call from the mod: fn, its arguments, and the request it came during.</param>
    /// <param name="log">A line the mod wrote: level (info, warn, error) and text.</param>
    public static async Task<ModProcess> StartAsync(string worker, JsonObject job, Func<string, JsonObject, ModCallScope?, Task<JsonNode?>> call,
        Action<string, string> log, TimeSpan patience, CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(worker)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("mod");
        Process process;
        try { process = Process.Start(info) ?? throw new ModStopped("Cuetra's C# runner did not start."); }
        catch (System.ComponentModel.Win32Exception ex) { throw new ModStopped($"could not start Cuetra's C# runner ({worker}): {ex.Message}"); }

        var mod = new ModProcess(process, call, log);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { Length: > 0 } line) return;
            lock (mod._stderr)
            {
                mod._stderr.Enqueue(line);
                while (mod._stderr.Count > StderrLines) mod._stderr.Dequeue();
            }
        };
        process.BeginErrorReadLine();
        mod._reader = Task.Run(mod.ReadAsync);
        try
        {
            await mod.WriteAsync(job, ct).ConfigureAwait(false);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(patience);
            var first = await mod._started.Task.WaitAsync(limit.Token).ConfigureAwait(false);
            if ((string?)first["op"] == "error") throw new ModStopped(Describe(first));
            return mod;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await mod.KillAsync().ConfigureAwait(false);
            throw new ModStopped($"it did not start within {patience.TotalSeconds:0} seconds.");
        }
        catch (IOException)
        {
            await mod.KillAsync().ConfigureAwait(false);
            throw new ModStopped(mod.Ended());
        }
        catch
        {
            await mod.KillAsync().ConfigureAwait(false);
            throw;
        }
    }

    public bool IsRunning => _stopReason is null && !_process.HasExited;

    /// <summary>
    /// Sends one request and waits for its answer. Requests take turns, so mod code never runs two
    /// at once. A request that takes longer than the limit stops the mod.
    /// </summary>
    public async Task<JsonObject> RequestAsync(JsonObject request, ModCallScope? scope, TimeSpan limit, CancellationToken ct = default)
    {
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!IsRunning) throw new ModStopped(_stopReason ?? Ended());
            var id = ++_nextId;
            request["id"] = id;
            var pending = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending = pending;
            _scope = scope;
            try
            {
                await WriteAsync(request, ct).ConfigureAwait(false);
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timer.CancelAfter(limit);
                return await pending.Task.WaitAsync(timer.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Stop($"it did not answer within {limit.TotalSeconds:0} seconds, so Cuetra stopped it. Something in its code may wait forever.");
                throw new ModStopped(_stopReason!);
            }
            catch (IOException)
            {
                throw new ModStopped(_stopReason ?? Ended());
            }
            finally
            {
                _pending = null;
                _scope = null;
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    async Task ReadAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                JsonObject message;
                try { message = JsonNode.Parse(line) as JsonObject ?? throw new JsonException(); }
                catch (JsonException)
                {
                    Stop("it sent something Cuetra could not read. Write to the screen with Console.WriteLine or Show.Log, never to the real standard output.");
                    return;
                }
                switch ((string?)message["op"])
                {
                    case "ready":
                    case "error" when !_started.Task.IsCompleted:
                        _started.TrySetResult(message);
                        break;
                    case "result":
                        if (_pending is { } p && message["id"] is JsonValue v && v.TryGetValue<int>(out var id) && id == _nextId) p.TrySetResult(message);
                        break;
                    case "call":
                        _ = AnswerAsync(message, _scope);
                        break;
                    case "log":
                    case "print":
                        var level = (string?)message["level"] ?? ((string?)message["stream"] == "err" ? "warn" : "info");
                        _log(level, (string?)message["text"] ?? "");
                        break;
                    default:
                        Stop($"it sent a message Cuetra does not know (\"{(string?)message["op"]}\").");
                        return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        // The output ended: the process is gone, or about to be.
        try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (TimeoutException) { }
        Stop(Ended());
    }

    async Task AnswerAsync(JsonObject message, ModCallScope? scope)
    {
        var reply = new JsonObject { ["op"] = "reply", ["id"] = message["id"]?.DeepClone() };
        try
        {
            reply["value"] = await _call((string?)message["fn"] ?? "", message["args"] as JsonObject ?? new JsonObject(), scope).ConfigureAwait(false);
            reply["ok"] = true;
        }
        catch (Exception ex) when (ex is ModProblem or Recipes.StepException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            reply["ok"] = false;
            reply["error"] = ex.Message;
        }
        try { await WriteAsync(reply, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    async Task WriteAsync(JsonObject message, CancellationToken ct)
    {
        await _write.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _process.StandardInput.WriteLineAsync(message.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _write.Release();
        }
    }

    string Ended()
    {
        string? last;
        lock (_stderr) last = _stderr.LastOrDefault(l => l.Trim().Length > 0)?.Trim();
        var code = _process.HasExited ? _process.ExitCode.ToString(CultureInfo.InvariantCulture) : "unknown";
        return $"its process ended (exit code {code}){(last is null ? "." : ": " + Clip(last))}";
    }

    void Stop(string reason)
    {
        lock (_stderr)
        {
            if (_stopReason is not null) return;
            _stopReason = reason;
        }
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        _started.TrySetException(new ModStopped(reason));
        _pending?.TrySetException(new ModStopped(reason));
        Stopped?.Invoke(reason);
    }

    async Task KillAsync()
    {
        lock (_stderr) _stopReason ??= "Cuetra stopped it.";
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        if (_reader is not null) { try { await _reader.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (TimeoutException) { } }
        _process.Dispose();
    }

    /// <summary>Asks the mod to finish (its Stop method runs), then makes sure the process is gone.</summary>
    public async ValueTask DisposeAsync()
    {
        if (IsRunning)
        {
            lock (_stderr) _stopReason ??= "Cuetra stopped it.";
            try
            {
                await WriteAsync(new JsonObject { ["op"] = "stop" }, CancellationToken.None).ConfigureAwait(false);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or InvalidOperationException) { }
        }
        await KillAsync().ConfigureAwait(false);
    }

    /// <summary>What a streamer reads when a mod uses a part of the mod API this Cuetra does not have yet.</summary>
    public const string NeedsNewerCuetra = "it needs a newer Cuetra. Press Check for updates at the top of Cuetra, update, then press Start again.";

    internal static string Describe(JsonObject error)
    {
        if (error["newer"] is JsonValue newer && newer.TryGetValue<bool>(out var yes) && yes) return NeedsNewerCuetra;
        var file = (string?)error["file"];
        var at = error["line"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : (int?)null;
        var where = file is null ? "" : at is null ? $"{file}: " : $"{file} line {at}: ";
        return where + ((string?)error["message"] ?? "something went wrong.");
    }

    static string Clip(string text) => text.Length <= 400 ? text : text[..400] + "...";
}

/// <summary>What a call from a mod belongs to: the recipe run of the step it is working on, if any.</summary>
internal sealed record ModCallScope(Recipes.RunContext? Run, bool Simulated);
