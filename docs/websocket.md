# WebSocket server

Cuetra's WebSocket server is a live two-way link for Stream Deck, Touch Portal, scripts, bots and your own browser pages. An app can list and run your recipes, fire custom events, hear what happens on stream as it happens, read variables and credits, and send chat.

It is off until you turn it on in Connections > WebSocket server. The address is `ws://127.0.0.1:8080/`, the same port Streamer.bot uses by default. If both run at once, pick another port on that page.

## The format

Cuetra answers in the request format Streamer.bot documents publicly at docs.streamer.bot/api/websocket, with recipes standing in for actions. Tools written for that format may work with Cuetra too, but only the requests below are built, and the `data` inside events is Cuetra's own (see "Events"). Anything else gets an error that names the request.

Send a JSON object with `request` and `id`. The answer has the same `id` and `status` of `ok` or `error`; an error also has `error` saying what went wrong.

```json
{"request": "DoAction", "id": "1", "action": {"name": "BRB scene"}, "args": {"minutes": 5}}
```

When an app connects, Cuetra sends `Hello` with `info` (name Cuetra, version, an instance id that stays the same) and, when a password is set, `authentication` with a `salt` and `challenge`.

| Request | What it does |
|---|---|
| `GetInfo` | Cuetra's name, version and instance id |
| `GetActions` | Every recipe: `id`, `name`, `group`, `enabled`, `subaction_count` (steps), `trigger_count` |
| `DoAction` | Runs a recipe by `action.id` or `action.name`. Each `args` entry becomes a variable (`%minutes%`), plus `%websocketClient%` |
| `ExecuteCodeTrigger` | Fires a custom event: `triggerName` is the event name a Custom event trigger listens for, `args` become variables |
| `GetCodeTriggers` | The custom event names your recipes listen for |
| `GetCommands` | Every chat command trigger: recipe `id`, `name`, `group`, `enabled`, and `commands` (the command and its aliases) |
| `Subscribe`, `UnSubscribe` | Start or stop hearing events: `"events": {"Twitch": ["ChatMessage", "Follow"], "Overlay": ["*"]}` |
| `GetEvents` | Every source and event name you can subscribe to, with sources named as Streamer.bot names them (`General`, `Twitch`) |
| `GetGlobals`, `GetGlobal` | Global variables, or one by `variable`: `name`, `value`, `lastWrite` |
| `GetActiveViewers` | Everyone who chatted in the last 30 minutes: platform, login, display name, role, subscribed, viewer groups |
| `GetBroadcaster` | Which platforms are connected, with the channel and account names |
| `SendMessage` | Sends `message` to chat. `platform` (twitch, youtube, kick) picks one; without it, the first connected chat. `bot: false` sends as you |
| `GetCredits`, `ClearCredits`, `TestCredits` | This stream's credits, clear them, or add a few test names |
| `Authenticate` | Answers the password challenge (below) |

## Events

After `Subscribe`, matching events arrive as:

```json
{"timeStamp": "2026-12-25T15:53:16Z", "event": {"source": "Twitch", "type": "ChatMessage"}, "data": {"user": {"login": "ava", "display": "Ava"}, "message": "hello there"}}
```

- `source` is the platform (Twitch, YouTube, Kick, Obs, Streamlabs, Meld), `Cuetra` for Cuetra's own events (credits, webhooks, timers and so on), or `General` for custom events.
- `type` is the trigger's name without spaces: Chat message is `ChatMessage`, Follow is `Follow`. `GetEvents` lists them all.
- `Overlay` events are every Send to overlay step and every event Cuetra sends to its overlay pages (alerts, wheel, credits). Their `type` is the event name and `data` is what the page gets. So a Send to overlay step in a recipe reaches your WebSocket apps too.
- `"*"` hears every event of a source.
- `data` holds the user (`login`, `display`, `id`, `platform`, `roles`), the `message` when there is one, every variable the event carries, and `cuetraSource` and `cuetraType` (Cuetra's own names). Event fields are Cuetra's, not Streamer.bot's.
- Simulated events (Simulate in the recipe editor) are never sent: apps hear only what really happened.

## Password

With Ask for a password on, an app must answer the challenge from `Hello` before anything else (or, with Password for everything off, before `SendMessage`):

1. `secret = base64(sha256(password + salt))`
2. `authentication = base64(sha256(secret + challenge))`
3. Send `{"request": "Authenticate", "id": "1", "authentication": "..."}`

Three wrong answers close the connection, and each one shows in Activity. The password is saved encrypted on this PC and never shown again.

## Who can connect

- Only this PC, unless Other PCs on your network is on, and that needs a password. Windows may ask to let Cuetra through the firewall.
- Web pages from other sites can never connect: Cuetra refuses any page whose origin is not this PC, a file, or a browser extension. Your own pages served by Cuetra (port 18764) and OBS browser sources with local files are fine.

## Sending to apps from recipes and scripts

- The **Send to WebSocket apps** step (Add > Overlays) sends a message to every connected app past the password, the way Streamer.bot does:
  - Apps subscribed to `General.Custom` (Streamer.bot client pages subscribe to it when they call `client.on('General.Custom', ...)`, and so does `{"General": ["*"]}`) get it as that event. A JSON message is parsed into `data`; any other text is `data` as a string:
    ```json
    {"timeStamp": "2026-12-27T15:53:16Z", "event": {"source": "General", "type": "Custom"}, "data": {"context": "AlertCogGW", "event": "show"}}
    ```
  - Apps that did not subscribe to it get the text exactly as written, with no event around it, so simple apps that only read text keep working.
- Must be JSON (on by default) fails the step when the message is not valid JSON. It sets `%websocketSent%` to how many apps got it.
- C# scripts: `CPH.WebsocketBroadcastJson(data)` and `CPH.WebsocketBroadcastString(data)` do the same, with no %variables% filled in (docs/scripting.md).
- The **Send to overlay** step reaches apps too, as an Overlay event, for apps that subscribed.
- With the server off, nothing is sent and Activity says so. Simulate sends nothing.

## Triggers

- **WebSocket app connected** and **WebSocket app left** (Core > WebSocket server) run recipes with `%websocketClient%` and `%websocketFrom%`.

## Not built yet

- Streamer.bot's per-event data fields (Cuetra sends its own).
- WebSocket clients (Cuetra connecting out to another app's server).
- Requests not in the table above, such as emotes, user pronouns and the Streamer.bot-only connection requests.

## Custom WebSockets

Connections > Custom WebSockets is separate from this server. It holds your own WebSocket servers, for overlays and tools that speak their own messages, and WebSocket clients that connect Cuetra to a game or app. Messages arrive as triggers (WebSocket Custom Server Message with `%data%` and `%wsSessionId%`, Websocket Client Message with `%message%`), and the Send to WebSocket server and Send to WebSocket client steps answer. Custom servers listen on this PC only and refuse pages from other sites.
