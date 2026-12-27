using Cuetra.Core.Net;

namespace Cuetra.Kick;

/// <summary>
/// The Kick app Cuetra signs in through, so streamers just press Sign in, like Twitch.
///
/// It is the "Cuetra" app in the owner's Kick developer settings (steps in docs/platform-apps.md),
/// with the redirect URL http://localhost:53140/callback. Kick has no sign-in without a client
/// secret, so the secret ships in the app too: anyone could read it out of Cuetra and pretend to be
/// Cuetra's app, but nobody gets into a streamer's account without that streamer signing in. If the
/// secret is ever misused, make a new one in Kick and ship it in an update. Leave both empty until
/// the app exists: the Kick page then says sign-in is not set up in this build and points to
/// Advanced, where a streamer can still use their own Kick app.
/// </summary>
public static class KickApp
{
    public const string ClientId = "";
    public const string ClientSecret = "";

    public static OAuthApp? BuiltIn => OAuthApp.Ship(ClientId, ClientSecret);
}
