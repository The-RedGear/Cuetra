using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Viewers;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Broadcaster, Moderators and VIPs groups hold the people Twitch says have those roles, read from
/// Twitch at sign-in and kept up to date by EventSub, not only whoever's chat line carried the badge.
/// Tested against a local Twitch (Helix over HTTP, EventSub over a WebSocket, both real sockets).
/// </summary>
public class TwitchRoleGroupsTests
{
    static Actor Plain(string id, string login) => new("twitch", id, login, login, Array.Empty<string>());

    [Fact]
    public async Task Moderators_and_VIPs_come_from_Twitch_including_you_and_your_bot()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var helix = RolesHelix.Start();
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        using var http = new HttpClient(new LocalTwitch(TwitchIntegration.ScopesFor(TwitchRole.Streamer).ToList()));
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, helix.Base);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");

        // Nobody has chatted, and nobody's line carried a badge: the groups still know.
        var me = Plain("1", "theredgear");
        var bot = Plain("50", "cuetrabot");
        await Until(() => host.Groups.IsIn(bot, "Moderators"));
        Assert.True(host.Groups.IsIn(me, "Broadcaster"));
        Assert.True(host.Groups.IsIn(me, "Moderators"));
        Assert.True(host.Groups.IsIn(Plain("51", "alice"), "Moderators"));
        Assert.True(host.Groups.IsIn(Plain("60", "bob"), "VIPs"));
        Assert.False(host.Groups.IsIn(Plain("60", "bob"), "Moderators"));
        Assert.Equal(["theredgear", "cuetrabot", "alice"], host.Groups.MembersOf("Moderators").Select(m => m.Login));
        Assert.Equal(["bob"], host.Groups.MembersOf("VIPs").Select(m => m.Login));
        // Twitch hands the list back a page at a time: every page is read.
        Assert.Contains(helix.Calls, c => c.Contains("after=page2"));

        // Twitch says a mod was added and another removed: the group follows at once.
        await eventSub.SendAsync(RoleEvent("channel.moderator.add", "52", "carol"));
        await eventSub.SendAsync(RoleEvent("channel.moderator.remove", "51", "alice"));
        await Until(() => !host.Groups.IsIn(Plain("51", "alice"), "Moderators"));
        Assert.True(host.Groups.IsIn(Plain("52", "carol"), "Moderators"));

        // Kept for the next start, so the groups are right before Twitch connects again.
        var later = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        Assert.True(later.IsIn(bot, "Moderators"));
        Assert.True(later.IsIn(Plain("52", "carol"), "Moderators"));
        Assert.False(later.IsIn(Plain("51", "alice"), "Moderators"));
    }

    [Fact]
    public void A_platform_list_replaces_only_its_own_and_a_badge_still_counts()
    {
        using var data = new TempUserData();
        var groups = new ViewerGroups(data.Paths.Groups, new ActivityLog());
        groups.SetRoleHolders("youtube", Roles.Moderator, [new GroupMember { UserId = "yt1", Login = "ytmod" }]);
        groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "51", Login = "alice" }]);
        groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "52", Login = "carol" }]);
        Assert.True(groups.IsIn(new Actor("youtube", "yt1", "ytmod", "ytmod", []), "Moderators"));
        Assert.False(groups.IsIn(Plain("51", "alice"), "Moderators"));
        Assert.True(groups.IsIn(Plain("52", "carol"), "Moderators"));
        // Not on Twitch's list, but this chat line carries the badge.
        Assert.True(groups.IsIn(new Actor("twitch", "53", "dave", "dave", [Roles.Moderator]), "Moderators"));
        // Twitch saying the same twice changes nothing; a role already held is not added again.
        Assert.False(groups.SetRoleHolder("twitch", Roles.Moderator, "52", "carol", true));
        Assert.True(groups.SetRoleHolder("twitch", Roles.Moderator, "52", "carol", false));
        Assert.Equal(["ytmod"], groups.MembersOf("Moderators").Select(m => m.Login));
        Assert.Empty(groups.MembersOf("Subscribers"));
    }

    static string RoleEvent(string type, string id, string login) => $$"""
    { "metadata": { "message_type": "notification", "subscription_type": "{{type}}" },
      "payload": { "event": { "user_id": "{{id}}", "user_login": "{{login}}", "user_name": "{{login}}",
                              "broadcaster_user_id": "1", "broadcaster_user_login": "theredgear", "broadcaster_user_name": "TheRedGear" } } }
    """;

    /// <summary>A local Helix with your moderators (two pages) and VIPs.</summary>
    sealed class RolesHelix : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        public string Base { get; private set; } = "";
        public ConcurrentQueue<string> Calls { get; } = new();

        public static RolesHelix Start()
        {
            var h = new RolesHelix();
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

        static string User(string id, string login) => $$"""{ "user_id": "{{id}}", "user_login": "{{login}}", "user_name": "{{login}}" }""";

        static (int, string) Answer(string method, string path)
        {
            if (method == "POST" && path.StartsWith("eventsub/subscriptions")) return (202, "{}");
            if (method == "GET" && path.StartsWith("moderation/moderators?"))
                return path.Contains("after=page2")
                    ? (200, $$"""{ "data": [ {{User("51", "alice")}} ], "pagination": {} }""")
                    : (200, $$"""{ "data": [ {{User("50", "cuetrabot")}} ], "pagination": { "cursor": "page2" } }""");
            if (method == "GET" && path.StartsWith("channels/vips?"))
                return (200, $$"""{ "data": [ {{User("60", "bob")}} ], "pagination": {} }""");
            return (200, """{ "data": [] }""");
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            return ValueTask.CompletedTask;
        }
    }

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
