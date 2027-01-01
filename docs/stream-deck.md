# Stream Deck

Cuetra talks to an Elgato Stream Deck through its own Stream Deck plugin and a Stream Deck server. Keys and dials run recipes. Recipes change titles, backgrounds, switch states and indicator values.

This follows Streamer.bot's public Stream Deck plugin docs at [streamdeck.streamer.bot](https://streamdeck.streamer.bot/) and the public sub-action pages on [docs.streamer.bot](https://docs.streamer.bot/api/sub-actions/elgato/stream-deck). Streamer.bot does not publish the messages its plugin sends on port 8059, so Cuetra's plugin speaks the protocol on this page. Streamer.bot's official plugin cannot connect to Cuetra.

The WebSocket server on port 8080 is a different door. Streamer.bot's Stream Deck plugin does not use it, and neither does Cuetra's.

## Set up

1. Open Controls > Stream Deck. Turn the server on. Leave host `127.0.0.1` and port `8059` unless Streamer.bot is already using that port. Use `0.0.0.0` when the Stream Deck software runs on another PC on your network.
2. Open the plugin folder from that page. Copy `com.cuetra.streamdeck.sdPlugin` into `%AppData%\Elgato\StreamDeck\Plugins`, then restart the Stream Deck software.
3. Drag an Action key onto a slot. The plugin already talks to Cuetra on this PC at 127.0.0.1 and port 8059. Pick a recipe from the list.

The plugin is not on the Elgato Marketplace. Real Stream Deck hardware has not been tried yet.

## Cuetra keys

These keys are Cuetra's own. They are not on Streamer.bot's Stream Deck plugin.

- **Look from Cuetra.** An Action key draws the recipe's icon and color, or its folder or group look when the recipe has none. Built-in icons, imported SVG files, and icones.js.org icons all show on the key. A Switch, Hold or Momentary key is colored when it is on, and a darkened black and white key when it is off. Timer, Mode, Tag and Voice keys do the same for running, the current mode, a tag that is on, and speech that is not paused. The recipe list in the property inspector names the type and the live state, grouped the way Recipes is. Type to find a recipe. Press runs it. Hold and release turns a Switch, Hold or Momentary on while the key is held and off when you let go. The key title follows the recipe type: On or Off for a Switch, Hold or Momentary, the state name for a Cycle or Stages recipe, the count for a Counter, the last card for a Deck, Running or Ready for a Timeline, Router for a Router, and the time left while a Hold is on or a stage is about to move on. A press does what Run does for that type: a Switch flips, a Cycle or Stages recipe goes to the next state, a Hold turns on, a Momentary flips, a Counter adds Count by, a Deck draws a card, a Timeline starts. A second press starts a running Timeline from the top. To stop a Timeline, put `stateDo=stop` in Arguments. A Router key needs the value it routes on, like `input0=airhorn`. The look updates as soon as the recipe changes, and Hold and stage clocks update every second.
- **Timer.** Pick a timer. The key shows its live time. Press to start or pause, or set the press to Reset.
- **Voice.** Pause or resume speech, skip the line being read, or stop the queue. The key shows Paused or how many lines wait.
- **Mode.** Pick a stream mode from Modes, or Normal. Press to switch the stream to that mode. The current mode lights the key.
- **Tag.** Pick a tag from Modes > Tags. A press pauses every reward with that tag, and the next press resumes them. The key lights while they are on.

## Keys and dials

The plugin lists the same five controls Streamer.bot documents:

- **Action**: Key-Down, Key-Down (Long Press) after about 800 ms, and Key-Up. Always sends `%sdButtonId%`.
- **Action Switch**: Toggle On and Toggle Off. Always sends `%sdButtonId%` and `%state%` (`0` or `1`).
- **Status Indicator**: the same presses as Action, plus a Sparkline Chart, Value or Text display. Always sends `%sdButtonId%` and `%value%`. Set Value updates it.
- **Action Dial** (Stream Deck +): Dial Rotate Up, Dial Rotate Down, Dial Press, Dial Release, Touch (Tap), Touch (Hold). Always sends `%sdButtonId%`.
- **Control Dial** (Stream Deck +): the same six interactions. Always sends `%sdButtonId%`, `%value%` and `%ticks%`. Dial Settings: Value Indicator, Value or Text, Current Value, Min, Max, Step.

The property inspector is a short two-column form, like Streamer.bot's. A new key gets a Button ID at once, with Copy and Reset. Background is a color and an image on one row. The connection picker is Any Connection, with how many Cuetra instances are online. Action keys use Press, Release and Hold tabs. Hold is a long press of about 800 ms. An Action Switch uses Off and On tabs. Each tab picks a recipe from the dropdown and holds its own arguments. The locked `sdButtonId` row is always sent. Host, port, extra instances, Number Locale, Import and Export sit under Global Settings, Import and Export, not on the key form.

Copying a key keeps the old ID until you press Reset. Give several keys the same ID and a recipe step changes all of them. Hold and release stays as a Cuetra extra for Switch, Hold and Momentary recipes. The recipe list fills as soon as Cuetra answers, even while icones.js.org icons are still downloading.

## Recipe steps

Add step > Stream Deck:

| Step | What it does |
|---|---|
| Set Title | Sets the title. Optional State for an Action Switch. |
| Set Background | Image, color, or both. Image can be a full path, a URL, a data URI or SVG. Optional State. |
| Set State | Sets state `0` or `1`. |
| Toggle State | Flips between `0` and `1`. |
| Set Value | Sets a Status Indicator or Control Dial. `+=1`, `-=1`, `*=2` and `/=2` change a number. An empty value resets a sparkline. |
| Show OK | Flashes a check mark. |
| Show Alert | Flashes a warning. |

`%variables%` work in every field. Simulated runs send nothing. If the server is off, or no plugin is connected, the step fails and Activity names the Button ID.

The nine Stream Deck MCP sub-actions (Execute MCP Action, Get Action Info, Get Device Info, Get Visible Page, Set Action Icon, Set Action State, Set Action Title, Set Device Brightness, Switch Profile) are not built. Their public pages still say Documentation Needed.

## Server protocol

Connect to `ws://host:port/`. Cuetra sends `{ "event": "hello", "info": { "name": "Cuetra", "version": "...", "instanceId": "..." } }`.

Requests are JSON objects with `request` and `id`. Replies carry the same `id` and `status` `ok` or `error`.

| Request | What it does |
|---|---|
| `GetInfo` | Name, version and instance id. |
| `GetActions` | Recipes as `actions`: `id`, `name`, `group`, `folder`, `enabled`, `type`, `state`, `display`, `on`, `onOff`, `lit`, `icon`, `color`, `lookIcon`, `lookColor`, `iconSvg`, `subaction_count`, `trigger_count`. |
| `GetShow` | Recipes, timers, stream modes, the current mode, tags and the speech queue, for the Cuetra keys. |
| `DoAction` | Runs a recipe by `action.id` or `action.name`. `args` become variables. `buttonId` becomes `%sdButtonId%`. |
| `DoTimer` | `timer` is a timer id or name. `press` is `toggle` (default), `start`, `pause` or `reset`. |
| `DoVoice` | `action` is `toggle`, `pause`, `resume`, `skip` or `stop`. |
| `DoMode` | `mode` is a stream mode from Modes, or Normal. |
| `DoTag` | `tag` is a tag from Modes > Tags. Leave `state` empty to pause every reward with the tag, or resume them when they are all paused. `state` `pause` (or `off`) pauses and `resume` (or `on`, `auto`) resumes. The answer's `state` is `paused` or `on`. |
| `StreamDeckInfo` | The plugin sends `devices`. Fires Stream Deck Info. |
| `ResolveImage` | Turns a path, URL, data URI or SVG into a data URI the plugin can draw. |

Recipe steps push `{ "event": "setTitle" | "setBackground" | "setState" | "toggleState" | "setValue" | "showOk" | "showAlert", "buttonId": "..." }` to every connected plugin.

While a plugin is connected, Cuetra also pushes `{ "event": "live", ... }` with the same fields as `GetShow` whenever a recipe state, timer, stream mode, tag or the speech queue changes, and as a timer's shown time changes.

Pages from other sites get 403. Settings live in `Connections/streamdeck.json`. A broken file is never written over.

## Triggers

Stream Deck Connected, Stream Deck Disconnected and Stream Deck Info fire live when a plugin joins, leaves or sends device info. They carry `%streamDeckClient%` and `%streamDeckFrom%`. Info also carries `%streamDeckInfo%`.

## What this does not match

- Streamer.bot's official plugin and its unpublished wire protocol.
- Secure connections. The v1.1.0 changelog names them, and neither the setup page nor any public protocol describes host, port or certificate fields.
- A Marketplace installer. You copy the plugin folder.
- Mac. Cuetra is a Windows app.
- Stream Deck MCP sub-actions, Camera Hub, Wave Link, Studio and Control Center.
