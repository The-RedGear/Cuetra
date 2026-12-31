using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Presentation;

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

    static Task<Dictionary<string, object?>> Do(ShowHost host, string step, Dictionary<string, string> args, bool simulated = false) =>
        ModTests.Run(host, "mod.spotify." + step, args, simulated: simulated);

    static async Task<string> Fails(ShowHost host, string step, Dictionary<string, string> args) =>
        (await Assert.ThrowsAsync<Recipes.StepException>(() => Do(host, step, args))).Message;

    List<string> Commands() { lock (_spotify.Commands) return _spotify.Commands.ToList(); }

    [Fact]
    public async Task Play_a_playlist_album_song_or_Liked_Songs_by_name_or_link()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);

        // Your own playlists come first, and part of the name is enough.
        var vars = await Do(host, "play-item", new() { ["kind"] = "Playlist", ["what"] = "vibes", ["shuffle"] = "On" });
        Assert.Equal("Stream vibes", vars["spotifyPlayedName"]);
        Assert.Equal("playlist", vars["spotifyPlayedKind"]);
        Assert.Contains("play context=spotify:playlist:p1", Commands());
        Assert.Contains("shuffle true", Commands());

        // A link, with Spotify's share ending, plays what it points at, whatever the What says.
        vars = await Do(host, "play-item", new() { ["kind"] = "Playlist", ["what"] = "https://open.spotify.com/intl-de/album/a9?si=abc" });
        Assert.Equal("Night Drive", vars["spotifyPlayedName"]);
        Assert.Contains("play context=spotify:album:a9", Commands());

        // A song by search words plays that song alone; Liked Songs can start at a song number.
        vars = await Do(host, "play-item", new() { ["kind"] = "Song", ["what"] = "second" });
        Assert.Equal("Second Song", vars["spotifyPlayedName"]);
        Assert.Contains("play uris=spotify:track:t2", Commands());
        await Do(host, "play-item", new() { ["kind"] = "Liked Songs", ["start"] = "3" });
        Assert.Contains("play context=spotify:user:bo:collection offset=2", Commands());

        // Spotify open but idle: it plays on the computer instead of failing.
        _spotify.Idle = true;
        await Do(host, "play-item", new() { ["kind"] = "Playlist", ["what"] = "Chill" });
        Assert.Contains("play context=spotify:playlist:p2 on d1", Commands());

        // Simulated: found and named, nothing played.
        var before = Commands().Count(c => c.StartsWith("play", StringComparison.Ordinal));
        vars = await Do(host, "play-item", new() { ["kind"] = "Playlist", ["what"] = "vibes" }, simulated: true);
        Assert.Equal("Stream vibes", vars["spotifyPlayedName"]);
        Assert.Equal(before, Commands().Count(c => c.StartsWith("play", StringComparison.Ordinal)));
        Assert.True(Logged(host, ActivityLevel.Info, "[simulated] Spotify would play the playlist Stream vibes."));

        Assert.Contains("found no album for \"nothing at all\"", await Fails(host, "play-item", new() { ["kind"] = "Album", ["what"] = "nothing at all" }));
        Assert.Contains("Say which playlist", await Fails(host, "play-item", new() { ["kind"] = "Playlist", ["what"] = "" }));
    }

    [Fact]
    public async Task Volume_mute_shuffle_repeat_time_and_devices()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);

        Assert.Equal(70L, (await Do(host, "volume-set", new() { ["volume"] = "70" }))["spotifyVolume"]);
        Assert.Equal(50L, (await Do(host, "volume-change", new() { ["by"] = "-20" }))["spotifyVolume"]);
        Assert.Equal(100L, (await Do(host, "volume-set", new() { ["volume"] = "250" }))["spotifyVolume"]);
        await Do(host, "volume-set", new() { ["volume"] = "35" });
        Assert.Equal(true, (await Do(host, "mute", new() { ["action"] = "Toggle" }))["spotifyMuted"]);
        Assert.Equal(0, _spotify.Volume);
        await Do(host, "mute", new() { ["action"] = "Unmute" });
        Assert.Equal(35, _spotify.Volume);

        Assert.Equal(true, (await Do(host, "shuffle", new() { ["action"] = "Toggle" }))["spotifyShuffle"]);
        Assert.Equal(false, (await Do(host, "shuffle", new() { ["action"] = "Off" }))["spotifyShuffle"]);
        // Next mode goes like Spotify's button: off, all, song, off.
        Assert.Equal("all", (await Do(host, "repeat", new()))["spotifyRepeat"]);
        Assert.Equal("song", (await Do(host, "repeat", new()))["spotifyRepeat"]);
        Assert.Equal("track", _spotify.Repeat);
        Assert.Equal("off", (await Do(host, "repeat", new() { ["mode"] = "Off" }))["spotifyRepeat"]);

        await Do(host, "seek", new() { ["to"] = "1:30" });
        Assert.Contains("seek 90000", Commands());
        await Do(host, "skip-seconds", new() { ["seconds"] = "-30" });
        Assert.Contains("seek 60000", Commands());
        await Do(host, "restart", new());
        Assert.Contains("seek 0", Commands());
        _spotify.Progress = 195000;
        await Do(host, "skip-seconds", new() { ["seconds"] = "15" });
        Assert.Contains("next", Commands());
        Assert.Contains("not a time", await Fails(host, "seek", new() { ["to"] = "soon" }));

        var devices = await Do(host, "devices", new());
        Assert.Equal("Desk PC, Bo's Phone", devices["spotifyDevices"]);
        Assert.Equal(2L, devices["spotifyDeviceCount"]);
        Assert.Equal("Bo's Phone", devices["spotifyDevice2"]);
        Assert.Equal("Desk PC", devices["spotifyActiveDevice"]);
        Assert.Equal("Bo's Phone", (await Do(host, "device", new() { ["name"] = "phone" }))["spotifyDevice"]);
        Assert.Contains("transfer d2 play=True", Commands());
        Assert.Contains("It sees: Desk PC, Bo's Phone", await Fails(host, "device", new() { ["name"] = "Kitchen" }));
    }

    [Fact]
    public async Task Queue_likes_playlists_albums_artists_and_lookups()
    {
        using var d = new TempUserData();
        await using var host = await Start(d);

        var queued = await Do(host, "queue-add", new() { ["what"] = "second song" });
        Assert.Equal("Second Song", queued["spotifyQueuedName"]);
        Assert.Contains("queue spotify:track:t2", Commands());
        Assert.Contains("Only songs and podcast episodes", await Fails(host, "queue-add", new() { ["what"] = "spotify:album:a9" }));
        var queue = await Do(host, "queue-get", new());
        Assert.Equal("Second Song", queue["spotifyNextTrack"]);
        Assert.Equal(2L, queue["spotifyQueueCount"]);
        Assert.Equal("Feel It by Ada, Bo", queue["spotifyQueue2"]);

        // Liking with no song named: the one playing now.
        Assert.Equal(true, (await Do(host, "like", new()))["spotifyLiked"]);
        Assert.Contains("save spotify:track:t1", Commands());
        Assert.Equal(true, (await Do(host, "is-liked", new()))["spotifyLiked"]);
        Assert.Equal(false, (await Do(host, "like", new() { ["action"] = "Toggle" }))["spotifyLiked"]);
        Assert.Contains("unsave spotify:track:t1", Commands());

        Assert.Equal("Stream vibes", (await Do(host, "playlist-add", new() { ["playlist"] = "stream" }))["spotifyPlaylistName"]);
        Assert.Contains("add p1 spotify:track:t1", Commands());
        await Do(host, "playlist-remove", new() { ["playlist"] = "https://open.spotify.com/playlist/p1", ["song"] = "spotify:track:t2" });
        Assert.Contains("remove p1 spotify:track:t2", Commands());
        Assert.Contains("no playlist called \"Party\"", await Fails(host, "playlist-add", new() { ["playlist"] = "Party" }));
        var made = await Do(host, "playlist-create", new() { ["name"] = "Raid songs", ["public"] = "true" });
        Assert.Equal("https://open.spotify.com/playlist/new1", made["spotifyPlaylistUrl"]);
        Assert.Contains("create Raid songs public=True", Commands());

        await Do(host, "save-album", new());
        Assert.Contains("save spotify:album:a1", Commands());
        Assert.Equal("Ada", (await Do(host, "follow-artist", new()))["spotifyArtistName"]);
        Assert.Contains("save spotify:artist:ar10", Commands());
        await Do(host, "follow-artist", new() { ["artist"] = "Dee", ["action"] = "Unfollow" });
        Assert.Contains("unsave spotify:artist:ar9", Commands());

        // A null in Spotify's playlist results is skipped; the count is capped at 10, Spotify's limit.
        var found = await Do(host, "search", new() { ["words"] = "lists", ["kind"] = "Playlist", ["count"] = "40" });
        Assert.Equal("Found list", found["spotifyResult"]);
        Assert.Equal(1L, found["spotifyResultCount"]);
        Assert.Contains("search playlist lists 10", Commands());
        Assert.Equal(0L, (await Do(host, "search", new() { ["words"] = "nothing at all" }))["spotifyResultCount"]);

        var info = await Do(host, "song-info", new() { ["song"] = "https://open.spotify.com/track/t2" });
        Assert.Equal("Second Song", info["spotifyInfoTrack"]);
        Assert.Equal("3:20", info["spotifyInfoLength"]);
        var lists = await Do(host, "playlists", new());
        Assert.Equal("Stream vibes, Chill", lists["spotifyPlaylists"]);
        Assert.Equal("Chill", lists["spotifyPlaylist2"]);
        var recent = await Do(host, "recent", new() { ["count"] = "2" });
        Assert.Equal("Second Song", recent["spotifyLastTrack"]);
        var top = await Do(host, "top", new() { ["kind"] = "Songs", ["period"] = "All time" });
        Assert.Equal("Feel It by Ada, Bo", top["spotifyTop1"]);
        Assert.Contains("top tracks long_term", Commands());
        Assert.Equal("Ada, Cy", (await Do(host, "top", new() { ["kind"] = "Artists" }))["spotifyTop"]);
    }

    [Fact]
    public async Task A_sign_in_from_before_the_new_controls_is_asked_to_sign_in_again()
    {
        using var d = new TempUserData();
        _spotify.GrantScope = "user-read-playback-state user-modify-playback-state user-read-currently-playing";
        await using var host = await Start(d);

        Assert.Contains(SignInAgain, await Fails(host, "like", new()));
        Assert.Contains(SignInAgain, await Fails(host, "playlists", new()));
        // What the old sign-in allows keeps working.
        await Do(host, "volume-set", new() { ["volume"] = "60" });
        Assert.Contains(OlderRunner ? "Spotify needs your OK for that once" : "Spotify needs your OK once more", AllText(await Page(host)));
    }

    static async Task Pressed(ModPageView view, IEnumerable<ModButtonView> buttons, string label) =>
        await buttons.Single(b => b.Label == label).Command.ExecuteAsync();

    [Fact]
    public async Task Many_playlists_show_the_first_25_and_a_Show_more_button()
    {
        if (OlderRunner) return;
        using var d = new TempUserData();
        await using var host = await Start(d);
        _spotify.MorePlaylists = 40;
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);
        await view.LoadAsync();
        Assert.False(view.IsProblem, view.Message);
        // Liked Songs, the usual two and 40 more: every row is sent, 25 are built until Show more.
        var list = Assert.Single(view.Blocks.OfType<ModListView>());
        Assert.Equal(43, list.Items.Count);
        Assert.Equal(25, list.Shown.Count);
        Assert.Equal("Show the last 18", list.MoreText);
        list.ShowMore.Execute(null);
        Assert.Equal(43, list.Shown.Count);
    }

    /// <summary>Opens every tab of the page and fails with the page's message if any tab could not draw.</summary>
    static async Task EveryTabDraws(ModPageView view, string when)
    {
        await view.LoadAsync();
        Assert.False(view.IsProblem, when + ": " + view.Message);
        foreach (var id in view.Blocks.OfType<ModTabsView>().Single().Tabs.Select(t => t.Id).ToList())
        {
            var tabs = view.Blocks.OfType<ModTabsView>().Single();
            tabs.Selected = tabs.Tabs.Single(t => t.Id == id);
            await tabs.Pending!;
            Assert.False(view.IsProblem, $"{when}, tab {id}: {view.Message}");
        }
    }

    [Fact]
    public async Task Real_Spotify_answers_never_break_the_page_or_the_steps()
    {
        if (OlderRunner) return;
        using var d = new TempUserData();
        await using var host = await Start(d);
        _spotify.Messy = true;
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);

        await EveryTabDraws(view, "a song, with messy lists");
        _spotify.PlayingEpisode = true;
        await EveryTabDraws(view, "a podcast episode");
        Assert.Equal("Episode 12", view.Blocks.OfType<ModMediaView>().Single().Name);
        _spotify.PlayingEpisode = false;
        _spotify.PlayingAd = true;
        await EveryTabDraws(view, "an ad");
        _spotify.PlayingAd = false;
        _spotify.PlayingLocal = true;
        await EveryTabDraws(view, "a file from the PC");

        // Every step that reads a list or what plays copes with null entries, local files and episodes.
        foreach (var step in new[] { "now-playing", "queue-get", "devices", "playlists", "recent", "is-liked" })
            await Do(host, step, new());
        _spotify.PlayingAd = true;
        _spotify.PlayingLocal = false;
        Assert.Equal("", (await Do(host, "now-playing", new()))["spotifyTrack"]);
        // During an ad there is no song to ask about: the step says so in words, it never breaks.
        Assert.StartsWith("Spotify: Is song liked: Nothing is playing", await Fails(host, "is-liked", new()));
        Assert.True(host.Mods.Find("spotify")!.Process!.IsRunning);
    }

    [Fact]
    public async Task Spotify_saying_slow_down_or_failing_shows_a_plain_message_and_backs_off()
    {
        if (OlderRunner) return;
        using var d = new TempUserData();
        await using var host = await Start(d, tick: 1);
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);
        await view.LoadAsync();
        Assert.False(view.IsProblem, view.Message);

        _spotify.Down = true;
        await view.LoadAsync();
        Assert.Contains("Spotify", view.Message ?? AllText(await Page(host)));
        Assert.DoesNotContain("<html", view.Message ?? "");
        Assert.DoesNotContain("Exception", view.Message ?? "");
        _spotify.Down = false;

        // A 429 asks for 30 seconds of quiet: the page and the regular check stop calling until then.
        _spotify.Busy = true;
        await view.LoadAsync();
        var said = view.Message ?? AllText(await Page(host));
        Assert.Contains("slow down", said);
        var calls = Volatile.Read(ref _spotify.Calls);
        for (var i = 0; i < 3; i++) await view.LoadAsync();
        await Task.Delay(2500);
        Assert.Equal(calls, Volatile.Read(ref _spotify.Calls));
        Assert.True(host.Mods.Find("spotify")!.Process!.IsRunning);
    }

    [Fact]
    public async Task A_slow_Spotify_never_gets_the_mod_stopped()
    {
        if (OlderRunner) return;
        using var d = new TempUserData();
        await using var host = await Start(d);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(10);   // what a real Cuetra allows
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);
        _spotify.SlowMs = 3000;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await view.LoadAsync();
        await Do(host, "playlists", new()).ContinueWith(_ => { });
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(25), $"took {clock.Elapsed}");
        // Slow answers make the page say so, but the mod keeps running and works again once Spotify is quick.
        Assert.True(host.Mods.Find("spotify")!.Process!.IsRunning, "Cuetra stopped the mod");
        _spotify.SlowMs = 0;
        await view.LoadAsync();
        Assert.False(view.IsProblem, view.Message);
    }

    [Fact]
    public async Task A_song_from_the_PC_draws_the_page_with_no_heart_and_like_steps_say_why()
    {
        if (OlderRunner) return;
        using var d = new TempUserData();
        await using var host = await Start(d);
        _spotify.PlayingLocal = true;
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);
        await view.LoadAsync();
        // Spotify refuses to say if a file from the PC is liked: the page still draws, with no heart.
        Assert.False(view.IsProblem, view.Message);
        var media = Assert.Single(view.Blocks.OfType<ModMediaView>());
        Assert.Equal("Steam Gardens", media.Name);
        Assert.DoesNotContain(media.Controls, c => c.Label.Contains("Liked"));
        Assert.Contains("file from your PC", await Fails(host, "like", new()));
        Assert.Contains("file from your PC", await Fails(host, "playlist-add", new() { ["playlist"] = "stream" }));
        Assert.Equal(false, (await Do(host, "is-liked", new()))["spotifyLiked"]);
    }

    [Fact]
    public async Task The_Spotify_page_shows_what_plays_with_cover_progress_controls_volume_device_and_tabs()
    {
        if (OlderRunner) return;   // an older Cuetra draws the plain page
        using var d = new TempUserData();
        await using var host = await Start(d);
        var def = host.Mods.Find("spotify")!.Manifest!.Pages.Single();
        var view = new ModPageView(host, new PresentationTests.FakeShell(), "spotify", def);
        ModSliderView.SendDelay = TimeSpan.Zero;
        await view.LoadAsync();
        Assert.False(view.IsProblem, view.Message);

        var media = Assert.Single(view.Blocks.OfType<ModMediaView>());
        Assert.Equal(("Feel It", "Ada, Bo", "Moods \u00b7 from Stream vibes"), (media.Name, media.Subtitle, media.Detail));
        Assert.Equal("https://i.scdn.co/image/big", media.Image);
        Assert.Equal((65.0, 200.0, "1:05", "3:20"), (media.Progress.Value, media.Progress.Max, media.Progress.Text, media.Progress.MaxText));
        Assert.Equal(new[] { "Shuffle is off", "Previous song", "Pause", "Next song", "Repeat is off", "Add to Liked Songs" }, media.Controls.Select(c => c.Label));
        Assert.Equal("\uE769", media.Controls[2].Glyph);
        Assert.Equal(40.0, media.Slider!.Value);
        Assert.Equal(new[] { "Desk PC", "Bo's Phone" }, media.Choice!.Choices);
        Assert.Equal("Desk PC", media.Choice.Value);

        // The progress bar moves by itself while playing, and dragging it jumps there.
        view.Tick(TimeSpan.FromSeconds(2));
        Assert.Equal(67.0, media.Progress.Value);
        media.Progress.Value = 90;
        await media.Progress.Pending!;
        Assert.Contains("seek 90000", Commands());

        // Volume: moved, sent, and a refresh right after does not pull it back while Spotify catches up.
        media = view.Blocks.OfType<ModMediaView>().Single();
        media.Slider!.Value = 70;
        await media.Slider.Pending!;
        Assert.Contains("volume 70", Commands());
        _spotify.Volume = 40;
        await view.LoadAsync(keep: true);
        Assert.Same(media, view.Blocks.OfType<ModMediaView>().Single());
        Assert.Equal(70.0, media.Slider.Value);

        await Pressed(view, media.Controls, "Pause");
        Assert.Contains("pause", Commands());
        media = view.Blocks.OfType<ModMediaView>().Single();
        Assert.Equal("\uE768", media.Controls.Single(c => c.Label == "Play").Glyph);
        await Pressed(view, media.Controls, "Add to Liked Songs");
        Assert.Contains("spotify:track:t1", _spotify.Liked);
        media = view.Blocks.OfType<ModMediaView>().Single();
        Assert.True(media.Controls.Single(c => c.Label == "In your Liked Songs").Active);
        await Pressed(view, media.Controls, "Shuffle is off");
        Assert.True(_spotify.Shuffle);
        await Pressed(view, view.Blocks.OfType<ModMediaView>().Single().Controls, "Repeat is off");
        Assert.Equal("context", _spotify.Repeat);

        media = view.Blocks.OfType<ModMediaView>().Single();
        media.Choice!.Value = "Bo's Phone";
        await media.Choice.Pending!;
        Assert.Equal("d2", _spotify.Device);
        Assert.Equal("Playing on Bo's Phone.", view.Message);

        // Playlists first: Liked Songs, then yours, the one playing marked.
        var list = Assert.Single(view.Blocks.OfType<ModListView>());
        Assert.Equal(new[] { "Liked Songs", "Stream vibes", "Chill" }, list.Items.Select(i => i.Name));
        Assert.True(list.Items[1].Current);
        Assert.Equal("12 songs", list.Items[2].Subtitle);
        await Pressed(view, list.Items[2].Buttons, "Shuffle Chill");
        Assert.Contains("shuffle true", Commands());
        Assert.Contains("play context=spotify:playlist:p2", Commands());
        Assert.Equal("Playing Chill on shuffle.", view.Message);

        // Search: what was typed is sent with the kind, and a result can go in the queue.
        var tabs = view.Blocks.OfType<ModTabsView>().Single();
        Assert.Equal(new[] { "Up next", "Playlists", "Search", "Recently played", "Account" }, tabs.Tabs.Select(t => t.Label));
        tabs.Selected = tabs.Tabs.Single(t => t.Id == "search");
        await tabs.Pending!;
        Assert.Same(tabs, view.Blocks.OfType<ModTabsView>().Single());
        var search = Assert.Single(view.Blocks.OfType<ModSearchView>());
        search.Value = "second";
        await search.SendAsync();
        Assert.Contains("search track second 10", Commands());
        var found = view.Blocks.OfType<ModListView>().Single();
        Assert.Equal("Second Song", found.Items[0].Name);
        await Pressed(view, found.Items[0].Buttons, "Add Second Song to the queue");
        Assert.Contains("queue spotify:track:t2", Commands());
        Assert.Equal("Added Second Song to the queue.", view.Message);
        Assert.Equal("second", view.Blocks.OfType<ModSearchView>().Single().Value);

        tabs = view.Blocks.OfType<ModTabsView>().Single();
        tabs.Selected = tabs.Tabs.Single(t => t.Id == "queue");
        await tabs.Pending!;
        Assert.Equal(new[] { "Second Song", "Feel It" }, view.Blocks.OfType<ModListView>().Single().Items.Select(i => i.Name));

        tabs.Selected = tabs.Tabs.Single(t => t.Id == "account");
        await tabs.Pending!;
        Assert.Contains(view.Blocks.OfType<ModButtonsView>().Single().Buttons, b => b.Label == "Sign out");

        // Spotify closed: the page says what to do and the tabs still work.
        _spotify.Idle = true;
        await view.LoadAsync();
        media = view.Blocks.OfType<ModMediaView>().Single();
        Assert.False(media.HasName);
        Assert.Contains("Spotify is not playing anywhere", media.Empty);
    }

    const string SignInAgain = "Spotify needs your OK for this first. Open Modded > Spotify and press Sign in with Spotify again.";

    [Fact]
    public async Task Volume_device_shuffle_repeat_playlist_and_song_ending_fire_triggers()
    {
        if (OlderRunner) return;   // an older Cuetra has no regular checks
        using var d = new TempUserData();
        await using var host = await Start(d, tick: 1);
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        using var listening = host.Bus.Subscribe("test", (ev, _) =>
        {
            if (ev.Source == "mod.spotify") lock (fired) fired.Add((ev.Type, new Dictionary<string, object?>(ev.Data)));
            return Task.CompletedTask;
        });
        (string Type, Dictionary<string, object?> Data)? Fired(string type) { lock (fired) return fired.LastOrDefault(f => f.Type == type) is { Type: not null } f ? f : null; }

        await ModTests.Until(() => host.Variables.GetGlobal("spotifyDevice")?.Value == "Desk PC");
        Assert.Equal("Stream vibes", host.Variables.GetGlobal("spotifyPlaylist")!.Value);
        Assert.Equal("40", host.Variables.GetGlobal("spotifyVolume")!.Value);

        _spotify.Volume = 55;
        await ModTests.Until(() => Fired("volume-changed") is not null);
        Assert.Equal("40", Convert.ToString(Fired("volume-changed")!.Value.Data["spotifyVolumeBefore"]));
        _spotify.Device = "d2";
        await ModTests.Until(() => Fired("device-changed") is not null);
        Assert.Equal("Desk PC", Fired("device-changed")!.Value.Data["spotifyDeviceBefore"]);
        _spotify.Shuffle = true;
        _spotify.Repeat = "context";
        await ModTests.Until(() => Fired("shuffle-changed") is not null && Fired("repeat-changed") is not null);
        Assert.Equal("all", Fired("repeat-changed")!.Value.Data["spotifyRepeat"]);
        _spotify.Context = "spotify:user:bo:collection";
        await ModTests.Until(() => Fired("playlist-changed") is not null);
        Assert.Equal("Liked Songs", Fired("playlist-changed")!.Value.Data["spotifyPlaylist"]);

        _spotify.Progress = 190000;
        await ModTests.Until(() => Fired("song-ending") is not null);
        Assert.Equal("0:10", Fired("song-ending")!.Value.Data["spotifyRemaining"]);
        await Task.Delay(2500);
        lock (fired) Assert.Single(fired, f => f.Type == "song-ending");
    }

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
        public volatile bool Playing = true, Closed, NoDevice, NoPremium, Deny, RotateRefresh, RevokeAll, Idle, Shuffle;
        public volatile int Volume = 40;
        public volatile string Repeat = "off", Device = "d1", Context = "spotify:playlist:p1";
        public long Progress = 65000;
        public HashSet<string> Liked { get; } = new();
        /// <summary>More playlists after the usual two, like a streamer with many.</summary>
        public int MorePlaylists;
        /// <summary>A song from the streamer's PC is playing: Spotify sends no id and refuses to say if it is liked.</summary>
        public bool PlayingLocal;
        // The shape real Spotify sends for a file from the PC: nulls and empty objects where a song from Spotify has values.
        const string LocalJson = """
            {"album":{"album_type":null,"artists":[],"available_markets":[],"external_urls":{},"href":null,"id":null,"images":[],"name":"Super Mario Odyssey",
              "release_date":null,"release_date_precision":null,"type":"album","uri":null},
             "artists":[{"external_urls":{},"href":null,"id":null,"name":"Koji Kondo","type":"artist","uri":null}],
             "available_markets":[],"disc_number":0,"duration_ms":224000,"explicit":false,"external_ids":{},"external_urls":{},"href":null,"id":null,
             "is_local":true,"name":"Steam Gardens","popularity":0,"preview_url":null,"track_number":0,"type":"track",
             "uri":"spotify:local:Koji+Kondo:Super+Mario+Odyssey:Steam+Gardens:224"}
            """;
        /// <summary>A podcast episode is playing: Spotify sends "show" where a song has "album" and "artists".</summary>
        public volatile bool PlayingEpisode;
        /// <summary>An ad is playing: Spotify sends no item at all.</summary>
        public volatile bool PlayingAd;
        /// <summary>Lists the way real Spotify sends them: null entries, local files, episodes, playlists with no picture.</summary>
        public volatile bool Messy;
        /// <summary>Spotify asks Cuetra to slow down (429) on every Web API call.</summary>
        public volatile bool Busy;
        /// <summary>Spotify is having trouble: a 502 with a web page instead of JSON.</summary>
        public volatile bool Down;
        /// <summary>Every Web API answer waits this long first.</summary>
        public volatile int SlowMs;
        /// <summary>How many Web API calls came in.</summary>
        public int Calls;
        const string EpisodeJson = """
            {"id":"e1","uri":"spotify:episode:e1","type":"episode","name":"Episode 12","duration_ms":3600000,"external_urls":{"spotify":"https://open.spotify.com/episode/e1"},
             "images":[{"url":"https://i.scdn.co/image/e1"}],"show":{"name":"Talk Show","uri":"spotify:show:s1","images":[]}}
            """;
        public string GrantScope = "user-read-playback-state user-modify-playback-state user-read-currently-playing playlist-read-private playlist-modify-private playlist-modify-public user-library-read user-library-modify user-follow-read user-follow-modify user-read-recently-played user-top-read";
        static readonly (string Id, string Name, string Type)[] DeviceList = { ("d1", "Desk PC", "Computer"), ("d2", "Bo's Phone", "Smartphone") };

        string TrackJson(int i)
        {
            var t = _songs[i];
            return $$"""
                {"id":"{{t.Id}}","uri":"spotify:track:{{t.Id}}","type":"track","name":"{{t.Name}}","duration_ms":200000,
                 "artists":[{{string.Join(",", t.Artists.Split(',').Select((a, n) => "{\"name\":" + a + ",\"uri\":\"spotify:artist:ar" + (i + 1) + n + "\"}"))}}],
                 "album":{"name":"{{t.Album}}","uri":"spotify:album:a{{i + 1}}","images":[{"url":"https://i.scdn.co/image/big"},{"url":"https://i.scdn.co/image/small"}]},
                 "external_urls":{"spotify":"https://open.spotify.com/track/{{t.Id}}"} }
                """;
        }

        string PlaylistJson(string id, string name) =>
            $$"""{"id":"{{id}}","uri":"spotify:playlist:{{id}}","type":"playlist","name":"{{name}}","images":[{"url":"https://i.scdn.co/image/{{id}}"}],"external_urls":{"spotify":"https://open.spotify.com/playlist/{{id}}"},"items":{"total":12} }""";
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
            if (path.StartsWith("/v1/", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Calls);
                if (SlowMs > 0) await Task.Delay(SlowMs);
                if (Busy || Down)
                {
                    c.Response.StatusCode = Busy ? 429 : 502;
                    if (Busy) c.Response.Headers["Retry-After"] = "30";
                    c.Response.ContentType = Busy ? "application/json" : "text/html";
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Busy ? "" : "<html><body><h1>502 Bad Gateway</h1></body></html>"));
                    c.Response.Close();
                    return;
                }
            }
            var (status, text, location) = Handle(c.Request.HttpMethod, path, c.Request.QueryString, Form(body), c.Request.Headers["Authorization"], body);
            c.Response.StatusCode = status;
            if (location is not null) c.Response.RedirectLocation = location;
            var bytes = Encoding.UTF8.GetBytes(text);
            c.Response.ContentType = "application/json";
            await c.Response.OutputStream.WriteAsync(bytes);
            c.Response.Close();
        }

        static Dictionary<string, string> Form(string body) => body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");

        (int, string, string?) Handle(string method, string path, System.Collections.Specialized.NameValueCollection query, Dictionary<string, string> form, string? auth, string raw)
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
                        if (Closed || Idle) return (204, "", null);
                        var item = PlayingAd ? "null" : PlayingEpisode ? EpisodeJson : PlayingLocal ? LocalJson : TrackJson(_song);
                        var playingType = PlayingAd ? "ad" : PlayingEpisode ? "episode" : "track";
                        var device = DeviceList.First(d => d.Id == Device);
                        return (200, $$"""
                            {"is_playing":{{(Playing ? "true" : "false")}},"progress_ms":{{(PlayingAd ? "null" : Progress)}},"currently_playing_type":"{{playingType}}",
                             "shuffle_state":{{(Shuffle ? "true" : "false")}},"repeat_state":"{{Repeat}}",
                             "context":{{(PlayingLocal || PlayingAd ? "null" : $$$"""{"type":"{{{Context.Split(':')[1]}}}","uri":"{{{Context}}}","external_urls":{"spotify":"https://open.spotify.com/{{{Context.Split(':')[1]}}}/{{{Context.Split(':')[2]}}}"} }""")}},
                             "device":{"id":"{{device.Id}}","name":"{{device.Name}}","type":"{{device.Type}}","volume_percent":{{Volume}}},
                             "item":{{item}}
                            }
                            """, null);
                    case ("GET", "/v1/me/player/devices"):
                        return (200, "{\"devices\":[" + (Messy ? """{"id":null,"name":"Kitchen speaker","type":"Speaker","is_active":false,"is_restricted":true,"volume_percent":null},""" : "") + string.Join(",", DeviceList.Select(d => $$"""{"id":"{{d.Id}}","name":"{{d.Name}}","type":"{{d.Type}}","is_active":{{(!Idle && d.Id == Device ? "true" : "false")}}}""")) + "]}", null);
                    case ("GET", "/v1/me/player/queue"):
                        if (Messy) return (200, "{\"currently_playing\":null,\"queue\":[" + LocalJson + "," + EpisodeJson + ",null," + TrackJson(1) + "]}", null);
                        return (200, "{\"currently_playing\":" + TrackJson(_song) + ",\"queue\":[" + TrackJson((_song + 1) % _songs.Length) + "," + TrackJson(_song) + "]}", null);
                    case ("GET", "/v1/me/playlists"):
                        if (Messy) return (200, """{"items":[null,{"id":"p8","uri":"spotify:playlist:p8","type":"playlist","name":"No picture","images":null,"external_urls":{},"items":{"total":0},"owner":null}],"next":null}""", null);
                        return (200, "{\"items\":[" + PlaylistJson("p1", "Stream vibes") + "," + PlaylistJson("p2", "Chill")
                            + string.Concat(Enumerable.Range(1, MorePlaylists).Select(n => "," + PlaylistJson("m" + n, "Mix " + n))) + "],\"next\":null}", null);
                    case ("GET", "/v1/playlists/p1"):
                        return (200, PlaylistJson("p1", "Stream vibes"), null);
                    case ("GET", "/v1/albums/a9"):
                        return (200, """{"id":"a9","uri":"spotify:album:a9","type":"album","name":"Night Drive","artists":[{"name":"Dee","uri":"spotify:artist:ar9"}],"external_urls":{"spotify":"https://open.spotify.com/album/a9"}}""", null);
                    case ("GET", "/v1/tracks/t2"):
                        return (200, TrackJson(1), null);
                    case ("GET", "/v1/search"):
                    {
                        var type = query["type"];
                        if (query["q"] == "nothing at all") return (200, "{\"" + type + "s\":{\"items\":[]}}", null);
                        var items = type switch
                        {
                            "track" => TrackJson(1) + "," + TrackJson(0),
                            // Spotify leaves null where it will not show a playlist.
                            "playlist" => "null," + PlaylistJson("p7", "Found list"),
                            "album" => """{"id":"a9","uri":"spotify:album:a9","type":"album","name":"Night Drive","artists":[{"name":"Dee"}]}""",
                            _ => """{"id":"ar9","uri":"spotify:artist:ar9","type":"artist","name":"Dee"}""",
                        };
                        Commands.Add($"search {type} {query["q"]} {query["limit"]}");
                        return (200, "{\"" + type + "s\":{\"items\":[" + items + "]}}", null);
                    }
                    case ("GET", "/v1/me/library/contains") when query["uris"]!.StartsWith("spotify:local:"):
                        return (400, "{\"error\":{\"status\":400,\"message\":\"Invalid Spotify URI: " + query["uris"] + "\"}}", null);
                    case ("GET", "/v1/me/library/contains"):
                        return (200, "[" + (Liked.Contains(query["uris"]!) ? "true" : "false") + "]", null);
                    case ("PUT", "/v1/me/library"):
                        Liked.Add(query["uris"]!); Commands.Add("save " + query["uris"]); return (200, "", null);
                    case ("DELETE", "/v1/me/library"):
                        Liked.Remove(query["uris"]!); Commands.Add("unsave " + query["uris"]); return (200, "", null);
                    case ("GET", "/v1/me/player/recently-played"):
                        if (Messy) return (200, "{\"items\":[{\"track\":null},{\"track\":" + LocalJson + "},{\"track\":" + TrackJson(0) + "}]}", null);
                        return (200, "{\"items\":[{\"track\":" + TrackJson(1) + "},{\"track\":" + TrackJson(0) + "}]}", null);
                    case ("GET", "/v1/me/top/tracks"):
                        Commands.Add("top tracks " + query["time_range"]);
                        return (200, "{\"items\":[" + TrackJson(0) + "," + TrackJson(1) + "]}", null);
                    case ("GET", "/v1/me/top/artists"):
                        return (200, """{"items":[{"name":"Ada","type":"artist","uri":"spotify:artist:ar10"},{"name":"Cy","type":"artist","uri":"spotify:artist:ar20"}]}""", null);
                    case ("POST", "/v1/me/playlists"):
                    {
                        var made = Newtonsoft.Json.Linq.JObject.Parse(raw);
                        Commands.Add($"create {made["name"]} public={made["public"]}");
                        return (201, """{"id":"new1","uri":"spotify:playlist:new1","name":"Made","external_urls":{"spotify":"https://open.spotify.com/playlist/new1"}}""", null);
                    }
                }
                if (path.StartsWith("/v1/playlists/", StringComparison.Ordinal) && path.EndsWith("/items", StringComparison.Ordinal))
                {
                    var id = path.Split('/')[3];
                    var sent = Newtonsoft.Json.Linq.JObject.Parse(raw);
                    if (method == "POST") { Commands.Add($"add {id} {sent["uris"]![0]}"); return (201, """{"snapshot_id":"s2"}""", null); }
                    if (method == "DELETE") { Commands.Add($"remove {id} {sent["items"]![0]!["uri"]}"); return (200, """{"snapshot_id":"s3"}""", null); }
                }
                if (NoPremium) return (403, """{"error":{"status":403,"message":"Player command failed: Premium required","reason":"PREMIUM_REQUIRED"}}""", null);
                if (NoDevice || Closed) return (404, """{"error":{"status":404,"message":"Player command failed: No active device found","reason":"NO_ACTIVE_DEVICE"}}""", null);
                switch (method, path)
                {
                    case ("PUT", "/v1/me/player/play"):
                    {
                        if (Idle && query["device_id"] is null) return (404, """{"error":{"status":404,"message":"Player command failed: No active device found","reason":"NO_ACTIVE_DEVICE"}}""", null);
                        if (query["device_id"] is { } on) { Device = on; Idle = false; }
                        Playing = true;
                        if (raw.Length == 0) { Commands.Add("play"); return (204, "", null); }
                        var sent = Newtonsoft.Json.Linq.JObject.Parse(raw);
                        var what = sent["context_uri"] is { } ctx ? "context=" + ctx : "uris=" + string.Join(",", sent["uris"]!);
                        if (sent["context_uri"] is not null) Context = (string)sent["context_uri"]!;
                        Commands.Add($"play {what}{(sent["offset"]?["position"] is { } o ? " offset=" + o : "")}{(query["device_id"] is { } d ? " on " + d : "")}");
                        return (204, "", null);
                    }
                    case ("PUT", "/v1/me/player/seek"): Progress = long.Parse(query["position_ms"]!); Commands.Add("seek " + Progress); return (204, "", null);
                    case ("PUT", "/v1/me/player/volume"): Volume = int.Parse(query["volume_percent"]!); Commands.Add("volume " + Volume); return (204, "", null);
                    case ("PUT", "/v1/me/player/shuffle"): Shuffle = query["state"] == "true"; Commands.Add("shuffle " + query["state"]); return (204, "", null);
                    case ("PUT", "/v1/me/player/repeat"): Repeat = query["state"]!; Commands.Add("repeat " + Repeat); return (204, "", null);
                    case ("POST", "/v1/me/player/queue"): Commands.Add("queue " + query["uri"]); return (204, "", null);
                    case ("PUT", "/v1/me/player"):
                    {
                        var sent = Newtonsoft.Json.Linq.JObject.Parse(raw);
                        Device = (string)sent["device_ids"]![0]!;
                        Commands.Add($"transfer {Device} play={sent["play"]}");
                        return (204, "", null);
                    }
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
            var more = (refresh is null ? "" : ",\"refresh_token\":\"" + refresh + "\"") + ",\"scope\":\"" + GrantScope + "\"";
            return "{\"access_token\":\"" + Access + "\",\"token_type\":\"Bearer\",\"expires_in\":3600" + more + "}";
        }

        public void Dispose() => _server.Close();
    }
}
