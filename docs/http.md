# HTTP server

Connections > HTTP server answers the requests Streamer.bot's HTTP server documents, so tools made for it work with Cuetra. It is off until you turn it on; once on, it starts again each time Cuetra opens.

- Address: `http://127.0.0.1:7474/` by default. Host `127.0.0.1` is this PC only; `0.0.0.0` lets other PCs on your network in, and then anyone on your network can run your recipes.
- Connections > AI assistants also uses 7474 by default. If both are on, give one of them another port. Streamer.bot uses 7474 too.
- Web pages from other sites are turned away (403), so a page you visit cannot run your recipes. Pages on this PC (localhost, files, browser extensions) get in, with the CORS headers a browser needs.

## Requests

| Request | What it does | Answer |
|---|---|---|
| `POST /DoAction` | Runs a recipe. Body: `{"action": {"id": "..."}}` or `{"action": {"name": "Hello"}}`, with optional `"args": {"who": "Bo"}`. Each arg becomes a variable, like `%who%` | `204`. `404` with `{"error": ...}` when there is no such recipe, `400` when it is turned off or the body is not JSON |
| `GET /GetActions` | Lists the recipes | `{"actions": [{"id", "name", "enabled", "group"}]}` |
| `GET /GetCredits` | The credits, in Streamer.bot's shape: `Events` (Follows, Cheers, Subs, GiftSubs, Raided, RewardRedemptions and the rest), `User` (Moderator, Subscriber, VIPs, Users), `TopBits.All` (`name`, `bits`) | JSON |
| `GET /TestCredits` | The same shape filled with made-up names. Your real credits do not change | JSON |
| `GET /ClearCredits` | Clears the credits | `204` |
| `GET /ClearFirstWordsCache` | Everyone's next message counts as their first again | `204` |

Request names are not case sensitive.

## Shared folders

Share a folder at a one-word address, like `files`, and its files are at `http://127.0.0.1:7474/files/logo.png`. An address that ends in a folder serves its `index.html`. A single file can be shared too: `song` for `C:\Stream\now.txt` is at `http://127.0.0.1:7474/song`. Nothing outside the shared folder is ever served. Files up to 64 MB.

Streamer.bot's own docs do not say yet how its mappings behave, so this is Cuetra's reading of the Mappings setting.

Example:

```
curl -X POST http://127.0.0.1:7474/DoAction -H "Content-Type: application/json" -d "{\"action\":{\"name\":\"Hello\"},\"args\":{\"who\":\"Bo\"}}"
```

## UDP server

Connections > UDP server listens on port 4242 (Streamer.bot's default) on every network card, because UDP tools often broadcast. Anything on your network can send to it, so turn it off when you do not use it.

- `{"request": "DoAction", "action": {"name": "Hello"}, "args": {"who": "Bo"}}` runs a recipe, like the HTTP DoAction. Give `action.id` or `action.name`. `%udpFrom%` is the sender's address. Nothing is sent back; a missing or turned-off recipe shows in Activity.
- Any other message fires the UDP message received trigger: `%udpMessage%` is the text, `%udpFrom%` and `%udpFromPort%` the sender, and a JSON message also gives its fields, like `%score%` or `%player.name%`.
