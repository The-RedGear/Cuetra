# Mods

A mod adds things to Cuetra that are not built in: its own steps for recipes, its own triggers, its own pages under **Modded** in the left bar, its own saved data, and code that reacts to what happens on stream. Use one when a system is too big for a Run C# step but is not something every streamer needs, like a voucher system or a discount system.

The example mod, **Vouchers and Discounts**, is in the `mods/vouchers` folder of this repository. Read it next to this page. The **Spotify** mod in `mods/spotify` ([docs/spotify.md](spotify.md)) shows a mod that signs in to a web service, keeps the sign-in with `Show.Secrets`, and checks on it with `tick`.

## Using a mod

1. Copy the mod's folder into `UserData/Mods`, so you have `UserData/Mods/vouchers/mod.json`.
2. In Cuetra, open **Modded > Mods** and press **Read mods again** (or restart Cuetra).
3. Read what the mod may do and what it adds, then turn its switch on. Cuetra asks once more, listing what it may do.
4. Its steps show in the recipe editor under **Add > Modded**, its triggers under **Add trigger > Modded**, and its pages under **Modded** in the left bar, or in the place the mod picked. Everything shows at once, no restart needed.

A mod's page can sit in any place in the left bar that lists pages. To move one, open it, press the page's menu and pick **Show in**. Cuetra remembers where you put it. The search bar finds mod pages by their title, the mod's name and the mod's own search words.

A new mod always starts turned off. Turning one off stops it at once, and Cuetra remembers it stays off. Each mod's saved data lives in `UserData/ModData/<mod id>`, so replacing a mod's folder with a newer version keeps it. Deleting a mod's folder leaves its data alone.

### What a mod may do

A mod lists what it needs in `mod.json`. It can only do what is on that list, and only after you turn it on and say yes:

| Need | On the Mods page | Lets it |
|---|---|---|
| `chat` | Send chat messages | Send a message to chat |
| `variables` | Read and change your variables | Read and set global variables and viewer variables |
| `points` | Read and change viewers' points | Read, add and take away points |
| `viewers` | See who is in chat | List the viewers in chat now, and find a viewer by name |
| `events` | See everything that happens on stream | Get every event it asks for (chat, subs, raids and more) |
| `pngtuber` | Use your PNG Tuber | Run every PNG Tuber step, read the PNG Tuber, and get every PNG Tuber trigger (no need to list them in `events`) |
| `library` | See your chat commands, rewards, recipes and tags | List your chat commands, rewards (with tags and cost), recipes that have a trigger, and the tags rewards and commands share. It cannot change any of them |

Every mod may also keep its own saved data and secrets, check on things every few seconds (`tick`) and fire its own triggers without asking.

When a new version of a mod asks for something it did not before, Cuetra keeps it off and says so in Activity. Turn it on again on the Mods page to allow it.

A mod is C# code that runs on your PC, in its own process, with your Windows account's rights. The list above is what Cuetra lets it do through Cuetra, not a sandbox: a mod could still read files or reach the internet on its own. Turn on only mods from people you trust, the same as any program you download.

### When a mod breaks

A broken mod never takes Cuetra down. It stops, and Activity says which mod and why, under **mods**:

- A `mod.json` with a mistake: "The mod in Mods/vouchers cannot load: two steps are called "give"." Fix the file and press **Read mods again**.
- Code that does not compile: the file and line, like "Vouchers.cs line 40: ...".
- A mod that crashes or stops answering for 10 seconds is stopped, and Cuetra starts it again on its own: after 2 seconds, then 10, then 30. Activity says each time. A mod that stops a fourth time within 10 minutes stays stopped, and its steps fail with a readable message until you press **Start again** on the Mods page.
- A mod that tries something it did not ask for: "Vouchers and Discounts may not send chat messages: add "chat" to "needs" in mod.json, then turn the mod on again."
- A recipe that uses a step of a mod that is off fails that step: "Vouchers and Discounts: Give voucher: The mod Vouchers and Discounts is turned off. Turn it on on the Mods page."

### Simulate

When a recipe is simulated, its mod steps run, but nothing is kept: chat is simulated, and setting variables, changing points or saving data each write a "[simulated] ... would ..." line to Activity instead. Triggers a mod fires during a simulated run are simulated too.

## Making a mod

A mod is a folder in `UserData/Mods` with a `mod.json` and one or more `.cs` files (subfolders are fine). Cuetra compiles them itself the first time the mod starts, and again after any file changes or a Cuetra update. You do not need Visual Studio.

```
UserData/Mods/
  vouchers/
    mod.json
    Vouchers.cs
    Discounts.cs
```

### mod.json

`mod.json` is JSON. `//` comments are allowed.

```json
{
  "id": "vouchers",
  "name": "Vouchers and Discounts",
  "version": "1.0.0",
  "author": "RedGear",
  "description": "What it does, in a sentence or two for a streamer.",
  "api": 1,
  "icon": { "svg": "logo.svg", "color": "#FFFFFF", "tile": "#E5484D" },
  "needs": ["chat", "variables", "viewers"],
  "events": [],
  "tick": 5,
  "steps": [
    {
      "id": "give",
      "title": "Give voucher",
      "description": "What it does and which %variables% it sets.",
      "settings": [
        { "name": "item", "label": "Item", "required": true, "help": "Shown behind a ? icon." },
        { "name": "count", "label": "How many", "type": "number", "default": "1" },
        { "name": "announce", "label": "Say it in chat", "type": "switch", "default": "true" },
        { "name": "mode", "label": "Mode", "type": "choice", "choices": ["Add", "Replace"] }
      ]
    }
  ],
  "triggers": [
    { "id": "voucher-given", "title": "Voucher given", "description": "A viewer got a voucher.", "viewer": true, "variables": ["voucherItem"] }
  ],
  "pages": [
    { "id": "vouchers", "title": "Vouchers", "description": "Who holds vouchers.", "place": "Rewards", "words": "coupons free items" }
  ]
}
```

| Field | What it is |
|---|---|
| `id` | Small letters, numbers and `-`, up to 40. Empty uses the folder name. It names the mod's data folder, so do not change it later |
| `name` | What streamers see. Required |
| `version`, `author`, `description` | Shown on the Mods page |
| `api` | The mod contract it was made for. This Cuetra speaks `1`. A mod made for a newer contract does not load and says to update Cuetra |
| `cuetra` | Optional. The oldest Cuetra the mod works with, like `"0.1.0-alpha.40"`. An older Cuetra lists the mod but will not turn it on, and says to update. Set it when the mod uses something new in the mod API. Without it, a Cuetra that lacks part of the API still says "it needs a newer Cuetra" when the mod starts, instead of compiler errors |
| `icon` | Optional. The mod's logo, drawn on its pages in the left bar the way Twitch and OBS have theirs: `svg` is an .svg file in the mod's folder (only its shapes are read, in one color), `color` the logo's color and `tile` the square behind it, both like `"#1ED760"`. Left out: white on a dark tile. The Mods page shows it too. A logo you did not make may have its owner's rules: Spotify's are at developer.spotify.com/documentation/design |
| `needs` | What it may do, from the table above |
| `events` | Events it wants, like `"chat-message"`, `"twitch:raid"` or `"*"` for all. Needs `"events"` in `needs` |
| `tick` | Optional. Calls `OnTick()` every this many seconds (1 to 3600), so the mod can check on something outside Cuetra, like a music player or a web service, and fire its triggers |
| `steps` | Its steps. In recipe files their kind is `mod.<mod id>.<step id>`, like `mod.vouchers.give` |
| `steps[].settings` | Boxes in the step editor. `type` is `text` (the default), `longtext`, `number`, `switch` or `choice`. Values may hold `%variables%`, filled in before your code gets them |
| `triggers` | Its triggers. In recipe files: source `mod.<mod id>`, type the trigger's id. `variables` lists what the trigger gives a recipe. Add `"viewer": true` when a viewer sets it off (fired with `viewer`): then it also gives `%user%`, `%isMod%` and the rest, and its editor shows Who can use it. Leave it out for things no viewer does, like a song change |
| `pages` | Its pages in the left bar |
| `pages[].place` | Optional. The place in the left bar it goes in, like `"Overlays"` or `"Rewards"`: any place that lists pages, not Home, Live or Connections. Empty, or a place Cuetra does not have, puts it under Modded (the second also writes a line to Activity). The streamer can move it with Show in |
| `pages[].words` | Optional. More words the search bar finds the page by, like `"music song player"` |

### The code

Write one class that inherits `CuetraMod` and override what you need. Every file already has `using System`, `System.Collections.Generic`, `System.IO`, `System.Linq`, `System.Text`, `System.Threading.Tasks`, `System.Globalization` and `Cuetra.Mods`, and can use Newtonsoft.Json like a Run C# step.

```csharp
public class HelloMod : CuetraMod
{
    public override void Start() => Show.Log("Hello is running.");

    public override void RunStep(StepCall step)
    {
        switch (step.Step)
        {
            case "greet":
                var who = step.Viewer?.Login ?? "friend";
                step.Set("greeting", $"Hello, {who}!");
                Show.Say($"Hello, @{who}!");
                break;
            default:
                base.RunStep(step);
                break;
        }
    }

    public override Page GetPage(PageCall page)
    {
        var p = new Page().Stats(("Greetings", Show.Data.Load<Counter>("count").Value));
        p.Buttons(new Button("reset", "Start again", Confirm: "Set the count back to 0?"));
        return p;
    }

    public override string? OnButton(PageCall page)
    {
        if (page.Action == "reset") Show.Data.Save("count", new Counter());
        return "The count is back to 0.";
    }
}

public class Counter { public long Value { get; set; } }
```

Calls run one at a time, so a mod never needs locks. Throw `ModFailed("what went wrong")` to fail a step or a button with your own message: the recipe's step fails with it, or the page shows it.

#### CuetraMod

| Member | When Cuetra calls it |
|---|---|
| `Show` | Everything your mod can do through Cuetra (below) |
| `Start()` | Once, when the mod starts |
| `Stop()` | When the mod is turned off or Cuetra closes. Keep it short |
| `RunStep(StepCall step)` | A recipe reached one of your steps |
| `OnEvent(ModEvent ev)` | Something you listed in `events` happened |
| `OnTick()` | Every few seconds, when `mod.json` has `tick`. It takes its turn with your steps, so keep it quick. A tick that fails is said once in Activity, not every time, and again when it works |
| `GetPage(PageCall page)` | One of your pages is opened, or needs drawing again |
| `OnButton(PageCall page)` | A button on one of your pages was pressed. Return a line to show, or null. The page is drawn again after |

#### StepCall

| Member | What it is |
|---|---|
| `Step` | The step id from mod.json |
| `Setting(name, fallback)`, `Number(name, fallback)`, `Switch(name, fallback)` | The step's settings, with `%variables%` already filled in |
| `Get<T>(name, fallback)`, `Set(name, value)` | The recipe's variables. What you set is there for the next steps |
| `Viewer` | The viewer who started the recipe, or null |
| `Recipe`, `Simulated` | The recipe's name, and whether it is a simulated run |
| `Stop()` | Stops the recipe after this step, like the Stop step |

#### ModEvent

`Source`, `Type`, `Text`, `Viewer`, `Simulated` and `Data` (the event's own values). A mod never gets the events it fires itself.

#### PageCall

`Page` (the page id), `Action` and `Arg` (the button pressed and its `Arg`), and `Value(name)`, `Number(name)` and `Values` for what was typed into a form.

#### Show

| Member | Needs | What it does |
|---|---|---|
| `Id`, `Name` | | The mod's id and name |
| `Now` | | Cuetra's clock. Use it instead of `DateTimeOffset.Now`, so tests can move time |
| `Simulated` | | True while answering a simulated run |
| `Log(text)`, `Warn(text)`, `Error(text)` | | A line in Activity, named after your mod |
| `Data` | | Your saved data (below) |
| `Secrets` | | Sign-ins and keys (below) |
| `Say(text)` | chat | Sends a chat message. Returns false when it could not be sent |
| `GetGlobal(name)`, `GetGlobalNumber(name)`, `SetGlobal(name, value, remember)` | variables | Global variables. `remember: false` keeps it only until Cuetra closes |
| `GetViewerVar(viewer, name)`, `SetViewerVar(viewer, name, value)` | variables | A viewer's own variables |
| `GetPoints(viewer, currency)`, `AddPoints(viewer, amount, currency, reason)` | points | Points. A negative amount takes points away, and fails when the viewer has too few |
| `PresentViewers()` | viewers | Everyone in chat now |
| `FindViewer(login, platform)` | viewers | A viewer by name: in chat now, or seen before. Null when unknown |
| `Trigger(id, data, viewer)` | | Fires one of your triggers. `data` (an object or a dictionary) becomes the recipe's variables |
| `PngTuber(step, settings)` | pngtuber | Runs one PNG Tuber step, like `Show.PngTuber("expression", new { expression = "Happy" })`. `step` is the step's kind with or without `pngtuber.` in front; `settings` are the step's own, plus `avatar` for an avatar that is not on show. Throws `ModFailed` with the step's message when it did not work |
| `PngTuberNow()` | pngtuber | Every PNG Tuber variable now, like `pngAvatar`, `pngExpression` and `pngTalking`, as text |
| `Commands()` | library | Your chat commands: `Command` (like `!spin`), the `Recipe` it runs, its `Tags` and whether it is `Enabled`. A shared command is listed once, under the recipe that owns it |
| `Rewards()` | library | Your rewards: `Name`, `Tags`, `Cost` (null when it has none) and `Currency` (a currency's name, or Channel Points) |
| `Recipes()` | library | Your recipes that have at least one trigger, with `Trigger` saying what starts them, like `command !spin` |
| `Tags()` | library | Every tag your rewards and commands can have, the same list as Modes > Tags |

#### Saved data

`Show.Data.Save("holders", value)` and `Show.Data.Load<T>("holders")` keep any object as JSON in `UserData/ModData/<mod id>/holders.json`. `LoadText`, `SaveText` and `List()` work with plain text. Names are letters, numbers, `-` and `_`. Each file is written safely, so a crash never leaves half a file. Up to 4 MB a file.

#### Secrets

`Show.Secrets.Save("token", value)`, `Show.Secrets.Load("token")` and `Show.Secrets.Delete("token")` keep sign-in tokens and keys in `UserData/Secrets`, encrypted for your Windows account, apart from every other mod's. Use them for anything that would let someone into an account: never put those in `Data`, and never write them to Activity. Names are letters, numbers, `-` and `_`. Up to 16 KB each. In a simulated run nothing is saved or forgotten. Deleting the file `mod.<mod id>.<name>.secret` in `UserData/Secrets` signs the mod out.

#### Working on older Cuetras

`tick` and `Secrets` are newer than the mod system. A Cuetra that has them compiles your mod with `#if` symbols for each: `CUETRA_MOD_TICK` and `CUETRA_MOD_SECRETS`, `CUETRA_MOD_MEDIA` for the live page parts below, and `CUETRA_MOD_LIBRARY` for the side panel and the `library` members of `Show`. Put code that uses them inside `#if`, with a fallback in `#else`, and the same mod runs on an older Cuetra too. Without a fallback, an older Cuetra says the mod needs a newer Cuetra. The Spotify mod does this: on an older Cuetra it checks Spotify when a step runs or its page is drawn, and keeps its sign-in in its data folder, encrypted with Windows (`mods/spotify/TokenFile.cs`).

```csharp
#if CUETRA_MOD_TICK
    public override void OnTick() => Check();
#endif
```

#### Pages

A mod says what is on a page and Cuetra draws it, so it matches the rest of the app in light and dark.

```csharp
var page = new Page("Vouchers", "Who holds vouchers right now.");
page.Stats(("Viewers", 4), ("Vouchers", 9));
var table = page.Table("Holders", "Viewer", "Item", "Left").Empty("Nobody holds a voucher.");
table.Row("bo", "Hydrate", 2).With(new Button("take", "Take one back", Arg: "twitch:11:Hydrate"));
page.Form("Give a voucher", "give", "Give")
    .Text("viewer", "Viewer")
    .Text("item", "Item")
    .Number("count", "How many", 1)
    .Switch("announce", "Say it in chat", true)
    .Duration("hours", "Gone after", TimeSpan.FromHours(24), "1 hour to 30 days.", "hours", "days");
page.Buttons(new Button("undo", "Undo give to everyone", Confirm: "Take back the last give to everyone?"));
page.Paragraph("Vouchers run out after 24 hours.", "How it works");
```

For how long something lasts, use `Duration` rather than a number box: it is the same number and unit buttons as the Delay step, and it shows the saved time in the biggest unit that fits (24 hours shows as 1 day). Give the units it offers, any of seconds, minutes, hours and days; with one unit the unit's name sits beside the box instead of buttons. `OnButton` gets whole seconds: read it with `call.Duration("hours")`, which is null when the box is empty or not a number, so say what to type. In page JSON it is a field with `"type": "duration"`, its value in seconds and its units in `choices`. Needs a Cuetra with `CUETRA_MOD_LIBRARY`.

A table shows up to 500 rows. A button with `Primary: true` uses the accent color, and one with `Confirm` asks first.

A page can have a panel on the right, beside the rest, for an editor that belongs next to a table. Add parts to `page.Side(title, text)` the same way as to the page. The Vouchers page keeps its prize pool there (`mods/vouchers/PrizePool.cs`):

```csharp
var side = page.Side("Prize pool", "Give a prize from the pool picks one of these by weight.");
side.List("In the pool").Item("!spin", "Command | Voucher or 10-50% off", "75%").With(new Button("pool-remove", "Remove !spin", Arg: "command|!spin", Icon: "remove"));
side.Search("words", "pool-search", hint: "Search commands, rewards, recipes and tags", title: "Add to the pool", live: true);
side.Tabs("pool-tab", "command", ("command", "Commands 7"), ("reward", "Rewards 2"), ("recipe", "Recipes 30"), ("tag", "Tags 1"));
```

Buttons in the panel call `OnButton` like any other. In the panel a form puts each label above its box, since the panel is narrow. A page without `Side`, or with an empty one, stays one column. With a panel the page uses the window's width: the main parts grow up to 900 px and the panel from 440 to 780 px. The Vouchers mod shares one picker between its two panels, `mods/vouchers/ItemPicker.cs`: copy it when your mod needs the same "search, tabs, press +" list.

Chat messages a streamer can change: a step's settings reach the mod with %variables% already filled in, so a mod that fills its own `{placeholders}` after that lets one message use both. The Vouchers mod keeps every chat line it sends in `mods/vouchers/Messages.cs`: each has a starting text, the placeholders it can use, and the step setting that overrides it. The page's Chat messages form saves the changed ones to a data file, an empty one is not sent, and a placeholder the message does not have is refused when saved and stops the step when it runs. `Side` and `live` need a Cuetra with `CUETRA_MOD_LIBRARY`.

Pages can also be live, like a media player. The Spotify mod's page (`mods/spotify/Player.cs`) uses all of these:

```csharp
page.RefreshEvery = 4;   // asked for again every 4 seconds while it is open
page.Media("Feel It", "Ada", "https://i.scdn.co/image/...")
    .Detail("Moods · from Stream vibes")
    .Link("https://open.spotify.com/track/...")
    .Progress(65000, 200000, running: true, seekId: "seek")
    .Controls(new Button("previous", "Previous song", Icon: "previous"),
              new Button("toggle", "Pause", Primary: true, Icon: "pause"),
              new Button("shuffle", "Shuffle is on", Icon: "shuffle", Active: true))
    .With(new Slider("volume", "Volume", 40, Icon: "volume"))
    .With(new Choice("device", "Play on", new[] { "Desk PC", "Phone" }, "Desk PC"));
page.Tabs("tab", "playlists", ("queue", "Up next"), ("playlists", "Playlists"));
page.List().Empty("No playlists yet.")
    .Item("Stream vibes", "12 songs", image: "https://...", current: true)
    .With(new Button("play", "Play Stream vibes", Arg: "spotify:playlist:...", Icon: "play"));
page.Search("words", "search", hint: "Search songs", choice: new Choice("kind", "What", new[] { "Songs", "Albums" }));
page.Choose(new Choice("quality", "Quality", new[] { "High", "Low" }));
```

- A list shows its first 25 rows and a Show more button for the next 25, so send every row: Cuetra only builds what is shown. A refresh keeps the rows that were opened. Pictures (`image:`) load in the background.
- A button with an `Icon` is drawn as that icon, with its label as the tooltip. The icons: play, pause, next, previous, shuffle, repeat, repeat-one, heart, heart-filled, add, queue, volume, mute, search, device, link, remove, refresh, music, list, history, star, settings, account. `Active: true` lights it up.
- `Search(..., live: true)` calls `OnButton` as the streamer types, after a short pause, with no Search button, so a list under it can filter as they go. Enter still sends it at once.
- A list where no row has a picture leaves out the picture boxes.
- Dragging the progress bar calls `OnButton` with the seek id and the milliseconds as `Arg`. Letting go of a slider sends its value as `Arg`, picking in a drop-down sends the choice, and picking a tab sends the tab's id. A search sends its words in `Value(name)` and the drop-down beside it in `Value(its id)`.
- The progress bar moves by itself while `running` is true. A refresh never pulls back a slider being moved, and keeps what was typed in a search or form.
- Pictures and links must be web addresses (https). Anything else is left out.
- These parts need a Cuetra with `CUETRA_MOD_MEDIA`. Put the page that uses them inside `#if CUETRA_MOD_MEDIA` with a plainer page in `#else`, like the Spotify mod does.

## Mod contract v1

This is how Cuetra and a mod talk. You only need it to write a mod in something other than C#, which Cuetra does not support yet, or to work on Cuetra itself.

Each turned-on mod runs as `Cuetra.CSharpWorker mod`, one process per mod. They talk in JSON, one object per line, on standard input and output. Every object has `op`.

1. Cuetra sends `{"v":1,"op":"start","mod":"vouchers","name":"...","now":"...","cache":"...","files":[{"name":"Vouchers.cs","code":"..."}]}`.
2. The mod answers `{"op":"ready"}`, or `{"op":"error","message":"...","file":"Vouchers.cs","line":40}`.
3. Cuetra sends one request at a time, each with an `id` and the current time in `now`:
   - `{"op":"step","step":"give","settings":{...},"vars":{...},"simulated":false,"recipe":"..."}`
   - `{"op":"event","event":{"source":"twitch","type":"raid","text":null,"simulated":false,"platform":"twitch","userId":"11","user":"bo","userName":"Bo","data":{...}}}`
   - `{"op":"tick"}`, every `tick` seconds, for a mod.json that has one
   - `{"op":"page","page":"vouchers"}`
   - `{"op":"action","page":"vouchers","action":"give","arg":null,"values":{"item":"Hydrate"}}`
4. While working on a request the mod may send `{"op":"call","id":7,"fn":"chat.say","args":{"text":"hi"}}` and wait for `{"op":"reply","id":7,"ok":true,"value":true}` (or `"ok":false,"error":"..."`). Functions: `chat.say`, `global.get`, `global.set`, `viewer.get`, `viewer.set`, `points.get`, `points.add`, `viewers.present`, `viewers.find`, `trigger`, `data.load`, `data.save`, `data.list`, `secret.load`, `secret.save` (`{"name":"token","value":"..."}`), `secret.delete`, `pngtuber.step` (`{"step":"pngtuber.expression","settings":{...}}`, answers `true`), `pngtuber.get` (answers an object of PNG Tuber variables), and with the `library` need `library.commands` (answers `[{"command":"!spin","recipe":"...","tags":[...],"enabled":true}]`), `library.rewards` (`[{"name":"...","tags":[...],"cost":500,"currency":"cogCoins","enabled":true}]`), `library.recipes` (`[{"name":"...","trigger":"command !spin","enabled":true}]`) and `library.tags` (`["Sound Effect"]`).
5. It answers each request with `{"op":"result","id":...,"ok":true}`, plus `vars` (the recipe's variables after a step), `stop` (stop the recipe), `page` (a page, with `blocks` and an optional `side` of `{"title","text","blocks"}` for the right panel) or `message` (after a button). A failure is `"ok":false,"error":"...","file":"...","line":...`.
6. `{"op":"log","level":"info","text":"..."}` writes to Activity at any time.
7. `{"op":"stop"}` asks the mod to finish. A mod that has not ended within a few seconds is closed.

An answer that takes longer than 10 seconds, an unknown `op`, a line that is not JSON, or the process ending stops that mod and writes why to Activity.

New things will be added to contract 1 in ways old mods ignore. Anything that would break a mod made for 1 becomes contract 2, and Cuetra says so when it loads an older mod.

## Not built yet

- Mods can only be written in C#.
- Mods cannot add new kinds of sound filters, overlay widgets or platform connections yet. Ask on the issue tracker if you need one.
- Mods cannot add PNG Tuber motions or filters (a script the PNG Tuber browser source runs) yet. A mod.json with a `"pngtuber"` section does not load, and Activity says why.
