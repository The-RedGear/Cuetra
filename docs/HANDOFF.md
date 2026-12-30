# Handoff: working on Cuetra

Read this first if you are an AI (or a person) picking Cuetra up partway. It covers what the project is, how the owner likes to work, how the code is laid out, how to test and ship, and what is next. It does not list every feature: `docs/STATUS.md` does that, and it is the only status document. Last written 23 December 2026.

## What Cuetra is

A Windows app for live streamers that reacts to what happens on stream, an alternative to Streamer.bot. Something happens (a chat command, a sub, a raid, a follow, a channel point reward), a **recipe** listens for it with a **trigger**, and runs **steps** (send a chat message, wait, set a variable, add points, if/else, and so on). The goal is everything Streamer.bot can do, with a cleaner app and better quality of life on top.

Owner: RedGear (GitHub `The-RedGear`). Twitch is the first platform; YouTube, Kick, OBS and more come later.

## Where it lives

- On the owner's main PC: `R:\RedGear\[1] Applications\Cuetra`. This is the copy the owner builds and runs.
- On GitHub: private repo `The-RedGear/Cuetra`, branch **`rebuild`** holds all the work. `main` still has only the original README and license; merge with https://github.com/The-RedGear/Cuetra/compare/main...rebuild when ready.
- Run it by double-clicking `Run Cuetra.cmd` (builds the latest code, refuses to build over an open Cuetra, opens the app on the repo's `UserData`), or `tools\build.ps1 -Run`, which tests first and uses the same `UserData`. Needs the .NET 8 SDK. `START_HERE.txt` has the short version.
- The old generated scaffold and old build snapshots were moved out of the repo on 23 December 2026, to `R:\RedGear\[1] Applications\Cuetra old files (moved 2026-12-23)`. Nothing in it is used. The owner can delete that folder.
- A laptop copy was set aside; the main PC is the one that matters.

## How the owner works (read this, it saves a lot of back and forth)

- Gives feedback as screenshots with bullet lists, often several unrelated items at once. Do every item, in one round, then say plainly what was done and what was not.
- Wants it to feel and work like **Streamer.bot**: same density, same structure (Recipes = Actions, triggers and steps = triggers and sub-actions, right-click everything, double-click to edit, drag to reorder). When in doubt, do what Streamer.bot does, then make it nicer.
- Wants features to **actually work**, not be placeholders. Marking things "simulate only" was not well received; real connections are what counts. Be honest when something is not built, but build it rather than label it.
- Fonts: **Poppins** everywhere. No serif or monospace fonts outside the Console page.
- Dark theme by default, orange accent `#FF6B4A` (users can pick any accent in Settings). Avoid a page that is mostly black and orange ("Halloween"); keep panels on the panel color and use neutral chips.
- The UI must not overlap or clip when the window is not full screen.
- Asked once to decompile Streamer.bot and copy it. That was declined: Streamer.bot is closed source and its license forbids it. Cuetra uses only Streamer.bot's **public docs** (trigger names, variable names) and the open-source description of its export format. Keep it that way, and say so kindly if it comes up again.
- The **Twitch app Client ID** is set in `src/Cuetra.Twitch/TwitchApp.cs`: the owner registered the "Cuetra" app (Public client) on 24 December 2026. Streamers just press Sign in. YouTube and Kick work the same way through `src/Cuetra.YouTube/YouTubeApp.cs` and `src/Cuetra.Kick/KickApp.cs`, which stay empty until the owner registers those apps (docs/platform-apps.md).

## Hard rules (from AGENTS.md, enforced)

1. One real slice at a time. Nothing is "done" unless it runs end to end and has a test. Never mark stubs done.
2. Every behavior change gets a test in `tests/Cuetra.Core.Tests`. Platforms are tested against a local fake of the platform (a real socket), not just parsing.
3. `Cuetra.Core` has no UI or platform code. `Cuetra.Presentation` has no WPF types. `Cuetra.Desktop` is XAML and thin glue.
4. User data lives under `UserData`, written with `AtomicFile`. `ShowLocation` picks the folder: a release keeps `UserData` and `Backups` beside `Cuetra.exe`, everything else keeps Backups inside `UserData`, so always use `Paths.Backups`. For a trial, set `CUETRA_LOCALDATA` to a scratch folder so nothing touches the real `%LocalAppData%\Cuetra`. Secrets go through `SecretStore`. Nothing fails silently: every problem is a readable Activity entry naming the file or recipe.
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
| `src/Cuetra.Obs` | OBS WebSocket v5: `ObsSession` (one session: sign-in, requests, events) and `ObsClient` (headless connection with retry). The desktop page `ObsLink` wraps the same session. Also `StreamlabsSession` and `MeldSession`, run headless by `StreamAppClient` and wrapped by `StreamlabsLink` and `MeldLink` |
| `src/Cuetra.Runner` | Headless runner. Connects Twitch and the saved default OBS connection |
| `tests/Cuetra.Core.Tests` | xUnit tests, 248 passing at last run (210 facts plus theories). `FollowToObsTests` runs the whole loop |

Key formats: recipes are saved **one JSON file per category** in `UserData/Recipes` (categories are called "group" in the files; `ungrouped.json` for the rest), categories and folders in `_groups.json`, queues in `_queues.json`, layout in `ui-layout.json`, preferences in `preferences.json`. `docs/recipes.md` documents the recipe format and every step and trigger.

## How work has been tested and shipped

Since 23 December 2026 the AI works directly on the owner's Windows PC, so `tools\build.ps1` (build plus every test) runs before each commit, and the WPF and XAML compile for real. Earlier rounds ran in a Linux box that could not build WPF; their XAML first compiled on Windows in this round with no errors.

Releases: `tools\release.ps1 -Version 0.1.0-alpha.1 -Notes notes.md` (or a beta or full release number) sets the version in `Directory.Build.props` (the window title shows the version and the stage: alpha, beta or release), builds, tests, packs `Cuetra-Windows-x64.zip`, commits and tags; `-Publish` creates the GitHub release that in-app updates download. Only the owner publishes. See `docs/updates.md`.

Commits go to `rebuild` with author `RedGear <jackhredgear@gmail.com>` and are pushed. Platform connections are tested against local fakes of each app or service (real sockets and pipes), because OBS, Streamlabs Desktop and Meld Studio are not installed on the PC.

## What is built (short version; STATUS.md has the detail)

- Recipes page like Streamer.bot: categories with icons and colors, folders inside them (with their own icons and colors), drag to reorder anything (recipes, folders, categories, triggers, steps), sorting, New and Tools drop-downs, resizable splits and columns that adapt to small windows, double-click and right-click editing of everything, in-app trigger and step editors, If / else shown as foldable True result and False result branches.
- Simulate button with multiple scenarios (picked, in order, random), plus right-click a trigger to simulate it or everything on it.
- Code steps: Run Python (`src/Cuetra.Core/Recipes/Scripting`) runs `cuetra_runner.py` in the streamer's Python over JSON lines, script contract version 1 (docs/scripting.md). The code editor is `CodeEditorDialog` (Presentation) shown by `Views/CodeEditorWindow.cs` with AvalonEdit, Cuetra's only NuGet package outside tests (reason in Cuetra.Desktop.csproj); `Views/Minimap.cs` is the code overview. Run C# (`CSharpStep`) uses the same contract through `src/Cuetra.CSharpWorker`, which holds Roslyn (reasons in its csproj) and also answers check and format for the editor. Both languages share `ScriptStep`. Autocomplete is `CodeCompletion` (Presentation, word lists, no language server); Python Format is `CodeFormat.Python`. `ScriptFiles` (Core/Recipes) mirrors code steps to UserData/Scripts on every RecipeStore.Save and takes outside edits on load; ShowHost watches that folder and reloads, ignoring Cuetra's own writes.
- Streamer.bot style C# (`class CPHInline`): the C# runner gives the class `InlineScript` as its base (`Compiler.InlineTree`, which keeps line numbers), so `CPH` (`CphMethods` in `src/Cuetra.CSharpWorker/Inline.cs`) and `args` are in reach. A CPH method that needs an answer goes through the contract's `call` message to `ScriptCalls.cs` in Core. To add a CPH method: add it to `CphMethods` with Streamer.bot's public signature, add its name to `CSharpWorker.CphMethods` (a test keeps the two in step), test it in `CphScriptTests`, and update scripting.md and PARITY. Never copy anything from Streamer.bot itself: signatures come from docs.streamer.bot.
- Steps are laid out for the Add menu in one table, `Catalog.Places` (area, group, order); add every new step there or CatalogTests fails.
- Variables: run, global and per viewer. Points and currencies, timers, cooldowns, queues (pause and resume), run history, Activity log, Chat window.
- Twitch: sign-in for streamer and bot, chat, commands, subs, raids, and live triggers from chat (cheers, gift bombs, announcements, chat modes, bans, timeouts, pyramids and more) and from **EventSub** (follows, channel point rewards, hype trains, polls, predictions, goals, charity, ads, stream online and offline, mods, VIPs, shoutouts and more). Older sign-ins must sign in again to grant the EventSub permissions.
- All **439 triggers in Streamer.bot's trigger reference** are in the trigger list, plus 9 built in (448 entries). **127 of the 439 fire live** ( Twitch chat, Twitch EventSub, Cuetra's own, OBS, Streamlabs Desktop, Meld Studio). The other 312 work with Simulate only until their platform connection is built; the app labels them "simulate only".
- Streamer.bot import: paste an export string or open `actions.json`; what maps is converted, the rest is kept as turned-off notes naming the original.
- First Words as its own service with rules per viewer group and per platform. Viewer Groups page. Accent color setting, page transitions, Poppins, dark and light themes. Import and export of `.cuetra` packages with backups.
- **AI apps and AI services** (Connections > AI apps and Connections > AI services, docs/ai-assistants.md). Every AI key is in SecretStore under `AiService.SecretName`, read only through `AiReplies`; add a new AI service there and in `AiService.All`: `src/Cuetra.Mcp` is a hand-written MCP server (no SDK package), `Cuetra.Core.Ai` has the tools. To add a tool, add it in `AiTools.Build` with the permission it needs, log what it did to Activity as "ai", and add a test in `AiAssistantsTests` that calls it over HTTP. Keep it off by default, local only, keyed, and never give AI a delete.

## What the owner wants (December 2026)

Cuetra should be a better Streamer.bot: Streamer.bot is essential but updates slowly and some features need rethinking. In the owner's words, the UI is "really scuffed", and many options are missing, both ones Streamer.bot has and ones it should have. The aim is to make Cuetra as customizable as possible so any streamer's setup works, including **two-PC setups** (gaming PC plus streaming PC) and **remote PC setups**. Multi-PC used to be listed as out of scope in STATUS.md; the owner has now asked for it, so plan it as a real slice.

## What is next

Done in December 2026: OBS WebSocket v5, Streamlabs Desktop and Meld Studio connections. All their triggers fire live (9 OBS, 7 Streamlabs, 8 Meld), with steps for scenes, sources or layers, audio and recording and streaming. None of them has been tried against the real app yet; see STATUS.md "Not built yet" item 2.

The plan is written: `docs/PLAN.md`. The owner chose "design system first". Slice 1 is done (shared connection page and status, Platforms and top-bar status, form styles); see STATUS.md. The Twitch page itself is not on the connection card yet. Named connections (PLAN slice 5) are done too, moved ahead at the owner's request. PLAN.md section 5c lists everything Streamer.bot 1.10 has (read from the owner's install: integration file names and setting names only, never its code), and section 7 is the owner's "friendly by default" direction, including a node view. The owner approved a new direction on 23 December 2026: PLAN.md section 9, a stream control room with five places, Ctrl+K, a status bar and an Activity drawer. Next is its step 1, the shell. Show the owner a mockup before building anything visible: a dashboard Home built without one was rejected and removed. Open questions in PLAN.md section 8: which PC runs Cuetra in a two-PC setup, and auto-save with Undo or an explicit Save.

Original brief for the plan: covering (1) a UI overhaul, (2) a gap list against Streamer.bot's sub-actions, triggers and settings, plus options Streamer.bot lacks, and (3) a design for running Cuetra across two PCs and remote PCs. Then build it one tested slice at a time. Still queued after that: the services you log into (YouTube, Kick, StreamElements, Streamlabs, Ko-fi) and the remaining Twitch gaps (whispers, guest star, custom power ups, BTTV and 7TV emotes, untimeouts).

Also on the list (see STATUS.md "Not built yet"): browser-source overlay testing from the top-bar Simulate button, Twitch pages for rewards, polls and predictions, TTS, Stream Deck plugin, an Execute C# code step, and more Streamer.bot sub-actions.

Since then (23 December 2026): the shell is done (rail with five places, tabs, File and Window menus, Ctrl+K, status dots, Activity drawer), and so is the Live control room (scenes, audio, Go live, Record, Just happened with Automate and Fix). The owner wants Cuetra to do everything Streamer.bot does, better, and felt too much was being missed. `docs/PARITY.md` is the answer: every Streamer.bot sub-action (421), trigger area, feature and integration, marked Yes, Part or No, with totals (30 of 421 sub-actions today) and an order of work. Work through it batch by batch and keep its counts true.

## Checklist for every change

1. Make the change, with tests.
2. Run the tests (`tools\build.ps1` on Windows).
3. Scan changed files for em dashes and en dashes.
3a. Run the UI audit when the owner asks, or when a change notably alters the look of more than one page (for a
    one-page fix, check that page directly: add `--ui-audit-page "<part of its title>"`; for the Edit recipe and tab
    Settings dialogs, add `--ui-audit-dialogs`, which opens them for every recipe with tabs, plus every reward editor and New reward). Get it to 0 findings, then look at its screenshots yourself:
    `Cuetra.exe --userdata <scratch folder> --ui-audit <output folder>`. It opens every page in the dark and light
    themes, at 1440x900 and the smallest window, with the Activity drawer open and closed, a tall page checked one screen
    at a time from top to bottom, and each page's right-click menu, and reports text that is hard to read (WCAG contrast), text drawn over other text, text cut off without "...",
    icons that sit off the middle of their label, switch knobs that do not stand out, controls sliced off by
    the cell or panel they sit in, and sideways scroll bars. It also holds every screen to the design rules in
    `DesignRules` (from the art direction and `docs/design/apple-hig`): words on the type scale 12, 13, 14, 16, 24
    (28 and up is display text) and never under 10 px (`TEXT SIZE`, `TINY TEXT`), click targets at least 20 x 20 px
    (`SMALL TARGET`), something that shows keyboard focus (`NO FOCUS RING`), a name on icon-only controls (`NO NAME`),
    and at most one accent button per screen (`TWO PRIMARY`). The report's first lines count findings by kind.
    Older screens still have design-rule findings while the overhaul passes work them down; a screen you add or change
    must not add any.
    A page that opens views inside itself (like a viewer's profile on the Leaderboard) lists them with `IAuditViews`, and the audit checks each one too.
    It writes `report.txt` and a screenshot per page, then quits. The owner's work is judged by a professional designer.
4. Update `docs/STATUS.md` (and `docs/recipes.md` or other docs if behavior changed).
5. Tell the owner in plain words what changed, what to look at, and anything not done.
6. Commit to `rebuild` and push.
