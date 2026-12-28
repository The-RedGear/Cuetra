using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Viewers;

/// <summary>The last person who subscribed. Tier is Tier1, Tier2, Tier3 or Prime.</summary>
public sealed record LatestSubscriber(string User, string UserName, string UserId, string Tier, string PlanName, bool IsGift, DateTimeOffset At);

/// <summary>What Services/sub-counter.json holds.</summary>
public sealed record SubCounterState
{
    public int Count { get; init; }
    /// <summary>The count starts over when it reaches this. 0: it never does.</summary>
    public int Rollover { get; init; }
    /// <summary>How many times it has started over.</summary>
    public int RolloverCount { get; init; }
    public LatestSubscriber? Latest { get; init; }
}

/// <summary>
/// Counts Twitch subs, resubs and gift subs as they come in, and remembers who subscribed last.
/// Kept in Services/sub-counter.json. With a rollover number, reaching it starts the count over and
/// fires the Sub Counter Rollover trigger. Twitch's own subscriber list has no order or dates, so
/// the latest subscriber can only be someone Cuetra saw subscribe.
/// </summary>
public sealed class TwitchSubCounter : IDisposable
{
    public const string RolloverType = "subscriptions.sub-counter-rollover";
    const string FileName = "sub-counter.json";

    readonly string _path;
    readonly EventBus _bus;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    readonly string? _broken;
    SubCounterState _state = new();

    public TwitchSubCounter(string servicesDirectory, EventBus bus, ActivityLog activity)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _bus = bus;
        try { _state = AtomicFile.ReadJson<SubCounterState>(_path) ?? new(); }
        catch (JsonException ex)
        {
            _broken = $"Services/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then subs are counted but not saved.";
            activity.Error("sub-counter", _broken);
        }
        _subscription = bus.Subscribe("sub-counter", OnEventAsync);
    }

    /// <summary>The count was set by a step, or started over at the rollover number on the event with this id. Not raised for a sub that adds one.</summary>
    public event Action<int, string?>? CountSet;

    public SubCounterState State { get { lock (_gate) return _state; } }

    /// <summary>
    /// Sets the count, and the rollover number when given. Returns the new state. Simulated: checks
    /// the numbers and returns what it would be, nothing changed.
    /// </summary>
    public SubCounterState Set(int count, int? rollover, bool simulated)
    {
        SubCounterState set;
        lock (_gate)
        {
            var next = _state with { Count = count, Rollover = rollover ?? _state.Rollover };
            if (count < 0) throw new StepException("Set sub counter: Count must be 0 or more.");
            if (next.Rollover < 0) throw new StepException("Set sub counter: Start over at must be 0 or more. 0 means it never starts over.");
            if (next.Rollover > 0 && count >= next.Rollover)
                throw new StepException($"Set sub counter: Count is {count}, but the counter starts over at {next.Rollover}. Use a lower count, or change Start over at.");
            if (simulated) return next;
            if (_broken is not null) throw new StepException($"Set sub counter: {_broken}");
            AtomicFile.WriteJson(_path, next);
            set = _state = next;
        }
        CountSet?.Invoke(set.Count, null);
        return set;
    }

    async Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        // Subs in another channel of a shared chat have their own event types, so they never count here.
        if (ev.Simulated || ev.Source != "twitch" || ev.Type is not (EventTypes.Subscription or EventTypes.Resubscription or EventTypes.GiftSubscription)) return;
        string Data(string key) => ev.Data.GetValueOrDefault(key)?.ToString() ?? "";
        var gift = ev.Type == EventTypes.GiftSubscription;
        var latest = new LatestSubscriber(
            gift ? Data("recipient") : ev.Actor?.DisplayName ?? "",
            gift ? Data("recipientUserName") : ev.Actor?.Login ?? "",
            gift ? Data("recipientId") : ev.Actor?.UserId ?? "",
            TierName(Data("tier")), Data("planName"), gift, ev.At);

        SubCounterState next;
        var rolled = false;
        lock (_gate)
        {
            next = _state with { Count = _state.Count + 1, Latest = latest };
            if (next.Rollover > 0 && next.Count >= next.Rollover)
            {
                next = next with { Count = 0, RolloverCount = next.RolloverCount + 1 };
                rolled = true;
            }
            _state = next;
            if (_broken is null) AtomicFile.WriteJson(_path, next);
        }
        if (rolled) CountSet?.Invoke(next.Count, ev.Id);
        if (rolled)
            await _bus.PublishAsync(new ShowEvent
            {
                Source = "twitch", Type = RolloverType, Channel = ev.Channel,
                Data = new Dictionary<string, object?> { ["subCounter"] = next.Count, ["rollover"] = next.Rollover, ["rolloverCount"] = next.RolloverCount },
            }, ct).ConfigureAwait(false);
    }

    static string TierName(string tier) => tier switch { "1" or "2" or "3" => "Tier" + tier, "prime" => "Prime", _ => tier };

    public void Dispose() => _subscription.Dispose();
}
