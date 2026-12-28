using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Obs;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.PresentationTests;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// The whole loop without a window, the way the headless runner does it: a Twitch follow arrives
/// over EventSub, a recipe runs, OBS switches scene, and Activity and Run History say so. Twitch and
/// OBS are local fakes on real sockets.
/// </summary>
public class FollowToObsTests
{
    const string Follow = """
    { "metadata": { "message_type": "notification", "subscription_type": "channel.follow" },
      "payload": { "subscription": { "type": "channel.follow" }, "event": { "user_id": "77", "user_login": "alice", "user_name": "Alice", "broadcaster_user_login": "theredgear", "followed_at": "2026-12-23T20:00:00Z" } } }
    """;

    [Fact]
    public async Task A_follow_switches_the_OBS_scene_and_Activity_shows_it()
    {
        using var data = new TempUserData();
        foreach (var file in Directory.GetFiles(data.Paths.Recipes, "*.json")) File.Delete(file); // only this test's recipe
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        host.Runtime.Load([new Recipe
        {
            Id = "follow-cam", Name = "Follow cam",
            Triggers = [new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "channel.follow" }],
            Steps =
            [
                new Step { Kind = "obs.scene", Args = { ["scene"] = "Follow cam" } },
                new Step { Kind = "log", Args = { ["message"] = "Showed the follow cam for %user%" } },
            ],
        }]);

        // OBS, through the same client the runner uses.
        await using var obs = await FakeObs.StartAsync();
        await using var client = new ObsClient(host, new ConnectionProfile { Name = "Main", Port = obs.Port, Reconnect = false }, null);
        client.Start();
        await Until(() => client.IsConnected);

        // Twitch: signed in as the streamer, chat and EventSub on local fakes.
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        using var http = new HttpClient(new FakeTwitchHttp());
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, "https://helix.test/helix");
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is listening for")));

        // 1. A real follow: OBS is told to switch, the run succeeds, Activity names the recipe and the viewer.
        await eventSub.SendAsync(Follow);
        await Until(() => obs.Requests.Any(r => r.Type == "SetCurrentProgramScene"));
        await host.Runtime.DrainAsync();
        var sent = obs.Requests.Single(r => r.Type == "SetCurrentProgramScene");
        Assert.Equal("Follow cam", sent.Data.GetProperty("sceneName").GetString());
        var run = Assert.Single(host.Runtime.History.Recent(), r => r.RecipeId == "follow-cam");
        Assert.True(run.State == RunState.Completed, run.Error);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Showed the follow cam for Alice" && !e.Simulated);

        // 2. A simulated follow runs the recipe but sends nothing to OBS.
        var before = obs.Requests.Count(r => r.Type == "SetCurrentProgramScene");
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("bob"), Simulated = true });
        await host.Runtime.DrainAsync();
        Assert.Equal(before, obs.Requests.Count(r => r.Type == "SetCurrentProgramScene"));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Showed the follow cam for Bob" && e.Simulated);

        // 3. OBS goes away: the next follow fails the run with what to do, naming the recipe.
        await obs.DisposeAsync();
        await Until(() => !client.IsConnected);
        await eventSub.SendAsync(Follow.Replace("\"alice\"", "\"carol\"").Replace("\"Alice\"", "\"Carol\""));
        await Until(() => host.Runtime.History.Recent().Count(r => r.RecipeId == "follow-cam" && r.State is RunState.Completed or RunState.Failed) == 3);
        await host.Runtime.DrainAsync();
        var failed = host.Runtime.History.Recent().Where(r => r.RecipeId == "follow-cam").First(r => r.State == RunState.Failed);
        Assert.Contains("Connections > OBS Studio", failed.Error);
        Assert.Contains(host.Activity.Snapshot(), e => e.Level == Cuetra.Core.Activity.ActivityLevel.Error
            && e.Message.StartsWith("Follow cam failed:") && e.Message.Contains("not connected"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message == "Showed the follow cam for Carol");
    }

    [Fact]
    public async Task A_follow_Twitch_sends_twice_moves_a_goal_once_and_the_goal_says_what_works()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var id = host.Goals.Save(new Cuetra.Core.Goals.GoalDefinition { Name = "Follows", Type = Cuetra.Core.Goals.GoalType.Followers, Target = 10 });
        string Twitch() => host.Goals.Get(id)!.Sources.Single(s => s.Platform == "twitch").Status.Text;
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        using var http = new HttpClient(new FakeTwitchHttp());
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, "https://helix.test/helix");
        Assert.Contains("Sign in with Twitch", Twitch());
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is listening for")));
        Assert.Equal("New followers count.", Twitch());

        var ids = new ConcurrentQueue<string>();
        host.Bus.Subscribe("test", (ev, _) => { if (ev.Type == "channel.follow") ids.Enqueue(ev.Id); return Task.CompletedTask; });
        string From(string message, string who) => Follow.Replace("\"message_type\": \"notification\"", $"\"message_type\": \"notification\", \"message_id\": \"{message}\"").Replace("\"77\"", $"\"{who}\"");
        await eventSub.SendAsync(From("m1", "77"));
        await eventSub.SendAsync(From("m1", "77"));   // Twitch says it may send one again
        await eventSub.SendAsync(From("m2", "77"));   // unfollowed and followed again
        await eventSub.SendAsync(From("m3", "78"));
        await Until(() => ids.Count == 4);
        await Until(() => host.Goals.Get(id)!.Value == 2);
        Assert.Equal(new[] { "m1", "m1", "m2", "m3" }, ids);
        await Task.Delay(100);
        Assert.Equal(2, host.Goals.Get(id)!.Value);
    }

    [Fact]
    public async Task The_runner_picks_up_the_saved_default_OBS_connection()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        Assert.Null(ObsClient.FromSaved(host)); // nothing saved yet

        var main = new ConnectionProfile { Name = "Main", Port = 4455 };
        var stream = new ConnectionProfile { Name = "Stream PC", Host = "192.168.1.20", Port = 4455 };
        Cuetra.Core.Storage.AtomicFile.WriteJson(Path.Combine(data.Paths.Connections, "obs.json"), new { Default = stream.Id, Connections = new[] { main, stream } });
        host.Secrets.Save($"obs-{stream.Id}", "pw");
        var client = ObsClient.FromSaved(host);
        Assert.Equal("Stream PC", client!.Profile.Name);

        File.WriteAllText(Path.Combine(data.Paths.Connections, "obs.json"), "{ not json");
        Assert.Null(ObsClient.FromSaved(host));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Cannot read Connections/obs.json"));
    }

    /// <summary>Validate says the token is fine; Helix accepts subscriptions and knows no streams or users.</summary>
    sealed class FakeTwitchHttp : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var json = path.EndsWith("/validate")
                ? $$"""{ "login": "theredgear", "user_id": "1", "expires_in": 3600, "scopes": {{JsonSerializer.Serialize(TwitchIntegration.ScopesFor(TwitchRole.Streamer))}} }"""
                : """{ "data": [] }""";
            var code = request.Method == HttpMethod.Post ? HttpStatusCode.Accepted : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>
    /// A small OBS WebSocket v5 server: hello without a password, accepts Identify, answers every
    /// request with success and remembers it. Disposing it closes the socket like quitting OBS.
    /// </summary>
    sealed class FakeObs : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        public int Port { get; private set; }
        public ConcurrentQueue<(string Type, JsonElement Data)> Requests { get; } = new();

        public static Task<FakeObs> StartAsync()
        {
            var s = new FakeObs();
            s.Port = TestPorts.Free();
            s._listener.Prefixes.Add($"http://127.0.0.1:{s.Port}/");
            s._listener.Start();
            _ = s.ServeAsync();
            return Task.FromResult(s);
        }

        async Task ServeAsync()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                using var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                var ct = _stop.Token;
                Task Send(object frame) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct);
                await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5.0", obsStudioVersion = "31.0.0", rpcVersion = 1 } });
                var buffer = new byte[65536];
                while (!ct.IsCancellationRequested)
                {
                    var part = await ws.ReceiveAsync(buffer, ct);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    var frame = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, part.Count));
                    var op = frame.GetProperty("op").GetInt32();
                    if (op == 1) { await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } }); continue; }
                    if (op != 6) continue;
                    var d = frame.GetProperty("d");
                    var type = d.GetProperty("requestType").GetString()!;
                    Requests.Enqueue((type, d.TryGetProperty("requestData", out var rd) ? rd.Clone() : default));
                    object data = type == "GetCurrentProgramScene" ? new { currentProgramSceneName = "Main" } : new { };
                    await Send(new { op = 7, d = new { requestType = type, requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = data } });
                }
            }
            catch (Exception) { }
        }

        public ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }
}
