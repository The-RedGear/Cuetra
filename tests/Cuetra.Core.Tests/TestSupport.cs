using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tests;

/// <summary>A throwaway UserData folder per test.</summary>
public sealed class TempUserData : IDisposable
{
    public TempUserData() => Paths = new UserDataPaths(Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"))).EnsureCreated();
    public UserDataPaths Paths { get; }
    public void Dispose()
    {
        try { Directory.Delete(Paths.Root, recursive: true); } catch { }
    }
}

/// <summary>
/// A clock tests move by hand. Recipe runs read it on pool threads while the test moves it, so reads and
/// moves take a lock: without it a read could write back the time from before a move and undo it.
/// </summary>
public sealed class ManualTime : TimeProvider
{
    readonly object _gate = new();
    DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    /// <summary>How far the clock moves each time it is read, like a real one does between two reads.</summary>
    public TimeSpan PerRead { get; set; }
    public override DateTimeOffset GetUtcNow() { lock (_gate) return _now += PerRead; }
    public void Advance(TimeSpan by) { lock (_gate) _now += by; }
    /// <summary>The time zone local times are in. The PC's own unless a test sets one.</summary>
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;
    public override TimeZoneInfo LocalTimeZone => Zone;
}

/// <summary>
/// Tests that load mods. The step catalog keeps mod steps for the whole process (one show per app),
/// so while a mod is loaded every other test would see its Modded steps. These run on their own.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ModdedCatalog
{
    public const string Name = "Modded catalog";
}

/// <summary>
/// Checks that time work on the clock ("this takes under 2 seconds"). Next to hundreds of other tests
/// a busy PC can stall any of them for seconds, so these run alone, after the rest.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SpeedChecks
{
    public const string Name = "Speed checks";
}

/// <summary>
/// Waits for something a test expects to happen soon. A full run next to another full run can stall any
/// test for many seconds, so the wait gives up only after <see cref="Long"/>; a passing test stops waiting
/// as soon as the condition holds, so the long limit costs nothing.
/// </summary>
public static class Wait
{
    /// <summary>The longest any test waits for something that should happen at once.</summary>
    public static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Polls until the condition holds. The answer that ended the wait is the one that counts: asking again
    /// can land in the middle of a change on another thread. A read that collides with a list being changed
    /// (InvalidOperationException) counts as not yet. <paramref name="between"/> runs after each miss, such as
    /// draining the recipe runtime.
    /// </summary>
    public static async Task Until(Func<bool> condition, string? what = null, TimeSpan? within = null, Func<Task>? between = null)
    {
        var limit = within is { } w && w > Long ? w : Long;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            bool met;
            try { met = condition(); } catch (InvalidOperationException) { met = false; }
            if (met) return;
            if (clock.Elapsed > limit) break;
            await Task.Delay(15);
            if (between is not null) await between();
        }
        throw new TimeoutException($"Waited {limit.TotalSeconds:0} seconds for: {what ?? "the condition"}");
    }

    /// <summary>Until, with a message built only when the wait fails (such as the Activity so far).</summary>
    public static async Task Until(Func<bool> condition, Func<string> what, Func<Task>? between = null)
    {
        try { await Until(condition, (string?)null, null, between); }
        catch (TimeoutException) { throw new TimeoutException($"Waited {Long.TotalSeconds:0} seconds. {what()}"); }
    }
}

/// <summary>
/// Free ports for servers that tests start. Each port is handed out once, from below the range
/// Windows gives to outgoing connections (49152 and up): a port from that range can be taken by
/// another test or app between finding it and opening it.
/// </summary>
public static class TestPorts
{
    const int First = 20000, Count = 12000;
    static int _next = Random.Shared.Next(Count);

    public static int Free()
    {
        for (var i = 0; i < Count; i++)
        {
            var port = First + (int)((uint)Interlocked.Increment(ref _next) % Count);
            if (IsFree(port)) return port;
        }
        throw new InvalidOperationException($"No free port from {First} to {First + Count - 1}.");
    }

    static bool IsFree(int port)
    {
        var used = IPGlobalProperties.GetIPGlobalProperties();
        if (used.GetActiveTcpListeners().Concat(used.GetActiveUdpListeners()).Any(e => e.Port == port)) return false;
        try
        {
            using var tcp = new TcpListener(IPAddress.Loopback, port);   // Windows can also reserve ports nobody listens on
            tcp.Start();
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            return true;
        }
        catch (SocketException) { return false; }
    }
}

/// <summary>Reads files that a running host may be replacing at the same moment, like the text files for OBS.</summary>
public static class LiveFile
{
    /// <summary>The text, or null while there is no such file.</summary>
    public static string? Read(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100) { Thread.Sleep(20); }
        }
    }
}

public static class FakeServerSockets
{
    /// <summary>
    /// Sends one text message. Some messages (a refused login, "move to another server") make Cuetra hang up
    /// at once, sometimes before this send has returned. The message arrived, so that is not an error; a
    /// message that did not arrive shows up in what the test waits for next.
    /// </summary>
    public static async Task SendTextAsync(this WebSocket ws, string text)
    {
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None); }
        catch (WebSocketException) when (ws.State is WebSocketState.Aborted or WebSocketState.Closed) { }
    }
}

/// <summary>A chat connection that records what recipes send instead of talking to a platform.</summary>
public sealed class FakeConnection(string platform = "twitch") : IChatConnection
{
    public string Platform { get; } = platform;
    public ConnectionStatus Status { get; } = new(platform, ConnectionState.Connected, "fake", "chan", "bot");
    public event Action<ConnectionStatus>? StatusChanged { add { } remove { } }
    public List<(string Channel, string Text, string? ReplyTo)> Sent { get; } = new();

    public Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct)
    {
        lock (Sent) Sent.Add((channel, text, replyToMessageId));
        return Task.FromResult(SendResult.Success);
    }

    /// <summary>How the last message was asked to go out: bot or broadcaster, pinned or not.</summary>
    public SendOptions? LastOptions { get; private set; }

    /// <summary>The accounts a send comes from, for simulated lines. Null leaves them unknown.</summary>
    public string? BotName { get; set; }
    public string? BroadcasterName { get; set; }
    public string? SenderName(SendOptions options) => options.AsBot ? BotName : BroadcasterName;

    public Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, SendOptions options, CancellationToken ct)
    {
        LastOptions = options;
        lock (Sent) Sent.Add((channel, text, replyToMessageId));
        return Task.FromResult(new SendResult(true) { SentAs = options.AsBot ? "bot" : "broadcaster", MessageId = "m1", Pinned = options.Pin,
            PinnedUntil = options.PinSeconds is { } s ? DateTimeOffset.UtcNow.AddSeconds(s) : null });
    }
}

public static class Make
{
    public static Actor Viewer(string login, params string[] roles) => new("twitch", "id-" + login, login, char.ToUpperInvariant(login[0]) + login[1..], roles);

    public static ChatMessage Chat(string login, string text, params string[] roles) =>
        new(Guid.NewGuid().ToString("n"), "twitch", "chan", Viewer(login, roles), text, DateTimeOffset.UtcNow);

    public static ShowEvent ChatEvent(string login, string text, params string[] roles) => new()
    {
        Source = "twitch",
        Type = EventTypes.ChatMessage,
        Actor = Viewer(login, roles),
        Channel = "chan",
        Text = text,
    };

    public static Step Step(string kind, params (string Key, string Value)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    public static Recipe Command(string id, string command, params Step[] steps) => new()
    {
        Id = id,
        Name = id,
        Triggers = { new Trigger { Kind = TriggerKind.Command, Command = command } },
        Steps = steps.ToList(),
    };

    public static void WriteRecipe(UserDataPaths paths, string fileName, string json) =>
        File.WriteAllText(Path.Combine(paths.Recipes, fileName), json);

    /// <summary>Takes a recipe out of whatever file holds it, as if someone deleted it by hand.</summary>
    public static void RemoveRecipe(UserDataPaths paths, string id)
    {
        foreach (var f in Recipes.GroupFiles.RecipeFiles(paths.Recipes).ToList())
            if (File.ReadAllText(f).Contains($"\"{id}\"")) Recipes.GroupFiles.Remove(f, id);
    }

    public static bool HasActivity(ActivityLog log, string contains) =>
        log.Snapshot().Any(e => e.Message.Contains(contains, StringComparison.OrdinalIgnoreCase));
}
