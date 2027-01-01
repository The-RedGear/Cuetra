using System.Globalization;
using Cuetra.Core.Ads;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Rewards;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Templating;
using Cuetra.Core.Timers;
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
    public const string Goal = "goal", Viewers = "viewers", TextKind = "text", Ad = "ad", Poll = "poll",
        Pinned = "pinned", Hype = "hype", Timer = "timer";
    public static readonly IReadOnlyList<string> Kinds = [Goal, Viewers, TextKind, Ad, Poll, Pinned, Hype, Timer];

    /// <summary>Pages that are only there while something is live: a pinned message, a hype train, a running timer, a poll, an ad.</summary>
    public static bool IsLive(string kind) => kind is Pinned or Hype or Timer or Poll or Ad;

    public string Kind { get; set; } = Viewers;
    /// <summary>Goal pages: which goal from the Goals page.</summary>
    public string? GoalId { get; set; }
    /// <summary>Text pages: the text, with %variables%.</summary>
    public string? Text { get; set; }
    /// <summary>Timer pages: which timer. Empty: the running one that ends soonest.</summary>
    public string? TimerId { get; set; }
    /// <summary>Text pages: an icon id, the same as recipes use (a built-in name or custom:name). Empty: none.</summary>
    public string? Icon { get; set; }
    /// <summary>Text pages: the icon's color, #RRGGBB. Empty: your accent color.</summary>
    public string? Color { get; set; }
    /// <summary>Live pages: the strip jumps to this page when it starts, like a new pin or a hype train.</summary>
    public bool Jump { get; set; } = true;
    public bool On { get; set; } = true;

    public HeaderPage Copy() => (HeaderPage)MemberwiseClone();
}

/// <summary>A page the strip can show right now. Viewers pages use the viewer counts on the view itself.</summary>
public sealed record HeaderPageView(string Kind, string Label, string Value, double Fill, string Text)
{
    /// <summary>Tells pages apart while the list changes, like goal:abc or timer:xyz.</summary>
    public string Key { get; init; } = Kind;
    /// <summary>An icon id, the same as recipes use, or empty.</summary>
    public string Icon { get; init; } = "";
    /// <summary>Text pages: the icon's color, #RRGGBB, or null for your accent color.</summary>
    public string? Color { get; init; }
    /// <summary>The strip jumps here when this page starts.</summary>
    public bool Jump { get; init; }
    public bool IsGoal => Kind is HeaderPage.Goal;
    /// <summary>A label, a value and a bar: goals and the hype train.</summary>
    public bool IsBar => Kind is HeaderPage.Goal or HeaderPage.Hype;
    public bool IsViewers => Kind == HeaderPage.Viewers;
    public bool IsLine => Kind is HeaderPage.TextKind or HeaderPage.Ad or HeaderPage.Poll or HeaderPage.Pinned or HeaderPage.Timer;
    public bool HasIcon => Icon.Length > 0;
}

/// <summary>
/// What a recipe put in the strip, until when. Until is null for a reminder, which stays until it is
/// marked done. Color is #RRGGBB or null for the accent color. Id tells one apart from the next, so
/// the same text shown twice plays its animation again.
/// </summary>
public sealed record HeaderTakeover(string Text, string? Color, DateTimeOffset? Until, int Waiting, string Animation = HeaderAnimations.Slide, long Id = 0)
{
    public TimeSpan Length { get; init; }
    /// <summary>An icon id, the same as recipes use, or empty.</summary>
    public string Icon { get; init; } = "";
    /// <summary>The name a recipe gave it, so Mark chat header done can find it. Empty: none.</summary>
    public string Name { get; init; } = "";
    /// <summary>How the animation plays: its speed, direction and, for scroll across, when it ends.</summary>
    public HeaderMotionOptions Motion { get; init; } = HeaderMotionOptions.Default;
    public bool Reminder => Until is null;
    public bool HasIcon => Icon.Length > 0;
    /// <summary>"2 more" when others wait behind it, or empty.</summary>
    public string More => Waiting > 0 ? $"{Waiting} more" : "";
}

/// <summary>A message pinned in your chat, as the header saw it last.</summary>
public sealed record HeaderPin(string Id, string User, string Message, string Until);

/// <summary>How a recipe's text comes into the header strip.</summary>
public static class HeaderAnimations
{
    public const string Slide = "slide in", Fade = "fade", Pop = "pop", Type = "typewriter", Scroll = "scroll across", None = "none";
    public static readonly IReadOnlyList<string> All = [Slide, Fade, Pop, Type, Scroll, None];

    /// <summary>The animation by its name, any case. Null when there is none by that name.</summary>
    public static string? Find(string? name) => All.FirstOrDefault(a => string.Equals(a, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The settings of each animation. Slide in, fade and pop: Speed. Slide in: From. Pop: Bounce.
/// Typewriter: Letters a second and Cursor. Scroll across: ScrollSpeed (pixels a second), the way it
/// moves, and Passes: 0 scrolls until its time is up, 1 to 3 end it once the text has gone by that often.
/// </summary>
public sealed record HeaderMotionOptions
{
    public const string Slow = "slow", Normal = "normal", Fast = "fast";
    public static readonly IReadOnlyList<string> Speeds = [Slow, Normal, Fast];
    public const string FromBelow = "from below", FromAbove = "from above", FromLeft = "from the left", FromRight = "from the right";
    public static readonly IReadOnlyList<string> Froms = [FromBelow, FromAbove, FromLeft, FromRight];
    public const string RightToLeft = "right to left", LeftToRight = "left to right";
    public static readonly IReadOnlyList<string> Ways = [RightToLeft, LeftToRight];
    public const string UntilTimeUp = "when its time is up", Once = "after 1 pass", Twice = "after 2 passes", Three = "after 3 passes";
    public static readonly IReadOnlyList<string> Endings = [UntilTimeUp, Once, Twice, Three];
    public const int MinLetters = 5, MaxLetters = 100, MinScroll = 20, MaxScroll = 400;

    public static readonly HeaderMotionOptions Default = new();

    public string Speed { get; init; } = Normal;
    public string From { get; init; } = FromBelow;
    public bool Bounce { get; init; } = true;
    public int Letters { get; init; } = 30;
    public bool Cursor { get; init; }
    public int ScrollSpeed { get; init; } = 70;
    public string Way { get; init; } = RightToLeft;
    public int Passes { get; init; }

    /// <summary>How much longer than normal slide in, fade and pop take: 2 for slow, 0.5 for fast.</summary>
    public double Stretch => Speed switch { Slow => 2, Fast => 0.5, _ => 1 };

    /// <summary>
    /// The longest a scroll across that ends after its passes can take, for text of this length. The
    /// Chat window ends it as soon as the text has really gone by; this only ends it when no Chat window
    /// is open to say so. It counts on a wide strip, so it never cuts one short.
    /// </summary>
    public TimeSpan LongestScroll(string text)
    {
        var onePass = (1600 + 9.0 * text.Length) / ScrollSpeed;
        return TimeSpan.FromSeconds(Math.Min(3600, Math.Ceiling(Passes * onePass + 1)));
    }

    /// <summary>
    /// Reads the settings the animation uses, with variables filled in. Settings the animation does not
    /// use are not read, so a leftover value never stops the step. Throws ArgumentException that says what to fix.
    /// </summary>
    public static HeaderMotionOptions Read(string animation, Func<string, string?> arg)
    {
        string Pick(string name, string label, IReadOnlyList<string> choices, string fallback)
        {
            var raw = (arg(name) ?? "").Trim();
            if (raw.Length == 0) return fallback;
            return choices.FirstOrDefault(c => c.Equals(raw, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"{label} is {string.Join(", ", choices)}, not \"{raw}\".");
        }
        int Number(string name, string label, int min, int max, int fallback)
        {
            var raw = (arg(name) ?? "").Trim();
            if (raw.Length == 0) return fallback;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
                throw new ArgumentException($"{label} is {min} to {max}, not \"{raw}\".");
            return (int)Math.Round(n);
        }
        bool Switch(string name, string label, bool fallback) => (arg(name) ?? "").Trim().ToLowerInvariant() switch
        {
            "" => fallback,
            "false" or "no" or "off" or "0" => false,
            "true" or "yes" or "on" or "1" => true,
            var other => throw new ArgumentException($"{label} is true or false, not \"{other}\"."),
        };

        var d = Default;
        return animation switch
        {
            HeaderAnimations.Slide => d with { Speed = Pick("speed", "Speed", Speeds, Normal), From = Pick("from", "Comes in", Froms, FromBelow) },
            HeaderAnimations.Fade => d with { Speed = Pick("speed", "Speed", Speeds, Normal) },
            HeaderAnimations.Pop => d with { Speed = Pick("speed", "Speed", Speeds, Normal), Bounce = Switch("bounce", "Bounce", true) },
            HeaderAnimations.Type => d with { Letters = Number("letters", "Letters a second", MinLetters, MaxLetters, 30), Cursor = Switch("cursor", "Show a cursor", false) },
            HeaderAnimations.Scroll => d with
            {
                ScrollSpeed = Number("scrollSpeed", "Scroll speed", MinScroll, MaxScroll, 70),
                Way = Pick("scrollWay", "Scrolls", Ways, RightToLeft),
                Passes = Endings.ToList().IndexOf(Pick("scrollEnds", "Ends", Endings, UntilTimeUp)),
            },
            _ => d,
        };
    }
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
    readonly EventBus _bus;
    int? _twitch, _youtube, _kick;
    sealed record Pending(string Text, string? Color, TimeSpan For, string Animation, string Icon, string Name, long Id, HeaderMotionOptions Motion);
    readonly Queue<Pending> _waiting = new();
    readonly List<HeaderTakeover> _reminders = new();
    HeaderTakeover? _takeover;
    long _nextId;
    ITimer? _takeoverTimer;

    // Live pages, from Watch.
    TimerService? _timers;
    Func<HypeTrainState>? _hype;
    PlatformControl? _twitchApi;
    ActivityLog? _activity;
    ITimer? _pinTimer;
    HeaderPin? _pin;
    string? _pinProblem;
    int _pinChecking;

    /// <summary>How often the header asks Twitch what is pinned. Twitch sends no event for pins.</summary>
    public static readonly TimeSpan PinCheckEvery = TimeSpan.FromSeconds(15);
    public const int MaxReminders = 20;
    public const string DoneType = "chat.header-done";

    /// <summary>The icons you added, so the strip can use them. Set by ShowHost.</summary>
    public Cuetra.Core.Icons.IconLibrary? Icons { get; set; }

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
        _bus = bus;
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
    /// With no <paramref name="duration"/> it is a reminder: it stays until it is marked done, under
    /// any timed text. A reminder with the same <paramref name="name"/> as one showing replaces it.
    /// A scroll across that ends after its passes ignores <paramref name="duration"/>: the Chat window
    /// calls <see cref="Played"/> when the text has gone by, and <see cref="HeaderMotionOptions.LongestScroll"/>
    /// ends it when no Chat window is open. Returns its Id.
    /// </summary>
    public long TakeOver(string text, TimeSpan? duration, string? color = null, bool now = false, string animation = HeaderAnimations.Slide,
        string? icon = null, string? name = null, HeaderMotionOptions? motion = null)
    {
        motion ??= HeaderMotionOptions.Default;
        animation = HeaderAnimations.Find(animation) ?? throw new ArgumentException($"There is no animation called {animation}. Use {string.Join(", ", HeaderAnimations.All)}.");
        var iconName = RecipeIcons.Usable(icon, Icons) ?? throw new ArgumentException($"There is no icon called {icon}. Pick one in Icon and color, or add your own there.");
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new ArgumentException("There is no text to show.");
        if (text.Length > 300) text = text[..300];
        if (duration is { } d && (d <= TimeSpan.Zero || d > TimeSpan.FromHours(1))) throw new ArgumentException("Show it for 1 second to 1 hour, or leave the time empty to keep it until it is marked done.");
        if (duration is not null && animation == HeaderAnimations.Scroll && motion.Passes > 0) duration = motion.LongestScroll(text);
        var label = (name ?? "").Trim();
        long id;
        lock (_gate)
        {
            if (duration is null)
            {
                var reminder = new HeaderTakeover(text, color, null, 0, animation, id = ++_nextId) { Length = TimeSpan.FromSeconds(10), Icon = iconName, Name = label, Motion = motion };
                var same = label.Length == 0 ? -1 : _reminders.FindIndex(r => r.Name.Equals(label, StringComparison.OrdinalIgnoreCase));
                if (same >= 0) _reminders[same] = reminder;
                else
                {
                    _reminders.Add(reminder);
                    if (_reminders.Count > MaxReminders) _reminders.RemoveAt(0);
                }
            }
            else
            {
                if (now) _waiting.Clear();
                _waiting.Enqueue(new Pending(text, color, duration.Value, animation, iconName, label, id = ++_nextId, motion));
                if (now || _takeover is null) NextLocked();
            }
        }
        Raise();
        return id;
    }

    /// <summary>Ends what a recipe put in the strip, reminders too, and drops any waiting. Returns how many were taken away.</summary>
    public int ClearTakeovers()
    {
        int gone;
        lock (_gate)
        {
            gone = _waiting.Count + (_takeover is null ? 0 : 1) + _reminders.Count;
            _waiting.Clear();
            _reminders.Clear();
            _takeover = null;
            _takeoverTimer?.Dispose();
            _takeoverTimer = null;
        }
        Raise();
        return gone;
    }

    /// <summary>
    /// The Chat window says a scroll across that ends after its passes has gone by. The timed one with
    /// this Id ends, as when its time is up: the next one or the pages come back. A reminder stays, the
    /// window just stops scrolling it. False when it is not showing or does not end that way.
    /// </summary>
    public bool Played(long id)
    {
        lock (_gate)
        {
            if (_takeover is not { } t || t.Id != id || t.Animation != HeaderAnimations.Scroll || t.Motion.Passes == 0) return false;
            NextLocked();
        }
        Raise();
        return true;
    }

    /// <summary>The Done button: marks the line with this Id done. False when it is gone already.</summary>
    public bool Done(long id) => Finish(t => t.Id == id, all: false, by: "you", simulated: false) > 0;

    /// <summary>
    /// Marks lines done for a recipe. <paramref name="which"/>: "the one showing", "by name" (with
    /// <paramref name="name"/>) or "every reminder". Returns how many were marked done.
    /// </summary>
    public int MarkDone(string which, string? name = null, bool simulated = false)
    {
        switch (which)
        {
            case DoneShowing:
                var shown = CurrentTakeover();
                return shown is null ? 0 : Finish(t => t.Id == shown.Id, all: false, by: "recipe", simulated);
            case DoneNamed:
                var n = (name ?? "").Trim();
                if (n.Length == 0) throw new ArgumentException("Name which one to mark done.");
                return Finish(t => t.Name.Equals(n, StringComparison.OrdinalIgnoreCase), all: true, by: "recipe", simulated);
            case DoneReminders:
                return Finish(t => t.Reminder, all: true, by: "recipe", simulated);
            default:
                throw new ArgumentException($"Which is {DoneShowing}, {DoneNamed} or {DoneReminders}, not \"{which}\".");
        }
    }

    public const string DoneShowing = "the one showing", DoneNamed = "by name", DoneReminders = "every reminder";
    public static readonly IReadOnlyList<string> DoneChoices = [DoneShowing, DoneNamed, DoneReminders];

    int Finish(Func<HeaderTakeover, bool> match, bool all, string by, bool simulated)
    {
        var done = new List<HeaderTakeover>();
        lock (_gate)
        {
            if (_takeover is { } t && t.Until > _time.GetUtcNow() && match(t))
            {
                done.Add(t);
                NextLocked();
            }
            if (all || done.Count == 0)
            {
                foreach (var r in _reminders.Where(match).Reverse().ToList())
                {
                    done.Add(r);
                    _reminders.Remove(r);
                    if (!all) break;
                }
            }
            if (all)
            {
                HeaderTakeover As(Pending p) => new(p.Text, p.Color, DateTimeOffset.MaxValue, 0, p.Animation, p.Id) { Name = p.Name, Icon = p.Icon };
                var keep = _waiting.Where(p => !match(As(p))).ToList();
                foreach (var p in _waiting.Except(keep).ToList()) done.Add(As(p));
                _waiting.Clear();
                foreach (var p in keep) _waiting.Enqueue(p);
            }
        }
        if (done.Count == 0) return 0;
        Raise();
        foreach (var t in done)
        {
            _ = _bus.PublishAsync(new ShowEvent
            {
                Source = "cuetra", Type = DoneType, Simulated = simulated, At = _time.GetUtcNow(),
                Data = new Dictionary<string, object?>
                {
                    ["headerText"] = t.Text, ["headerName"] = t.Name, ["headerDoneBy"] = by,
                    ["headerReminder"] = t.Reminder ? "true" : "false",
                },
            });
        }
        return done.Count;
    }

    void NextLocked()
    {
        _takeoverTimer?.Dispose();
        _takeoverTimer = null;
        if (_waiting.Count == 0) { _takeover = null; return; }
        var p = _waiting.Dequeue();
        _takeover = new HeaderTakeover(p.Text, p.Color, _time.GetUtcNow() + p.For, _waiting.Count, p.Animation, p.Id) { Length = p.For, Icon = p.Icon, Name = p.Name, Motion = p.Motion };
        _takeoverTimer = _time.CreateTimer(_ => { lock (_gate) NextLocked(); Raise(); }, null, p.For, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Timed text first; when none shows, the newest reminder. Waiting counts what is behind it.</summary>
    HeaderTakeover? CurrentTakeover()
    {
        lock (_gate)
        {
            if (_takeover is { } t && t.Until <= _time.GetUtcNow()) NextLocked();
            if (_takeover is { } now) return now with { Waiting = _waiting.Count + _reminders.Count };
            return _reminders.Count > 0 ? _reminders[^1] with { Waiting = _reminders.Count - 1 } : null;
        }
    }

    /// <summary>Every reminder waiting to be marked done, newest first.</summary>
    public IReadOnlyList<HeaderTakeover> Reminders() { lock (_gate) return _reminders.AsEnumerable().Reverse().ToList(); }

    /// <summary>
    /// Gives the strip what its live pages read: running timers, the hype train and Twitch for the
    /// pinned message. Called once by the host. <paramref name="checkPins"/> off: only RefreshPinAsync asks.
    /// </summary>
    public void Watch(TimerService timers, Func<HypeTrainState> hype, PlatformControl twitch, ActivityLog activity, bool checkPins = true)
    {
        _timers = timers;
        _hype = hype;
        _twitchApi = twitch;
        _activity = activity;
        _timers.Changed += Raise;
        if (checkPins) _pinTimer = _time.CreateTimer(_ => _ = RefreshPinAsync(), null, TimeSpan.FromSeconds(2), PinCheckEvery);
    }

    /// <summary>The message pinned in your chat as last seen, or null.</summary>
    public HeaderPin? Pin { get { lock (_gate) return _pin; } }

    /// <summary>
    /// Asks Twitch what is pinned, when a Pinned page is on and Twitch is signed in. A message that was
    /// unpinned leaves the strip. A problem is written to Activity once, then again only if it changes.
    /// </summary>
    public async Task RefreshPinAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _pinChecking, 1) == 1) return;
        try
        {
            var wanted = _look.Settings.Header.PagesOrDefault().Any(p => p.On && p.Kind == HeaderPage.Pinned) && _look.Settings.Header.StripOn;
            var run = _twitchApi?.Execute;
            HeaderPin? pin = null;
            string? problem = null;
            if (wanted && run is not null)
            {
                try
                {
                    var vars = await run("twitch.pin-get", new Dictionary<string, string>(), ct).ConfigureAwait(false);
                    if (vars.GetValueOrDefault("pinnedFound") == "true")
                        pin = new HeaderPin(vars.GetValueOrDefault("pinnedMessageId") ?? "", vars.GetValueOrDefault("pinnedUser") ?? "",
                            vars.GetValueOrDefault("pinnedMessage") ?? "", vars.GetValueOrDefault("pinnedUntil") ?? "");
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { problem = ex.Message; }
            }
            bool changed;
            string? tell = null;
            lock (_gate)
            {
                changed = _pin != pin;
                _pin = pin;
                if (problem is not null && problem != _pinProblem) tell = problem;
                _pinProblem = problem;
            }
            if (tell is not null) _activity?.Warn("chat", $"The chat header could not read your pinned message from Twitch: {tell} It tries again every {PinCheckEvery.TotalSeconds:0} seconds.");
            if (changed) Raise();
        }
        finally { Interlocked.Exchange(ref _pinChecking, 0); }
    }

    public ChatHeaderView View()
    {
        var s = _look.Settings.Header.Normalized();
        var pages = s.PagesOrDefault().Where(p => p.On).Select(Keyed).OfType<HeaderPageView>().ToList();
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

    HeaderPageView? Keyed(HeaderPage page, int index) => PageView(page) is { } v
        ? v with
        {
            Key = $"{index}:{page.Kind}:{page.GoalId ?? page.TimerId ?? ""}" + (page.Kind == HeaderPage.Pinned && Pin is { } pin ? ":" + pin.Id : ""),
            Jump = page.Jump && HeaderPage.IsLive(page.Kind),
        }
        : null;

    /// <summary>What one page shows now, or null when it has nothing to show (no poll running, no ad known).</summary>
    HeaderPageView? PageView(HeaderPage page)
    {
        switch (page.Kind)
        {
            case HeaderPage.Pinned:
            {
                if (Pin is not { } pin) return null;
                var who = pin.User.Length > 0 ? pin.User + ": " : "";
                return new HeaderPageView(page.Kind, "Pinned", pin.Until, 0, who + pin.Message) { Icon = "pin" };
            }
            case HeaderPage.Hype:
            {
                if (_hype?.Invoke() is not { Active: true } h) return null;
                var left = h.ExpiresAt is { } end && end > _time.GetUtcNow() ? Clock(end - _time.GetUtcNow()) + " left" : $"{h.Percent}%";
                return new HeaderPageView(page.Kind, $"Hype train level {h.Level}", left, Math.Clamp(h.Percent / 100.0, 0, 1),
                    $"Hype train level {h.Level}, {h.Percent}%, {left}") { Icon = "bolt" };
            }
            case HeaderPage.Timer:
            {
                if (_timers is null) return null;
                var running = _timers.All().Where(t => t.State is TimerState.Running or TimerState.Paused && t.Mode is not (TimerMode.HypeTrain or TimerMode.Schedule)).ToList();
                var t = page.TimerId is { Length: > 0 } tid
                    ? running.FirstOrDefault(r => r.Id == tid)
                    : running.OrderBy(r => r.Remaining ?? TimeSpan.MaxValue).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (t is null) return null;
                var paused = t.State == TimerState.Paused ? ", paused" : "";
                return new HeaderPageView(page.Kind, t.Name, t.Display, 0, $"{t.Name}  {t.Display}{paused}") { Icon = "clock" };
            }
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
                return bare.Length == 0 ? null : new HeaderPageView(page.Kind, "", "", 0, line) { Icon = RecipeIcons.Usable(page.Icon, Icons) ?? "", Color = page.Color };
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
        lock (_gate) { _takeoverTimer?.Dispose(); _pinTimer?.Dispose(); }
        if (_timers is not null) _timers.Changed -= Raise;
        _chat.ConnectionChanged -= OnConnection;
        _subscription.Dispose();
    }
}
