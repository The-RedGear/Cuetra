namespace Cuetra.Twitch;

/// <summary>
/// The Twitch application Cuetra signs in through. A Client ID is public (it is not a secret), so
/// it ships inside the app and streamers never have to make their own Twitch app.
///
/// This is the "Cuetra" app on the owner's Twitch developer console (dev.twitch.tv/console/apps),
/// registered 24 December 2026 as a Public client, which is what the device code sign-in needs. It
/// has no client secret in Cuetra and must never get one. A Client ID entered under
/// Connections > Twitch > Advanced still overrides this one.
/// </summary>
public static class TwitchApp
{
    public const string ClientId = "a9rvydta22shp6t81ufrwsga2fpgsq";
}
