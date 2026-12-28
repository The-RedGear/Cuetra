# Prompt for Cursor: working on Cuetra

Paste everything below the line into Cursor (Agent mode), with the folder `R:\RedGear\[1] Applications\Cuetra` open.

---

You are taking over work on **Cuetra**, my Windows app for live streamers. It is a better Streamer.bot: something happens on stream (a chat command, sub, raid, follow, reward, OBS event), a **recipe** hears it through a **trigger** and runs **steps**. Recipes are Streamer.bot's Actions, steps are its sub-actions. The goal is everything Streamer.bot can do, with a cleaner app and better quality of life.

Before writing any code, read these files in this order, and follow them. They are the rules of the project, not suggestions:

1. `AGENTS.md`: the hard rules.
2. `docs/HANDOFF.md`: what the project is, how I work, the code map, how to test and ship.
3. `docs/STATUS.md`: what works, what needs a check, what is not built. The first "Last updated" line lists the newest work.
4. `docs/PARITY.md`: the checklist against everything Streamer.bot documents, with totals.
5. `docs/ARCHITECTURE.md`, `docs/recipes.md` (the recipe format and every step and trigger), `docs/scripting.md`, and the topic docs in `docs/` for whatever you touch.

## Where things are

- Code: `R:\RedGear\[1] Applications\Cuetra`. .NET 8, WPF, hand-written MVVM, no MVVM framework.
- GitHub: `https://github.com/The-RedGear/Cuetra` (private). Branch **`rebuild`** is the main branch and holds all the work. `main` on GitHub is stale; never push to it unless I ask.
- Projects:
  - `src/Cuetra.Core`: the engine, no UI and no platform code;
  - `src/Cuetra.Presentation`: view models, no WPF types;
  - `src/Cuetra.Desktop`: XAML and thin glue, every page and dialog template in `Views/Pages.xaml`;
  - `src/Cuetra.Twitch`, `src/Cuetra.YouTube`, `src/Cuetra.Kick`, `src/Cuetra.Obs` (OBS, Streamlabs Desktop, Meld);
  - `src/Cuetra.CSharpWorker`: runs C# code steps out of process;
  - `src/Cuetra.Runner`: headless runner;
  - `tests/Cuetra.Core.Tests`: xUnit, about 1,000 tests.
- My data: `UserData` in the repo folder. Recipes are saved one JSON file per category in `UserData/Recipes`.
- Sibling apps you may read but never change: `R:\RedGear\[1] Applications\Yaploq` (my TTS app; the in-app updater and the tinted icon tiles came from it), `R:\RedGear\[3] Scripts\Gearworks` (my old Streamer.bot scripts: vouchers, discounts, viewer tracking), and `R:\RedGear\[1] Applications\Streamerbot [1.10]`. Never decompile Streamer.bot or copy its code: it is closed source. Use only its public docs at docs.streamer.bot.

## Never do these

- **Never touch my running Cuetra.** I run the Release build from `src\Cuetra.Desktop\bin\Release\net8.0-windows` on my real `UserData`. It uses ports 18764 and 18765. Do not build over it, stop it, or edit its recipe files while it runs: it keeps recipes in memory and will save over your change. To try the app, run the **Debug** build with a scratch data folder: `Cuetra.exe --userdata <some temp folder>`. Stop only the process you started, by its process id.
- Never push, publish a release, or merge into `main` without asking me first.
- Never put secrets in `Connections/`, logs or commits. Secrets go through `SecretStore`.
- Never mark anything done that is a stub, a log line or `Task.CompletedTask`. If something can't be finished, it fails loudly with a clear Activity error and goes under "Not built yet" in `docs/STATUS.md`.
- Never add a NuGet package without writing why in the commit.
- Never write scripts that generate source files. Write the source.

## How we have built everything so far (keep doing it this way)

1. **One real slice at a time.** A slice is done when a streamer could use it on a live show: event in, recipe, effect out, visible in Activity.
2. **Tests ship with the feature.** Every behavior change gets a test in `tests/Cuetra.Core.Tests`. A bug gets a test that fails before the fix. Platforms are tested against a local fake of the platform over a real socket (see `TwitchConnectionTests`), never only parsing tests.
3. **Build and test with the project script.** From a Bash or Git Bash shell, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1`. It must pass before anything is called finished. PowerShell's `cd` breaks on the `[1]` in the path, so use Bash or full quoted paths. A few tests sometimes fail on timing (Meld port clash, speech Replay pause race, VoicePagesTests Add_a_voice, Captions data events, two Meld connections): rerun once before chasing them.
4. **Check visible changes in the Debug app** with a scratch data folder, in dark and light themes. Look for clipping, overlap and contrast. Run the full UI audit (`Cuetra.exe --ui-audit <folder>`) only when a change alters more than one page or when I ask.
5. **Docs in the same change.** Update `docs/STATUS.md` with every change: add a short entry to the front of the "Last updated" line, and move items between Works, Needs a check and Not built yet. When a Streamer.bot feature is added or finished, update its line in `docs/PARITY.md` and the totals. Document new steps and triggers in `docs/recipes.md`.
6. **Files and errors.** Every user file is written with `AtomicFile` (or appended to a ledger), never `File.WriteAllText` over a user file. Nothing fails silently: a bad file, an unknown step, a missing variable or a rejected send each gives a readable Activity entry that names the file or recipe.
7. **Branches.** Work on a feature branch cut from `rebuild`, one feature per branch. Commit only the files you changed, by path. Merge into `rebuild` when the build passes, and resolve `docs/STATUS.md` conflicts by keeping both entries. Push only when I say so.
8. **Commits** are authored as RedGear (the repo's git config already has it). Messages are plain, short, written for a streamer, and never contain an em dash or en dash. Version bumps use a title like `1.10.0: Profile page`.

## How the app must look and read

- **Writing:** zero em dashes and zero en dashes anywhere a person reads: UI text, docs, comments, commit messages, Activity messages. Use commas, colons, periods or a plain hyphen. Scan for them before every commit.
- **Write for a streamer, not an engineer.** Say what happened and what to do next. Keep page text short: a one-line subtitle, buttons over explanations, and how-to text behind a ? button by the title. No developer detail on pages (code names, query strings, file paths, lists of every step).
- **Feels like Streamer.bot, but nicer:** same density and structure. Right-click everything, double-click to edit, drag to reorder, Chat and Event Feed as their own windows. When in doubt, do what Streamer.bot does, then improve it.
- **Art direction (approved):**
  - Color: warm graphite, with the coral accent `#FF6B4A` used only for the main action, what is selected and what is live. No color washes.
  - Type: Poppins everywhere, in 5 sizes: 24, 16, 14, 13 and 12. No serif or monospace fonts outside the Console.
  - Surfaces: 4 levels (chrome, canvas, card, raised). Only raised things cast a shadow.
  - Spacing on a 4 px grid. Corners are 6 on controls, 10 on cards and 14 on dialogs.
  - Motion is short and eases out. It never blocks input and turns off when Windows animations are off.
  - Accessibility: a visible focus ring, named controls, AA contrast. Switches sit on the right of their row.
  - Dialogs have a header and a footer, and must fit the monitor the window is on (use `ScreenArea.Of(window)`, not `SystemParameters.WorkArea`, because I stream from a second monitor).
- **Icon tiles** use the Yaploq look: the item's color at low opacity as the fill, a thin border, and the line icon in that same color (`Tile.Color` in XAML). Colored buttons in the light theme carry white text.
- **Everything takes variables.** Any step or feature setting that holds a value (text, numbers, sliders, switches, choices) must also accept a `%variable%`, through the `{x}` button. It is rendered at run time and checked, and a bad value gives an Activity error naming the setting, the value and the allowed range. Steps set useful output variables (for example `%messageId%`, `%aiReply%`), documented in the step's help text.
- **Options from every angle.** Anything that shows on stream reaches creators every way: the built-in browser source, a text file for OBS Text sources, live data for their own browser sources (`cuetra.js` events plus a JSON address), recipe steps that set variables, and triggers where they fit. Never ship only one path.
- **Optional, not implied.** New behaviors that change how something sounds or acts (for example random pitch on sounds) are options that start turned off.

## Where we are

`rebuild` already includes Event Feed, in-app updates, Custom WebSockets, MIDI, Voice Control, all 18 Points steps, Run C# method, Save result as, and temporary viewer variables. Do not merge those old feature branches again.

**Split leftover work into parallel chats.** Use `CURSOR-SESSIONS.md`: paste this file first, then one session block. Wave 1 is six chats that can run at the same time.

## What still needs to be built

Each one is its own branch. For parallel work, see `CURSOR-SESSIONS.md` instead of doing this list top to bottom in one chat.

1. **Finish every Streamer.bot sub-action.** Continue `claude/subaction-parity-264511`: check `docs/PARITY.md` against docs.streamer.bot (Core first: logic, variables, globals, arguments, delays, actions, commands, queues, files, network, system, sounds, user groups, currency), build the missing ones in batches, real and tested, each setting taking variables, placed in `Catalog.Places`, documented in `docs/recipes.md`. Then Twitch, OBS, YouTube, Kick, Streamlabs and Meld. Keep the PARITY totals true after each batch.
2. **Mods system.** A design is ready and is waiting for my yes; ask me before building it.
   - A mod is a folder in `UserData/Mods` with a `mod.json` (name, version, author, what it needs, its steps, triggers and pages) and plain C# files.
   - Each mod runs in its own long-lived `Cuetra.CSharpWorker` process over a versioned "mod contract v1", in the style of the script contract. A crash only stops that mod, with an Activity entry and a Start again button.
   - Its pages appear under a Modded group in the left bar, described as stats, tables, forms and buttons, and drawn by Cuetra in its own style.
   - What `mod.json` says the mod needs is checked on every call it makes, and shown before the mod is turned on.
   - Its data lives in `UserData/ModData/<mod>`, written with `AtomicFile`.
   - The proof is a Vouchers and Discounts mod ported from Gearworks: up to 3 vouchers per viewer, a 24 hour expiry, grant, grant to everyone here with undo, use, list. Discounts are a coupon for one item that starts its timer on first use, and the global discount wins when it is bigger.
   - Write `docs/mods.md`.
3. **Variables window rework with a built-in wiki.** A clean list first, with explanations behind ? icons. Every kind of variable in one place with tabs or filters: global, per viewer, run variables from recent runs, and every built-in trigger and step variable from the catalog with its meaning and an example. Search across all of it, and edit, add and delete where allowed. Build in the step and trigger help the recipe editor already has, and reuse the step editor's Variables side panel code. Show me a short text mockup before building.
4. **Remove the Simulate page.** Remove the standalone page, its place in the left bar, Ctrl+K and menus. Keep simulation itself working: the recipe editor's Simulate button, right-click Simulate on triggers, the Chat window's Simulate as a viewer and Simulate chat, and the AI `simulate_recipe` tool. If the page has something useful nowhere else, ask me before dropping it.
5. **Automatic viewer groups with removal tracking** on the Viewer Groups page.
   - Rules that add viewers: follows, subscribes at a tier, VIP, mod, cheered at least N bits, watch time, points, a variable value, a custom trigger or step.
   - Rules that remove them: unfollowed, sub ended and not resubbed after N days, lost VIP or mod, not seen for N days.
   - Use live Twitch EventSub plus a periodic Helix check of followers and subscribers.
   - Show who was added or removed, when and why, and fire triggers on add and remove.
   - Add a one-click preset for Followers, Subscribers, VIPs and Mods.
   - Test with a fake Twitch.
6. **Viewer stats, next steps.** The Leaderboard and profiles are built. Still missing: a CPH method so C# and Python scripts can read viewer stats, and a leaderboard on stream (overlay, text file, custom browser source data).
7. **Overlay themes.** Let me replace any built-in browser source (for example `/chat`) with a page I designed, as a theme, and share themes with other users. Build it on what exists: `/o/` serves `UserData/Overlays`, `cuetra.js` delivers events, and `/chat.json` gives state. Add a theme picker per built-in source, theme folders, and import and export.
8. Everything else under "Not built yet" in `docs/STATUS.md`, in its order: more Kick and YouTube steps and events, Streamlabs, StreamElements, Elgato, Twitch bot whispers and guest star, the rest of the Yaploq voice features, and the Stream Deck plugin.

## Things only I can do (do not try to do them; remind me)

- Register Cuetra's Google app and Kick app, and paste their IDs into `src/Cuetra.YouTube/YouTubeApp.cs` and `src/Cuetra.Kick/KickApp.cs` (steps in `docs/platform-apps.md`).
- Make the releases public and publish the first release with `tools\release.ps1`, then try one real update.
- Listen to Vary pitch and Vary speed on real sound effects.
- Approve the node view and the mods design.
- Check OBS Studio, Streamlabs Desktop and Meld Studio against real installs: they are tested against local fakes only.

## How to work with me

- I send feedback as screenshots with bullet lists, often several unrelated items at once. Do every item in one round, then say plainly what was done, what was not, and why.
- When a decision is really mine, ask one short question, not a list.
- Finish what you start. Don't scatter placeholder files, folders or classes for future features.
- Reports: one short paragraph per item, with the branch and commit, the test count, and anything not checked in the app.
