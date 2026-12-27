# Versions and in-app updates

## The version

Cuetra's version lives in one place: `<Version>` in `Directory.Build.props`. The window title shows it beside the name, like `Cuetra (v1.2.0)`, and so do Settings > Updates and the Home page. `tools\release.ps1` sets it, commits `Version 1.2.0` and tags `v1.2.0`, so the title, the tag and the GitHub release always say the same number.

Versions are three numbers, `MAJOR.MINOR.PATCH`. A higher number is newer: `1.10.0` is newer than `1.9.3`.

## What a streamer sees

- When Cuetra starts it asks GitHub for the newest release (Settings > Updates > Check when Cuetra starts turns this off). Nothing installs on its own.
- When there is a newer version, an **Update to v1.2.0** button shows in the top bar and in Settings > Updates. **Check now** in Settings, or Check for updates in the Settings page menu, asks again.
- The button opens **Update Cuetra**: the two versions, What's new (the release notes) and one button.
  1. **Update** downloads the new version while Cuetra keeps running, checks its size and SHA-256 against what GitHub lists, and checks every file name inside it.
  2. **Restart now** closes Cuetra the usual way (unsaved edits still ask first).
  3. As Cuetra closes it backs up the show to `UserData\Backups\Auto` and starts `ApplyUpdate.ps1`, which waits for Cuetra to close, backs up every program file it replaces, copies the new files in, and opens Cuetra again with the same command line (so `--userdata` stays the same).
  4. The new Cuetra tells the helper it started. If it does not within 90 seconds, or closes, the helper puts the old files back and opens the old Cuetra.
- Activity (under Updates) says how it went: updated, or went back to the old version and why. A failed check or download is an Activity entry too.

UserData is never part of an update. The update file may not contain anything under `UserData`, `Updates` or `Backups` (Cuetra and the helper both refuse it), and the helper only writes files the update lists. Downloads and the backups of replaced program files go to `%LocalAppData%\Cuetra\Updates` (the newest two are kept).

A copy built from source (`Run Cuetra.cmd`, `tools\build.ps1 -Run`) still checks and shows what is new, but says it updates by building again: only a copy installed from a release (it has `update-manifest.json` beside `Cuetra.exe`) updates itself. A Cuetra folder that cannot be written to says to move it somewhere that can.

## Publishing a release (owner)

Needs: the .NET 8 SDK, a clean git tree, and for `-Publish` the GitHub CLI (`gh`, signed in with `gh auth login`).

1. Write what changed in a short notes file, for streamers. It shows on GitHub and in Update Cuetra.
2. Make the release on your PC:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0 -Notes notes.md
   ```

   This sets the version, runs `tools\build.ps1` (build and every test), publishes Cuetra self-contained for Windows (streamers do not need .NET), writes `update-manifest.json`, packs `artifacts\release\1.2.0\Cuetra-Windows-x64.zip`, prints its size and SHA-256, commits `Version 1.2.0` and tags `v1.2.0`. Nothing leaves your PC; it prints the three commands to publish.
3. Publish: run the printed commands, or run the same line with `-Publish`, which pushes the branch and the tag and creates the GitHub release with the zip attached.

`-DryRun` only builds the zip (stamped with the version you give) and changes nothing in the repo.

The release contract Cuetra checks:

- A published release (not a draft, not a pre-release) tagged `vMAJOR.MINOR.PATCH`, newer than the running version.
- An asset named exactly `Cuetra-Windows-x64.zip`, from `tools\release.ps1`. GitHub lists a SHA-256 `digest` for every uploaded asset; Cuetra will not install a file without one, or one that does not match.
- Inside the zip, `update-manifest.json` with the same version, plus `Cuetra.exe` and `ApplyUpdate.ps1`.
- The releases must be public: Cuetra asks GitHub without signing in. While `The-RedGear/Cuetra` is private, the check says it cannot find the releases, and nothing else happens.

The first install is by hand: download the zip from the release, unzip it anywhere you can write to (like Documents), and run `Cuetra.exe`. Its show lives in `%LocalAppData%\Cuetra\UserData`, or in a `UserData` folder beside `Cuetra.exe` if you make one there. From then on Cuetra updates itself.

## Code

- `src/Cuetra.Core/Updates`: `AppVersion` (version and window title), `UpdateClient` (GitHub Releases check and checked download), `UpdatePackage` (the zip checks), `UpdateInstaller` (plan for the helper, outcome), `UpdateService` (the flow, Activity entries).
- `src/Cuetra.Desktop/ApplyUpdate.ps1`: the helper, Windows PowerShell 5.1.
- `src/Cuetra.Presentation/Updates.cs`: Settings > Updates, the top bar button and Update Cuetra.
- Tests: `UpdateTests` checks against a local fake of the GitHub Releases API (with the storage redirect), and runs the real helper on throwaway folders, once where the new version starts and once where it does not and the old files come back.
