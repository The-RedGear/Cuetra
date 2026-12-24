namespace Cuetra.Twitch;

/// <summary>
/// The Twitch application Cuetra signs in through. A Client ID is public (it is not a secret), so
/// it ships inside the app and streamers never have to make their own Twitch app.
///
/// To set it: create an app at https://dev.twitch.tv/console/apps/create with Client Type
/// "Public", then paste its Client ID below. Until then, sign-in uses the Client ID entered under
/// Connections > Twitch > Advanced, and says so clearly when there is none.
/// </summary>
public static class TwitchApp
{
    public const string ClientId = "";
}
