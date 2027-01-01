using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;

namespace Cuetra.Twitch;

/// <summary>Kept in UserData/Connections/twitch-catchup.json. What Cuetra last knew about your channel.</summary>
public sealed class TwitchCatchUpState
{
    /// <summary>The channel this is about. Signing in as another channel starts over.</summary>
    public string BroadcasterId { get; set; } = "";

    /// <summary>The last time Cuetra was connected to Twitch and hearing follows live.</summary>
    public DateTimeOffset? LastSeen { get; set; }

    /// <summary>Who was subscribed the last time Cuetra looked. Null until the first look.</summary>
    public List<string>? Subscribers { get; set; }

    /// <summary>When <see cref="Subscribers"/> was read.</summary>
    public DateTimeOffset? SubscribersSavedAt { get; set; }
}

/// <summary>How one catch-up went, for tests and the Activity line.</summary>
public sealed record TwitchCatchUpResult(bool Baseline, int Follows, int Subs, int LeftOut, bool MoreFollowsThanRead);

/// <summary>
/// Follows and subs that happened while Cuetra was closed still reach your recipes. At startup it asks
/// Twitch for follows newer than the last time Cuetra was connected, and compares Twitch's list of
/// subscribers with the list saved last time. Each missed one is published as the same event a live
/// follow or sub is, with caughtUp = true in its data. Anyone viewer history already has a follow
/// (or a sub since the last look) for is skipped, so nothing counts twice. The very first run only
/// saves where things stand.
/// </summary>
public sealed class TwitchCatchUp
{
    public const string FileName = "twitch-catchup.json";

    /// <summary>A safety limit on follows read at startup: 50 pages of 100.</summary>
    internal const int MaxFollowPages = 50;

    /// <summary>A safety limit on subscribers read at startup: 200 pages of 100.</summary>
    internal const int MaxSubscriberPages = 200;

    /// <summary>How many names the "left out" Activity line lists.</summary>
    const int NamesShown = 20;

    readonly string _path;
    readonly ActivityLog _activity;
    readonly ViewerHistory _history;
    readonly Func<ShowEvent, Task> _publish;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly SemaphoreSlim _running = new(1, 1);
    readonly HashSet<string> _liveFollows = new(StringComparer.Ordinal);
    readonly HashSet<string> _liveSubs = new(StringComparer.Ordinal);
    TwitchCatchUpState? _state;

    /// <summary>
    /// False until this start's catch-up has read the follows. Until then the saved last-seen time is
    /// left alone, so a catch-up that could not reach Twitch tries the same stretch again next start.
    /// </summary>
    bool _ready;

    public TwitchCatchUp(string connectionsFolder, ActivityLog activity, ViewerHistory history, Func<ShowEvent, Task> publish, TimeProvider? time = null)
    {
        _path = Path.Combine(connectionsFolder, FileName);
        _activity = activity;
        _history = history;
        _publish = publish;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>What is saved now, for tests.</summary>
    public TwitchCatchUpState? State { get { lock (_gate) return Load(); } }

    /// <summary>Cuetra is connected and hearing Twitch live right now: remember it.</summary>
    public void MarkSeen()
    {
        lock (_gate)
        {
            if (!_ready || Load() is not { } state) return;
            state.LastSeen = _time.GetUtcNow();
            Save(state);
        }
    }

    /// <summary>A live follow or sub: the next catch-up must not give it again.</summary>
    public void SawLive(ShowEvent ev)
    {
        if (ev.Simulated || ev.Source != TwitchChatConnection.PlatformName) return;
        if (ev.Data.TryGetValue("caughtUp", out var c) && c is true) return;
        string? sub = null;
        lock (_gate)
        {
            switch (ev.Type)
            {
                case "channel.follow" when ev.Actor is { } who:
                    _liveFollows.Add(who.UserId);
                    return;
                case EventTypes.Subscription or EventTypes.Resubscription when ev.Actor is { } who:
                    sub = who.UserId;
                    break;
                case EventTypes.GiftSubscription:
                    sub = ev.Data.TryGetValue("recipientId", out var r) ? r?.ToString() : null;
                    break;
            }
            if (string.IsNullOrEmpty(sub)) return;
            _liveSubs.Add(sub);
            if (_ready && Load() is { Subscribers: { } saved } state && !saved.Contains(sub))
            {
                saved.Add(sub);
                Save(state);
            }
        }
    }

    /// <summary>
    /// Catches up follows and subs missed since the last time Cuetra was connected. Runs one at a time.
    /// With <paramref name="on"/> false it only moves the saved time forward, so turning it on later
    /// does not bring back old follows.
    /// </summary>
    public async Task<TwitchCatchUpResult> RunAsync(TwitchApi api, TwitchAccount me, bool on, int limit, CancellationToken ct = default)
    {
        await _running.WaitAsync(ct).ConfigureAwait(false);
        try { return await RunOnceAsync(api, me, on, Math.Clamp(limit, 1, 5000), ct).ConfigureAwait(false); }
        finally { _running.Release(); }
    }

    async Task<TwitchCatchUpResult> RunOnceAsync(TwitchApi api, TwitchAccount me, bool on, int limit, CancellationToken ct)
    {
        var startedAt = _time.GetUtcNow();
        TwitchCatchUpState? saved;
        lock (_gate)
        {
            _ready = false;
            saved = Load();
        }

        if (!on)
        {
            lock (_gate)
            {
                // Subscribers are forgotten too: turned back on, the first look at subs only saves who is subscribed.
                Save(new TwitchCatchUpState { BroadcasterId = me.UserId, LastSeen = startedAt });
                _ready = true;
            }
            return new TwitchCatchUpResult(true, 0, 0, 0, false);
        }

        // Never run before, or another channel: save where things stand and give nothing.
        if (saved is null || saved.BroadcasterId != me.UserId)
        {
            var now = await TrySubscribersAsync(api, ct).ConfigureAwait(false);
            lock (_gate)
            {
                Save(new TwitchCatchUpState
                {
                    BroadcasterId = me.UserId, LastSeen = startedAt,
                    Subscribers = now?.Select(s => s.UserId).ToList(), SubscribersSavedAt = now is null ? null : startedAt,
                });
                _ready = true;
            }
            _activity.Info("twitch", "Catch-up is set up. From the next start, follows and subs that happen while Cuetra is closed still reach your recipes.");
            return new TwitchCatchUpResult(true, 0, 0, 0, false);
        }

        var since = saved.LastSeen ?? startedAt;
        IReadOnlyList<TwitchFollower>? follows = null;
        var more = false;
        try { (follows, more) = await api.ReadFollowsSinceAsync(since, MaxFollowPages, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is StepException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _activity.Warn("twitch", $"Could not check Twitch for follows missed while Cuetra was closed: {ex.Message} Cuetra checks the same stretch again next start.");
        }
        var subs = await TrySubscribersAsync(api, ct).ConfigureAwait(false);

        // Subs: on Twitch's list now, not on the saved one, and not already seen by viewer history since that look.
        var missedSubs = new List<TwitchSubscriber>();
        if (subs is not null && saved.Subscribers is { } before)
        {
            var known = new HashSet<string>(before, StringComparer.Ordinal);
            missedSubs.AddRange(subs.Where(s => s.UserId.Length > 0 && s.UserId != me.UserId && !known.Contains(s.UserId)));
        }
        // Follows: oldest first, so a limit keeps the earliest.
        var missedFollows = (follows ?? Array.Empty<TwitchFollower>())
            .Where(f => f.UserId.Length > 0 && f.UserId != me.UserId && f.FollowedAt <= startedAt)
            .OrderBy(f => f.FollowedAt).ToList();

        var given = (Follows: 0, Subs: 0);
        var leftOut = new List<string>();
        foreach (var s in missedSubs)
        {
            if (SubAlreadyCounted(s.UserId, saved.SubscribersSavedAt)) continue;
            if (given.Follows + given.Subs >= limit) { leftOut.Add(s.Name.Length > 0 ? s.Name : s.Login); continue; }
            await _publish(SubEvent(s, me, startedAt)).ConfigureAwait(false);
            given.Subs++;
        }
        foreach (var f in missedFollows)
        {
            if (FollowAlreadyCounted(f.UserId)) continue;
            if (given.Follows + given.Subs >= limit) { leftOut.Add(f.Name.Length > 0 ? f.Name : f.Login); continue; }
            await _publish(FollowEvent(f, me)).ConfigureAwait(false);
            given.Follows++;
        }

        lock (_gate)
        {
            var state = Load() ?? saved;
            state.BroadcasterId = me.UserId;
            if (follows is not null) state.LastSeen = startedAt;
            if (subs is not null)
            {
                var ids = new HashSet<string>(subs.Select(s => s.UserId), StringComparer.Ordinal);
                ids.UnionWith(_liveSubs);
                state.Subscribers = ids.ToList();
                state.SubscribersSavedAt = startedAt;
            }
            Save(state);
            _ready = follows is not null;
        }

        Report(given.Follows, given.Subs, leftOut, limit, more);
        return new TwitchCatchUpResult(false, given.Follows, given.Subs, leftOut.Count, more);
    }

    async Task<IReadOnlyList<TwitchSubscriber>?> TrySubscribersAsync(TwitchApi api, CancellationToken ct)
    {
        try { return await api.ReadSubscribersAsync(MaxSubscriberPages, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is StepException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _activity.Warn("twitch", $"Could not check Twitch for subs missed while Cuetra was closed: {ex.Message}");
            return null;
        }
    }

    bool FollowAlreadyCounted(string userId)
    {
        lock (_gate) if (_liveFollows.Contains(userId)) return true;
        return _history.Find(new ViewerKey(TwitchChatConnection.PlatformName, userId))?.FollowedAt is not null;
    }

    bool SubAlreadyCounted(string userId, DateTimeOffset? lastLook)
    {
        lock (_gate) if (_liveSubs.Contains(userId)) return true;
        return lastLook is { } look && _history.Find(new ViewerKey(TwitchChatConnection.PlatformName, userId))?.LastSubAt is { } at && at >= look;
    }

    void Report(int follows, int subs, List<string> leftOut, int limit, bool more)
    {
        if (follows + subs == 0 && leftOut.Count == 0)
        {
            _activity.Info("twitch", "Catch-up: no follows or subs were missed while Cuetra was closed.");
            return;
        }
        var parts = new List<string>();
        if (follows > 0) parts.Add(Plural(follows, "follow"));
        if (subs > 0) parts.Add(Plural(subs, "sub"));
        if (parts.Count > 0)
            _activity.Info("twitch", $"Caught up on {string.Join(" and ", parts)} from while Cuetra was closed. They ran your recipes like live ones, with caughtUp set to true.");
        if (subs > 0)
            _activity.Info("twitch", "Twitch does not keep resub messages, sub months or gift bomb details, so caught-up subs have no months and no message.");
        if (leftOut.Count > 0)
        {
            var names = string.Join(", ", leftOut.Take(NamesShown)) + (leftOut.Count > NamesShown ? $" and {leftOut.Count - NamesShown} more" : "");
            _activity.Warn("twitch", $"{Plural(leftOut.Count, "missed follow or sub", "missed follows and subs")} left out because of the catch-up limit of {limit} (Connections > Twitch): {names}. Thank them by hand if you like.");
        }
        if (more)
            _activity.Warn("twitch", $"More than {MaxFollowPages * 100} follows came in while Cuetra was closed. Only the newest {MaxFollowPages * 100} were looked at.");
    }

    static string Plural(int n, string one, string? many = null) => n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";

    static ShowEvent FollowEvent(TwitchFollower f, TwitchAccount me) => new()
    {
        Id = $"catchup:follow:{f.UserId}:{f.FollowedAt.ToUnixTimeSeconds()}",
        Source = TwitchChatConnection.PlatformName,
        Type = "channel.follow",
        Actor = new Actor(TwitchChatConnection.PlatformName, f.UserId, f.Login.Length > 0 ? f.Login : f.Name.ToLowerInvariant(), f.Name.Length > 0 ? f.Name : f.Login, Array.Empty<string>()),
        Channel = me.Login,
        Data = new Dictionary<string, object?>(Broadcaster(me), StringComparer.OrdinalIgnoreCase)
        {
            ["followedAt"] = f.FollowedAt.ToString("o", CultureInfo.InvariantCulture),
            ["caughtUp"] = true,
        },
    };

    static ShowEvent SubEvent(TwitchSubscriber s, TwitchAccount me, DateTimeOffset at)
    {
        var data = new Dictionary<string, object?>(Broadcaster(me), StringComparer.OrdinalIgnoreCase)
        {
            ["tier"] = s.Tier switch { "1000" => "1", "2000" => "2", "3000" => "3", var t => t },
            ["caughtUp"] = true,
        };
        var id = $"catchup:sub:{s.UserId}:{at.ToUnixTimeSeconds()}";
        var user = new Actor(TwitchChatConnection.PlatformName, s.UserId, s.Login, s.Name.Length > 0 ? s.Name : s.Login, Array.Empty<string>());
        if (!s.IsGift)
            return new ShowEvent { Id = id, Source = TwitchChatConnection.PlatformName, Type = EventTypes.Subscription, Actor = user, Channel = me.Login, Data = data };
        data["recipient"] = user.DisplayName;
        data["recipientUserName"] = user.Login;
        data["recipientId"] = user.UserId;
        var gifter = s.GifterId.Length > 0 ? new Actor(TwitchChatConnection.PlatformName, s.GifterId, s.GifterLogin, s.GifterName.Length > 0 ? s.GifterName : s.GifterLogin, Array.Empty<string>()) : null;
        return new ShowEvent { Id = id, Source = TwitchChatConnection.PlatformName, Type = EventTypes.GiftSubscription, Actor = gifter, Channel = me.Login, Data = data };
    }

    static IEnumerable<KeyValuePair<string, object?>> Broadcaster(TwitchAccount me) => new KeyValuePair<string, object?>[]
    {
        new("broadcastUser", me.ShownName), new("broadcastUserName", me.Login), new("broadcastUserId", me.UserId),
    };

    TwitchCatchUpState? Load()
    {
        if (_state is not null) return _state;
        try { return _state = AtomicFile.ReadJson<TwitchCatchUpState>(_path); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            _activity.Error("twitch", $"Connections/{FileName} could not be read ({ex.Message}). Catch-up starts over: this start only saves where things stand.");
            return null;
        }
    }

    void Save(TwitchCatchUpState state)
    {
        _state = state;
        try { AtomicFile.WriteJson(_path, state); }
        catch (IOException ex) { _activity.Error("twitch", $"Connections/{FileName} could not be saved ({ex.Message}). Next start may catch up follows again that viewer history has not recorded."); }
    }
}
