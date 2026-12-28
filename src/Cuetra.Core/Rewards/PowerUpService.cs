using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Rewards;

/// <summary>
/// Custom Power-ups on the Rewards place: list them, change the ones Cuetra made, and keep the
/// latest redemptions. Twitch only lets an app change a power-up that app made.
/// </summary>
public sealed class PowerUpService : IDisposable
{
    const int Keep = 50;
    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    List<PowerUpRedemption> _recent;
    IReadOnlyList<TwitchPowerUpInfo> _listed = Array.Empty<TwitchPowerUpInfo>();
    readonly HashSet<string> _madeHere = new(StringComparer.Ordinal);

    public PowerUpService(string folder, EventBus bus, ActivityLog activity)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "power-ups.json");
        _bus = bus;
        _activity = activity;
        var file = Load();
        _recent = file.Recent;
        foreach (var id in file.MadeHere) _madeHere.Add(id);
        _subscription = bus.Subscribe("power-ups", OnEventAsync);
    }

    public TwitchPowerUpsControl Twitch { get; } = new();
    public event Action? Changed;

    public IReadOnlyList<TwitchPowerUpInfo> Listed { get { lock (_gate) return _listed; } }
    public IReadOnlyList<PowerUpRedemption> Recent { get { lock (_gate) return _recent.AsEnumerable().Reverse().Select(r => r.Copy()).ToList(); } }

    public async Task<string> RefreshAsync(CancellationToken ct = default)
    {
        if (Twitch.Api is not { } api) return "Twitch is not connected. Sign in as the streamer on Connections > Twitch, then refresh.";
        try
        {
            var listed = await api.ListAsync(ct).ConfigureAwait(false);
            lock (_gate)
            {
                _listed = listed.Select(p => p with { Manageable = p.Manageable || _madeHere.Contains(p.Id) }).ToList();
            }
            Raise();
            var line = listed.Count == 0 ? "This channel has no Custom Power-ups." : $"{listed.Count} Custom Power-up{(listed.Count == 1 ? "" : "s")} on Twitch.";
            _activity.Info("rewards", line);
            return line;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var problem = $"Could not read your Custom Power-ups: {ex.Message}";
            _activity.Error("rewards", problem);
            return problem;
        }
    }

    public async Task<TwitchPowerUpInfo> CreateAsync(string title, long bits, string? prompt, bool enabled, bool asksForText, string? color, CancellationToken ct = default)
    {
        var api = NeedApi("make a Custom Power-up");
        title = title.Trim();
        if (title.Length is < 1 or > 45) throw new RewardException("A Custom Power-up name is 1 to 45 characters.");
        if (bits is < 10 or > 10000) throw new RewardException("A Custom Power-up costs 10 to 10000 Bits.");
        if (asksForText && string.IsNullOrWhiteSpace(prompt)) throw new RewardException("Viewer types a message is on, so the description needs the words the viewer sees.");
        try
        {
            var made = await api.CreateAsync(title, bits, prompt, enabled, asksForText, color, ct).ConfigureAwait(false);
            lock (_gate) { _madeHere.Add(made.Id); Save(); }
            _activity.Info("rewards", $"Added the Custom Power-up {made.Title} for {made.Bits:N0} Bits.");
            await RefreshAsync(ct).ConfigureAwait(false);
            return made;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
        {
            throw Fail("make", title, ex);
        }
    }

    public async Task UpdateAsync(string id, string title, long bits, string? prompt, bool asksForText, string? color, CancellationToken ct = default)
    {
        var api = NeedApi("change a Custom Power-up");
        EnsureManageable(id);
        try
        {
            await api.UpdateAsync(id, title.Trim(), bits, prompt, asksForText, color, ct).ConfigureAwait(false);
            _activity.Info("rewards", $"Updated the Custom Power-up {title.Trim()}.");
            await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
        {
            throw Fail("change", title, ex);
        }
    }

    public async Task SetEnabledAsync(string id, bool enabled, CancellationToken ct = default)
    {
        var api = NeedApi(enabled ? "turn a Custom Power-up on" : "turn a Custom Power-up off");
        var title = EnsureManageable(id);
        try
        {
            await api.SetEnabledAsync(id, enabled, ct).ConfigureAwait(false);
            _activity.Info("rewards", $"{title} is {(enabled ? "on" : "off")}.");
            await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
        {
            throw Fail(enabled ? "turn on" : "turn off", title, ex);
        }
    }

    public async Task SetPausedAsync(string id, bool paused, CancellationToken ct = default)
    {
        var api = NeedApi(paused ? "pause a Custom Power-up" : "resume a Custom Power-up");
        var title = EnsureManageable(id);
        try
        {
            await api.SetPausedAsync(id, paused, ct).ConfigureAwait(false);
            _activity.Info("rewards", $"{title} is {(paused ? "paused" : "resumed")}.");
            await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
        {
            throw Fail(paused ? "pause" : "resume", title, ex);
        }
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var api = NeedApi("delete a Custom Power-up");
        var title = EnsureManageable(id);
        try
        {
            await api.DeleteAsync(id, ct).ConfigureAwait(false);
            lock (_gate) { _madeHere.Remove(id); Save(); }
            _activity.Info("rewards", $"Deleted the Custom Power-up {title}.");
            await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
        {
            throw Fail("delete", title, ex);
        }
    }

    async Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Source != "twitch" || ev.Type != "channel-power-ups.custom-power-up-redemption" || ev.Simulated) return;
        var row = new PowerUpRedemption
        {
            Id = ev.Data.GetValueOrDefault("redemptionId")?.ToString() ?? Guid.NewGuid().ToString("n")[..12],
            PowerUpId = ev.Data.GetValueOrDefault("powerUpId")?.ToString() ?? "",
            Title = ev.Data.GetValueOrDefault("powerUpTitle")?.ToString() ?? "",
            Name = ev.Actor?.DisplayName ?? ev.Actor?.Login ?? "",
            Login = ev.Actor?.Login ?? "",
            Input = ev.Data.GetValueOrDefault("rawInput")?.ToString(),
            Bits = long.TryParse(ev.Data.GetValueOrDefault("bits")?.ToString(), out var bits) ? bits : 0,
            Status = ev.Data.GetValueOrDefault("status")?.ToString() ?? "",
            At = ev.At,
        };
        lock (_gate)
        {
            _recent.Add(row);
            if (_recent.Count > Keep) _recent.RemoveRange(0, _recent.Count - Keep);
            Save();
        }
        _activity.Info("rewards", $"{row.Name} redeemed the Custom Power-up {row.Title} for {row.Bits:N0} Bits.");
        Raise();
        await Task.CompletedTask;
    }

    ITwitchPowerUps NeedApi(string action)
    {
        if (Twitch.Api is { } api) return api;
        throw new RewardException($"Twitch is not connected, so Cuetra can't {action}. Sign in on Connections > Twitch.");
    }

    string EnsureManageable(string id)
    {
        TwitchPowerUpInfo? found;
        lock (_gate) found = _listed.FirstOrDefault(p => p.Id == id);
        if (found is null) throw new RewardException("That Custom Power-up is not in the list. Press Refresh and try again.");
        return found.Title;
    }

    static RewardException Fail(string action, string title, Exception ex)
    {
        if (ex.Message.Contains("may not", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("only the creating", StringComparison.OrdinalIgnoreCase))
            return new RewardException($"Twitch only lets an app change a Custom Power-up that app made. Change {title} on Twitch's own page, or make a new one here.");
        return new($"Twitch did not {action} {title}: {ex.Message}");
    }

    sealed class FileShape
    {
        public List<PowerUpRedemption> Recent { get; set; } = new();
        public List<string> MadeHere { get; set; } = new();
    }

    FileShape Load()
    {
        try { return AtomicFile.ReadJson<FileShape>(_path) ?? new FileShape(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not read Custom Power-ups (Rewards/power-ups.json): {ex.Message}. The list starts empty.");
            return new FileShape();
        }
    }

    void Save()
    {
        try { AtomicFile.WriteJson(_path, new FileShape { Recent = _recent, MadeHere = _madeHere.ToList() }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not save Custom Power-ups (Rewards/power-ups.json): {ex.Message}");
        }
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public void Dispose() => _subscription.Dispose();
}
