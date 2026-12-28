using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class TwitchGuestStarTests
{
    /// <summary>A small Helix that answers Guest Star the way Twitch's public API does.</summary>
    sealed class FakeGuestStar : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path, string Body)> Calls { get; } = new();
        public bool SessionOpen { get; set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Enqueue((request.Method.Method, path, body));
            string Data(string inner) => $$"""{"data":[{{inner}}]}""";
            const string session = """{"id":"sess-1","guests":[{"slot_id":"0","user_id":"999","is_live":true,"volume":100},{"slot_id":"1","user_id":"111","is_live":false,"volume":80}]}""";
            if (path.StartsWith("users?login=ava")) return Reply(HttpStatusCode.OK, Data("""{"id":"111","login":"ava","display_name":"Ava"}"""));
            if (path.StartsWith("users?login=")) return Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path.StartsWith("users?id="))
            {
                var users = new List<string>();
                if (path.Contains("id=999")) users.Add("""{"id":"999","login":"me","display_name":"Me"}""");
                if (path.Contains("id=111")) users.Add("""{"id":"111","login":"ava","display_name":"Ava"}""");
                return Reply(HttpStatusCode.OK, $$"""{"data":[{{string.Join(",", users)}}]}""");
            }
            if (path.StartsWith("guest_star/channel_settings") && request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, Data("""{"is_moderator_send_live_enabled":true,"slot_count":4,"is_browser_source_audio_enabled":false,"group_layout":"TILED"}"""));
            if (path.StartsWith("guest_star/session") && request.Method == HttpMethod.Get)
                return SessionOpen ? Reply(HttpStatusCode.OK, Data(session)) : Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path.StartsWith("guest_star/session") && request.Method == HttpMethod.Post)
            {
                SessionOpen = true;
                return Reply(HttpStatusCode.OK, Data(session));
            }
            if (path.StartsWith("guest_star/session") && request.Method == HttpMethod.Delete)
            {
                SessionOpen = false;
                return Reply(HttpStatusCode.OK, Data(session));
            }
            if (path.StartsWith("guest_star/invites") && request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, Data("""{"user_id":"111","invited_at":"2026-12-27T10:00:00Z","status":"INVITED"}"""));
            return Reply(HttpStatusCode.NoContent, "");
        }

        static HttpResponseMessage Reply(HttpStatusCode code, string json) =>
            new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static TwitchAccount Streamer(params string[] scopes) => new()
    {
        Login = "me", UserId = "999", AccessToken = "good",
        Scopes = scopes.Length > 0 ? scopes.ToList() : TwitchApi.Scopes.ToList(),
    };

    static async Task<RunResult> Run(ShowHost host, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "t", Name = "Guest Star test", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("t");
    }

    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Guest_Star_steps_read_and_change_a_session_on_Twitch()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeGuestStar();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;

        var result = await Run(host,
            new Step { Kind = "twitch.guest-settings-get" },
            new Step { Kind = "log", Args = { ["message"] = "settings %guestSlotsAllowed% %guestLayout% %guestModsCanSendLive% %guestBrowserAudio%" } },
            new Step { Kind = "twitch.guest-settings", Args = { ["slots"] = "5", ["layout"] = "screenshare", ["modsLive"] = "off", ["browserAudio"] = "on", ["newLinks"] = "no" } },
            new Step { Kind = "twitch.guest-session-create" },
            new Step { Kind = "log", Args = { ["message"] = "created %guestSessionId%" } },
            new Step { Kind = "twitch.guest-session-get" },
            new Step { Kind = "log", Args = { ["message"] = "session %guestSession% %guestSessionId% %guestCount% %guestSlots% vol %guestVolume1%" } },
            new Step { Kind = "twitch.guest-invite", Args = { ["user"] = "ava" } },
            new Step { Kind = "twitch.guest-invites" },
            new Step { Kind = "log", Args = { ["message"] = "invites %guestInviteCount% %guestInvites%" } },
            new Step { Kind = "twitch.guest-slot", Args = { ["user"] = "ava", ["slot"] = "1" } },
            new Step { Kind = "twitch.guest-slot-move", Args = { ["from"] = "1", ["to"] = "2" } },
            new Step { Kind = "twitch.guest-slot-settings", Args = { ["slot"] = "2", ["audio"] = "off", ["video"] = "keep", ["live"] = "on" } },
            new Step { Kind = "twitch.guest-slot-delete", Args = { ["user"] = "ava", ["slot"] = "2", ["reinvite"] = "yes" } },
            new Step { Kind = "twitch.guest-invite-delete", Args = { ["user"] = "@ava" } },
            new Step { Kind = "twitch.guest-session-end" },
            new Step { Kind = "log", Args = { ["message"] = "ended %guestSession%" } });
        Assert.True(result.Success, result.Error);
        var log = Logged(host);
        Assert.Contains("settings 4 TILED true false", log);
        Assert.Contains("created sess-1", log);
        Assert.Contains("session true sess-1 2 0: Me live, 1: Ava vol 80", log);
        Assert.Contains("invites 1 Ava", log);
        Assert.Contains("ended false", log);

        var calls = helix.Calls.Select(c => $"{c.Method} {c.Path}").ToList();
        Assert.Contains("GET guest_star/channel_settings?broadcaster_id=999&moderator_id=999", calls);
        Assert.Contains(helix.Calls, c => c.Method == "PATCH" && c.Path == "guest_star/channel_settings?broadcaster_id=999" && c.Body.Contains("\"slot_count\":5") && c.Body.Contains("\"group_layout\":\"SCREENSHARE\"") && c.Body.Contains("\"is_moderator_send_live_enabled\":false") && c.Body.Contains("\"is_browser_source_audio_enabled\":true"));
        Assert.Contains("POST guest_star/session?broadcaster_id=999", calls);
        Assert.Contains("GET guest_star/session?broadcaster_id=999&moderator_id=999", calls);
        Assert.Contains("POST guest_star/invites?broadcaster_id=999&moderator_id=999&session_id=sess-1&guest_id=111", calls);
        Assert.Contains("GET guest_star/invites?broadcaster_id=999&moderator_id=999&session_id=sess-1", calls);
        Assert.Contains("POST guest_star/slot?broadcaster_id=999&moderator_id=999&session_id=sess-1&guest_id=111&slot_id=1", calls);
        Assert.Contains("PATCH guest_star/slot?broadcaster_id=999&moderator_id=999&session_id=sess-1&source_slot_id=1&destination_slot_id=2", calls);
        Assert.Contains("PATCH guest_star/slot_settings?broadcaster_id=999&moderator_id=999&session_id=sess-1&slot_id=2&is_audio_enabled=false&is_live=true", calls);
        Assert.Contains("DELETE guest_star/slot?broadcaster_id=999&moderator_id=999&session_id=sess-1&guest_id=111&slot_id=2&should_reinvite_guest=true", calls);
        Assert.Contains("DELETE guest_star/invites?broadcaster_id=999&moderator_id=999&session_id=sess-1&guest_id=111", calls);
        Assert.Contains("DELETE guest_star/session?broadcaster_id=999&session_id=sess-1", calls);

        var before = helix.Calls.Count;
        host.Runtime.Load([new Recipe { Id = "sim", Name = "Sim", Steps = { new Step { Kind = "twitch.guest-invite", Args = { ["user"] = "ava" } } } }]);
        Assert.True((await host.Runtime.RunAsync("sim", simulated: true)).Success);
        Assert.Equal(before, helix.Calls.Count);

        helix.SessionOpen = false;
        var none = await Run(host, new Step { Kind = "twitch.guest-session-get" }, new Step { Kind = "log", Args = { ["message"] = "open %guestSession% count %guestCount%" } });
        Assert.True(none.Success, none.Error);
        Assert.Contains("open false count 0", Logged(host));
        Assert.Contains("No Guest Star session is open", (await Run(host, new Step { Kind = "twitch.guest-invite", Args = { ["user"] = "ava" } })).Error);

        helix.SessionOpen = true;
        Assert.Contains("no Twitch account named \"nobody\"", (await Run(host, new Step { Kind = "twitch.guest-invite", Args = { ["user"] = "nobody" } })).Error);
        Assert.Contains("Slots must be from 1 to 6", (await Run(host, new Step { Kind = "twitch.guest-settings", Args = { ["slots"] = "9" } })).Error);
        Assert.Contains("nothing would change", (await Run(host, new Step { Kind = "twitch.guest-settings" })).Error);
        Assert.Contains("Slot must be from 1 to 6", (await Run(host, new Step { Kind = "twitch.guest-slot", Args = { ["user"] = "ava", ["slot"] = "0" } })).Error);
        Assert.Contains("Audio, Video and Live are all on Keep", (await Run(host, new Step { Kind = "twitch.guest-slot-settings", Args = { ["slot"] = "1" } })).Error);

        account.Scopes.Remove("channel:manage:guest_star");
        Assert.Contains("channel:manage:guest_star", (await Run(host, new Step { Kind = "twitch.guest-settings-get" })).Error);
    }
}
