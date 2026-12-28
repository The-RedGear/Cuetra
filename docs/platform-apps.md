# Cuetra's own platform apps (for the owner)

Streamers should only ever press Sign in. That works because Cuetra ships its own registered app for each platform, the way Streamer.bot does: its docs say to press "Sign in with Google" for YouTube and "Login" for Kick, and its settings hold no Client ID at all. Each app's ID lives in one file:

| Platform | File | Status |
|---|---|---|
| Twitch | `src/Cuetra.Twitch/TwitchApp.cs` | Done (registered 24 December 2026) |
| YouTube | `src/Cuetra.YouTube/YouTubeApp.cs` | Waiting for the owner: steps below |
| Kick | `src/Cuetra.Kick/KickApp.cs` | Waiting for the owner: steps below |

Until a file has an ID, that platform's page says sign-in is not set up in this build and opens Advanced, where a streamer can still use an app of their own. Nothing pretends to work.

## YouTube: a Google Cloud app

Google has no sign-in without a client secret for desktop apps, but for a "Desktop app" client it says the secret cannot be kept secret and is not treated as one, so both values ship in Cuetra.

1. Open https://console.cloud.google.com and sign in with the Google account that should own Cuetra's app.
2. Make a new project called Cuetra.
3. APIs and services > Library: find YouTube Data API v3 and press Enable.
4. Google Auth Platform (the OAuth consent screen):
   - Branding: app name Cuetra, your support email, a logo if you like. Add the home page and privacy policy addresses; verification (step 7) needs both, on a domain you own.
   - Audience: External.
   - Data access: add the scope `https://www.googleapis.com/auth/youtube.force-ssl`. That is the only one Cuetra asks for.
5. Clients > Create client. Application type: Desktop app. Name: Cuetra desktop. Copy the Client ID (it ends in `.apps.googleusercontent.com`) and the client secret into `YouTubeApp.cs`.
6. Audience > Publish app, so it is In production. While it stays in Testing, only the test users you list can sign in and every sign-in ends after 7 days.
7. Ask Google to verify the app (youtube.force-ssl is a sensitive scope). Until it is verified, streamers see "Google hasn't verified this app" and have to press Advanced, then Go to Cuetra, and the app takes 100 streamers at most. Verification asks for the home page and privacy policy, a short video of the sign-in and of what Cuetra does with the access, and why it needs it. It takes days to weeks.
8. Ask for more daily quota. Every streamer on the built-in app shares one daily limit: 10,000 units by default, and one chat read costs about 5, so a few streamers would use it up. Fill in the YouTube API Services audit and quota extension form (APIs and services > YouTube Data API v3 > Quotas links to it). Until it is raised, heavy streamers can move to their own Google app under Advanced on Connections > YouTube; docs/youtube-setup.md has the steps for them.

## Kick: a Kick developer app

Kick always wants the client secret when signing in (its docs list it as required, with PKCE on top), so it ships in Cuetra too. Anyone could read it out of the app and pretend to be Cuetra's app, but nobody gets into a streamer's account without that streamer signing in. If the secret is ever misused, make a new one in Kick and ship it in an update; streamers then sign in again.

1. Sign in on https://kick.com with the account that should own Cuetra's app.
2. Settings > Developer > Create app. Name: Cuetra.
3. Redirect URL: `http://localhost:53140/callback`, exactly. Cuetra always listens there while a streamer signs in.
4. Tick these permissions: read user information, read channel information, update channel information, write to chat, ban viewers, manage chat messages. Cuetra asks for exactly `user:read channel:read channel:write chat:write moderation:ban moderation:chat_message:manage`. Adding a permission later means every streamer signs in again.
5. Copy the Client ID and client secret into `KickApp.cs`.

## After filling in a file

1. Run `tools\build.ps1`. A test checks each app file is complete (a Google ID ends in `.apps.googleusercontent.com`, and both apps have a secret).
2. Open a Debug build with a scratch UserData, go to Connections > YouTube or Kick, and press Sign in. It should open the browser, come back by itself, and show your channel.
3. Update docs/STATUS.md: move the line out of "Not built yet".
