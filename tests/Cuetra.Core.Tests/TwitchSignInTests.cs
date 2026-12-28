using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.PresentationTests;
using static Cuetra.Core.Tests.TwitchAccountsTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Signing in to Twitch and staying signed in for a whole stream, against a fake of Twitch's login
/// server that follows Twitch's docs: device codes, 4 hour tokens, refresh tokens that work once,
/// validate answering 401 for a dead token, and outages.
/// </summary>
public class TwitchSignInTests
{
    sealed class FakeTwitchId : HttpMessageHandler
    {
        int _n;
        public ConcurrentDictionary<string, int> Access { get; } = new();   // access token -> seconds left
        public ConcurrentDictionary<string, string> Refresh { get; } = new(); // refresh token -> unused
        public string LastRefresh { get; private set; } = "";
        public int RefreshCalls;
        public volatile bool Outage;
        /// <summary>Only renewing is down (Twitch answers 503), validate still works.</summary>
        public volatile bool RenewDown;
        public int PendingPolls = 1;
        public bool DeviceCodeExpired;
        public string DeviceScopes = "";

        public string Issue(int seconds = 14400)
        {
            var n = Interlocked.Increment(ref _n);
            var token = $"at{n}";
            Access[token] = seconds;
            Refresh[LastRefresh = $"rt{n}"] = "";
            return token;
        }

        static HttpResponseMessage Json(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        static readonly HttpResponseMessage Unused = new();

        string Tokens(string access) =>
            $$"""{ "access_token": "{{access}}", "refresh_token": "{{LastRefresh}}", "expires_in": 14400, "scope": {{JsonSerializer.Serialize(TwitchIntegration.ScopesFor(TwitchRole.Streamer))}}, "token_type": "bearer" }""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var form = request.Content is FormUrlEncodedContent ? System.Web.HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(ct)) : null;
            string Bearer() => request.Headers.Authorization?.Parameter ?? "";
            if (url.Host == "id.twitch.tv")
            {
                switch (url.AbsolutePath)
                {
                    case "/oauth2/device":
                        DeviceScopes = form!["scopes"] ?? "";
                        return Json(HttpStatusCode.OK, """{ "device_code": "dc", "user_code": "ABCD-EFGH", "verification_uri": "https://www.twitch.tv/activate?device-code=ABCD-EFGH", "expires_in": 1800, "interval": 1 }""");
                    case "/oauth2/token" when form!["grant_type"] == "urn:ietf:params:oauth:grant-type:device_code":
                        if (DeviceCodeExpired) return Json(HttpStatusCode.BadRequest, """{ "status": 400, "message": "invalid device code" }""");
                        if (Interlocked.Decrement(ref PendingPolls) >= 0) return Json(HttpStatusCode.BadRequest, """{ "status": 400, "message": "authorization_pending" }""");
                        return Json(HttpStatusCode.OK, Tokens(Issue()));
                    case "/oauth2/token" when form!["grant_type"] == "refresh_token":
                        Interlocked.Increment(ref RefreshCalls);
                        if (Outage || RenewDown) return Json(HttpStatusCode.ServiceUnavailable, """{ "status": 503, "message": "Service Unavailable" }""");
                        if (!Refresh.TryRemove(form["refresh_token"] ?? "", out _)) return Json(HttpStatusCode.BadRequest, """{ "error": "Bad Request", "status": 400, "message": "Invalid refresh token" }""");
                        return Json(HttpStatusCode.OK, Tokens(Issue()));
                    case "/oauth2/validate":
                        if (Outage) return Json(HttpStatusCode.ServiceUnavailable, "{}");
                        var token = (request.Headers.Authorization?.Parameter) ?? "";
                        return Access.TryGetValue(token, out var left)
                            ? Json(HttpStatusCode.OK, $$"""{ "client_id": "test", "login": "theredgear", "user_id": "1", "scopes": [], "expires_in": {{left}} }""")
                            : Json(HttpStatusCode.Unauthorized, """{ "status": 401, "message": "invalid access token" }""");
                }
            }
            if (url.AbsolutePath == "/helix/users")
                return Json(HttpStatusCode.OK, """{ "data": [ { "id": "1", "login": "theredgear", "display_name": "TheRedGear", "profile_image_url": "", "broadcaster_type": "affiliate" } ] }""");
            if (url.Host == "helix.test")
            {
                if (!Access.ContainsKey(Bearer())) return Json(HttpStatusCode.Unauthorized, """{ "error": "Unauthorized", "status": 401, "message": "Invalid OAuth token" }""");
                if (url.AbsolutePath.EndsWith("/streams/markers")) return Json(HttpStatusCode.OK, """{ "data": [ { "id": "m1", "position_seconds": 5 } ] }""");
                if (url.AbsolutePath.EndsWith("/channels") && request.Method == HttpMethod.Get)
                    return Json(HttpStatusCode.OK, """{ "data": [ { "broadcaster_id": "1", "title": "Live", "game_id": "509658", "game_name": "Just Chatting" } ] }""");
                return Json(request.Method == HttpMethod.Post ? HttpStatusCode.Accepted : HttpStatusCode.OK, """{ "data": [] }""");
            }
            throw new InvalidOperationException("The test reached a real address: " + url);
        }
    }

    sealed record Rig(TempUserData Data, ShowHost Host, FakeTwitchId Twitch, MultiServer Irc, EventSubServer EventSub, TwitchIntegration Integration) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Integration.DisposeAsync();
            await EventSub.DisposeAsync();
            await Irc.DisposeAsync();
            await Host.DisposeAsync();
            Data.Dispose();
        }
    }

    static async Task<Rig> Open(bool signedIn, int secondsLeft = 14400)
    {
        var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        var fake = new FakeTwitchId();
        var irc = await MultiServer.StartAsync();
        var eventSub = await EventSubServer.StartAsync();
        var twitch = new TwitchIntegration(host, new HttpClient(fake), irc.Uri, eventSub.Uri, "https://helix.test/helix");
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        if (signedIn)
        {
            var access = fake.Issue(secondsLeft);
            twitch.Auth.SaveAccount(new TwitchAccount
            {
                Login = "theredgear", UserId = "1", AccessToken = access, RefreshToken = fake.LastRefresh,
                Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)],
            }, TwitchRole.Streamer);
        }
        return new Rig(data, host, fake, irc, eventSub, twitch);
    }

    static bool Logged(ShowHost host, string text) => host.Activity.Snapshot().Any(e => e.Message.Contains(text));

    [Fact]
    public async Task Sign_in_with_a_code_saves_a_renewable_account_and_connects()
    {
        await using var rig = await Open(signedIn: false);
        var twitch = rig.Integration;

        var code = await twitch.BeginSignInAsync();
        Assert.Equal("ABCD-EFGH", code.UserCode);
        Assert.Contains("chat:edit", rig.Twitch.DeviceScopes.Split(' '));
        Assert.Contains("channel:manage:broadcast", rig.Twitch.DeviceScopes.Split(' '));
        Assert.Contains("moderator:read:followers", rig.Twitch.DeviceScopes.Split(' '));

        // One "still waiting" answer, then approved.
        var account = await twitch.CompleteSignInAsync(code);
        Assert.Equal(("theredgear", "TheRedGear"), (account.Login, account.ShownName));
        Assert.False(string.IsNullOrEmpty(account.RefreshToken));
        Assert.Contains("clips:edit", account.Scopes);
        Assert.Equal(account.RefreshToken, twitch.Auth.LoadAccount(TwitchRole.Streamer)!.RefreshToken);
        var chat = await rig.Irc.SessionAsync("theredgear");
        Assert.Equal("PASS oauth:" + account.AccessToken, await chat.NextAsync(l => l.StartsWith("PASS")));

        // A code left too long: Twitch says "invalid device code"; Cuetra says it expired.
        rig.Twitch.DeviceCodeExpired = true;
        var late = await twitch.BeginSignInAsync();
        var ex = await Assert.ThrowsAsync<TwitchAuthException>(() => twitch.Auth.CompleteDeviceFlowAsync("test", late, TwitchIntegration.ScopesFor(TwitchRole.Streamer)));
        Assert.Equal("The sign-in code expired. Start again.", ex.Message);
    }

    [Fact]
    public async Task An_older_sign_in_asks_for_a_new_one_on_the_page_and_in_the_top_bar_until_you_sign_in_again()
    {
        var rig = await Open(signedIn: true);
        // The session below closes the show and Twitch, so only the rest is closed here.
        using var data = rig.Data;
        await using var irc = rig.Irc;
        await using var eventSub = rig.EventSub;
        var twitch = rig.Integration;
        var old = twitch.Auth.LoadAccount(TwitchRole.Streamer)!;
        old.Scopes.Remove("moderator:read:vips");
        twitch.Auth.SaveAccount(old, TwitchRole.Streamer);
        await using var session = new AppSession(rig.Host, twitch);
        var ui = new FakeShell();
        var shell = new ShellViewModel(session, ui);

        // Shown before connecting too, from the saved sign-in.
        Assert.True(shell.Twitch.NeedsNewSignIn);
        Assert.Contains("untimeouts (yours and shared chat) and blocked terms added or deleted", shell.Twitch.NewSignInText);
        Assert.Contains("Everything else keeps working", shell.Twitch.NewSignInText);
        Assert.DoesNotContain("follows", shell.Twitch.NewSignInText);

        await twitch.ConnectAsync();
        var chat = await rig.Irc.SessionAsync("theredgear");
        await chat.SendAsync("@emote-only=0;room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await Until(() => shell.TwitchStatus.Headline == "Sign in again");
        Assert.Equal("warn", shell.TwitchStatus.Level);
        Assert.NotNull(twitch.Streamer);   // still signed in, and chat still works

        rig.Twitch.PendingPolls = 0;
        await shell.Twitch.Streamer.SignIn.ExecuteAsync();
        Assert.Contains("moderator:read:vips", rig.Twitch.DeviceScopes.Split(' '));
        Assert.Contains(ui.Opened, u => u.Contains("ABCD-EFGH"));
        await Until(() => !shell.Twitch.NeedsNewSignIn);
        await Until(() => shell.TwitchStatus.Headline != "Sign in again");
    }

    [Fact]
    public async Task The_check_renews_before_the_sign_in_runs_out_and_chat_and_steps_use_the_new_token()
    {
        await using var rig = await Open(signedIn: true);
        var twitch = rig.Integration;
        await twitch.ConnectAsync();
        Assert.Equal("Just Chatting", rig.Host.Rewards.Rules.Game);
        var first = twitch.Streamer!;
        var oldToken = first.AccessToken;
        var oldRefresh = first.RefreshToken!;
        var chat = await rig.Irc.SessionAsync("theredgear");
        Assert.Equal("PASS oauth:" + oldToken, await chat.NextAsync(l => l.StartsWith("PASS")));

        // Plenty left: the check only validates.
        Assert.True(await twitch.CheckSignInsAsync());
        Assert.Equal(0, rig.Twitch.RefreshCalls);

        // 30 minutes left: renewed in place, saved, and the old refresh token is spent.
        rig.Twitch.Access[oldToken] = 1800;
        Assert.True(await twitch.CheckSignInsAsync());
        Assert.Same(first, twitch.Streamer);
        Assert.NotEqual(oldToken, first.AccessToken);
        Assert.Equal(first.AccessToken, twitch.Auth.LoadAccount(TwitchRole.Streamer)!.AccessToken);
        Assert.False(rig.Twitch.Refresh.ContainsKey(oldRefresh));
        Assert.True(Logged(rig.Host, "Renewed the Twitch sign-in for theredgear."));

        // The token dies anyway (a PC that slept): chat is refused, renews once and reconnects with a new token.
        // The rewards sync that connecting starts may be refused too and renew as well, so any new working token is right.
        var dead = first.AccessToken;
        rig.Twitch.Access.TryRemove(dead, out _);
        await chat.SendAsync(":tmi.twitch.tv NOTICE * :Login authentication failed");
        await Until(() => rig.Irc.Count("theredgear") == 2);
        var again = await rig.Irc.SessionAsync("theredgear");
        var pass = await again.NextAsync(l => l.StartsWith("PASS"));
        Assert.NotEqual("PASS oauth:" + dead, pass);
        Assert.True(rig.Twitch.Access.ContainsKey(pass["PASS oauth:".Length..]));

        // A Twitch step whose token died: Twitch says 401, Cuetra renews and the step goes through.
        dead = first.AccessToken;
        rig.Twitch.Access.TryRemove(dead, out _);
        rig.Host.Runtime.Load([new Recipe { Id = "m", Name = "Marker", Steps = [new Step { Kind = "twitch.marker" }, new Step { Kind = "log", Args = { ["message"] = "marker %markerId%" } }] }]);
        var run = await rig.Host.Runtime.RunAsync("m");
        Assert.True(run.Success, run.Error);
        Assert.NotEqual(dead, first.AccessToken);
        Assert.True(Logged(rig.Host, "marker m1"));
    }

    [Fact]
    public async Task Renewals_at_the_same_time_spend_the_refresh_token_once()
    {
        await using var rig = await Open(signedIn: true);
        var saved = rig.Integration.Auth.LoadAccount(TwitchRole.Streamer)!;
        var a = rig.Integration.Auth.LoadAccount(TwitchRole.Streamer)!;
        var b = rig.Integration.Auth.LoadAccount(TwitchRole.Streamer)!;
        rig.Twitch.Access.TryRemove(saved.AccessToken, out _);

        await Task.WhenAll(rig.Integration.Auth.RenewAsync("test", a, TwitchRole.Streamer), rig.Integration.Auth.RenewAsync("test", b, TwitchRole.Streamer));
        Assert.Equal(1, rig.Twitch.RefreshCalls);
        Assert.Equal(a.AccessToken, b.AccessToken);
        Assert.NotNull(rig.Integration.Auth.LoadAccount(TwitchRole.Streamer));
    }

    [Fact]
    public async Task An_outage_keeps_the_sign_in_and_a_revoked_one_says_sign_in_again()
    {
        await using var rig = await Open(signedIn: true, secondsLeft: 1800);
        var twitch = rig.Integration;
        await twitch.ConnectAsync();   // 30 minutes left: renewed while connecting
        Assert.Equal(1, rig.Twitch.RefreshCalls);
        var token = twitch.Streamer!.AccessToken;

        // Twitch is down: nothing is signed out, Activity says Cuetra tries again, and the caller is told to retry soon.
        rig.Twitch.Outage = true;
        rig.Twitch.Access[token] = 600;
        Assert.False(await twitch.CheckSignInsAsync());
        Assert.NotNull(twitch.Streamer);
        Assert.NotNull(twitch.Auth.LoadAccount(TwitchRole.Streamer));
        Assert.True(Logged(rig.Host, "tries again"));

        // Twitch is up but cannot renew right now (503): still nothing is signed out.
        rig.Twitch.Outage = false;
        rig.Twitch.RenewDown = true;
        var refreshes = rig.Twitch.RefreshCalls;
        Assert.False(await twitch.CheckSignInsAsync());
        Assert.Equal(refreshes + 1, rig.Twitch.RefreshCalls);
        Assert.NotNull(twitch.Streamer);
        Assert.NotNull(twitch.Auth.LoadAccount(TwitchRole.Streamer));
        Assert.True(Logged(rig.Host, "could not renew the sign-in right now (503"));
        rig.Twitch.RenewDown = false;

        // Back up, but the streamer disconnected Cuetra on Twitch: the refresh token is refused.
        rig.Twitch.Outage = false;
        rig.Twitch.Refresh.Clear();
        Assert.True(await twitch.CheckSignInsAsync());
        Assert.Null(twitch.Streamer);
        Assert.Null(twitch.Auth.LoadAccount(TwitchRole.Streamer));
        Assert.Contains(rig.Host.Activity.Snapshot(), e => e.Level == Cuetra.Core.Activity.ActivityLevel.Error
            && e.Message.Contains("Twitch no longer accepts this sign-in") && e.Message.Contains("Sign in again on Connections > Twitch"));
    }

    [Fact]
    public async Task Connecting_Twitch_reads_the_current_game_for_rewards()
    {
        await using var rig = await Open(signedIn: true);
        Assert.Equal("", rig.Host.Rewards.Rules.Game);
        await rig.Integration.ConnectAsync();
        Assert.Equal("Just Chatting", rig.Host.Rewards.Rules.Game);
        var page = new RewardsPage(rig.Host);
        Assert.Equal("Just Chatting", page.GameLine);
        Assert.Equal("Twitch connected", page.TwitchLine);
    }

    [Fact]
    public async Task The_hourly_check_runs_by_itself_while_connected()
    {
        await using var rig = await Open(signedIn: true);
        var twitch = rig.Integration;
        twitch.CheckEvery = TimeSpan.FromMilliseconds(100);
        await twitch.ConnectAsync();
        var token = twitch.Streamer!.AccessToken;
        rig.Twitch.Access[token] = 1800;
        // The token changes a moment before the log line, so wait for the line.
        await Until(() => Logged(rig.Host, "Renewed the Twitch sign-in"));
        Assert.NotEqual(token, twitch.Streamer!.AccessToken);

        // Disconnecting stops the checks.
        await twitch.DisconnectAsync();
        var calls = rig.Twitch.RefreshCalls;
        rig.Twitch.Access[twitch.Streamer!.AccessToken] = 1800;
        await Task.Delay(400);
        Assert.Equal(calls, rig.Twitch.RefreshCalls);
    }
}
