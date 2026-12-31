# Spotify

The Spotify mod gives your recipes full control of Spotify: play any playlist, album, artist, song or your Liked Songs, the queue, volume, shuffle, repeat, devices, likes and playlists, with triggers when anything changes. It is a mod, not built into Cuetra, so only streamers who use Spotify add it. The mod is in the `mods/spotify` folder of this repository.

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

Spotify's own rules: your Spotify account needs **Premium** to own the app and to control playback. Reading what is playing works the same either way.

Signed in before version 1.1.0 of the mod? The new steps need more of Spotify's permissions, so the Spotify page asks you to press **Sign in with Spotify** once more. Until then those steps say so, and the old ones keep working.

## The Spotify page

Open **Modded > Spotify**:

- **Now playing**: the cover, song, artist, album and the playlist it plays from. Click the cover to open the song in your browser. Drag the progress bar to jump, and use shuffle, previous, play or pause, next, repeat and the heart to like the song. Volume is the slider, and the drop-down moves playback to another device.
- **Up next**: what plays after this song.
- **Playlists**: your Liked Songs and playlists, each with play and shuffle play. The one playing is marked.
- **Search**: songs, albums, artists, playlists or podcast episodes. Play a result, or add a song to the queue.
- **Recently played** and **Account** (sign out, change Spotify app).

The page follows Spotify by itself while it is open, so changes made on your phone show here too.

## On stream

Put what is playing on a canvas (**Overlays > Canvas**):

1. **Add > Picture link** and type `%spotifyCover%`: the album cover, changing with every song.
2. **Add > Text** with `%spotifyTrack%`, and another with `%spotifyArtist%` (or `%spotifyTrack% by %spotifyArtist%`).
3. Use moves and the Show or hide canvas layer step to slide it in on Song changed, if you like.

Covers and text change on stream the moment the song does. `%spotifyAlbum%`, `%spotifyPlaylist%`, `%spotifyDevice%` and `%spotifyVolume%` work the same way.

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
| Play playlist, album or song | Plays a playlist, album, artist, song, podcast episode or your Liked Songs, from a Spotify link or by name. Playlists look in yours first, and part of the name is enough. Can turn shuffle on or off and start at a song number. If Spotify is open but idle, it plays on this PC |
| Jump to time | Jumps to a time, like `1:30` |
| Skip seconds | Skips ahead, or back with a minus number |
| Restart song | Starts the song again |
| Set volume | 0 to 100 |
| Volume up or down | By a number, minus to turn it down |
| Mute or unmute | Unmute goes back to the volume it had |
| Shuffle | On, off or switch |
| Repeat | Off, all, song, or the next mode like Spotify's button |
| Play on device | Moves playback to your phone, a speaker or another PC, by name |
| Get devices | Lists the devices Spotify can play on |
| Add to queue | A song or podcast episode, by link or name, like `%rawInput%` from a chat command |
| Get queue | What plays next |
| Like song | Like, unlike or switch a song, the one playing if none is named |
| Is song liked | Sets `%spotifyLiked%` |
| Add song to playlist, Remove song from playlist | One of your playlists, by name or link |
| Create playlist | Makes a new playlist, private unless you switch Public on |
| Save album | Saves or removes an album, the one playing if none is named |
| Follow artist | Follows or unfollows an artist, the one playing if none is named |
| Search Spotify | Songs, albums, artists, playlists or episodes, up to 10 results (Spotify's limit) |
| Get song info | A song's details from a link or name |
| Get my playlists | Lists your playlists |
| Get recently played | The songs you played last |
| Get top songs or artists | What you play most, over 4 weeks, 6 months or all time |

Every step names what it sets in its description. Lists come as one line, like `%spotifyResults%`, and one by one, like `%spotifyResult1%`, `%spotifyResult2%`.

Triggers, under **Add trigger > Modded > Spotify**. Cuetra checks Spotify every 3 seconds. On Cuetra 0.1.0-alpha.39 and older it checks only when a Spotify step runs or the Spotify page is open, so triggers fire late or not at all there: update Cuetra for live song triggers.

| Trigger | When |
|---|---|
| Song changed | A new song starts |
| Playback started | Spotify plays after a pause |
| Playback paused | Spotify is paused, or closed |
| Volume changed | The volume changed, from Cuetra or anywhere else. Has `%spotifyVolumeBefore%` |
| Device changed | Spotify moved to another device. Has `%spotifyDeviceBefore%` |
| Shuffle changed | Shuffle went on or off |
| Repeat changed | Repeat changed |
| Playlist changed | Spotify plays from another playlist, album or artist |
| Song ending | 15 seconds are left, once per song |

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
| `%spotifyShuffle%` | `true` or `false` |
| `%spotifyRepeat%` | `off`, `all` or `song` |
| `%spotifyRemaining%`, `%spotifyRemainingMs%` | 2:15, 135000 |
| `%spotifyPlaylist%` | The playlist, album or artist it plays from, or Liked Songs |
| `%spotifyContextUrl%`, `%spotifyContextType%` | Its link, and playlist, album or artist |

`%spotifyHasSong%`, `%spotifyTrack%`, `%spotifyArtist%`, `%spotifyAlbum%`, `%spotifyUrl%`, `%spotifyCover%`, `%spotifyPlaying%`, `%spotifyVolume%`, `%spotifyShuffle%`, `%spotifyRepeat%`, `%spotifyPlaylist%` and `%spotifyDevice%` are also global variables that follow Spotify by themselves, so a `!song` command can just say `Now playing: %spotifyTrack% by %spotifyArtist%`. They are kept until Cuetra closes.

A recipe being simulated reads and searches Spotify but never changes anything: Activity says what would have happened.

## When something goes wrong

Every problem is a line in Activity under **mods**, saying what to do:

- "Spotify is not signed in": open **Modded > Spotify** and sign in.
- "Spotify is not playing on any device": open Spotify and play a song once. Spotify only takes commands for a device that played recently.
- "Spotify only lets Premium accounts control playback": Spotify's rule for playback steps.
- "Spotify needs your OK for this first": press **Sign in with Spotify** on the Spotify page once more.
- "Spotify does not let Cuetra change the volume": some phones and speakers only take their own volume buttons.
- "Spotify signed Cuetra out": the sign-in ran out or was taken back on Spotify. Sign in again.
- "Another program is using port 47812": something else on your PC uses the sign-in port. Close it, or restart your PC, then sign in again.
- When the regular check fails (no internet, say), Activity says so once, and again when it works.
- "Spotify is answering slowly right now" or "Spotify is having trouble right now": nothing to do. The mod gives up on a slow answer before Cuetra would stop it, and tries again on its own.
- "Spotify asked Cuetra to slow down": the mod asks nothing more until Spotify's wait is over, then carries on by itself.
- "Spotify could not find that": the playlist, song or album is private, gone, or one of Spotify's own mixes it does not share with apps.

## Songs from your PC

Spotify plays local files (songs from your PC), but it cannot like them, add them to a playlist or say whether they are liked. While one plays, the Spotify page shows it with no heart, and Like song and Add to playlist stop with a message saying why.

## Not built yet

- Recommendations and radio: Spotify no longer offers them to new apps.
- Song requests from chat (`!sr`).
- Text files for OBS Text sources. A canvas does the same job today, see On stream.
- A Spotify mini player in its own popout window (cover, song, progress, play controls). Needs popout windows to take mod pages first.
