using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;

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

    public ChatHeaderSettings Copy() => (ChatHeaderSettings)MemberwiseClone();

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
        return c;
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
    string CustomText)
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
    readonly object _gate = new();
    readonly IDisposable _subscription;
    int? _twitch, _youtube, _kick;

    public ChatHeader(EventBus bus, ChatLook look, ChatHub chat, GoalService goals)
    {
        _look = look;
        _chat = chat;
        _goals = goals;
        _look.Changed += Raise;
        _goals.Changed += Raise;
        _chat.ConnectionChanged += OnConnection;
        _subscription = bus.Subscribe("chat-header", OnEventAsync);
    }
    public event Action? Changed;

    public ChatHeaderView View()
    {
        var s = _look.Settings.Header.Normalized();
        var goal = s.ShowGoal && s.GoalId is { Length: > 0 } id ? _goals.Get(id) : null;
        var shown = s.StripOn && (goal is not null || s.ShowViewers || (s.ShowCustom && s.CustomText.Length > 0));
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
        return new ChatHeaderView(
            shown, goal is not null, goal?.Name ?? "", goal?.Display ?? "", goal?.Fill ?? 0,
            s.ShowViewers, watching, showTwitch, showYouTube, showKick,
            Count(twitch), Count(youtube), Count(kick), hint,
            s.ShowCustom && s.CustomText.Length > 0, s.CustomText);
    }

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
        _chat.ConnectionChanged -= OnConnection;
        _subscription.Dispose();
    }
}
