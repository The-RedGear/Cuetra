using System.Diagnostics;
using System.Net.Http;
using System.Text.RegularExpressions;

/// <summary>
/// The Spotify mod: sign in once on Modded > Spotify, then recipes can read what is playing,
/// control playback, and react when the song changes. docs/spotify.md explains it for streamers.
///
/// It runs on every Cuetra with mods. Where Cuetra has them (#if CUETRA_MOD_TICK, CUETRA_MOD_SECRETS),
/// it checks Spotify every few seconds and keeps the sign-in in Cuetra's secret store. On an older
/// Cuetra it checks whenever a step runs or the page is drawn, and keeps the sign-in in its data
/// folder, encrypted for this Windows account (TokenFile).
/// </summary>
public partial class SpotifyMod : CuetraMod
{
    const string RefreshSecret = "refresh";
    const string Dashboard = "https://developer.spotify.com/dashboard";
    static readonly Regex ClientIdPattern = new("^[0-9a-fA-F]{32}$");

    /// <summary>The variables kept as globals, so %spotifyTrack% works in any recipe without a step.</summary>
    static readonly string[] GlobalNames = { "spotifyHasSong", "spotifyTrack", "spotifyArtist", "spotifyAlbum", "spotifyUrl", "spotifyCover", "spotifyPlaying",
        "spotifyVolume", "spotifyShuffle", "spotifyRepeat", "spotifyPlaylist", "spotifyDevice" };

    /// <summary>Song ending fires this long before the end.</summary>
    const long EndingMs = 15_000;

    SpotifySettings _settings = new();
    SpotifyClient _spotify = null!;
    SignIn? _signIn;
    string? _signInProblem;

    // What the last tick saw, to fire triggers on a change. Null until the first look after starting,
    // so turning Cuetra on never fires Song changed for a song that was already playing.
    bool _looked;
    NowPlaying? _last;
    readonly Dictionary<string, string> _globals = new();

    public override void Start()
    {
        _settings = Show.Data.Load<SpotifySettings>("settings");
        _spotify = new SpotifyClient(() => _settings, LoadToken, SaveToken, () => Show.Now);
    }

#if CUETRA_MOD_SECRETS
    string? LoadToken()
    {
        if (Show.Secrets.Load(RefreshSecret) is { Length: > 0 } token) return token;
        // Signed in on an older Cuetra: move the sign-in into the secret store.
        if (TokenFile.Load(Show.Data) is not { } old) return null;
        Show.Secrets.Save(RefreshSecret, old);
        TokenFile.Save(Show.Data, null);
        return old;
    }

    void SaveToken(string? token)
    {
        Show.Secrets.Save(RefreshSecret, token);
        TokenFile.Save(Show.Data, null);   // an older Cuetra's copy must never come back after a sign-out
    }
#else
    string? LoadToken() => TokenFile.Load(Show.Data);

    void SaveToken(string? token) => TokenFile.Save(Show.Data, token);
#endif

    public override void Stop()
    {
        _signIn?.Dispose();
        _spotify?.Dispose();
    }

    bool SetUp => _settings.ClientId.Length > 0;
    bool SignedIn => SetUp && !string.IsNullOrEmpty(LoadToken());

    void SaveSettings() => Show.Data.Save("settings", _settings);

    // ------------------------------------------------------------------ sign-in

    void BeginSignIn()
    {
        if (!SetUp) throw new ModFailed("Put in your Spotify app's Client ID first.");
        _signIn?.Dispose();
        _signInProblem = null;
        _signIn = SignIn.Begin(_settings, Show.Now);
        Open(_signIn.Url);
    }

    /// <summary>Picks up the browser's answer, if it came. Runs on every tick and page draw.</summary>
    void FinishSignIn()
    {
        if (_signIn is not { } signIn) return;
        var (code, error) = signIn.Result;
        if (code is null && error is null)
        {
            if (!signIn.TimedOut(Show.Now)) return;
            error = "nobody finished it in the browser within 5 minutes.";
        }
        _signIn = null;
        signIn.Dispose();
        if (error is not null)
        {
            _signInProblem = $"Signing in to Spotify did not work: {error} Press Sign in with Spotify to try again.";
            Show.Warn(_signInProblem);
            return;
        }
        try
        {
            _spotify.FinishSignIn(code!, signIn.Verifier, signIn.Redirect);
            var me = _spotify.Call(HttpMethod.Get, "/me");
            _settings.Account = (string?)me.Get("display_name") is { Length: > 0 } name ? name : (string?)me.Get("id") ?? "your account";
            _settings.UserId = (string?)me.Get("id");
            SaveSettings();
            _looked = false;
            Show.Log($"Signed in to Spotify as {_settings.Account}.");
        }
        catch (ModFailed ex)
        {
            _signInProblem = ex.Message;
            Show.Warn($"Signing in to Spotify did not work: {ex.Message}");
        }
    }

    void SignOut()
    {
        SaveToken(null);
        _spotify.Forget();
        _settings.Account = null;
        SaveSettings();
        _looked = false;
        _last = null;
        Show.Log("Signed out of Spotify.");
    }

    void Open(string url)
    {
        if (!_settings.OpenBrowser) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Show.Warn($"Could not open your browser ({ex.Message}). Copy the link from Modded > Spotify instead.");
        }
    }

    // ------------------------------------------------------------------ Spotify

    NowPlaying? _seen;
    long _seenAt;
    bool _seenFresh;

    /// <summary>
    /// What plays. Episodes need asking for, or Spotify sends nothing while a podcast plays. A look from the last
    /// second is reused, so the regular check and the page do not both ask Spotify the same thing.
    /// </summary>
    NowPlaying? Now()
    {
        if (_seenFresh && Environment.TickCount64 - _seenAt < 1000) return _seen;
        _seen = NowPlaying.From(_spotify.Call(HttpMethod.Get, "/me/player?additional_types=track,episode"));
        _seenAt = Environment.TickCount64;
        _seenFresh = true;
        return _seen;
    }

    void Changed() => _seenFresh = false;

    void Play() { Changed(); _spotify.Call(HttpMethod.Put, "/me/player/play"); }
    void Pause() { Changed(); _spotify.Call(HttpMethod.Put, "/me/player/pause"); }
    void Next() { Changed(); _spotify.Call(HttpMethod.Post, "/me/player/next"); }
    void Previous() { Changed(); _spotify.Call(HttpMethod.Post, "/me/player/previous"); }

    /// <summary>Plays or pauses, and gives back whether it plays now.</summary>
    bool Toggle()
    {
        var now = Now();
        if (now?.Playing == true) { Pause(); return false; }
        Play();
        return true;
    }

    // ------------------------------------------------------------------ steps

    public override void RunStep(StepCall step)
    {
        using var _ = _spotify.Begin();
        Changed();
        RunStepNow(step);
    }

    void RunStepNow(StepCall step)
    {
        FinishSignIn();
        if (!SignedIn) throw new ModFailed(SpotifyClient.NotSignedIn);
        if (!step.Simulated) CheckWithoutTicks();
        switch (step.Step)
        {
            case "now-playing":
            {
                var now = Now();
                foreach (var (name, value) in Variables(now)) step.Set(name, value);
                break;
            }
            case "play":
                if (Simulate(step, "play")) break;
                if (Now()?.Playing != true) Play();
                break;
            case "pause":
                if (Simulate(step, "pause")) break;
                if (Now()?.Playing == true) Pause();
                break;
            case "toggle":
                if (Simulate(step, "play or pause")) break;
                step.Set("spotifyPlaying", Toggle());
                break;
            case "next":
                if (Simulate(step, "skip to the next song")) break;
                Next();
                break;
            case "previous":
                if (Simulate(step, "go back to the previous song")) break;
                Previous();
                break;
            default:
                if (!RunControl(step)) base.RunStep(step);
                break;
        }
    }

    /// <summary>In a test run, says what would happen and changes nothing.</summary>
    bool Simulate(StepCall step, string what)
    {
        if (!step.Simulated) return false;
        Show.Log($"[simulated] Spotify would {what}.");
        return true;
    }

    // ------------------------------------------------------------------ every few seconds

#if CUETRA_MOD_TICK
    public override void OnTick()
    {
        using var _ = _spotify.Begin();
        Check();
    }

    void CheckWithoutTicks() { }
#else
    DateTimeOffset _checked;

    /// <summary>A Cuetra without regular checks: look now, at most every 3 seconds, so triggers and globals still follow.</summary>
    void CheckWithoutTicks()
    {
        if (Show.Now - _checked < TimeSpan.FromSeconds(3)) return;
        _checked = Show.Now;
        try { Check(); }
        catch (ModFailed) { }   // the step or page that asked says what went wrong
    }
#endif

    void Check()
    {
        FinishSignIn();
        if (!SignedIn) return;
        var now = Now();
        var vars = Variables(now);
        PublishGlobals(vars);
        var before = _last;
        var looked = _looked;
        _last = now;
        _looked = true;
        if (!looked) return;

        if (now?.HasSong == true && now.Id != before?.Id)
            Show.Trigger("song-changed", vars);
        var wasPlaying = before?.Playing ?? false;
        var playing = now?.Playing ?? false;
        if (playing && !wasPlaying) Show.Trigger("playback-started", vars);
        else if (!playing && wasPlaying) Show.Trigger("playback-paused", vars);
        if (now is null || before is null) return;

        if (now.Volume != before.Volume && now.Volume is not null)
            Show.Trigger("volume-changed", With(vars, "spotifyVolumeBefore", before.Volume is { } v ? v : ""));
        if (now.Device != before.Device && now.Device.Length > 0)
            Show.Trigger("device-changed", With(vars, "spotifyDeviceBefore", before.Device));
        if (now.Shuffle != before.Shuffle) Show.Trigger("shuffle-changed", vars);
        if (now.Repeat != before.Repeat) Show.Trigger("repeat-changed", vars);
        if (now.ContextUri != before.ContextUri && now.ContextUri.Length > 0) Show.Trigger("playlist-changed", vars);
        // Once per song: while playing, within the last 15 seconds, of a song long enough to have an end worth marking.
        if (playing && now.HasSong && now.LengthMs > 2 * EndingMs && now.LengthMs - now.ProgressMs <= EndingMs && _endingSaid != now.Id)
        {
            _endingSaid = now.Id;
            Show.Trigger("song-ending", vars);
        }
    }

    string? _endingSaid;
    readonly Dictionary<string, string> _contextNames = new();

    static Dictionary<string, object?> With(Dictionary<string, object?> vars, string name, object? value) => new(vars) { [name] = value };

    /// <summary>The now playing variables, plus %spotifyPlaylist%: the name of the playlist, album or artist it plays from.</summary>
    Dictionary<string, object?> Variables(NowPlaying? now)
    {
        var vars = NowPlaying.Variables(now);
        vars["spotifyPlaylist"] = now is null ? "" : ContextName(now);
        return vars;
    }

    /// <summary>Looked up once per playlist, album or artist. Empty when Spotify will not say.</summary>
    string ContextName(NowPlaying now)
    {
        if (now.ContextUri.Length == 0) return "";
        if (_contextNames.TryGetValue(now.ContextUri, out var known)) return known;
        var id = now.ContextUri.Split(':').Last();
        var name = now.ContextUri.EndsWith(":collection", StringComparison.Ordinal) ? "Liked Songs"
            : now.ContextType == "album" ? now.Album
            : "";
        if (name.Length == 0 && now.ContextType is "playlist" or "artist")
        {
            // Only the name: a whole playlist can be hundreds of KB. A failed look is tried again later, not kept as empty.
            if (!_spotify.HasTime(3)) return "";
            try { name = (string?)_spotify.Call(HttpMethod.Get, (now.ContextType == "playlist" ? "/playlists/" : "/artists/") + id + "?fields=name").Get("name") ?? ""; }
            catch (ModFailed) { return ""; }
        }
        return _contextNames[now.ContextUri] = name;
    }

    /// <summary>Keeps %spotifyTrack% and friends as globals, writing only what changed. Kept until Cuetra closes.</summary>
    void PublishGlobals(Dictionary<string, object?> vars)
    {
        foreach (var name in GlobalNames)
        {
            var value = vars[name];
            var text = value is bool b ? (b ? "true" : "false") : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            if (_globals.TryGetValue(name, out var had) && had == text) continue;
            Show.SetGlobal(name, text, remember: false);
            _globals[name] = text;
        }
    }

    // ------------------------------------------------------------------ the page

    public override Page GetPage(PageCall call)
    {
        using var _ = _spotify.Begin();
        Changed();   // the page always shows a fresh look; only the regular check reuses one
        return PageNow(call);
    }

    Page PageNow(PageCall call)
    {
        FinishSignIn();
        if (SignedIn) CheckWithoutTicks();
        var page = new Page("Spotify");

        if (!SetUp)
        {
            page.Text = "Connect your Spotify once. It takes about two minutes.";
            page.Paragraph(
                "1. Press Open Spotify dashboard, sign in, and press Create app.\n"
                + "2. Give it any name and description. Under Redirect URIs, paste the address below and press Add. Tick Web API, agree, and press Save.\n"
                + "3. Copy the Client ID from your new app into the box below.",
                "Make your Spotify app");
            page.Buttons(new Button("dashboard", "Open Spotify dashboard"));
            page.Form("Your Spotify app", "save-app", "Save")
                .Text("redirect", "Redirect URI to paste", _settings.Redirect, help: "Copy this into your Spotify app exactly as it is.")
                .Text("clientId", "Client ID", help: "32 letters and digits, on your app's page on developer.spotify.com.");
            page.Paragraph("Spotify only lets one person's own app connect, so each streamer makes their own. Controlling playback needs Spotify Premium.", "Why");
            return page;
        }

        if (_signIn is { } waiting)
        {
            page.Text = "Finish signing in in your browser, then come back here.";
            page.Buttons(new Button("refresh", "I signed in", Primary: true));
            page.Form("Browser did not open?", "cancel", "Cancel sign-in")
                .Text("link", "Open this link", waiting.Url);
            return page;
        }

        if (!SignedIn)
        {
            page.Text = _signInProblem ?? "Your Spotify app is ready. Sign in to connect your account.";
            page.Buttons(new Button("sign-in", "Sign in with Spotify", Primary: true), new Button("change-app", "Change Spotify app"));
            return page;
        }

#if CUETRA_MOD_MEDIA
        return Player(page);
#else
        page.Text = $"Signed in as {_settings.Account}.";
        if (!_spotify.Allows("user-library-read"))
        {
            page.Paragraph("This Spotify mod can now play playlists, change the volume, like songs and more. Spotify needs your OK for that once: press Sign in with Spotify.", "New controls");
            page.Buttons(new Button("sign-in", "Sign in with Spotify", Primary: true));
        }
        try
        {
            var now = Now();
            page.Stats(
                ("Status", now is null ? "Spotify closed" : now.Playing ? "Playing" : "Paused"),
                ("Device", now?.Device is { Length: > 0 } d ? d : "None"),
                ("Volume", now?.Volume is { } v ? v + "%" : "-"));
            var table = page.Table("Now playing", "Song", "Artist", "Time").Empty("Nothing is playing. Play a song in Spotify.");
            if (now?.HasSong == true) table.Row(now.Track, now.Artist, $"{NowPlaying.Clock(now.ProgressMs)} / {NowPlaying.Clock(now.LengthMs)}");
            page.Buttons(
                new Button("previous", "Previous"),
                new Button("toggle", now?.Playing == true ? "Pause" : "Play", Primary: true),
                new Button("next", "Next"),
                new Button("refresh", "Refresh"));
        }
        catch (ModFailed ex)
        {
            page.Paragraph(ex.Message, "Spotify");
            page.Buttons(new Button("refresh", "Refresh"));
        }
        page.Paragraph("Use the Spotify steps under Add > Modded > Spotify, and the triggers Song changed, Playback started and Playback paused. %spotifyTrack%, %spotifyArtist% and the other Spotify variables also work in any recipe.", "In recipes");
        page.Buttons(new Button("sign-out", "Sign out", Confirm: "Sign out of Spotify? Spotify steps stop working until you sign in again."),
            new Button("change-app", "Change Spotify app", Confirm: "Sign out and put in another Spotify app's Client ID?"));
        return page;
#endif
    }

    public override string? OnButton(PageCall call)
    {
        using var _ = _spotify.Begin();
        Changed();
        return ButtonNow(call);
    }

    string? ButtonNow(PageCall call)
    {
        switch (call.Action)
        {
            case "dashboard":
                Open(Dashboard);
                return null;
            case "save-app":
            {
                var id = call.Value("clientId").Trim();
                if (!ClientIdPattern.IsMatch(id))
                    throw new ModFailed("That is not a Client ID. It is 32 letters and digits, on your app's page on developer.spotify.com.");
                _settings.ClientId = id;
                SaveSettings();
                return "Saved. Now press Sign in with Spotify.";
            }
            case "sign-in":
                BeginSignIn();
                return "Finish signing in in your browser.";
            case "cancel":
                _signIn?.Dispose();
                _signIn = null;
                return "Sign-in canceled.";
            case "sign-out":
                SignOut();
                return "Signed out of Spotify.";
            case "change-app":
                if (SignedIn) SignOut();
                _settings.ClientId = "";
                SaveSettings();
                return null;
            case "toggle":
                return Toggle() ? "Playing." : "Paused.";
            case "next":
                Next();
                return "Skipped to the next song.";
            case "previous":
                Previous();
                return "Back to the previous song.";
            case "refresh":
                return null;
            default:
#if CUETRA_MOD_MEDIA
                return PlayerButton(call);
#else
                return null;
#endif
        }
    }
}
