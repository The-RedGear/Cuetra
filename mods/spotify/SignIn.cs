using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

/// <summary>
/// One browser sign-in, the way Spotify asks desktop apps to sign in (PKCE, no client secret).
/// It listens on 127.0.0.1, so only this PC can answer, until Spotify sends the browser back with
/// a code. That happens on its own thread: the mod picks the code up on its next tick or page draw,
/// since only the mod's own calls may reach Cuetra.
/// </summary>
public sealed class SignIn : IDisposable
{
    /// <summary>
    /// Everything the mod's steps use. Adding one here means streamers sign in once more, and the
    /// steps that need it say so (SpotifyClient.SignInAgain) until they do.
    /// </summary>
    public const string Scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing"
        + " playlist-read-private playlist-modify-private playlist-modify-public"
        + " user-library-read user-library-modify user-follow-read user-follow-modify"
        + " user-read-recently-played user-top-read";
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    string? _code, _error;

    SignIn(TcpListener listener, string verifier, string state, string url, string redirect, DateTimeOffset started)
    {
        _listener = listener;
        Verifier = verifier;
        State = state;
        Url = url;
        Redirect = redirect;
        Started = started;
    }

    public string Verifier { get; }
    public string State { get; }

    /// <summary>The Spotify page that asks the streamer to allow Cuetra.</summary>
    public string Url { get; }
    public string Redirect { get; }
    public DateTimeOffset Started { get; }

    public bool TimedOut(DateTimeOffset now) => now - Started > Patience;

    /// <summary>The code once Spotify sent the browser back, or why it did not work. Both null while waiting.</summary>
    public (string? Code, string? Error) Result
    {
        get { lock (_gate) return (_code, _error); }
    }

    public static SignIn Begin(SpotifySettings settings, DateTimeOffset now)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var challenge = Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var url = settings.AccountsUrl.TrimEnd('/') + "/authorize"
            + "?client_id=" + Uri.EscapeDataString(settings.ClientId)
            + "&response_type=code"
            + "&redirect_uri=" + Uri.EscapeDataString(settings.Redirect)
            + "&code_challenge_method=S256"
            + "&code_challenge=" + challenge
            + "&state=" + state
            + "&scope=" + Uri.EscapeDataString(Scopes);

        var listener = new TcpListener(IPAddress.Loopback, settings.Port);
        try { listener.Start(); }
        catch (SocketException)
        {
            throw new ModFailed($"Another program is using port {settings.Port} on this PC, so Spotify cannot send you back to Cuetra. Close it, or restart your PC, and try again.");
        }
        var signIn = new SignIn(listener, verifier, state, url, settings.Redirect, now);
        _ = Task.Run(signIn.ListenAsync);
        return signIn;
    }

    async Task ListenAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                using var stream = client.GetStream();
                stream.ReadTimeout = 5000;
                string request;
                // Browsers open spare connections that never send anything: skip those and keep waiting.
                try { request = ReadHead(stream); }
                catch (Exception ex) when (ex is IOException or SocketException) { continue; }
                var target = request.Split(' ').ElementAtOrDefault(1) ?? "";
                var question = target.IndexOf('?');
                var path = question < 0 ? target : target[..question];
                if (path != "/callback")
                {
                    Answer(stream, 404, "Not here.");
                    continue;
                }
                var query = Query(question < 0 ? "" : target[(question + 1)..]);
                query.TryGetValue("state", out var state);
                query.TryGetValue("code", out var code);
                query.TryGetValue("error", out var error);
                if (state != State)
                {
                    // Not the sign-in Cuetra started: an old tab, or another page. Keep waiting.
                    Answer(stream, 400, "This sign-in link is old. Go back to Cuetra and press Sign in with Spotify again.");
                    continue;
                }
                lock (_gate)
                {
                    if (!string.IsNullOrEmpty(code)) _code = code;
                    else _error = error == "access_denied" ? "you pressed Cancel on Spotify's page." : $"Spotify said: {error ?? "no code"}.";
                }
                Answer(stream, 200, _code is not null
                    ? "Spotify is connected to Cuetra. You can close this tab."
                    : "Spotify was not connected. Go back to Cuetra to try again.");
                return;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            lock (_gate) _error ??= $"the browser could not reach Cuetra ({ex.Message}).";
        }
    }

    static string ReadHead(Stream stream)
    {
        var bytes = new List<byte>();
        var buffer = new byte[1];
        while (bytes.Count < 16 * 1024 && stream.Read(buffer, 0, 1) == 1)
        {
            bytes.Add(buffer[0]);
            var n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n') break;
        }
        var text = System.Text.Encoding.ASCII.GetString(bytes.ToArray());
        var end = text.IndexOf("\r\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    static Dictionary<string, string> Query(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? part : part[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }

    static void Answer(Stream stream, int status, string message)
    {
        var html = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Cuetra</title></head>"
            + "<body style=\"font-family:Poppins,Segoe UI,sans-serif;background:#16161a;color:#f2f2f2;display:flex;align-items:center;justify-content:center;height:100vh;margin:0\">"
            + "<p style=\"font-size:20px\">" + WebUtility.HtmlEncode(message) + "</p></body></html>";
        var body = System.Text.Encoding.UTF8.GetBytes(html);
        var head = System.Text.Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 404 ? "Not Found" : "Bad Request")}\r\n"
            + "Content-Type: text/html; charset=utf-8\r\n"
            + $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        stream.Write(head);
        stream.Write(body);
        stream.Flush();
    }

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch (SocketException) { }
    }
}
