# Cuetra: split the leftover work into sessions

Open a new Cursor Agent chat per session. Paste `CURSOR-PROMPT.md` first (the rules), then paste **one** session block from this file. Cut a branch from `rebuild`. Do not push. Do not start a second session's work in the same chat.

`rebuild` already has Event Feed, in-app updates, Custom WebSockets, MIDI, Voice Control, all 18 Points steps, Run C# method, Save result as, and temporary viewer variables. Do not merge those old feature branches again.

## How to run several chats at once

Start **Wave 1** together. Those six own different projects, so they can land on `rebuild` in any order. Hub files will still conflict: `docs/STATUS.md`, `docs/PARITY.md`, `docs/recipes.md`, `src/Cuetra.Core/Recipes/Catalog.cs`, `src/Cuetra.Core/Recipes/Steps/StepRegistry.cs`, `src/Cuetra.Presentation/Shell.cs`, `src/Cuetra.Desktop/Views/Pages.xaml`. Resolve STATUS by keeping both Last updated entries. Keep PARITY totals true after your own rows.

Do **not** start two sessions that share a non-hub file. The table says who owns what.

Never touch the running Release Cuetra (`src\Cuetra.Desktop\bin\Release\net8.0-windows`, ports 18764 and 18765). Debug only, with `--userdata` on a scratch folder.

## Wave 1: start now (six chats)

| # | Session | Branch | Owns (stay in these) | Avoid |
|---|---|---|---|---|
| 1 | Twitch everyday leftovers | `twitch-everyday-steps` | `src/Cuetra.Twitch`, `TwitchStep.cs` / a new `TwitchPinSteps.cs`, `TwitchStepTests` / new tests | Guest Star, power-ups, viewer groups |
| 2 | YouTube leftover steps | `youtube-leftover-steps` | `src/Cuetra.YouTube`, YouTube step defs, `YouTubeTests` | Kick, Twitch |
| 3 | Kick leftover steps (no webhooks) | `kick-leftover-steps` | `src/Cuetra.Kick`, Kick step defs, `KickTests` | Kick EventSub/webhooks, YouTube |
| 4 | Remove the Simulate page | `remove-simulate-page` | Simulate nav, `SimulateViewModel` page only, Shell rail, Ctrl+K, menus, Pages.xaml Simulate template | Overlay workspace, recipe Simulate button |
| 5 | Viewer stats for scripts and on stream | `viewer-stats-cph-overlay` | `CSharpWorker` CPH, `scripting.md`, overlay JSON/text for a leaderboard | Overlay themes, Variables window |
| 6 | Streamlabs remaining steps | `streamlabs-remaining-steps` | Streamlabs session/requests, `slobs.*` in `ObsStep.cs`, Streamlabs tests | Meld (`meld.*`), OBS Studio extras |

Session 6 and a later Meld session both edit `ObsStep.cs`. Finish Streamlabs and merge it before starting Meld.

## Wave 2: after Wave 1 merges, or owner yes

| # | Session | Wait for | Why |
|---|---|---|---|
| 7 | Twitch Guest Star (12 steps) | Session 1 merged, or run only if 1 is not open | Same fake Helix and Twitch steps |
| 8 | Twitch custom power-ups + suspicious user (10) | Session 1 merged | Same as 7 |
| 9 | Meld remaining steps (10) | Session 6 merged | Shared `ObsStep.cs` |
| 10 | Automatic viewer groups | Session 1 merged | Twitch EventSub plus Groups page |
| 11 | Overlay themes | Session 5 merged | Shared overlay host and `/o/` |
| 12 | Streamer.bot import map for built Twitch/YouTube/Kick steps | Sessions 1 to 3 merged | Import tables only after those steps exist |
| 13 | More CPH methods (next 20 of the ~629 still missing) | Session 5 merged if it adds stats methods | `Inline.cs` is one file |
| 14 | WebSocket server: remaining requests and Streamer.bot event field names | none, but not with 5 if both rewrite the WS host | `docs/websocket.md` |
| 15 | Twitch polls and predictions page | none | New page, Rewards-style |
| 16 | Kick live events (follows, subs, gifts, Kicks, rewards) | owner: public webhook already exists | Kick webhooks need a public URL; Cuetra already has the webhook tunnel |
| 17 | Variables window wiki | owner: yes on a text mockup | Show the mockup in chat, do not build until yes |
| 18 | Mods system | owner: yes on the design | Proof is Vouchers from Gearworks |
| 19 | Stream Deck plugin | later | Elgato, 16 Stream Deck sub-actions |
| 20 | StreamElements / donations / Ko-fi | later | New integrations |
| 21 | Chat viewer card + WebP emotes | later | Chat window only |

Core Streamer.bot sub-actions are almost done (84 Yes, 2 Part, 2 No). The two No items have empty Streamer.bot docs (MIDI Sysex, Set Voice Control Command). Do not spend a session on those unless the docs fill in.

## Owner only (remind, do not do)

- Register the Google app and Kick app (`docs/platform-apps.md`).
- Publish the first GitHub release and try a real in-app update.
- Listen to Vary pitch and Vary speed on real sounds.
- Approve mods and the node view.
- Check OBS, Streamlabs Desktop and Meld against real installs.

---

## Shared rules for every session paste

Copy this with the session block:

```
You are one session on Cuetra. Read AGENTS.md, docs/HANDOFF.md, docs/STATUS.md, docs/PARITY.md, then the files for THIS session only.

Branch from rebuild, one feature, name below. Commit only files you change. Do not push. Do not merge other people's branches. Do not start another session's list.

Never touch the running Release Cuetra. Debug with --userdata on a scratch folder. PowerShell cd breaks on [1] in the path: use Set-Location -LiteralPath or Git Bash. tools/build.ps1 must pass.

Every new step: Catalog.Places, {x} variables on every setting, Activity errors that name the setting, tests against a local fake over a real socket, docs/recipes.md, PARITY line and totals, STATUS Last updated (prepend New:, keep older text as Before that). Zero em dashes and en dashes.

If STATUS.md or PARITY.md conflict on merge, keep both entries. Hub files everyone touches: STATUS, PARITY, recipes.md, Catalog.cs, StepRegistry.cs, Shell.cs, Pages.xaml.
```

---

## Session 1: Twitch everyday leftovers

**Branch:** `twitch-everyday-steps`

Streamer.bot still has these as No in PARITY. Build them as real steps, fake-tested:

- Chat: Get Pinned Chat Message, Unpin Chat Message, Update Pinned Message Duration
- Clips: Get Clip Download Urls
- Sub Counter: Get Count, Set Count
- Subscribers: Get Latest Subscriber
- User: Add Present User

Put new kinds in `Catalog.Places`. Prefer a new step file if `TwitchStep.cs` is already huge. Extend the existing fake Helix in tests the way `TwitchStepTests` does. Map Streamer.bot names in the importer if the export names are already in `StreamerBotNames.tsv`; if they are not, leave import for session 12 and say so.

Do not build Guest Star, custom power-ups, or Configure Rewards. Do not add a polls page.

Done when: a recipe can get the latest sub, pin duration, clip URLs, sub count, and mark someone present, each with a test, PARITY Yes, recipes.md lines.

---

## Session 2: YouTube leftover steps

**Branch:** `youtube-leftover-steps`

PARITY YouTube No: Create Poll, End Poll, Add Broadcaster Information, Add User To Group, Remove User From Group, User In Group. "Set Title and Description" is two existing steps; do not add a combined step.

User group steps should reuse `group.add` / `group.remove` / `group.if` if those already work for a YouTube viewer on the run. If they only work for Twitch, teach them YouTube channel ids without copying Twitch code into Core.

Broadcaster info: channel id, title, name, into variables, like `twitch.broadcaster`.

Polls: only what YouTube's public Data API allows. Fake YouTube in `YouTubeTests`. If live polls need a quota the owner does not have yet, still fake-test the step and say so.

Do not register the Google app. Do not build Kick.

---

## Session 3: Kick leftover steps (API only)

**Branch:** `kick-leftover-steps`

PARITY Kick No that do not need webhooks: Chat Reply, User (Add Broadcaster Information, Add Random Users, Get User Info for Target), User Groups (Add, Remove, User In Group).

Rewards (13) only if Kick's official API can change them with the current sign-in scopes. If Kick has no public reward API, leave rewards as No and write that in PARITY; do not fake a UI that does nothing.

Do not build follows, subs, gifts, Kicks, or reward **events** (those are webhooks: session 16). Do not paste Kick app IDs.

---

## Session 4: Remove the Simulate page

**Branch:** `remove-simulate-page`

Remove the standalone Simulate **page**: left bar, Ctrl+K item, File/Window menus, `NavNode`, Pages.xaml template for that page.

Keep simulation working: recipe editor Simulate button and scenarios, right-click Simulate on a trigger, Chat window Simulate as a viewer and Simulate chat, AI `simulate_recipe`.

If the page has a control nowhere else (scenario list editor, "Update leaderboards and stats live"), move that into the recipe Simulate popup or ask in one short question before dropping it.

Tests: navigation no longer lists Simulate as a page; HelpTopics; any Simulate page tests become editor/chat tests. STATUS: take Simulate out of the rail list.

Do not change Overlay Workspace test buttons. Do not remove `RecipeRuntime` simulation.

---

## Session 5: Viewer stats for scripts and on stream

**Branch:** `viewer-stats-cph-overlay`

Leaderboard and `viewer.stats` / `viewer.top` already exist. Add:

1. CPH methods (Streamer.bot public names if they exist, else Cuetra names documented in scripting.md) so C# and Python can read the same stats those steps set. Add to `CphMethods` and `CSharpWorker.CphMethods` (a test keeps those lists in step). Tests in `CphScriptTests` through the real C# runner.
2. A leaderboard on stream, every angle: a built-in browser source, a text file for OBS Text, live JSON plus `cuetra.js` events, and the existing recipe steps. Optional, off until picked. No random extras.

Do not rebuild the Leaderboard page. Do not build overlay themes (session 11). Do not invent a second stats store.

---

## Session 6: Streamlabs Desktop remaining steps

**Branch:** `streamlabs-remaining-steps`

PARITY Streamlabs No (11): Set State of a Random Filter, Hide Group's Sources, Set Random Group Source Visible, Get Current Scene, Set Scene Filter State, Flip Source, Hide Source's Filters, Rotate Source, Set Browser Source URL, Set GDI Text, Set Source Filter State.

Same pattern as the existing `slobs.*` steps: talk to the real Streamlabs protocol through `StreamlabsSession`, fake-tested over the local fake (pipe or Remote Control, whatever `StreamlabsPipeTests` already uses). `{x}` on every setting. Variables for get-scene.

Do not add `meld.*` steps. Do not require a real Streamlabs install.

---

## Session 7: Twitch Guest Star (Wave 2)

**Branch:** `twitch-guest-star`

The 12 Guest Star sub-actions in PARITY. Helix Guest Star API, fake-tested. New file `TwitchGuestStarSteps.cs` so you do not fight session 1. Permissions: if sign-in needs new scopes, say to sign in again, the way charity did.

---

## Session 8: Twitch power-ups and suspicious (Wave 2)

**Branch:** `twitch-powerups-suspicious`

Custom Power-Ups (8) and Add/Remove Suspicious Status (2). Fake Helix. New step file. Skip Configure Rewards / Update (the Rewards page already edits by hand).

---

## Session 9: Meld remaining steps (Wave 2)

**Branch:** `meld-remaining-steps`

PARITY Meld No (10): Get Current Scene, Get Status, Record Clip, Take Screenshot, Take Vertical Screenshot, Set Effect Enabled State, Set Browser Layer URL, Set Media Layer Source, Set Text, Set Layer Track Muted State.

Fake Meld (`MeldTests`). Do not start until session 6 is merged if both would edit `ObsStep.cs`; or put Meld-only defs in a new `MeldSteps.cs`.

---

## Session 10: Automatic viewer groups (Wave 2)

**Branch:** `auto-viewer-groups`

Viewer Groups page: rules that add (follow, sub at a tier, VIP, mod, cheered at least N bits, watch time, points, a variable, a custom trigger or step) and rules that remove (unfollowed, sub ended and not resubbed after N days, lost VIP or mod, not seen for N days). Live Twitch EventSub plus a periodic Helix check of followers and subscribers. Show who was added or removed, when and why. Triggers on add and remove. One-click presets: Followers, Subscribers, VIPs, Mods. Fake Twitch tests.

Do not start while session 1 still has an open Twitch fake rewrite.

---

## Session 11: Overlay themes (Wave 2)

**Branch:** `overlay-themes`

Replace a built-in browser source (for example `/chat`) with a theme folder the user designed. Build on `/o/` serving `UserData/Overlays`, `cuetra.js`, and `/chat.json`. Theme picker per built-in source, import and export. Wait until session 5 has merged if it adds leaderboard overlay files in the same host.

---

## Session 12: Streamer.bot import maps (Wave 2)

**Branch:** `streamerbot-import-maps`

Map Streamer.bot sub-action type names to the Cuetra steps that already exist (Twitch, YouTube, Kick, Points, MIDI, and so on). Today those imports become turned-off notes. Need a sample export or the public type names in `StreamerBotNames.tsv` only. Never decompile Streamer.bot.

---

## Session 17: Variables window mockup only (can run any time)

**Branch:** none until the mockup is approved.

Do not write code. Paste a short text mockup of the Variables window: tabs or filters (global, per viewer, recent run variables, built-in catalog wiki), search, ? explanations, what you can edit. Reuse the step editor Variables panel and existing trigger/step help. Stop and wait for yes.

---

## Session 18: Mods (blocked)

Do not start until the owner says yes on the design. When they do: `docs/mods.md`, `UserData/Mods`, one worker process per mod, Vouchers and Discounts from Gearworks as the proof. Ask before writing any folder named Mods.

---

## Merge order when several chats finish

1. Sessions 4, 2, 3, 5, 1, 6 (any order among 2, 3, 4, 5; 1 before 7/8/10; 6 before 9).
2. `git merge refs/heads/<branch>` on `rebuild`, `tools/build.ps1`, keep both STATUS entries.
3. Ask before push.
