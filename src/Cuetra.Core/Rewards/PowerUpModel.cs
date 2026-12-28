namespace Cuetra.Core.Rewards;

/// <summary>A Twitch Custom Power-up, paid with Bits.</summary>
public sealed record TwitchPowerUpInfo(
    string Id, string Title, long Bits, string? Prompt, bool Enabled, bool Paused, bool AsksForText, string? Color, bool Manageable);

/// <summary>One Custom Power-up redemption Twitch sent.</summary>
public sealed class PowerUpRedemption
{
    public string Id { get; set; } = "";
    public string PowerUpId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    public string Login { get; set; } = "";
    public string? Input { get; set; }
    public long Bits { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset At { get; set; }

    public PowerUpRedemption Copy() => (PowerUpRedemption)MemberwiseClone();
}

/// <summary>What the Power Up Rewards page needs from Twitch.</summary>
public interface ITwitchPowerUps
{
    Task<IReadOnlyList<TwitchPowerUpInfo>> ListAsync(CancellationToken ct);
    Task<TwitchPowerUpInfo> CreateAsync(string title, long bits, string? prompt, bool enabled, bool asksForText, string? color, CancellationToken ct);
    Task UpdateAsync(string id, string title, long bits, string? prompt, bool asksForText, string? color, CancellationToken ct);
    Task SetEnabledAsync(string id, bool enabled, CancellationToken ct);
    Task SetPausedAsync(string id, bool paused, CancellationToken ct);
    Task DeleteAsync(string id, CancellationToken ct);
}

/// <summary>Set by Cuetra.Twitch while the streamer is signed in.</summary>
public sealed class TwitchPowerUpsControl
{
    public volatile ITwitchPowerUps? Api;
}
