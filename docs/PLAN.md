# Plan: make Cuetra a professional tool

Written 23 December 2026, after going through every page of the running app. For the owner to review before anything is built. Once agreed, each numbered slice is built and tested one at a time (AGENTS.md rule 1), and `docs/STATUS.md` stays the only status document.

The goal: easy for a beginner on day one, fast for a veteran on day three hundred, and flexible enough for any setup, including two PCs and remote PCs.

## 1. What is wrong today (found in the running app)

Every page has the same root problem: each one was built on its own, with its own layout, colors and way of saving. Concretely:

**Everywhere**
- No shared page anatomy. Some pages put the main button above the title (Run History), some cram a whole form into the toolbar (Queues), some have no header at all (Streamlabs Desktop before today).
- Labels are nearly invisible: dark gray on dark gray, and they overlap their fields (OBS host, port and password).
- Unstyled controls slip through: the OBS password box is bright white in the dark theme.
- Accent red is used for everything: trigger text, every toggle, the selected row, the main buttons. Nothing stands out because everything stands out.
- Pages fade in slowly. A page can be blank for about a second after you click it.
- Clicking a sidebar group (Recipes & Queues, Platforms, Services) opens an empty page.
- Sidebar groups never close, so the sidebar needs scrolling at normal window sizes.
- Screen readers hear every sidebar item as "Cuetra.Presentation.NavNode"; icon buttons have no names.
- Empty lists show nothing at all (Run History), not even "Nothing has run yet".

**Home**: a big logo banner and four shortcut tiles. It says nothing about the show: are Twitch and OBS connected, what ran last, did anything fail.

**Recipes**: closest to Streamer.bot, but the right side is cramped (the Triggers table cuts its headers to "Trig" and "Crite"), trigger names are red text, and a category and folder with the same name show twice.

**Commands**: read only. You cannot add a command, turn one off, or change who can use it here. In Streamer.bot this is a full editor in its own right.

**Queues**: the create form lives in the toolbar; the hint "Right-click a queue to edit" is almost invisible.

**Simulate**: three different Simulate entry points (top bar, this page, inside a recipe). The page only knows about six event types out of 449 triggers.

**Platforms**: the hub cards do not show whether anything is connected. The order changes between the hub and the sidebar. OBS, Meld and Streamlabs Desktop each connect a different way (switch plus Apply, Connect and Disconnect buttons, checkbox plus Save and apply). The top bar says "Partially connected (1/1)".

**Twitch**: the first thing a streamer sees is a developer warning about a missing Client ID. The long "Twitch features" list with Works badges belongs in docs, not in settings.

**Settings**: starts with a second copy of the OBS connection form.

## 2. Design rules for every page (the design system)

These come first because every later slice uses them.

1. **One page anatomy**: title and one line of help, then a toolbar (main action on the left, search, filters, an overflow menu on the right), then content, with a real empty state ("No queues yet. New queue") and a real error state.
2. **One connection template** for every platform: a status card at the top (Connected / Connecting / Off / Problem, with the account or address and the last error in plain words), Connect and Disconnect, then a clean settings form, then a Test button. OBS, Streamlabs Desktop, Meld, Twitch and every future platform look and behave the same.
3. **One save model**: changes save as you make them, with "Saved" feedback and Undo (Ctrl+Z). No more Apply, Save and apply, Save queue buttons that mean different things on different pages.
4. **Color has a job**: accent only for the main action, selection and focus. Status uses its own colors (green ok, amber warning, red problem). Toggles are neutral when on and accent only on focus. Trigger names are normal text with a small source icon.
5. **Forms**: label above the field in readable contrast, fields sized to their content (a port is 8 characters wide, not the whole window), inline validation that says what to type, show and hide for passwords.
6. **Density**: a Compact option in Settings (28 pixel rows) for veterans; the default stays comfortable.
7. **Speed**: page changes are instant (no fade over 100 ms). Lists stay smooth with thousands of rows.
8. **Accessibility**: every control has a name, visible keyboard focus, AA contrast in both themes.

## 3. Two paths through the app

**Beginner, first ten minutes**
1. First launch opens a setup guide, not an empty app: Sign in with Twitch (one click once the Client ID is built in), then Cuetra looks for OBS, Streamlabs Desktop and Meld on this PC and offers to connect the one it finds.
2. Pick starter recipes from a gallery (welcome message, raid thanks, hydrate timer, points), each with a one-line description and a preview.
3. "Try it": fires a simulated chat message and shows, step by step, what the recipe did.
4. Home becomes a dashboard: connections with status, what ran recently, anything that failed with a Fix button, quick tests.

**Veteran, every day**
- **Ctrl+K command palette**: jump to any recipe, page, setting or step; run any test.
- **Shortcuts everywhere**: Ctrl+N new recipe, F2 rename, Ctrl+D duplicate, Delete, Ctrl+F filter, Ctrl+Z and Ctrl+Y undo and redo, arrow keys and Enter in every list.
- **Multi-select and bulk edit**: select 20 recipes, move them to a category, change their queue, turn them all off.
- **Right-click on everything**, with the same menu order across pages.
- **Saved views**: columns you choose, sorting and filters remembered per list.
- **Recipe sets**: switch a whole group of recipes on or off together ("Just Chatting", "Gaming", "Subathon").
- **Live debugger**: Run History opens a run and shows every step with the variables it saw and what it changed.
- **Version history per recipe**: see what changed and roll back.

## 4. Two PCs, remote PCs, any setup

Today Cuetra talks to one OBS on one address. A two-PC streamer needs Cuetra on the streaming PC to control OBS there, play sounds and press keys on the gaming PC, and react to a Stream Deck plugged into either.

1. **Named connections**: as many OBS, Streamlabs Desktop and Meld connections as you like, each with a name and an address ("Stream PC OBS" at 192.168.1.20). Steps pick which one, defaulting to the first.
2. **Cuetra Link**: run Cuetra on the second PC in Link mode. Pair the two with a six-digit code shown on screen (no typing IP addresses unless you want to). Links are encrypted. Then any step that touches a PC gets a "Run on" choice: This PC or Gaming PC. That covers play sound, press keys, run a program, read and write files, hotkey triggers and anything new.
3. **Remote dashboard**: open a page from a phone or a laptop on the same network (paired the same way) to see Activity, turn recipes on and off, fire tests and read chat.
4. **Away from home**: start with LAN plus a guide for private networks like Tailscale. A hosted relay comes later only if streamers ask for it.
5. **Cuetra's own API**: a local WebSocket and HTTP server, documented, so Stream Deck, Touch Portal, Companion and custom tools can run recipes and read variables. Streamer.bot has this; Cuetra needs it for "any setup".

## 5. Missing options, compared with Streamer.bot

Streamer.bot has about 400 sub-actions in 14 categories; Cuetra has about 60 steps. Built in order of what streamers use most:

| Order | Area | Steps to add |
|---|---|---|
| A | Twitch channel | Set title and category, create clip, stream marker, send shoutout, start and cancel raid, run and snooze ads, announcements, pin chat message, clear chat, chat modes |
| A | Twitch moderation | Timeout, untimeout, ban, unban, warn, add and remove VIP and moderator, shield mode |
| A | Twitch rewards, polls, predictions | Create and update rewards (cost, title, prompt, cooldown, enabled, paused), redemption status, create and end polls, create, lock, resolve and cancel predictions |
| A | Logic and flow | Switch, While loop, Break and Continue, Get random number, weighted random (exists), run recipe and wait |
| B | Files and network | Read lines, random line, specific line, write to file, file exists, fetch URL (GET and POST with headers), basic webhook, UDP send |
| B | Computer | Run a program, keyboard press, toast notification, play sound from folder |
| B | OBS more | Screenshot, replay buffer, record chapter, browser source URL, image and media source file, text source, media play and pause, source audio tracks, random source or filter, raw request |
| B | Streamlabs Desktop and Meld more | Matching items from their APIs: filters, text, browser URL, screenshot, clip, effects, staged scenes |
| C | Quotes, counters, credits | Add, get, delete quote; counters; end of stream credits |
| C | Voice | Text to speech (Windows voices first), voice control commands |
| C | Code | Execute C# code, for anything the list does not cover |
| C | Other platforms and services | YouTube, Kick, StreamElements, Streamlabs, Ko-fi, Discord webhook, VTube Studio, Voicemod, Elgato |

**Options Cuetra should have that Streamer.bot does not**
- A step tester: run one step on its own with sample variables.
- Plain-language errors with a Fix button ("OBS rejected the scene name Gamplay. Did you mean Gameplay?").
- Name pickers that read from the connected app (choose the OBS scene from a list instead of typing it).
- Recipe templates and a shareable recipe gallery.
- Per-recipe run statistics: how often it ran, average time, last failure.
- A health check before going live: connections, sign-ins and recipes that would fail.

## 6. Order of slices

Each slice ends with tests, an updated STATUS.md, a build that passes, and something the owner can click and judge.

1. **Design system and connection template**: shared styles, readable forms, the color rules, instant page changes, accessibility names. OBS, Streamlabs Desktop, Meld and Twitch moved onto the one connection template. Biggest visible change for the least risk. *Done 23 December 2026, except the Twitch page itself: Twitch has its status card data and shows on the Platforms page and top bar, but its page (two accounts, sign-in) still needs moving onto the card. That carries into slice 2.*
2. **Navigation and Home**: sidebar groups that work, a Home dashboard with real status, the first-run setup guide and the starter gallery.
3. **Recipes page**: roomier triggers and steps, name pickers from connected apps, multi-select and bulk edit, keyboard shortcuts, undo.
4. **Commands editor**: add, edit, turn on and off, permissions, cooldowns and aliases right on the page.
5. **Named connections** (prerequisite for two PCs).
6. **Cuetra Link and the remote dashboard**.
7. **Steps by order A, then B, then C** from section 5, a group per slice.
8. **Cuetra's own WebSocket and HTTP API**.

## 7. Questions for the owner

1. Is slice 1 (design system plus one connection template) the right first slice, or would you rather start with Recipes because you spend the most time there? *Answered: design system first.*
2. Two-PC: is the main setup Cuetra on the streaming PC controlling the gaming PC, or the other way round?
3. Save model: are you happy with "changes save as you make them, with Undo", or do you want an explicit Save like today?
