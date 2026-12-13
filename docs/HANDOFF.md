# Handoff: working on Cuetra

Read this first if you are an AI (or a person) picking Cuetra up partway. It covers what the project is, how the owner likes to work, how the code is laid out, how to test and ship, and what is next. It does not list every feature: `docs/STATUS.md` does that, and it is the only status document. Last written December 2026.

## What Cuetra is

A Windows app for live streamers that reacts to what happens on stream, an alternative to Streamer.bot. Something happens (a chat command, a sub, a raid, a follow, a channel point reward), a **recipe** listens for it with a **trigger**, and runs **steps** (send a chat message, wait, set a variable, add points, if/else, and so on). The goal is everything Streamer.bot can do, with a cleaner app and better quality of life on top.

Owner: RedGear (GitHub `The-RedGear`). Twitch is the first platform; YouTube, Kick, OBS and more come later.

## Where it lives

- On the owner's main PC: `R:\RedGear\[1] Applications\Cuetra`. This is the copy the owner builds and runs.
- On GitHub: private repo `The-RedGear/Cuetra`, branch **`rebuild`** holds all the work. `main` still has only the original README and license; merge with https://github.com/The-RedGear/Cuetra/compare/main...rebuild when ready.
- Run it with `Run Cuetra.cmd`, or `tools\build.ps1` then `dotnet run --project src\Cuetra.Desktop`. Needs the .NET 8 SDK. `START_HERE.txt` has the short version.
- A laptop copy was set aside; the main PC is the one that matters.

## How the owner works (read this, it saves a lot of back and forth)

- Gives feedback as screenshots with bullet lists, often several unrelated items at once. Do every item, in one round, then say plainly what was done and what was not.
- Wants it to feel and work like **Streamer.bot**: same density, same structure (Recipes = Actions, triggers and steps = triggers and sub-actions, right-click everything, double-click to edit, drag to reorder). When in doubt, do what Streamer.bot does, then make it nicer.
- Wants features to **actually work**, not be placeholders. Marking things "simulate only" was not well received; real connections are what counts. Be honest when something is not built, but build it rather than label it.
- Fonts: **Poppins** everywhere. No serif or monospace fonts outside the Console page.
- Dark theme by default, orange accent `#FF6B4A` (users can pick any accent in Settings). Avoid a page that is mostly black and orange ("Halloween"); keep panels on the panel color and use neutral chips.
- The UI must not overlap or clip when the window is not full screen.
- Asked once to decompile Streamer.bot and copy it. That was declined: Streamer.bot is closed source and its license forbids it. Cuetra uses only Streamer.bot's **public docs** (trigger names, variable names) and the open-source description of its export format. Keep it that way, and say so kindly if it comes up again.
- Still owed by the owner: the **Twitch app Client ID** to put in `src/Cuetra.Twitch/TwitchApp.cs`, so sign-in works with no setup. Ask for it if it is still empty.

## Hard rules (from AGENTS.md, enforced)

1. One real slice at a time. Nothing is "done" unless it runs end to end and has a test. Never mark stubs done.
2. Every behavior change gets a test in `tests/Cuetra.Core.Tests`. Platforms are tested against a local fake of the platform (a real socket), not just parsing.
3. `Cuetra.Core` has no UI or platform code. `Cuetra.Presentation` has no WPF types. `Cuetra.Desktop` is XAML and thin glue.
4. User data lives under `UserData`, written with `AtomicFile`. Secrets go through `SecretStore`. Nothing fails silently: every problem is a readable Activity entry naming the file or recipe.
5. No scripts that generate source files. No NuGet packages without a written reason.
6. **Zero em dashes and zero en dashes** anywhere a person reads: UI, docs, comments, commit messages, Activity text. Use commas, colons, periods or a plain hyphen. Scan for them before every commit.
7. `docs/STATUS.md` is updated in the same change as the code.
8. Write for a streamer, not an engineer: say what happened and what to do next.

## Code map

| Project | What is in it |
|---|---|
| `src/Cuetra.Core` | Engine. `Events` (ShowEvent, EventBus), `Recipes` (model, `GroupFiles`, `RecipeStore`, `RecipeRuntime`, `TriggerMatcher`, `Catalog` + `Triggers.tsv`, `Simulation`, steps in `Steps/BuiltInSteps.cs`), `Variables`, `Viewers` (viewer groups, First Words service), `Points`, `Timers`, `Chat`, `Icons` (imported SVG icons, Iconify client), `Hosting` (`ShowHost` owns everything; `Packages` import/export; `StreamerBotImport`), `Storage` |
| `src/Cuetra.Twitch` | Twitch: IRC chat (`TwitchChatConnection`, `IrcMessage`), `TwitchEventSub` (WebSocket + Helix subscriptions), `TwitchAuth` (device code sign-in, Helix profile), `TwitchIntegration` (wires it to the host), `PyramidWatcher` |
| `src/Cuetra.Presentation` | View models, hand-written MVVM (`ObservableObject`, `RelayCommand`, `AsyncCommand`). Recipes page is split across `RecipesPage.cs`, `RecipeEditing.cs`, `RecipeOrdering.cs`. Menus and dialogs in `Menus.cs` (`MenuEntry`, `IHasMenu`, `IRowMenus`, `IListMenus`, `DialogViewModel`, `IDragRows`) |
| `src/Cuetra.Desktop` | WPF. `Views/Pages.xaml` has every page and dialog template. Behaviors: `RowMenu` (right-click and drop-down buttons), `DoubleClick`, `DragRows` + `DragGrip`, `ResizeThumb`, `SizeReport`, `PageTransition`, `IconView`. Themes in `Themes/` (Dark, Light, Controls). Fonts in `Assets/Fonts` |
| `src/Cuetra.Runner` | Headless runner |
| `tests/Cuetra.Core.Tests` | xUnit tests, 192 passing at last run |

Key formats: recipes are saved **one JSON file per category** in `UserData/Recipes` (categories are called "group" in the files; `ungrouped.json` for the rest), categories and folders in `_groups.json`, queues in `_queues.json`, layout in `ui-layout.json`, preferences in `preferences.json`. `docs/recipes.md` documents the recipe format and every step and trigger.

## How work has been tested and shipped

The AI so far ran in a Linux cloud box that cannot build WPF. So:

- Core, Twitch and Presentation were built and tested on Linux through a small test shim (a stand-in for xUnit). The real `tools\build.ps1` on Windows is the true check.
- XAML was checked by parsing it and by a script that checks bindings and resource keys, but never compiled. **The owner's first Windows build after a change may show XAML or WPF errors; fix them from the error text he pastes.**
- Files were copied onto the PC through the Claude desktop app's link to that computer, then committed and pushed to `rebuild` with author `RedGear <jackhredgear@gmail.com>`.

A new AI working directly on the PC (or in a Windows environment) should run `tools\build.ps1`, run the app, and fix anything that breaks before adding features.

## What is built (short version; STATUS.md has the detail)

- Recipes page like Streamer.bot: categories with icons and colors, folders inside them (with their own icons and colors), drag to reorder anything (recipes, folders, categories, triggers, steps), sorting, New and Tools drop-downs, resizable splits and columns that adapt to small windows, double-click and right-click editing of everything, in-app trigger and step editors, If / else shown as foldable True result and False result branches.
- Simulate button with multiple scenarios (picked, in order, random), plus right-click a trigger to simulate it or everything on it.
- Variables: run, global and per viewer. Points and currencies, timers, cooldowns, queues (pause and resume), run history, Activity log, Chat window.
- Twitch: sign-in for streamer and bot, chat, commands, subs, raids, and live triggers from chat (cheers, gift bombs, announcements, chat modes, bans, timeouts, pyramids and more) and from **EventSub** (follows, channel point rewards, hype trains, polls, predictions, goals, charity, ads, stream online and offline, mods, VIPs, shoutouts and more). Older sign-ins must sign in again to grant the EventSub permissions.
- All **449 Streamer.bot triggers** are in the trigger list (from `docs/streamerbot-triggers.md`). **112 fire live** (10 that were built in plus 102 from the last round: Twitch chat, Twitch EventSub, Cuetra's own). The other 337 work with Simulate only until their platform connection is built; the app labels them "simulate only".
- Streamer.bot import: paste an export string or open `actions.json`; what maps is converted, the rest is kept as turned-off notes naming the original.
- First Words as its own service with rules per viewer group and per platform. Viewer Groups page. Accent color setting, page transitions, Poppins, dark and light themes. Import and export of `.cuetra` packages with backups.

## What is next

Agreed next step, not started: build the platform connections that run on the owner's PC, in one round: **OBS WebSocket (v5), Streamlabs Desktop, Meld Studio**. Each one: a connection with reconnect, a local fake server for tests, mark its triggers live in `src/Cuetra.Core/Recipes/Triggers.tsv` (last column) and in `docs/streamerbot-triggers.md`, and add the matching steps (switch scene, toggle source and so on). Then the services you log into: YouTube, Kick, StreamElements, Streamlabs, Ko-fi. Remaining Twitch gaps: whispers, guest star, custom power ups, BTTV and 7TV emotes, untimeouts.

Also on the list (see STATUS.md "Not built yet"): browser-source overlays (the top-bar Simulate button becomes the overlay tester), Twitch pages for rewards, polls and predictions, viewer profiles, TTS, Stream Deck plugin, hotkeys, an Execute C# code step, and more Streamer.bot sub-actions.

## Checklist for every change

1. Make the change, with tests.
2. Run the tests (`tools\build.ps1` on Windows).
3. Scan changed files for em dashes and en dashes.
4. Update `docs/STATUS.md` (and `docs/recipes.md` or other docs if behavior changed).
5. Tell the owner in plain words what changed, what to look at, and anything not done.
6. Commit to `rebuild` and push.
