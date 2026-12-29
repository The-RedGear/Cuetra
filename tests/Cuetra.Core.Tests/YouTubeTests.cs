using Cuetra.Core.Net;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.YouTube;

namespace Cuetra.Core.Tests;

/// <summary>YouTube against a local fake that answers Google sign-in and the YouTube Data API the way they do.</summary>
public class YouTubeTests : IAsyncLifetime
{
    /// <summary>Google's token endpoint and the few YouTube Data API calls chat uses, with live chat you can feed.</summary>
    sealed class FakeYouTube : HttpMessageHandler
    {
        public string ValidToken = "token-1";
        public int Renewals;
        public bool Live, QuotaGone, HidesSubscribers;
        public int Viewers = 188;
        public readonly ConcurrentQueue<JsonObject> Chat = new();
        public readonly ConcurrentQueue<string> Sent = new();
        public readonly ConcurrentQueue<string> Bans = new();
        public readonly ConcurrentQueue<string> Updates = new();
        public readonly ConcurrentQueue<string> Deleted = new();
        public readonly ConcurrentQueue<string> Polls = new();
        public readonly ConcurrentQueue<string> PollEnds = new();
        public string? ActivePoll;
        public Dictionary<string, string>? LastTokenForm;
        int _sentIds, _pollIds;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (url.Host == "oauth.test")
            {
                var form = body.Split('&').Select(p => p.Split('=')).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
                LastTokenForm = form;
                if (form["grant_type"] == "authorization_code" && form["code"] == "good-code" && form.ContainsKey("code_verifier"))
                    return Json(200, new { access_token = ValidToken, refresh_token = "refresh-1", expires_in = 3600 });
                if (form["grant_type"] == "refresh_token" && form["refresh_token"] == "refresh-1")
                {
                    Renewals++;
                    ValidToken = "token-" + (Renewals + 1);
                    return Json(200, new { access_token = ValidToken, expires_in = 3600 });
                }
                return Json(400, new { error = "invalid_grant" });
            }
            if (request.Headers.Authorization?.Parameter != ValidToken) return Json(401, new { error = new { code = 401, message = "Invalid Credentials", errors = new[] { new { reason = "authError" } } } });
            if (QuotaGone) return Json(403, new { error = new { code = 403, message = "quota", errors = new[] { new { reason = "quotaExceeded" } } } });
            var path = url.AbsolutePath;
            if (path.EndsWith("/channels") && url.Query.Contains("part=statistics"))
                return Json(200, new { items = new[] { new { id = "UCme", statistics = new { subscriberCount = "12300", hiddenSubscriberCount = HidesSubscribers } } } });
            if (path.EndsWith("/channels"))
            {
                var id = Query(url, "id");
                var handle = Query(url, "forHandle").TrimStart('@');
                if (id == "UCabcdefghijklmnopqrstuv" || handle.Equals("ava", StringComparison.OrdinalIgnoreCase))
                    return Json(200, new { items = new[] { new { id = "UCabcdefghijklmnopqrstuv", snippet = new { title = "Ava", description = "hi", customUrl = "@ava", thumbnails = new { high = new { url = "https://yt.test/ava.jpg" } } } } } });
                if (id == "UCblankblankblankblankbl" || handle.Equals("blank", StringComparison.OrdinalIgnoreCase))
                    return Json(200, new { items = new[] { new { id = "UCblankblankblankblankbl", snippet = new { title = "Blank", description = "", customUrl = "@blank", thumbnails = new { } } } } });
                if (id.Length > 0 || handle.Length > 0) return Json(200, new { items = Array.Empty<object>() });
                return Json(200, new { items = new[] { new { id = "UCme", snippet = new { title = "Gear Stream", description = "Robots and gears", customUrl = "@gearstream", thumbnails = new { high = new { url = "https://yt.test/me.jpg" } } } } } });
            }
            if (path.EndsWith("/liveBroadcasts") && request.Method == HttpMethod.Put) { Updates.Enqueue(body); return Json(200, new { id = "b1" }); }
            if (path.EndsWith("/liveBroadcasts") && url.Query.Contains("id=b1"))
                return Json(200, new { items = new[] { new { id = "b1", snippet = new { title = "Building a robot", description = "Old words", scheduledStartTime = "2026-12-25T10:00:00Z", liveChatId = "chat-1" } } } });
            if (path.EndsWith("/liveBroadcasts"))
                return Live ? Json(200, new { items = new[] { new { id = "b1", snippet = new { title = "Building a robot", liveChatId = "chat-1" } } } }) : Json(200, new { items = Array.Empty<object>() });
            if (path.EndsWith("/videos"))
                return Json(200, new { items = new[] { new { liveStreamingDetails = new { concurrentViewers = Viewers.ToString() } } } });
            if (path.EndsWith("/liveChat/messages") && request.Method == HttpMethod.Get)
            {
                var items = new JsonArray();
                while (Chat.TryDequeue(out var item)) items.Add(item);
                return Json(200, new JsonObject { ["items"] = items, ["nextPageToken"] = "p" + Guid.NewGuid().ToString("n")[..4], ["pollingIntervalMillis"] = 10 });
            }
            if (path.EndsWith("/liveChat/messages/transition") && request.Method == HttpMethod.Post)
            {
                var pollId = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "id") is { Length: 2 } pair
                    ? Uri.UnescapeDataString(pair[1]) : "";
                if (ActivePoll != pollId) return Json(400, new { error = new { code = 400, message = "not active", status = "FAILED_PRECONDITION", errors = new[] { new { reason = "MODIFICATION_NOT_ALLOWED" } } } });
                PollEnds.Enqueue(pollId);
                ActivePoll = null;
                return Json(200, new { id = pollId, snippet = new { type = "pollEvent", pollDetails = new { status = "closed", metadata = new { questionText = "Snack?", options = new[] { new { optionText = "Pizza", tally = "3" }, new { optionText = "Tacos", tally = "1" } } } } } });
            }
            if (path.EndsWith("/liveChat/messages") && request.Method == HttpMethod.Post)
            {
                var snippet = JsonNode.Parse(body)!["snippet"]!;
                if (snippet["type"]?.GetValue<string>() == "pollEvent")
                {
                    if (ActivePoll is not null) return Json(400, new { error = new { code = 400, message = "Precondition check failed.", status = "FAILED_PRECONDITION", errors = new[] { new { reason = "ERROR_UNSPECIFIED" } } } });
                    Polls.Enqueue(body);
                    var pollId = "poll" + Interlocked.Increment(ref _pollIds);
                    ActivePoll = pollId;
                    return Json(200, new { id = pollId });
                }
                var text = snippet["textMessageDetails"]!["messageText"]!.GetValue<string>();
                Sent.Enqueue(text);
                var id = "sent" + Interlocked.Increment(ref _sentIds);
                Chat.Enqueue(Text(id, "UCme", "Gear Stream", text, owner: true));   // YouTube shows it in chat like any message
                return Json(200, new { id });
            }
            if (path.EndsWith("/liveChat/messages") && request.Method == HttpMethod.Delete) { Deleted.Enqueue(url.Query); return new HttpResponseMessage(HttpStatusCode.NoContent); }
            if (path.EndsWith("/liveChat/bans")) { Bans.Enqueue(body); return Json(200, new { id = "ban1" }); }
            return Json(404, new { error = new { code = 404, message = "no such thing" } });
        }

        static HttpResponseMessage Json(int status, object body) =>
            new((HttpStatusCode)status) { Content = new StringContent(body is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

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
    }

    static JsonObject Item(string id, string type, string channelId, string name, DateTimeOffset? at, JsonObject? details = null, string? detailsName = null, bool owner = false, bool mod = false, bool member = false)
    {
        var snippet = new JsonObject { ["type"] = type, ["publishedAt"] = (at ?? DateTimeOffset.UtcNow).ToString("o"), ["displayMessage"] = "" };
        if (details is not null) snippet[detailsName!] = details;
        return new JsonObject
        {
            ["id"] = id, ["snippet"] = snippet,
            ["authorDetails"] = new JsonObject { ["channelId"] = channelId, ["displayName"] = name, ["isChatOwner"] = owner, ["isChatModerator"] = mod, ["isChatSponsor"] = member },
        };
    }

    static JsonObject Text(string id, string channelId, string name, string text, DateTimeOffset? at = null, bool owner = false, bool mod = false, bool member = false) =>
        Item(id, "textMessageEvent", channelId, name, at, new JsonObject { ["messageText"] = text }, "textMessageDetails", owner, mod, member);

    readonly TempUserData _data = new();
    readonly FakeYouTube _fake = new();
    readonly ConcurrentQueue<ShowEvent> _events = new();
    ShowHost _host = null!;
    YouTubeIntegration _yt = null!;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _host.Bus.Subscribe("test", (ev, _) => { if (ev.Source == "youtube") _events.Enqueue(ev); return Task.CompletedTask; });
        _yt = new YouTubeIntegration(_host, new HttpClient(_fake), "https://yt.test/youtube/v3", "https://accounts.test/auth", "https://oauth.test/token");
        _yt.Chat.MinWait = TimeSpan.FromMilliseconds(20);
        _yt.Chat.OfflineCheck = TimeSpan.FromMilliseconds(40);
        _yt.Chat.ViewerPoll = TimeSpan.FromMilliseconds(40);
        _yt.BuiltInApp = null;   // each test picks the app it signs in with
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _yt.DisposeAsync();
        await _host.DisposeAsync();
        _data.Dispose();
    }

    async Task SignInAsync()
    {
        _yt.SaveSettings(new YouTubeSettings { ClientId = "client-1.apps.googleusercontent.com" });
        _yt.Auth.ClientSecret = "shh";
        _yt.Chat.MinWait = TimeSpan.FromMilliseconds(20);   // saving settings sets the real wait (10 s)
        var signIn = _yt.BeginSignIn();
        var state = Uri.UnescapeDataString(signIn.Url.Split("state=")[1].Split('&')[0]);
        var done = _yt.CompleteSignInAsync(signIn);
        using var browser = new HttpClient();
        var page = await browser.GetStringAsync($"{signIn.RedirectUri}?state={state}&code=good-code&scope=x");
        Assert.Contains("Signed in to YouTube", page);
        await done;
    }

    static async Task Until(Func<bool> condition, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) { if (DateTime.UtcNow > end) throw new TimeoutException("Condition not met in time."); await Task.Delay(10); }
    }

    [Fact]
    public async Task Signing_in_goes_through_the_browser_with_PKCE_and_keeps_the_sign_in_out_of_Connections()
    {
        Assert.Throws<YouTubeAuthException>(() => _yt.BeginSignIn());   // no Client ID yet: says what to do
        _yt.SaveSettings(new YouTubeSettings { ClientId = "client-1.apps.googleusercontent.com" });
        Assert.Equal(TimeSpan.FromSeconds(10), _yt.Chat.MinWait);

        // A browser coming back from an old attempt is turned away.
        var stale = _yt.BeginSignIn();
        Assert.StartsWith("https://accounts.test/auth?client_id=client-1.apps.googleusercontent.com&redirect_uri=http%3A%2F%2F127.0.0.1%3A", stale.Url);
        Assert.Contains("code_challenge_method=S256", stale.Url);
        Assert.Contains("youtube.force-ssl", stale.Url);
        var failing = _yt.CompleteSignInAsync(stale);
        using (var browser = new HttpClient())
        {
            var answer = await browser.GetAsync($"{stale.RedirectUri}?state=wrong&code=good-code");
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        }
        Assert.Contains("old or different attempt", (await Assert.ThrowsAsync<YouTubeAuthException>(() => failing)).Message);

        await SignInAsync();
        Assert.Equal(("UCme", "Gear Stream"), (_yt.Account!.ChannelId, _yt.Account.ChannelTitle));
        Assert.Equal("shh", _fake.LastTokenForm!["client_secret"]);
        Assert.Matches("^[A-Za-z0-9_-]{43,128}$", _fake.LastTokenForm["code_verifier"]);

        var connections = File.ReadAllText(Path.Combine(_host.Paths.Connections, "youtube.json"));
        Assert.DoesNotContain("token-1", connections);
        Assert.DoesNotContain("shh", connections);
        Assert.Equal("Gear Stream", new YouTubeIntegration(_host, new HttpClient(_fake)).Account!.ChannelTitle);   // kept in SecretStore
    }

    [Fact]
    public async Task A_follower_goal_can_show_the_subscriber_total_and_says_when_the_channel_hides_it()
    {
        var id = _host.Goals.Save(new Core.Goals.GoalDefinition
        {
            Name = "Subscribers", Type = Core.Goals.GoalType.Followers, Target = 15000, ChannelTotal = true,
            Parts = { new Core.Goals.GoalPart { Kind = Core.Goals.GoalKind.Followers, Platforms = ["youtube"] } },
        });
        Core.Goals.GoalSourceLine Line() => _host.Goals.Get(id)!.Sources.Single(s => s.Platform == "youtube");
        Assert.Contains("Sign in to YouTube", Line().Status.Text);
        await SignInAsync();
        await _host.Goals.RefreshTotalsAsync();
        Assert.Equal((12300m, true, "12,300 / 15,000 followers"), (_host.Goals.Get(id)!.Value, _host.Goals.Get(id)!.TotalKnown, _host.Goals.Get(id)!.Display));

        _fake.HidesSubscribers = true;
        await _host.Goals.RefreshTotalsAsync();
        Assert.Contains("hides its subscriber count", Line().Status.Text);
        Assert.Equal(12300, _host.Goals.Get(id)!.Value);   // the last total stays
    }

    async Task<(bool Ok, string Log)> RunStep(string kind, Dictionary<string, string> args)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        _host.Runtime.Load([new Recipe { Id = "yt-step", Name = "YouTube step", Steps = [step] }]);
        var result = await _host.Runtime.RunAsync("yt-step");
        return (result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }

    async Task<(bool Ok, string Log)> RunLogged(string kind, Dictionary<string, string> args, string message)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        _host.Runtime.Load([new Recipe { Id = "yt-pic", Name = "YouTube picture", Steps = [step, new Step { Kind = "log", Args = { ["message"] = message } }] }]);
        var result = await _host.Runtime.RunAsync("yt-pic");
        return (result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task Steps_ban_time_out_delete_and_retitle_on_the_live_broadcast()
    {
        var (ok, log) = await RunStep("youtube.ban", new() { ["user"] = "Mia" });
        Assert.False(ok);
        Assert.Contains("sign in to YouTube", log, StringComparison.OrdinalIgnoreCase);

        await SignInAsync();
        await _yt.ConnectAsync();
        (ok, log) = await RunStep("youtube.title", new() { ["title"] = "New title" });
        Assert.False(ok);
        Assert.Contains("You are not live on YouTube right now", log);

        _fake.Live = true;
        await Until(() => _yt.Chat.Live is not null);
        _fake.Chat.Enqueue(Text("m1", "UCmiaxxxxxxxxxxxxxxxxxxx", "Mia", "spam spam"));
        await Until(() => _events.Any(e => e.Text == "spam spam"));

        (ok, log) = await RunStep("youtube.timeout", new() { ["user"] = "@mia", ["seconds"] = "120" });
        Assert.True(ok, log);
        var ban = JsonNode.Parse(Assert.Single(_fake.Bans))!["snippet"]!;
        Assert.Equal(("chat-1", "temporary", 120, "UCmiaxxxxxxxxxxxxxxxxxxx"), (ban["liveChatId"]!.GetValue<string>(), ban["type"]!.GetValue<string>(), ban["banDurationSeconds"]!.GetValue<int>(), ban["bannedUserDetails"]!["channelId"]!.GetValue<string>()));

        (ok, log) = await RunStep("youtube.ban", new() { ["user"] = "Stranger" });
        Assert.False(ok);
        Assert.Contains("Cuetra has not seen Stranger in your YouTube chat", log);
        (ok, log) = await RunStep("youtube.ban", new() { ["user"] = "UCzzzzzzzzzzzzzzzzzzzzzz" });   // a channel id works without being seen
        Assert.True(ok, log);
        Assert.Contains("\"permanent\"", _fake.Bans.Last());

        (ok, log) = await RunStep("youtube.timeout", new() { ["user"] = "Mia", ["seconds"] = "90000" });
        Assert.False(ok);
        Assert.Contains("1 to 86400 seconds", log);

        (ok, log) = await RunStep("youtube.delete-message", new() { ["message"] = "m1" });
        Assert.True(ok, log);
        Assert.Contains("id=m1", Assert.Single(_fake.Deleted));

        (ok, log) = await RunStep("youtube.title", new() { ["title"] = "Robot, part two" });
        Assert.True(ok, log);
        var put = JsonNode.Parse(Assert.Single(_fake.Updates))!;
        Assert.Equal(("b1", "Robot, part two", "Old words", "2026-12-25T10:00:00Z"),   // description and start time kept, since YouTube replaces the whole snippet
            (put["id"]!.GetValue<string>(), put["snippet"]!["title"]!.GetValue<string>(), put["snippet"]!["description"]!.GetValue<string>(), put["snippet"]!["scheduledStartTime"]!.GetValue<string>()));
        (ok, log) = await RunStep("youtube.title", new() { ["title"] = new string('t', 101) });
        Assert.False(ok);
        Assert.Contains("100 characters at most", log);
    }

    [Fact]
    public async Task Live_chat_reaches_recipes_with_roles_super_chats_and_bans_become_events_and_sends_go_to_chat()
    {
        await SignInAsync();
        var messages = new ConcurrentQueue<ChatMessage>();
        _host.Chat.MessageReceived += messages.Enqueue;

        Assert.False((await _host.Chat.SendAsync("youtube", "", "hi")).Ok);   // empty
        await _yt.ConnectAsync();
        await Until(() => _yt.Chat.Status.Detail.Contains("Not live"));
        Assert.Contains("You are not live on YouTube", (await _host.Chat.SendAsync("youtube", "", "hello")).Error);

        // Chat from before Cuetra started reading is not replayed.
        _fake.Chat.Enqueue(Text("old1", "UCold", "Earlier", "said before", DateTimeOffset.UtcNow.AddMinutes(-10)));
        _fake.Live = true;
        await Until(() => _events.Any(e => e.Type == "broadcast.monitoring-started"));
        Assert.Equal("Building a robot", _events.First(e => e.Type == "broadcast.monitoring-started").Data["broadcastTitle"]);
        Assert.Equal(ConnectionState.Connected, _yt.Chat.Status.State);

        _fake.Chat.Enqueue(Text("m1", "UCmod", "Mia", "!hydrate", mod: true, member: true));
        _fake.Chat.Enqueue(Item("sc1", "superChatEvent", "UCfan", "Fan", null,
            new JsonObject { ["amountMicros"] = "5000000", ["currency"] = "USD", ["amountDisplayString"] = "$5.00", ["userComment"] = "Love it", ["tier"] = 2 }, "superChatDetails"));
        _fake.Chat.Enqueue(Item("mem1", "newSponsorEvent", "UCnew", "Nia", null, new JsonObject { ["memberLevelName"] = "Gears", ["isUpgrade"] = false }, "newSponsorDetails"));
        _fake.Chat.Enqueue(Item("ban1", "userBannedEvent", "UCmod", "Mia", null,
            new JsonObject { ["banType"] = "temporary", ["banDurationSeconds"] = "300", ["bannedUserDetails"] = new JsonObject { ["channelId"] = "UCspam", ["displayName"] = "Spammer" } }, "userBannedDetails"));

        await Until(() => _events.Any(e => e.Type == "general.user-timed-out"));
        var chat = _events.Single(e => e.Type == EventTypes.ChatMessage);
        Assert.Equal(("!hydrate", "Mia", "UCmod"), (chat.Text, chat.Actor!.DisplayName, chat.Actor.UserId));
        Assert.True(chat.Actor.HasRole(Roles.Moderator) && chat.Actor.HasRole(Roles.Subscriber) && !chat.Actor.HasRole(Roles.Broadcaster));
        Assert.DoesNotContain(messages, m => m.Id == "old1");

        var super = _events.Single(e => e.Type == "chat.super-chat");
        Assert.Equal(("Love it", "$5.00", 5000000L, "USD", 2), (super.Text, super.Data["amount"], super.Data["microAmount"], super.Data["currencyCode"], super.Data["tier"]));
        Assert.Equal("Gears", _events.Single(e => e.Type == "general.new-sponsor").Data["levelName"]);
        var timeout = _events.Single(e => e.Type == "general.user-timed-out");
        Assert.Equal(("Spammer", 300), (timeout.Actor!.DisplayName, timeout.Data["banDuration"]));

        // Sending: goes to the live chat; Cuetra's own line shows in chat but does not start recipes.
        Assert.Contains("200 characters", (await _host.Chat.SendAsync("youtube", "", new string('a', 201))).Error);
        var sent = await _host.Chat.SendAsync("youtube", "", "Drink some water, Mia!");
        Assert.True(sent.Ok, sent.Error);
        Assert.Contains("Drink some water, Mia!", _fake.Sent);   // starter recipes may answer chat too
        await Until(() => messages.Any(m => m.Text == "Drink some water, Mia!"));
        Assert.True(messages.Single(m => m.Text == "Drink some water, Mia!").IsSelf);
        _fake.Chat.Enqueue(Text("m2", "UCme", "Gear Stream", "!so someone", owner: true));   // the streamer typing still counts
        await Until(() => _events.Any(e => e.Type == EventTypes.ChatMessage && e.Text == "!so someone"));   // First Words has the same text and comes first
        Assert.Single(_events, e => e.Type == EventTypes.ChatMessage && e.Actor!.UserId == "UCme");   // no sent line, a recipe's or ours, came back as chat

        await _yt.Api.BanAsync("chat-1", "UCspam", 60, default);
        Assert.Contains("\"banDurationSeconds\":60", Assert.Single(_fake.Bans));

        // The stream ends: chat stops, and Cuetra goes back to waiting for the next one.
        _fake.Live = false;
        _fake.Chat.Enqueue(Item("end", "chatEndedEvent", "UCme", "Gear Stream", null));
        await Until(() => _events.Any(e => e.Type == "broadcast.monitoring-ended"));
        await Until(() => _yt.Chat.Status.Detail.Contains("Not live"));
        Assert.Null(_yt.Chat.Live);
    }

    [Fact]
    public async Task A_refused_sign_in_is_renewed_once_and_a_used_up_daily_limit_says_so_plainly()
    {
        await SignInAsync();
        _fake.ValidToken = "token-9";   // the saved token stops working
        _fake.Renewals = 0;
        await _yt.ConnectAsync();
        await Until(() => _yt.Chat.Status.Detail.Contains("Not live"));
        Assert.Equal(1, _fake.Renewals);

        _fake.QuotaGone = true;
        await Until(() => _yt.Chat.Status.State == ConnectionState.Failed);
        Assert.Contains("daily limit", _yt.Chat.Status.Detail);
        await Until(() => _host.Activity.Snapshot().Any(e => e.Message.Contains("daily limit")));   // written just after the status changes

        // A sign-in removed in the Google account: stops and asks to sign in again.
        await _yt.DisconnectAsync();
        _fake.QuotaGone = false;
        _fake.ValidToken = "token-other";
        _yt.Auth.SaveAccount(new YouTubeAccount { AccessToken = "x", RefreshToken = "revoked", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), ChannelId = "UCme", ChannelTitle = "Gear Stream" });
        var again = new YouTubeIntegration(_host, new HttpClient(_fake), "https://yt.test/youtube/v3", null, "https://oauth.test/token") { BuiltInApp = null };
        await again.ConnectAsync();
        await Until(() => again.Chat.Status.State == ConnectionState.AuthFailed);
        Assert.Contains("Sign in again", again.Chat.Status.Detail);
        await again.DisposeAsync();
    }

    async Task<YouTubeSignIn> BrowserSignInAsync(YouTubeIntegration yt)
    {
        var signIn = yt.BeginSignIn();
        var state = Uri.UnescapeDataString(signIn.Url.Split("state=")[1].Split('&')[0]);
        var done = yt.CompleteSignInAsync(signIn);
        using (var browser = new HttpClient()) await browser.GetStringAsync($"{signIn.RedirectUri}?state={state}&code=good-code&scope=x");
        await done;
        return signIn;
    }

    [Fact]
    public async Task Sign_in_needs_no_Google_app_of_your_own_when_Cuetra_has_one_built_in()
    {
        // No built-in app and none of your own: says so plainly instead of pretending.
        Assert.Contains("not set up in this build", Assert.Throws<YouTubeAuthException>(() => _yt.BeginSignIn()).Message);
        Assert.False(_yt.HasApp);

        _yt.BuiltInApp = new OAuthApp("cuetra.apps.googleusercontent.com", "built-in-secret", true);
        var signIn = await BrowserSignInAsync(_yt);
        Assert.StartsWith("https://accounts.test/auth?client_id=cuetra.apps.googleusercontent.com&redirect_uri=http%3A%2F%2F127.0.0.1%3A", signIn.Url);
        Assert.Contains("code_challenge_method=S256", signIn.Url);
        Assert.Equal(("cuetra.apps.googleusercontent.com", "built-in-secret"), (_fake.LastTokenForm!["client_id"], _fake.LastTokenForm["client_secret"]));
        Assert.Equal(("Gear Stream", "cuetra.apps.googleusercontent.com"), (_yt.Account!.ChannelTitle, _yt.Account.ClientId));
        Assert.False(File.Exists(Path.Combine(_host.Paths.Connections, "youtube.json")));   // nothing for the streamer to fill in or save

        // After a restart, a renewal goes through the same built-in app.
        _fake.ValidToken = "token-9";
        _fake.Renewals = 0;
        await using var again = new YouTubeIntegration(_host, new HttpClient(_fake), "https://yt.test/youtube/v3", "https://accounts.test/auth", "https://oauth.test/token") { BuiltInApp = _yt.BuiltInApp };
        again.Chat.MinWait = TimeSpan.FromMilliseconds(20);
        await again.ConnectAsync();
        await Until(() => again.Chat.Status.Detail.Contains("Not live"));
        Assert.Equal(1, _fake.Renewals);
        Assert.Equal(("refresh_token", "cuetra.apps.googleusercontent.com", "built-in-secret"), (_fake.LastTokenForm!["grant_type"], _fake.LastTokenForm["client_id"], _fake.LastTokenForm["client_secret"]));
    }

    [Fact]
    public async Task Your_own_Google_app_under_Advanced_wins_and_a_sign_in_from_another_app_asks_to_sign_in_again()
    {
        _yt.BuiltInApp = new OAuthApp("cuetra.apps.googleusercontent.com", "built-in-secret", true);
        await BrowserSignInAsync(_yt);

        _yt.SaveSettings(new YouTubeSettings { ClientId = "mine.apps.googleusercontent.com" });
        _yt.Auth.ClientSecret = "mine";
        Assert.StartsWith("https://accounts.test/auth?client_id=mine.apps.googleusercontent.com&", _yt.BeginSignIn().Url);

        // The saved sign-in came from Cuetra's app, which this copy no longer has: connecting says to sign in again.
        _fake.ValidToken = "token-9";
        await using var again = new YouTubeIntegration(_host, new HttpClient(_fake), "https://yt.test/youtube/v3", null, "https://oauth.test/token") { BuiltInApp = null };
        await again.ConnectAsync();
        await Until(() => again.Chat.Status.State == ConnectionState.AuthFailed);
        Assert.Contains("different app than the one set now", again.Chat.Status.Detail);
    }

    [Fact]
    public void The_built_in_Google_app_is_complete_when_it_is_set()
    {
        if (YouTubeApp.ClientId.Length == 0) { Assert.Null(YouTubeApp.BuiltIn); return; }
        Assert.EndsWith(".apps.googleusercontent.com", YouTubeApp.ClientId);
        Assert.NotEmpty(YouTubeApp.ClientSecret);   // Google's Desktop app clients sign in with their secret
    }

    [Fact]
    public async Task Get_profile_image_reads_YouTube_and_keeps_going_when_there_is_none()
    {
        var (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "ava", ["platform"] = "youtube" }, "PIC=%profileImage%");
        Assert.False(ok);
        Assert.Contains("YouTube", log, StringComparison.OrdinalIgnoreCase);

        await SignInAsync();
        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "ava", ["platform"] = "youtube" }, "PIC=%profileImage%");
        Assert.True(ok, log);
        Assert.Contains("PIC=https://yt.test/ava.jpg", log);

        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "UCabcdefghijklmnopqrstuv", ["platform"] = "youtube" }, "PIC=%profileImage%");
        Assert.True(ok, log);
        Assert.Contains("PIC=https://yt.test/ava.jpg", log);

        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "nobody", ["platform"] = "youtube" }, "MISS=[%profileImage%]");
        Assert.True(ok, log);
        Assert.Contains("MISS=[]", log);

        (ok, log) = await RunLogged("viewer.profile-image", new() { ["user"] = "blank", ["platform"] = "youtube" }, "BLANK=[%profileImage%]");
        Assert.True(ok, log);
        Assert.Contains("BLANK=[]", log);
    }

    [Fact]
    public async Task Broadcaster_info_fills_channel_id_title_and_name_without_being_live()
    {
        var (ok, log) = await RunStep("youtube.broadcaster", new());
        Assert.False(ok);
        Assert.Contains("sign in to YouTube", log, StringComparison.OrdinalIgnoreCase);

        await SignInAsync();
        _host.Runtime.Load([new Recipe { Id = "yt-bc", Name = "YouTube channel", Steps =
        {
            new Step { Kind = "youtube.broadcaster" },
            Make.Step("log", ("message", "bc=%broadcastUser%|%broadcastUserName%|%broadcastUserId%|%broadcastDescription%|%broadcastUserProfileImage%")),
        } }]);
        var result = await _host.Runtime.RunAsync("yt-bc");
        Assert.True(result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Contains("bc=Gear Stream|gearstream|UCme|Robots and gears|https://yt.test/me.jpg",
            string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task Poll_steps_start_and_end_a_live_chat_poll_on_the_fake()
    {
        await SignInAsync();
        var (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = "Snack?", ["choices"] = "Pizza, Tacos" });
        Assert.False(ok);
        Assert.Contains("You are not live on YouTube right now", log);

        await _yt.ConnectAsync();
        _fake.Live = true;
        await Until(() => _yt.Chat.Live is not null);

        (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = new string('q', 101), ["choices"] = "A, B" });
        Assert.False(ok);
        Assert.Contains("Question can be 100 characters at most", log);

        (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = "Snack?", ["choices"] = "Only one" });
        Assert.False(ok);
        Assert.Contains("Choices needs 2 to 4 entries", log);

        (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = "Snack?", ["choices"] = "A, B, C, D, E" });
        Assert.False(ok);
        Assert.Contains("Choices needs 2 to 4 entries", log);

        (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = "Snack?", ["choices"] = "Pizza, " + new string('t', 36) });
        Assert.False(ok);
        Assert.Contains("Choices entries can be 35 characters at most", log);

        _host.Runtime.Load([new Recipe { Id = "yt-poll", Name = "YouTube poll", Steps =
        {
            Make.Step("youtube.poll-create", ("title", "Snack?"), ("choices", "Pizza\nTacos")),
            Make.Step("log", ("message", "opened=%pollId% %pollTitle%")),
            Make.Step("youtube.poll-end"),
            Make.Step("log", ("message", "closed=%pollId% %pollStatus% %pollResults%")),
        } }]);
        var result = await _host.Runtime.RunAsync("yt-poll");
        Assert.True(result.Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        var activity = string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("opened=poll1 Snack?", activity);
        Assert.Contains("closed=poll1 closed Pizza: 3, Tacos: 1", activity);
        var started = JsonNode.Parse(Assert.Single(_fake.Polls))!["snippet"]!;
        Assert.Equal("pollEvent", started["type"]!.GetValue<string>());
        Assert.Equal("chat-1", started["liveChatId"]!.GetValue<string>());
        Assert.Equal("Snack?", started["pollDetails"]!["metadata"]!["questionText"]!.GetValue<string>());
        Assert.Equal("poll1", Assert.Single(_fake.PollEnds));

        (ok, log) = await RunStep("youtube.poll-end", new());
        Assert.False(ok);
        Assert.Contains("Cuetra has not started a YouTube poll this session", log);

        (ok, _) = await RunStep("youtube.poll-create", new() { ["title"] = "Again?", ["choices"] = "Yes, No" });
        Assert.True(ok);
        (ok, log) = await RunStep("youtube.poll-create", new() { ["title"] = "Too many", ["choices"] = "A, B" });
        Assert.False(ok);
        Assert.Contains("already has a poll open", log);
        (ok, _) = await RunStep("youtube.poll-end", new() { ["id"] = "poll2" });
        Assert.True(ok);

        // Closed on YouTube itself, not by Cuetra: said once, then forgotten.
        (ok, _) = await RunStep("youtube.poll-create", new() { ["title"] = "Third?", ["choices"] = "Yes, No" });
        Assert.True(ok);
        _fake.ActivePoll = null;
        (ok, log) = await RunStep("youtube.poll-end", new());
        Assert.False(ok);
        Assert.Contains("This YouTube poll is already closed", log);
        var before = _host.Activity.Snapshot().Count(e => e.Message.Contains("already closed"));
        (ok, _) = await RunStep("youtube.poll-end", new());
        Assert.False(ok);
        Assert.Equal(before, _host.Activity.Snapshot().Count(e => e.Message.Contains("already closed")));
    }

    [Fact]
    public async Task Group_steps_keep_a_YouTube_channel_id_and_the_viewer_who_chatted()
    {
        _host.Groups.Create("Regulars");
        var (ok, log) = await RunStep("group.add", new() { ["group"] = "Regulars", ["user"] = "UCzzzzzzzzzzzzzzzzzzzzzz" });
        Assert.True(ok, log);
        var byId = Assert.Single(_host.Groups.MembersOf("Regulars"));
        Assert.Equal(("youtube", "UCzzzzzzzzzzzzzzzzzzzzzz"), (byId.Platform, byId.UserId));

        var check = Make.Step("group.if", ("group", "Regulars"), ("user", "UCzzzzzzzzzzzzzzzzzzzzzz"));
        check.Then = [Make.Step("log", ("message", "id is in"))];
        check.Else = [Make.Step("log", ("message", "id is out"))];
        _host.Runtime.Load([new Recipe { Id = "yt-id-if", Name = "YouTube id if", Steps = [check] }]);
        Assert.True((await _host.Runtime.RunAsync("yt-id-if")).Success);
        Assert.Contains("id is in", string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));

        await SignInAsync();
        await _yt.ConnectAsync();
        _fake.Live = true;
        await Until(() => _yt.Chat.Live is not null);
        _fake.Chat.Enqueue(Text("m-g", "UCmiaxxxxxxxxxxxxxxxxxxx", "Mia", "put me in"));
        await Until(() => _events.Any(e => e.Text == "put me in"));
        var ev = _events.First(e => e.Text == "put me in");

        var add = Make.Step("group.add", ("group", "Regulars"));
        var ifMia = Make.Step("group.if", ("group", "Regulars"));
        ifMia.Then = [Make.Step("log", ("message", "mia is in"))];
        ifMia.Else = [Make.Step("log", ("message", "mia is out"))];
        var take = Make.Step("group.remove", ("group", "Regulars"));
        _host.Runtime.Load([new Recipe { Id = "yt-group", Name = "YouTube group", Steps = [add, ifMia, take] }]);
        Assert.True((await _host.Runtime.RunAsync("yt-group", ev: ev)).Success, string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Contains("mia is in", string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message)));
        var left = _host.Groups.MembersOf("Regulars");
        Assert.DoesNotContain(left, m => m.UserId == "UCmiaxxxxxxxxxxxxxxxxxxx");
        Assert.Contains(left, m => m.UserId == "UCzzzzzzzzzzzzzzzzzzzzzz");
    }

    [Fact]
    public async Task Live_chat_publishes_the_YouTube_viewer_count_for_the_Chat_header()
    {
        await SignInAsync();
        await _yt.ConnectAsync();
        _fake.Live = true;
        await Until(() => _host.Header.View().YouTubeViewers == "188");
        Assert.Equal("188", _host.Header.View().Watching);
    }
}
