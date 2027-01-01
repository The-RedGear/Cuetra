using Cuetra.Core.Events;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Chat;

/// <summary>How the chat browser source looks. Saved with the rest of Chat settings.</summary>
public sealed class ChatOverlaySettings
{
    /// <summary>The most lines on screen at once; older ones leave from the top.</summary>
    public int Max { get; set; } = 12;
    /// <summary>Seconds a line stays before it fades out. 0 keeps lines until newer ones push them off.</summary>
    public int FadeSeconds { get; set; } = 30;
    /// <summary>Text size in pixels.</summary>
    public int Size { get; set; } = 22;
    public bool Badges { get; set; } = true;
    public bool PlatformIcon { get; set; } = true;
    /// <summary>A dark box behind each line, so chat reads over a busy game.</summary>
    public bool Background { get; set; } = true;
    /// <summary>Raids, subs and other events that show in Chat show on the overlay too.</summary>
    public bool Events { get; set; } = true;
    /// <summary>How a new line comes in: slide (up from below), fade, pop or none.</summary>
    public string Enter { get; set; } = "slide";
    public static readonly string[] Enters = ["slide", "fade", "pop", "none"];

    public ChatOverlaySettings Copy() => (ChatOverlaySettings)MemberwiseClone();

    public ChatOverlaySettings Normalized()
    {
        var c = Copy();
        c.Max = Math.Clamp(c.Max, 1, 50);
        c.FadeSeconds = Math.Clamp(c.FadeSeconds, 0, 3600);
        c.Size = Math.Clamp(c.Size, 10, 72);
        c.Enter = Enters.FirstOrDefault(e => string.Equals(e, c.Enter?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "slide";
        return c;
    }
}

/// <summary>A piece of a line: text, an emote picture, a GIF ("play" or "still" in Gif, its picture in Emote), or what the viewer said with an event.</summary>
public sealed record ChatOverlayPart(string Text, string? Emote = null, bool Said = false, string? Gif = null);

/// <summary>
/// One line the chat overlay shows: a message, or an event card. Login and Roles (broadcaster, moderator, vip,
/// subscriber) say who wrote it, so your own chat pages can color or place lines by who sent them.
/// FirstTime is a viewer's first message in your chat. An event card with no viewer has an empty Login.
/// </summary>
public sealed record ChatOverlayLine(string Id, string Kind, string Platform, string Name, string? Color, IReadOnlyList<ChatOverlayPart> Parts, IReadOnlyList<string> Badges, long At, string? EventKind = null)
{
    public string Login { get; init; } = "";
    public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();
    public bool FirstTime { get; init; }
}

/// <summary>
/// Chat on a browser source: /chat on Cuetra's overlay server. It follows Chat settings (bots and
/// commands you hide, deleted messages, the events you show in chat) and sends each new line to the
/// page as a chat.line event, so your own pages under Overlays can use it too.
/// </summary>
public sealed class ChatOverlay : IDisposable
{
    public const string LineEvent = "chat.line", RemovedEvent = "chat.removed", ClearedEvent = "chat.cleared", SettingsEvent = "chat.settings", ReloadEvent = "chat.reload";
    /// <summary>Lines kept for a page that opens now.</summary>
    public const int Kept = 50;
    readonly ChatHub _chat;
    readonly ChatLook _look;
    readonly AlertOverlay _overlay;
    readonly IDisposable _events;
    readonly object _gate = new();
    readonly LinkedList<(ChatOverlayLine Line, string? UserId, string? Login, bool Simulated)> _lines = new();

    public ChatOverlay(ChatHub chat, EventBus bus, ChatLook look, AlertOverlay overlay)
    {
        _chat = chat;
        _look = look;
        _overlay = overlay;
        chat.MessageReceived += OnMessage;
        chat.SimulatedRemoved += gone =>
        {
            Remove(l => gone.Covers(l.Line.Id, l.Simulated));
            // A long simulation pushes real lines off the overlay. When it ends, they come back from chat history.
            if (gone.All) Refill();
        };
        chat.SimulatedEvent += OnEvent;
        _events = bus.Subscribe("chat-overlay", (ev, _) => { OnEvent(ev); return Task.CompletedTask; });
        look.Changed += () => overlay.Send(SettingsEvent, Settings(look.Settings));
        overlay.ChatState = State;
    }

    /// <summary>What a page gets when it opens: the settings and the lines still on screen.</summary>
    public object State()
    {
        var s = _look.Settings;
        lock (_gate) return new { settings = Settings(s), lines = _lines.Select(l => l.Line).ToList() };
    }

    /// <summary>The lines kept for a page that opens now, oldest first.</summary>
    public IReadOnlyList<ChatOverlayLine> Lines { get { lock (_gate) return _lines.Select(l => l.Line).ToList(); } }

    static object Settings(ChatLookSettings s)
    {
        var o = (s.Overlay ?? new()).Normalized();
        return new { max = o.Max, fade = o.FadeSeconds, size = o.Size, badges = o.Badges, platform = o.PlatformIcon, background = o.Background, enter = o.Enter, removeDeleted = true };
    }

    void OnMessage(ChatMessage m)
    {
        if (m.Note) return;   // for you, not for viewers
        var s = _look.Settings;
        if (s.HideBots && ChatHighlights.IsBot(s, m)) return;
        if (s.HideCommands && ChatHighlights.IsCommand(m)) return;
        Add(ChatLine(m, s), m.Author.UserId, m.Author.Login, m.Simulated);
    }

    ChatOverlayLine ChatLine(ChatMessage m, ChatLookSettings s)
    {
        var o = s.Overlay ?? new();
        var parts = _look.Parts(m).Select(p => new ChatOverlayPart(p.Text, p.ImageUrl, Gif: ChatLook.GifShow(p))).ToList();
        var badges = o.Badges ? _look.BadgesFor(m).Select(b => b.ImageUrl).OfType<string>().ToList() : new List<string>();
        return new ChatOverlayLine(m.Id, "chat", m.Platform, m.Author.DisplayName, s.OwnNameColors ? m.Color : null, parts, badges, m.At.ToUnixTimeMilliseconds())
        {
            Login = m.Author.Login ?? "",
            Roles = m.Author.Roles.Select(r => r.ToLowerInvariant()).Distinct().ToList(),
            FirstTime = m.FirstTime,
        };
    }

    static ChatOverlayLine EventLine(ShowEvent ev)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var kind = ChatEvents.Kind(ev.Type);
        var source = kind == "reward" ? Data("platform") : ev.Source;
        var said = kind == "reward" ? Data("rewardInput") : ev.Text ?? "";
        var parts = new List<ChatOverlayPart> { new(ChatEvents.Headline(ev)) };
        if (said.Length > 0) parts.Add(new(said, Said: true));
        return new ChatOverlayLine(SimulatedGone.EventLine + ev.Id, "event", source, ev.Actor?.DisplayName ?? "", null, parts, Array.Empty<string>(), ev.At.ToUnixTimeMilliseconds(), kind)
        {
            Login = ev.Actor?.Login ?? "",
            Roles = ev.Actor?.Roles.Select(r => r.ToLowerInvariant()).Distinct().ToList() ?? (IReadOnlyList<string>)Array.Empty<string>(),
        };
    }

    void OnEvent(ShowEvent ev)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        switch (ev.Type)
        {
            // A simulated one is about simulated lines only.
            case "moderation.chat-cleared":
                Remove(l => (l.Simulated || !ev.Simulated) && string.Equals(l.Line.Platform, ev.Source, StringComparison.OrdinalIgnoreCase), cleared: !ev.Simulated);
                return;
            case "moderation.chat-message-deleted":
                var id = Data("targetMessageId");
                if (id.Length > 0) Remove(l => (l.Simulated || !ev.Simulated) && l.Line.Id == id);
                return;
            case "moderation.user-timed-out" or "moderation.user-banned":
                if (ev.Actor is { } who)
                    Remove(l => (l.Simulated || !ev.Simulated) && string.Equals(l.Line.Platform, ev.Source, StringComparison.OrdinalIgnoreCase)
                        && ((who.UserId.Length > 0 && l.UserId == who.UserId) || string.Equals(l.Login, who.Login, StringComparison.OrdinalIgnoreCase)));
                return;
        }
        var s = _look.Settings;
        if (!(s.Overlay ?? new()).Events || !ChatEvents.InChat(s, ev.Source, ev.Type)) return;
        Add(EventLine(ev), null, null, ev.Simulated);
    }

    /// <summary>
    /// Sends a made-up line to the browser source and the preview, to see the look: a chat message, or an event
    /// card like a raid. It counts as practice, so it goes when practice lines are cleared.
    /// </summary>
    public void Test(bool asEvent)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var id = "test-" + Guid.NewGuid().ToString("N")[..8];
        var line = asEvent
            ? new ChatOverlayLine(SimulatedGone.EventLine + id, "event", "twitch", "Cuetra", null, [new("Cuetra raided with 25 viewers"), new("This is a test event", Said: true)], Array.Empty<string>(), now, "raid")
            : new ChatOverlayLine(id, "chat", "twitch", "Cuetra", "#FF6B3D", [new("This is a test message. Hi chat!")], Array.Empty<string>(), now);
        Add(line, null, null, simulated: true);
    }

    void Add(ChatOverlayLine line, string? userId, string? login, bool simulated)
    {
        lock (_gate)
        {
            _lines.AddLast((line, userId, login, simulated));
            while (_lines.Count > Kept) _lines.RemoveFirst();
        }
        _overlay.Send(LineEvent, line);
        Changed?.Invoke();
    }

    /// <summary>Reads the newest real lines of chat history again, and has open pages do the same.</summary>
    void Refill()
    {
        var s = _look.Settings;
        var o = s.Overlay ?? new();
        var kept = new List<(ChatOverlayLine, string?, string?, bool)>();
        foreach (var e in _chat.Lines.Where(e => !e.Simulated))
        {
            if (e.Message is { Note: false } m && !(s.HideBots && ChatHighlights.IsBot(s, m)) && !(s.HideCommands && ChatHighlights.IsCommand(m)))
                kept.Add((ChatLine(m, s), m.Author.UserId, m.Author.Login, false));
            else if (e.Event is { } ev && o.Events && ChatEvents.InChat(s, ev.Source, ev.Type))
                kept.Add((EventLine(ev), null, null, false));
        }
        lock (_gate)
        {
            _lines.Clear();
            foreach (var l in kept.TakeLast(Kept)) _lines.AddLast(l);
        }
        _overlay.Send(ReloadEvent, new { });
        Changed?.Invoke();
    }

    /// <summary>A line came or went: Chat settings redraws its preview.</summary>
    public event Action? Changed;

    void Remove(Func<(ChatOverlayLine Line, string? UserId, string? Login, bool Simulated), bool> match, bool cleared = false)
    {
        List<string> ids;
        lock (_gate)
        {
            var hits = _lines.Where(match).ToList();
            foreach (var h in hits) _lines.Remove(h);
            ids = hits.Select(h => h.Line.Id).ToList();
        }
        if (ids.Count == 0) return;
        _overlay.Send(cleared ? ClearedEvent : RemovedEvent, new { ids });
        Changed?.Invoke();
    }

    public void Dispose() => _events.Dispose();
}
