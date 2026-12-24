using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>Streamer account reads, bot account sends: against a local fake Twitch that accepts many sockets.</summary>
public class TwitchAccountsTests
{
    [Fact]
    public async Task Bot_account_sends_replies_and_its_own_messages_never_trigger_recipes()
    {
        await using var server = await MultiServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        using var http = new HttpClient(new FakeValidate());
        await using var twitch = new TwitchIntegration(host, http, server.Uri);

        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "streamer-token" }, TwitchRole.Streamer);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "pinkpinion", UserId = "2", AccessToken = "bot-token" }, TwitchRole.Bot);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });

        Assert.Equal("theredgear", twitch.EffectiveChannel); // channel comes from the streamer sign-in
        await twitch.ConnectAsync();

        var streamer = await server.SessionAsync("theredgear");
        var bot = await server.SessionAsync("pinkpinion");
        Assert.Equal("JOIN #theredgear", await streamer.NextAsync(l => l.StartsWith("JOIN")));
        Assert.Equal("JOIN #theredgear", await bot.NextAsync(l => l.StartsWith("JOIN")));
        await streamer.SendAsync(":tmi.twitch.tv ROOMSTATE #theredgear");
        await bot.SendAsync(":tmi.twitch.tv ROOMSTATE #theredgear");
        await Until(() => twitch.Writer.IsJoined && twitch.Reader.IsJoined);
        Assert.Contains("Bot pinkpinion sends messages", host.Chat.Connections.Single().Detail);

        await streamer.SendAsync("@display-name=Alice;id=m-1;user-id=77 :alice!alice@alice.tmi.twitch.tv PRIVMSG #theredgear :!hello");
        Assert.Equal("@reply-parent-msg-id=m-1 PRIVMSG #theredgear :Hi Alice, welcome in!", await bot.NextAsync(l => l.Contains("PRIVMSG")));

        // Twitch shows the bot's message to the streamer connection like anyone else's.
        await streamer.SendAsync("@display-name=PinkPinion;id=m-2;user-id=2 :pinkpinion!pinkpinion@pinkpinion.tmi.twitch.tv PRIVMSG #theredgear :!hello");
        await Until(() => host.Chat.History.Any(m => m.Id == "m-2"));
        await host.Runtime.DrainAsync();
        Assert.True(host.Chat.History.Single(m => m.Id == "m-2").IsSelf);
        Assert.Single(host.Runtime.History.Recent(), r => r.RecipeId == "hello");
        Assert.False(streamer.Saw(l => l.Contains("PRIVMSG")), "the streamer connection must not send when a bot is joined");

        // Raw traffic for the Console hides tokens.
        var raw = new List<string>();
        twitch.Reader.RawLine += (l, _) => { lock (raw) raw.Add(l); };
        await twitch.ConnectAsync();
        await Until(() => { lock (raw) return raw.Any(l => l.StartsWith("PASS")); });
        lock (raw) Assert.Equal("PASS oauth:********", raw.First(l => l.StartsWith("PASS")));
    }

    [Fact]
    public async Task Without_any_account_or_channel_connect_explains_what_to_do()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        using var http = new HttpClient(new FakeValidate());
        await using var twitch = new TwitchIntegration(host, http);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => twitch.ConnectAsync());
        Assert.Contains("Sign in with your Twitch account first", ex.Message);
    }

    static async Task Until(Func<bool> c)
    {
        for (var i = 0; i < 300 && !c(); i++) await Task.Delay(20);
        Assert.True(c(), "condition not met in time");
    }

    /// <summary>Answers Twitch's /oauth2/validate with the login stored in the token name.</summary>
    sealed class FakeValidate : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var token = request.Headers.Authorization?.Parameter ?? request.Headers.GetValues("Authorization").First().Split(' ')[1];
            var login = token.StartsWith("bot") ? "pinkpinion" : "theredgear";
            var id = login == "pinkpinion" ? "2" : "1";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{ "login": "{{login}}", "user_id": "{{id}}", "expires_in": 3600 }""", Encoding.UTF8, "application/json"),
            });
        }
    }

    internal sealed class MultiServer : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        // A queue keeps connection order, so the last one for a login is the newest (a reconnect).
        readonly ConcurrentQueue<Session> _sessions = new();
        public Uri Uri { get; private set; } = null!;

        public static Task<MultiServer> StartAsync()
        {
            var s = new MultiServer();
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            s._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            s._listener.Start();
            s.Uri = new Uri($"ws://127.0.0.1:{port}/");
            _ = s.AcceptLoop();
            return Task.FromResult(s);
        }

        async Task AcceptLoop()
        {
            while (_listener.IsListening)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                    var session = new Session(ws);
                    _sessions.Enqueue(session);
                    _ = session.ReadLoop();
                }
                catch { return; }
            }
        }

        public async Task<Session> SessionAsync(string nick)
        {
            for (var i = 0; i < 250; i++)
            {
                var s = _sessions.Where(x => x.Nick == nick).LastOrDefault();
                if (s is not null) return s;
                await Task.Delay(20);
            }
            throw new TimeoutException("No connection for " + nick);
        }

        /// <summary>How many times this login has connected.</summary>
        public int Count(string nick) => _sessions.Count(x => x.Nick == nick);

        public ValueTask DisposeAsync()
        {
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }

        public sealed class Session(WebSocket ws)
        {
            readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
            readonly List<string> _all = new();
            public string? Nick { get; private set; }

            public async Task ReadLoop()
            {
                var buf = new byte[8192];
                var sb = new StringBuilder();
                try
                {
                    while (ws.State == WebSocketState.Open)
                    {
                        var r = await ws.ReceiveAsync(buf, CancellationToken.None);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                        if (!r.EndOfMessage) continue;
                        foreach (var line in sb.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (line.StartsWith("NICK ")) Nick = line[5..];
                            lock (_all) _all.Add(line);
                            await _lines.Writer.WriteAsync(line);
                        }
                        sb.Clear();
                    }
                }
                catch { }
            }

            public bool Saw(Func<string, bool> match) { lock (_all) return _all.Any(match); }

            public async Task<string> NextAsync(Func<string, bool> match)
            {
                using var timeout = new CancellationTokenSource(5000);
                while (true)
                {
                    var line = await _lines.Reader.ReadAsync(timeout.Token);
                    if (match(line)) return line;
                }
            }

            public Task SendAsync(string line) =>
                ws.SendAsync(Encoding.UTF8.GetBytes(line + "\r\n"), WebSocketMessageType.Text, true, CancellationToken.None);
        }
    }
}
