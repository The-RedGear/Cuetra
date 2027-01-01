using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class IrcParsingTests
{
    const string Privmsg =
        @"@badge-info=subscriber/14;badges=moderator/1,subscriber/12;color=#FF7A59;display-name=Gear\sFan;id=b34ccfc7-4977-403a-8a94-33c6bac34fb8;mod=1;room-id=1337;subscriber=1;tmi-sent-ts=1700000000000;user-id=4242 :gearfan!gearfan@gearfan.tmi.twitch.tv PRIVMSG #theredgear :!hello there @friend";

    [Fact]
    public void Parses_tags_prefix_command_and_trailing()
    {
        var m = IrcMessage.Parse(Privmsg)!;
        Assert.Equal("PRIVMSG", m.Command);
        Assert.Equal("gearfan", m.Nick);
        Assert.Equal("#theredgear", m.Params[0]);
        Assert.Equal("!hello there @friend", m.Trailing);
        Assert.Equal("Gear Fan", m.Tag("display-name")); // \s unescaped
        Assert.Equal("4242", m.Tag("user-id"));
    }

    [Fact]
    public void Badges_map_to_roles()
    {
        var roles = IrcMessage.Parse(Privmsg)!.Roles();
        Assert.Contains(Roles.Moderator, roles);
        Assert.Contains(Roles.Subscriber, roles);
        Assert.False(roles.Contains(Roles.Vip));
    }

    [Fact]
    public void Parses_ping_and_bare_commands()
    {
        var ping = IrcMessage.Parse("PING :tmi.twitch.tv")!;
        Assert.Equal("PING", ping.Command);
        Assert.Equal("tmi.twitch.tv", ping.Trailing);
        Assert.Equal("RECONNECT", IrcMessage.Parse(":tmi.twitch.tv RECONNECT")!.Command);
        Assert.Null(IrcMessage.Parse("   "));
    }

    [Fact]
    public void Unescapes_all_tag_sequences()
    {
        Assert.Equal("a;b c\\d", IrcMessage.Unescape(@"a\:b\sc\\d"));
    }

    [Fact]
    public void Raid_usernotice_becomes_a_raid_event()
    {
        var line = @"@badges=;display-name=BigRaider;id=r1;login=bigraider;msg-id=raid;msg-param-viewerCount=87;system-msg=87\sraiders;tmi-sent-ts=1700000000000;user-id=99 :tmi.twitch.tv USERNOTICE #theredgear";
        var conn = new TwitchChatConnection(new ActivityLog());
        var ev = conn.ToShowEvent(IrcMessage.Parse(line)!)!;
        Assert.Equal(EventTypes.Raid, ev.Type);
        Assert.Equal("bigraider", ev.Actor!.Login);
        Assert.Equal(87, ev.Data["viewers"]);
    }

    [Fact]
    public void Action_messages_lose_the_ctcp_wrapper()
    {
        var line = "@display-name=A;user-id=1 :a!a@a.tmi.twitch.tv PRIVMSG #c :\u0001ACTION waves\u0001";
        var chat = new TwitchChatConnection(new ActivityLog()).ToChatMessage(IrcMessage.Parse(line)!);
        Assert.Equal("waves", chat.Text);
    }

    [Theory]
    [InlineData("TheRedGear", "theredgear")]
    [InlineData("#theredgear", "theredgear")]
    [InlineData("@TheRedGear ", "theredgear")]
    [InlineData("https://www.twitch.tv/theredgear/videos", "theredgear")]
    public void Channel_input_is_normalized(string input, string expected)
    {
        Assert.Equal(expected, TwitchChatConnection.NormalizeChannel(input));
    }
}

/// <summary>Runs the real client against a local fake of Twitch's chat server.</summary>
public class TwitchConnectionTests
{
    [Fact]
    public async Task Reads_chat_runs_a_recipe_and_replies_over_the_socket()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var conn = new TwitchChatConnection(host.Activity, server.Uri);
        host.Chat.Register(conn);
        conn.MessageReceived += m => host.Chat.IngestAsync(m);

        var account = new TwitchAccount { Login = "cuetrabot", UserId = "500", AccessToken = "tok" };
        await conn.StartAsync("TheRedGear", account);

        Assert.Equal("CAP REQ :twitch.tv/tags twitch.tv/commands", await server.NextLineAsync());
        Assert.Equal("PASS oauth:tok", await server.NextLineAsync());
        Assert.Equal("NICK cuetrabot", await server.NextLineAsync());
        Assert.Equal("JOIN #theredgear", await server.NextLineAsync());

        await server.SendAsync(":tmi.twitch.tv 001 cuetrabot :Welcome, GLHF!\r\n@emote-only=0;room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await WaitUntil(() => conn.Status.State == ConnectionState.Connected);

        await server.SendAsync("PING :tmi.twitch.tv");
        Assert.Equal("PONG :tmi.twitch.tv", await server.NextLineAsync());

        await server.SendAsync("@display-name=Alice;id=m-1;user-id=77;badges= :alice!alice@alice.tmi.twitch.tv PRIVMSG #theredgear :!hello");
        Assert.Equal("@reply-parent-msg-id=m-1 PRIVMSG #theredgear :Hi Alice, welcome in!", await server.NextLineAsync());

        await WaitUntil(() => host.Chat.History.Any(m => m.IsSelf && m.Text == "Hi Alice, welcome in!"));
    }

    static async Task<(FakeTwitchServer Server, TwitchChatConnection Conn)> JoinedAsync(ShowHost host, FakeTwitchServer server)
    {
        var conn = new TwitchChatConnection(host.Activity, server.Uri);
        host.Chat.Register(conn);
        conn.MessageReceived += m => host.Chat.IngestAsync(m);
        await conn.StartAsync("TheRedGear", new TwitchAccount { Login = "cuetrabot", UserId = "500", AccessToken = "tok" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();
        await server.SendAsync(":tmi.twitch.tv 001 cuetrabot :Welcome\r\n@room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await WaitUntil(() => conn.Status.State == ConnectionState.Connected);
        return (server, conn);
    }

    [Fact]
    public async Task A_reply_to_a_line_sent_from_Cuetra_goes_out_as_a_plain_message_and_says_why()
    {
        // Your own messages typed in Cuetra only have an id Cuetra made up. Twitch refused replies to
        // them with "Message cannot be replied to" and the answer never reached chat.
        await using var server = await FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var (_, conn) = await JoinedAsync(host, server);
        await using var _c = conn;

        Assert.True((await conn.SendAsync("theredgear", "what song is this?", null, default)).Ok);
        Assert.Equal("PRIVMSG #theredgear :what song is this?", await server.NextLineAsync());
        await WaitUntil(() => host.Chat.History.Any(m => m.IsSelf));
        var mine = host.Chat.History.Single(m => m.IsSelf);
        Assert.True(ChatMessage.IsLocalId(mine.Id));

        var sent = await host.Chat.SendAsync("twitch", "theredgear", "Pusher, by Justice.", replyTo: mine.Id);
        Assert.True(sent.Ok);
        Assert.Equal("PRIVMSG #theredgear :Pusher, by Justice.", await server.NextLineAsync());
        Assert.NotNull(sent.ReplyProblem);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("as a plain message, not as a reply"));
    }

    [Fact]
    public async Task When_Twitch_refuses_a_reply_the_message_is_sent_again_without_it()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var (_, conn) = await JoinedAsync(host, server);
        await using var _c = conn;

        Assert.True((await conn.SendAsync("theredgear", "Nice try.", "m-9", default)).Ok);
        Assert.Equal("@reply-parent-msg-id=m-9 PRIVMSG #theredgear :Nice try.", await server.NextLineAsync());
        await server.SendAsync("@msg-id=invalid_reply_parent :tmi.twitch.tv NOTICE #theredgear :Message cannot be replied to.");

        Assert.Equal("PRIVMSG #theredgear :Nice try.", await server.NextLineAsync());
        await WaitUntil(() => host.Activity.Snapshot().Any(e => e.Message.Contains("would not take the message as a reply")));

        // A second refusal with no reply waiting is only passed on, nothing is sent again.
        await server.SendAsync(":tmi.twitch.tv NOTICE #theredgear :Message cannot be replied to.");
        await WaitUntil(() => host.Activity.Snapshot().Any(e => e.Message == "Twitch says: Message cannot be replied to."));
    }

    [Fact]
    public async Task Your_own_messages_carry_your_badges_and_your_channels_emotes()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var conn = new TwitchChatConnection(host.Activity, server.Uri);
        host.Chat.Register(conn);
        conn.MessageReceived += m => host.Chat.IngestAsync(m);
        await conn.StartAsync("TheRedGear", new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();
        // Twitch says who you are in the channel when you join: broadcaster and a 12 month sub.
        await server.SendAsync(":tmi.twitch.tv 001 theredgear :Welcome\r\n@badges=broadcaster/1,subscriber/12;color=#E5484D;display-name=TheRedGear;mod=0 :tmi.twitch.tv USERSTATE #theredgear\r\n@room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await WaitUntil(() => conn.Status.State == ConnectionState.Connected);
        host.Look.SetPlatformEmotes("twitch", new[] { ("gearPog", "https://e/gearpog", true) });

        Assert.True((await conn.SendAsync("theredgear", "test gearPog", null, default)).Ok);
        await server.NextLineAsync();
        await WaitUntil(() => host.Chat.History.Any(m => m.IsSelf));
        var mine = host.Chat.History.Single(m => m.IsSelf);
        Assert.Equal(new[] { "broadcaster", "subscriber" }, mine.Badges!.Select(b => b.Set));
        Assert.Equal("#E5484D", mine.Color);
        Assert.Contains("broadcaster", mine.Author.Roles);
        // Twitch sends no emote positions for your own messages: the emote is found by its name.
        var parts = host.Look.Parts(mine);
        Assert.Contains(parts, p => p.Text == "gearPog" && p.ImageUrl == "https://e/gearpog");
        // The broadcaster badge draws Twitch's own picture before the badge list loads.
        Assert.StartsWith("https://static-cdn.jtvnw.net/badges/v1/", host.Look.BadgesFor(mine)[0].ImageUrl);
    }

    [Fact]
    public async Task A_sub_emote_you_do_not_have_is_not_drawn_in_your_message_or_offered()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var conn = new TwitchChatConnection(host.Activity, server.Uri);
        host.Chat.Register(conn);
        conn.MessageReceived += m => host.Chat.IngestAsync(m);
        IReadOnlyList<string>? told = null;
        conn.EmoteSetsChanged += s => { told = s; host.Look.SetUsableEmoteSets("twitch", s); };
        // The channel's emotes: a follower one (set 300) and a tier 1 sub one (set 301), and a global (set 0).
        host.Look.SetPlatformEmotes("twitch", new (string, string, bool, string?)[]
        {
            ("gearHi", "https://e/hi", true, "300"), ("gearPog", "https://e/pog", true, "301"), ("Kappa", "https://e/kappa", false, "0"),
        });
        await conn.StartAsync("someone", new TwitchAccount { Login = "viewer", UserId = "2", AccessToken = "tok" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();
        // A follower who is not subbed: Twitch lists the globals and the follower set only.
        await server.SendAsync(":tmi.twitch.tv 001 viewer :Welcome\r\n@badges=;display-name=Viewer;emote-sets=0,300;mod=0 :tmi.twitch.tv USERSTATE #someone\r\n@room-id=9 :tmi.twitch.tv ROOMSTATE #someone");
        await WaitUntil(() => conn.Status.State == ConnectionState.Connected && told is not null);
        Assert.Equal(new[] { "0", "300" }, told);

        Assert.True((await conn.SendAsync("someone", "gearHi gearPog Kappa", null, default)).Ok);
        await server.NextLineAsync();
        await WaitUntil(() => host.Chat.History.Any(m => m.IsSelf));
        var parts = host.Look.Parts(host.Chat.History.Single(m => m.IsSelf));
        Assert.Contains(parts, p => p.Text == "gearHi" && p.IsEmote);
        Assert.Contains(parts, p => p.Text == "Kappa" && p.IsEmote);
        Assert.Contains(parts, p => p.Text.Contains("gearPog") && !p.IsEmote);   // plain text, as Twitch shows it
        Assert.DoesNotContain(host.Look.Emotes(), e => e.Code == "gearPog");
        Assert.Empty(host.Look.UnknownEmoteSets("twitch"));

        // Subbing adds the set (Twitch sends USERSTATE again); now it is drawn and offered.
        host.Look.SetUsableEmoteSets("twitch", new[] { "0", "300", "301", "555" });
        Assert.Contains(host.Look.Emotes(), e => e.Code == "gearPog");
        Assert.Equal(new[] { "555" }, host.Look.UnknownEmoteSets("twitch"));   // another channel's sub: to look up
    }

    [Fact]
    public async Task Anonymous_connection_is_read_only()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        var log = new ActivityLog();
        await using var conn = new TwitchChatConnection(log, server.Uri);
        await conn.StartAsync("someone", account: null);

        await server.NextLineAsync(); // CAP
        Assert.StartsWith("NICK justinfan", await server.NextLineAsync());
        await server.NextLineAsync(); // JOIN
        await server.SendAsync(":tmi.twitch.tv ROOMSTATE #someone");
        await WaitUntil(() => conn.Status.State == ConnectionState.ReadOnly);

        var result = await conn.SendAsync("someone", "hi", null, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains("read-only", result.Error);
    }

    [Fact]
    public async Task Rejected_login_stops_without_retrying()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        await using var conn = new TwitchChatConnection(new ActivityLog(), server.Uri);
        await conn.StartAsync("x", new TwitchAccount { Login = "bot", AccessToken = "bad" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();
        await server.SendAsync(":tmi.twitch.tv NOTICE * :Login authentication failed");
        await WaitUntil(() => conn.Status.State == ConnectionState.AuthFailed);
        await Task.Delay(300);
        Assert.False(conn.IsRunning);
    }

    internal static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(20);
        }
    }

    internal sealed class FakeTwitchServer : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly Channel<string> _received = Channel.CreateUnbounded<string>();
        readonly TaskCompletionSource<WebSocket> _socket = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly CancellationTokenSource _cts = new();

        public Uri Uri { get; private set; } = null!;

        public static async Task<FakeTwitchServer> StartAsync()
        {
            var s = new FakeTwitchServer();
            var port = TestPorts.Free();
            s._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            s._listener.Start();
            s.Uri = new Uri($"ws://127.0.0.1:{port}/");
            _ = s.AcceptAsync();
            await Task.Yield();
            return s;
        }

        async Task AcceptAsync()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                _socket.TrySetResult(ws);
                var buf = new byte[8192];
                var sb = new StringBuilder();
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    if (!r.EndOfMessage) continue;
                    foreach (var line in sb.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                        await _received.Writer.WriteAsync(line);
                    sb.Clear();
                }
            }
            catch { }
        }

        public async Task<string> NextLineAsync()
        {
            using var timeout = new CancellationTokenSource(5000);
            return await _received.Reader.ReadAsync(timeout.Token);
        }

        public async Task SendAsync(string lines)
        {
            var ws = await _socket.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ws.SendTextAsync(lines + "\r\n");
        }

        public ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }
}
