using Cuetra.Core.Net;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Kick;

namespace Cuetra.Core.Tests;

/// <summary>
/// Kick against local fakes: kick.com's channel lookup and chat feed key, a websocket that speaks
/// the chat feed's protocol, and Kick's sign-in and public API.
/// </summary>
public class KickTests : IAsyncLifetime
{
    /// <summary>kick.com, web.kick.com, id.kick.com and api.kick.com, the parts Cuetra uses.</summary>
    sealed class FakeKickWeb : HttpMessageHandler
    {
        public string FeedKey = "key-new";
        public bool FeedDown;
        public string ValidToken = "token-1";
        public int Renewals, FeedAsks;
        public Dictionary<string, string>? LastTokenForm;
        /// <summary>The client secret the app on file has: Kick refuses any other.</summary>
        public string Secret = "shh";
        public readonly ConcurrentQueue<JsonNode> Sent = new();
        public readonly ConcurrentQueue<string> Calls = new();
        public Func<string, string>? OnSend;   // text -> message id, and the feed echoes it

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            switch (url.Host)
            {
                case "web.test":
                    Interlocked.Increment(ref FeedAsks);
                    if (FeedDown) return Json(500, new { message = "busy" });
                    Assert.Contains("Mozilla/5.0", request.Headers.UserAgent.ToString());
                    Assert.Equal("pusher", JsonNode.Parse(body)!["capabilities"]!["accepted_providers"]![0]!["provider"]!.GetValue<string>());
                    return Json(200, new { data = new { connections = new[] { new { provider = "pusher", credentials = new { app_key = FeedKey, cluster = "us2" } } } } });
                case "site.test":
                    if (url.AbsolutePath == "/emotes/gear-stream")
                        return Json(200, new object[]
                        {
                            new { id = 5, slug = "gear-stream", emotes = new[] { new { id = 900001, name = "gearHype" } } },
                            new { name = "Global", id = "Global", emotes = new[] { new { id = 37226, name = "KEKW" } } },
                        });
                    return url.AbsolutePath == "/api/v2/channels/gear-stream"
                        ? Json(200, new { id = 5, user_id = 42, slug = "gear-stream", chatroom = new { id = 777 } })
                        : Json(404, new { message = "Not found" });
                case "id.test":
                {
                    var form = body.Split('&').Select(p => p.Split('=')).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
                    LastTokenForm = form;
                    if (form["grant_type"] == "authorization_code" && form["code"] == "good-code" && form["client_secret"] == Secret)
                        return Json(200, new { access_token = ValidToken, refresh_token = "refresh-1", expires_in = 3600 });
                    if (form["grant_type"] == "refresh_token" && form["refresh_token"] == "refresh-1")
                    {
                        Renewals++;
                        ValidToken = "token-" + (Renewals + 1);
                        return Json(200, new { access_token = ValidToken, refresh_token = "refresh-1", expires_in = 3600 });
                    }
                    return Json(400, new { error = "invalid_grant" });
                }
                case "api.test":
                    if (request.Headers.Authorization?.Parameter != ValidToken) return Json(401, new { message = "Unauthorized" });
                    Calls.Enqueue($"{request.Method} {url.PathAndQuery} {body}");
                    if (url.AbsolutePath == "/public/v1/users")
                    {
                        var id = Query(url, "id");
                        object[] users = id switch
                        {
                            "" or "42" => [User(42, "GearStream")],
                            "7" => [User(7, "Robo_Fan")],
                            "8" => [User(8, "Lurker")],
                            "9" => [new { user_id = 9, name = "NoPic", profile_picture = "", email = "secret@example.com" }],
                            _ => [],
                        };
                        return Json(200, new { data = users });
                    }
                    if (url.AbsolutePath == "/public/v1/moderation/bans" || url.AbsolutePath.StartsWith("/public/v1/chat/")) return Json(200, new { message = "OK", data = new { } });
                    if (url.AbsolutePath == "/public/v1/channels" && request.Method.Method == "PATCH") return new HttpResponseMessage(HttpStatusCode.NoContent);
                    if (url.AbsolutePath == "/public/v1/channels")
                    {
                        var slug = Query(url, "slug");
                        var broadcaster = Query(url, "broadcaster_user_id");
                        object[] channels =
                            slug == "lurker" || broadcaster == "8" ? [Channel(8, "lurker", "Lurking", "Just hanging around", "Just Chatting", 3, false, 0)]
                            : slug == "robo-fan" || broadcaster == "7" ? [Channel(7, "robo-fan", "Fan cam", "I like robots", "Slots", 22, true, 4)]
                            : slug == "nopic" || broadcaster == "9" ? [Channel(9, "nopic", "Quiet", "", "Just Chatting", 3, false, 0)]
                            : slug.Length > 0 && slug != "gear-stream" ? []
                            : broadcaster.Length > 0 && broadcaster != "42" ? []
                            : [Channel(42, "gear-stream", "Robots all day", "Building Cuetra", "Just Chatting", 3, true, 67)];
                        return Json(200, new { data = channels });
                    }
                    if (url.AbsolutePath == "/public/v2/categories")
                        return Json(200, new { data = new[] { new { id = 15, name = "Just Chatting Extra" }, new { id = 3, name = "Just Chatting" } }, pagination = new { next_cursor = "" } });
                    if (url.AbsolutePath == "/public/v1/chat")
                    {
                        var sent = JsonNode.Parse(body)!;
                        Sent.Enqueue(sent);
                        var id = OnSend?.Invoke(sent["content"]!.GetValue<string>()) ?? "m-sent";
                        return Json(200, new { data = new { is_sent = true, message_id = id } });
                    }
                    break;
            }
            return Json(404, new { message = "no such thing" });
        }

        static HttpResponseMessage Json(int status, object body) =>
            new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

        static string Query(Uri url, string key)
        {
            foreach (var part in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var i = part.IndexOf('=');
                var k = Uri.UnescapeDataString(i < 0 ? part : part[..i]);
                if (k.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return i < 0 ? "" : Uri.UnescapeDataString(part[(i + 1)..].Replace('+', ' '));
            }
            return "";
        }

        static object User(long id, string name) =>
            new { user_id = id, name, profile_picture = $"https://kick.test/{id}.png", email = "secret@example.com" };

        static object Channel(long id, string slug, string title, string desc, string cat, int catId, bool live, int viewers) => new
        {
            broadcaster_user_id = id,
            slug,
            stream_title = title,
            channel_description = desc,
            banner_picture = "https://kick.test/banner.png",
            category = new { id = catId, name = cat },
            stream = new { is_live = live, viewer_count = viewers, start_time = "2026-12-27T12:00:00Z", language = "en", custom_tags = new[] { "robots" }, key = "stream-secret" },
            active_subscribers_count = 12,
        };
    }

    /// <summary>A chat feed server: only the current key gets in, the rest are refused with 4001 like Pusher does.</summary>
    sealed class FakeFeed : IDisposable
    {
        readonly HttpListener _server = new();
        readonly CancellationTokenSource _stop = new();
        readonly ConcurrentQueue<string> _toSend = new();
        public readonly int Port;
        public string Key = "key-new";
        public readonly ConcurrentQueue<string> Subscribed = new();
        public readonly ConcurrentQueue<string> Refused = new();
        public volatile WebSocket? Current;

        public FakeFeed()
        {
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); Port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            _server.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _server.Start();
            _ = Task.Run(AcceptAsync);
        }

        async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _server.GetContextAsync(); } catch { return; }
                _ = Task.Run(() => ServeAsync(context));
            }
        }

        async Task ServeAsync(HttpListenerContext context)
        {
            var key = context.Request.Url!.AbsolutePath.Split('/').Last();
            using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var ct = _stop.Token;
            if (key != Key)
            {
                Refused.Enqueue(key);
                await Send(ws, new { @event = "pusher:error", data = new { code = 4001, message = $"App key {key} not in this cluster. Did you forget to specify the cluster?" } }, ct);
                await ws.CloseAsync((WebSocketCloseStatus)4001, "App key not in this cluster", ct);
                return;
            }
            await Send(ws, new { @event = "pusher:connection_established", data = JsonSerializer.Serialize(new { socket_id = "1.2", activity_timeout = 120 }) }, ct);
            var buffer = new byte[8192];
            var pump = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    while (Current == ws && _toSend.TryDequeue(out var frame)) await ws.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, true, ct);
                    await Task.Delay(5, ct);
                }
            }, ct);
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buffer, ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    var frame = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, r.Count))!;
                    var ev = frame["event"]!.GetValue<string>();
                    if (ev == "pusher:subscribe")
                    {
                        var channel = frame["data"]!["channel"]!.GetValue<string>();
                        Subscribed.Enqueue(channel);
                        Current = ws;
                        await Send(ws, new { @event = "pusher_internal:subscription_succeeded", channel, data = "{}" }, ct);
                    }
                    else if (ev == "pusher:ping") await Send(ws, new { @event = "pusher:pong", data = "{}" }, ct);
                }
            }
            catch (Exception) { }
            if (Current == ws) Current = null;
        }

        /// <summary>A chat message on the chat room's channel, data as a JSON string like Pusher sends it.</summary>
        public void Chat(string id, long userId, string name, string text, params string[] badges)
        {
            var data = new
            {
                id, chatroom_id = 777, content = text, type = "message", created_at = DateTimeOffset.UtcNow.ToString("o"),
                sender = new { id = userId, username = name, slug = name.ToLowerInvariant().Replace('_', '-'), identity = new { color = "#FF0000", badges = badges.Select(b => new { type = b, text = b }).ToArray() } },
            };
            _toSend.Enqueue(JsonSerializer.Serialize(new { @event = @"App\Events\ChatMessageEvent", channel = "chatrooms.777.v2", data = JsonSerializer.Serialize(data) }));
        }

        public async Task DropAsync()
        {
            if (Current is { } ws) await ws.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "bye", CancellationToken.None);
        }

        static Task Send(WebSocket ws, object frame, CancellationToken ct) =>
            ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true, ct);

        public void Dispose() { _stop.Cancel(); _server.Close(); }
    }

    TempUserData _data = null!;
    ShowHost _host = null!;
    FakeKickWeb _web = null!;
    FakeFeed _feed = null!;
    KickIntegration _kick = null!;
    readonly ConcurrentQueue<ChatMessage> _messages = new();

    public Task InitializeAsync()
    {
        _data = new TempUserData();
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _web = new FakeKickWeb();
        _feed = new FakeFeed();
        _kick = Make();
        _host.Chat.MessageReceived += m => _messages.Enqueue(m);
        return Task.CompletedTask;
    }

    KickIntegration Make()
    {
        var kick = new KickIntegration(_host, new HttpClient(_web), "https://web.test", "https://site.test", "https://api.test", "https://id.test");
        kick.Chat.FeedAddress = f => new Uri($"ws://127.0.0.1:{_feed.Port}/app/{f.Key}?protocol=7");
        kick.Chat.Backoff = _ => TimeSpan.FromMilliseconds(30);
        kick.Auth.Port = 0;
        kick.BuiltInApp = null;   // each test picks the app it signs in with
        return kick;
    }

    public async Task DisposeAsync()
    {
        await _kick.DisposeAsync();
        _feed.Dispose();
        await _host.DisposeAsync();
        _data.Dispose();
    }

    static async Task Until(Func<bool> condition, int seconds = 5)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) { if (DateTime.UtcNow > end) throw new TimeoutException("Condition not met in time."); await Task.Delay(10); }
    }

    async Task<(bool Ok, string Log)> RunStep(string kind, Dictionary<string, string> args)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        _host.Runtime.Load([new Recipe { Id = "kick-step", Name = "Kick step", Steps = [step, new Step { Kind = "log", Args = { ["message"] = "CAT=%kickCategory%/%kickCategoryId%" } }] }]);
        var result = await _host.Runtime.RunAsync("kick-step");
        return (result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }

    async Task SignInAsync()
    {
        _kick.SaveSettings(new KickSettings { Channel = "gear-stream", ClientId = "kick-client" });
        _kick.Auth.ClientSecret = "shh";
        var signIn = _kick.BeginSignIn();
        var state = Uri.UnescapeDataString(signIn.Url.Split("state=")[1].Split('&')[0]);
        var done = _kick.CompleteSignInAsync(signIn);
        using (var browser = new HttpClient()) await browser.GetStringAsync($"{signIn.RedirectUri}?code=good-code&state={state}");
        await done;
    }

    [Fact]
    public async Task Steps_moderate_and_change_the_channel_through_Kicks_official_API()
    {
        var (ok, log) = await RunStep("kick.ban", new() { ["user"] = "lurker" });
        Assert.False(ok);
        Assert.Contains("Sign in to Kick on Connections > Kick first", log);

        await SignInAsync();
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.State == ConnectionState.Connected);
        _feed.Chat("m9", 7, "Robo_Fan", "buy followers here", "subscriber");
        await Until(() => _messages.Any(m => m.Id == "m9"));

        // Someone seen in chat is found by their name; anyone else is looked up on Kick.
        (ok, log) = await RunStep("kick.timeout", new() { ["user"] = "@Robo_Fan", ["minutes"] = "15", ["reason"] = "spam" });
        Assert.True(ok, log);
        Assert.Contains("POST /public/v1/moderation/bans {\"broadcaster_user_id\":42,\"user_id\":7,\"duration\":15,\"reason\":\"spam\"}", _web.Calls);
        (ok, log) = await RunStep("kick.ban", new() { ["user"] = "Lurker" });
        Assert.True(ok, log);
        Assert.Contains("POST /public/v1/moderation/bans {\"broadcaster_user_id\":42,\"user_id\":8}", _web.Calls);
        (ok, log) = await RunStep("kick.unban", new() { ["user"] = "lurker" });
        Assert.True(ok, log);
        Assert.Contains("DELETE /public/v1/moderation/bans {\"broadcaster_user_id\":42,\"user_id\":8}", _web.Calls);
        (ok, log) = await RunStep("kick.ban", new() { ["user"] = "nobody-here" });
        Assert.False(ok);
        Assert.Contains("Kick has no user called nobody-here", log);

        (ok, log) = await RunStep("kick.timeout", new() { ["user"] = "lurker", ["minutes"] = "20000" });
        Assert.False(ok);
        Assert.Contains("1 to 10080 minutes", log);
        (ok, log) = await RunStep("kick.ban", new() { ["user"] = "lurker", ["reason"] = new string('r', 101) });
        Assert.False(ok);
        Assert.Contains("up to 100 characters", log);

        (ok, log) = await RunStep("kick.delete-message", new() { ["message"] = "m9" });
        Assert.True(ok, log);
        Assert.Contains(_web.Calls, c => c.StartsWith("DELETE /public/v1/chat/m9"));

        (ok, log) = await RunStep("kick.title", new() { ["title"] = "Robots all day" });
        Assert.True(ok, log);
        Assert.Contains("PATCH /public/v1/channels {\"stream_title\":\"Robots all day\"}", _web.Calls);
        (ok, log) = await RunStep("kick.category", new() { ["category"] = "just chatting" });   // the exact name wins over Kick's first result
        Assert.True(ok, log);
        Assert.Contains("PATCH /public/v1/channels {\"category_id\":3}", _web.Calls);
        Assert.Contains("CAT=Just Chatting/3", log);
        (ok, log) = await RunStep("kick.category", new() { ["category"] = "jc" });
        Assert.False(ok);
        Assert.Contains("at least 3 letters", log);
    }

    [Fact]
    public async Task Connecting_loads_the_channels_emotes_for_the_emote_list()
    {
        _kick.SaveSettings(new KickSettings { Channel = "gear-stream" });
        await _kick.ConnectAsync();
        await Until(() => _host.Look.Search("gear").Count > 0);
        var own = Assert.Single(_host.Look.Search("gearHype"));
        Assert.Equal(("Kick", true, "https://files.kick.com/emotes/900001/fullsize"), (own.Source, own.Channel, own.Url));
        Assert.False(_host.Look.Search("KEKW").Single().Channel);
    }

    [Fact]
    public async Task Connecting_and_disconnecting_Kick_chat_does_not_crash_the_viewer_poll()
    {
        _kick.SaveSettings(new KickSettings { Channel = "gear-stream" });
        for (var i = 0; i < 20; i++)
        {
            await _kick.ConnectAsync();
            await _kick.DisconnectAsync();
        }
    }

    [Fact]
    public async Task Chat_is_read_from_just_the_channel_name_with_no_sign_in()
    {
        await Assert.ThrowsAsync<KickException>(() => _kick.ConnectAsync());   // no channel yet: says what to do
        _kick.SaveSettings(new KickSettings { Channel = "https://kick.com/Gear_Stream" });
        Assert.Equal("gear-stream", _kick.Settings.Channel);
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.State == ConnectionState.ReadOnly);
        Assert.Equal("chatrooms.777.v2", Assert.Single(_feed.Subscribed));
        Assert.Contains("Sign in to let recipes send", _kick.Chat.Status.Detail);

        _feed.Chat("m1", 7, "Robo_Fan", "!hello there", "moderator", "subscriber");
        _feed.Chat("m1", 7, "Robo_Fan", "!hello there", "moderator", "subscriber");   // the same message twice counts once
        _feed.Chat("m2", 8, "Lurker", "hi");
        await Until(() => _messages.Count >= 2);
        await Task.Delay(50);
        var first = _messages.ToArray();
        Assert.Equal(2, first.Length);
        Assert.Equal(("kick", "gear-stream", "robo-fan", "Robo_Fan", "!hello there", "#FF0000"), (first[0].Platform, first[0].Channel, first[0].Author.Login, first[0].Author.DisplayName, first[0].Text, first[0].Color));
        Assert.Equal(new[] { Roles.Moderator, Roles.Subscriber }, first[0].Author.Roles);
        Assert.Empty(first[1].Author.Roles);

        var send = await _host.Chat.SendAsync("kick", "gear-stream", "hello");
        Assert.False(send.Ok);
        Assert.Contains("Sign in on Connections > Kick", send.Error);
        Assert.Contains("\"feedKey\": \"key-new\"", File.ReadAllText(Path.Combine(_host.Paths.Connections, "kick.json")));   // remembered for next time

        // The feed drops: Cuetra comes back on its own and keeps reading.
        await _feed.DropAsync();
        await Until(() => _feed.Subscribed.Count == 2 && _kick.Chat.Status.State == ConnectionState.ReadOnly);
        _feed.Chat("m3", 8, "Lurker", "still here");
        await Until(() => _messages.Any(m => m.Text == "still here"));
    }

    [Fact]
    public async Task A_new_feed_key_is_found_when_Kick_changes_it()
    {
        _web.FeedDown = true;   // can't ask Kick: the last key that worked is tried, and it is out of date
        _kick.Chat.LastFeed = new KickFeed("key-old", "us2");
        _kick.SaveSettings(new KickSettings { Channel = "gear-stream" });
        await _kick.ConnectAsync();
        // One read of the status: the next try can start between two reads and say Connecting.
        await Until(() => _feed.Refused.Contains("key-old")
            && _kick.Chat.Status is { State: ConnectionState.Failed } failed && failed.Detail.Contains("Kick changed its chat feed"));
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message.Contains("Using the last chat feed key that worked"));

        _web.FeedDown = false;   // Kick answers again with the new key
        await Until(() => _kick.Chat.Status.State == ConnectionState.ReadOnly);
        Assert.Equal("key-new", _kick.Chat.LastFeed.Key);

        // A channel that does not exist says so, by name.
        await _kick.DisconnectAsync();
        _kick.SaveSettings(new KickSettings { Channel = "nobody-here" });
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.Detail.Contains("Kick has no channel called nobody-here"));
    }

    [Fact]
    public async Task Signing_in_lets_recipes_send_and_Cuetra_knows_its_own_messages()
    {
        Assert.Throws<KickException>(() => _kick.BeginSignIn());   // no app yet
        _kick.SaveSettings(new KickSettings { Channel = "", ClientId = "kick-client" });
        _kick.Auth.ClientSecret = "shh";
        var signIn = _kick.BeginSignIn();
        Assert.StartsWith("https://id.test/oauth/authorize?client_id=kick-client&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A", signIn.Url);
        Assert.Contains("code_challenge_method=S256", signIn.Url);
        Assert.Contains("chat%3Awrite", signIn.Url);
        var state = Uri.UnescapeDataString(signIn.Url.Split("state=")[1].Split('&')[0]);
        var done = _kick.CompleteSignInAsync(signIn);
        using (var browser = new HttpClient())
            Assert.Contains("Signed in to Kick", await browser.GetStringAsync($"{signIn.RedirectUri}?code=good-code&state={state}"));
        await done;
        Assert.Equal(("42", "GearStream", "gear-stream", "42"), (_kick.Account!.UserId, _kick.Account.Name, _kick.Account.Slug, _kick.Account.BroadcasterId));
        Assert.Matches("^[A-Za-z0-9_-]{43,128}$", _web.LastTokenForm!["code_verifier"]);
        var file = File.ReadAllText(Path.Combine(_host.Paths.Connections, "kick.json"));
        Assert.DoesNotContain("token-1", file);
        Assert.DoesNotContain("shh", file);

        // With no channel typed in, the signed-in channel is read.
        _kick.Chat.Sender = () => _kick.Account;
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.State == ConnectionState.Connected);
        Assert.Contains("as GearStream", _kick.Chat.Status.Detail);

        // Kick shows the sent message in chat too: Cuetra marks it as its own so it starts no recipes.
        _web.OnSend = text => { _feed.Chat("echo-1", 42, "GearStream", text, "broadcaster"); return "echo-1"; };
        _web.ValidToken = "token-later";   // Kick stopped taking the old sign-in early: renewed once, then sent
        var result = await _host.Chat.SendAsync("kick", "gear-stream", "Welcome in!");
        Assert.True(result.Ok, result.Error);
        Assert.Equal(1, _web.Renewals);
        var sent = Assert.Single(_web.Sent);
        Assert.Equal((42, "Welcome in!", "user"), (sent["broadcaster_user_id"]!.GetValue<long>(), sent["content"]!.GetValue<string>(), sent["type"]!.GetValue<string>()));
        await Until(() => _messages.Any(m => m.Text == "Welcome in!"));
        var echo = _messages.Single(m => m.Text == "Welcome in!");
        Assert.True(echo.IsSelf);
        Assert.Contains(Roles.Broadcaster, echo.Author.Roles);

        var tooLong = await _host.Chat.SendAsync("kick", "gear-stream", new string('a', 501));
        Assert.Contains("500 characters at most", tooLong.Error);

        _kick.SignOut();
        await Until(() => _kick.Chat.Status.State == ConnectionState.ReadOnly);
        Assert.Null(_kick.Auth.LoadAccount());   // signed out: nothing left in SecretStore
    }

    async Task<KickSignIn> BrowserSignInAsync()
    {
        var signIn = _kick.BeginSignIn();
        var state = Uri.UnescapeDataString(signIn.Url.Split("state=")[1].Split('&')[0]);
        var done = _kick.CompleteSignInAsync(signIn);
        using (var browser = new HttpClient()) await browser.GetStringAsync($"{signIn.RedirectUri}?code=good-code&state={state}");
        await done;
        return signIn;
    }

    [Fact]
    public async Task Sign_in_needs_no_app_of_your_own_when_Cuetra_has_one_built_in()
    {
        // No built-in app and none of your own: says so plainly instead of pretending.
        Assert.Contains("not set up in this build", Assert.Throws<KickException>(() => _kick.BeginSignIn()).Message);
        Assert.False(_kick.HasApp);

        _kick.BuiltInApp = new OAuthApp("cuetra-kick", "built-in-secret", true);
        _web.Secret = "built-in-secret";
        Assert.True(_kick.HasApp);
        var signIn = await BrowserSignInAsync();
        Assert.StartsWith("https://id.test/oauth/authorize?client_id=cuetra-kick&", signIn.Url);
        Assert.Contains("code_challenge_method=S256", signIn.Url);
        Assert.Equal(("cuetra-kick", "built-in-secret"), (_web.LastTokenForm!["client_id"], _web.LastTokenForm["client_secret"]));
        Assert.Equal("GearStream", _kick.Account!.Name);
        Assert.Equal("cuetra-kick", _kick.Account.ClientId);
        Assert.DoesNotContain("built-in-secret", File.Exists(Path.Combine(_host.Paths.Connections, "kick.json")) ? File.ReadAllText(Path.Combine(_host.Paths.Connections, "kick.json")) : "");

        // A renewal goes through the same built-in app, also after a restart.
        var account = _kick.Auth.LoadAccount()!;
        account.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        _kick.Auth.SaveAccount(account);
        await using var again = Make();
        again.BuiltInApp = _kick.BuiltInApp;
        var (ok, log) = await RunWith(again, "kick.title", new() { ["title"] = "New title" });
        Assert.True(ok, log);
        Assert.Equal(("refresh_token", "cuetra-kick", "built-in-secret"), (_web.LastTokenForm!["grant_type"], _web.LastTokenForm["client_id"], _web.LastTokenForm["client_secret"]));
    }

    async Task<(bool Ok, string Log)> RunWith(KickIntegration kick, string kind, Dictionary<string, string> args)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        _host.Runtime.Load([new Recipe { Id = "kick-step", Name = "Kick step", Steps = [step] }]);
        var result = await _host.Runtime.RunAsync("kick-step");
        return (result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task Your_own_app_under_Advanced_wins_and_a_sign_in_from_another_app_asks_to_sign_in_again()
    {
        _kick.BuiltInApp = new OAuthApp("cuetra-kick", "built-in-secret", true);
        _web.Secret = "built-in-secret";
        await BrowserSignInAsync();

        _kick.SaveSettings(new KickSettings { Channel = "gear-stream", ClientId = "my-kick-app" });
        Assert.Contains("client secret under Advanced", Assert.Throws<KickException>(() => _kick.BeginSignIn()).Message);   // Kick needs the secret too
        _kick.Auth.ClientSecret = "mine";
        Assert.StartsWith("https://id.test/oauth/authorize?client_id=my-kick-app&", _kick.BeginSignIn().Url);

        // The saved sign-in came from Cuetra's app, which is no longer the one set: renewing says to sign in again.
        var account = _kick.Auth.LoadAccount()!;
        account.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        _kick.Auth.SaveAccount(account);
        await using var again = Make();
        again.BuiltInApp = null;
        var (ok, log) = await RunWith(again, "kick.title", new() { ["title"] = "New title" });
        Assert.False(ok);
        Assert.Contains("different app than the one set now", log);
    }

    [Fact]
    public void The_built_in_Kick_app_is_complete_when_it_is_set()
    {
        if (KickApp.ClientId.Length == 0) { Assert.Null(KickApp.BuiltIn); return; }
        Assert.NotEmpty(KickApp.ClientSecret);   // Kick signs in only with both
        Assert.True(KickApp.BuiltIn!.BuiltIn);
    }

    [Fact]
    public async Task Chat_send_replies_to_the_Kick_message_that_started_the_recipe()
    {
        await SignInAsync();
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.State == ConnectionState.Connected);

        _host.Runtime.Load([new Recipe
        {
            Id = "kick-reply",
            Name = "Kick reply",
            Steps = { new Step { Kind = "chat.send", Args = { ["text"] = "hey there", ["reply"] = "true" } } },
        }]);
        var ev = new ShowEvent
        {
            Id = "m-reply",
            Source = "kick",
            Type = EventTypes.ChatMessage,
            Actor = new Actor("kick", "8", "lurker", "Lurker", Array.Empty<string>()),
            Channel = "gear-stream",
            Text = "hello bot",
        };
        var result = await _host.Runtime.RunAsync("kick-reply", null, ev);
        Assert.True(result.Success, result.Error);
        var sent = Assert.Single(_web.Sent);
        Assert.Equal("hey there", sent["content"]!.GetValue<string>());
        Assert.Equal("m-reply", sent["reply_to_message_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Look_up_steps_fill_variables_from_Kicks_official_API()
    {
        var (ok, log) = await RunLogged("kick.broadcaster", new(), "ME=%broadcastUser%/%broadcastUserName%/%broadcastUserId% pic=%broadcastUserProfileImage% desc=%broadcastDescription% title=%broadcastTitle% game=%broadcastGame% live=%isLive% viewers=%viewerCount% subs=%subscriberCount%");
        Assert.False(ok);
        Assert.Contains("Sign in to Kick on Connections > Kick first", log);

        await SignInAsync();
        (ok, log) = await RunLogged("kick.broadcaster", new(), "ME=%broadcastUser%/%broadcastUserName%/%broadcastUserId% pic=%broadcastUserProfileImage% desc=%broadcastDescription% title=%broadcastTitle% game=%broadcastGame% live=%isLive% viewers=%viewerCount% subs=%subscriberCount%");
        Assert.True(ok, log);
        Assert.Contains("ME=GearStream/gear-stream/42 pic=https://kick.test/42.png desc=Building Cuetra title=Robots all day game=Just Chatting live=true viewers=67 subs=12", log);
        Assert.DoesNotContain("secret@example.com", log);
        Assert.DoesNotContain("stream-secret", log);

        (ok, log) = await RunLogged("kick.user-info", new() { ["user"] = "Lurker" }, "U=%targetUser%/%targetUserName%/%targetUserId% pic=%targetProfileImage% desc=%targetDescription% title=%targetTitle% game=%targetGame%/%targetGameId% tags=%targetTags% skip=%targetNotChecked%");
        Assert.True(ok, log);
        Assert.Contains("U=Lurker/lurker/8 pic=https://kick.test/8.png desc=Just hanging around title=Lurking game=Just Chatting/3 tags=robots skip=following, moderator, VIP, subscription", log);

        (ok, log) = await RunLogged("kick.user-info", new() { ["user"] = "7", ["by"] = "id" }, "U=%targetUser%/%targetUserName%/%targetUserId%");
        Assert.True(ok, log);
        Assert.Contains("U=Robo_Fan/robo-fan/7", log);

        (ok, log) = await RunLogged("kick.user-info", new() { ["user"] = "nobody-here" }, "U=%targetUser%");
        Assert.False(ok);
        Assert.Contains("Kick has no user called nobody-here", log);

        (ok, log) = await RunLogged("kick.user-info", new() { ["user"] = "bob", ["by"] = "id" }, "U=%targetUser%");
        Assert.False(ok);
        Assert.Contains("Viewer must be a Kick user id", log);
        Assert.Contains("bob", log);

        (ok, log) = await RunLogged("kick.user-info", new() { ["user"] = "" }, "U=%targetUser%");
        Assert.False(ok);
        Assert.Contains("Viewer is empty", log);
    }

    [Fact]
    public async Task Get_profile_image_reads_Kick_and_keeps_going_when_there_is_none()
    {
        var (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "lurker", ["platform"] = "kick" }, "PIC=%profileImage%");
        Assert.False(ok);
        Assert.Contains("Kick", log, StringComparison.OrdinalIgnoreCase);

        await SignInAsync();
        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "lurker", ["platform"] = "kick" }, "PIC=%profileImage%");
        Assert.True(ok, log);
        Assert.Contains("PIC=https://kick.test/8.png", log);

        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "nobody-here", ["platform"] = "kick" }, "MISS=[%profileImage%]");
        Assert.True(ok, log);
        Assert.Contains("MISS=[]", log);

        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "nopic", ["platform"] = "kick" }, "BLANK=[%profileImage%]");
        Assert.True(ok, log);
        Assert.Contains("BLANK=[]", log);
    }

    [Fact]
    public async Task Random_viewers_come_from_people_who_have_chatted_never_you()
    {
        var (ok, log) = await RunLogged("kick.random-viewers", new() { ["count"] = "2" }, "R=%randomUserCount%:%randomUsers%");
        Assert.False(ok);
        Assert.Contains("connect Kick on Connections > Kick first", log);

        await SignInAsync();
        await _kick.ConnectAsync();
        await Until(() => _kick.Chat.Status.State == ConnectionState.Connected);
        _feed.Chat("m-you", 42, "GearStream", "host line", "broadcaster");
        _feed.Chat("m-a", 7, "Robo_Fan", "hi");
        _feed.Chat("m-b", 8, "Lurker", "yo");
        await Until(() => _kick.Chat.Chatters().Count >= 3);

        (ok, log) = await RunLogged("kick.random-viewers", new() { ["count"] = "10" }, "R=%randomUserCount%:%randomUsers% ids=%randomUserId0%,%randomUserId1%");
        Assert.True(ok, log);
        Assert.Contains("R=2:", log);
        Assert.Contains("Robo_Fan", log);
        Assert.Contains("Lurker", log);
        Assert.DoesNotContain("GearStream", log.Split('\n').First(l => l.StartsWith("R=")));

        (ok, log) = await RunLogged("kick.random-viewers", new() { ["count"] = "0" }, "R=%randomUserCount%");
        Assert.False(ok);
        Assert.Contains("How many must be from 1 to 100", log);
        (ok, log) = await RunLogged("kick.random-viewers", new() { ["count"] = "101" }, "R=%randomUserCount%");
        Assert.False(ok);
        Assert.Contains("How many must be from 1 to 100", log);
    }

    [Fact]
    public async Task Viewer_groups_work_for_a_Kick_viewer_on_the_run()
    {
        _host.Groups.Create("KickFans");
        var ev = new ShowEvent
        {
            Id = "m-group",
            Source = "kick",
            Type = EventTypes.ChatMessage,
            Actor = new Actor("kick", "7", "robo-fan", "Robo_Fan", Array.Empty<string>()),
            Channel = "gear-stream",
            Text = "hi",
        };
        _host.Runtime.Load([new Recipe
        {
            Id = "kick-group",
            Name = "Kick group",
            Steps =
            {
                new Step { Kind = "group.add", Args = { ["group"] = "KickFans" } },
                new Step { Kind = "group.if", Args = { ["group"] = "KickFans" }, Then = [new Step { Kind = "log", Args = { ["message"] = "IN" } }], Else = [new Step { Kind = "log", Args = { ["message"] = "OUT" } }] },
            },
        }]);
        var result = await _host.Runtime.RunAsync("kick-group", null, ev);
        Assert.True(result.Success, result.Error);
        Assert.Contains("IN", string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        var member = Assert.Single(_host.Groups.MembersOf("KickFans"));
        Assert.Equal(("kick", "7", "robo-fan"), (member.Platform, member.UserId, member.Login));

        _host.Runtime.Load([new Recipe
        {
            Id = "kick-group-out",
            Name = "Kick group out",
            Steps =
            {
                new Step { Kind = "group.remove", Args = { ["group"] = "KickFans" } },
                new Step { Kind = "group.if", Args = { ["group"] = "KickFans" }, Then = [new Step { Kind = "log", Args = { ["message"] = "STILL" } }], Else = [new Step { Kind = "log", Args = { ["message"] = "GONE" } }] },
            },
        }]);
        result = await _host.Runtime.RunAsync("kick-group-out", null, ev);
        Assert.True(result.Success, result.Error);
        Assert.Contains("GONE", string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Empty(_host.Groups.MembersOf("KickFans"));
    }

    [Fact]
    public async Task Signed_in_Kick_chat_publishes_the_viewer_count_for_the_Chat_header()
    {
        _kick.SaveSettings(new KickSettings { Channel = "gear-stream" });
        _kick.ViewerPoll = TimeSpan.FromMilliseconds(40);
        await SignInAsync();
        await _kick.ConnectAsync();
        await Until(() => _host.Header.View().KickViewers == "67");
        Assert.Equal("67", _host.Header.View().Watching);
        await _kick.DisconnectAsync();
    }

    async Task<(bool Ok, string Log)> RunLogged(string kind, Dictionary<string, string> args, string message)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        _host.Runtime.Load([new Recipe { Id = "kick-step", Name = "Kick step", Steps = [step, new Step { Kind = "log", Args = { ["message"] = message } }] }]);
        var result = await _host.Runtime.RunAsync("kick-step");
        return (result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }
}
