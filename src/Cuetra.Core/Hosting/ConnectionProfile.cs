namespace Cuetra.Core.Hosting;

/// <summary>
/// One saved connection to OBS, Streamlabs Desktop or Meld Studio, like "Stream PC OBS" at 192.168.1.20.
/// Passwords and tokens are not in here: they live in SecretStore under SecretName.
/// </summary>
public sealed record ConnectionProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; init; } = "";
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; }
    /// <summary>Connect when Cuetra starts.</summary>
    public bool AutoConnect { get; init; } = true;
    /// <summary>Keep trying after the connection drops or fails.</summary>
    public bool Reconnect { get; init; } = true;
    public int RetrySeconds { get; init; } = 5;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsThisPc => Host is "127.0.0.1" or "localhost" or "::1";
}
