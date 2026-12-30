using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Triggers that watch the show over time instead of reacting to one event: chat went quiet, chat is busy,
/// viewer count reached or dropped below a number, and a scene on for a while. Each one fires once when it
/// is met, then waits for things to go back before it can fire again, so a busy chat is one event, not one
/// a second. Each event names the rule it met, so only triggers with those exact settings run.
/// </summary>
public sealed class ShowWatch : IDisposable
{
    public const string Source = "cuetra";
    public const string ChatQuietType = "chat.quiet";
    public const string ChatBusyType = "chat.busy";
    public const string ViewersReachedType = "viewers.reached";
    public const string ViewersBelowType = "viewers.below";
    public const string SceneOnForType = "scene.on-for";
    public const string RuleKey = "watchRule";
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);
    /// <summary>Chat is busy counts the messages in the last minute.</summary>
    public static readonly TimeSpan BusyWindow = TimeSpan.FromMinutes(1);

    public static readonly string[] Types = [ChatQuietType, ChatBusyType, ViewersReachedType, ViewersBelowType, SceneOnForType];
    public static bool IsType(string? type) => type is not null && Types.Contains(type, StringComparer.OrdinalIgnoreCase);
    /// <summary>Types that need a length of time (in the trigger's At).</summary>
    public static bool NeedsTime(string? type) => type is not null && (type.Equals(ChatQuietType, StringComparison.OrdinalIgnoreCase) || type.Equals(SceneOnForType, StringComparison.OrdinalIgnoreCase));
    /// <summary>Types that need a number (in the trigger's Level).</summary>
    public static bool NeedsCount(string? type) => type is not null && (type.Equals(ChatBusyType, StringComparison.OrdinalIgnoreCase) || type.Equals(ViewersReachedType, StringComparison.OrdinalIgnoreCase) || type.Equals(ViewersBelowType, StringComparison.OrdinalIgnoreCase));

    /// <summary>One trigger's settings. Seconds for the time ones, Count for the number ones, Scene for Scene on for a while (empty is any).</summary>
    public sealed record Rule(string Type, long Seconds, double Count, string Scene)
    {
        public string Key => string.Join('|', Type.ToLowerInvariant(), Seconds.ToString(CultureInfo.InvariantCulture), Count.ToString(CultureInfo.InvariantCulture), Scene.Length == 0 ? "*" : Scene.ToLowerInvariant());
    }

    /// <summary>The rule a trigger sets, or null when it is not one of these or its settings are missing.</summary>
    public static Rule? RuleOf(Trigger t)
    {
        if (t.Kind != TriggerKind.Event || !IsType(t.Type)) return null;
        var type = t.Type!.ToLowerInvariant();
        long seconds = 0;
        if (NeedsTime(type))
        {
            if (Timers.TimerSnapshot.ParseDuration(t.At ?? "") is not { } s || s <= 0) return null;
            seconds = s;
        }
        if (NeedsCount(type) && t.Level is not > 0) return null;
        var scene = type == SceneOnForType && t.EventName?.Trim() is { Length: > 0 } n && n != "*" ? n : "";
        return new Rule(type, seconds, NeedsCount(type) ? t.Level!.Value : 0, scene);
    }

    readonly RecipeRuntime _runtime;
    readonly EventBus _bus;
    readonly TimeProvider _time;
    /// <summary>True while you are live. Chat went quiet only counts then.</summary>
    public Func<bool> IsLive { get; set; }
    readonly object _gate = new();
    readonly CancellationTokenSource _stop = new();
    readonly IDisposable _subscription;
    readonly Task _loop;
    IReadOnlyList<Rule> _rules = [];
    readonly HashSet<string> _fired = new(StringComparer.Ordinal);
    readonly Queue<DateTimeOffset> _messages = new();
    DateTimeOffset _lastMessage;
    bool _wasLive;
    readonly Dictionary<string, int> _viewers = new(StringComparer.OrdinalIgnoreCase);
    bool _viewersSeen;
    readonly Dictionary<string, (string Scene, DateTimeOffset Since)> _scenes = new(StringComparer.OrdinalIgnoreCase);

    public ShowWatch(RecipeRuntime runtime, EventBus bus, Func<bool> isLive, TimeProvider? time = null, bool runLoop = true)
    {
        _runtime = runtime;
        _bus = bus;
        IsLive = isLive;
        _time = time ?? TimeProvider.System;
        _lastMessage = _time.GetUtcNow();
        runtime.RecipesLoaded += Reload;
        Reload();
        _subscription = bus.Subscribe("show watch", OnEvent);
        _loop = runLoop ? Task.Run(RunAsync) : Task.CompletedTask;
    }

    void Reload()
    {
        var rules = _runtime.Recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers.Where(t => t.Enabled)).Select(RuleOf).OfType<Rule>().DistinctBy(r => r.Key).ToList();
        lock (_gate)
        {
            _rules = rules;
            _fired.RemoveWhere(k => !rules.Any(r => k == r.Key || k.StartsWith(r.Key + "#", StringComparison.Ordinal)));
        }
    }

    Task OnEvent(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Type == EventTypes.ChatMessage)
        {
            var now = _time.GetUtcNow();
            lock (_gate)
            {
                _lastMessage = now;
                _messages.Enqueue(now);
                foreach (var r in _rules.Where(r => r.Type == ChatQuietType)) _fired.Remove(r.Key);   // chat is back: ready again
            }
            Check();
        }
        else if (ev.Type == "channel.viewer-count-update" && ev.Data.GetValueOrDefault("viewerCount") is { } count
                 && int.TryParse(Convert.ToString(count, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
        {
            SetViewers(ev.Source, n);
        }
        return Task.CompletedTask;
    }

    /// <summary>Viewers watching on one platform now. The rules use the total across platforms.</summary>
    public void SetViewers(string platform, int count)
    {
        lock (_gate)
        {
            _viewers[platform] = Math.Max(0, count);
            _viewersSeen = true;
        }
        Check();
    }

    public int Viewers { get { lock (_gate) return _viewers.Values.Sum(); } }

    /// <summary>The scene an app (obs, meld, slobs) is showing now; empty when it is not connected.</summary>
    public void SetScene(string app, string scene)
    {
        lock (_gate)
        {
            if (scene.Length == 0) _scenes.Remove(app);
            else if (!_scenes.TryGetValue(app, out var was) || !was.Scene.Equals(scene, StringComparison.OrdinalIgnoreCase))
            {
                _scenes[app] = (scene, _time.GetUtcNow());
                _fired.RemoveWhere(k => k.StartsWith(SceneOnForType + "|", StringComparison.Ordinal) && k.EndsWith("#" + app, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TickEvery, _time);
        try { while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false)) Check(); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Looks at every rule now. Runs every second; tests call it.</summary>
    public void Check()
    {
        var now = _time.GetUtcNow();
        var fire = new List<(Rule Rule, Dictionary<string, object?> Data)>();
        var live = IsLive();
        lock (_gate)
        {
            while (_messages.Count > 0 && now - _messages.Peek() > BusyWindow) _messages.Dequeue();
            if (live && !_wasLive) _lastMessage = now;   // the quiet clock starts when you go live
            _wasLive = live;
            var total = _viewers.Values.Sum();
            foreach (var rule in _rules)
            {
                switch (rule.Type)
                {
                    case ChatQuietType:
                    {
                        var quiet = now - _lastMessage;
                        if (live && quiet.TotalSeconds >= rule.Seconds && _fired.Add(rule.Key))
                            fire.Add((rule, new() { ["quietFor"] = Timers.TimerSnapshot.Format(quiet), ["quietSeconds"] = (long)quiet.TotalSeconds }));
                        break;
                    }
                    case ChatBusyType:
                        if (_messages.Count >= rule.Count) { if (_fired.Add(rule.Key)) fire.Add((rule, new() { ["chatPerMinute"] = _messages.Count, ["chatBusyAt"] = rule.Count })); }
                        else _fired.Remove(rule.Key);   // calmed down: ready again
                        break;
                    case ViewersReachedType:
                        if (!_viewersSeen) break;
                        if (total >= rule.Count) { if (_fired.Add(rule.Key)) fire.Add((rule, ViewerData(total, rule))); }
                        else _fired.Remove(rule.Key);
                        break;
                    case ViewersBelowType:
                        // Fires only after the count was at or above the number, so a stream starting at 0 is not a drop.
                        if (!_viewersSeen) break;
                        var armed = rule.Key + "#armed";
                        if (total >= rule.Count) { _fired.Remove(rule.Key); _fired.Add(armed); }
                        else if (_fired.Contains(armed) && _fired.Add(rule.Key)) fire.Add((rule, ViewerData(total, rule)));
                        break;
                    case SceneOnForType:
                        foreach (var (app, (scene, since)) in _scenes)
                        {
                            if (rule.Scene.Length > 0 && !rule.Scene.Equals(scene, StringComparison.OrdinalIgnoreCase)) continue;
                            var on = now - since;
                            if (on.TotalSeconds >= rule.Seconds && _fired.Add(rule.Key + "#" + app))
                                fire.Add((rule, new() { ["sceneName"] = scene, ["sceneApp"] = app, ["sceneOnFor"] = Timers.TimerSnapshot.Format(on), ["sceneOnSeconds"] = (long)on.TotalSeconds }));
                        }
                        break;
                }
            }
        }
        foreach (var (rule, data) in fire)
        {
            data[RuleKey] = rule.Key;
            _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = rule.Type, Data = data });
        }
    }

    static Dictionary<string, object?> ViewerData(int total, Rule rule) => new() { ["viewerCount"] = total, ["viewerMark"] = rule.Count };

    /// <summary>Sample data for a simulated run of a trigger, so it matches only that trigger.</summary>
    public static Dictionary<string, object?> Sample(Rule rule)
    {
        var data = rule.Type switch
        {
            ChatQuietType => new Dictionary<string, object?> { ["quietFor"] = Timers.TimerSnapshot.Format(TimeSpan.FromSeconds(rule.Seconds)), ["quietSeconds"] = rule.Seconds },
            ChatBusyType => new() { ["chatPerMinute"] = (int)rule.Count, ["chatBusyAt"] = rule.Count },
            ViewersReachedType => new() { ["viewerCount"] = (int)rule.Count, ["viewerMark"] = rule.Count },
            ViewersBelowType => new() { ["viewerCount"] = Math.Max(0, (int)rule.Count - 1), ["viewerMark"] = rule.Count },
            _ => new() { ["sceneName"] = rule.Scene.Length > 0 ? rule.Scene : "Just Chatting", ["sceneApp"] = "obs", ["sceneOnFor"] = Timers.TimerSnapshot.Format(TimeSpan.FromSeconds(rule.Seconds)), ["sceneOnSeconds"] = rule.Seconds },
        };
        data[RuleKey] = rule.Key;
        return data;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _subscription.Dispose();
        _runtime.RecipesLoaded -= Reload;
    }
}
