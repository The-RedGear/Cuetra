# Spotify

The Spotify mod shows what is playing on your Spotify and controls it from recipes. It is a mod, not built into Cuetra, so only streamers who use Spotify add it. The mod is in the `mods/spotify` folder of this repository.

## Add it

1. Copy the `mods/spotify` folder into `UserData/Mods`, so you have `UserData/Mods/spotify/mod.json`.
2. In Cuetra, open **Modded > Mods**, press **Read mods again**, and turn **Spotify** on. It asks to read and change your variables, so that `%spotifyTrack%` works in any recipe.
3. **Spotify** shows under **Modded** in the left bar, with the Spotify logo. To put it somewhere else, open it, press the page's menu and pick **Show in**.

## Connect your Spotify (once, about two minutes)

Spotify only lets each person's own app connect to their account, so you make a small Spotify app of your own. The Spotify page walks you through it:

1. Press **Open Spotify dashboard**, sign in, and press **Create app**.
2. Give it any name and description. Under **Redirect URIs**, paste the address the Spotify page shows (`http://127.0.0.1:47812/callback`) and press **Add**. Tick **Web API**, agree, and press **Save**.
3. Copy the **Client ID** from your new app into the box on the Spotify page and press **Save**.
4. Press **Sign in with Spotify**, then press **Agree** in your browser. The tab says when it worked, and the Spotify page shows your account.

Cuetra stays signed in after that. The sign-in is kept encrypted for your Windows account in `UserData/Secrets`, never in the mod's own files. **Sign out** on the Spotify page forgets it.

Spotify's own rules: your Spotify account needs **Premium** to own the app and to play, pause or skip. Reading what is playing works the same either way.

## In recipes

Steps, under **Add > Modded > Spotify**:

| Step | What it does |
|---|---|
| Get now playing | Sets the variables below for the next steps |
| Play | Carries on playing where Spotify left off |
| Pause | Pauses Spotify |
| Play or pause | Pauses when playing, plays when paused. Sets `%spotifyPlaying%` |
| Next song | Skips to the next song |
| Previous song | Goes back to the previous song |

Triggers, under **Add trigger > Modded > Spotify**. Cuetra checks Spotify every 3 seconds. On Cuetra 0.1.0-alpha.39 and older it checks only when a Spotify step runs or the Spotify page is open, so triggers fire late or not at all there: update Cuetra for live song triggers.

| Trigger | When |
|---|---|
| Song changed | A new song starts |
| Playback started | Spotify plays after a pause |
| Playback paused | Spotify is paused, or closed |

Turning Cuetra on never fires Song changed for a song that was already playing.

Variables, from Get now playing and from every Spotify trigger:

| Variable | Example |
|---|---|
| `%spotifyHasSong%` | `true`, or `false` when nothing is playing |
| `%spotifyTrack%` | Feel It |
| `%spotifyArtist%` | Ada, Bo (every artist, or the podcast's name) |
| `%spotifyAlbum%` | Moods |
| `%spotifyUrl%` | The song's link on open.spotify.com |
| `%spotifyCover%` | A link to the album cover |
| `%spotifyPlaying%` | `true` or `false` |
| `%spotifyProgress%`, `%spotifyProgressMs%` | 1:05, 65000 |
| `%spotifyLength%`, `%spotifyLengthMs%` | 3:20, 200000 |
| `%spotifyDevice%` | The device Spotify plays on |
| `%spotifyVolume%` | 40 |

`%spotifyHasSong%`, `%spotifyTrack%`, `%spotifyArtist%`, `%spotifyAlbum%`, `%spotifyUrl%`, `%spotifyCover%`, `%spotifyPlaying%` and `%spotifyDevice%` are also global variables that follow Spotify by themselves, so a `!song` command can just say `Now playing: %spotifyTrack% by %spotifyArtist%`. They are kept until Cuetra closes.

A recipe being simulated reads Spotify but never plays, pauses or skips: Activity says what would have happened.

## When something goes wrong

Every problem is a line in Activity under **mods**, saying what to do:

- "Spotify is not signed in": open **Modded > Spotify** and sign in.
- "Spotify is not playing on any device": open Spotify and play a song once. Spotify only takes commands for a device that played recently.
- "Spotify only lets Premium accounts control playback": Spotify's rule for play, pause and skip.
- "Spotify signed Cuetra out": the sign-in ran out or was taken back on Spotify. Sign in again.
- "Another program is using port 47812": something else on your PC uses the sign-in port. Close it, or restart your PC, then sign in again.
- When the regular check fails (no internet, say), Activity says so once, and again when it works.

## Not built yet

- Volume, seek, shuffle, repeat, liking songs, playing a song, album or playlist, picking a device.
- Song requests from chat (`!sr`).
- Text files for OBS and a now-playing widget for the browser source.
- A Spotify mini player in its own popout window (cover, song, progress, play controls). Needs popout windows to take mod pages first.
