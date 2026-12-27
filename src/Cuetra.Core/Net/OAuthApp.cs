namespace Cuetra.Core.Net;

/// <summary>
/// The app a platform sign-in goes through: the one built into Cuetra (streamers just press Sign in),
/// or a streamer's own app from a page's Advanced section.
/// </summary>
public sealed record OAuthApp(string ClientId, string ClientSecret, bool BuiltIn)
{
    /// <summary>The built-in app, or null when this build of Cuetra has none for that platform yet.</summary>
    public static OAuthApp? Ship(string clientId, string clientSecret) =>
        string.IsNullOrWhiteSpace(clientId) ? null : new OAuthApp(clientId.Trim(), clientSecret.Trim(), true);
}
