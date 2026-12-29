using System.Globalization;
using Cuetra.Core.Ads;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Rewards;
using Cuetra.Core.Templating;
using Cuetra.Core.Variables;

namespace Cuetra.Core.Chat;

/// <summary>What sits in the Chat window strip under the tabs. Saved with the rest of Chat settings.</summary>
public sealed class ChatHeaderSettings
{
    /// <summary>The strip under the chat tabs. Off hides it completely. On by default, with a simple sub goal and viewers.</summary>
    public bool StripOn { get; set; } = true;
    public bool ShowGoal { get; set; } = true;
    /// <summary>The goal from the Goals page the bar shows. Empty: none. Null: the settings below have not moved to the Goals page yet.</summary>
    public string? GoalId { get; set; }

    // From before the Goals page. Read once by HeaderGoals, then only kept so nothing that was set up is lost.
    /// <summary>simple: a plain sub count. advanced: a combined daily goal, like the Gearworks Goal Bar.</summary>
    public string GoalMode { get; set; } = "simple";
    /// <summary>Simple mode: how many Twitch subs this stream is aiming for.</summary>
    public int SimpleGoal { get; set; } = 15;
    public bool ShowViewers { get; set; } = true;
    public bool ShowCustom { get; set; }
    public string CustomText { get; set; } = "";
    /// <summary>Advanced mode: the combined target. Gearworks Goal Bar starts at 3500.</summary>
    public int CombinedGoal { get; set; } = 3500;
    public int BitPoints { get; set; } = 1;
    public int Tier1Sub { get; set; } = 300;
    public int Tier2Sub { get; set; } = 500;
    public int Tier3Sub { get; set; } = 1250;
    public int PrimeSub { get; set; } = 300;
    /// <summary>Points for each dollar of a Super Chat, Super Sticker or other tip.</summary>
    public int DollarPoints { get; set; } = 100;
    /// <summary>Points for a Channel Point reward redemption.</summary>
    public int RewardPoints { get; set; } = 10;

    /// <summary>The pages the strip goes through, in order. Null: made from the settings above the first time they are changed.</summary>
    public List<HeaderPage>? Pages { get; set; }

    /// <summary>Seconds before the strip moves to its next page by itself. 0: only with the arrows.</summary>
    public int SwitchSeconds { get; set; } = 15;

    /// <summary>The pages as they are now: the saved list, or the old single strip as pages.</summary>
    public List<HeaderPage> PagesOrDefault()
    {
        if (Pages is { } saved) return saved.Select(p => p.Copy()).ToList();
        var pages = new List<HeaderPage>();
        if (ShowGoal && GoalId is { Length: > 0 } id) pages.Add(new HeaderPage { Kind = HeaderPage.Goal, GoalId = id });
        if (ShowViewers) pages.Add(new HeaderPage { Kind = HeaderPage.Viewers });
        if (ShowCustom && (CustomText ?? "").Trim().Length > 0) pages.Add(new HeaderPage { Kind = HeaderPage.TextKind, Text = CustomText!.Trim() });
        return pages;
    }

    /// <summary>True when the strip has a page for this goal that is on.</summary>
    public bool ShowsGoal(string id) => StripOn && PagesOrDefault().Any(p => p.On && p.Kind == HeaderPage.Goal && string.Equals(p.GoalId, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a page for a goal at the front (or turns its page on), or takes its pages away.</summary>
    public void SetGoalShown(string id, bool on)
    {
        var pages = PagesOrDefault();
        bool Mine(HeaderPage p) => p.Kind == HeaderPage.Goal && string.Equals(p.GoalId, id, StringComparison.OrdinalIgnoreCase);
        if (on)
        {
            if (pages.FirstOrDefault(Mine) is { } page) page.On = true;
            else pages.Insert(0, new HeaderPage { Kind = HeaderPage.Goal, GoalId = id });
            StripOn = true;
            GoalId = id;
        }
        else
        {
            pages.RemoveAll(Mine);
            if (string.Equals(GoalId, id, StringComparison.OrdinalIgnoreCase)) GoalId = "";
        }
        Pages = pages;
    }

    public ChatHeaderSettings Copy()
    {
        var c = (ChatHeaderSettings)MemberwiseClone();
        c.Pages = Pages?.Select(p => p.Copy()).ToList();
        return c;
    }

    public ChatHeaderSettings Normalized()
    {
        var c = Copy();
        c.GoalMode = c.GoalMode is "advanced" ? "advanced" : "simple";
        c.SimpleGoal = Math.Clamp(c.SimpleGoal, 1, 1_000_000);
        c.CustomText = (c.CustomText ?? "").Trim();
        if (c.CustomText.Length > 200) c.CustomText = c.CustomText[..200];
        c.CombinedGoal = Math.Clamp(c.CombinedGoal, 1, 10_000_000);
        c.BitPoints = Math.Clamp(c.BitPoints, 0, 100_000);
        c.Tier1Sub = Math.Clamp(c.Tier1Sub, 0, 1_000_000);
        c.Tier2Sub = Math.Clamp(c.Tier2Sub, 0, 1_000_000);
        c.Tier3Sub = Math.Clamp(c.Tier3Sub, 0, 1_000_000);
        c.PrimeSub = Math.Clamp(c.PrimeSub, 0, 1_000_000);
        c.DollarPoints = Math.Clamp(c.DollarPoints, 0, 100_000);
        c.RewardPoints = Math.Clamp(c.RewardPoints, 0, 100_000);
        c.SwitchSeconds = c.SwitchSeconds <= 0 ? 0 : Math.Clamp(c.SwitchSeconds, 5, 3600);
        c.Pages = c.Pages?.Where(p => HeaderPage.Kinds.Contains(p.Kind)).ToList();
        return c;
    }
}

/// <summary>One page of the Chat window header strip.</summary>
public sealed class HeaderPage
{
    public const string Goal = "goal", Viewers = "viewers", TextKind = "text", Ad = "ad", Poll = "poll";
    public static readonly IReadOnlyList<string> Kinds = [Goal, Viewers, TextKind, Ad, Poll];

    public string Kind { get; set; } = Viewers;
    /// <summary>Goal pages: which goal from the Goals page.</summary>
    public string? GoalId { get; set; }
    /// <summary>Text pages: the text, with %variables%.</summary>
    public string? Text { get; set; }
    public bool On { get; set; } = true;

    public HeaderPage Copy() => (HeaderPage)MemberwiseClone();
}

/// <summary>A page the strip can show right now. Viewers pages use the viewer counts on the view itself.</summary>
public sealed record HeaderPageView(string Kind, string Label, string Value, double Fill, string Text)
{
    public bool IsGoal => Kind == HeaderPage.Goal;
    public bool IsViewers => Kind == HeaderPage.Viewers;
    public bool IsLine => Kind is HeaderPage.TextKind or HeaderPage.Ad or HeaderPage.Poll;
}

/// <summary>What a recipe put in the strip, until when. Color is #RRGGBB or null for the accent color. Id tells one apart from the next, so the same text shown twice plays its animation again.</summary>
public sealed record HeaderTakeover(string Text, string? Color, DateTimeOffset Until, int Waiting, string Animation = HeaderAnimations.Slide, long Id = 0)
{
    public TimeSpan Length { get; init; }
}

/// <summary>How a recipe's text comes into the header strip.</summary>
public static class HeaderAnimations
{
    public const string Slide = "slide in", Fade = "fade", Pop = "pop", Type = "typewriter", Scroll = "scroll across", None = "none";
    public static readonly IReadOnlyList<string> All = [Slide, Fade, Pop, Type, Scroll, None];

    /// <summary>The animation by its name, any case. Null when there is none by that name.</summary>
    public static string? Find(string? name) => All.FirstOrDefault(a => string.Equals(a, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>What the Chat window draws in the header strip right now.</summary>
public sealed record ChatHeaderView(
    bool Shown,
    bool ShowGoal,
    string GoalLabel,
    string GoalValue,
    double GoalFill,
    bool ShowViewers,
    string Watching,
    bool ShowTwitch,
    bool ShowYouTube,
    bool ShowKick,
    string TwitchViewers,
    string YouTubeViewers,
    string KickViewers,
    string ViewerHint,
    bool ShowCustom,
    string CustomText,
    IReadOnlyList<HeaderPageView> Pages,
    HeaderTakeover? Takeover,
    int SwitchSeconds)
{
    public string TwitchPlatform => "twitch";
    public string YouTubePlatform => "youtube";
    public string KickPlatform => "kick";
}

/// <summary>
/// The Chat window header strip: a goal picked from the Goals page, live viewer counts from Twitch,
/// YouTube and Kick, and a line of your own text.
/// </summary>
public sealed class ChatHeader : IDisposable
{
    readonly ChatLook _look;
    readonly ChatHub _chat;
    readonly GoalService _goals;
    readonly AdService? _ads;
    readonly PollService? _polls;
    readonly Func<VariableStore?> _variables;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    int? _twitch, _youtube, _kick;
    readonly Queue<(string Text, string? Color, TimeSpan For, string Animation)> _waiting = new();
    HeaderTakeover? _takeover;
    long _nextId;
    ITimer? _takeoverTimer;

    public ChatHeader(EventBus bus, ChatLook look, ChatHub chat, GoalService goals, AdService? ads = null, PollService? polls = null,
        Func<VariableStore?>? variables = null, TimeProvider? time = null)
    {
        _look = look;
        _chat = chat;
        _goals = goals;
        _ads = ads;
        _polls = polls;
        _variables = variables ?? (() => null);
        _time = time ?? TimeProvider.System;
        _look.Changed += Raise;
        _goals.Changed += Raise;
        if (_ads is not null) _ads.Changed += Raise;
        if (_polls is not null) _polls.Changed += Raise;
        _chat.ConnectionChanged += OnConnection;
        _subscription = bus.Subscribe("chat-header", OnEventAsync);
    }
    public event Action? Changed;

    /// <summary>
    /// A recipe takes over the strip for a while, then the pages come back. One that comes while
    /// another shows waits its turn, unless <paramref name="now"/> puts it on right away.
    /// </summary>
    public void TakeOver(string text, TimeSpan duration, string? color = null, bool now = false, string animation = HeaderAnimations.Slide)
    {
        animation = HeaderAnimations.Find(animation) ?? throw new ArgumentException($"There is no animation called {animation}. Use {string.Join(", ", HeaderAnimations.All)}.");
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new ArgumentException("There is no text to show.");
        if (text.Length > 300) text = text[..300];
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromHours(1)) throw new ArgumentException("Show it for 1 second to 1 hour.");
        lock (_gate)
        {
            if (now) _waiting.Clear();
            _waiting.Enqueue((text, color, duration, animation));
            if (now || _takeover is null) NextLocked();
        }
        Raise();
    }

    /// <summary>Ends what a recipe put in the strip, and drops any waiting. Returns how many were taken away.</summary>
    public int ClearTakeovers()
    {
        int gone;
        lock (_gate)
        {
            gone = _waiting.Count + (_takeover is null ? 0 : 1);
            _waiting.Clear();
            _takeover = null;
            _takeoverTimer?.Dispose();
            _takeoverTimer = null;
        }
        Raise();
        return gone;
    }

    void NextLocked()
    {
        _takeoverTimer?.Dispose();
        _takeoverTimer = null;
        if (_waiting.Count == 0) { _takeover = null; return; }
        var (text, color, length, animation) = _waiting.Dequeue();
        _takeover = new HeaderTakeover(text, color, _time.GetUtcNow() + length, _waiting.Count, animation, ++_nextId) { Length = length };
        _takeoverTimer = _time.CreateTimer(_ => { lock (_gate) NextLocked(); Raise(); }, null, length, Timeout.InfiniteTimeSpan);
    }

    HeaderTakeover? CurrentTakeover()
    {
        lock (_gate)
        {
            if (_takeover is { } t && t.Until <= _time.GetUtcNow()) NextLocked();
            return _takeover is { } now ? now with { Waiting = _waiting.Count } : null;
        }
    }

    public ChatHeaderView View()
    {
        var s = _look.Settings.Header.Normalized();
        var pages = s.PagesOrDefault().Where(p => p.On).Select(PageView).OfType<HeaderPageView>().ToList();
        var goal = pages.FirstOrDefault(p => p.IsGoal);
        var takeover = CurrentTakeover();
        // A recipe's text shows even with the strip turned off: the recipe asked for it.
        var shown = takeover is not null || (s.StripOn && pages.Count > 0);
        int? twitch, youtube, kick;
        lock (_gate) { twitch = _twitch; youtube = _youtube; kick = _kick; }
        var showTwitch = Connected("twitch");
        var showYouTube = Connected("youtube");
        var showKick = Connected("kick");
        if (!showTwitch) twitch = null;
        if (!showYouTube) youtube = null;
        if (!showKick) kick = null;
        var known = new[] { twitch, youtube, kick }.Where(n => n is not null).Select(n => n!.Value).ToList();
        var watching = known.Count == 0 ? "-" : known.Sum().ToString(CultureInfo.InvariantCulture);
        var hint = ViewerHint(showTwitch, showYouTube, showKick, twitch, youtube, kick);
        var text = pages.FirstOrDefault(p => p.Kind == HeaderPage.TextKind);
        return new ChatHeaderView(
            shown, goal is not null, goal?.Label ?? "", goal?.Value ?? "", goal?.Fill ?? 0,
            pages.Any(p => p.IsViewers), watching, showTwitch, showYouTube, showKick,
            Count(twitch), Count(youtube), Count(kick), hint,
            text is not null, text?.Text ?? "", pages, takeover, s.SwitchSeconds);
    }

    /// <summary>What one page shows now, or null when it has nothing to show (no poll running, no ad known).</summary>
    HeaderPageView? PageView(HeaderPage page)
    {
        switch (page.Kind)
        {
            case HeaderPage.Goal:
                return page.GoalId is { Length: > 0 } id && _goals.Get(id) is { } g ? new HeaderPageView(page.Kind, g.Name, g.Display, g.Fill, "") : null;
            case HeaderPage.Viewers:
                return new HeaderPageView(page.Kind, "Viewers", "", 0, "");
            case HeaderPage.TextKind:
            {
                // %global.name% or just %name%. A name with no value stays as typed so a typo shows,
                // but a page that would be empty without them is skipped, like one waiting for a value.
                var vars = _variables();
                (bool, object?) Lookup(string name)
                {
                    var key = name.StartsWith("global.", StringComparison.OrdinalIgnoreCase) ? name[7..] : name;
                    return vars?.GetGlobal(key) is { } v ? (true, v.Value) : (false, null);
                }
                var line = Template.Render(page.Text ?? "", Lookup, out var missing).Trim();
                var bare = missing.Aggregate(line, (s, m) => s.Replace("%" + m + "%", "", StringComparison.Ordinal)).Trim();
                return bare.Length == 0 ? null : new HeaderPageView(page.Kind, "", "", 0, line);
            }
            case HeaderPage.Ad:
            {
                if (_ads?.State() is not { } a) return null;
                if (a.Running && a.EndsIn is { } left) return new HeaderPageView(page.Kind, "Ad running", Clock(left) + " left", 0, $"Ad running, {Clock(left)} left");
                return a.NextIn is { } next ? new HeaderPageView(page.Kind, "Next ad", Clock(next), 0, $"Next ad in {Clock(next)}") : null;
            }
            case HeaderPage.Poll:
            {
                var running = new[] { PollKind.Poll, PollKind.Prediction }.Select(k => _polls?.Latest(k)).FirstOrDefault(p => p?.IsRunning == true);
                if (running is null) return null;
                var lead = running.Options.OrderByDescending(o => o.Count).FirstOrDefault();
                var share = running.Total > 0 && lead is not null ? (double)lead.Count / running.Total : 0;
                var what = running.Kind == PollKind.Poll ? "Poll" : running.IsLocked ? "Prediction locked" : "Prediction";
                var leading = lead is not null && running.Total > 0 ? $", {lead.Title} leads with {share:P0}" : "";
                return new HeaderPageView(page.Kind, what, running.Title, share, $"{what}: {running.Title}{leading}");
            }
            default:
                return null;
        }
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (!ev.Simulated && Viewer(ev)) Raise();
        return Task.CompletedTask;
    }
    bool Viewer(ShowEvent ev)
    {
        var n = Number(ev.Data.GetValueOrDefault("viewerCount"));
        switch (ev.Source, ev.Type)
        {
            case ("twitch", "channel.viewer-count-update"):
                lock (_gate) _twitch = n is { } t ? Math.Max(0, t) : _twitch;
                return true;
            case ("twitch", "channel.stream-offline"):
                lock (_gate) _twitch = 0;
                return true;
            case ("youtube", "youtube.viewer-count-update"):
                lock (_gate) _youtube = n is { } y ? Math.Max(0, y) : _youtube;
                return true;
            case ("youtube", "broadcast.monitoring-ended"):
                lock (_gate) _youtube = 0;
                return true;
            case ("kick", "kick.viewer-count-update"):
            case ("kick", "channel.viewer-count-update"):
                lock (_gate) _kick = n is { } k ? Math.Max(0, k) : _kick;
                return true;
            default:
                return false;
        }
    }

    static string Count(int? n) => n is { } v ? v.ToString(CultureInfo.InvariantCulture) : "-";

    bool Connected(string platform) =>
        _chat.Connections.Any(c => string.Equals(c.Platform, platform, StringComparison.OrdinalIgnoreCase)
            && c.State is ConnectionState.Connected or ConnectionState.ReadOnly or ConnectionState.Connecting or ConnectionState.Reconnecting);

    void OnConnection(ConnectionStatus status)
    {
        if (status.State is ConnectionState.Disconnected or ConnectionState.Failed or ConnectionState.AuthFailed)
        {
            lock (_gate)
            {
                if (string.Equals(status.Platform, "twitch", StringComparison.OrdinalIgnoreCase)) _twitch = null;
                else if (string.Equals(status.Platform, "youtube", StringComparison.OrdinalIgnoreCase)) _youtube = null;
                else if (string.Equals(status.Platform, "kick", StringComparison.OrdinalIgnoreCase)) _kick = null;
            }
        }
        Raise();
    }

    static string ViewerHint(bool showTwitch, bool showYouTube, bool showKick, int? twitch, int? youtube, int? kick)
    {
        if (!showTwitch && !showYouTube && !showKick)
            return "Connect Twitch, YouTube or Kick to see viewer counts.";
        var missing = new List<string>();
        if (showTwitch && twitch is null) missing.Add("Twitch");
        if (showYouTube && youtube is null) missing.Add("YouTube");
        if (showKick && kick is null) missing.Add("Kick");
        if (missing.Count == 0) return "";
        return "No count yet for " + string.Join(" or ", missing) + ". A dash means that platform has not sent a live count.";
    }

    static int? Number(object? value) => value switch
    {
        null => null,
        int i => i,
        long l => l is >= int.MinValue and <= int.MaxValue ? (int)l : null,
        double d => (int)d,
        string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null,
    };

    void Raise() => Changed?.Invoke();

    public void Dispose()
    {
        _look.Changed -= Raise;
        _goals.Changed -= Raise;
        if (_ads is not null) _ads.Changed -= Raise;
        if (_polls is not null) _polls.Changed -= Raise;
        lock (_gate) _takeoverTimer?.Dispose();
        _chat.ConnectionChanged -= OnConnection;
        _subscription.Dispose();
    }
}
