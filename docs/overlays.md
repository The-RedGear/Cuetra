# Your own overlays

Cuetra serves your own browser source pages, so you can build a wheel, a vote bar, a scoreboard or anything else in HTML, and drive it from recipes.

## Canvases: the overlay editor

Overlays > Canvas is the easy way: build an overlay by placing layers on a canvas, like in Photoshop, without writing a page. Make as many canvases as you like. Each one is its own browser source (`http://127.0.0.1:18764/canvas/{id}`) at its own size, so a gameplay canvas, a starting soon canvas and a vertical canvas each get their own link. Use Copy browser source or Add to OBS at the top of the editor.

What a canvas can hold:

| Layer | What it is |
|---|---|
| Picture, GIF | PNG, JPG, GIF, WebP, SVG, BMP |
| Picture link | A picture from a web address, or from a variable like `%spotifyCover%`. It changes on stream the moment the variable does. A picture layer with a file can take an address too, under **Or from an address**: the file wins while there is one |
| Video | MP4, WebM, MOV. WebM keeps see-through parts. Loop, muted and volume |
| Sound | MP3, WAV, OGG, M4A, FLAC. Plays in OBS, never while you edit |
| Text | Any font, size, color, shadow. `%variables%` follow the variable live: a new value shows on stream at once |
| Shape | A box or a circle with fill, corners and a border |
| Path | Your own shape or line, drawn with the pen tool |
| Folder | Holds other layers, so they hide, fade and move together |
| Code | Your own HTML, CSS and JavaScript. cuetra.js is loaded, so `Cuetra.on('follow', e => ...)` works |
| Folder | A folder on this PC with an index.html (and its scripts, pictures and sounds), served as it is |
| Web page | Any web address |

Files you add are copied into `UserData/Canvases/{id}/media`, so moving or deleting the file you picked never breaks the canvas. Every change saves at once and OBS shows it within half a second.

### Crop

Double-click a picture, video, widget, folder or web page layer on the stage, or press **Crop** in the inspector. The whole picture shows, with the part that gets cut off dimmed. Drag an edge or a corner to cut, or drag inside to move the kept part. The inspector shows how much of each edge is cut, in percent, and you can type there too. Enter or **Done** keeps it, Esc or **Cancel** leaves it as it was, and a click outside the picture is Done.

The picture stays where it is on the canvas: the layer becomes the part you kept. A crop is a share of the picture, so making the layer bigger or smaller later keeps the same part. **Reset crop** brings the whole picture back. A crop is one step to undo.

### Masks

Pick a layer and choose a **Mask** in the inspector: the layer shows only inside that shape.

| Mask | What it does |
|---|---|
| Circle | A circle or oval that fills the layer, like a round webcam |
| Rounded box | A box with round corners. **Corners** sets how round |
| Star, Heart | That shape, stretched to the layer |
| Layer below | Shows only inside the layer right under it in the list. Put a video above a text layer and pick Layer below for text filled with video. Text, shapes and picture files give their own shape; anything else gives its box |
| Picture | Pick a PNG: the layer shows where the picture is not see-through |

**Soft edge** fades the border over that many pixels. **Inside out** shows the layer everywhere except the shape. A mask works with a crop, and follows the layer when it moves in a move. Sounds take no mask.

### Pen tool

Press the pen in the tool strip (or P). Click to put down corners, or press and drag to pull out a curve. Click the first point again to close the shape, or press Enter to finish an open line. Backspace takes the last point back, Esc finishes.

A path is a layer like any other: it moves, turns, fades and takes a mask. In the inspector: **Closed**, **Filled** with its color, **Line** width and color, round or square **Ends**, and **Draw on**, how much of the line shows. Key Draw on in a move, from 0 to 100, and the line draws itself in.

**Edit points** (or double-click the path) shows its points. Drag a point or a curve handle, double-click a point to make it sharp or smooth, press Delete to take the picked point away, and Enter when done.

### Folders and picking several layers

Ctrl+click (or Shift+click) layers on the stage or in the Layers list to pick several. Drag any of them and they all move; Delete takes them all away; Ctrl+C copies them all.

**New folder** (or Ctrl+G) puts the picked layers in a folder. A folder hides, locks, fades and masks everything in it, and moving, sizing, turning or flipping it carries its layers along. On the stage a click picks the folder; double-click to pick a layer inside it. In the Layers list, drag a layer onto a folder to put it in, or out beside another layer to take it out, and use the arrow on a folder to close it. **Take layers out** (or Ctrl+Shift+G) undoes a folder and leaves its layers where they are. A folder can not go inside another folder.

Steps and moves treat a folder like a layer: show, hide or move it by name, or key it in a move, and everything in it goes along.

### Sharing a canvas or widget

**Share...** on a canvas or widget card saves it as one `.cuetra-canvas` file: the canvas, the pictures, videos and sounds its layers use, the files of its project folders, and the widgets placed on it with their files. Send that file to anyone with Cuetra.

**Import...** on the Canvas page (or drop the file on the page) shows what is in a file first: its size, layers, files and widgets. If it has code layers or project folders, it warns you: code runs in OBS like a web page, so only import it if you trust who sent it. An import never replaces anything. It comes in as a copy with its own name, and its widgets come in as new widgets. Steps, recipes, variables and keys are never in the file, and a PNG Tuber widget shows the avatar on show instead of the one it had.

### Moves: animating layers

The timeline under the stage animates layers. Press New move (or click any diamond in the inspector, which makes a move for you), then:

1. Click the diamond next to a property, like X or opacity, to set a key at the playhead.
2. Move the playhead (drag on the ruler) and change the layer: drag it, size it, turn it, or type in the boxes. Properties with keys get a new key there. Properties without keys change the layer itself.
3. Click a key to pick it. Drag it to change when it happens, pick how it eases in (Smooth, Steady, Speed up, Slow down, Jump, Bounce, Overshoot, Spring), or press Delete.

Every move plays when the browser source opens: once, then it holds its last keys, or over and over with Loop. Space plays and stops, Home and End jump to the start and end, comma and period step one frame (Shift for the last or next key), K keys the picked layer's place.

### Widgets: make once, place anywhere

The Widgets tab on Overlays > Canvas holds widgets: things you make once and put on as many canvases as you like. Change a widget and it changes on every canvas that has it.

New widget asks what kind: Layers (built in the canvas editor, with its own layers and moves, good for alerts and animations), Web page, PNG Tuber, or one of Cuetra's sources like Chat overlay, Alerts or Credits. On a canvas, Add > Widget places one as a single layer you can move, size and turn. Edit widget opens it (a PNG Tuber widget opens the whole PNG Tuber editor); the bar at the top says which canvases the change reaches. Each widget also has its own link, so it works as a browser source on its own.

Canvas steps work on widgets by name: Play canvas move with the canvas set to your Follower alert widget plays it on every canvas.

### Your pages as widgets

An HTML page of your own, like a Gearworks overlay, works best as a **Your page** widget. Press **Make widget** on its card under Your own pages, or pick Your page in New widget and press Pick page... . The page's project folder is served with it, so a page that loads files one folder up (`../shared/...`) still works.

Every widget card has a **Size** (the size of its own browser source, and how big it starts on a canvas) and **Copy** for another one. For example, make the chat page a widget at 600 x 250 for under the webcam, Copy it, and set the copy to 600 x 800 for the intermission scene. A canvas can hold many widgets, so one Gameplay canvas can have the wheel, the combat engine and a chat box side by side, as one browser source in OBS.

### Turning a widget on and off

Every widget card has an **On** switch. Off fades the widget out on its own link and on every canvas that shows it; On fades it back in. It stays the way you left it after a restart. The **Fade** box on the card sets how many seconds that takes (0.4 to start, 0 for at once). From a recipe, the **Turn widget on or off** step (Overlays) does the same with on, off or toggle, so a channel point reward, a hotkey or a Stream Deck button can show and hide it. It sets `%widget%` and `%widgetOn%`.

The **Widget turned on or off** trigger (Core > Overlays) runs a recipe when a widget is switched, by its card or a step: change a scene, play a sound, or turn another widget off. Its Which box picks one widget; empty is any. It gives `%widget%`, `%widgetOn%` (true or false) and `%widgetTurnedBy%` (switch or recipe). A recipe on this trigger that turns widgets back and forth stops after 8 turns in a row, with a note in Activity.

The page inside hears it as a message, so it can play its own slide in or out:

```js
window.addEventListener('message', e => {
  if (e.data && e.data.cuetra === 'widget') e.data.on ? slideIn() : slideOut();
});
```

The Gearworks Wheel already does this: its On switch slides the wheel in and out the way a WheelControl event does.

### Data widgets: a visual for your numbers

The Show data group in New widget makes a widget that shows something Cuetra knows:

| Type | Shows |
|---|---|
| Goal | One of your goals |
| Timer | A timer or subathon, counting down or up |
| Viewers | Viewers now, the most this stream, chat messages a minute, or one platform |
| Counter | A global number variable, like `%deaths%`. Making one makes the variable at 0 |
| Variable | Any global variable, like the song playing |
| Top list | The leaderboard by messages, watch time or a currency, top 3, 5 or 10 |

Its editor has three parts. On the left, what it shows and its text: every box takes `%variables%`, and each type adds its own, like `%current%`, `%target%`, `%left%` and `%percent%` for a goal. A counter or variable can have a most (a number or a variable) for the bar and ring. In the middle, a live preview of its browser source. On the right, its look (Bar, Ring, Number, Pill, Blocks or Ticker, or List and Ticker for a top list), the text size, square corners, colors from your overlay theme or your own, and its motion: count up, pop or nothing when it changes, and shine, confetti or nothing when it is done.

Try it buttons move the preview only, so the real goal or timer is left alone. A counter's buttons change the real number, like a Set variable step would. Every widget has Copy link and Add to OBS, so a data widget can go into OBS without a canvas.

### Driving a canvas from recipes

Six steps in a recipe's Add menu, under Overlays, change a canvas on stream: Show or hide canvas layer, Move canvas layer (at once, or eased over a few seconds), Set canvas text, Play canvas move, Stop canvas move and Reset canvas. Name the canvas, layer and move as they are in the editor. A follower alert could be: Set canvas text Latest follower to `%user%`, then Play canvas move Slide in.

These changes show on stream at once but are never saved, so Reset canvas or a restart puts the canvas back as you made it. Turn off On open on a move that should wait for a step instead of playing when the browser source opens.

To try it without going live, use the Test bar under the stage: Follow, Sub, Raid and the rest run your recipes simulated (nothing reaches chat), and the stage switches to Live to show what OBS shows. Chat sends a practice chat line from TestViewer: your recipes see it, and a chat overlay or your own chat page on the canvas shows it. Practice lines go when you clear practice lines in the Chat window. Press Esc or turn Live off to edit again.

Keys in the editor: V select, T text, U shape, Delete, Esc, Ctrl+Z and Ctrl+Y, Ctrl+J duplicate, Ctrl+C and Ctrl+V (also into another canvas), arrows nudge (Shift for 10 px), Ctrl+] and Ctrl+[ up and down (Shift for top and bottom), Shift+H and Shift+V flip, Ctrl+, hide, Ctrl+/ lock, Ctrl+0 fit, Ctrl+1 100%, Ctrl+wheel zoom. While dragging, Shift keeps the shape (or one line, or 15° turns) and Alt sizes from the middle.

## Where pages go

Put files in `UserData/Overlays`. Every file there is served on this PC at the built-in alert address plus `/o/` (Overlays > Canvas, under Your own pages, Copy link):

| File | Address |
|---|---|
| `UserData/Overlays/example.html` | `http://127.0.0.1:18764/o/example.html` |
| `UserData/Overlays/wheel/index.html` | `http://127.0.0.1:18764/o/wheel/` |
| `UserData/Overlays/wheel/tick.mp3` | `http://127.0.0.1:18764/o/wheel/tick.mp3` |

Use the port that address shows: it is 18764 unless that port was busy when Cuetra started. Add the address to OBS as a Browser Source. Nothing outside the Overlays folder is served.

## Add to OBS

The easiest way: connect OBS on Connections > OBS Studio, then press Add to OBS next to a browser source (PNG Tuber, Chat, Credits, a subathon timer, Captions, or any of your own pages on Overlays > Canvas). Pick the scene, keep or change the name, and Cuetra adds the Browser source at the right size with the right link.

After that you never have to copy links again. Every time Cuetra connects to OBS, and a few seconds after this PC's network changes, it looks through OBS for browser sources showing a Cuetra page, in any scene and under any name, and fixes any link that points at an old address or port. It knows its own links by Cuetra's port on this PC or a home network address, and by a mark on the sources it added, so a link you renamed or moved still counts. Links to other sites are never touched. Activity says what it changed.

**Closing and opening Cuetra needs nothing from you either.** An open browser source notices that Cuetra restarted and reloads itself, so it shows today's chat, settings and credits. The first time Cuetra connects to each OBS after it starts, it also reloads its browser sources there, on this PC or another one, because a page that loaded while Cuetra was closed stays blank otherwise. If port 18764 is still busy when Cuetra starts, like while the last Cuetra is still closing, Cuetra waits a few seconds for it. Only when it stays busy does Cuetra use another port, say so in Activity, and point the browser sources in OBS at it.

It picks the address from where OBS is. OBS on this PC gets `127.0.0.1`. OBS on another PC gets this PC's address on the network the two share, and Cuetra turns on OBS on another PC by itself. So moving between one PC and two, or to a new network, needs nothing from you: change the OBS connection's address and Cuetra fixes the links when it connects.

## OBS on another PC

Only this PC can open browser sources until you turn on OBS on another PC (Overlays > Canvas, page menu, Your own pages: add, test, console..., or Use it anywhere in the PNG Tuber widget). Then every browser source, built in or your own, works from any PC on your home network, and every Copy button gives this PC's network address, like `http://192.168.1.20:18764/pngtuber`, in place of `127.0.0.1`. Copy the links again after turning it on and paste them into OBS on the other PC. It stays on next time (`Connections/overlay-server.json`).

Windows Firewall can still turn the other PC away, most often because this PC's network is set to Public. Cuetra checks: when Windows blocks it, an amber note shows under the switch with a Let other PCs in button. Click it and say yes when Windows asks: Cuetra adds one firewall rule for its browser sources, for PCs on your own network only. To test from the other PC, open the copied link in its web browser first.

It works whichever PC runs what: Cuetra on the gaming PC with OBS on the stream PC, the other way round, or both on one PC (leave it off). Requests must name this PC by its network address, its PC name, `127.0.0.1` or `localhost`, so a web page can not reach Cuetra through a made-up name. If your router hands this PC a new address, Cuetra's links follow it, and while Cuetra is connected to that OBS it fixes the sources already there too. Without an OBS connection, reserve the address in your router, or use the PC name in the link (`http://GAMING-PC:18764/...`).

Cuetra writes `example.html` the first time it makes the folder. It shows every event it gets, which is handy for checking a recipe.

## Test pages in the workspace

Overlays has two pages, Canvas and Widgets, and the canvas builder is where overlays are made. Your own pages are listed on Canvas under Your own pages. Open puts a page on a canvas of its own, as a project folder layer that fills it, so you can add layers around it and use the canvas link in OBS; opening it again goes back to that canvas. Copy link and Add to OBS still give the page on its own. Test and console opens the page view below, inside Canvas (also from the Canvas page menu, Your own pages: add, test, console..., which works with no pages yet).

That view lists every page in `UserData/Overlays` (pages in subfolders are grouped by their top folder). Open adds a page or a whole folder from anywhere on this PC, and New makes a blank page or an event viewer. Pick a page and it runs in the preview at your canvas size, over a checkerboard so see-through parts show. The address under the page name is the one to paste into an OBS Browser Source: Copy address puts it on the clipboard. Pop out opens that HTML page in its own window, so you can put it on another screen; tests and the console stay on the Workspace page, and closing the window brings the preview back. Reload on save reloads it when a file in its folder changes.

- Test buttons send a follow, sub, resub, gift bomb, cheer, raid, chat or redeem, with the user, amount and message you type. Nothing reaches chat, OBS or real overlays.
- Also run my recipes runs the recipes that react to the test, simulated. What they send with Send to overlay or WebSocket broadcast reaches the preview only.
- Send sends your own event: an overlay event for `/cuetra.js` pages (name plus `key: value` lines or JSON), or a WebSocket broadcast, which a Streamer.bot-style page gets as `General.Custom`. %variables% are filled from your globals, and `%user%` is the test user.
- Live passes your real show events to the preview too.
- The console shows what the page logs, script errors with the file and line, pages that failed to load, and every message the preview and the page send each other. DevTools opens Chromium's own tools.

### Test buttons that come with a page

A page can bring its own tests. Put `cuetra-tests.json` beside it (or `page-name.tests.json`, when a folder has more than one page), and Test and console shows a This page list above the other tests. Pick a test, change its fields, and press Run. Saving the file updates the list. A mistake in the file shows in the console and Activity, naming the file and the test.

```json
{
  "tests": [
    {
      "name": "Throw an attack",
      "group": "Attacks",
      "tip": "Throws one attack at a viewer.",
      "event": "CombatEngine",
      "data": { "type": "combatAttack", "attackId": "%attack%", "actor": { "displayName": "%user%" },
                "options": { "count": "%count%", "variant": "%variant%" } },
      "args": [
        { "name": "attack", "title": "Attack", "value": "egg", "choices": ["egg", "anvil", "dodgeball"] },
        { "name": "count", "title": "Count", "value": "3" },
        { "name": "variant", "title": "Variant", "value": "" }
      ]
    },
    { "name": "Through my recipe", "recipe": "Throw attack", "args": [ { "name": "attack", "value": "anvil" } ] }
  ]
}
```

- `event` and `data` send an overlay event, the same as Send to overlay. Data is JSON, or `key: value` lines as text.
- `broadcast` sends a WebSocket broadcast instead, which a Streamer.bot style page gets as `General.Custom`.
- `recipe` runs one of your recipes, simulated, with the fields as its variables (`%attack%` above). What it sends to overlays reaches the preview only.
- `args` are the fields. `value` is what a field starts with and can use variables, like `%user%`. `choices` makes it a list you can still type into. `title` and `tip` are optional.
- `%name%` anywhere in the test is filled from its fields, then from your global variables and the test user. A value that is only `"%count%"` keeps its type, so `3` arrives as the number 3 and `true` as true. When that field is empty, the setting is left out, so the page uses its own default.

Pages written for Streamer.bot work as they are: any WebSocket the page opens is answered by the preview, which acts like Streamer.bot (Hello, GetEvents, Subscribe, GetActions, DoAction runs a recipe simulated, GetGlobals). A request it does not answer shows as a warning in the console. `/cuetra.js` pages get their events from the preview instead of from Cuetra's live list.

## Getting events

Add the script, then listen by name:

```html
<script src="/cuetra.js"></script>
<script>
  Cuetra.on('wheel', data => spinTo(data.picked));
  Cuetra.onAny((name, data) => console.log(name, data));
</script>
```

A page only gets events sent after it opened. If OBS reloads the page, it starts fresh.

| Event | Sent by | Data |
|---|---|---|
| your name | Send to overlay (`overlay.send`) | what you wrote in Data |
| `vote` | Open vote, every vote counted, Close vote | `name`, `open`, `total`, `endsAt` (milliseconds, or null), `options`: a list of `number`, `text`, `votes`, `percent` |
| `score` | Add to score, Reset scores | `board`, `top`: the first 10 as `rank`, `name`, `score` |
| `chat.line` | Every chat line and chat event the chat overlay shows (it follows Chat settings: hidden bots and commands stay out) | `Id`, `Kind` (`chat` or `event`), `EventKind` (like `raid`), `Platform`, `Name`, `Login`, `Roles` (any of `broadcaster`, `moderator`, `vip`, `subscriber`), `FirstTime`, `Color`, `Badges` (picture addresses), `At` (milliseconds), `Parts`: a list of `Text`, `Emote` (a picture address), `Gif` and `Said` |
| `chat.removed`, `chat.cleared` | A moderator deleted lines, timed out or banned someone, or cleared chat | `ids`: the `Id` of each line to take away |
| `leaderboard` | Viewer history or watch time changes, at most about once a second | the default ranking (messages, top 10, all time): `stat`, `statTitle`, `period`, `periodTitle`, `count`, `presentOnly`, `name`, `entries` (`rank`, `user`, `login`, `platform`, `userId`, `value`, `display`). A page with its own `?stat=` should re-read `/leaderboard.json` |

Simulate on Recipes, and a quick action on a line from Simulate chat, send to overlays for real. A simulated event such as a follow does not: Activity says what it would have sent.

## Send to overlay

Data can be written three ways:

- `key: value` lines, one per line: `picked: %picked%`. Numbers and true or false arrive as numbers and true or false, so `spins: 3` is the number 3. A value like `007` stays text.
- JSON, starting with `{` or `[`: `{"picked": "%picked%", "list": [1, 2]}`.
- Anything else arrives as `{ "text": "..." }`.

## Example: a wheel

The recipe, for a `!spin` command:

1. Pick from list: Entries `Pizza:3, Tacos, Sushi, Burgers`, No repeats on.
2. Send to overlay: Event `wheel`, Data:
   ```
   picked: %picked%
   position: %pickedPosition%
   entries: %pickedList%
   ```
3. Wait: 5 seconds (so chat hears the answer when the wheel stops).
4. Send message: `The wheel landed on %picked%!`

The page, saved as `UserData/Overlays/wheel.html`:

```html
<!doctype html>
<meta charset="utf-8">
<style>
  body { margin: 0; }
  canvas { transition: transform 4.5s cubic-bezier(.17,.67,.21,1); }
  #pointer { position: absolute; left: 196px; top: 0; width: 0; height: 0;
             border: 14px solid transparent; border-top: 28px solid white; }
</style>
<div id="pointer"></div>
<canvas id="wheel" width="420" height="420"></canvas>
<script src="/cuetra.js"></script>
<script>
  const canvas = document.getElementById('wheel'), ctx = canvas.getContext('2d');
  const colors = ['#e4572e', '#29335c', '#f3a712', '#669bbc', '#a8c686', '#8e5572'];
  let turns = 0;

  function draw(entries) {
    const slice = 2 * Math.PI / entries.length;
    ctx.clearRect(0, 0, 420, 420);
    entries.forEach((text, i) => {
      ctx.beginPath(); ctx.moveTo(210, 210);
      ctx.arc(210, 210, 200, i * slice - Math.PI / 2, (i + 1) * slice - Math.PI / 2);
      ctx.fillStyle = colors[i % colors.length]; ctx.fill();
      ctx.save(); ctx.translate(210, 210); ctx.rotate((i + 0.5) * slice - Math.PI / 2);
      ctx.fillStyle = 'white'; ctx.font = '600 20px system-ui'; ctx.textAlign = 'right';
      ctx.fillText(text, 185, 7); ctx.restore();
    });
  }

  Cuetra.on('wheel', data => {
    const entries = String(data.entries).split(', ');
    draw(entries);
    const slice = 360 / entries.length;
    turns += 5;   // five full turns, then stop with the picked slice under the pointer
    const stop = 360 - (data.position - 0.5) * slice;
    canvas.style.transform = `rotate(${turns * 360 + stop}deg)`;
  });
</script>
```

Weights change the odds, not the slice sizes: every entry gets the same slice, and the pick is made in Cuetra before the wheel spins.

## Example: a vote bar

```html
<div id="bars"></div>
<script src="/cuetra.js"></script>
<script>
  Cuetra.on('vote', v => {
    document.getElementById('bars').innerHTML = v.options.map(o =>
      `<div>!${o.number} ${o.text}: ${o.votes} (${o.percent}%)
         <div style="background:#f3a712;height:8px;width:${o.percent}%"></div></div>`).join('');
  });
</script>
```

## Themes

Chat, Alerts, Credits, Captions and the other widgets for Cuetra's own overlays have a Theme pick on their card on Widgets. It is the same choice as the overlay's row on the Themes tab.


The Themes tab on Overlays > Widgets changes how chat, alerts, timers, the leaderboard, the goal bar, captions and credits look. A bar color you picked for a goal stays that color. Pick a theme to see it in the preview, then press Use on all overlays. Overlays already open in OBS change by themselves, and their addresses stay the same. Under One overlay at a time you can give an overlay a theme of its own, or its original look.

Change the colors, font, corners or how solid the box is, then press Save as my theme. If a color would be hard to read, Cuetra adjusts the text or the box and says so. A size, color, font or alignment in an overlay's address still counts. Your themes and choices are in `UserData/Overlays/_themes.json`, so they are in every backup.

Your own pages are not changed. To let one follow the theme, add the script and use its values, with your own look after the comma for when no theme is on:

```html
<script src="/theme.js"></script>
<style>
  .card {
    color: var(--cuetra-text, white);
    background: var(--cuetra-box, #000c);
    border: 2px solid var(--cuetra-accent, orange);
    border-radius: var(--cuetra-corners, 8px);
    font-family: var(--cuetra-font, sans-serif);
  }
</style>
```

There is also `--cuetra-accent2`.

## How it works

The page asks Cuetra for new events a few times a second (`/events?after=N`). Cuetra keeps the last 200, so a page that falls behind for a moment does not miss any. It is plain HTTP on this PC only, with no WebSocket and nothing to sign in to.

## Timers on stream

Every timer from the Timers page (subathons and hype trains are timer types too) can be shown three ways.

**The ready timer page.** Add a Browser Source with `http://127.0.0.1:18764/timer?id=brb`, using the timer's id from the Timers page. It counts by itself between updates, so it stays smooth. You can add to the address:

| Add | Does |
|---|---|
| `&size=96` | Text size in pixels |
| `&color=ff5e00` | Text color, as hex without the # or a color name |
| `&font=Bebas Neue` | Any font installed on this PC |
| `&align=center` | `left`, `center` or `right` |
| `&done=Time's up` | Shown when a countdown reaches zero |

**Your own page.** Listen for `timer` events. Each has `id`, `name`, `mode` (`countdown` or `stopwatch`; subathons and hype trains count down), `type` (`countdown`, `stopwatch`, `schedule`, `subathon` or `hype-train`), `state` (`running`, `paused`, `stopped`, `finished`), `display` like `4:59:59`, `left` and `length` in seconds, and `endsAt` (milliseconds, while a countdown runs). A page that just opened reads every timer from `/timers`. Count down from `endsAt` yourself; Cuetra sends an event only when something changes.

```html
<script src="/cuetra.js"></script>
<script>
  let end = null;
  fetch('/timers').then(r => r.json()).then(all => all.filter(t => t.id === 'subathon').forEach(t => end = t.endsAt));
  Cuetra.on('timer', t => { if (t.id === 'subathon') end = t.endsAt; });
  setInterval(() => { if (end) document.body.textContent = Math.max(0, Math.round((end - Date.now()) / 1000)) + 's'; }, 250);
</script>
```

The hype train also sends `hype-train` with `active`, `level`, `percent`, `total` and `expiresAt`.

**An OBS Text source.** Cuetra writes each timer's time to `UserData/Overlays/Text/<id>.txt` whenever the shown time changes. In OBS, add a Text (GDI+) source, tick Read from file, and pick that file. This needs no connection to OBS. To put other text in a Text source, like `%scoreTop%`, use the Set text step (OBS Studio).

## Credits on stream

The Credits widget (on Overlays > Canvas, Widgets tab) keeps everyone who showed up this stream. Show them any of these ways, or several at once.

**The ready rolling page.** Press Add to OBS or Copy browser source in the Credits widget. The preview there shows the credits as OBS will, and you set the title and name size under Look, and the speed, starting over and waiting for Roll now under Motion. The address can override any of them for one browser source:

| Add | Does |
|---|---|
| `?title=Thanks for hanging out` | The first line |
| `&speed=80` | Pixels a second |
| `&size=40` | Name size in pixels |
| `&color=ff5e00` and `&font=Bebas Neue` | Text color and font |
| `&loop=false` | Roll once instead of starting over |
| `&wait=true` | Stay blank until Roll now or a Roll credits step |

**OBS Text sources.** Cuetra keeps these in `UserData/Overlays/Text`, rewritten a moment after each change (turn it off in the Credits widget):

- `credits.txt`: every section, its title on one line and one name a line under it. Add a Scroll filter in OBS to roll it.
- `credits-line.txt`: everything on one line, for a ticker.
- `credits-<section>.txt`, like `credits-cheers.txt` or `credits-artists.txt` for a section a recipe made: that section's names, one a line.

After Clear every file empties, so OBS never shows last stream's names.

**Your own page.** Listen for these:

| Event | When | Data |
|---|---|---|
| `credits` | After every change | `look` (`title`, `size`, `speed`, `loop`, `wait`), `count`, `startedAt` (milliseconds) and `sections`: each with `key`, `title`, `amountWord` (like `bits`, or null), `count` and `entries` (`name`, `amount`, `platform`) |
| `credits.added` | A new name joins a section | `section` (key), `title`, `name`, `amount`, `platform` |
| `credits.roll` | Roll now, or a Roll credits step | The same as `credits` |

A page that just opened reads the same data from `/credits.json`.

```html
<script src="/cuetra.js"></script>
<script>
  const show = c => document.body.textContent = c.sections.map(s => s.title + ': ' + s.entries.map(e => e.name).join(', ')).join(' / ');
  fetch('/credits.json').then(r => r.json()).then(show);
  Cuetra.on('credits', show);
  Cuetra.on('credits.added', n => console.log('Thanks', n.name, 'for the', n.title));
</script>
```

**In recipes.** Get credits puts a section's names in `%credits%` (Between names `\n` gives one a line, ready for a Set text step) and the count in `%creditsCount%`. Add to credits makes your own sections.

## Goals on stream

Pick a goal on the Goals page and press OBS browser source or OBS text file to copy its address or path.

**The ready goal bar.** Add a Browser Source with `http://127.0.0.1:18764/goal?id=sub-goal`, using the goal's id. It moves as the goal does and goes empty when the goal is deleted. You can add to the address:

| Add | Does |
|---|---|
| `&title=Road to 100` | Its own title. `&title=0` hides it |
| `&numbers=0`, `&percent=1` | Hides the numbers, shows the percentage |
| `&bar=2EC4C4` | The bar's color, instead of the goal's own |
| `&size=32`, `&color=ff5e00`, `&font=Bebas Neue`, `&align=center` | Look |

**OBS Text sources.** Each goal has a file, like `UserData/Overlays/Text/goal-sub-goal.txt`, with `12 / 15 subs` in it.

**Your own page.** `Cuetra.on('goal', g => ...)` runs when a goal changes, with `id`, `name`, `type`, `state`, `value`, `target`, `left`, `percent`, `reached`, `display`, `color` and `colorPicked` (false when it is the usual color for its type). A deleted goal sends `id` and the state `deleted`. A page that just opened reads them all from `/goals`.

## Leaderboard on stream

Viewers > Leaderboard already lists everyone. Show a ranking on stream any of these ways. Nothing is on stream until you pick one: add the Browser source, point OBS Text at the file, or listen from your own page. Recipes already have Get viewer stats and Top viewers by a stat.

**The ready page.** Add a Browser Source with `http://127.0.0.1:18764/leaderboard`. You can add to the address:

| Add | Does |
|---|---|
| `?stat=bits` | What to rank by: `messages` (the default), `words`, `commands`, `rewards`, `recipes`, `bits`, `subs`, `subMonths`, `gifts`, `raids`, `raidViewers`, `channelPoints`, `earned`, `spent`, `daysActive`, `watch`, or `uses`. Titles like Bits work too |
| `&count=5` | How many places, 1 to 25, 10 if left out |
| `&period=today` | `all` (the default), `stream`, `today`, `week`, `month` or `year` |
| `&present=1` | Only who is in chat now |
| `&name=!hydrate` | For `stat=uses`: the command, reward or recipe |
| `&title=Top bits` | The heading (the stat's name if left out) |
| `&size=32`, `&color=ff5e00`, `&font=Bebas Neue`, `&align=center` | Look |

**OBS Text sources.** `UserData/Overlays/Text/leaderboard.txt` is the top 10 by messages, one place a line (`1. Ava (12)`). `leaderboard-line.txt` is the same on one line for a ticker. Rewritten a moment after a change, so they are there to pick in OBS. For another stat, use the Browser source, or a Top viewers step plus Write to file.

**Your own page.** `Cuetra.on('leaderboard', data => ...)` runs a moment after viewer history changes, at most about once a second, with the default ranking. A page that just opened, or one that picked `?stat=` in its address, reads `/leaderboard.json` (the same query as `/leaderboard`).

```html
<script src="/cuetra.js"></script>
<script>
  const show = d => document.body.textContent = (d.entries || []).map(e => e.rank + '. ' + e.user + ' (' + e.display + ')').join('\n');
  fetch('/leaderboard.json?stat=bits&count=5').then(r => r.json()).then(show);
  Cuetra.on('leaderboard', () => fetch('/leaderboard.json?stat=bits&count=5').then(r => r.json()).then(show));
</script>
```

**In recipes.** Get viewer stats and Top viewers by a stat. C# scripts use `CPH.GetViewerStats` and `CPH.GetTopViewers`. Python and JavaScript use `cuetra.step("viewer.stats")` and `cuetra.step("viewer.top")`.

## Speech on stream

Voice > Queue reads messages aloud one at a time. Show what is being said any of these ways:

**The ready captions page.** Add a Browser Source with `http://127.0.0.1:18764/voice/captions`. It shows each message, with who sent it and the voice, while it is read, and hides between messages. You can add to the address:

| Add | Does |
|---|---|
| `?size=48` | Text size in pixels |
| `&color=ffcc00` and `&font=Bebas Neue` | Text color and font |
| `&align=left` | left, center (the default) or right |
| `&box=0` | No dark box behind the words |
| `&name=0` | Hide the name and voice line |

**OBS Text sources.** `UserData/Overlays/Text/now-speaking.txt` has the words being read and `speaker.txt` who sent them. Both are empty while nothing is said. Turn them off on Voice > Output.

**Your own page.** `Cuetra.on('speech', s => ...)` runs on every change with `speaking`, `paused`, `waiting`, `id`, `text` (the whole message), `part` (the part being read now), `user`, `platform`, `voice` and `color` (the voice's color). A page that just opened reads the same from `/voice.json`.

## PNG Tuber on stream

Your avatar is made in a PNG Tuber widget: on Overlays > Canvas, open the Widgets tab and press New widget, then PNG Tuber (or search for PNG Tuber). The widget's bar picks which avatar it shows. Press Copy browser source and paste it into an OBS Browser source (set the source to the canvas size from the Canvas panel, like 800 x 800 or 1920 x 1080; any size works, the avatar is fitted in). It talks when you do: Cuetra listens to your mic and tells the page the moment you start or stop.

You can have more than one avatar (the row under the PNG Tuber title). Copy browser source copies the avatar you are editing its own address, `/pngtuber?avatar=folder` (its folder name, like `default`), so each avatar keeps its own spot in OBS and renaming it keeps the link working. Pick another avatar and copy again for its source. `/pngtuber?avatar=Name` by its name works too. The plain `/pngtuber` instead shows whichever avatar is on show and cuts or fades when another comes on show, as that avatar is set; Follows the one on show copies it. A pinned source with a name Cuetra does not have says so on the page.

For your own page:

- Add `avatar=Name` to any of the addresses below to read one avatar; without it you get the one on show. `/pngtuber.json?avatar=Name` answers 404 with `{"missing":"Name","avatars":[...]}` when there is no such avatar.
- `/pngtuber.json` is the avatar: `width`, `height`, `fps` (the frame rate, 0 for smooth), `mode` (`simple` or `parts`), `blink` (`on`, `every` seconds, `shut` ms), `moves` (each with `id`, `name`, `length`, `loop` and `lanes`: a `part` id and its `keys`, each `t`, `x`, `y`, `turn`, `size` percent and `ease`) and `parts`, bottom first. Each part has `id`, `name`, `x` and `y` (its turning point, on the canvas for a top part or from its group's turning point), `scale`, `rotation`, `group` (true for a group with no pictures), `pictureX` and `pictureY` (the picture's middle from the turning point), `flipX`, `flipY`, `missing` (`first` or `hide`: what it does in an expression with no pictures of its own), `onlyIn` (expression ids it shows in, empty for all), `motion` (`idle` and `talk`, each a comma list like `squash, tilt` or `none`, `strength` percent, `speed`), `springy` and `wobble`, its own `parts` (drawn over it, moving with it) and `variants`, each with `when` (`quiet` for the Neutral picture, `talking` or `blink`), `url`, `width` and `height`. In Simple only the first part is listed.
- `/pngtuber/live?after=N` waits until talking starts or stops (or 10 seconds pass) and answers `{"v":8,"talking":true,"from":"voice","rev":3}`. `from` is `mic`, `voice` (a Cuetra voice), `sound` (a sound effect), `test` (Test talk) or empty when the mouth is shut. `expression` is the id of the expression on show `hidden` lists the ids of parts hidden on stream, `move` is the id of the move playing (empty for none) with `moveSeq` (a new number means start it again) and `moveLoop`, and `blink` goes up by one when a step asks for a blink; `/pngtuber.json` lists them under `expressions` (with `first`, the one it starts in), and each picture says which expression it belongs to. Ask again with `after` set to `v`. Start with `after=-1`. When `rev` changes, read `/pngtuber.json` again.
- Filters (slice 6). `/pngtuber.json` has `fade` (ms filters take to ease from one expression's to the next, 0 switches at once) and `filters`: the saved lists, each with `part` (a part id, empty for the whole avatar), `expression` (an expression id, empty for every expression) and `filters`, top to bottom. `/pngtuber/live` has `filters` too: what shows now for the expression on show, saved and added by steps together, as a list of `part` (empty for the whole avatar) and its `filters`. Each filter has `kind`, `amount`, `color` and `softness`. Kinds: `shift` (color shift, degrees -180 to 180), `saturation`, `brightness` and `contrast` (percent, 100 is as is, up to 300), `grayscale` (black and white), `sepia`, `invert` and `seethrough` (percent, 0 to 100), `blur` (px), `glow` (size in px, with `color`), `outline` (width in px, with `color`) and `shadow` (distance in px down and right, with `color` and `softness` in px). Colors are `#RRGGBB` or `#AARRGGBB`. In Simple only the whole avatar has filters. The browser source draws the whole avatar's filters over all of it, a group's over the parts in it, and a part's over its own pictures, with CSS filters (glow, outline and shadow are `drop-shadow`, see-through is `opacity`).
- Both also carry `avatar` (the avatar's folder in UserData/PngTuber, like `default`), `avatarName`, `switch` (`cut` or `fade`) and `switchMs` (how long the fade takes). Without `avatar=`, also send `seen=` with the `avatar` you show: `/pngtuber/live` answers at once when another avatar comes on show, so cut or fade to it then and read `/pngtuber.json` again.
- Both also carry `visible` (false while it is hidden on stream) and `show`: how it shows and hides. `show.pieces` is a list of `kind` (`fade`, `grow`, `slide`, `spin`, `squish`, `blur` or `flip`), `from` (the way: `below`, `top`, `left` or `right` for slide, `clockwise` or `counterclockwise` for spin, `tall` or `wide` for squish, `across` or `over` for flip, empty otherwise) and `amount` (how it looks while hidden: opacity or size in %, slide in % of the canvas, degrees, or blur in px). They all play together over `show.ms` with `show.feel` (`even`, `smooth`, `snappy` or `bouncy`). `show.hide` is null when hiding plays the pieces backwards, or its own list. An empty list cuts. After a Show or hide PNG Tuber step with its own pieces, `show` has those for that one time. Add `try=1` to the address to show and hide over and over without changing the stream.
- `/pngtuber/files/<file>?avatar=<folder>` is one of an avatar's pictures. Each variant's `url` has the file; add `&avatar=` with the `avatar` from `/pngtuber.json`.

### Avatars on disk and packs

Each avatar is a folder in `UserData/PngTuber` (today's single avatar is `UserData/PngTuber/default`) with its `avatar.json` and its pictures. `UserData/PngTuber/avatars.json` keeps the rest:

```json
{
  "version": 1,
  "shown": "default",
  "avatars": [
    { "folder": "default", "hotkey": "Ctrl+Alt+1", "switch": "fade", "switchMs": 300 },
    { "folder": "me-cozy", "hotkey": "Ctrl+Alt+2", "switch": "cut", "switchMs": 300 }
  ]
}
```

A folder with an `avatar.json` that is not in the list is added at the end when Cuetra starts. A pack (`.cuetrapng`) is a zip with `avatar.json` and the pictures it uses side by side, nothing else: no folders, no code. Open a pack on the PNG Tuber page to add it as a new avatar.
