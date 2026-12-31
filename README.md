# Cuetra

Your stream's best friend. Something happens on stream, Cuetra makes the rest happen.

Cuetra is a reaction engine for live shows: an event comes in (a chat command, a raid, a sub), a recipe runs a chain of steps (reply in chat, move points, wait, branch), and Activity shows exactly what happened and why.

## What works today

- **Twitch chat, in and out.** Reads any channel anonymously. Sign in with Twitch (device code, no passwords stored) to send and reply. Reconnects by itself and respects Twitch's rate limits.
- **Recipes.** Command triggers (`!hello`, aliases) and event triggers (`raid`, `sub`, `chat.message`, first words), role filters, per-viewer and global cooldowns, blocking and parallel queues, `%variables%`, `if`/`else`, `stop`, nested recipes. Built in the app: search or right-click to add triggers and steps, double-click to edit, and a Simulate button with as many scenarios as you like. Categories with folders, icons, colors, drag to reorder, sorting, resizable columns and right-click menus, saved one file per category.
- **Variables** that last: `%global.deaths%` for everyone, `%viewer.hugs%` per viewer, with a Variables window that explains how they work.
- **First Words** as a service with rules per viewer group and platform, and **Viewer Groups** of your own.
- **Streamer.bot import**: paste an export string and your actions come over as recipes, with anything Cuetra cannot do yet kept as a clear, turned-off note.
- **Cog Coins and other currencies.** Append-only ledger, race-safe spending, leaderboards.
- **Activity.** Every match, skip (with the reason), step, and failure, grouped by run id. Saved to daily log files.
- **Simulate.** Push fake chat through your real recipes without posting to Twitch or changing real balances. It is a button on Recipes and in the Chat window, not a page.
- **Timers**: countdowns, stopwatches and schedules ("Fridays at 7:30 PM") that recipes start and react to.
- **Twitch accounts**: one sign-in for your channel, plus an optional bot account that sends what recipes say.
- **Console, User Data (in Settings), Import/Export, Save with backups, Reload** without restarting.
- **Desktop app** with a left menu that opens to names or folds to icons, Ctrl+K to find and run anything, an Activity drawer, Chat in its own window, dark and light themes with an accent color you pick, and a **headless runner** for the terminal.

The full honest list, including what is not built yet, is in [docs/STATUS.md](docs/STATUS.md).

## Build and run

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```bat
tools\build.ps1                         :: build everything and run the tests
dotnet run --project src\Cuetra.Desktop :: the app
dotnet run --project src\Cuetra.Runner -- --channel yourchannel   :: headless
```

Double-click `Run Cuetra.cmd` to build and open the app. It keeps your show in the `UserData` folder next to it (ignored by git), so recipe files added there show up when you press Reload. It rebuilds the code already on disk and does not fetch GitHub. Recipes are built in the app and saved one file per category. A copy installed from a release keeps `UserData` and `Backups` beside `Cuetra.exe`. Another build uses a `UserData` folder beside the exe if there is one, otherwise `%LocalAppData%\Cuetra\UserData`. `--userdata <path>` always wins. Moving, backing up and restoring a show: [docs/updates.md](docs/updates.md). On first run it adds Cog Coins, two timers and eight starter recipes.

A copy installed from a GitHub release shows its version and stage (alpha, beta or release) in the title bar. File > Updates opens the updates window, with What's new and a channel choice so alphas and betas can stay hidden. Settings > Updates checks GitHub and can install a newer matching release. See [docs/updates.md](docs/updates.md).

To connect Twitch, press **Sign in with Twitch** on Connections > Twitch and approve. See [docs/twitch-setup.md](docs/twitch-setup.md) for the bot account and for the one-time Client ID a developer build needs.

## Layout

| Path | What it is |
|---|---|
| `src/Cuetra.Core` | The engine: events, recipes, steps, queues, cooldowns, points, Activity, storage. No UI, no platform code. |
| `src/Cuetra.Twitch` | Twitch chat over IRC WebSocket, sign-in, sub and raid events. |
| `src/Cuetra.YouTube` | YouTube live chat through the Data API v3: one-button Google sign-in (your own app under Advanced), reading and sending chat, Super Chats and memberships. Setup: docs/youtube-setup.md. |
| `src/Cuetra.Kick` | Kick chat: read from the channel name with no sign-in, send through Kick's official API after pressing Sign in. Setup: docs/kick-setup.md. |
| `src/Cuetra.Tips` | StreamElements and Streamlabs tips, each over the service's own WebSocket with a token pasted on its Connections page. |
| `src/Cuetra.Presentation` | View models for the desktop app. Plain .NET, tested without a UI. |
| `src/Cuetra.Desktop` | The WPF app. Layout and styling only. |
| `src/Cuetra.Obs` | The streaming app protocols: OBS Studio WebSocket v5, Streamlabs Desktop and Meld Studio, shared by the desktop app and the runner. |
| `src/Cuetra.Mcp` | Connections > AI apps: a local MCP server so AI apps can use Cuetra's tools ([how](docs/ai-assistants.md)). |
| `src/Cuetra.CSharpWorker` | Compiles and runs Run C# steps with Roslyn, one process per run, and runs each turned-on mod in its own process (`mod`). Ships with Cuetra, in the `app` folder of a release. |
| `mods/vouchers` | The example mod, Vouchers and Discounts. Copy it into `UserData/Mods`. How mods work: [docs/mods.md](docs/mods.md). |
| `mods/spotify` | The Spotify mod: now playing, play, pause, skip, and song triggers. Copy it into `UserData/Mods`. [docs/spotify.md](docs/spotify.md). |
| `src/Cuetra.Runner` | Headless host for the terminal. Connects Twitch and the saved OBS connection. |
| `streamdeck/com.cuetra.streamdeck.sdPlugin` | The Stream Deck plugin. Copy it into the Stream Deck Plugins folder. Setup: docs/stream-deck.md. |
| `tests/Cuetra.Core.Tests` | Tests, including Twitch against a local fake chat server. |
| `docs/` | [Status](docs/STATUS.md), [architecture](docs/ARCHITECTURE.md), [recipe format](docs/recipes.md), [Twitch setup](docs/twitch-setup.md). |

Third-party packages outside the test project: AvalonEdit (MIT), the code editor, in Cuetra.Desktop only; Roslyn (MIT, Microsoft's C# compiler and formatter) and Newtonsoft.Json (MIT, for Streamer.bot style scripts), in Cuetra.CSharpWorker only. The reasons are next to them in the project files. Add another only with a strong, written reason. The Poppins font in `src/Cuetra.Desktop/Assets/Fonts` is under the SIL Open Font License (`OFL.txt` next to it), and so are the overlay theme fonts in `src/Cuetra.Core/Overlays/Fonts`.

## Rules for this repo

Read [AGENTS.md](AGENTS.md) before changing anything, including when an AI agent is doing the work. Short version: build one real slice at a time, never mark stubs as done, every feature ships with tests, zero em dashes and en dashes in product text.
