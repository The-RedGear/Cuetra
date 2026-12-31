# Versions and in-app updates

Cuetra follows the same idea as YapLoq: changes land on GitHub as a release, and the app checks that release from File > Updates or Settings > Updates. `Run Cuetra.cmd` still builds whatever is already on disk. It does not fetch GitHub and it does not git pull.

## The version

Cuetra's version lives in one place: `<Version>` in `Directory.Build.props`. The window title shows it beside the name and the stage, like `Cuetra (v0.1.0-alpha.1, alpha)`, and so do Home, About and Settings > Updates. `tools\release.ps1` sets it, commits `Version ...` and tags `v...`, so the title, the tag and the GitHub release always say the same number.

A version is one of:

- `MAJOR.MINOR.PATCH-alpha.N` for alpha, like `0.1.0-alpha.1`
- `MAJOR.MINOR.PATCH-beta.N` for beta, like `0.1.0-beta.1`
- `MAJOR.MINOR.PATCH` for a full release, like `1.0.0`

A higher number is newer. For the same three numbers, alpha is older than beta, and beta is older than the full release: `0.1.0-alpha.2` is newer than `0.1.0-alpha.1`, `0.1.0-beta.1` is newer than any `0.1.0-alpha`, and `0.1.0` is newer than any `0.1.0-beta`. `0.2.0-alpha.1` is newer than `0.1.0`.

The stage is part of the version and shows in the title bar. Which updates a copy looks for is the update channel, picked in File > Updates or Settings > Updates. Release shows only full releases, so alphas and betas stay hidden. Beta shows betas and full releases. Alpha shows alphas, betas and full releases. Until you pick one, the channel follows the stage of this copy. The choice is saved in UserData/preferences.json.

## What a streamer sees

- When Cuetra starts it asks GitHub for the newest release on the chosen channel (Settings > Updates > Check when Cuetra starts turns this off). Nothing installs on its own.
- File > Updates opens **Cuetra updates**: whether this copy is up to date, the installed version, Release / Beta / Alpha, What's new, and Check for updates. Settings > Updates shows the same status. Ctrl+K can open Updates too.
- Settings > Updates always says one of: Cuetra is up to date, a newer version is ready, or why the check failed.
- When there is a newer version this copy can install, an **Update to v...** button shows in the top bar and in Settings > Updates. **Check now** in Settings asks again.
- What's new shows the release notes as headings, bullets and sentences. Markdown marks such as `**`, `#` and backticks are not shown. GitHub still gets clean markdown, so the release page renders the same notes.
- The button opens **Cuetra updates**. At the top, one card says what is happening, with an icon: Checking for updates, You are up to date, A new version is ready, Downloading, Checking the download, Ready to restart, Could not check for updates, or The download did not work (with the reason). Under it are the installed version and the new one side by side, the update channel, and What's new. The main button in the footer keeps the same width in every state and never shows a number; it says Check for updates, Checking..., Update, Downloading, Restart now or Try again, and is greyed out while Cuetra is checking or downloading. While downloading, the card shows Cuetra's goal bar with the percent beside it, and the top bar button says Updating with a small bar and the percent, both in a fixed place so nothing changes size.
  1. **Update** downloads the new version while Cuetra keeps running, checks its size and SHA-256 against what GitHub lists, and checks every file name inside it.
  2. **Restart now** closes Cuetra the usual way (unsaved edits still ask first).
  3. As Cuetra closes it backs up the show to `Backups\Auto` and starts `update\ApplyUpdate.ps1`, which waits for Cuetra to close, backs up every program file it replaces, copies the new files in, and opens Cuetra again with the same command line (so `--userdata` stays the same).
  4. The new Cuetra tells the helper it started, once its window is open and its platforms are connected, or 10 seconds later when one answers slowly. If it does not within 90 seconds, or crashes before that, the helper puts the old files back and opens the old Cuetra.
- Activity (under Updates) says how it went: updated, or went back to the old version and why. A failed check or download is an Activity entry too.

UserData and Backups are never part of an update. The update file may not contain anything under `UserData`, `Updates` or `Backups` (Cuetra and the helper both refuse it), and the helper only writes files the update lists. Downloads and the backups of replaced program files go to `%LocalAppData%\Cuetra\Updates` (the newest two are kept).

A copy built from source (`Run Cuetra.cmd`, `tools\build.ps1 -Run`) still checks and shows what is new, but says it updates by building again: only a copy installed from a release (it has `update-manifest.json` beside `Cuetra.exe`) updates itself. A Cuetra folder that cannot be written to says to move it somewhere that can.

## How an update reaches a PC

1. Work is pushed to GitHub as usual.
2. The owner publishes a GitHub release with `Cuetra-Windows-x64.zip` attached. Until that release exists, Check now says there is no update yet, or that it cannot find the releases.
3. On the PC, Cuetra asks GitHub for the release list. No git pull.
4. If a newer matching version is there, Update downloads the zip, checks it, and Restart now installs it.

The first install is by hand: download the zip from the release, unzip it anywhere you can write to (like Documents), and run `Cuetra.exe`. Cuetra makes `UserData` and `Backups` beside it when it opens. From then on Cuetra updates itself.

## Where your show is

Your show is in `UserData` and its backups are in `Backups`, both beside `Cuetra.exe`. Settings > User Data shows both places and opens them. The release zip never has these folders in it; Cuetra makes them.

**Coming from 0.1.0-alpha.3 or older.** Those versions kept the show in `%LocalAppData%\Cuetra\UserData`. The first time a newer one opens, it copies that show beside `Cuetra.exe`, checks every file, and moves the backups to `Backups`. The old folder is not changed. Activity says where your show is now. If the copy fails, or you turn the PC off halfway, Cuetra keeps using the old folder, says so in Activity, and tries again next time. A `UserData` folder that is already beside `Cuetra.exe` is used as it is, and nothing is copied over it.

**OBS.** If a source in OBS reads a file from the old folder, such as `Overlays\Text\uptime.txt`, pick the same file again in the new `UserData`. Until you do, that source stops changing. Browser sources keep working.

**Unzipping a new version into a new folder.** Updating inside the app is easier and keeps everything in place. If you do unzip into another folder, Cuetra finds the show you used last on this PC, copies it in with its backups, and says where it came from. The old folder keeps its own copy. From then on the two are separate: a change in one does not show in the other, so keep using one of them.

**Deleting a Cuetra folder deletes the show in it.** Before you delete an old Cuetra folder, open the new one and check that your show is there, or move `UserData` and `Backups` out first. If the show you used last is gone, Cuetra says in Activity where it was. Look in the Recycle Bin, then put `UserData` back beside `Cuetra.exe` while Cuetra is closed.

**A folder Cuetra cannot write to**, like Program Files. Cuetra uses `%LocalAppData%\Cuetra\UserData` instead, with its backups in `Backups` inside it, and Activity says so. Move the Cuetra folder to somewhere like Documents to have both beside `Cuetra.exe`.

**Your own place.** `--userdata <folder>` wins over everything, then the `CUETRA_USERDATA` variable. With either, the backups stay inside that folder (`<folder>\Backups`), so the show and its backups travel together and two shows never share one Backups folder. The one exception is a release pointed at its own `UserData`: its backups are beside `Cuetra.exe` as usual.

**A copy built from source** (`Run Cuetra.cmd`) keeps using the `UserData` folder in the repo, with `Backups` inside it.

## Backups and putting one back

Save makes a zip of your show in `Backups\Manual`. Cuetra makes one in `Backups\Auto` before an update, an import or a restore. The newest 20 of each are kept. `Backups` also holds recipe files taken out of your show: `Deleted`, `Converted` and `Old recipes`.

To put a backup back:

1. **Close Cuetra first.** An open Cuetra can save your current show over the restored files.
2. Open the backup zip.
3. Drag everything in it into the folder with `Cuetra.exe`.
4. Choose **Replace the files in the destination**.
5. Open Cuetra. Activity says what came back.

`HOW TO RESTORE.txt` in the Backups folder has the same steps and names your own folder. With `--userdata`, drag into the folder that text file names.

- A backup has everything in `UserData` except sign-ins (`Secrets`), `Logs` and other backups. It does have chat, viewers and notes, so think before you share one.
- Chat logs: a backup holds the newest ones, up to 50 MB before zipping. Older logs stay in `UserData\Chat` and are not in the zip, so copy that folder too if you want every log safe. Restoring adds the chat from the backup to the logs you have. No log is removed or replaced, newer or older. If chat was set to be deleted after some days, a restore sets it back to Keep forever and Activity says so.
- Restoring keeps the sign-ins you have now. On a new PC, or for another Windows user, sign in again: sign-ins are locked to your Windows account.
- Things you made after the backup stay. When the same recipe is then in two files, Cuetra keeps the one from the backup, moves the other to `Backups\Deleted`, and names it in Activity.
- Backups from 0.1.0-alpha.3 and older have folders like `Recipes` and `Timers` at the top. Drag all of them into the same folder. When Cuetra opens it backs up the show you have now, then puts them inside `UserData`. Those older backups only hold recipes, currencies, timers, connection settings, variables and icons, so everything else stays as it is.
- A backup over 200 MB still works, and Activity warns about its size, because 20 of them are kept.

## What is in the Cuetra folder

| Item | What it is |
| --- | --- |
| `UserData` | Your show: recipes, voices, overlays, viewers, settings, sign-ins. Made by Cuetra the first time it opens. |
| `Backups` | Backups of your show, and `HOW TO RESTORE.txt`. Made by Cuetra too. |
| `Cuetra.exe` | Double-click this to open Cuetra. Keep it in this folder; to start it from somewhere else, make a shortcut. |
| `app` | Cuetra's program files. Nothing to open or change in here. |
| `streamdeck` | The Stream Deck plugin (docs/stream-deck.md). |
| `update` | The update helper. |
| `update-manifest.json` | Which version this is. |

Releases up to 0.1.0-alpha.2 had every program file beside `Cuetra.exe`. When one of those updates in the app, the new Cuetra removes the old files once the update has worked. It only removes a file that is also in `app` under the same name and folder, so your own files, `UserData`, `Updates` and `Backups` stay. Activity says how many it removed, or which one it could not.

## Publishing a release (owner)

Needs: the .NET 8 SDK, a clean git tree on `main`, and for `-Publish` the GitHub CLI (`gh`, signed in with `gh auth login`). Only the owner publishes. This document does not publish anything.

The newest published version is `0.1.0-alpha.2`. Each publish bumps the number.

Use one of:

- Alpha: `0.1.0-alpha.1`, then `0.1.0-alpha.2`, and so on. GitHub marks these as prereleases. Copies on the Alpha channel see them.
- Beta: `0.1.0-beta.1`, then `0.1.0-beta.2`. GitHub marks these as prereleases. Copies on Beta or Alpha see them.
- Full release: `0.1.0`. Not a prerelease. Every channel sees it.

A higher number is newer. For the same three numbers, publish alphas first, then betas, then the full release. After `0.1.0`, the next line is `0.2.0-alpha.1` or `0.1.1-alpha.1`.

Every update is recorded in `CHANGELOG.md` at the top of the repo, newest first. The next update has its own section, like `## 1.0.1` with the line `Not released yet.`, and every change adds a line to it as it lands.

1. Check the next version's section in `CHANGELOG.md`: short `-` bullets, for streamers. `**bold**` is fine on GitHub. Cuetra's updates window shows the words without those marks. Without `-Notes`, `tools\release.ps1` uses this section as the notes on GitHub and in Cuetra updates, and in the `Version ...` commit it changes `Not released yet.` to `Released` and the date. `-Notes notes.md` still works for a one-off.
2. Make the release on your PC:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.0.1
   ```

   For a beta or full release, put that version on the same line, for example `-Version 0.1.0-beta.1` or `-Version 0.1.0`.

   This runs `tools\build.ps1` (build and every test), publishes Cuetra self-contained for Windows (streamers do not need .NET), writes `update-manifest.json`, packs `artifacts\release\<version>\Cuetra-Windows-x64.zip` with the program files in `app` and the update helper in `update\ApplyUpdate.ps1` (not at the zip root), stops if anything else ends up at the top of the folder, writes cleaned `notes.md` beside it, prints the zip size and SHA-256, and tags `v` plus the version. If the version is newer than the one in `Directory.Build.props`, it also sets that file and commits `Version ...`. If the version is already the current one and `v` plus that version is not tagged yet, it tags without a version commit. Nothing leaves your PC; it prints the commands to publish. `gh` treats `[1]` in a file path as a wildcard, so the upload runs from the release folder and names only the zip.
3. Publish: run the printed commands, or run the same line with `-Publish`, which pushes the branch and the tag and creates the GitHub release with the zip attached. Alpha and beta releases are created with `--prerelease`. A full release is not.

`-DryRun` only builds the zip (stamped with the version you give) and changes nothing in the repo.

Until a release is published, File > Updates says it cannot find the releases, or that there is no update yet.

The release contract Cuetra checks:

- A published release tagged `v` plus the version. Alpha and beta tags must be GitHub prereleases. A full release must not be a prerelease. Drafts are ignored.
- An asset named exactly `Cuetra-Windows-x64.zip`, from `tools\release.ps1`. GitHub lists a SHA-256 `digest` for every uploaded asset; Cuetra will not install a file without one, or one that does not match.
- Inside the zip, `update-manifest.json` with the same version and stage, plus `Cuetra.exe` and `update/ApplyUpdate.ps1`. The update helper is not at the zip root. The published 0.1.0-alpha.1 only accepts a helper at the zip root, so it refuses these zips: download the next version by hand once. Updates after that work in the app.
- The releases must be public: Cuetra asks GitHub without signing in. While `The-RedGear/Cuetra` is private, the check says it cannot find the releases, and nothing else happens.

## Code

- `src/Cuetra.Core/Updates`: `AppVersion` and `ReleaseVersion` (version, stage, channel and window title), `ReleaseNotes` (GitHub markdown and the plain updates window), `UpdateClient` (GitHub Releases check and checked download), `UpdatePackage` (the zip checks), `UpdateInstaller` (plan for the helper, outcome), `UpdateService` (the flow, Activity entries).
- `src/Cuetra.Core/Storage/ShowLocation.cs`: which UserData and Backups to open, and the copy from an older place. `src/Cuetra.Core/Hosting/Backups.cs` and `BackupRestore.cs`: the backup zips and what happens after one is dragged in. Tests: `ShowLocationTests`, `BackupRestoreTests`. `CUETRA_LOCALDATA` points Cuetra at another folder in place of `%LocalAppData%\Cuetra`, for trials.
- `src/Cuetra.Desktop/ApplyUpdate.ps1`: the helper, Windows PowerShell 5.1. A release copies it to `update\ApplyUpdate.ps1` beside `Cuetra.exe`.
- `src/Cuetra.Presentation/Updates.cs`: File > Updates, Settings > Updates, the top bar button and Cuetra updates. `UpdateDialog` reads an `UpdateSnapshot` of the service, so `UpdateDialog.Preview` can show any state; the window's template is in `Views/Pages.xaml`, the Update button's face is `UpdateBadge` in `Themes/Controls.xaml`.
- `Cuetra.exe --userdata <scratch> --ui-audit-updates <folder>`: saves Cuetra updates in every state and the Update button through a download, in both themes, checks them like a page, and reports whether the button's width changed. Nothing is downloaded.
- Tests: `UpdateTests` checks the updates window's words, icon tone, progress and button for every state, that the main button only ever says one of a fixed set of words with no number, and follows a real download from a fake server that pauses halfway. It also checks version order, channel choice, changelog formatting and GitHub list parsing against a local fake of the GitHub Releases API (with the storage redirect), and runs the real helper on throwaway folders, once where the new version starts and once where it does not and the old files come back.
