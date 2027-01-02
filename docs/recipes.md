# Recipe format

For example, with `{"kind":"command","command":"!hello","aliases":["!hi"],"location":"anywhere"}`, typing `hey !HI @Sam now` gives `%command%` = `!HI`, `%rawInput%` = `@Sam now`, `%inputCount%` = `2`, `%input0%` = `@Sam` and `%targetUser%` = `Sam`. Only text after the match supplies arguments. `%message%` keeps the original chat line. For Regex, the whole matched text is the command, including anything consumed by the pattern.

## Global Windows shortcuts

In Recipes, add Cuetra > Inputs > Key Press. Type a shortcut such as `Ctrl+Shift+B`, then save. Combine Ctrl, Alt or Shift with one letter, digit or F1-F11. Avoid shortcuts you need in other apps. While Cuetra Desktop runs, Windows reserves enabled shortcuts even when another app has focus. Only registered shortcuts are received, without keyboard logging or keyboard hooks.

Example trigger: `{"kind":"event","source":"cuetra","type":"inputs.key-press","gesture":"Ctrl+Shift+B"}`. Use `%hotkey%`, `%key%`, `%modifier%`, `%hasCtrl%`, `%hasAlt%` or `%hasShift%` in steps. No viewer is attached. Recipes can share a shortcut. Disable all its triggers or close Cuetra to release it. If Activity reports a conflict, edit the shortcut and save again.


## Browser alerts

Open Services > Browser alerts. Copy the URL into an OBS Browser Source on this computer and click Test alert in Cuetra. Check the URL again if port 18764 was busy at startup. Only local reads are supported.

Use `overlay.alert` with a `message` argument. The newest message replaces the previous one for five seconds. Text is literal, not HTML. Simulate on Recipes, and a quick action on a simulated chat line, show the alert. A simulated event such as a follow only logs it.

For anything more, like a wheel, a vote bar or a scoreboard, make your own page in UserData/Overlays and send it events with `overlay.send`. See [overlays.md](overlays.md).

## Calculations and text for one run

Set `into` to a run variable name without percent signs. For example, use `random.integer` with `min` 1, `max` 6 and `into` roll, then send `You rolled %roll%!`. Both limits count. Inputs accept templates.

* `text.upper`, `text.lower`, `text.trim`, `text.length` take `text`. `text.replace` also takes `find` and optional `replacement`. Matches are case-sensitive. Omit replacement to delete matches.
* `math.add`, `math.subtract`, `math.multiply`, `math.divide`, `math.mod` (remainder), `math.min`, `math.max` take `left` and `right`. Use a decimal point. `math.abs` and `math.round` take `value`. Halfway values round away from zero.
* `variable.append` adds `value` to the end of `into`. `variable.increment` adds `amount` (negative to subtract), starting at zero if empty. `variable.default` saves `value` unless blank, then saves `fallback`.

In a Random recipe, give each enabled top-level step a positive whole number `weight` (default 1). A step with weight 3 is three times as likely to run as one with weight 1. Disabled steps are skipped.

You build recipes in the app: pick one on the Recipes page, then add triggers and steps with the search boxes ("Search to add trigger...", "Search to add step...") or by right-clicking. The results list shows the action name. When two actions share a name, the group is in parentheses, or the area when the group is shared too. Typing an area or group still finds the action. The results list closes when you click anywhere else, even if the box still has the words you typed. Click the box again to see the matches. The Add step menu goes area, then group, then step, like Twitch > Moderation > Timeout viewer; it opens with its own search box (Enter adds the first match) and your most recent steps. While you type, that search list stays on the side it opened, even when the matches shrink to none. The Add trigger menu works the same way: search, recent triggers, then area and group. Double-click a recipe, trigger or step to edit it. This page describes the files underneath, for people who like to read or write them by hand.

In the app, recipes are sorted into **categories** (the files call them groups, `"group"`). They are saved **one file per category** in `UserData/Recipes`: `points.json` holds every recipe in the Points category with all its triggers and steps, and `ungrouped.json` holds the ones without a category.

```jsonc
{
  "group": "Points",
  "recipes": [
    { "id": "coins", "name": "Check your Cog Coins", ... },
    { "id": "hydrate", "name": "Buy a hydrate reminder", ... }
  ]
}
```

You can add or edit files while Cuetra is open: press **Reload** in the top bar. A file holding one recipe object (the older layout) still works: on Reload it is folded into its category's file, and the original is kept in `Converted` in the Backups folder. Comments (`//`) and trailing commas are allowed. Problems are listed on the Recipes page and in Activity as `file > recipe id`, and a recipe with a problem stays in its file untouched while the others load. **Open file** beside a problem opens the file to fix.

A recipe file from the first version of Cuetra (capitalized names like `"Steps"`, and triggers with a `"Source"` and `"Type"` but no `"Kind"`) cannot run in this version. Cuetra moves it to `Old recipes` in the Backups folder, unchanged, and Activity says where it went. To use it again, build it as a new recipe in the app.

Changing a recipe in the app rewrites its category's file, which drops any `//` comments in it.

Right-click a recipe, a folder or a category header for everything you can do with it. Above the list, **New** adds a recipe, a category or a folder, and **Tools** has sorting, collapse and expand all, and the files underneath.

**Order.** Hover the left edge of any row to see the six-dot handle, then drag it. Recipes go in any order, into another category, or onto a folder; folders and categories move the same way, and so do triggers and steps on the right. The order you make is saved in the category files. **Tools > Sort by** shows the recipes by name, number of triggers, trigger type, queue or on/off instead, without changing the files; pick **Your order** to drag again. Add makes a new recipe that starts turned off; Duplicate makes a turned-off copy; Delete keeps a copy in `Deleted` in the Backups folder.

## Sorting viewers into groups

Your own groups (Viewers > Viewer Groups) can be filled by recipes. Some ideas: a Sub trigger with **Add viewer to group** puts every new sub in Supporters; a command `!regular bob` for mods with Viewer set to `%input0%`; a Chat message trigger with **Add to viewer variable** counting messages, then an **If / else** on `%value%` at least 100 and **Add viewer to group** Regulars. **If viewer is in group** then lets any recipe treat those viewers differently. Role groups (Broadcaster, Moderators, VIPs, Subscribers, Everyone) fill themselves, so recipes can check them but not change them. Your own groups can fill themselves too: press **Rules...** on the group, no recipe needed. A viewer a recipe adds or removes counts as moved by hand, so the rules leave them alone.

## Watch time and your own drops

Viewers > Watch time counts how long each viewer has been in your chat, this stream and all time. Once a minute, everyone present gets the minute: anyone on Twitch's viewer list (it needs the streamer sign-in from this version, so sign in again once) and anyone who chatted in the last 10 minutes (you can change that). It counts only while you are live, unless you turn **Only while live** off. You, your bot, the bot list and the names under **Never count** never get time. A gap longer than two minutes (a sleeping PC) counts two minutes. It is saved in `UserData/Services/watchtime.json`; a file that cannot be read is left as it is and nothing counts until it is fixed.

For a drops system, add the **Watch time reached** trigger (Core > Watch time) with **at** set to a milestone like `10h`, and give the reward in its steps. It fires once per viewer per milestone: taking time away and earning it back does not fire it again, but **Reset watch time** for all time does. **Watch time reached this stream** works the same per stream, like `2h` today. Both carry `%milestone%` (like `10h`), `%milestoneSeconds%`, the `%watchTime...%` variables below, and the viewer as `%user%`, `%userName%` and `%userId%`. Several milestones are several triggers, so 1h, 5h and 10h can each give something different.

**If watch time is at least** is the if / else for a command: `!drop` with **at least** set to `10h`, or `%input0%`, or a viewer variable. A new stream starts This stream at zero when Twitch reports a new start time, or after 30 minutes offline when it gives none.

## Achievements

Viewers > Leaderboard > Achievements holds goals built from what the Leaderboard counts: any of its numbers (messages, words, commands, rewards, bits, subs, raids, points earned, days active, a currency balance, watch time in hours) or the uses of one command, reward or recipe, like `!hydrate`. Each achievement counts all time, or each day, each week (from Monday) or each month in your time zone, and can pay a reward in one currency. Balances and watch time are kept all time only, so those goals are all time.

When a viewer reaches a goal, the unlock is saved in `UserData/Services/achievements-unlocked.json`, the reward is added through the points ledger as "Achievement: <name>", Activity says so, and the **Achievement unlocked** trigger (Core > Leaderboard) fires with `%achievement%`, `%user%`, `%reward%` (like `500 Cog Coins`), `%rewardAmount%`, `%rewardCurrency%`, `%achievementGoal%`, `%achievementPeriod%`, `%achievementValue%` and `%achievementTarget%`. A viewer unlocks an all-time achievement once, and a daily, weekly or monthly one once in each day, week or month. Cuetra checks a few seconds after something changes, and once a minute anyway. You (the broadcaster) never unlock your own. The achievements are in `UserData/Services/achievements.json`.

## When a run fails

A recipe whose last run failed gets a red dot in the list. Hover it to see when, which step and why. Open the recipe and that step is outlined in red with **Failed here**. In Activity, the error has **Show step**: it opens the recipe at that step, even when the step is folded inside an If / else or a Group. When a recipe run from another recipe fails, the inner recipe is the one marked, because that is where the fix goes.

The mark goes away when the recipe next runs cleanly, when you edit that step, or from **Clear failed mark** in the recipe's right-click menu. If you changed the recipe since and that place now holds a different step, Show step tells you instead of marking the wrong one. Marks are kept until you close Cuetra.

## Simulate

The **Simulate** button above the triggers fires the selected recipe in a made-up situation. Right-click a recipe for **Simulate**, or right-click a trigger for **Simulate this trigger**. Steps that stay on this PC really run: overlays, sounds, speech, Windows notifications, and OBS, Meld and Streamlabs steps that do not start or stop a stream or recording, including Switch scene, sources, mute, filters, text, media and screenshots. Chat is not posted. Points, variables, timers and other saved show data stay as they are, unless **Update leaderboards and stats live** is on in the scenarios popup. Simulate never starts or ends a stream, and never starts or stops recording. A raw OBS request that could put you live stays a note. Twitch, YouTube, Kick, Discord, the web, files and keys stay simulated. If OBS is not connected, Switch scene fails and Activity names the recipe and says to connect OBS Studio. A quick action you click on a simulated line, viewer or event in chat never changes points or variables, whatever this is set to. Chat is never posted either way.

**Simulate chat** (the Simulate switch at the top of the Chat window, or in the OBS dock) plays lines from your saved chat so you can try your quick actions. On those lines a quick action really does what stays on this PC, and tells you the rest in chat:

| Steps | What happens |
| --- | --- |
| Overlays, credits, votes, sounds, voices, Windows notifications, scenes and sources in OBS, Meld and Streamlabs Desktop | They really happen |
| Starting or stopping a stream or recording, and a raw OBS request that could put you live | Left out, with a note |
| Send message | Shows in chat as a simulated line |
| Twitch, YouTube, Kick, Discord, web, AI, files, keys, MIDI, Stream Deck | Nothing is sent. A note in chat says what it would have done |
| Points, goals, variables, groups, scores, lists, timers and other saved data | Nothing changes. A note in chat says what it would have done |
| Run C#, Run Python and Run JavaScript | Left out, with a note |

Turning it off takes the simulated lines away and stops what those quick actions started. It turns itself off when you go live.

Press the pencil next to Simulate to set up **scenarios**: as many as you like, each with a trigger (command, chat message, sub, raid and so on), who the viewer is, their roles, what they type (for example `!so bob`, which fills `%input0%`) and extra variables like `viewers = 42`. Turn scenarios on or off, move them up and down, and pick how the button fires:

| Mode | What Simulate does |
|---|---|
| Fire the one picked | Runs the scenario chosen in the drop-down |
| Go in order | Runs the next turned-on scenario each press, from the top, then starts over |
| Pick at random | Runs a turned-on scenario at random |

Right-click any trigger for **Simulate this trigger** (runs this recipe as if the trigger fired, in its current form) and **Simulate everything on this trigger** (fires one simulated event, so every recipe that listens for it runs at the same time, the way it would live).

Scenarios are saved in the recipe as `scenarios` and `simulateMode` (`selected`, `inOrder` or `random`).

## One recipe

Icons: `bolt`, `chat`, `wave`, `coin`, `shop`, `star`, `trophy`, `heart`, `users`, `user`, `timer`, `clock`, `calendar`, `bell`, `mail`, `music`, `volume`, `camera`, `video`, `game`, `shield`, `flag`, `pin`, `link`, `globe`, `search`, `lock`, `home`, `play`, `pause`, `stop`, `refresh`, `code`, `settings`. Other names show as `bolt`.

To add your own icon: Edit recipe > **Import icon**. Type the icon's code from [icones.js.org](https://icones.js.org/) (like `mdi:cog`, or paste the page link) and press Add, or press **Browse** to pick an `.svg` file on your PC. Pasting SVG code into the same box also works. Every imported icon joins the one icon list for all recipes. It is saved as `UserData/Icons/<name>.svg` and recipes use it as `"icon": "custom:<name>"` (for example `custom:mdi-cog`). Icons are drawn in one color. Exported recipes take their imported icons with them.

### Options

| Option | What it does |
|---|---|
| `alwaysRun` | Runs even when its queue is paused (right-click a queue on the Queues page to pause it). On a paused blocking queue it skips the line |
| `random` | Runs one of its top-level steps, picked at random. Activity says which |
| `concurrent` | Starts all top-level steps at the same time. Each step gets its own copy of the variables, so a value set in one step is not seen by the others |
| `excludeFromHistory` | Its runs are left out of Run History and the queue counts. Activity still shows them |
| `trackOnLeaderboards` | Its runs count toward the Leaderboard's recipe stats: Recipes ran, Commands, top recipe and top command, uses of one command or recipe, the /leaderboard overlay, leaderboard.txt, Get viewer stats, Top viewers by a stat and the CPH stats methods. Off for new recipes, starter recipes and every recipe file without the setting, so a recipe that runs for everyone (like Earn Cog Coins for chatting) does not crowd the board. Runs are recorded either way, so turning it on later counts its past runs too. Right-click several selected recipes (Ctrl or Shift click) > **Track on leaderboards** to set many at once |

Right-click a recipe, a category or a folder > **Icon and color...** to give it its own icon (any built-in or imported one) and color, with a live preview; **Clear** goes back to none. New recipes have no icon and no color until you pick one, and the `icon` and `color` fields are left out of their files. Categories are listed in `UserData/Recipes/_groups.json` (name, icon, color, collapsed, and folders with their own name, icon, color and collapsed). A category named in a recipe but missing there still shows up.

### Recipe types

A normal recipe runs its steps every time. The other types list their states, cases, cues, cards or goals down the left of the Steps panel, each with a line saying what it does (a card's chance, a case's values, a variant's rule, a cue's time), and each run picks whose steps run. Switch, hold and momentary have only On and Off, so they get a toggle above the steps instead. In a narrow window the list folds into a dropdown above the steps. Pick the type in Edit recipe, or from the arrow beside New (point at a type's ? to see what it does). Simulate and Test move a practice state, never the real one: simulating a switch plays On, then Off, and Test on or Test off always runs that side's steps. Types that keep something between runs show it as a pill in the Recipes list (on or off, the stage, Running, cards left, the count): click it to flip, move on, stop, draw or add, and its steps run for real.

| Type | States | What a trigger does |
|---|---|---|
| `switch` | On and Off | Flip (usual), Turn on or Turn off. Turning on while already on runs nothing |
| `cycle` | Two or more, named, in order. Add with + and right-click one in the list to rename, move or delete | Next (usual, wraps round), Back, or Go to a state |
| `hold` | On and Off | Turn on (usual). It turns itself off after `holdSeconds` and runs the Off steps. `holdAgain` says what turning it on again does: `restart` the time, `addTime`, or `ignore` |
| `momentary` | On and Off | For things that start and end. Adding a start trigger like Hype Train Starts also adds its end trigger, set to Turn off |
| `counter` | One or more goals, each at a number (`at`), or every change when it has none | Add (usual), Take away or Reset to 0, by `countBy` (Edit recipe > Count by: a number like 1 or 0.5, or a variable like `%bits%`). Each run runs the every-change goals, then each goal the count passed on the way up, lowest first; going down runs no goals, so coming back up reaches them again. `countResets` (Start again at 0 after the last goal) starts over once the highest goal is reached. Sets `%count%`, `%previousCount%`, `%amount%`, `%goal%`, `%nextGoal%` and `%goalsReached%`. The count is saved; the pill shows it with the next goal, and clicking it adds for real. A new counter starts with a goal at 10 |
| `deck` | One or more cards | Draw a card (usual) or Shuffle the deck (puts every card back, draws nothing). `draw` (Edit recipe > Draw) is `shuffle`, no repeats until every card is drawn and then it shuffles itself, or `random`, any card each time. A card's `weight` (right-click the card > Settings, 1 to 1000) makes it come up more often. Sets `%card%`, `%cardNumber%` and `%cardsLeft%`. What has been drawn is saved, so a restart does not bring cards back. The pill shows the cards still in the deck out of all of them, like `4 of 5` (once every card is drawn it shows the deck as full, since the next draw shuffles them back in), or the last card for `random`; click it to draw for real. Drawn cards are dimmed in the list until the shuffle |
| `timeline` | One or more cues, each at a time (`at`, seconds after the start, 0 to 3600) | Start (usual) or Stop. Cues run in time order; right-click a cue > Settings for its time, and the list keeps that order. Starting it while it runs starts it again from the top; Stop ends it before its next cue (a cue already running finishes). Sets `%cue%`, `%cueNumber%` and `%elapsed%`. While it runs the list shows a green Running pill: click it to stop. It can run longer than the usual run limit, by its last cue's time, but it holds its queue while it runs, so give long timelines a queue of their own |
| `router` | One or more cases | No Does. Each run renders `routeOn` (Edit recipe > Route on, like `%rewardName%`; `%input0%` when new) and runs the first case that takes the value. A case takes its own name, or the values in `match` (right-click the case > Settings): a list like `hydrate, drink water`, a number range like `1-5`, or `*` for anything. No match: nothing runs and Activity says which value. Sets `%route%`, `%case%` and `%caseNumber%`. A router remembers nothing, so it has no pill and no Only works in |
| `variants` | Base, then one or more variants | No Does. Base holds the steps. Each variant has its own rule in Variant settings (+ for a new one, the gear or a double-click on it in the list for the shown one): **Look at** (`watch`, any variable or text with variables, like `%artist%` or `%userName%`), **Compare** (`how`: `is`, the default, `is not`, `contains`, `starts with` or `ends with`) and **Values** (`match`, separated by commas; with `is`, ranges like `1-5` and `*` work like a router case; empty means the variant's name). Capitals do not matter. Each run checks the variants left to right and the first that matches runs the Base steps with its changed settings; no match runs Base as it is. Activity says which, or what each variant saw. **Delete variant** is in Variant settings and on its right-click menu in the list. Pick a variant in the list and open a step to change its settings for that variant only: the list shows "Changed here", and right-click > Back to Base undoes it. Adding, moving or deleting steps while any variant is picked changes Base for every variant, and deleting a step drops its changes. Code steps are the same in every variant. Sets `%route%` (the value the matching variant looked at), `%variant%` (Base when none matched) and `%variantNumber%` (0 for Base). Remembers nothing |
| `stages` | Two or more named stages, like Intro, Game, Outro | Next (usual), Back, or Go to a stage. Right-click a stage > Settings to make it move on by itself after some seconds (`afterSeconds`), to the next stage or the one you pick (`then`) |

Right-click a trigger > **Does** to change what it does, and > **Only works in** to make it work only while the recipe is in some states (`onlyIn`, names separated by commas). The Triggers table shows both in the Does column, like "Next, only in Game". A trigger used in another state is skipped, and Activity says why when the recipe logs skips. In the file, each state is `{ "name": "On", "steps": [...] }` under `states`, and a trigger's `does` is `flip`, `on`, `off`, `next`, `previous` or a state's name (empty means the usual one). The state lives in `UserData/Services/recipe-states.json`, so it lasts after a restart; a Hold that was on when Cuetra closed turns off at its time, or straight away if that time has passed.

**Turning one off.** Cases, variants (not Base), cards, cues and goals each have an on and off switch in the list, and Turn off on their right-click menu. An off one is skipped when the recipe picks by itself: a router tries the next case, a variants recipe the next variant, a deck never draws it and leaves it out of its count, a timeline skips the cue and a counter skips the goal. Test, and a trigger or Set state that names it, still run it. In the file it is `"off": true`. Stages, cycles and the on and off kinds have no switch, since they move through every state.

**The States window.** The window button above the list opens the recipe's states in their own window, handy for long lists or a small main window. Every row has its switch and buttons for Settings, Move up, Move down and Delete, and the picked one's steps show beside it. It follows whichever recipe you pick on the Recipes page, and changes save straight away.

**Core > Test trigger.** Like Streamer.bot's test trigger: it never fires by itself and holds arguments, a Name and a Value each, like `rawInput` = `Mowbrizzle_`. Add one per case you want to try, then right-click it > **Simulate this trigger**, or **Run this test for real**. Each argument becomes a variable in the run. A `user`, `userName` or `rawInput` with a single word in it is also who the run is from, so `%user%` and Get profile image follow it. In the file: `{ "kind": "event", "source": "cuetra", "type": "core.test", "testArgs": { "rawInput": "Mowbrizzle_" } }`.

In a variants file, Base is the first state and keeps the steps. A variant has no steps, only `changes`: step id, then setting name, then the value it uses instead. A step gets an `id` the first time a variant changes it, and keeps it when it moves; copied and pasted steps get none. A change to a step that is no longer on Base is skipped with a warning naming the variant. Files from 0.1.0-alpha.51 kept one `routeOn` on the recipe; each variant takes it over as its `watch` when the file loads.

```jsonc
"states": [
  { "name": "Base", "steps": [ { "id": "a1b2c3d4", "kind": "chat.header.show", "args": { "text": "Now playing %song%", "animation": "slide in" } } ] },
  { "name": "Daft Punk", "watch": "%artist%", "how": "contains", "match": "daft punk, justice", "changes": { "a1b2c3d4": { "animation": "pop", "bounce": "true" } } }
]
```

Runs set `%state%`, `%stateNumber%` (1 for the first), `%previousState%`, and `%isOn%` for the on/off types. A Hold that turned itself off also sets `%holdEnded%`, and a stage that moved on by itself sets `%movedOn%`. A stage's time is saved too: if it should have moved on while Cuetra was closed, it moves on when Cuetra starts. **Test on**, **Test off** or **Test <state>** over the Steps runs that state's steps simulated, without changing the saved state. From other recipes, use the On and off steps **Set state** and **If state**; Run recipe on a recipe with states does what its triggers usually do. Turning a cycle into a switch, or a recipe with states back into a normal one, is refused while steps would be lost: move or delete them first.

### Node view

The Steps panel has two views of the same recipe: **List** and **Nodes**. Each recipe remembers its view; Settings > Open recipes in the node view picks it for recipes you never switched. In Nodes, triggers start on the left and wires show the order steps run in. An If / else has a True, a False and an After dot; a group is a box with its steps inside. Drag a box to move it. Drag from a dot onto a box to make that step run from there, which moves it in the recipe just like dragging it in the list. Drop a box on a group to put it inside. Double-click a box to edit it, right-click it for the usual menu. Drag the background to pan, use the mouse wheel to zoom, and press Fit to see everything.

A box you moved keeps its place, saved on the step or trigger as display only. It never changes how the recipe runs. A step inside a group counts from the group's corner. Right-click a box > **Put back in line**, or the canvas > **Tidy up**, to lay boxes out again.

```jsonc
{ "kind": "chat.send", "args": { "text": "Thanks %user%!" }, "node": { "x": 284, "y": 191 } }
```

### Folders

A category can have folders, for recipes you want close at hand but out of the way, or just kept together. Press **New > Folder** above the list (or right-click a category header, a recipe or empty space), name it and pick its category; typing a new category name makes the category too. Drag recipes onto the folder, or right-click a recipe > **Folder** to move it in or out. Move a whole folder with its recipes by dragging it onto another category, or right-click it > **Move to category**. Folders fold like categories. A recipe's folder is saved as `"folder": "Name"`; a folder named in a recipe but missing from `_groups.json` still shows up.

Timers, Commands and Queues use the same list: category bars and folders that fold, rename, recolor, delete and drag the same way. Their categories and folders are kept in `UserData/Timers/_groups.json`, `UserData/Recipes/_command-groups.json` and `UserData/Recipes/_queue-groups.json`, in the same shape as `_groups.json`. A timer saves its `group` and `folder` in `timers.json`, a command on its trigger (`"group"`, `"folder"`), and a queue in `_queues.json`.

```jsonc
{
  "id": "hydrate",                    // letters, digits, - and _
  "name": "Buy a hydrate reminder",
  "enabled": true,
  "queue": "default",                 // see Queues
  "triggers": [
    { "kind": "command", "command": "!hydrate", "aliases": ["!water"] }
  ],
  "cooldown": { "globalSeconds": 120, "userSeconds": 0, "modsBypass": true },
  "steps": [
    { "kind": "points.spend", "args": { "currency": "cogCoins", "amount": 50 } },
    {
      "kind": "if",
      "args": { "left": "%spent%", "op": "isTrue" },
      "then": [ { "kind": "chat.send", "args": { "text": "%user% spent 50 Cog Coins: drink some water!" } } ],
      "else": [ { "kind": "chat.send", "args": { "text": "You need 50, you have %balance%.", "reply": true } } ]
    }
  ],
  "group": "Points",                  // optional, the category it is listed under
  "icon": "heart",                    // optional, display only (names below)
  "color": "#3BA7FF",                 // optional, display only
  "logSkips": true,                   // false for recipes that fire on every message
  "alwaysRun": false,                 // run even while its queue is paused
  "random": false,                    // run one top-level step, picked at random
  "concurrent": false,                // start all top-level steps at once
  "excludeFromHistory": false,        // keep its runs out of Run History
  "trackOnLeaderboards": false,       // count its runs on the Leaderboard (off if left out)
  "folder": "Mods",                   // optional, a folder inside the category
  "simulateMode": "selected",         // selected, inOrder or random
  "scenarios": [ { "name": "Mod says hi", "enabled": true, "trigger": "command", "user": "ModMan", "roles": [ "moderator" ], "message": "!hello" } ]
}
```

## Triggers

| Field | Meaning |
|---|---|
| `kind` | `command`, `event` or `timer` |
| `enabled` | Default true. A turned-off trigger is kept but never fires |
| `command`, `aliases` | Try the command first, then aliases in list order. All use the same settings. In Basic mode a command may be a phrase with spaces, like `buy followers` |
| `mode` | `basic` (default): one literal word. `regex`: a .NET pattern per entry, up to 512 characters each. In the editor, separate Basic aliases with spaces or commas and Regex aliases with new lines. Invalid patterns block saving. Empty matches and timeouts (50 ms per match attempt) do not fire. |
| `location` | `start` (default): first whole word for Basic, anchored prefix for Regex. `exact`: entire trimmed message. `anywhere`: substring anywhere in the trimmed message. |
| `caseSensitive` | `false` by default. Set `true` to distinguish `!Hi` from `!hi`. |
| `usesCommand` | Shares a command made in another recipe: that command's `options.id`. The recipe runs whenever that command runs, with its words, cooldown, who can use it and counters. Leave out `command` when this is set. It still works while the recipe that made the command is turned off. |
| `source` | Platform, for example `twitch`, or several separated by commas, like `twitch,kick`. Empty or `*` means any |
| `name` | Command triggers, display only: a name for the Commands page, like `Spam bot catcher` |
| `cooldown` | Any trigger: `globalSeconds`, `userSeconds` and `modsBypass` (default true) for this trigger alone, on top of the recipe's cooldown. Kept apart per command, and per trigger for the others, so a Follow alert can wait 30 seconds while the recipe's other triggers do not. A run needs both to be ready, and a skip uses up neither |
| `onlyLive` | Default false. True: the trigger only fires while a platform says you are live. A simulated event while offline writes why it was skipped to Activity |
| `amount`, `atLeast`, `atMost` | Only fire when a number the trigger gives is in range: `amount` names the variable (`bits`, `viewers`, `months`, `tipAmount` and so on; empty is `amount`), `atLeast` and `atMost` are numbers. "1,500" and "$5.00" read as numbers |
| `firstTime` | `stream`: only each viewer's first time this stream. `ever`: only their first time ever. Kept in `Services/trigger-filters.json`; simulated events never use one up |
| `chance` | 1 to 99: fire only this percent of the time |
| `everyNth` | 2 or more: fire only on every Nth match, like every 10th follow. The count survives a restart |
| `fromTime`, `toTime` | Local times on a 24 hour clock, like `18:00` and `2:00`. A `toTime` before `fromTime` runs past midnight |
| `days` | Only on these days: `Monday` to `Sunday` |
| `tiers` | Sub triggers: only these tiers, `1`, `2`, `3` or `prime` |
| `onlyViewers`, `skipViewers` | Only, or never, these viewers by name |
| `skipSelf` | Never from your own account |
| `followersOnly` | Only viewers Cuetra saw follow you |
| `minWatchMinutes`, `watchScope` | Only viewers who watched this long; `stream` counts this stream, empty is all time |
| `minPoints`, `currency` | Only viewers with this many points (empty currency is your first one) |
| `varName`, `varCompare`, `varValue` | Only when a variable `is`, `is not`, `contains`, is `at least` or `at most` a value. The value takes %variables% |
| `scenes` | Only while OBS is on one of these scenes |
| `minViewers`, `maxViewers` | Only while your live viewer count is in this range |
| `liveMinutes`, `liveMode` | `within`: only in the first so many minutes of the stream. `after`: only after them |
| `maxPerStream`, `maxPerViewer` | At most so many times a stream, in all and for each viewer (offline, since Cuetra started) |
| `fromDate`, `toDate` | Only between these dates each year, `12-01` to `12-31` |
| `skipWords` | Never when the message has one of these whole words, comma separated |
| `skipDuringAds` | Never while a Twitch ad runs |
| `inGroups`, `skipGroups` | Only viewers in one of these viewer groups, and never viewers in these |
| `notWhile` | The block list: not while one of these is going. `recipe:<id>` (that recipe runs or waits its turn on a queue), `category:<name>` (a recipe in that category does), `any` (any other recipe does) or `alert` (the built-in alert overlay shows). Simulated runs only hold back simulated events, and real runs real ones |
| `notWhileWait` | `true`: a held back trigger waits and runs when nothing on its list is going, in the order they came, at most 10 minutes and 20 waiting for each recipe. `false` or left out: it is skipped. Either way Activity says what held it back |
| `group`, `icon`, `color` | Command triggers, display only: the group, icon (a built-in name or `custom:name`) and `#RRGGBB` color the command has on the Commands page. Set them by right-clicking the command there |
| `type` | Event triggers: `chat.message`, `chat.first` (a viewer's first message this session), `spam.caught` (the spam filter caught a message), `watchtime.reached` and `watchtime.stream-reached` (with `at`, see Watch time above), `sub`, `resub`, `subgift`, `raid`, `*`, or any type in docs/streamerbot-triggers.md, like `channel.follow` with source `twitch` |
| `timer` | Timer triggers: the timer id (shown on the Timers page), or `*` for any timer. Fires when a countdown reaches zero |
| `timer` and `at` on `goals.*` | Goal triggers: `timer` is the goal's id, empty or `*` for any. `at` is the percentage for `goals.milestone`, like `50`. See Goals below |
| `reward` | `rewards.redeemed` triggers: the reward's id from Rewards, or the title of a reward made on Twitch's own page. Empty or `*` means any reward |
| `roles` | Only fire for viewers with one of these: `broadcaster`, `moderator`, `vip`, `subscriber`. The broadcaster always passes |
| `textContains` | Only fire when the message contains this text |
| `gif` | `chat.message` and `chat.first`: `with` fires only for messages with a GIF, `without` only for ones without. Empty is any |
| `ignoreBots` | Default true. Skips Nightbot, StreamElements and the logins in `Connections/twitch.json` `botLogins` |

A recipe with no triggers is allowed. It runs from the Simulate button or from another recipe's `run` step.

`file-folder-watcher.changed`, `.created`, `.deleted` and `.renamed` (source `cuetra`) come from the watchers on Recipes > Watchers, and `file-io.file-tail.changed` from its file tails, once per new line. Put a watcher's or tail's name in `eventName` to listen to that one; empty or `*` is any. Changed carries `%watcherName%`, `%watcherFolder%`, `%watcherFilter%`, `%fullPath%`, `%fileName%`, `%fileSize%`, `%changeType%`, and when the watcher reads the file `%fileText%`, `%lineCount%`, `%empty%`, `%line0%` and on (the first line is 0) and `%lineEscaped0%` and on. A watcher set to read JSON adds each value by its path, like `%score%` or `%player.name%`, with `%changedValues%` and `%changedCount%`; with Only values that changed, values that stayed the same are left out. Renamed adds `%oldFullPath%` and `%oldFilename%`. File Tail Changed carries `%line%`, `%filePath%`, `%fileName%` and `%watcherName%`.

`processes.process-started` and `processes.process-stopped` (source `cuetra`) come from the Programs on Recipes > Watchers while the process watcher runs. Put a program in `eventName`, like `obs64.exe` or `obs64`, to listen to that one; empty or `*` is any program on the list. Both carry `%name%` (obs64), `%executable%` (obs64.exe), `%path%` (its folder), `%fullPath%`, `%processId%`, `%parentProcessId%` and `%watcherName%` (the name on the list). Programs already running when the watcher starts do not fire.

`voice-control.command` and `voice-control.dictation` (source `cuetra`) come from Controls > Voice control with `%spokenCommand%` (the phrase), `%spokenText%`, `%spokenTextConfidence%` (0 to 1), `%spokenTextConfidencePercent%`, `%spokenTextInput%` (what followed a Start phrase) and `%altPhraseText0%`, `%altPhraseConfidence0%`, `%altPhraseConfidencePercent0%` and up for what else it may have been. Command also has `%voiceCommandName%`; put a command's name in `eventName` to listen to that one.

`stream-deck.connected`, `stream-deck.disconnected` and `stream-deck.info` (source `elgato`) come from the Stream Deck plugin on Controls > Stream Deck, with `%streamDeckClient%` and `%streamDeckFrom%`. Info also carries `%streamDeckInfo%`. See [stream-deck.md](stream-deck.md).

`midi.message` (source `cuetra`) comes from the MIDI inputs on Controls > MIDI with Streamer.bot's variables: `%name%` (your name for the device), `%deviceName%`, `%commandCode%` (like `NoteOn`), `%commandCodeNum%`, `%channel%` (1 to 16), `%rawMessage%`, `%timestamp%`, and for notes `%noteName%`, `%noteNumber%`, `%velocity%`, `%velocityNormal%`, for controllers `%controllerName%`, `%controllerNumber%`, `%value%`, `%valueNormal%`. Put a device's name in `eventName` to listen to that one.

`websocket.custom-server.connection-opened`, `.connection-closed` and `.message` (source `cuetra`) come from your servers on Dev tools > Custom WebSockets, with `%wsServerName%` and `%wsSessionId%`; Message adds `%data%` (also as `%message%`). `websocket.client.websocket-client-opened`, `-closed` and `-message` come from your clients, with `%wsClientName%`; Message adds `%message%`. Put a server's or client's name in `eventName` to listen to that one.

`chat.first` comes from the First Words service (Services > First Words), which decides per platform and per viewer group who gets it. The event carries `%firstWordsGroup%`, the group whose rule matched.

`spam.caught` comes from the spam filter (Moderation > Spam filter) after it has dealt with a message. The message itself never reaches `chat.message` or commands. The event carries `%spamRule%` (the rule's name), `%spamMatch%` (what it caught, like `cheap viewers` or `82% capital letters`), `%spamStrike%` (0 for viewers who are only warned), `%spamAction%` (what was done, like `timed out for 10m`) and `%msgId%`.

## Steps

All `args` values may use `%variables%`, except code (see below). Numbers and true/false can be written without quotes.

In the step editor, switches, lists and sliders have a {x} button beside their name. Press it to type a `%variable%` instead, like `%secs%` for how long a pin lasts. When the recipe runs, the variable is filled in and checked: a switch takes true, false, yes, no, on, off, 1 or 0, a list takes one of its own choices, and a number must be a number. Anything else stops the recipe with a message naming the step, the setting and what the variable came out as.

| Kind | Args | Sets |
|---|---|---|
| `chat.send` | `text` (up to 500 characters), optional `bot` (default true: as your bot; false: as you), `fallback` (default true: with no bot signed in, send as you), `pin: true` with `pinFor` (seconds, 30 to 1800, default 300) or `pinUntilEnd: true` (Twitch only; whoever sends must be you or a mod), `reply: true` (Twitch, YouTube and Kick: shows as a reply to the message that started the recipe), `platform`, `channel`, `optional: true` (do not fail the recipe if sending fails) | `%sent%`, `%messageId%`, `%sentAs%` (bot or broadcaster), `%pinnedUntil%` (a time, "stream end", or empty) |
| `ai.reply` | optional `ask` (default `%rawInput%`), `personality` (a saved personality's name, or a %variable% with one; empty: your default), `extra` (added for this step only), `longest` (characters, 50 to 500; empty: the personality's limit), `knowVars` (default true: the AI also gets your global variables, newest 80, so it can answer "what song is this?"; names with token, secret, password or key-like words are never sent), `onlyVars` (comma separated names to send instead of all), `knowStats` (default true: the AI also gets the asking viewer's Leaderboard stats, all time, with how many times they redeemed each reward and used each command and their place on each board, plus the top 5 of the points, watch time, messages, rewards, bits and gifted subs boards), `chatMemory` (default 20, 0 to 100: the last chat messages from the past 2 hours, not counting the one being answered, so it knows what chat is talking about; when any of these is sent, the AI is told to work the facts into a natural sentence to the viewer and never to read out names or values), `send` (default true), `bot` (default true), `reply: true`, `speak: true` to read the answer aloud (`speakVoice` picks the voice), `wait: true` to hold the next step until that line has been said. The AI is only called when a recipe reaches this step, and never in a simulated run. Needs a key for the service on Connections > AI services > AI replies | `%aiReply%`, `%sent%`, `%speechId%` when it is read aloud |
| `ai.ask` | `prompt`, optional `personality` (empty: none; `default`: your default), `instructions` (added after the personality), `longest` (20 to 4000, default 500), `saveAs` (a variable name, default `aiReply`). Sends nothing; use the answer in a later step. Line breaks are kept | `%aiReply%` (or your name) |
| `ai.summarize` | optional `last` (messages, 5 to 300, default 50), `focus`, `personality` (write the summary in its voice; empty: plain), `longest`, `send: true` (to chat, up to 500 characters). Reads what Cuetra has seen in chat since it started, leaving out its own messages. Fails when chat has been quiet | `%aiSummary%`, `%aiMessages%`, `%sent%` |
| `ai.moderate` | optional `message` (default `%rawInput%`), `rules` (default: no hate, slurs, harassment, sexual content, spam or scam links). An If / else: `then` runs for a flagged message, `else` for one that is fine. When Claude answers neither OK nor FLAG the step fails and nothing runs, so it never guesses. Cuetra takes no action itself | `%aiFlagged%`, `%aiReason%` |
| `ai.command` | `recipes` (group, tag or recipe names, comma separated; a tag picks every recipe that has it, in any group; turned-off recipes and this recipe are never offered), optional `confirm` (Ask first: group, tag or recipe names, or `all`), `heard` (empty: `%speechText%` from a Listen for speech step earlier in the run, for push to talk from a Stream Deck button or hotkey, then `%spokenTextInput%`, then `%rawInput%`), `personality` (the voice `say` is written in; empty: your default). The AI answers with up to 5 actions in order, each a recipe id, a viewer and `input` (other words, like an amount), plus a sentence to say; it sees each recipe's chat command so it knows what to pass. Cuetra checks every action before any runs: each recipe must be on the list and each viewer found, in chat first, then on the Leaderboard. A name that fits two people, or nobody, runs none of them and says so in `%aiCommandReply%` and Activity. Each recipe runs as if its chat command was typed: `%targetUser%`, `%targetUserName%`, `%targetUserId%`, `%targetUserPlatform%` and `%targetUserInChat%` are the viewer, `%input0%` is the viewer (or the first word when there is none), the next `%inputN%` are the other words, and `%rawInput%` is all of it. When one of the recipes is on `confirm`, nothing runs yet: `%aiCommandWaiting%` is true and the reply asks "Are you sure? Say yes or no." The next time this recipe runs within 30 seconds, yes (yeah, sure, okay, do it, go ahead) runs them, no (nope, cancel, stop, never mind) drops them, and anything else drops them and is heard as new. An answer that is not the JSON Cuetra asked for fails the step. Simulated runs never call the AI | `%aiCommandReply%`, `%aiCommandRan%`, `%aiCommandWaiting%`, `%aiCommandCount%`, `%aiCommandRecipe%`, `%aiCommandViewer%`, `%aiCommandInput%`, `%aiCommandProblem%`, `%aiCommandHeard%` |
| `log` | `message` | |
| `wait` | `amount` (a number or `%variable%`; empty or 0: no pause) and `unit` (`milliseconds`, `seconds`, `minutes` or `hours`; default `seconds`). Up to 24 hours. Recipes saved with only `ms` still wait that many milliseconds. Cancelling the run stops the wait | |
| `set` | `name` (percent signs are fine), `value`, `autoType` (default true: a value like 5, 2.5 or true is stored as a number or yes/no, but only when it prints back exactly as typed, so 007 stays text). Search "argument" to find it, like Streamer.bot's Set Argument | `%name%` |
| `if` | `left`, `op`, `right`, plus `then` and/or `else` step lists | |
| `group` | `steps` list, optional `name` (shown on the group's line; display only), `random` (runs one step inside, by weight). The step itself can have `"collapsed": true`, saved when the group is folded in the editor. A group runs exactly like its steps without it | |
| `switch` | `value`, and a `steps` list of `case` steps only. Runs the first case whose `values` (commas) equal the value, ignoring capitals (numbers compare as numbers), else the case with `otherwise: true` | `%switchMatched%` |
| `case` | `values` or `otherwise`, plus a `steps` list. Only inside a `switch`; anywhere else it is an error | |
| `repeat` | `times` (0 to 10000), `steps` list | `%loopIndex%` (from 0), `%loopCount%` (from 1) |
| `foreach` | `items` (commas or lines, or split by `separator`), `name` (default `item`), `limit` (default 100), `steps` list | `%item%` (or your name), `%itemTotal%`, `%loopIndex%`, `%loopCount%` |
| `while` | `left`, `op`, `right` like `if`, checked again before each time round; `limit` (default 100, up to 10000; past it the run fails with a message), `steps` list | `%loopIndex%`, `%loopCount%` |
| `loop.break` | | leaves the nearest loop. Outside a loop it is an error |
| `loop.continue` | | goes to the next time round of the nearest loop |
| `stop` | | ends the recipe (not an error) |
| `run` | `recipe` (id), `to` (optional, for a recipe with states: `on`, `off`, `flip`, `next`, `previous` or a state's name; empty does what its triggers do; a normal recipe with `to` set fails with a message). Runs it inline with the same variables, up to 8 deep. A recipe that is turned off is skipped (Activity says so) and this one carries on; in the editor the step's name fades and "toggled off" shows beside it. Set state skips a turned-off recipe the same way. The editor lists the picked recipe's own choices and hides Switch to for a normal recipe | |
| `discord.send` | `webhook` (a name from Connections > Discord, or a %variable% with one), `message` (up to 2000 characters), `username` (post as), `avatar` (an https:// picture address), `pings` (default false: @everyone, @here and role pings stay plain text). Simulated runs post nothing | |
| `event.fire` | `name` (required), `values` (one `name=value` per line, %variables% work), `pass` (default true: this run's variables go along). Starts every recipe with a Custom event trigger for that name, at the same time; this recipe carries on. Simulated runs fire simulated events. After 8 custom events set each other off in a row, the next one stops with an error, so a recipe that fires its own event cannot run forever | the listeners get `%eventName%` |
| `points.add` | `currency`, `amount` (a minus amount takes points, like Streamer.bot's Update Points), `multiply` (default false: on, the amount is times the viewer's group multiplier), optional `user` (a name; empty is the viewer who ran it) | `%balance%`, `%pointsAdded%`, `%pointsMultiplier%` |
| `points.remove` | `currency`, `amount` (stops at zero), optional `user` | `%balance%` |
| `points.spend` | `currency`, `amount`, `stop` (default false: on, the recipe stops when they cannot afford it), optional `user`. Changes nothing if the viewer cannot afford it | `%spent%`, `%balance%` |
| `points.get` | `currency`, optional `into`, `user` | `%balance%` or `%into%` |
| `points.check` | `currency`, `amount` (at least), `stop` (default false: on, the recipe stops after the False result when they have less), optional `user`; runs `then` or `else`. Changes nothing | `%balance%`, `%hasEnough%`, `%pointsShort%` |
| `points.set` | `currency`, `amount` (the exact balance), optional `user` | `%balance%`, `%previousBalance%` |
| `points.reset` | `currency`, `who` (`this viewer` or `everyone`), optional `user` | `%balance%` (0), `%pointsResetCount%` |
| `points.transfer` | `currency`, `amount`, `to` (a name), optional `from` (empty is the viewer who ran it). Nothing moves unless the giver has enough | `%transferred%`, `%fromBalance%`, `%toBalance%`, `%fromUser%`, `%toUser%`, `%balance%` |
| `points.give-all` | `currency`, `amount`, `whom` (`viewers here now`: the viewer lists and recent chatters, the same people watch time counts; or `everyone seen`: everyone in points or watch time), `platform` (`all`, `twitch`, `youtube`, `kick`), `multiply` | `%pointsGivenCount%` |
| `points.give-group` | `currency`, `group` (one of your own groups), `amount`, `multiply`. Members Cuetra has no id for yet are skipped, with a warning | `%pointsGivenCount%`, `%pointsSkipped%` |
| `points.multiplier` | `currency`, optional `user`. The highest multiplier of the viewer's groups. Role groups (Subscribers, Moderators) count only for the viewer who ran the recipe | `%pointsMultiplier%` (1 with none), `%pointsMultiplierGroup%` |
| `points.group-multiplier` | `currency`, `group` (role groups work too), `action` (`set`, `remove`, `get`), `multiplier` (like 2 or 1.5). Saved in `Currencies/currencies.json` | `%groupMultiplier%` |
| `points.currency` | `currency`. Reads its details | `%currencyId%`, `%currencyName%`, `%currencyPlural%`, `%currencyAllowNegative%`, `%currencyHolders%`, `%currencyTotal%`, `%currencyMultipliers%` |
| `timer.start` | `timer` (id). Starts, or resumes a paused timer | `%timerDisplay%` |
| `timer.pause` | `timer` (id) | `%timerDisplay%` |
| `timer.reset` | `timer` (id). Back to the start, stopped | `%timerDisplay%` |
| `timer.add` | `timer` (id or name), `amount` (like `5m`, `90`, `1:30`, `-30s`), optional `cap` (the time left never goes above it), `start` (default true: start a stopped countdown). Changes this run only, not the saved length | `%timerId%`, `%timerDisplay%`, `%timerLeft%` (seconds) |
| `timer.set` | `timer`, `left` (like `10:00`) or `endsAt` (a date and time, like a hype train's `%expiresAt%`), `start` (default true) | `%timerId%`, `%timerDisplay%`, `%timerLeft%` |
| `timer.create` | `name`, `mode` (`countdown` or `stopwatch`), `length` (default `5:00`), `start` (default false). One that exists is kept as it is | `%timerId%`, `%timerCreated%`, `%timerDisplay%` |
| `subathon.start` | Starts the subathon at its starting length, or resumes it when paused | the subathon variables below |

Every subathon step has `subathon` first: the subathon's name or id. Empty or `*` means the only subathon; with two or more the step stops and says to pick one.
| `subathon.pause` | `action`: `pause`, `resume` or `toggle` | the subathon variables |
| `subathon.add` | `amount` (like `5m` or `-10m`), `reason` (shown in the recent list), `happy` (default false: on, happy hour multiplies it). The cap applies | `%subathonAdded%` (seconds, after the cap) and the subathon variables |
| `subathon.end` | Ends it now; Subathon ended fires | the subathon variables |
| `subathon.happy` | `minutes` (0 ends it), optional `multiplier` | the subathon variables |
| `subathon.rule` | `rule` (`tier1`, `tier2`, `tier3`, `prime`, `bits` per 100, `follow`, `raid` per viewer, `cap`, `start`), `time`. Saved like a change in the subathon's window (Timers, Edit on its row) | the subathon variables |
| `subathon.get` | Reads it | `%subathonId%`, `%subathonName%`, `%subathonDisplay%`, `%subathonLeft%` (seconds), `%subathonState%` (`stopped`, `running`, `paused`, `finished`), `%subathonRunning%`, `%subathonEndsAt%`, `%subathonElapsed%`, `%subathonElapsedDisplay%`, `%subathonTotalAdded%`, `%subathonHappyHour%`, `%subathonHappyLeft%` |
| `goals.add`, `goals.subtract` | optional `goal` (id or name; empty: your only one), `amount`. Never goes under 0 | the goal variables below |
| `goals.set` | optional `goal`, `amount` | the goal variables |
| `goals.target` | optional `goal`, `how` (`set to`, `raise by` or `lower by`), `amount` | the goal variables |
| `goals.start`, `goals.pause`, `goals.finish`, `goals.reset` | optional `goal`. Start goes on with a paused goal and starts a finished one over. Finish and Reset keep the count in the goal's history | the goal variables |
| `goals.get` | optional `goal`. Reads it | `%goalId%`, `%goalName%`, `%goalType%`, `%goalValue%`, `%goalTarget%`, `%goalLeft%`, `%goalPercent%`, `%goalDisplay%` (like `12 / 15 subs`), `%goalState%` (`running`, `paused`, `finished`), `%goalReached%`, `%goalTimesReached%` |
| `obs.text` | `source` (a Text (GDI+) or Text (FreeType 2) source), `text`; optional `connection` | |
| `points.top` | `currency`, optional `count` (default 5, up to 25), `offset` (skip the first places, for a second page), `into` | `%top%` like `1. alice (120), 2. bob (90)`, `%topCount%`, and `%topName1%`, `%topPoints1%`, `%topRank1%` and so on |
| `global.set` | `name`, `value`, optional `remember` (default true; false keeps it until Cuetra closes) | `%value%`, `%global.name%` |
| `global.add` | `name`, `amount` (may be negative), optional `remember`. Missing or text counts as 0 | `%value%`, `%global.name%` |
| `viewer.set` | `name`, `value`, optional `remember` (default true; false keeps it until Cuetra closes or `viewer.clear-temp`). For the viewer who triggered the recipe | `%value%`, `%viewer.name%` |
| `viewer.add` | `name`, `amount`, optional `remember` | `%value%`, `%viewer.name%` |
| `viewer.clear-temp` | Deletes every viewer variable set with `remember` false, for every viewer. Remembered ones stay | `%viewerVariablesCleared%` |
| `group.add` | `group`, `user` (empty: the viewer who ran the recipe), `create`. The viewer's platform is the one that started the run (Twitch, YouTube or Kick); a YouTube channel id that starts with UC is always kept as YouTube | `%added%`, `%groupName%`, `%groupUser%` |
| `group.remove` | `group`, `user` | `%removed%`, `%groupName%`, `%groupUser%` |
| `group.if` | `group`, `user`; runs `then` or `else` | `%inGroup%`, `%groupName%`, `%groupUser%` |
| `group.list` | `group` | `%groupCount%`, `%groupMembers%`, `%groupMember0%` and on |
| `group.clear` | `group` | `%groupCount%` (how many left) |
| `watchtime.if` | `at` (like `10h`, `90m` or a %variable%), `count` (`all time` or `this stream`), `user`; runs `then` or `else` | the `%watchTime...%` variables, `%watchTimeLeft%` (seconds, 0 once reached), `%watchTimeLeftDisplay%`, `%watchTimeReached%` |
| `watchtime.get` | `user` | `%watchTime%` (seconds, all time), `%watchTimeDisplay%` (like `3h 20m`), `%watchTimeHours%`, `%streamWatchTime%`, `%streamWatchTimeDisplay%`, `%watchTimeLastSeen%` |
| `watchtime.add` | `amount` (like `30m`, or `-15m` to take; never below zero), `user`. Counts for this stream and all time, and fires a milestone it crosses | the `%watchTime...%` variables |
| `watchtime.reset` | `count` (`this stream`, or `all time and this stream`), `user`. Its milestones can fire again | the `%watchTime...%` variables |
| `viewer.stats` | `user` (empty for the run's viewer, or a name like `%input0%`), `name` (optional: a command, reward or recipe to count), `period` (All time, This stream, Today, This week, This month or This year). Reads what the Leaderboard knows; changes nothing. C# scripts use `CPH.GetViewerStats`; Python and JavaScript use `cuetra.step("viewer.stats")`. On stream: `/leaderboard`, `/leaderboard.json` and `Overlays/Text/leaderboard.txt` (docs/overlays.md) | `%statsFound%`, `%statsUser%`, `%statsMessages%`, `%statsWords%`, `%statsCommands%`, `%statsRewards%`, `%statsRecipes%`, `%statsBits%`, `%statsCheers%`, `%statsSubs%`, `%statsSubMonths%`, `%statsGiftedSubs%`, `%statsRaids%`, `%statsRaidViewers%`, `%statsChannelPoints%`, `%statsPointsEarned%`, `%statsPointsSpent%`, `%statsDaysActive%`, `%statsFirstSeen%`, `%statsFirstSeenAgo%`, `%statsLastSeen%`, `%statsLastSeenAgo%`, `%statsFollowed%`, `%statsTopCommand%`, `%statsTopReward%`, `%statsTopRecipe%`, `%statsCount%` |
| `viewer.top` | `stat` (Messages, Words, Commands, Rewards, Recipes ran, Bits, Subs, Sub months, Gifted subs, Raids, Raid viewers, Channel Points spent, Points earned, Points spent, Days active, Watch time, or Uses of one command, reward or recipe), `name` (for Uses of), `count` (1 to 25, default 5), `present` (`true`: only who is in chat now), `period` (All time, This stream, Today, This week from Monday, This month or This year; watch time counts this stream or all time), `into` (default `top`). Viewers with 0 are left out. C# scripts use `CPH.GetTopViewers`; Python and JavaScript use `cuetra.step("viewer.top")` | `%top%` (like `1. alice (120), 2. bob (90)`, or `nobody yet`), `%topCount%`, `%top1User%`, `%top1Value%`, `%top2User%`... (named after `into`) |
| `viewer.remove` | `user` (a name, like `%input0%` or `%user%`). Takes the viewer off the Leaderboard for good: their history, totals, watch time and points. Cannot be undone. A test run only says who it would remove; a viewer who is not on the board is reported in Activity, not an error | `%viewerRemoved%` (true or false) |
| `viewer.profile-image` | optional `user` (empty: the viewer who started the recipe), optional `platform`: `twitch`, `youtube` or `kick` (empty: where the recipe started). Needs that platform signed in. A missing viewer, or a platform with no picture, leaves the variable empty and the recipe keeps going | `%profileImage%` (the picture's web address, or empty) |
| `cooldown.if` | `name` (empty: this recipe; the same name in several recipes shares it), `everyone` and `each` in seconds, `modsSkip` (default true); runs `then` when ready (and starts the cooldown) or `else` | `%cooldownReady%`, `%cooldownLeft%` (seconds), `%cooldownLeftText%` like `1m 29s` |
| `cooldown.reset` | `name` | `%cooldownsReset%` |
| `points.reserve` | `currency`, `amount`; runs `then` when taken, `else` when they cannot afford it. Kept when the run finishes, given back when it fails, and given back on the next start if Cuetra stopped first | `%reserved%`, `%reservation%`, `%balance%` |
| `points.refund` | optional `reservation` (default `%reservation%`). Gives it back now | `%refunded%`, `%balance%` |
| `points.keep` | optional `reservation`. Keeps it now, so a later failure no longer gives it back | `%kept%` |
| `giveaway.open` | `giveaway` (default `giveaway`), optional `currency` and `cost`, `fresh` (default true: forget entries and winners) | `%giveawayName%`, `%entryCount%` |
| `giveaway.enter` | `giveaway`. The run's viewer, once each, paying the cost; runs `then` or `else` | `%entered%`, `%giveawayWhy%`, `%entryCount%` |
| `giveaway.pause` | `giveaway`, `action`: `pause`, `resume` or `close` | `%giveawayOpen%` |
| `giveaway.draw` | `giveaway`. Closes entries, picks at random, leaves earlier winners out (draw again to reroll); runs `then` or `else` | `%drawn%`, `%winner%`, `%winnerUserName%`, `%winnerCount%`, `%poolCount%` |
| `giveaway.end` | `giveaway`, `refund` (default false: give entry costs back) | `%refundedCount%` |
| `list.add` | `list` (default `requests`), `item` (default `%rawInput%`), `perViewer` (default 1, 0 for no limit), `paid` and `currency` (what a command took for it, so Skip request can give it back; a Reward redeemed recipe's `%redemptionId%` is remembered by itself); runs `then` or `else` | `%added%`, `%listWhy%`, `%listPosition%`, `%listCount%` |
| `list.next` | `list`, `how`: `first` or `random`; runs `then` with a pick or `else` when empty | `%picked%`, `%listItem%`, `%listUser%`, `%listUserName%`, `%listCount%` |
| `list.pass` | Like `list.next`, after sending the last pick to the back of the list | as `list.next` |
| `list.undo` | `list`. Puts the last pick back where it was | `%undone%`, `%listItem%` |
| `list.show` | `list`, `count` (default 5) | `%listItems%` like `1. Song (Ava), 2. Level (Bob)`, `%listCount%`, `%listItem%` |
| `list.clear` | `list` | `%listCleared%` |
| `list.skip` | `list`, `which`: `picked` (the one playing now, the default), `position` or `viewer`, `target` (a number from 1 or a name), `refund` (default true: the redemption is refunded through Rewards, or the points Add to list was told about go back); runs `then` when one was skipped | `%skipped%`, `%refunded%` (like `30 coins` or `the redemption`, empty when free), `%listItem%`, `%listUser%` |

Request lists show on Activities > Request lists, with Next, Skip and Clear. Every list is in `/lists.json` and the `lists` overlay event, and in `Overlays/Text/list-<name>.txt` for an OBS Text source (what plays now, then the next 10).
| `random.daily` | `items` (like `random.pick`; empty rolls a whole number from `min` to `max`, default 1 to 100), `per` (`each viewer`, the default, or `everyone`), `name` (default this recipe; the same name shares today's answer). The first roll today is kept in Services/daily.json and given back until local midnight, also after a restart. `then` runs on the first roll today, `else` after that. Simulated rolls are not kept | `%daily%`, `%dailyNew%`, `%dailyResetsIn%` (like `5h 12m`) |
| `random.pick` | `items` (one per line or comma separated; `Pizza:3` is three times as likely, a colon between digits like `12:30` is text), `noRepeat` (default false: every entry comes up once before any repeats), `round` (default this recipe; the same name shares used-up entries) | `%picked%`, `%pickedPosition%` (1 is the first entry), `%pickedCount%`, `%pickedWeight%`, `%pickedLeft%`, `%pickedList%` |
| `overlay.send` | `event`, `data` (`key: value` lines, JSON, or plain text that arrives as `text`). Numbers and true or false keep their type. Simulate on Recipes and a quick action on a simulated chat line send it for real. A simulated event only logs it | `%overlaySent%`, `%overlayListening%` (a page asked for events in the last 5 seconds) |
| `vote.open` | `vote` (default `vote`), `options` (2 to 20), `seconds` (0: until Close vote), `allowChange` (default false). Viewers type `!1`, `!vote 1`, `!vote pizza` or the option's text | `%voteName%`, `%voteOptions%` like `1. Pizza, 2. Tacos`, `%voteSeconds%` |
| `vote.close` | `vote`. Fires Vote ended; runs `then` when one option won, `else` on a tie or no votes | `%voteWinner%` (empty on a tie), `%voteWinnerVotes%`, `%voteTotal%`, `%voteTie%`, `%voteTied%`, `%voteResults%` like `Pizza 3 (60%), Tacos 2 (40%)` |
| `vote.show` | `vote`. Reads without closing | as `vote.close`, plus `%voteOpen%` |
| `chat.wait` | `seconds` (default 30, up to 3600), `match` (empty: any message), `how`: `contains`, `whole message` or `starts with`, `from` (a name, empty: anyone); runs `then` when a message came or `else` when time ran out | `%waitMessage%`, `%waitUser%`, `%waitUserName%`, `%waitUserId%`, `%waitTimedOut%` |
| `chat.header.show` | `text` (with %variables%), `untilDone` (true: a reminder that stays, under any timed text, until you click its check mark or a recipe marks it done), `seconds` (1 to 3600, default 10, not used by reminders), optional `icon` (the same icon ids recipes use: a built-in name like `bell` or `megaphone`, or `custom:name` for an icon you added; empty or `none` for no icon), optional `color` (#RRGGBB, empty: your accent color). The step editor sets both in the same Icon and color window as recipes, `animation` (`slide in`, `fade`, `pop`, `typewriter`, `scroll across` or `none`; default slide in), and for each animation its own settings: `speed` (`slow`, `normal` or `fast`, for slide in, fade and pop), `from` (slide in: `from below`, `from above`, `from the left` or `from the right`), `bounce` (pop, default true), `letters` (typewriter: letters a second, 5 to 100, default 30; it types faster when it would not finish in half the time it shows), `cursor` (typewriter, default false), `scrollSpeed` (scroll across: pixels a second, 20 to 400, default 70), `scrollWay` (`right to left` or `left to right`), `scrollEnds` (`when its time is up`, the default, or `after 1 pass`, `after 2 passes`, `after 3 passes`: it ends once the text has gone all the way across that often and `seconds` is not used; a reminder stops scrolling and stays). Settings another animation uses are not read, `when` (`wait its turn` or `show right away`), optional `name` (Mark chat header done finds it by this; a reminder with the same name replaces the old one). Shows only in your Chat window, in test runs too, even with the header strip off. The step editor has Preview in chat header | `%headerUntil%` (a time, or `until done`), `%headerWaiting%`, `%headerId%` |
| `chat.header.done` | `which`: `the one showing`, `by name` (with `name`) or `every reminder`. Each one sets off the Chat header done trigger (`chat.header-done`, with `%headerText%`, `%headerName%`, `%headerDoneBy%` you or recipe, `%headerReminder%`) | `%headerDone%` |
| `chat.header.clear` | none: ends everything recipes put in the header strip, reminders too, and drops any waiting | `%headerCleared%` |

| `score.add` | `board` (default `score`), `who` (a team or name; empty: the run's viewer), `amount` (default 1, minus to take away), `set` (default false) | `%score%`, `%scoreRank%`, `%scoreName%`, `%scoreCount%` |
| `score.get` | `board`, `who` | `%score%`, `%scoreRank%` (0 when not on the board), `%scoreName%`, `%scoreCount%` |
| `score.top` | `board`, `count` (default 5) | `%scoreTop%` like `1. Ava 12, 2. Sam 9`, `%scoreLeader%`, `%scoreLeaderScore%`, `%scoreCount%` |
| `score.reset` | `board` | `%scoreCleared%` |
| `sound.play` | `source`: `your sound` (`sound`, a name from Voice > Sounds), `a file` (`path`) or `a folder` (`folder`, with `order`: `shuffle` plays each once before repeats, `random` or `in order`, and `subfolders`). `when`: `right now` (takes over from the last sound a recipe played) or `after the speech queue`. `volume` (0 to 200; over 100 boosts the audio, with a limiter), `playOn`, `wait`. When `wait` is true and the next step is Speak text or Read chat message, that voice is made while the sound plays and starts as soon as the sound ends. `filters`: a list of audio filters (see Audio filters below); a Pitch or Speed filter here replaces that part of the sound's own filters, and the others run after the sound's. `folderSounds` (with a folder): a list of `{ "file": "airhorn.wav", "volume": "150", "weight": "2" }`, file relative to the folder, volume 0 to 200, weight 0 to 100 (0 never plays), each taking %variables%; files not listed play at 100% and weight 1. Steps saved with `varyPitch`/`pitch` and `varySpeed`/`speed`, or the older single `vary` switch, open with those as Pitch and Speed filters. Paths take %variables%; once filled in they must still be a WAV, MP3, FLAC, M4A or WMA on a drive inside this PC, with no links. A folder is read each time. Old `sound.folder` and `tts.sound` steps open as this step with their settings | `%soundName%`, `%soundFile%` (file name), `%soundPath%`, `%soundPitch%` (semitones), `%soundSpeed%` (percent), and `%speechId%` after the queue |
| `sound.stop` | Stops the sound a recipe is playing right now. Speech goes on | |
| `sound.keyword` | `keywords` (lines of `keyword = C:\Sounds\file.mp3`; a keyword matches as a whole word or phrase, first line first), `cooldown` seconds per keyword, `perViewer`, optional `currency` and `cost`, `volume`, `varyPitch`, `pitch`, `varySpeed` and `speed` like `sound.play` (with either on, the file plays through Cuetra where speech plays), `text` (default the chat message); runs `then` when it played or `else` | `%keyword%`, `%keywordSound%`, `%keywordPlayed%`, `%keywordWhy%` (`no keyword`, `on cooldown`, `cannot afford`), `%keywordLeft%`, `%balance%`, and `%soundPitch%` `%soundSpeed%` with either switch on |

The Custom event trigger (Custom > General) listens for a name from Fire custom event, saved in the trigger's `eventName` field; empty or `*` takes any name. Its recipe gets `%eventName%`, the values the step added and, unless the step turned it off, the variables of the run that fired it.

Twitch ad triggers (Twitch > Ads). Ad Run comes from Twitch's EventSub (`channel.ad_break.begin`) with `%adLength%`, `%adLengthMs%`, `%adScheduled%`, `%adStartedAt%`, `%adEndsAt%` and who asked for it (`%adRequester%`). Upcoming Ad fires 5 minutes and 1 minute before a scheduled ad. The rest are worked out by Cuetra from Twitch's ad schedule, read once a minute while live and after every ad step: Ad ended (Twitch sends no such event: start plus length, `%adStartedAt%`, `%adEndedAt%`); Ad coming up, which takes a time in `at` like `1m` or `30s` and fires again after a snooze (`%adCountdownMark%`, `%nextAdIn%`, `%nextAdInText%`); Ad schedule changed (`%oldNextAdAt%`, `%adMovedSeconds%`, `%snoozed%`); Ad snoozes changed (`%snoozesLeft%`, `%oldSnoozesLeft%`, `%snoozeUsed%`); and Preroll free time changed, when you earn more or it runs out (`%prerollFreeSeconds%`, `%prerollFree%`). On stream: `Overlays/Text/ads.txt` reads "Ad in 4:30" or "Ad running, back in 1:30" and is empty otherwise; `/ads` is a browser source (`before`, `soon`, `running`, `size`, `color`, `font`), `/ads.json` and the `ads` event give the same to your own pages. The ad steps need the `channel:edit:commercial`, `channel:manage:ads` and `channel:read:ads` permissions; a sign-in from before them is asked to sign in again.

OBS audio levels. The Audio level trigger fires when an OBS audio input stays above or below a dB level for a hold time (`%audioInput%`, `%audioLevel%`, `%audioThreshold%`, `%audioDirection%`). If audio level (`obs.audio-if`) branches on an input's level now, and Get audio level (`obs.audio-get`) reads it into `%audioLevel%`. `%audioLevel.Mic-Aux%` reads an input's level anywhere: its name with a dash for anything but letters, digits, dots and dashes. Browser sources read `/audio.json` (`inputs`: `name`, `variable`, `db`, and `level` from 0 to 1) and get the `audio` event about ten times a second; reading `/audio.json` keeps levels coming for a minute, so read it again at least every 30 seconds. `Overlays/Text/audio.txt` lists every input's level once a second for an OBS Text source. Levels come only while Live shows meters, a recipe uses them, or a browser source asked.

Show watch triggers. Chat went quiet (`chat.quiet`, `At` is how long, only while live: `%quietFor%`, `%quietSeconds%`), Chat is busy (`chat.busy`, `Level` is messages a minute: `%chatPerMinute%`), Viewer count reached and dropped below (`viewers.reached`, `viewers.below`, `Level` is the count, Twitch and Kick added up: `%viewerCount%`, `%viewerMark%`), Scene on for a while (`scene.on-for`, `At` and an optional scene in `EventName`: `%sceneName%`, `%sceneApp%`, `%sceneOnFor%`) and Active window changed (`window.changed`, an optional program in `EventName`: `%windowProgram%`, `%windowName%`, `%windowTitle%`, `%previousWindowProgram%`). Each fires once and again only after things go back. Get active window (`window.get`) reads the window in front. Live stats: `%live.viewers%` (and `%live.viewers.twitch%` for one platform), `%live.chatPerMinute%`, `%live.quietSeconds%`, `%live.hype%` (0 to 100, chat speed against the busiest minute this stream), `%live.peakViewers%`, `%live.peakChatPerMinute%` and `%live.scene%` work in any text; Get live stats (`live.get`) copies them into the run. Browser sources read `/live.json` and get the `live` event when a number changes; `/hype` is a ready-made bar (`?color=`, `?width=`, `?height=`, `?label=0`). `Overlays/Text/viewers.txt` and `chat-speed.txt` hold the numbers for OBS Text sources.

VTube Studio. Press Connect on Connections > VTube Studio and Allow in VTube Studio once. Then Press VTube Studio hotkey (`vts.hotkey`, by name or id), Set VTube Studio expression (`vts.expression`, On or Off with a fade), Load VTube Studio model (`vts.model`), Move VTube Studio model (`vts.move`: left and right, up and down from -1 to 1, turn, size, over up to 2 seconds, or added to where it is), Tint VTube Studio model (`vts.tint`: a color, optionally only art meshes whose names contain a word; white puts colors back; sets `%vtsTinted%`) and Get VTube Studio model (`vts.get-model`: `%vtsModel%`, `%vtsModelLoaded%`, `%vtsX%`, `%vtsY%`, `%vtsRotation%`, `%vtsSize%`). A practice run sends nothing.

Stream summary. When your stream ends, the Stream summary trigger (`stream.summary`) fires with `%summaryText%` (the whole stream in one line) and `%summaryDuration%`, `%summaryPeakViewers%`, `%summaryFollows%`, `%summarySubs%`, `%summaryGiftSubs%`, `%summaryBits%`, `%summaryTips%`, `%summaryRaids%`, `%summaryRaiders%`, `%summaryMessages%`, `%summaryChatters%`, `%summaryTopChatters%` and `%summaryFirstTimerNames%`. Follows, subs, bits and tips are read the way goals read them; first-time chatters are the ones the platform marks as their first message in your channel ever (Twitch does, as `%firstMessage%` on every chat message). Get stream summary (`summary.get`) reads this stream so far, or the last one. Browser sources read `/summary.json` and get the `summary` event; `Overlays/Text/stream-summary.txt` lists it line by line. Going live again within half an hour carries on the same stream.

Pronouns. Get pronouns (`pronouns.get`) looks up a Twitch viewer on pronouns.alejo.io (`user`, empty means the viewer who started the run, and an optional `prefix`): `%pronouns%`, `%pronounSubject%`, `%pronounObject%`, `%pronounPossessive%`, `%pronounReflexive%` and a Lower version of each. Answers are kept for an hour.

Speech to text. Listen for speech (`stt.listen`, `seconds` and `language`) listens to the Windows default microphone and sets `%speechText%`; Stop listening (`stt.stop`) ends it early. The Speech heard trigger (`speech-to-text.heard`) fires with `%speechText%`. Browser sources read `/speech-to-text.json` and get the `speech-to-text` event; `Overlays/Text/speech-to-text.txt` holds the last words heard. Live captions (`stt.captions`, `state` On, Off or Toggle, and `language`) keeps listening, sentence after sentence: the last three go to `/captions.json`, the `captions` event and `Overlays/Text/captions.txt`, and `/captions` is a ready-made browser source (`?size=`, `?color=`, `?font=`, `?lines=`, `?hold=` seconds before a line fades). Each sentence also fires Speech heard. the Captions widget on Overlays > Canvas picks how it listens: Windows speech recognition (built in), or AssemblyAI with your own key, far more accurate, with words showing as you say them (`partial` in `/captions.json`), a list of words to get right (names, games, emotes), a mic, and an OBS Text source to write into as well. The key lives in the secret store, the rest in `Connections/captions.json`. Practice runs never open the microphone.

Lumia Stream and IFTTT. Paste the Lumia token and the IFTTT Webhooks key on Connections > Lumia and IFTTT. Send Lumia command (`lumia.command`, `command` and `type`: Chat command, Chatbot command or Alert), Set light color (`lumia.color`, `color` as hex, `brightness`, `transition` and `duration` in milliseconds, 0 keeps the color, and `lights`: names or ids split by commas, empty for every light), Lights back to default (`lumia.default`), Send IFTTT event (`ifttt.send`, `event`, `text`, `value2`, `value3` arrive as Value1 to Value3) and Send IFTTT event with fields (`ifttt.send-json`, one `name=value` a line). Practice runs send nothing.


Subathon triggers (Core > Subathon) listen to one subathon, saved in the trigger's `timer` field, or to any (`*` or empty). They all give the subathon variables, `%subathonId%` and `%subathonName%` included: Subathon started, paused, resumed and ended; Subathon time added (`%subathonAdded%`, `%subathonAddedDisplay%` like `+5:00`, `%subathonReason%`); Happy hour started and ended; and two that take a time in `at`: Subathon time left reached (fires when the time left counts down to it, again if time is added and it comes back down) and Subathon running for (once per subathon, not counting pauses). Both give `%subathonMark%`. Times can be typed as `1:00:00`, `90m` or `1h30m`.

Giveaways and request lists are kept in UserData/Services (`giveaways.json`, `request-lists.json`), so a restart keeps them. Scoreboards are in `scores.json`. Votes and No repeats rounds last until Cuetra closes. The Vote ended trigger (Core) fires when a vote closes, by Close vote or when its time runs out, with the same variables as `vote.close`. Points held by `points.reserve` are in `reservations.json` until the run ends. Simulated runs work on their own copy and change nothing real.

`if` ops: `equals`, `notEquals`, `contains`, `startsWith` (text, ignoring case); `greaterThan`, `lessThan`, `atLeast`, `atMost` (numbers); `isEmpty`, `notEmpty`, `isTrue`.

Points and viewer steps act on the viewer who triggered the recipe. Simulated runs only log what they would change.

### Streaming apps (this PC or another one)

These steps control OBS Studio, Streamlabs Desktop and Meld Studio once they are connected under Connections. Names must match the app exactly. Simulate on Recipes, and a quick action on a simulated chat line, really run every step except starting or stopping a stream or recording. A raw OBS request that could put you live stays a note. A simulated event such as a follow still sends nothing. Every one of them also takes an optional `connection` arg: the connection's name from its Connections page. Leave it empty for the default connection. If the connection is missing or not connected, the step fails with a message saying which one and what to do. OBS steps are listed in `docs/obs.md`.

| Kind | Args | What it does |
|---|---|---|
| `slobs.scene` | `scene` | Makes the scene active in Streamlabs Desktop |
| `slobs.source` | `scene`, `source`, `action`: `show`, `hide` or `toggle` | Shows or hides a source in that scene |
| `slobs.mute`, `slobs.unmute` | `input` | Mutes or unmutes an audio source in the current scene |
| `slobs.record`, `slobs.stream` | `action`: `start`, `stop` or `toggle` | Start does nothing if it is already running, stop does nothing if it is already off. Fails with a clear message while Streamlabs Desktop is still starting or stopping |
| `slobs.get-scene` | none | Sets `%sdScene%` to the scene that is live |
| `slobs.filter` | `scene`, `source`, `filter`, `action`: `enable`, `disable` or `toggle` | Turns a filter on a source on or off |
| `slobs.scene-filter` | `scene`, `filter`, `action`: `enable`, `disable` or `toggle` | Turns a filter on a scene on or off |
| `slobs.random-filter` | `scene`, optional `source`, `action`: `enable`, `disable` or `toggle` | Picks one filter at random on the source, or on the scene when Source is empty. Sets `%sdFilter%` |
| `slobs.filters-off` | `scene`, `source` | Turns off every filter on that source |
| `slobs.hide-group` | `scene`, `group` | Hides every source inside the group |
| `slobs.random-source` | `scene`, `group` | Shows one source picked at random in the group and hides the rest. Sets `%sdSource%` |
| `slobs.flip` | `scene`, `source`, `action`: `horizontal`, `vertical` or `both` | Mirrors the source. Running it again flips it back |
| `slobs.rotate` | `scene`, `source`, `degrees` (-360 to 360), `additive` (default false) | Faces that angle, or turns by that many degrees from where it is now |
| `slobs.browser-url` | `scene`, `source`, `url` | Points a Browser source at another web address (a full `http://` or `https://` address) |
| `slobs.text` | `scene`, `source`, `text` | Changes what a Text (GDI+) source shows. Empty clears it |
| `meld.scene` | `scene` | Shows the scene in Meld Studio |
| `meld.layer` | `scene`, `layer`, `action`: `show`, `hide` or `toggle` | Shows or hides a layer in that scene |
| `meld.mute` | `track`, `action`: `mute`, `unmute` or `toggle` | Changes an audio track. A global track is used before a layer's audio with the same name |
| `meld.record`, `meld.stream` | none | Toggles recording or streaming in Meld Studio |
| `meld.get-scene` | none | Sets `%currentScene%` to the scene Meld Studio is showing |
| `meld.status` | none | Sets `%meldStudio.isConnected%`, `%meldStudio.isRecording%` and `%meldStudio.isStreaming%`. If Meld is not connected, the step says so and stops |
| `meld.clip` | optional `seconds` (0 to 90). Empty or 0 saves the longest clip Meld can | Saves a clip |
| `meld.screenshot` | none | Takes a screenshot |
| `meld.screenshot-vertical` | none | Takes a vertical screenshot |
| `meld.effect` | `scene`, `layer`, `effect`, `action`: `enable`, `disable` or `toggle` | Turns an effect on a layer on or off |
| `meld.browser-url` | `scene`, `layer`, `url` (must start with `http://` or `https://`) | Points a browser layer at another web address |
| `meld.media` | `scene`, `layer`, `source` (a file path or a `file://` address) | Points a media layer at another file |
| `meld.layer-mute` | `scene`, `layer`, `action`: `mute`, `unmute` or `toggle` | Mutes the audio of that layer, even when a mixer track has the same name |

### Twitch

These act on your own channel as the streamer account you signed in with on Connections > Twitch. Simulated runs send nothing. A viewer or channel can be written with or without `@`. If you signed in before these steps existed, the step says so: sign out and sign in again so Cuetra can ask Twitch for the new permissions. Twitch's own reason is shown when it says no ("The channel is already being raided").

| Kind | Args | Sets |
|---|---|---|
| `twitch.title` | `title` | |
| `twitch.category` | `category`, its name as Twitch shows it. Suggests the closest one if it does not match | |
| `twitch.tags` | `action`: `add`, `remove`, `set` or `clear`; `tags` separated by commas (up to 10 in all) | `%tags%` |
| `twitch.branded` | `state`: `on` or `off` | |
| `twitch.marker` | optional `description` | `%markerId%`, `%markerSeconds%` |
| `twitch.clip` | none | `%clipId%`, `%clipUrl%`, `%clipEditUrl%` |
| `twitch.announce` | `message`, `color`: `primary`, `blue`, `green`, `orange` or `purple` | |
| `twitch.clip-download` | `clip`, its id or link (default `%clipId%`). Your own channel's clips only. Needs a permission added on 27 December 2026: sign out and sign in again once | `%clipDownloadUrl%`, `%clipPortraitUrl%` (empty when Twitch has no tall version). Twitch's links stop working after a while, so use them right away |
| `twitch.pin-get` | none | `%pinnedFound%`, `%pinnedMessage%`, `%pinnedMessageId%`, `%pinnedUser%`, `%pinnedUserName%`, `%pinnedUserId%`, `%pinnedBy%`, `%pinnedUntil%` (a time, "stream end", or empty) |
| `twitch.pin-time` | optional `seconds` (30 to 1800, counted from now). Empty: until the stream ends. Fails when nothing is pinned | `%pinnedUntil%` |
| `twitch.unpin` | none | `%unpinned%`, false when nothing was pinned |
| `twitch.clear-chat` | none | |
| `twitch.delete-message` | `message` (default `%msgId%`, the message that started the recipe) | |
| `twitch.chat-mode` | `mode`: `emote-only`, `followers-only`, `slow`, `subscribers-only` or `unique`; `state`: `on` or `off`; optional `value` (followers-only: minutes; slow: seconds, default 30) | |
| `twitch.shield` | `state`: `on` or `off` | |
| `twitch.timeout` | `user` (default `%userName%`), `seconds` (1 to 1209600), optional `reason` | |
| `twitch.ban` | `user`, optional `reason` | |
| `twitch.unban` | `user`. Also ends a timeout | |
| `twitch.warn` | `user`, `reason` | |
| `twitch.vip`, `twitch.mod` | `user`, `action`: `add` or `remove` | |
| `twitch.suspicious` | `user`, `action`: `monitor`, `restrict` or `clear`. Needs a permission added on 27 December 2026: sign out and sign in again once | `%suspiciousStatus%` (ACTIVE_MONITORING, RESTRICTED or NO_TREATMENT), `%targetUser%` |
| `twitch.shoutout` | `channel` (default `%targetUser%`) | |
| `twitch.raid` | `channel` | `%raidTarget%`. Fires the Raid Start trigger once Twitch takes the raid |
| `twitch.raid-cancel` | none | Fires the Raid Cancelled trigger, with who the raid was for |
| `twitch.ad` | `length`: 1 to 180 seconds (30, 60, 90, 120, 150 or 180 work best; takes a %variable%). Twitch gets as close as it can, up to the channel's most. A second ad within Twitch's wait (usually 8 minutes) fails with how long is left | `%adLength%` (what Twitch ran), `%adRetryAfter%` (seconds before the next), `%adMessage%` |
| `twitch.ad-snooze` | none. Pushes the next scheduled ad back 5 minutes. Fails with a readable reason when no snoozes are left or you are not live | `%adSnoozes%` (left), `%nextAdAt%`, `%nextAdIn%`, `%nextAdInText%`, `%adSnoozeRefreshAt%` |
| `twitch.ad-schedule` | none | `%nextAdAt%`, `%nextAdIn%` (seconds, 0 when none), `%nextAdInText%` (like 4:30), `%lastAdAt%`, `%adDuration%`, `%prerollFreeSeconds%`, `%prerollFreeText%`, `%adSnoozes%`, `%adSnoozeRefreshAt%`. Times are ISO 8601 in UTC, empty for none |
| `twitch.ad-if-running` | none. Then and Else. Twitch has no way to ask, so Cuetra works it out from Twitch's Ad Run event (or Run ad break) and the ad's length | `%adRunning%`, `%adEndsIn%`, `%adEndsInText%` |
| `twitch.ad-if-snoozes` | `count` (at least, default 1). Then and Else. Asks Twitch first | `%adSnoozes%`, `%adSnoozeRefreshAt%` |
| `twitch.ad-if-soon` | `within`: a time like `2m`, `90s` or `1:30`. Then and Else. Asks Twitch first; no ad scheduled runs Else | `%nextAdIn%`, `%nextAdInText%` |
| `twitch.ad-wait` | optional `max`: a time like `3m`. Waits while an ad runs; goes on at once when none is | `%adWaited%` (seconds) |
| `twitch.followers` | none | `%followerCount%`, `%latestFollower%` |
| `twitch.follow-age` | `user` | `%followedAt%`, `%followDays%` (empty if they do not follow), `%targetUser%` |
| `twitch.subscribers` | none | `%subscriberCount%`, `%subscriberPoints%` |
| `twitch.latest-subscriber` | none. The last sub, resub or gift sub Cuetra saw itself, kept after a restart. Twitch's own list has no order | `%latestSubscriber.found%`, `%latestSubscriber.userName%`, `%latestSubscriber.userLogin%`, `%latestSubscriber.userId%`, `%latestSubscriber.tier%` (Tier1, Tier2, Tier3 or Prime), `%latestSubscriber.planName%`, `%latestSubscriber.isGift%` (then the name is who got the sub) |
| `twitch.sub-counter-get` | none. Counts every sub, resub and gift sub in your chat while Cuetra runs | `%subCounter.count%`, `%subCounter.rollover%`, `%subCounter.rolloverCount%` |
| `twitch.sub-counter-set` | `count` (0 or more), optional `rollover`: at that many subs the counter goes back to 0 and the Sub Counter Rollover trigger fires (0: never; empty: keeps what it was). Simulated runs change nothing | `%setResult%` and the same three |
| `twitch.present-viewer` | `index`: a place in Twitch's list of who is in chat, counted from 0 (default 0) | `%presentUser%` (false when nobody is at that place), `%presentUserName%`, `%presentUserId%`, `%presentUserType%`, `%presentUsersCount%` |
| `twitch.user-info` | `user` | `%targetUser%`, `%targetUserName%`, `%targetUserId%`, `%targetDescription%`, `%targetCreatedAt%`, `%targetProfileImage%`, `%targetGame%`, `%targetTitle%` |
| `twitch.guest-settings-get` | none. Needs a permission added on 27 December 2026: sign out and sign in again once | `%guestSlotsAllowed%`, `%guestLayout%`, `%guestModsCanSendLive%`, `%guestBrowserAudio%` |
| `twitch.guest-settings` | optional `slots` (1 to 6), `layout`: `keep`, `tiled` or `screenshare`; `modsLive` and `browserAudio`: `keep`, `on` or `off`; `newLinks`: `no` or `yes` (yes makes new browser source links and stops the old ones) | |
| `twitch.guest-session-get` | optional `session` (empty is the session open now) | `%guestSession%`, `%guestSessionId%`, `%guestCount%`, `%guestSlots%`, and `%guestSlot0%`, `%guestUser0%`, `%guestUserName0%`, `%guestUserId0%`, `%guestLive0%`, `%guestVolume0%` for each guest |
| `twitch.guest-session-create` | none. Be in the Guest Star window on Twitch, or Twitch ends the call | `%guestSessionId%` |
| `twitch.guest-session-end` | optional `session` | `%guestSession%`, `%guestSessionId%` |
| `twitch.guest-invites` | optional `session` | `%guestInviteCount%`, `%guestInvites%`, `%guestInvite0%`, `%guestInviteName0%`, `%guestInviteId0%` |
| `twitch.guest-invite`, `twitch.guest-invite-delete` | `user`, optional `session` | `%targetUser%`, `%guestSessionId%` |
| `twitch.guest-slot` | `user`, `slot` (1 to 6), optional `session` | `%targetUser%`, `%guestSlot%`, `%guestSessionId%` |
| `twitch.guest-slot-move` | `from`, `to` (1 to 6), optional `session` | `%guestSessionId%` |
| `twitch.guest-slot-delete` | `user`, `slot`, `reinvite`: `no` or `yes`, optional `session` | `%targetUser%`, `%guestSessionId%` |
| `twitch.guest-slot-settings` | `slot`, `audio`, `video`, `live`: `keep`, `on` or `off`. Twitch's public settings do not change volume | `%guestSlot%`, `%guestSessionId%` |
| `twitch.power-up-get` | optional `powerUp` (title or id). Empty lists every Custom Power-up | `%powerUpId%`, `%powerUpTitle%`, `%powerUpPrompt%`, `%powerUpBits%`, `%powerUpEnabled%`, `%powerUpPaused%`, `%powerUpInputRequired%`, `%powerUpColor%`, `%powerUpInStock%`, `%powerUpRedeemed%` (empty when the stream is not live or there is no per-stream limit), `%powerUpMaxPerStream%`, `%powerUpMaxPerUser%`, `%powerUpCooldown%`, `%powerUpCooldownExpires%`. An empty Power-up also sets `%powerUpCount%`, `%powerUps%`, and the same names with 0, 1, and so on |
| `twitch.power-up-create` | `title` (up to 45), `bits` (10 to 10000), optional `prompt`, `enabled`: `on` or `off`, `input`: `on` or `off`, `color`, `maxPerStream`, `maxPerUser`, `cooldown`. Needs a fresh Twitch sign-in | `%powerUpId%`, `%powerUpTitle%` and the other power-up variables |
| `twitch.power-up-update` | `powerUp`, and any of `title`, `bits`, `prompt`, `color`, `input`: `keep`, `on` or `off`, `maxPerStream`, `maxPerUser`, `cooldown` (empty keeps, 0 turns that limit off). Only a power-up Cuetra made | the power-up variables |
| `twitch.power-up-enabled` | `powerUp`, `state`: `on`, `off` or `toggle`. Only a power-up Cuetra made | the power-up variables |
| `twitch.power-up-paused` | `powerUp`, `state`: `paused`, `resumed` or `toggle`. Only a power-up Cuetra made | the power-up variables |
| `twitch.power-up-delete` | `powerUp`. Only a power-up Cuetra made | `%powerUpId%`, `%powerUpTitle%` |

### YouTube

These act on the signed-in channel from Connections > YouTube. Simulated runs send nothing. Ban, timeout, delete, title, description and polls need a live broadcast. Get my channel info works whenever you are signed in. A viewer can be their name as it last showed in chat, or their channel id (it starts with UC). YouTube's own reason is shown when it says no (a used-up daily limit, a poll already open). Starting or ending a poll costs 20 quota units on the Google app.

Set title and set description are two steps. There is no combined "Set Title and Description" step: put one after the other.

Viewer groups for a YouTube viewer are the same `group.add`, `group.remove` and `group.if` steps as for Twitch. A recipe started by YouTube chat already has `%platform%` = `youtube`. A channel id that starts with UC is stored as YouTube even when the run started somewhere else.

| Kind | Args | Sets |
|---|---|---|
| `youtube.title` | `title` (up to 100 characters) | |
| `youtube.description` | `description` (up to 5000 characters) | |
| `youtube.broadcaster` | none | `%broadcastUser%` (channel title), `%broadcastUserName%` (handle, without @), `%broadcastUserId%`, `%broadcastUserProfileImage%`, `%broadcastDescription%` |
| `youtube.poll-create` | `title` (the question, up to 100 characters), `choices` (2 to 4, commas or one per line, each up to 35 characters). YouTube allows one open poll at a time. There is no duration in YouTube's public API: End poll closes it | `%pollId%`, `%pollTitle%` |
| `youtube.poll-end` | optional `id` (a poll message id, like `%pollId%`; empty is the last poll Cuetra started this session) | `%pollId%`, `%pollTitle%`, `%pollStatus%`, `%pollResults%` like `Pizza: 3, Tacos: 1` |
| `youtube.delete-message` | `message` (default `%msgId%`) | |
| `youtube.timeout` | `user` (default `%userName%`), `seconds` (1 to 86400) | |
| `youtube.ban` | `user` | |

### Kick

These act through Kick's official API as the account you signed in with on Connections > Kick, except Pick random viewers, which uses people who have chatted since Cuetra connected. Simulated runs send nothing. A viewer can be written with or without `@`.

| Kind | Args | Sets |
|---|---|---|
| `kick.title` | `title` | |
| `kick.category` | `category`, its name as Kick shows it, at least 3 letters | `%kickCategory%`, `%kickCategoryId%` |
| `kick.ban` | `user` (default `%userName%`), optional `reason` (up to 100 characters) | |
| `kick.timeout` | `user`, `minutes` (1 to 10080), optional `reason` | |
| `kick.unban` | `user`. Also ends a timeout | |
| `kick.delete-message` | `message` (default `%msgId%`) | |
| `kick.broadcaster` | none | `%broadcastUser%`, `%broadcastUserName%`, `%broadcastUserId%`, `%broadcastUserProfileImage%`, `%broadcastDescription%`, `%broadcastTitle%`, `%broadcastGame%`, `%isLive%`, `%viewerCount%`, `%subscriberCount%` |
| `kick.user-info` | `user` (default `%userName%`), `by`: `name` or `id` | `%targetUser%`, `%targetUserName%`, `%targetUserId%`, `%targetDescription%`, `%targetProfileImage%`, `%targetGame%`, `%targetGameId%`, `%targetTitle%`, `%targetTags%`, `%targetNotChecked%` (following, moderator, VIP, subscription: Kick's official API does not return those) |
| `kick.random-viewers` | `count` (1 to 100) | `%randomUsers%`, `%randomUserCount%`, `%randomUser0%`, `%randomUserName0%`, `%randomUserId0%` and on. Kick has no chatters list in its official API, so this is people who have chatted since Cuetra connected, never you |

Chat reply on Kick is `chat.send` with `reply: true`: it replies to `%msgId%`, the message that started the recipe. Viewer groups for a Kick viewer are `group.add`, `group.remove` and `group.if` (the run's platform is Kick).

### Files and web

| Kind | Args | Sets |
|---|---|---|
| `web.fetch` | `url` (http or https), `method` (GET, POST, PUT, PATCH, DELETE), `body` and `contentType` (default application/json) for everything but GET, `headers` (one `Name: value` per line), `pick` (a JSON path like `current.temp` or `items.0.name`, names ignore capitals), `timeout` (default 10, up to 60 seconds), `failOnError` (default true: a non-2xx answer stops the recipe with the status and the first line). Answers over 1 MB are refused; Activity shows the address without its query, so keys there stay out of it. Simulated runs still GET, and send nothing for the other methods | `%fetchStatus%`, `%fetchOk%`, `%fetchBody%` (first 100000 characters), `%fetchValue%` |
| `file.read` | `path`, `read` (`whole file`, `every line`, `random line` (skips empty lines) or `line number` with `line`). Up to 10 MB; read even while another program has it open | `%fileText%`, `%fileLineCount%`, `%fileLine%` and `%fileLineNumber%` for one line, `%fileLine1%` and on for every line (up to 1000) |
| `file.write` | `path`, `text`, `mode` (`add a line`, the default, `add text` or `replace`, which writes through a temporary file so the file is never half written), `createFolders` (default true). Simulated runs write nothing | `%filePath%` |
| `file.exists` | `path`, `kind` (`file or folder`, `file`, `folder`), `then` and `else` | `%fileExists%`, `%folderExists%` |
| `file-tail.state` | `tail` (its name on Recipes > Watchers), `turn` (`on`, `off`, `toggle`). Saved, so it lasts after a restart. Simulated runs change nothing | `%fileTailEnabled%` |
| `file-watcher.state` | `watcher` (its name on Recipes > Watchers), `turn` (`on`, `off`, `toggle`). Saved | `%fileWatcherEnabled%` |
| `process-watcher.state` | `program` (on the list on Recipes > Watchers; empty starts or stops the whole process watcher), `turn` (`on`, `off`, `toggle`). Turning a program on or off is saved | `%processWatcherEnabled%` |
| `websocket-server.send` | `server` (its name on Dev tools > Custom WebSockets), `session` (empty for everyone, or `%wsSessionId%`), `message`. Fails when the server is off | `%wsSentCount%` |
| `websocket-server.state` | `server`, `turn` (`on`, `off`, `toggle`). Saved | `%wsServerOn%` |
| `voice-control.command-state` | `command` (its name on Controls > Voice control), `turn` (`on`, `off`, `toggle`). Saved | `%voiceCommandEnabled%` |
| `voice-control.listen` | `turn` (`on`, `off`, `toggle`). Fails with the reason when it cannot listen | `%voiceControlListening%` |
| `midi.note-on` | `device` (a MIDI output by its name on Controls > MIDI), `channel` (1 to 16, default 1), `note` (0 to 127), `velocity` (default 127), `duration` (ms, 0 sends no Note Off), `noteOff` | |
| `midi.control-change` | `device`, `channel`, `controller`, `value` (0 to 127) | |
| `midi.send` | `device`, `command` (`NoteOn`, `NoteOff`, `ControlChange`, `PatchChange`, `ChannelAfterTouch`, `PitchWheelChange`), `channel`, `data1`, `data2` | |
| `websocket-client.send` | `client` (its name on Dev tools > Custom WebSockets), `message`. Fails when the client is not connected | |
| `websocket-client.state` | `client`, `turn` (`on`, `off`, `toggle`). Saved | `%wsClientOn%` |

### Stream Deck

Add step > Stream Deck. Each step names a Button ID from the plugin. Several keys with the same ID all change. Simulated runs send nothing. See [stream-deck.md](stream-deck.md).

| Kind | Args | Sets |
|---|---|---|
| `streamdeck.set-title` | `buttonId`, `title`, `state` (default 0) | |
| `streamdeck.set-background` | `buttonId`, `image` (full path, URL, data URI or SVG), `color`, `state` (default 0) | |
| `streamdeck.set-state` | `buttonId`, `state` (default 0) | |
| `streamdeck.toggle-state` | `buttonId` | |
| `streamdeck.set-value` | `buttonId`, `value` (a number, text, `+=1`, `-=1`, `*=2`, `/=2`, or empty to reset a sparkline) | |
| `streamdeck.show-ok` | `buttonId` | |
| `streamdeck.show-alert` | `buttonId` | |

### On and off

`state.set` (`recipe`, `to`: flip, on, off, next, previous or a state's name) moves a recipe with states and runs that state's steps inside this run. `state.if` (`recipe`, `state`, then `then` and `else`) checks the state it is in and sets `%recipeState%`. See Recipe types above.

Changes are saved like the switches on the Recipes and Commands pages, so they last after a restart, and simulated runs change nothing. A run that is already going finishes.

| Kind | Args | Sets |
|---|---|---|
| `recipe.state` | `recipe` (id or name), `turn` (`on`, `off`, `toggle`) | `%recipeEnabled%` |
| `recipe.group.state` | `group`, `turn` (toggle turns them all off when any is on) | `%recipeCount%` |
| `trigger.state` | `recipe`, `trigger` (number, 1 is the first, its command, or its name), `turn` | `%triggerEnabled%` |
| `command.state` | `command` (as typed, aliases work), `turn` | `%commandEnabled%`, `%commandCount%` |
| `command.group.state` | `group` (from the Commands page), `turn` | `%commandEnabled%`, `%commandCount%` |
| `queue.state` | `queue`, `action` (`pause`, `resume`, `toggle`). Always Run recipes still run on a paused queue | `%queuePaused%` |
| `recipe.if`, `command.if`, `queue.if` | `recipe`, `command` or `queue`, then `then` and `else`. A command counts as on when it and its recipe are both on | `%recipeEnabled%`, `%commandEnabled%`, `%queuePaused%` |

Paths for the file steps are a full local path, or a name alone, which goes in `UserData/Files`. Inside UserData, recipes write only to `Files` and `Overlays`, and nothing reads `Secrets`. Network paths are refused.

### This PC

| Kind | Args | Sets |
|---|---|---|
| `keys.press` | `keys` (one combination like `Ctrl+Shift+F9`, or several separated by commas; modifiers Ctrl, Alt, Shift, Win; keys A to Z, 0 to 9, F1 to F24, NumPad0 to NumPad9, and names like Enter, Space, Tab, Escape, Up, PageDown, Home, PrintScreen, PlayPause, NextTrack, VolumeUp, VolumeMute), `hold` in ms (default 50), `gap` in ms between presses (default 50). Presses into the window in front, in the desktop app only; simulated runs press nothing. Never put viewer text in `keys` | |
| `notify.show` | `title` (default Cuetra, up to 63 characters), `message` (up to 255). Longer text is shortened with `...`. A Windows notification on this PC, in the desktop app only; Windows hides it while Do not disturb is on. Simulate on Recipes shows it. A simulated event shows nothing | |

### Code

| Kind | Args | Sets |
|---|---|---|
| `code.python` | `code` (run as written, never filled in with %variables%), optional `timeout` in seconds (default 10, up to 600) | whatever the code puts in `args` |
| `code.csharp` | the same, in C#, plus `name` (other steps find the code by it) and `result` (for a class CPHInline: a variable that gets what Execute gave back, true or false; then false no longer stops the recipe) | whatever the code puts in `args`, and `%result%` under the name you gave |
| `code.csharp-method` | `code` (the `name` of a Run C# step), optional `recipe` (where that step is; empty looks in this recipe first, then every other), `method` (like `Execute` or `SpinWheel`; it takes nothing and gives back true, false or nothing), `result` (as for `code.csharp`). Runs with this recipe's variables | whatever the code puts in `args` |
| `code.javascript` | the same, in JavaScript on Node.js 18 or later | whatever the code puts in `args` |
| `code.program` | `program` (a full path, or a program on PATH like `powershell`), `arguments` (%variables% work; viewer text goes in as it is, so never hand `%rawInput%` to a shell), `folder` (start in), `wait` (default true), `timeout` in seconds when waiting (default 10, up to 600), `failOnError` (default true: a non-zero exit code stops the recipe with the program's first error line), `hidden` (default true). Simulated runs start nothing. Imported recipes with it are turned off until you read them, like the other code steps | `%programOutput%`, `%programError%`, `%programExitCode%` (when waiting) |

See [scripting.md](scripting.md) for what code can do and how errors show.

## Variables

| Variable | Value |
|---|---|
| `%user%`, `%displayName%` | Display name |
| `%userName%` | Login (lowercase) |
| `%userId%`, `%platform%`, `%channel%` | Identity and where it happened |
| `%isMod%`, `%isVip%`, `%isSub%`, `%isBroadcaster%` | true or false |
| `%message%`, `%msgId%` | The chat message and its id |
| `%hasGif%`, `%gifUrl%`, `%gifTitle%`, `%gifId%`, `%gifCount%`, `%gifUrls%` | On chat messages and First Words: whether the message has a Twitch chat GIF, the first GIF's address, name and id, how many there are, and every address separated by spaces. Always set: `%hasGif%` is `False` and the others empty on a message without one |
| `%command%`, `%rawInput%` | For commands: the command word and everything after it |
| `%input0%`, `%input1%`, ..., `%inputCount%` | Words after the command |
| `%targetUser%` | First word after the command without the `@` |
| `%eventType%`, `%eventSource%`, `%simulated%`, `%runId%`, `%recipeName%` | About this run |
| `%viewers%` | Raids: viewer count |
| `%months%`, `%tier%` | Subs and resubs |
| `%recipient%` | Gift subs |
| `%timerId%`, `%timerName%`, `%timerDuration%` | Timer triggers |
| `%voices%`, `%voiceTags%`, `%voiceCount%` | Every recipe: your voices that are on, like `Plankton, Spongebob`, the same as tags (`[Plankton], [Spongebob]`), and how many |
| `%viewerVoices%`, `%viewerVoiceCount%` | Every recipe: the voices viewers can pick, from the Viewer voices page, and how many. For a `!voice list` reply |
| `%sounds%`, `%soundTags%`, `%soundCount%` | Every recipe: your sounds that are on, the same way |
| `%filters%`, `%filterTags%`, `%filterCount%` | Every recipe: the filters a [tag] can turn on in anything read aloud, your presets first, like `Cave, Pitch, Speed, Reverb` |

A step that sets a run variable called `voices` or `sounds` wins over these for the rest of that run.

Voice lists in speech steps also offer `Random from <category>` and `Random from <category> / <folder>`: one of the voices that are on there, from the categories on Voice > Voices.

Write `%%` for a literal percent sign. A misspelled variable is left as written in the output and Activity warns about it.

### Global and viewer variables

Run variables (above) last for one run. Two other kinds last longer:

- `%global.name%`: one value every recipe shares, like a death counter. Set with `global.set` or `global.add`. Remembered after a restart unless `remember` is false. Saved in `UserData/Variables/globals.json`.
- `%viewer.name%`: one value per viewer, like their own hug count. Set with `viewer.set` or `viewer.add`. Saved in `UserData/Variables/viewers.json`, unless set with `remember` false: then it lasts until Cuetra closes or `viewer.clear-temp` runs.

A global or viewer variable that was never set is empty, not an error. Names use letters, digits, `_` and `-`. The **Variables** window (top bar) shows and edits all of them.

```jsonc
// !death adds one and says the total
{ "kind": "global.add", "args": { "name": "deaths", "amount": 1 } },
{ "kind": "chat.send", "args": { "text": "Deaths: %global.deaths%" } }
```

## Timers

Make timers on the Timers page with New timer. They are saved in `UserData/Timers/timers.json`, each with an optional `group` and `folder` inside it, an icon and a color.

- **Countdown**: fires a `timer` trigger when it reaches zero. With Repeat on it starts over by itself.
- **Stopwatch**: counts up until you pause or reset it.
- **Schedule**: fires a `timer` trigger at a time of day (this PC's time zone), every day or on the days you pick. `timer.start` turns a schedule on, `timer.pause` turns it off. Schedules stay on after a restart; fires missed while Cuetra was closed are not made up.
- **Subathon** (`subathon`): a countdown that subs, bits, follows and raids add time to by its own rules (`subathon` in timers.json: what each adds, a cap, the starting length, happy hour's multiplier). Make as many as you like; each gets its own window from Edit on its row. The subathon steps and triggers above work on it.
- **Hype train** (`hypeTrain`): a countdown that follows Twitch's hype train while `followTwitch` is on: every start, update and level up moves its end to Twitch's new expiresAt, and the train ending finishes it. It never starts by itself otherwise.

A Cuetra that had the older single subathon (`Services/subathon.json`) turns it into a Subathon timer with id `subathon` the first time it starts, and the `hype-train` countdown into a Hype train timer. The old file is kept as `subathon.json.old`.

Running countdowns and stopwatches do not survive closing Cuetra.

```jsonc
{ "id": "drop", "name": "Nightly drop", "mode": "schedule", "at": "18:00", "days": [ "monday", "friday" ] }   // in timers.json
{ "kind": "timer", "timer": "brb" }        // trigger: the BRB countdown finished
{ "kind": "timer.start", "args": { "timer": "brb" } }   // step
```

## Goals

Make goals on the Goals page. They are saved in `UserData/Goals/goals.json`, how far they are in `progress.json`, and finished periods in `history.jsonl`. Backups hold all three.

| Trigger (source `cuetra`) | Fires | Also sets |
|---|---|---|
| `goals.progress` | Each time the goal moves. `%user%` is who did it, when it was a viewer | `%goalAdded%`, `%goalReason%` |
| `goals.milestone` | When it passes the percentage in `at` on the way up, once per target | `%goalMilestone%` |
| `goals.reached` | At its target, and again at each next target | `%goalNextTarget%` (empty when nothing comes next) |
| `goals.reset` | When it starts over, on time or by hand | `%goalLastValue%`, `%goalLastTarget%`, `%goalLastReached%`, `%goalReason%` |

All four carry the goal variables listed under the `goals.get` step. Any recipe can also read a goal without a step: `%goals.sub-goal.value%`, with the goal's id and one of `value`, `target`, `percent`, `left`, `display`, `name`, `state`, `reached` or `timesReached`.

- **An event counts once**, also when a platform sends it again. A viewer who unfollows and follows again counts once per period.
- **Starting over** uses this PC's time zone. If Cuetra was closed at that time, the goal starts over once when Cuetra opens. A daily goal keeps counting past midnight until its own time of day. Each stream starts over when you go live after being offline for more than 30 minutes, so a dropped connection does not reset it.
- **Money** counts in the goal's own currency only. Cuetra does not convert: tips in another currency, or without one, are left out and the Goals page says how many. Picking another currency starts the goal over.
- **Values** say what each thing adds: Goals > Values. A sub goal and a combined goal have them; other goals count one for one. In `goals.json` each part has `weight` points for every `per` (`"weight": 100, "per": 100` is 100 points for every 100 bits, and 50 bits add 50), and subs have `tier1`, `tier2`, `tier3` and `prime`, with `resubWorth` and `giftWorth` when those differ from a new sub. A new value counts from then on and leaves the count so far alone.
- **Channel totals** follow the platform, so they never start over and the add, set and reset steps say so.
- **Simulated** events and runs change no goal, unless Update leaderboards and stats live is on. A quick action clicked on a simulated line, viewer or event never does. Test tips from Streamlabs never do.
- **Recipes that move their own goal** (Goal progress that runs Add to goal) are held to 20 times a second.

```jsonc
{ "kind": "event", "source": "cuetra", "type": "goals.milestone", "timer": "sub-goal", "at": "50" }   // trigger: halfway
{ "kind": "goals.add", "args": { "goal": "pushups", "amount": "5" } }   // step
```

## Queues

`UserData/Recipes/_queues.json`:

```json
[ { "name": "default", "blocking": false }, { "name": "alerts", "blocking": true, "maxWaiting": 100 } ]
```

Each queue may also have `group`, `icon` and `color` (display only, for the Queues page; right-click a queue there to set them). Timers have the same three fields in `UserData/Timers/timers.json`.

Recipes on a blocking queue run one at a time in the order they were triggered (good for alerts that must not overlap). Others start right away. A queue not listed is non-blocking.

Limits keep a flood of events (a big gift bomb, a follow bot) from piling up runs without end:

| Field | What it does | When left out |
|---|---|---|
| `maxRunning` | How many recipes on a non-blocking queue may run at the same time. More wait their turn, in order. Ignored on a blocking queue, which always runs one | 25 |
| `maxWaiting` | How many runs may wait their turn, including runs held while the queue is paused. Past this, new runs are turned away. `0` means "skip it if the queue is busy", handy for a scene change that should never stack up | 500 |

A turned-away run shows in Run History as cancelled with the reason. Activity writes one warning per queue every 10 seconds, with a count of the others, so it stays readable during a flood. A limit below the allowed value (`maxRunning` under 1, `maxWaiting` under 0) is reported when recipes load, and the default is used.

## Currencies

`UserData/Currencies/currencies.json` lists currencies (`id`, `name`, `pluralName`, optional `allowNegative`). Balances come from `ledger.jsonl`, which records every change with its reason and run id. Do not edit the ledger by hand.

## Rewards

Rewards keeps one list of rewards in `UserData/Rewards/rewards.json`. Each reward can be redeemed two ways, or both:

- **Twitch Channel Points**: Cuetra makes the reward on your Twitch channel and keeps it up to date (name, description, price, color, cooldown, limits, paused, on or off). It needs the streamer signed in on Connections > Twitch with the `channel:manage:redemptions` permission (sign in again once if you signed in before rewards existed), and a channel with Affiliate or Partner. Saved while Twitch is not connected, it is added the next time you connect or press Sync with Twitch.
- **Cuetra points, from chat**: viewers type `!redeem` and the reward's name, plus text if the reward asks for it, in any chat Cuetra is connected to (Twitch, YouTube or Kick). `!rewards` lists the rewards and prices. Both words can be changed on the page. Cuetra answers in that chat and takes the points from the currency you picked.

Cooldown, max per stream and max per viewer per stream count both ways together. Per-stream counts start over when Twitch says you went live, or with Start this stream's counts over.

Rewards made on Twitch's own page can't be changed by Cuetra (Twitch only lets an app change rewards it made), but they are listed under Made on Twitch and still start recipes. Take over turns one into a Cuetra reward: its redemptions count as the new reward at once (its id, not the old title, goes in `reward`), and once the old one is deleted on Twitch, Sync with Twitch makes Cuetra's own copy. The reward file keeps `replacesTwitchId` until then.

Redemptions wait in the queue at the top of the page until you press Done or Refund, unless the reward has Skip the queue. Refunding a Twitch redemption gives the Channel Points back through Twitch; refunding a chat redemption gives the Cuetra points back. The queue and the last 500 settled redemptions are kept in `UserData/Rewards/redemptions.json`.

If the reward was deleted, Twitch no longer knows `reward_id` and will not mark the redemption done or refund it. Done and Refund still clear it from Cuetra's queue. Twitch marks waiting redemptions done when a reward is deleted, so Channel Points cannot be given back through Twitch after that. Give them back on Twitch's Channel Points page if you still want to. To refund through Twitch, refund before you delete the reward.

Rewards sit in categories and folders, saved on each reward and in `UserData/Rewards/_groups.json`. A reward with only a group still sits under that group as its category. Group stays the set a recipe turns on or off.

Stream modes come first. The stream is in one mode at a time, picked on Modes or with the mode button in the top bar. Normal turns nothing off. Every other mode lists what it turns off: rewards you tick, every reward with a tag you tick, every reward, commands you tick, or every command. A reward or command works only when it is on and the current mode does not turn it off, and nothing skips the mode. Leaving a mode puts everything back, because a mode never changes a reward or command itself. A command a mode turns off does nothing, Activity says why, and the mode can say a reply in chat, at most once every 30 seconds. The modes are in `UserData/Services/stream-modes.json`. A show from before stream modes gets its reward modes moved there once: "off in" becomes that mode's list, and "only for" becomes every other mode's list, with a note in Activity because Normal never turns anything off.

Tags are plain labels on rewards, commands and recipes, the same list for all three. A recipe keeps its own in `tags` (Edit recipe > Tags), and AI: do what I said can run every recipe with a tag, like Voice AI. A stream mode turns off every recipe that has one of its tags.

**Used by.** Under a recipe's triggers, Used by sets what else runs it: **Voice AI** lets Talk to your AI run it (the `Voice AI` tag), **Say** gives it a voice phrase (a voice command named after the recipe, plus its Voice control trigger), **Tags** edits `tags`, and **Off in** a mode keeps it from running while the stream is in that mode (it adds the recipe to the mode's Recipes it turns off on Modes). Each change saves at once. Shut, Used by is one line; **Change** opens it. Pick one or type a new one in the reward or command editor, and add, rename or remove them on Modes > Tags (a rename follows into every reward, command, mode and step). A tag turns nothing off by itself: tick it in a stream mode to turn off everything that has it. A show from before plain tags has its tag switches moved once: a tag switched Off pauses its rewards, and Activity says what else changed. Change reward tag (`rewards.tag`) still turns on, turns off, pauses or resumes every reward with a tag, once.

Games, scenes and overlapping rewards follow the Gizmos rules. A recipe can set the stream mode and set the current scene, using the names on Modes and Rewards > Scenes. A reward can list the games or scenes it is for, or the ones it stays off for, and in its editor the stream modes it is off in. While a reward is available, it can hold other rewards off because they overlap. Held rewards stay listed and are paused on Twitch. The live game and scene, and the tags you keep, are in `UserData/Rewards/rules.json`.

Custom Power-ups are on Rewards > Power Up Rewards. Refresh lists them. Cuetra can make one, and can turn on, pause, change or delete a power-up it made. The editor picks the color with the same picker as recipes. Twitch refuses a change to a power-up made on Twitch's own page.

The **Reward redeemed** trigger (`rewards.redeemed`, from `cuetra`) fires for both ways. It sets `%rewardId%`, `%rewardName%`, `%rewardPrompt%`, `%rewardCost%`, `%rewardInput%` (and `%rawInput%`), `%redemptionId%`, `%redemptionSource%` (`twitch` or `points`), `%redeemedWith%` (`Twitch Channel Points` or the currency's name), `%currency%`, `%redemptionStatus%`, `%platform%`, `%twitchRedemptionId%` and `%twitchRewardId%`, plus the usual viewer variables. Right-click a reward on the page for a new recipe already set up for it. A simulated chat redeem checks the balance but charges nothing and keeps nothing.

| Kind | Args | Sets |
|---|---|---|
| `rewards.done` | `redemption` (default `%redemptionId%`) | marks it done, on Twitch too |
| `rewards.refund` | `redemption` (default `%redemptionId%`) | gives the points back, on Twitch too |
| `rewards.change` | `reward` (its name), `change` (`turn on`, `turn off`, `pause`, `resume`, `Twitch price`, `points price`), `value` (the price, for the two price changes) | `%rewardEnabled%`, `%rewardPaused%`; saved and sent to Twitch, and the recipe stops with Twitch's reason if Twitch refuses |
| `rewards.group` | `group`, `change` (`turn on`, `turn off`, `pause`, `resume`) | `%rewardCount%`; every reward in that group |
| `rewards.tag` | `tag`, `change` (`turn on`, `turn off`, `pause`, `resume`) | `%rewardCount%`; every reward with that tag, once. Steps saved with `tag off` open as `pause`, and `tag on` or `tag auto` as `resume` |
| `rewards.mode` | `mode` (a mode from Modes, or Normal) | `%streamMode%` (also `%rewardMode%` for older recipes); puts the stream in that mode |
| `rewards.scene` | `scene` (a scene from Rewards > Scenes, or empty for no scene) | `%rewardScene%`; rewards follow their scene rules |
| `rewards.get` | `reward` | `%rewardName%`, `%rewardDescription%`, `%rewardEnabled%`, `%rewardPaused%`, prices, limits, counts, `%rewardColor%`, `%rewardGroup%` |
| `rewards.reset-counts` | `reward` (optional) | starts this stream's counts over, for every reward or one |

## Importing from Streamer.bot

Copy an export string in Streamer.bot (it starts with `U0JBRR`), then paste it on the Import page, or open a saved export or Streamer.bot's own `actions.json`. You see every action before it is added, and a backup is made first. Actions become recipes with the same name, group, queue and options (Always Run, Random, Concurrent, Exclude from History).

Converted the same way: command triggers (with aliases and cooldowns), chat message, first words, sub, resub, gift sub and raid triggers; Send Message, Delay, Set Argument, If/Else, Get and Set Global (global and the viewer who ran it, `~name~` in text becomes `%global.name%`), Break, Run Action, Log, Comment and Groups.

Anything else is kept as a turned-off step that says exactly what it was and its settings, for example `Not imported from Streamer.bot: Core > Sounds > Play Sound. soundFile: oof.wav`. Streamer.bot triggers come over as the same trigger in Cuetra (see docs/streamerbot-triggers.md). Ones Cuetra does not receive live yet, like follows, cheers and channel point rewards, are listed in the import notes; they run from Simulate until that connection is built. A trigger Cuetra has no entry for (Spotify, TikTok and a few others) becomes the same kind of turned-off note at the top of the steps. The Import page lists every difference per recipe, such as If/Else Equals ignoring case in Cuetra. Timers and WebSocket servers are not imported.

Every AI step (`ai.reply`, `ai.ask`, `ai.summarize`, `ai.moderate`, `ai.command`) also takes `service`: `Default` (or empty), `Claude`, `ChatGPT` or `OpenRouter`, or a %variable% with one. Default is the AI service picked on Connections > AI services.

### Saved personalities

Personalities live in `Connections/ai-replies.json` under `personalities` (each a `name` and a `text`), with `default` naming the one AI reply uses when its step picks none. Edit them on Connections > AI services. Renaming one there renames it in every step that picks it. Recipes from before saved personalities used `useOwn: true` with `own` on AI reply: when recipes load, that text is saved as a personality named after the recipe and the step picks it by name. If AI flags a message takes no personality, because its answer has to be exactly OK or FLAG.

## Audio filters

`sound.play`, `tts.speak` and `tts.save` take `filters`, a JSON list run top to bottom. Each filter has a `type`, an `on` switch (`true`, `false` or a %variable%) and `settings`; every value is text, so any of them can be a %variable%.

```json
[
  { "type": "pitch", "on": "true", "settings": { "semitones": "-3 to 3" } },
  { "type": "echo", "on": "true", "settings": { "delay": "%echoDelay%", "repeats": "40", "mix": "50" } },
  { "type": "preset", "on": "true", "settings": { "preset": "Cave" } }
]
```

| Type | Settings |
|---|---|
| `pitch` | `semitones` -12 to 12, or a range like `-3 to 3` (a new pitch each play, the length stays) |
| `speed` | `percent` 50 to 200, or a range like `90 to 110` (the pitch stays) |
| `reverb` | `room` 0 to 100, `mix` 0 to 100 |
| `echo` | `delay` 20 to 1500 ms, `repeats` 0 to 90, `mix` 0 to 100 |
| `lowpass` | `cutoff` 100 to 12000 Hz |
| `highpass` | `cutoff` 40 to 5000 Hz |
| `telephone` | `mix` 0 to 100 |
| `distortion` | `drive` 0 to 100, `mix` 0 to 100 |
| `robot` | `tone` 20 to 300 Hz, `mix` 0 to 100 |
| `lofi` | `bits` 2 to 16, `rate` 2000 to 22050 |
| `preset` | `preset`: a preset's name or id from Voice > Audio filters (saved in `Voice/filter-presets.json`) |

A setting left out uses its default. A value out of range, a preset that does not exist, or more than 20 filters fails the step with the recipe's name.

A filter can also have a `weight` (a number from 0 to 1000, or a %variable%). It is left out by default, and then the filter always runs. Filters with a weight take turns: each time, one of them is picked by weight and the rest are skipped; 0 is never picked. Filters without a weight still always run. To sometimes play the clean sound, add `{ "type": "original", "weight": "2" }`: it takes turns with the weighted filters, and when it is picked none of them runs. With Echo at 1, that plays clean about two times in three.

```json
[
  { "type": "reverb" },
  { "type": "preset", "settings": { "preset": "Cave" }, "weight": "1" },
  { "type": "preset", "settings": { "preset": "Robot" }, "weight": "3" }
]
```

In anything read aloud, a filter's or preset's name in brackets turns it on for the words after it: `Hello [echo] can you hear me [echo] now plain`. The same tag again, or `[/echo]`, turns it off, and switching voice starts plain again, except for filters put just before the voice tag with nothing said or played between: `[echo] [Wallace] hi` echoes Wallace.

A filter tag can set values. One number sets the filter's main setting: how strong it is (`mix`) when it has one, otherwise its first setting. So `[echo 50]` is half-strength echo, `[pitch -3]` three semitones down, `[speed 120]`, `[low-pass 800]`, `[lo-fi 6]`. Name settings with `key=value`, like `[echo delay=300 mix=40]`, and use a range for a new value each time, like `[pitch -3 to 3]`. Settings you leave out use the filter's defaults. A value out of range is moved to the nearest end and Activity says so; a setting that does not exist or a value that is not a number is left out, with a note. `[echo 30]` while echo is on changes it instead of turning it off; `[echo]` alone or `[/echo]` turns it off. Presets take no numbers.

Viewers' messages use filter tags only when Voice > Viewer voices > Viewers can use filter tags is on (off by default), and never with numbers: `[pitch 12]` from chat works as plain `[pitch]`. Recipes, the Speak page and anything without a viewer can always use values. Tag filters run after the voice's own filters and the step's, and on [sound] tags that come after them. A voice wins over a sound, and a sound over a filter, when names are the same; a filter's full name wins over a voice whose name only starts with it.
