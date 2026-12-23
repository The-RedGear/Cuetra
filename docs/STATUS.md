# Status

Windows tests now close Cuetra before reopening saved recipe sorting, category icons and folder colors.

The only status document for Cuetra. Updated in the same change as the code. "Works" means it runs end to end and has tests.

Last updated: 23 December 2026. Streamlabs Desktop and Meld Studio now fire all their triggers live and have scene, source or layer, audio and output steps.

OBS WebSocket v5: all nine catalogue triggers including generic and vendor events. Steps control scenes, sources, mute, filters, recording and streaming. Simulation sends no commands. Tested against a local socket server, not a live OBS installation. See obs.md.

Queues supports creating and editing queues and changing blocking mode. Run History offers Variables when queued and Variables after execution. Recipes include 18 text, math, random and variable steps. See recipes.md. Tests: QueueEditorTests, RunHistoryTests, UtilityTests.

## Works

Command triggers can allow or deny users and groups. Broadcasters bypass these checks. Use `%counter%` and `%userCounter%` for command and viewer counts. Each can persist across restarts. Simulated previews leave live counters alone.

Viewers: double-click a viewer or choose Open profile to see balances, groups and variables. Notes and custom fields are stored by platform and viewer ID in UserData/ViewerProfiles.

Play Sound and Stop Sound use local audio files on Windows. Volume and waiting for playback are optional. Simulation is silent. Audible playback needs a manual check.

Platforms > Streamlabs Desktop: local pipe with reconnect. All 7 Streamlabs Desktop triggers fire live: connected, disconnected, scene changed, recording and streaming started and stopped (a stream that drops and reconnects does not fire Started again). Steps switch scenes, show, hide or toggle sources, mute and unmute audio, and start, stop or toggle recording and streaming (start and stop do nothing if it is already in that state). Platforms > Meld Studio: local WebChannel with reconnect, following Meld's published WebChannelAPI.md. All 8 Meld triggers fire live: connected, disconnected, scene changed (with old scene), recording and streaming started and stopped, and Meld Studio Event for every change (`%meld.event%`, `%meld.value%`). Steps switch scenes, show, hide or toggle layers, mute, unmute or toggle audio tracks, and toggle recording and streaming. StreamlabsPipeTests and MeldTests run against local fakes of each app, not the installed applications.

Services > Browser alerts provides a local browser source URL and test button. Use overlay.alert in recipes. Key Press triggers register Windows shortcuts. Covered by OverlayTests and HotkeyTests. Physical shortcut activation still needs a Windows check.

Platforms > OBS Studio and Settings share one OBS connection. Window > Platforms and connections opens the platform chooser instead of going straight to Twitch. Covered by PresentationTests.

Queues: use Pause all queues or Resume all queues above the list or by right-clicking a queue. Running recipes continue and Always Run still works. Tested in EditorDialogTests.

| Area | Details | Tests |
|---|---|---|
| Event envelope | `ShowEvent` with actor, roles, channel, text, data, simulated flag | all runtime tests |
| Event bus | Isolated subscribers: one failing handler is logged and the rest still run | `EventBusTests` |
| Recipes on disk | One JSON file per group in UserData/Recipes (`ungrouped.json` for the rest), comments and trailing commas allowed, validated on load, problems reported as file > id, duplicate ids rejected. Saving never drops a neighbour that failed to load. Old one-recipe files are folded into their group on load, originals kept in Backups/Converted | `RecipeStoreTests`, `GroupFileTests` |
| Editing in the app | Triggers and steps edited on the Recipes page: search-to-add boxes and right-click Add menus by category, double-click or Edit to open a form for each kind, enable/disable, move up/down, duplicate, delete (asks when a step has steps inside), empty Then/Else/Group placeholders you add into. Step and trigger catalog covers every built-in step (a test checks) | `CatalogTests`, `StepEditingTests` |
| Simulate button | Above the triggers. Runs the recipe in a scenario: as many as you like, edited in a popup, each with trigger, viewer, roles, message and variables; turn on/off, reorder, fire picked, in order or at random. Fully simulated unless "Update leaderboards and stats live" is on in the popup. Right-click a trigger to simulate it as it is, or to fire one simulated event so every recipe on it runs together | `SimulateTests`, `StepEditingTests` |
| Resizable Recipes page | Drag the list/detail split, the triggers/steps split and the Trigger and Queue column edges; sizes are saved in UserData/ui-layout.json. Double-click a recipe, trigger or step to edit it | manual |
| Triggers | Command editor and matching: Basic or Regex, Start, Exact or Anywhere, optional case sensitivity and aliases. Defaults: Basic, Start, case insensitive. Event (source + type), role filter (broadcaster always passes), text filter, bot list | `RuntimeTests`, `StepEditingTests` |
| Trigger catalogue | 449 entries from docs/streamerbot-triggers.md: 10 built in, 127 additional live events and 312 simulation only. Search or use Add > area > group. Entries list variables, simulate with sample values, match by source and type, and import by trigger number. | `AllTriggersTests`, `StreamerBotImportTests`, `ObsTests` |
| Twitch from chat | Cheers (bits), announcements, gift bombs, gift and Prime upgrades, pay it forward, bits badge tiers, watch streaks, shared chat subs and gifts, slow, follower, emote, sub and unique mode on/off/changed, bans, timeouts, cleared chat, deleted messages, chat connected and disconnected (you and the bot), pyramids | `TwitchChatTriggerTests` (real socket against a local fake Twitch) |
| Twitch EventSub | WebSocket session with welcome, keepalive watchdog, Twitch's reconnect message and backoff; subscribes to 45 event types the streamer's sign-in allows and says which permissions an older sign-in lacks. Follows, reward redemptions and updates, automatic rewards, stream online and offline, title and category, ads, goals, hype trains (with level up), polls, predictions, charity, shoutouts, mods, VIPs, shield mode, outgoing raids, unban requests, warnings, suspicious users, AutoMod, unbans, shared chat sessions, plus the viewer count every minute | `EventSubTests` (local fake EventSub socket and Helix) |
| Cuetra's own triggers | Cuetra Started, global variable created, updated and deleted, viewer variable updated (with a guard so a recipe changing its own variable cannot loop forever), viewer group added, removed, viewer added and removed, command on cooldown | `CuetraTriggerTests` |
| Cooldowns | Global and per viewer, mods bypass by default, skip reason in Activity | `RuntimeTests` |
| Queues | Blocking (one at a time, in order) and parallel. Configured in `_queues.json` | `RuntimeTests` |
| Steps outline | Like Streamer.bot: an If / else shows True result (n) and False result (n) lines that hold their steps; If / else, Group and result lines fold like folders. Step names are on a neutral chip on the panel color | `PresentationTests`, `StepEditingTests` |
| Steps | `chat.send` (with reply), `log`, `wait`, `set`, `if`/`else`, `group`, `stop`, `run`, `points.add`, `points.remove`, `points.spend`, `points.get`, `points.top`, `global.set`, `global.add`, `viewer.set`, `viewer.add` | `RuntimeTests`, `ShowHostTests`, `VariableTests` |
| Variables | Run variables (`%user%`, `%message%`, `%input0%` and more, see recipes.md), global variables (`%global.name%`, shared, remembered across restarts unless turned off) and viewer variables (`%viewer.name%`, one per viewer, saved). Unset globals are empty; unknown names stay visible and are warned about. Saved in UserData/Variables; a broken file is reported and left alone | `TemplateTests`, `VariableTests` |
| Variables window | Top bar > Variables: what variables are with a worked example, the three kinds and how long each lives, a "try it" box that renders any text, editable tables for global and per-viewer values with right-click (copy, change, remember, delete), and the built-in list | `VariablesPageTests` |
| Categories and folders | Recipes are sorted into categories (tag icon, saved as `group` in the files) with folders inside (folder icon in a folder color). New > Folder, or right-click a category, recipe or empty space; pick the category or type a new one. Move a folder with its recipes by dragging it onto a category or right-click > Move to category; saved as `folder` on the recipe and in `_groups.json`. Right-click a category or folder > Icon and color: the same icon library (with import) and color picker as Edit recipe, with Default to go back; a folder keeps its look when it moves | `FolderTests`, `OrderingTests`, `LookTests` |
| Toolbars and menus | Recipes toolbar is New (recipe, category, folder) and Tools (sort by, reverse, collapse and expand all, reload, open folder or file) drop-downs plus a filter that shrinks. Top bar has File (save, reload, import, export, User Data) and Window (Chat, Activity, Variables, Simulate, connections) menus, plus Save (Ctrl+S) and Simulate | `OrderingTests` |
| Small windows | The recipe list gives way so the triggers and steps always keep their room; the Trigger and Queue columns shrink before the name and On switch; saved sizes come back when there is room | `OrderingTests` |
| Drag to reorder | Six-dot handle at the left of each row, invisible until hovered. The press is caught by the list, so it works in the Triggers table and on header rows too. Drag recipes into any order, into another group or onto a folder; drag folders within a group or onto another group (their recipes go along); drag groups; drag triggers; drag steps onto a True result or False result line or into a Group (never into themselves). A line or box shows where it lands, the list scrolls at the edges. Your order is saved in the group files and survives restarts | `OrderingTests` |
| Sorting | Recipes list sort: Your order (default, the order you drag), Name, Number of triggers, Trigger type, Queue, On / off, with a direction arrow. Sorting by name also sorts groups and folders. Sorting only changes the view; dragging is off while sorted or filtered. Remembered in ui-layout.json | `OrderingTests` |
| Recipe groups and menus | Recipes list grouped under collapsible header bars (state saved in `_groups.json`), icons and colors per recipe, right-click on recipes (add, edit, duplicate, delete to Backups/Deleted, test, open file, copy id, group, queue, enabled, log skips, add to export, collapse/expand all) and on groups (add here, rename, color, delete, turn all on/off, export) | `RecipeGroupTests`, `RecipeMenuTests` |
| Edit recipe dialog | Icon and color tile, name and enabled on one aligned line; color presets, custom color picker (hue, saturation, brightness) and hex side by side; group, queue, icon picker, color swatches or hex, cooldowns, and the options Always Run, Random, Concurrent, Exclude from History, mods skip cooldown, log skips. Bad input is explained and nothing is saved. Triggers and steps are still edited in the file | `RecipeMenuTests`, `EditorDialogTests` |
| Recipe options | Always Run (runs while its queue is paused), Random (one step at random), Concurrent (all steps at once, each with its own variables), Exclude from History. Also in the right-click menu | `RecipeOptionTests`, `EditorDialogTests` |
| Queue pause | Right-click a queue to pause or resume it. Waiting runs are held in order and released on resume; closing Cuetra with a paused queue cancels them cleanly | `RecipeOptionTests`, `EditorDialogTests` |
| Imported icons | One box: an icones.js.org icon code or link (fetched from the Iconify API), pasted SVG, or Browse for an .svg file; paths, circles, ellipses, rects, lines, polylines, polygons, groups, transforms, fill and stroke are read, nothing else; saved in UserData/Icons; broken files are reported and skipped; delete with right-click; exported recipes carry their icons | `IconLibraryTests`, `EditorDialogTests` |
| Right-click elsewhere | Timers, Commands, Run History, Activity, Chat, Viewers, Currencies, User Data rows and Twitch account cards | `RecipeMenuTests` |
| First Words | A service on its own page (Services > First Words): on/off, which platforms, ignore bots, and rules per viewer group checked top to bottom (fire, skip, optional greeting said straight away). `chat.first` carries the matched group. Spoken list with reset and forget; simulated chat keeps its own list. Saved in UserData/Services | `FirstWordsTests`, `FirstWordsServiceTests` |
| Viewer Groups | Viewers > Viewer Groups: automatic groups (Broadcaster, Moderators, VIPs, Subscribers, Everyone) plus your own groups with members added by login; right-click a viewer to add them to a group. Saved in UserData/Groups | `ViewerGroupTests` |
| Points | Multi-currency, append-only ledger replayed at startup, race-safe spend, leaderboard, torn-line recovery | `PointsTests` |
| Activity | Ring buffer for the UI plus daily JSONL files in UserData/Logs, grouped by run id | throughout |
| Simulate | Fake chat through real recipes. Sends and point changes are marked simulated and touch nothing real | `RuntimeTests`, `ShowHostTests` |
| Storage | Backups include Variables and Icons. Atomic writes, readable UserData folders with `_README.txt`, DPAPI-encrypted secrets on Windows | `StorageTests` |
| Twitch chat | IRC over WebSocket, anonymous read-only or signed in, PING/PONG, RECONNECT, backoff, auth failure stops retrying, replies, rate limit, self echo, `/me` | `IrcParsingTests`, `TwitchConnectionTests` (real socket against a local fake server) |
| Twitch events | Sub, resub, gift sub, raid (with viewer count) from USERNOTICE; a notice without a message is no longer mistaken for chat text | `IrcParsingTests` |
| Twitch sign-in | OAuth device code flow, token validate and refresh. Needs the built-in Client ID set once in `TwitchApp.cs` (see twitch-setup.md); until then it asks for one under Advanced | not covered: needs live Twitch |
| Desktop view models | Collapsible sidebar with hub pages, Home, Viewers, Recipes (list, triggers, step outline, enable, Test, edit file), Queues, Run History, Commands, Twitch, Timers, Currencies, Chat (simulate), Activity, Settings (theme, restore starter recipes), About | `PresentationTests` |
| Desktop app (WPF) | Top bar, collapsible sidebar ordered like Streamer.bot (Home, Recipes & Queues, Commands, Platforms, Services, Viewers), dense tables with row lines, settings rows, dark title bar, dark and light themes, Poppins font built in, dark menus and drop-downs, a short fade and slide between pages | manual only, see below |
| Accent color | Settings > Accent color: presets or any hex code; buttons, highlights, selection and hover colors all follow it, and text on accent is black or white by brightness. Icons on colored tiles are black or white by the tile's brightness, not the theme. Saved in UserData/preferences.json | `AppearanceTests` |
| Timers | Countdowns (with repeat) and stopwatches, Timers page with live display, `timer.start` / `timer.pause` / `timer.reset` steps, timer trigger | `TimerTests`, `TimerRecipeTests`, `PresentationTests` |
| Run History and Queues | Every run with state, duration, viewer, error; pending, running, completed and failed per queue | `RunHistoryTests`, `PresentationTests` |
| Timer schedules | Fire at a time of day on chosen days, DST-safe, stay on after restart | `ScheduleTests` |
| Reload everything | Top-bar Reload re-reads recipes, queues, timers, currencies and Twitch settings without restarting; a broken file never wipes what is loaded | `ReloadTests` |
| Save and backups | Top-bar Save writes unsaved page edits and zips your show (no secrets, no logs) into Backups/Manual, keeping 20 | `PackageTests`, `ToolPagesTests` |
| Import and export | `.cuetra` files or `CUETRA1:` text, preview with New / Replaces / Skipped, backup before import, invalid recipes skipped and reported | `PackageTests`, `ToolPagesTests` |
| Streamer.bot import | Paste an export string or open an export or actions.json. Actions, commands and queues that map are converted (see recipes.md); everything else becomes a turned-off note step naming the original sub-action or trigger and its settings, and the Import page lists every difference per recipe | `StreamerBotImportTests` |
| Simulate page | Fire chat, sub, resub, gift sub, raid or timer events with any viewer and roles; see which recipes ran, skipped (and why) and what they did; simulated or for real | `ToolPagesTests` |
| User Data page | Browse every UserData folder in the app with previews; ledgers and logs newest first; backups list their contents; secrets never shown. Opened from Settings > User Data | `ToolPagesTests` |
| Console | Live Activity, events and raw Twitch traffic (tokens hidden), plus commands (help, sim, say, run, reload, timer, top, status) | `ConsoleCommandTests`, `ToolPagesTests` |
| Twitch accounts | One sign-in connects your own channel; optional bot account sends recipe messages, with a copyable sign-in link; bot messages never trigger recipes. Account cards show picture, display name and Partner/Affiliate from Helix (a failed profile fetch is reported and never blocks sign-in) | `TwitchAccountsTests` (real sockets against a local fake Twitch), `TwitchProfileTests` |
| Chat and Activity windows | Open in their own windows; Activity is a feed with icons, kinds and problem highlighting | `PresentationTests` |
| Headless runner | Same commands as the Console, plus `login`, `loginbot`, `logout` | manual |

## Needs a first manual check on Windows

The WPF project (`src/Cuetra.Desktop`) is built without a Windows machine on the authoring side, so every XAML change needs a look on Windows. The view models behind it are tested. Check: every sidebar page opens, groups fold and unfold, the sidebar collapses, tables scroll, timers count live, and both themes look right. New in this change: text is Poppins everywhere except the Console; right-click menus open (with submenus for Group and Queue); Edit recipe and other dialogs open centered and close with Enter or Esc; changing the accent color in Settings recolors buttons, toggles, selection and the sidebar right away; pages fade in when you switch; the Simulate scenarios popup, the First Words and Viewer Groups pages, and folders in the Recipes list look right; the Import page shows the Streamer.bot notes column; the six-dot handles fade in on hover and dragging shows the drop line, including from a category header and in the Triggers table; New and Tools open their menus; File and Window open from the top bar; at the smallest window size nothing overlaps on the Recipes page; folders show in their folder color, and picked icons and colors show on category and folder lines; If / else results fold; Recipes group headers fold; the Variables window opens; Twitch account cards show the avatar after sign-in; imported SVG icons draw crisply in the picker, the Edit recipe tile and the Recipes list; double-clicking a recipe, trigger or step opens its editor; the drag handles resize and the sizes come back after a restart; the "search to add" lists drop down over the tables and Esc closes them.

Twitch sign-in and EventSub have not been run against live Twitch yet (both are tested against local fakes of Twitch). To verify: set a Client ID, press Sign in, approve the code, and send `!hello` in your channel.

## Not built yet

In rough priority order. Each becomes a slice when it is started, not before.

1. YouTube, Kick, Streamlabs, StreamElements, Elgato and remaining triggers in docs/streamerbot-triggers.md. Twitch still missing: whispers, guest star, custom power ups, emote add-ons (BTTV, 7TV), untimeouts, blocked terms, upcoming ads, present viewers. Twitch pages for rewards, polls and predictions.
2. Verify OBS Studio, Streamlabs Desktop and Meld Studio against real installations (all three are tested against local fakes only). Expand the remaining controls: OBS media and transitions, Streamlabs replay buffer, Meld effects, gain, monitoring, staged scenes and commands like screenshot and clip.
3. Add browser source testing to top-bar Simulate.
4. Verify viewer profiles with live platform accounts.
5. Rewards with the Twitch Channel Points or internal currency toggle.
6. Voice (TTS), Stream Deck plugin.
7. YouTube and Kick chat.
8. Execute C# code step.
9. Remaining Streamer.bot sub-actions, including additional OBS operations, files and C#.

Everything else in the original plan (Audience Portal, browser extension, Cloud Relay, multi-PC agents, TikTok, mod marketplace) is deliberately out of scope until the items above work.
