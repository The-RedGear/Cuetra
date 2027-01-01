using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Chat;

/// <summary>
/// The chat window as an OBS dock: /dock on Cuetra's overlay server, added to OBS under Docks,
/// Custom Browser Docks. It reads chat, sends as you, runs quick actions, moderates, and changes
/// chat settings and quick actions, the same ones the Chat window uses.
///
/// Because it can post as you, every call needs the dock key, which only the link you copy from
/// Cuetra carries. The key lives in SecretStore; New link replaces it and the old link stops
/// working. Calls from another web page's origin are refused, and the answers never allow other
/// pages to read them.
/// </summary>
public sealed class ChatDock : IDisposable
{
    public const string KeySecret = "chat-dock-key";
    const int KeptLines = 200, KeptFeed = 600;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly ShowHost _host;
    readonly AlertOverlay _overlay;
    readonly IDisposable _events;
    readonly object _gate = new();
    readonly LinkedList<DockLine> _lines = new();
    readonly Dictionary<string, ChatMessage> _messages = new(StringComparer.Ordinal);
    readonly Dictionary<string, ShowEvent> _cards = new(StringComparer.Ordinal);
    readonly LinkedList<(long Seq, object Item)> _feed = new();
    long _seq;
    long _lastSeen;
    long _lastLook;
    readonly Timer _watch;
    bool _wasOpen;

    public ChatDock(ShowHost host)
    {
        _host = host;
        _overlay = host.Overlay;
        Restore();
        host.Chat.MessageReceived += OnMessage;
        host.Chat.HistoryCleared += Wipe;
        host.Chat.ConnectionChanged += _ => Push(new { t = "state" });
        host.Runtime.RecipesLoaded += () => Push(new { t = "state" });
        host.Look.Changed += OnLook;
        host.Speech.Changed += OnSpeech;
        host.Chat.SimulatedRemoved += OnSimulatedRemoved;
        host.Chat.SimulatedEvent += OnEvent;
        host.FakeChat.Changed += OnFakeChat;
        _events = host.Bus.Subscribe("chat-dock", (ev, _) => { OnEvent(ev); return Task.CompletedTask; });
        _overlay.Dock = HandleAsync;
        // So "Open in OBS now" turns off by itself when OBS closes the dock.
        _watch = new Timer(_ => { var open = IsOpen; if (open != _wasOpen) { _wasOpen = open; Changed?.Invoke(); } }, null, 2000, 2000);
    }

    // ---- The link ----

    /// <summary>The dock key. Made the first time it is asked for.</summary>
    public string Key
    {
        get
        {
            lock (_gate)
            {
                if (_host.Secrets.Load(KeySecret) is { Length: >= 16 } k) return k;
                var made = NewKeyValue();
                _host.Secrets.Save(KeySecret, made);
                return made;
            }
        }
    }

    /// <summary>The address to paste into OBS: this PC only, with the key.</summary>
    public string Url => _overlay.Url.TrimEnd('/') + "/dock?key=" + Key;

    /// <summary>A new key: the old link stops working at once. Open docks show "Make a new link" until you paste the new one.</summary>
    public string NewLink()
    {
        lock (_gate) _host.Secrets.Save(KeySecret, NewKeyValue());
        _host.Activity.Info("chat", "Made a new OBS dock link. The old one no longer works; paste the new one into OBS under Docks, Custom Browser Docks.");
        Changed?.Invoke();
        return Url;
    }

    static string NewKeyValue() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>True while a dock asked for news in the last five seconds: it is open in OBS now.</summary>
    public bool IsOpen => Interlocked.Read(ref _lastSeen) is var t and not 0 && Environment.TickCount64 - t < 5000;

    /// <summary>The key was made new, or a dock opened or closed: the OBS dock card redraws.</summary>
    public event Action? Changed;

    // ---- What the dock shows ----

    /// <summary>Gif: "play" or "still" for a GIF a viewer sent, null for words and emotes.</summary>
    public sealed record DockPart(string Text, string? Img = null, bool Said = false, string? Gif = null);
    public sealed record DockBadge(string? Url, string Title);

    public sealed record DockLine(string Id, string Kind, string Platform, string Name, string Login, string? Color, IReadOnlyList<DockPart> Parts,
        IReadOnlyList<DockBadge> Badges, long At, bool Self, bool Simulated, string? Tag, string? TagColor, string? EventKind)
    {
        public bool Deleted { get; init; }
        /// <summary>Removed when a moderator cleared the whole chat.</summary>
        public bool Cleared { get; init; }
    }

    /// <summary>The saved history, so a dock opened after a restart shows the chat from before.</summary>
    void Restore()
    {
        var s = _host.Look.Settings;
        foreach (var e in _host.Chat.Lines.TakeLast(KeptLines))
        {
            if (e.Message is { } m)
            {
                if (s.HideBots && ChatHighlights.IsBot(s, m)) continue;
                if (s.HideCommands && ChatHighlights.IsCommand(m)) continue;
                Keep(LineFor(m, s) with { Deleted = e.Deleted, Cleared = e.Cleared }, m, null);
            }
            else if (e.Event is { } ev && EventLine(ev, s) is { } line) Keep(line, null, ev);
        }
    }

    /// <summary>/clear wiped the history: open docks empty too.</summary>
    void Wipe()
    {
        lock (_gate) { _lines.Clear(); _messages.Clear(); _cards.Clear(); }
        Push(new { t = "wipe" });
    }

    void OnMessage(ChatMessage m)
    {
        var s = _host.Look.Settings;
        if (s.HideBots && ChatHighlights.IsBot(s, m)) return;
        if (s.HideCommands && ChatHighlights.IsCommand(m)) return;
        Add(LineFor(m, s), m, null);
    }

    DockLine LineFor(ChatMessage m, ChatLookSettings s)
    {
        var parts = _host.Look.Parts(m).Select(p => new DockPart(p.Text, p.ImageUrl, Gif: ChatLook.GifShow(p))).ToList();
        var badges = s.Badges ? _host.Look.BadgesFor(m).Select(b => new DockBadge(b.ImageUrl, b.Title ?? b.Set)).ToList() : new List<DockBadge>();
        var names = _host.Chat.Connections.SelectMany(c => new[] { c.Channel, c.Account }).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!);
        var hl = m.IsSelf ? null : ChatHighlights.Match(s, m, names, name => _host.Variables.GetGlobal(name)?.Value);
        return new DockLine(m.Id, m.Note ? "note" : "chat", m.Platform, m.Author.DisplayName, m.Author.Login, s.OwnNameColors ? m.Color : null, parts, badges,
            m.At.ToUnixTimeMilliseconds(), m.IsSelf, m.Simulated, hl is null ? null : ChatHighlights.Label(hl.Kind, m), hl?.Color, null);
    }

    void OnEvent(ShowEvent ev)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        // A simulated one is about simulated lines only.
        bool About(DockLine l) => (l.Simulated || !ev.Simulated) && string.Equals(l.Platform, ev.Source, StringComparison.OrdinalIgnoreCase);
        switch (ev.Type)
        {
            case "moderation.chat-message-deleted":
                if (Data("targetMessageId") is { Length: > 0 } id) Gone(l => (l.Simulated || !ev.Simulated) && l.Id == id);
                return;
            case "moderation.user-timed-out" or "moderation.user-banned":
                if (ev.Actor is { } who) Gone(l => l.Kind == "chat" && About(l) && string.Equals(l.Login, who.Login, StringComparison.OrdinalIgnoreCase));
                return;
            case "moderation.chat-cleared":
                Gone(l => l.Kind == "chat" && About(l), cleared: true);
                return;
        }
        if (EventLine(ev, _host.Look.Settings) is { } line) Add(line, null, ev);
    }

    static DockLine? EventLine(ShowEvent ev, ChatLookSettings s)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        if (!ChatEvents.InChat(s, ev.Source, ev.Type)) return null;
        var kind = ChatEvents.Kind(ev.Type);
        var source = kind == "reward" ? Data("platform") : ev.Source;
        var said = kind == "reward" ? Data("rewardInput") : ev.Text ?? "";
        var parts = new List<DockPart> { new(ChatEvents.Headline(ev)) };
        if (said.Length > 0) parts.Add(new(said, Said: true));
        return new DockLine(SimulatedGone.EventLine + ev.Id, "event", source, ev.Actor?.DisplayName ?? "", ev.Actor?.Login ?? "", null, parts,
            Array.Empty<DockBadge>(), ev.At.ToUnixTimeMilliseconds(), false, ev.Simulated, null, null, kind);
    }

    void Add(DockLine line, ChatMessage? m, ShowEvent? ev)
    {
        Keep(line, m, ev);
        Push(new { t = "line", line });
    }

    void Keep(DockLine line, ChatMessage? m, ShowEvent? ev)
    {
        lock (_gate)
        {
            _lines.AddLast(line);
            if (m is not null) _messages[line.Id] = m;
            if (ev is not null) _cards[line.Id] = ev;
            while (_lines.Count > KeptLines)
            {
                var old = _lines.First!.Value;
                _lines.RemoveFirst();
                _messages.Remove(old.Id);
                _cards.Remove(old.Id);
            }
        }
    }

    void Gone(Func<DockLine, bool> match, bool cleared = false)
    {
        List<string> ids;
        lock (_gate)
        {
            ids = new();
            for (var n = _lines.First; n is not null; n = n.Next)
                if (!n.Value.Deleted && match(n.Value)) { n.Value = n.Value with { Deleted = true, Cleared = cleared }; ids.Add(n.Value.Id); }
        }
        if (ids.Count > 0) Push(new { t = "gone", ids, cleared });
    }

    void OnLook()
    {
        // Look also changes when badges and emotes load: tell the dock at most once a second.
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastLook) < 1000) return;
        Interlocked.Exchange(ref _lastLook, now);
        Push(new { t = "state" });
    }

    void Push(object item)
    {
        lock (_gate)
        {
            _feed.AddLast((++_seq, item));
            while (_feed.Count > KeptFeed) _feed.RemoveFirst();
        }
    }

    /// <summary>What a dock gets when it opens or when something changed: settings, chats, buttons and the last lines.</summary>
    public object State()
    {
        var s = _host.Look.Settings;
        var rt = _host.Runtime;
        object Slots(string where) => QuickActionEdits.Slots(rt, where).Select(q => new
        {
            key = q.Key, label = q.Label, title = q.Title, color = q.Color, icon = Icon(q.Icon), iconId = q.Icon, platform = q.Platform, collapse = q.Collapse,
            recipeId = q.RecipeId, recipeName = q.RecipeName, recipeOff = q.RecipeOff,
        }).ToList();
        var targets = _host.Chat.Connections
            .Where(c => c.State is ConnectionState.Connected or ConnectionState.ReadOnly or ConnectionState.Connecting or ConnectionState.Reconnecting)
            .Select(c => new { platform = c.Platform, channel = c.Channel, canSend = c.State == ConnectionState.Connected, state = c.State.ToString() })
            .ToList();
        long seq;
        List<DockLine> lines;
        lock (_gate) { seq = _seq; lines = _lines.ToList(); }
        return new
        {
            seq,
            look = new
            {
                newestFirst = s.NewestFirst, textSize = s.TextSize, timeStamps = s.TimeStamps, platformIcon = s.PlatformIcon, badges = s.Badges,
                ownNameColors = s.OwnNameColors, alternateRows = s.AlternateRows, deletedLook = s.GoneLook(false), clearedLook = s.GoneLook(true), animateEmotes = s.AnimateEmotes,
                nativeEmotes = s.NativeEmotes, sevenTv = s.SevenTv, bttv = s.Bttv, ffz = s.Ffz, sendAsBot = s.SendAsBot, enterSendsToAll = s.EnterSendsToAll,
                hideBots = s.HideBots, hideCommands = s.HideCommands,
                showPlayer = s.ShowPlayer, inputMotion = ChatInputMotion.NormalStyle(s.InputMotion), inputMotionSpeed = ChatInputMotion.NormalSpeed(s.InputMotionSpeed),
                inputTiming = ChatInputMotion.For(s.InputMotionSpeed) is var t ? new { focusMs = t.FocusMs, typeMs = t.TypeMs, sendMs = t.SendMs } : null,
            },
            player = Player(),
            fakeChat = _host.FakeChat.Running,
            fakeChatSpeed = _host.FakeChat.Speed,
            fakeChatNotice = _host.FakeChat.Notice,
            allow = new { moderation = s.DockModeration, quick = s.DockQuickActions },
            targets,
            quick = new { message = Slots(QuickActions.Message), global = Slots(QuickActions.Global), viewer = Slots(QuickActions.Viewer), @event = Slots(QuickActions.Event) },
            recipes = rt.Recipes.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new { id = r.Id, name = r.Name, on = r.Enabled }).ToList(),
            icons = RecipeIcons.All.Select(n => new { id = n, glyph = RecipeIcons.Glyph(n) })
                .Concat(_host.Icons.All.Select(c => new { id = c.Id, glyph = "" })).ToList(),
            lines,
        };
    }

    /// <summary>What the dock's player buttons show: the same as the Chat window's player.</summary>
    public object Player()
    {
        var q = _host.Speech;
        var m = q.Current;
        var voice = q.CurrentPart?.Voice ?? m?.Parts.FirstOrDefault()?.Voice;
        var waiting = q.Waiting;
        return new
        {
            speaking = m is not null,
            paused = q.IsPaused,
            who = m is null ? "" : string.Join(" \u00b7 ", new[] { voice?.Name, m.Who }.Where(w => !string.IsNullOrEmpty(w))),
            text = m is null ? "" : q.CurrentPart?.Text ?? m.Text,
            waiting,
            canBack = LastPlayed() is not null,
            canSkip = m is not null,
            canStop = m is not null || waiting > 0 || q.IsPaused,
            queue = q.Queued.Take(30).Select(x => new { id = x.Id, who = QueuedWho(x), text = Voice.SpeechQueue.Readable(x.Text) }).ToList(),
        };
    }

    /// <summary>The voice and the viewer of a queued message, for the queue list.</summary>
    public static string QueuedWho(Voice.SpeechMessage m) =>
        string.Join(" \u00b7 ", new[] { m.Parts.FirstOrDefault()?.Voice.Name, m.Who }.Where(w => !string.IsNullOrEmpty(w)));

    Voice.SpeechMessage? LastPlayed() => _host.Speech.Messages.FirstOrDefault(m => !m.IsOpen && m.CanReplay);

    void OnSpeech() => Push(new { t = "player", player = Player() });

    void OnFakeChat() => Push(new { t = "state" });

    /// <summary>Simulate chat went off, or a quick action moderated a simulated viewer: the dock drops those lines too.</summary>
    void OnSimulatedRemoved(SimulatedGone gone)
    {
        var ids = new List<string>();
        lock (_gate)
        {
            for (var n = _lines.First; n is not null;)
            {
                var next = n.Next;
                if (gone.Covers(n.Value.Id, n.Value.Simulated))
                {
                    _lines.Remove(n);
                    _messages.Remove(n.Value.Id);
                    _cards.Remove(n.Value.Id);
                    ids.Add(n.Value.Id);
                }
                n = next;
            }
            // A long simulation pushes real lines out of the dock's list. When it ends, the list is read again from chat history,
            // and open docks load it anew.
            if (gone.All) { _lines.Clear(); _messages.Clear(); _cards.Clear(); Restore(); }
        }
        if (ids.Count > 0) Push(new { t = "gone", ids, remove = true });
        if (gone.All) Push(new { t = "state" });
    }

    object FakeChat(bool on)
    {
        if (on && !_host.FakeChat.Start()) return Failed(_host.FakeChat.Notice ?? "Simulate chat could not be turned on.");
        if (!on) _host.FakeChat.Stop();
        return Done(on ? "Simulate chat is on. Made-up lines show here, in the Chat window and on the chat browser source." : "Simulate chat is off. Only real chat shows.");
    }

    object FakeChatSpeed(string speed)
    {
        if (!ChatSimulator.Speeds.Contains(speed)) return Failed("The speed is slow, normal or fast.");
        _host.FakeChat.Speed = speed;
        return Done();
    }

    /// <summary>The dock's player buttons: back (play the last one again), pause or resume, skip, stop, and remove one queued message.</summary>
    object PlayerAction(string action, string id = "")
    {
        if (!_host.Look.Settings.ShowPlayer) return Failed("Player buttons are turned off in Cuetra (Chat settings, Message box).");
        var q = _host.Speech;
        switch (action)
        {
            case "pause": if (q.IsPaused) q.Resume(); else q.Pause(); break;
            case "skip": q.Skip(); break;
            case "stop": q.StopAll(); break;
            case "remove":
                if (q.Queued.All(x => x.Id != id)) return Failed("That message already played or was taken out.");
                q.Remove(id);
                break;
            case "back":
                if (LastPlayed() is not { } m) return Failed("Nothing has played yet to play again.");
                try { q.Replay(m.Id); } catch (InvalidOperationException ex) { return Failed(ex.Message); }
                break;
            default: return Failed($"{action} is not a player button.");
        }
        return Done();
    }

    /// <summary>A built-in icon as its glyph, an imported one as its shapes, for the page to draw without trusting any markup.</summary>
    object Icon(string? id)
    {
        if (id is not null && id.StartsWith(Icons.IconLibrary.Prefix, StringComparison.OrdinalIgnoreCase) && _host.Icons.Get(id) is { } c)
            return new
            {
                box = new[] { c.MinX, c.MinY, c.Width, c.Height },
                shapes = c.Shapes.Select(p => new { d = p.PathData, fill = p.Fill, evenOdd = !p.NonZero, stroke = p.Stroke, width = p.StrokeWidth, round = p.RoundCaps, transform = p.Transform }).ToList(),
            };
        return new { glyph = RecipeIcons.Glyph(RecipeIcons.IsKnown(id) ? id : "bolt") };
    }

    /// <summary>Everything after <paramref name="after"/>. A dock that fell too far behind is told to load the state again.</summary>
    public object Feed(long after)
    {
        var was = Interlocked.Exchange(ref _lastSeen, Environment.TickCount64);
        if (was == 0 || Environment.TickCount64 - was >= 5000) Changed?.Invoke();
        lock (_gate)
        {
            var oldest = _feed.First?.Value.Seq ?? _seq + 1;
            if (after < 0 || after > _seq || (after < oldest - 1 && _feed.Count > 0)) return new { seq = _seq, reload = true, items = Array.Empty<object>() };
            return new { seq = _seq, reload = false, items = _feed.Where(f => f.Seq > after).Select(f => f.Item).ToList() };
        }
    }

    // ---- The door ----

    async Task<(string Status, string Type, byte[] Body)> HandleAsync(DockRequest req)
    {
        try
        {
            if (req.Method == "GET" && req.Path == "/dock") return Html(ChatDockPage.Html);
            // Calls only from the dock page itself: a page from anywhere else is refused even with the key.
            if (req.Header("Origin") is { } origin && !_overlay.AllowedOrigin(origin))
                return Problem("403 Forbidden", "This page is not the Cuetra dock.");
            if (!KeyMatches(req.Header("X-Dock-Key")))
                return Problem("401 Unauthorized", "This dock link is old or wrong. Copy the OBS dock link from Cuetra (Chat settings, OBS dock) and paste it into OBS again.");
            var body = req.Body.Length == 0 ? default : JsonDocument.Parse(req.Body).RootElement;
            return (req.Method, req.Path) switch
            {
                ("GET", "/dock/state") => Ok(State()),
                ("GET", "/dock/feed") => Ok(Feed(long.TryParse(Query(req, "after"), out var a) ? a : -1)),
                ("GET", "/dock/emotes") => Ok(Emotes()),
                ("GET", "/dock/mentions") => Ok(new { people = ChatMentions.For(_host, Query(req, "q") ?? "").Select(m => new { name = m.Name, login = m.Login, platform = m.Platform, color = m.Color, note = m.Note }).ToList() }),
                ("POST", "/dock/parts") => Ok(DraftParts(Str(body, "text"), StrList(body, "platforms"))),
                ("POST", "/dock/send") => Ok(await SendAsync(Str(body, "text"), StrList(body, "platforms"), Bool(body, "all"), Bool(body, "asBot", true)).ConfigureAwait(false)),
                ("POST", "/dock/quick") => Ok(await QuickAsync(Str(body, "key"), Str(body, "where"), Str(body, "line")).ConfigureAwait(false)),
                ("POST", "/dock/mod") => Ok(await ModerateAsync(Str(body, "action"), Str(body, "line"), Int(body, "seconds")).ConfigureAwait(false)),
                ("POST", "/dock/look") => Ok(ChangeLook(Str(body, "name"), body.TryGetProperty("value", out var v) ? v : default)),
                ("POST", "/dock/quick-edit") => Ok(EditQuick(body)),
                ("POST", "/dock/emote-used") => Ok(UsedEmote(Str(body, "code"))),
                ("POST", "/dock/player") => Ok(PlayerAction(Str(body, "action"), Str(body, "id"))),
                ("POST", "/dock/fake-chat") => Ok(FakeChat(Bool(body, "on"))),
                ("POST", "/dock/fake-chat-speed") => Ok(FakeChatSpeed(Str(body, "speed"))),
                _ => Problem("404 Not Found", "Not found"),
            };
        }
        catch (JsonException) { return Problem("400 Bad Request", "The dock sent something Cuetra could not read. Reload the dock."); }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            _host.Activity.Error("chat", $"OBS dock: {ex.Message}");
            return Problem("500 Internal Server Error", ex.Message);
        }
    }

    bool KeyMatches(string? given)
    {
        if (string.IsNullOrEmpty(given)) return false;
        var a = Encoding.UTF8.GetBytes(given);
        var b = Encoding.UTF8.GetBytes(Key);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    static string? Query(DockRequest req, string name) =>
        req.Query.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();

    static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static bool Bool(JsonElement e, string name, bool fallback = false) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
    static int Int(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;
    static List<string> StrList(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : new();

    static (string, string, byte[]) Html(string html) => ("200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
    static (string, string, byte[]) Ok(object o) => ("200 OK", "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(o, Json));
    static (string, string, byte[]) Problem(string status, string message) =>
        (status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { ok = false, error = message }, Json));

    static object Done(string? notice = null) => new { ok = true, notice };
    static object Failed(string error) => new { ok = false, error };

    // ---- What the dock does ----

    object Emotes() => new
    {
        recent = _host.Look.Recent,
        emotes = _host.Look.Emotes().Select(e => new { code = e.Code, url = e.Url, where = e.Where, channel = e.Channel }).ToList(),
    };

    object UsedEmote(string code)
    {
        _host.Look.UseEmote(code);
        return Done();
    }

    /// <summary>Your draft as words and emote pictures, the way chat will show it, for the message box.</summary>
    object DraftParts(string text, List<string> platforms)
    {
        if (text.Length == 0 || text.StartsWith('/')) return new { text, parts = new[] { new DockPart(text) } };
        var platform = platforms.FirstOrDefault() ?? "twitch";
        var me = new Actor(platform, "", "", "you", Array.Empty<string>());
        var parts = _host.Look.Parts(new ChatMessage("draft", platform, "", me, text, DateTimeOffset.UtcNow, IsSelf: true)).Select(p => new DockPart(p.Text, p.ImageUrl)).ToList();
        return new { text, parts };
    }

    async Task<object> SendAsync(string text, List<string> platforms, bool all, bool asBot)
    {
        text = text.Trim();
        if (text.Length == 0) return Failed("Type a message first.");
        var connected = _host.Chat.Connections.Where(c => c.State == ConnectionState.Connected).Select(c => c.Platform).ToList();
        var chosen = all ? connected : connected.Where(p => platforms.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        var slash = await _host.Slash.RunAsync(text, all ? connected : chosen).ConfigureAwait(false);
        if (slash.Handled) return slash.Ok ? Done(slash.Quiet ? null : slash.Message) : Failed(slash.Message);
        if (text.StartsWith("//")) text = text[1..];
        if (chosen.Count == 0)
            return Failed(connected.Count == 0 ? "Not connected to any chat. Sign in under Connections in Cuetra." : "Pick at least one chat to send to: click its logo in the message box.");
        var results = await _host.Chat.SendToAsync(chosen, text, asBot).ConfigureAwait(false);
        var failed = results.Where(r => !r.Result.Ok).ToList();
        return failed.Count == 0 ? Done() : Failed(string.Join(" ", failed.Select(f => f.Result.Error)));
    }

    (ChatMessage? Message, ShowEvent? Event) Find(string lineId)
    {
        lock (_gate) return (_messages.GetValueOrDefault(lineId), _cards.GetValueOrDefault(lineId));
    }

    async Task<object> QuickAsync(string key, string where, string lineId)
    {
        if (!_host.Look.Settings.DockQuickActions) return Failed("Quick actions from the OBS dock are turned off. Turn them on in Cuetra under Chat settings, OBS dock.");
        if (!QuickActions.All.Contains(where)) return Failed("That is not a quick action place.");
        var slot = QuickActionEdits.Slots(_host.Runtime, where).FirstOrDefault(s => s.Key == key);
        if (slot is null) return Failed("That button changed since the dock drew it. Try again.");
        var (message, card) = lineId.Length > 0 ? Find(lineId) : (null, null);
        if (lineId.Length > 0 && message is null && card is null) return Failed("That line is too old for the dock to remember. Use a newer one.");
        var viewer = where == QuickActions.Viewer ? message?.Author : null;
        var r = await QuickActions.RunAsync(_host.Runtime, slot.Action, where == QuickActions.Message ? message : null, viewer, card, onSimulated: message?.Simulated == true).ConfigureAwait(false);
        return r.Success ? Done() : Failed($"{slot.Label} failed: {r.Error}");   // a success shows in Activity, not as a notice
    }

    async Task<object> ModerateAsync(string action, string lineId, int seconds)
    {
        if (!_host.Look.Settings.DockModeration) return Failed("Moderation from the OBS dock is turned off. Turn it on in Cuetra under Chat settings, OBS dock.");
        if (Find(lineId).Message is not { } m) return Failed("That message is too old for the dock to remember.");
        if (m.IsSelf || m.Simulated) return Failed("That is your own or a simulated message.");
        var on = new[] { m.Platform };
        var user = m.Author.Login;
        var r = action switch
        {
            "delete" => await _host.Slash.DeleteAsync(m).ConfigureAwait(false),
            "timeout" => await _host.Slash.RunAsync($"/timeout {user} {Math.Clamp(seconds <= 0 ? 600 : seconds, 1, 1209600)}", on, SlashFrom.RealLine).ConfigureAwait(false),
            "ban" => await _host.Slash.RunAsync($"/ban {user}", on, SlashFrom.RealLine).ConfigureAwait(false),
            "unban" => await _host.Slash.RunAsync($"/unban {user}", on, SlashFrom.RealLine).ConfigureAwait(false),
            _ => new SlashResult(true, false, $"{action} is not something the dock can do."),
        };
        return r.Ok ? Done(r.Message) : Failed(r.Message);
    }

    /// <summary>The chat settings the dock can change. Anything else is refused by name.</summary>
    object ChangeLook(string name, JsonElement value)
    {
        var s = _host.Look.Settings;
        bool B() => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw new FormatException($"{name} needs on or off.");
        switch (name)
        {
            case "newestFirst": s.NewestFirst = B(); break;
            case "platformIcon": s.PlatformIcon = B(); break;
            case "badges": s.Badges = B(); break;
            case "ownNameColors": s.OwnNameColors = B(); break;
            case "alternateRows": s.AlternateRows = B(); break;
            case "removeDeleted": s.RemoveDeleted = B(); break;
            case "deletedLook" or "clearedLook":
                var gone = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (gone is not ("cross" or "dim" or "hide")) throw new FormatException("Removed messages are cross, dim or hide.");
                if (name == "deletedLook") s.DeletedLook = gone; else s.ClearedLook = gone;
                break;
            case "animateEmotes": s.AnimateEmotes = B(); break;
            case "nativeEmotes": s.NativeEmotes = B(); break;
            case "sevenTv": s.SevenTv = B(); break;
            case "bttv": s.Bttv = B(); break;
            case "ffz": s.Ffz = B(); break;
            case "sendAsBot": s.SendAsBot = B(); break;
            case "enterSendsToAll": s.EnterSendsToAll = B(); break;
            case "hideBots": s.HideBots = B(); break;
            case "hideCommands": s.HideCommands = B(); break;
            case "showPlayer": s.ShowPlayer = B(); break;
            case "inputMotion":
                var im = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                s.InputMotion = ChatInputMotion.Styles.Contains(im) ? im! : throw new FormatException("The animation is off, glow, lift or pulse.");
                break;
            case "inputMotionSpeed":
                var sp = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                s.InputMotionSpeed = ChatInputMotion.Speeds.Contains(sp) ? sp! : throw new FormatException("The animation speed is slow, normal or fast.");
                break;
            case "textSize":
                s.TextSize = value.TryGetInt32(out var size) ? Math.Clamp(size, 10, 28) : throw new FormatException("Text size needs a number.");
                break;
            case "timeStamps":
                var ts = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                s.TimeStamps = ts is "off" or "24h" or "12h" ? ts : throw new FormatException("Time stamps are off, 24h or 12h.");
                break;
            default: return Failed($"The dock can not change {name}.");
        }
        _host.Look.Save(s);
        return Done();
    }

    /// <summary>Add, change, move, remove, or make a new recipe for, one quick action. Same rules as Chat settings.</summary>
    object EditQuick(JsonElement b)
    {
        var where = Str(b, "where");
        if (!QuickActions.All.Contains(where)) return Failed("That is not a quick action place.");
        var op = Str(b, "op");
        var title = Str(b, "title").Trim();
        string? Opt(string name) => b.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } x ? x.Trim() : null;
        var color = Opt("color");
        if (color is not null && !ChatHighlights.IsHex(color)) return Failed("Colors look like #E5484D.");
        var platform = Opt("platform");
        if (platform is not null && platform is not ("twitch" or "youtube" or "kick")) return Failed("Platform is twitch, youtube or kick, or empty for all.");

        if (op == "add")
        {
            var recipeId = Str(b, "recipeId");
            var t = QuickActionEdits.NewTrigger(where, title, Opt("icon"), color, platform, Bool(b, "collapse"));
            return QuickActionEdits.ChangeRecipe(_host, recipeId, "add it", r => r.Triggers.Add(t)) is { } p ? Failed(p) : Done("Added.");
        }
        if (op == "new-recipe")
        {
            var name = title.Length > 0 ? title : "Quick action";
            var t = QuickActionEdits.NewTrigger(where, title, Opt("icon"), color, platform, Bool(b, "collapse"));
            var (id, error) = QuickActionEdits.NewRecipe(_host, t, name);
            return error is not null ? Failed(error) : new { ok = true, notice = $"Made the recipe {name}. Add its steps in Cuetra under Recipes.", recipeId = id };
        }

        var key = Str(b, "key");
        var slash = key.LastIndexOf('/');
        if (slash <= 0 || !int.TryParse(key[(slash + 1)..], out var index)) return Failed("That button changed since the dock drew it. Try again.");
        var owner = key[..slash];
        switch (op)
        {
            case "remove":
                return QuickActionEdits.ChangeRecipe(_host, owner, "remove it", r => r.Triggers.Remove(QuickActionEdits.At(r, index, where))) is { } p1 ? Failed(p1) : Done("Removed.");
            case "change":
                return QuickActionEdits.ChangeRecipe(_host, owner, "change it", r =>
                {
                    var t = QuickActionEdits.At(r, index, where);
                    t.Name = title.Length > 0 ? title : null;
                    t.Icon = Opt("icon");
                    t.Color = color;
                    t.Platform = platform;
                    t.Collapse = Bool(b, "collapse");
                }) is { } p2 ? Failed(p2) : Done();
            case "move":
                var to = Str(b, "recipeId");
                if (to == owner) return Done();
                Trigger? taken = null;
                if (QuickActionEdits.ChangeRecipe(_host, owner, "move it", r => { taken = QuickActionEdits.At(r, index, where); r.Triggers.Remove(taken); }) is { } p3) return Failed(p3);
                if (QuickActionEdits.ChangeRecipe(_host, to, "add it", r => r.Triggers.Add(taken!)) is { } p4)
                {
                    // Put it back where it was, so the button is not lost.
                    QuickActionEdits.ChangeRecipe(_host, owner, "put it back", r => r.Triggers.Insert(Math.Min(index, r.Triggers.Count), taken!));
                    return Failed(p4);
                }
                return Done();
        }
        return Failed($"{op} is not something the dock can do to a quick action.");
    }

    public void Dispose()
    {
        _events.Dispose();
        _watch.Dispose();
        _host.Speech.Changed -= OnSpeech;
        _host.Chat.SimulatedRemoved -= OnSimulatedRemoved;
        _host.Chat.SimulatedEvent -= OnEvent;
        _host.FakeChat.Changed -= OnFakeChat;
        if (_overlay.Dock == HandleAsync) _overlay.Dock = null;
    }
}
