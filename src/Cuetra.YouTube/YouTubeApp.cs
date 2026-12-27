using Cuetra.Core.Net;

namespace Cuetra.YouTube;

/// <summary>
/// The Google app Cuetra signs in to YouTube through, so streamers just press Sign in, like Twitch.
///
/// It is a "Desktop app" OAuth client in the owner's Google Cloud project (steps in
/// docs/platform-apps.md). Google says a desktop client's secret cannot be kept secret and is not
/// treated as one, so both values ship in the app. Leave both empty until the client exists: the
/// YouTube page then says sign-in is not set up in this build and points to Advanced, where a
/// streamer can still use their own Google app.
/// </summary>
public static class YouTubeApp
{
    public const string ClientId = "";
    public const string ClientSecret = "";

    public static OAuthApp? BuiltIn => OAuthApp.Ship(ClientId, ClientSecret);
}
