# Architecture

## The spine

```
Platform adapter            Core                                         Effects
(Twitch IRC, simulator) --> ChatHub --> EventBus --> RecipeRuntime --> steps --> ChatHub.SendAsync --> adapter
                                                         |                 \--> PointsLedger
                                                         +--> ActivityLog (every decision, by run id)
```

If this loop is not reliable, nothing else matters. Everything else feeds it or steers it.

## Projects

- **Cuetra.Core** owns all rules. `ShowHost` is the composition root that every surface creates: desktop app, runner, tests.
- **Cuetra.Twitch** turns Twitch IRC into `ChatMessage`s and `ShowEvent`s and implements `IChatConnection` for sending. `TwitchIntegration` wires it into a `ShowHost` and owns settings and sign-in.
- **Cuetra.YouTube** reads YouTube live chat by asking the Data API v3 every few seconds (YouTube has no push for chat), turns chat items into `ChatMessage`s and `ShowEvent`s, and implements `IChatConnection` for sending. `YouTubeIntegration` owns settings, the Google sign-in (loopback address, PKCE) and the connection.
- **Cuetra.Kick** reads a channel's chat room from the live feed kick.com's own page uses (a Pusher websocket, no sign-in; the feed key is asked for on every connect because Kick changes it) and sends through Kick's official public API. `KickIntegration` owns settings, the Kick sign-in (fixed loopback address, PKCE, through `Cuetra.Core.Net.OAuthLoopback`, which YouTube uses too) and the connection.
- **Cuetra.Tips** receives StreamElements and Streamlabs tips over each service's own WebSocket. `TipConnection` owns the token, reconnecting and the list of tips already seen; a class per service speaks its protocol. `TipServices` holds both for the desktop app and the runner.
- **Cuetra.Mcp** is the AI assistants server: MCP over HTTP on 127.0.0.1, with a key. It only carries calls; the tools and their permission switches are `Cuetra.Core.Ai.AiTools` and `AiSettings`, which use the same RecipeStore, runtime and code checks as the app's pages.
- **Cuetra.Obs** speaks OBS WebSocket v5. `ObsSession` is one session; `ObsClient` keeps one going without a window (runner, tests); the desktop page wraps the same session. Streamlabs Desktop (`StreamlabsSession`, pipe or Remote Control) and Meld Studio (`MeldSession`, Qt WebChannel) live here too: each session reports through an `AppListener`, `StreamAppClient` keeps one going without a window, and the desktop pages wrap the same sessions.
- **Cuetra.Presentation** holds view models with no WPF types. `IShellServices` is the only thing the UI provides (dispatch to the UI thread, open folder, open URL, copy).
- **Cuetra.Desktop** is XAML plus glue.
- **Cuetra.Runner** is the same host in a terminal.

## Key decisions

**One envelope.** Every input becomes a `ShowEvent { Source, Type, Actor, Channel, Text, Data, Simulated }`. Recipes match on Source and Type. Adapter extras go in `Data` and become variables, but never overwrite the standard names (`user`, `userId`, `message`, and so on).

**Matching never waits for runs.** `HandleEventAsync` decides, stamps cooldowns under a lock, enqueues, and returns. A slow recipe cannot delay chat ingest or other recipes.

**Queues.** A blocking queue has a single consumer, so its runs never overlap and keep arrival order. Everything else starts immediately. Each run has a timeout (2 minutes by default) and is cancelled on shutdown.

**Recipes are files.** One JSON file per group (`GroupFiles`), so they can be read, diffed, shared and fixed in a text editor without one giant file. Saving edits the file as a JSON tree, so a recipe that failed to load is never dropped when its neighbour is saved. Load validates everything and reports problems by file and recipe id; a broken recipe never takes the others down. `Load` swaps the whole set atomically; runs in progress finish on the old definitions.

**The ledger is the truth for points.** Each change is one appended JSON line, flushed to disk before the in-memory balance changes. Balances are rebuilt by replaying the ledger at startup. One lock covers check and spend, so two redeems at once cannot overdraw.

**Self messages never trigger recipes.** Our own sends are shown in chat (Twitch does not echo them) but are not published as events, which makes reply loops impossible.

**Simulated means simulated.** Simulated events run the real recipes, but `chat.send` and the points steps detect the flag and only log what they would have done. A made-up viewer's id starts with `sim-`, but their login can be a real person's, so `RecipeRuntime.Enqueue`, which every recipe run passes, turns any run for a simulated event or viewer into a simulation. A run set off from a simulated line, viewer or event in chat is also marked `Practice`: it never changes points, variables, goals, groups or viewer history, also with Update leaderboards and stats live on. The mark follows the run into other recipes, custom events, votes, voices and sounds (`PracticeScope`). `PracticeSteps` is the one place that says what each step kind does in such a run: for real when its effect stays on this PC (overlays, sound, voice, scenes), simulated without a word, simulated with a note in chat, or left out. A kind that is not listed there is left out, so list a new step when you add it. `ChatSlash` only tries out a typed command about someone who is in chat as a simulated viewer.

**Nothing fails silently.** Unknown step kinds and missing args are caught at load. Unknown variables are left visible in the output and warned about. Every failure is an Activity error naming the recipe and the reason.

## Adding a step

Implement `IStepHandler` (Kind, Summary, Validate, ExecuteAsync) and register it in `BuiltInSteps.All()` or at runtime with `StepRegistry.Register`. Validate catches mistakes at load time. Throw `StepException` with a message a streamer can act on. Check `ctx.Simulated` before any side effect outside Cuetra. Add tests.

## Adding a platform

Implement `IChatConnection`, push incoming messages into `ChatHub.IngestAsync`, publish other events on the `EventBus`, register the connection with `ChatHub.Register`. Test it against a local fake server the way `TwitchConnectionTests` does.

## Adding something goals can count

Implement `IGoalSource` (platform, name, kind, whether it works now, what an event is worth) and hand it to `GoalService.AddSource`. A tip service publishes its tips as `ShowEvent`s and reads them in `Read` as a `GoalGain` with the amount and currency. Each event counts once, so drop a tip the service sends again before publishing it. Set `Test` for a test tip: it never counts. Call `GoalService.SourcesChanged` when the service connects or drops, so the page says so. Goals that count every platform pick the new source up by themselves. `TipGoalSource` is the one for StreamElements and Streamlabs.
