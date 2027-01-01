using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Raid Start and Raid Cancelled: Twitch tells apps about neither, so Cuetra fires them when its own
/// Start raid and Cancel raid go through. Tested against a local Twitch (Helix over HTTP, EventSub over
/// a WebSocket, both real sockets).
/// </summary>
public class TwitchRaidTests
{
    [Fact]
    public async Task Start_raid_and_Cancel_raid_fire_Raid_Start_and_Raid_Cancelled_with_who_it_was_for()
    {
        using var data = new TempUserData();
        foreach (var file in Directory.GetFiles(data.Paths.Recipes, "*.json")) File.Delete(file);
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        Trigger On(string type) => new() { Kind = TriggerKind.Event, Source = "twitch", Type = type };
        Step Log(string message) => new() { Kind = "log", Args = { ["message"] = message } };
        host.Runtime.Load([
            new Recipe { Id = "started", Name = "Raid started", Triggers = { On("raid.start") },
                Steps = { Log("START %raidUser% %raidUserName% %raidUserId% %viewers% %raidUserProfileImageURL% %raidUserProfileImageEscaped% by %broadcastUserName% user %user%") } },
            new Recipe { Id = "cancelled", Name = "Raid cancelled", Triggers = { On("raid.cancelled") },
                Steps = { Log("CANCEL [%raidUser%] [%raidUserId%]") } },
            new Recipe { Id = "go", Name = "Go raid", Steps = { new Step { Kind = "twitch.raid", Args = { ["channel"] = "@Ava" } } } },
            new Recipe { Id = "stop", Name = "Stop raid", Steps = { new Step { Kind = "twitch.raid-cancel" } } },
        ]);
        string[] Lines(string start) => host.Activity.Snapshot().Select(e => e.Message).Where(m => m.Contains(start)).ToArray();

        await using var helix = RaidHelix.Start();
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        using var http = new HttpClient(new LocalTwitch(TwitchIntegration.ScopesFor(TwitchRole.Streamer).ToList()));
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, helix.Base);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is listening for")));

        // Start raid: Twitch takes it, and Raid Start fires with the channel, its picture and the viewers going along.
        var go = await host.Runtime.RunAsync("go");
        Assert.True(go.Success, go.Error);
        Assert.Contains(helix.Calls, c => c == "POST raids?from_broadcaster_id=1&to_broadcaster_id=111");
        await Until(() => Lines("START").Length == 1);
        Assert.Equal("START Ava ava 111 42 https://img/ava.png https%3A%2F%2Fimg%2Fava.png by theredgear user Ava", Lines("START")[0]);

        // Cancel raid: Raid Cancelled says who the raid was for.
        var stop = await host.Runtime.RunAsync("stop");
        Assert.True(stop.Success, stop.Error);
        await Until(() => Lines("CANCEL").Length == 1);
        Assert.Equal("CANCEL [Ava] [111]", Lines("CANCEL")[0]);

        // Nothing left to cancel: Twitch refuses, the step says so, and Raid Cancelled does not fire.
        var nothing = await host.Runtime.RunAsync("stop");
        Assert.False(nothing.Success);
        Assert.Contains("pending raid", nothing.Error);
        await host.Runtime.DrainAsync();
        Assert.Single(Lines("CANCEL"));

        // Once the raid goes out (EventSub's channel.raid), a later cancel is not for it, so it names nobody.
        Assert.True((await host.Runtime.RunAsync("go")).Success);
        await Until(() => Lines("START").Length == 2);
        await eventSub.SendAsync("""
        { "metadata": { "message_type": "notification", "subscription_type": "channel.raid" },
          "payload": { "event": { "from_broadcaster_user_id": "1", "from_broadcaster_user_login": "theredgear", "from_broadcaster_user_name": "TheRedGear",
                                  "to_broadcaster_user_id": "111", "to_broadcaster_user_login": "ava", "to_broadcaster_user_name": "Ava", "viewers": 42 } } }
        """);
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.StartsWith("raid.send")));
        helix.Pending = true;   // a new raid started on Twitch's own site, which Twitch does not tell apps about
        Assert.True((await host.Runtime.RunAsync("stop")).Success);
        await Until(() => Lines("CANCEL").Length == 2);
        Assert.Equal("CANCEL [] []", Lines("CANCEL")[1]);

        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Level == ActivityLevel.Error && !e.Message.Contains("Stop raid"));
    }

    [Fact]
    public async Task A_raid_Twitch_refuses_fires_nothing()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var helix = RaidHelix.Start();
        helix.Refuse = true;
        var account = new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchApi.Scopes] };
        var fired = new ConcurrentQueue<string>();
        var api = new TwitchApi(new HttpClient(), helix.Base, () => "test", (_, _) => Task.FromResult(account)) { RaidChanged = e => fired.Enqueue(e.Type) };

        var refused = await Assert.ThrowsAsync<StepException>(() => api.RunAsync("twitch.raid", new() { ["channel"] = "ava" }, CancellationToken.None));
        Assert.Contains("already being raided", refused.Message);
        Assert.Empty(fired);

        // Offline: the raid still counts, with 0 viewers, rather than failing after Twitch took it.
        helix.Refuse = false;
        helix.Live = false;
        await api.RunAsync("twitch.raid", new() { ["channel"] = "ava" }, CancellationToken.None);
        Assert.Equal(["raid.start"], fired);
    }

    /// <summary>A local Helix with just what raids need: the channel, your stream, and the raid itself.</summary>
    sealed class RaidHelix : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly object _gate = new();
        public string Base { get; private set; } = "";
        public bool Pending;
        public bool Refuse;
        public bool Live = true;
        public ConcurrentQueue<string> Calls { get; } = new();

        public static RaidHelix Start()
        {
            var h = new RaidHelix();
            var port = TestPorts.Free();
            h._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            h._listener.Start();
            h.Base = $"http://127.0.0.1:{port}/helix";
            _ = h.LoopAsync();
            return h;
        }

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await _listener.GetContextAsync(); } catch { return; }
                var path = c.Request.Url!.PathAndQuery.Replace("/helix/", "");
                Calls.Enqueue($"{c.Request.HttpMethod} {path}");
                var (status, reply) = Answer(c.Request.HttpMethod, path);
                var bytes = Encoding.UTF8.GetBytes(reply);
                c.Response.StatusCode = status;
                c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(bytes);
                c.Response.Close();
            }
        }

        (int, string) Answer(string method, string path)
        {
            lock (_gate)
            {
                if (method == "POST" && path.StartsWith("eventsub/subscriptions")) return (202, "{}");
                if (method == "GET" && path == "users?login=ava")
                    return (200, """{ "data": [ { "id": "111", "login": "ava", "display_name": "Ava", "profile_image_url": "https://img/ava.png" } ] }""");
                if (method == "GET" && path == "streams?user_id=1")
                    return (200, Live ? """{ "data": [ { "viewer_count": 42 } ] }""" : """{ "data": [] }""");
                if (method == "POST" && path.StartsWith("raids?"))
                {
                    if (Refuse) return (409, """{ "error": "Conflict", "status": 409, "message": "The channel is already being raided." }""");
                    Pending = true;
                    return (200, $$"""{ "data": [ { "created_at": "{{DateTimeOffset.UtcNow:o}}", "is_mature": false } ] }""");
                }
                if (method == "DELETE" && path.StartsWith("raids?"))
                {
                    if (!Pending) return (404, """{ "error": "Not Found", "status": 404, "message": "The broadcaster doesn't have a pending raid to cancel." }""");
                    Pending = false;
                    return (204, "");
                }
                return (200, """{ "data": [] }""");
            }
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Answers Twitch's token check here, and sends Helix calls over the socket to the local Helix.</summary>
    sealed class LocalTwitch(IReadOnlyList<string> scopes) : DelegatingHandler(new HttpClientHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host != "127.0.0.1")
            {
                var json = request.RequestUri.AbsolutePath.EndsWith("/validate")
                    ? $$"""{ "login": "theredgear", "user_id": "1", "expires_in": 3600, "scopes": {{JsonSerializer.Serialize(scopes)}} }"""
                    : """{ "data": [] }""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            return base.SendAsync(request, ct);
        }
    }

    static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("waited too long");
            await Task.Delay(25);
        }
    }
}
