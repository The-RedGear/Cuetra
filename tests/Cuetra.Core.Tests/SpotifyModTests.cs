using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Spotify mod in mods/spotify against a local fake of Spotify (its sign-in and Web API on a
/// real socket): setting up the streamer's own app, the browser sign-in with PKCE, reading what is
/// playing, controlling playback, triggers on a new song, a pause or a play, and every problem said
/// in words a streamer can act on.
/// </summary>
[Collection(ModdedCatalog.Name)]
public sealed class SpotifyModTests : IDisposable
{
    const string ClientId = "0123456789abcdef0123456789abcdef";
    readonly FakeSpotify _spotify = new();

    public void Dispose() => _spotify.Dispose();

    static string ModFolder() => Path.Combine(Path.GetDirectoryName(VoucherModTests.ModFolder())!, "spotify");

    /// <summary>Installs the mod pointed at the fake, with tick seconds as given, and turns it on.</summary>
    async Task<ShowHost> Start(TempUserData d, bool setUp = true, bool signedIn = true, int tick = 3)
    {
        var target = Path.Combine(d.Paths.Mods, "spotify");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(ModFolder())) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        var manifest = Path.Combine(target, "mod.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"tick\": 3", $"\"tick\": {tick}"));

        var data = Path.Combine(d.Paths.ModData, "spotify");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), $$"""
            {
              "ClientId": "{{(setUp ? ClientId : "")}}",
              "Account": {{(signedIn ? "\"Bo\"" : "null")}},
              "Port": {{_spotify.CallbackPort}},
              "ApiUrl": "{{_spotify.Base}}v1",
              "AccountsUrl": "{{_spotify.Base.TrimEnd('/')}}",
              "OpenBrowser": false
            }
            """);

        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        if (signedIn)
        {
            if (OlderRunner) OldSignIn(d, _spotify.Refresh);
            else host.Secrets.Save("mod.spotify.refresh", _spotify.Refresh);
        }
        var said = await host.Mods.SetEnabledAsync("spotify", true);
        Assert.True(host.Mods.Find("spotify")!.State == ModState.On, said);
        return host;
    }

    /// <summary>
    /// True when these tests run on an older Cuetra's C# runner, which has no mod secrets or ticks:
    /// set CUETRA_CSHARP_WORKER to, say, an alpha.39 Cuetra.CSharpWorker.exe. The mod then keeps its
    /// sign-in in its encrypted file and checks Spotify on steps and page draws instead of every few seconds.
    /// </summary>
    static bool OlderRunner => Environment.GetEnvironmentVariable("CUETRA_CSHARP_WORKER") is { Length: > 0 };

    /// <summary>The saved sign-in, wherever the mod keeps it on this runner.</summary>
    static string? Stored(ShowHost host, TempUserData d)
    {
        if (!OlderRunner) return host.Secrets.Load("mod.spotify.refresh");
        var path = Path.Combine(d.Paths.ModData, "spotify", "sign-in.json");
        var file = File.Exists(path) ? (string?)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?["Token"] : null;
        return string.IsNullOrEmpty(file) ? null : Dpapi(Convert.FromBase64String(file), protect: false);
    }

    /// <summary>Writes the sign-in the way the mod does on a Cuetra without a secret store.</summary>
    static void OldSignIn(TempUserData d, string token)
    {
        var dir = Path.Combine(d.Paths.ModData, "spotify");
        Directory.CreateDirectory(dir);
        var bytes = System.Text.Encoding.UTF8.GetBytes(Dpapi(System.Text.Encoding.UTF8.GetBytes(token), protect: true));
        File.WriteAllText(Path.Combine(dir, "sign-in.json"), "{ \"Token\": \"" + System.Text.Encoding.UTF8.GetString(bytes) + "\" }");
    }

    [Fact]
    public async Task A_sign_in_saved_by_an_older_Cuetra_moves_into_the_secret_store()
    {
        if (OlderRunner) return;   // an older Cuetra has no secret store to move it to
        using var d = new TempUserData();
        await using var host = await Start(d, setUp: true, signedIn: false);
        OldSignIn(d, _spotify.Refresh);
        File.WriteAllText(Path.Combine(d.Paths.ModData, "spotify", "settings.json"),
            File.ReadAllText(Path.Combine(d.Paths.ModData, "spotify", "settings.json")).Replace("\"Account\": null", "\"Account\": \"Bo\""));
        await host.Mods.RestartAsync("spotify");

        Assert.Equal("Feel It", (await Run(host, "now-playing"))["spotifyTrack"]);
        Assert.Equal(_spotify.Refresh, host.Secrets.Load("mod.spotify.refresh"));
        Assert.Equal("", (string?)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(d.Paths.ModData, "spotify", "sign-in.json")))!["Token"]);
    }

    /// <summary>On an older Cuetra with no ticks: each step (at most every 3 seconds) looks, fires triggers and sets globals.</summary>
    async Task Without_ticks_triggers_and_globals_follow_when_a_step_runs()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);
        var fired = new List<string>();
        using var listening = host.Bus.Subscribe("test", (ev, _) =>
        {
            if (ev.Source == "mod.spotify") lock (fired) fired.Add(ev.Type);
            return Task.CompletedTask;
        });

        await Run(host, "now-playing");
        Assert.Equal("Feel It", host.Variables.GetGlobal("spotifyTrack")!.Value);
        _spotify.Skip();
        await Task.Delay(3100);
        await Run(host, "now-playing");
        await ModTests.Until(() => { lock (fired) return fired.Contains("song-changed"); });
        Assert.Equal("Second Song", host.Variables.GetGlobal("spotifyTrack")!.Value);
    }

    /// <summary>Windows DPAPI for this account with no extra entropy, as the mod's TokenFile uses it. Returns base64 or text.</summary>
    static string Dpapi(byte[] bytes, bool protect)
    {
        var input = new Blob { Size = bytes.Length, Data = System.Runtime.InteropServices.Marshal.AllocHGlobal(Math.Max(1, bytes.Length)) };
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            var ok = protect ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            Assert.True(ok);
            var result = new byte[output.Size];
            System.Runtime.InteropServices.Marshal.Copy(output.Data, result, 0, output.Size);
            LocalFree(output.Data);
            return protect ? Convert.ToBase64String(result) : System.Text.Encoding.UTF8.GetString(result);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(input.Data); }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Blob { public int Size; public IntPtr Data; }

    [System.Runtime.InteropServices.DllImport("crypt32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [System.Runtime.InteropServices.DllImport("crypt32.dll")]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    static Task<Dictionary<string, object?>> Run(ShowHost host, string step, bool simulated = false) =>
        ModTests.Run(host, "mod.spotify." + step, simulated: simulated);

    static async Task<string> Fails(ShowHost host, string step) =>
        (await Assert.ThrowsAsync<Recipes.StepException>(() => Run(host, step))).Message;

    static Task<ModPage> Page(ShowHost host) => host.Mods.PageAsync("spotify", "spotify");

    static string AllText(ModPage page) => string.Join("\n", new[] { page.Title, page.Text ?? "" }.Concat(page.Blocks.SelectMany(b => b switch
    {
        ModTextBlock t => new[] { t.Title ?? "", t.Text },
        ModStatsBlock s => s.Items.Select(i => i.Label + ": " + i.Value),
        ModTableBlock t => t.Rows.SelectMany(r => r.Cells).Append(t.Empty),
        ModFormBlock f => f.Fields.Select(x => x.Label + ": " + x.Value).Append(f.Submit.Label),
        ModButtonsBlock row => row.Buttons.Select(x => x.Label),
        _ => Array.Empty<string>(),
    })));

    static IEnumerable<ModButton> Buttons(ModPage page) =>
        page.Blocks.OfType<ModButtonsBlock>().SelectMany(b => b.Buttons).Concat(page.Blocks.OfType<ModFormBlock>().Select(f => f.Submit));

    static Task<ModActionResult> Press(ShowHost host, string action, Dictionary<string, string>? values = null) =>
        host.Mods.ActionAsync("spotify", "spotify", action, null, values ?? new());

    [Fact]
    public async Task A_streamer_sets_up_their_app_and_signs_in_from_the_page()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, setUp: false, signedIn: false);

        // First the page walks them through making their own Spotify app, with the address to paste.
        var page = await Page(host);
        var text = AllText(page);
        Assert.Contains("Make your Spotify app", text);
        Assert.Contains($"http://127.0.0.1:{_spotify.CallbackPort}/callback", text);
        Assert.Contains("Open Spotify dashboard", text);

        var wrong = await Press(host, "save-app", new() { ["clientId"] = "not a client id" });
        Assert.True(wrong.Failed);
        Assert.Contains("32 letters and digits", wrong.Message);

        Assert.False((await Press(host, "save-app", new() { ["clientId"] = " " + ClientId + " " })).Failed);
        page = await Page(host);
        Assert.Contains(Buttons(page), b => b.Id == "sign-in" && b.Primary);
        // A step before signing in says what to do.
        Assert.Contains("Spotify is not signed in. Open Modded > Spotify", await Fails(host, "now-playing"));

        Assert.False((await Press(host, "sign-in")).Failed);
        page = await Page(host);
        var link = page.Blocks.OfType<ModFormBlock>().SelectMany(f => f.Fields).Single(f => f.Name == "link").Value!;
        Assert.StartsWith(_spotify.Base + "authorize?client_id=" + ClientId, link);
        Assert.Contains("code_challenge_method=S256", link);

        // The streamer allows Cuetra on Spotify's page, and the browser lands back on Cuetra.
        using (var browser = new HttpClient())
        {
            var landed = await browser.GetStringAsync(link);
            Assert.Contains("Spotify is connected to Cuetra", landed);
        }

        // The next page draw finishes it: the code and the PKCE verifier are checked by the fake.
        page = await Page(host);
        Assert.Contains("Signed in as Bo", AllText(page));
        Assert.True(Logged(host, ActivityLevel.Info, "Signed in to Spotify as Bo."));
        Assert.Equal(_spotify.Refresh, Stored(host, d));
        // The token is in the secret store only: never in the mod's settings or in Activity.
        Assert.DoesNotContain(_spotify.Refresh, File.ReadAllText(Path.Combine(d.Paths.ModData, "spotify", "settings.json")));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(_spotify.Refresh) || e.Message.Contains("acc-"));

        Assert.Equal("Feel It", (await Run(host, "now-playing"))["spotifyTrack"]);

        // Sign out forgets the token.
        Assert.False((await Press(host, "sign-out")).Failed);
        Assert.Null(Stored(host, d));
        Assert.Contains("not signed in", await Fails(host, "now-playing"));
    }

    [Fact]
    public async Task Cancel_on_spotify_and_an_old_link_are_said_plainly()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, signedIn: false);
        await Press(host, "sign-in");
        var link = (await Page(host)).Blocks.OfType<ModFormBlock>().SelectMany(f => f.Fields).Single(f => f.Name == "link").Value!;

        using var browser = new HttpClient();
        // A link with another state is not this sign-in: refused, and Cuetra keeps waiting.
        var old = await browser.GetAsync($"http://127.0.0.1:{_spotify.CallbackPort}/callback?code=x&state=old");
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        Assert.Contains("Finish signing in", (await Page(host)).Text);

        _spotify.Deny = true;
        Assert.Contains("was not connected", await browser.GetStringAsync(link));
        var page = await Page(host);
        Assert.Contains("you pressed Cancel on Spotify's page", page.Text);
        Assert.Contains(Buttons(page), b => b.Id == "sign-in");
    }

    [Fact]
    public async Task Now_playing_and_playback_steps_reach_spotify()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);

        var vars = await Run(host, "now-playing");
        Assert.Equal(true, vars["spotifyHasSong"]);
        Assert.Equal("Feel It", vars["spotifyTrack"]);
        Assert.Equal("Ada, Bo", vars["spotifyArtist"]);
        Assert.Equal("Moods", vars["spotifyAlbum"]);
        Assert.Equal("https://open.spotify.com/track/t1", vars["spotifyUrl"]);
        Assert.Equal("https://i.scdn.co/image/big", vars["spotifyCover"]);
        Assert.Equal(true, vars["spotifyPlaying"]);
        Assert.Equal("1:05", vars["spotifyProgress"]);
        Assert.Equal("3:20", vars["spotifyLength"]);
        Assert.Equal("Desk PC", vars["spotifyDevice"]);
        Assert.Equal(40L, vars["spotifyVolume"]);

        await Run(host, "pause");
        Assert.False(_spotify.Playing);
        Assert.Equal(true, (await Run(host, "toggle"))["spotifyPlaying"]);
        Assert.True(_spotify.Playing);
        await Run(host, "next");
        Assert.Equal("Second Song", (await Run(host, "now-playing"))["spotifyTrack"]);
        await Run(host, "previous");
        Assert.Equal("Feel It", (await Run(host, "now-playing"))["spotifyTrack"]);
        // Play while playing sends nothing: Spotify refuses a play that is already playing.
        var before = _spotify.Commands.Count;
        await Run(host, "play");
        Assert.Equal(before, _spotify.Commands.Count);
        Assert.Equal(new[] { "pause", "play", "next", "previous" }, _spotify.Commands);

        // Simulate changes nothing on Spotify and says what would have happened.
        await Run(host, "next", simulated: true);
        Assert.Equal(4, _spotify.Commands.Count);
        Assert.True(Logged(host, ActivityLevel.Info, "[simulated] Spotify would skip to the next song."));

        // Nothing open on Spotify: empty variables, not an error.
        _spotify.Closed = true;
        vars = await Run(host, "now-playing");
        Assert.Equal(false, vars["spotifyHasSong"]);
        Assert.Equal("", vars["spotifyTrack"]);
    }

    [Fact]
    public async Task Problems_are_said_in_words_a_streamer_can_act_on()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);

        _spotify.NoDevice = true;
        Assert.Contains("Spotify is not playing on any device. Open Spotify and play a song once", await Fails(host, "next"));
        _spotify.NoDevice = false;

        _spotify.NoPremium = true;
        Assert.Contains("Spotify only lets Premium accounts control playback", await Fails(host, "next"));
        Assert.Contains("Spotify only lets Premium accounts", await Fails(host, "pause"));
        _spotify.NoPremium = false;

        // An access token that ran out is renewed without the streamer noticing, and a new refresh token is kept.
        _spotify.ExpireAccess();
        _spotify.RotateRefresh = true;
        Assert.Equal("Feel It", (await Run(host, "now-playing"))["spotifyTrack"]);
        Assert.Equal("ref-2", Stored(host, d));

        // A sign-in taken back on Spotify signs Cuetra out and says how to fix it.
        _spotify.ExpireAccess();
        _spotify.RevokeAll = true;
        Assert.Contains("Spotify signed Cuetra out", await Fails(host, "now-playing"));
        Assert.Null(Stored(host, d));
        Assert.Contains(Buttons(await Page(host)), b => b.Id == "sign-in");
    }

    [Fact]
    public async Task A_new_song_a_pause_and_a_play_fire_triggers_and_keep_globals()
    {
        if (OlderRunner) { await Without_ticks_triggers_and_globals_follow_when_a_step_runs(); return; }
        using var d = new TempUserData();
        await using var host = await Start(d, tick: 1);
        var fired = new List<(string Type, string Track)>();
        using var listening = host.Bus.Subscribe("test", (ev, _) =>
        {
            if (ev.Source == "mod.spotify") lock (fired) fired.Add((ev.Type, (string)ev.Data["spotifyTrack"]!));
            return Task.CompletedTask;
        });
        int Count() { lock (fired) return fired.Count; }

        // The first look sets the globals but fires nothing: the song was already playing.
        // The mod sets them one by one, spotifyDevice last.
        await ModTests.Until(() => host.Variables.GetGlobal("spotifyDevice")?.Value == "Desk PC");
        Assert.Equal("Feel It", host.Variables.GetGlobal("spotifyTrack")!.Value);
        Assert.Equal("Ada, Bo", host.Variables.GetGlobal("spotifyArtist")!.Value);
        Assert.Equal("true", host.Variables.GetGlobal("spotifyPlaying")!.Value);
        Assert.False(host.Variables.GetGlobal("spotifyTrack")!.Remembered);
        await Task.Delay(1500);
        Assert.Equal(0, Count());

        _spotify.Skip();
        await ModTests.Until(() => Count() >= 1);
        Assert.Equal(("song-changed", "Second Song"), fired[0]);
        Assert.Equal("Second Song", host.Variables.GetGlobal("spotifyTrack")!.Value);

        _spotify.Playing = false;
        await ModTests.Until(() => Count() >= 2);
        Assert.Equal(("playback-paused", "Second Song"), fired[1]);

        _spotify.Playing = true;
        await ModTests.Until(() => Count() >= 3);
        Assert.Equal(("playback-started", "Second Song"), fired[2]);

        // Spotify closed: a pause, and the globals say nothing is playing.
        _spotify.Closed = true;
        await ModTests.Until(() => Count() >= 4);
        Assert.Equal("playback-paused", fired[3].Type);
        Assert.Equal("false", host.Variables.GetGlobal("spotifyHasSong")!.Value);
        Assert.Equal("", host.Variables.GetGlobal("spotifyTrack")!.Value);
        await Task.Delay(1500);
        Assert.Equal(4, Count());
    }

    static bool Logged(ShowHost host, ActivityLevel level, string words) =>
        host.Activity.Snapshot().Any(e => e.Level == level && e.Message.Contains(words, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A small Spotify on 127.0.0.1: the sign-in page (which answers at once, as if the streamer
    /// pressed Agree), the token endpoint with PKCE, and the player endpoints the mod uses.
    /// </summary>
    sealed class FakeSpotify : IDisposable
    {
        readonly HttpListener _server = new();
        readonly object _gate = new();
        readonly (string Id, string Name, string Artists, string Album)[] _songs =
        {
            ("t1", "Feel It", "\"Ada\",\"Bo\"", "Moods"),
            ("t2", "Second Song", "\"Cy\"", "Later"),
        };
        int _song;
        int _tokens;
        string? _challenge, _redirect;

        public FakeSpotify()
        {
            var port = TestPorts.Free();
            CallbackPort = TestPorts.Free();
            Base = $"http://127.0.0.1:{port}/";
            _server.Prefixes.Add(Base);
            _server.Start();
            _ = Task.Run(ServeAsync);
        }

        public string Base { get; }
        public int CallbackPort { get; }
        public string Access { get; private set; } = "acc-0";
        public string Refresh { get; private set; } = "ref-1";
        public volatile bool Playing = true, Closed, NoDevice, NoPremium, Deny, RotateRefresh, RevokeAll;
        public List<string> Commands { get; } = new();

        public void ExpireAccess() { lock (_gate) Access = "expired-" + Guid.NewGuid().ToString("n"); }
        public void Skip() { lock (_gate) _song = (_song + 1) % _songs.Length; }

        async Task ServeAsync()
        {
            while (_server.IsListening)
            {
                HttpListenerContext c;
                try { c = await _server.GetContextAsync(); } catch { return; }
                try { await AnswerAsync(c); } catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException) { }
            }
        }

        async Task AnswerAsync(HttpListenerContext c)
        {
            var path = c.Request.Url!.AbsolutePath;
            var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
            var (status, text, location) = Handle(c.Request.HttpMethod, path, c.Request.QueryString, Form(body), c.Request.Headers["Authorization"]);
            c.Response.StatusCode = status;
            if (location is not null) c.Response.RedirectLocation = location;
            var bytes = Encoding.UTF8.GetBytes(text);
            c.Response.ContentType = "application/json";
            await c.Response.OutputStream.WriteAsync(bytes);
            c.Response.Close();
        }

        static Dictionary<string, string> Form(string body) => body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");

        (int, string, string?) Handle(string method, string path, System.Collections.Specialized.NameValueCollection query, Dictionary<string, string> form, string? auth)
        {
            lock (_gate)
            {
                if (path == "/authorize")
                {
                    if (query["client_id"] != ClientId || query["code_challenge_method"] != "S256") return (400, "bad sign-in request", null);
                    _challenge = query["code_challenge"];
                    _redirect = query["redirect_uri"];
                    var answer = Deny ? "error=access_denied" : "code=good-code";
                    return (302, "", $"{_redirect}?{answer}&state={Uri.EscapeDataString(query["state"]!)}");
                }
                if (path == "/api/token" && method == "POST")
                {
                    form.TryGetValue("grant_type", out var grant);
                    if (form.GetValueOrDefault("client_id") != ClientId) return (400, """{"error":"invalid_client"}""", null);
                    if (grant == "authorization_code")
                    {
                        var verifier = form.GetValueOrDefault("code_verifier") ?? "";
                        var hashed = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                        if (form.GetValueOrDefault("code") != "good-code" || hashed != _challenge || form.GetValueOrDefault("redirect_uri") != _redirect)
                            return (400, """{"error":"invalid_grant","error_description":"Invalid authorization code"}""", null);
                        return (200, Tokens(Refresh), null);
                    }
                    if (grant == "refresh_token")
                    {
                        if (RevokeAll || form.GetValueOrDefault("refresh_token") != Refresh)
                            return (400, """{"error":"invalid_grant","error_description":"Refresh token revoked"}""", null);
                        if (RotateRefresh) { Refresh = "ref-2"; RotateRefresh = false; return (200, Tokens(Refresh), null); }
                        return (200, Tokens(null), null);
                    }
                    return (400, """{"error":"unsupported_grant_type"}""", null);
                }
                if (!path.StartsWith("/v1/", StringComparison.Ordinal)) return (404, "", null);
                if (auth != "Bearer " + Access) return (401, """{"error":{"status":401,"message":"The access token expired"}}""", null);

                switch (method, path)
                {
                    case ("GET", "/v1/me"):
                        return (200, """{"display_name":"Bo","id":"bo"}""", null);
                    case ("GET", "/v1/me/player"):
                        if (Closed) return (204, "", null);
                        var s = _songs[_song];
                        return (200, $$"""
                            {"is_playing":{{(Playing ? "true" : "false")}},"progress_ms":65000,"currently_playing_type":"track",
                             "device":{"name":"Desk PC","volume_percent":40},
                             "item":{"id":"{{s.Id}}","type":"track","name":"{{s.Name}}","duration_ms":200000,
                               "artists":[{{string.Join(",", s.Artists.Split(',').Select(a => "{\"name\":" + a + "}"))}}],
                               "album":{"name":"{{s.Album}}","images":[{"url":"https://i.scdn.co/image/big"},{"url":"https://i.scdn.co/image/small"}]},
                               "external_urls":{"spotify":"https://open.spotify.com/track/{{s.Id}}"} }
                            }
                            """, null);
                }
                if (NoPremium) return (403, """{"error":{"status":403,"message":"Player command failed: Premium required","reason":"PREMIUM_REQUIRED"}}""", null);
                if (NoDevice || Closed) return (404, """{"error":{"status":404,"message":"Player command failed: No active device found","reason":"NO_ACTIVE_DEVICE"}}""", null);
                switch (method, path)
                {
                    case ("PUT", "/v1/me/player/play"): Playing = true; Commands.Add("play"); return (204, "", null);
                    case ("PUT", "/v1/me/player/pause"): Playing = false; Commands.Add("pause"); return (204, "", null);
                    case ("POST", "/v1/me/player/next"): _song = (_song + 1) % _songs.Length; Commands.Add("next"); return (204, "", null);
                    case ("POST", "/v1/me/player/previous"): _song = (_song + _songs.Length - 1) % _songs.Length; Commands.Add("previous"); return (204, "", null);
                }
                return (404, """{"error":{"status":404,"message":"Service not found"}}""", null);
            }
        }

        string Tokens(string? refresh)
        {
            Access = "acc-" + ++_tokens;
            var more = refresh is null ? "" : ",\"refresh_token\":\"" + refresh + "\"";
            return "{\"access_token\":\"" + Access + "\",\"token_type\":\"Bearer\",\"expires_in\":3600" + more + "}";
        }

        public void Dispose() => _server.Close();
    }
}
