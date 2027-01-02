# Motion in Cuetra

This is the one reference for how Cuetra moves. Read it before you add, change or remove any animation, and follow it over your own taste. If a rule here is wrong, change this file in the same change as the code and say why in the commit.

**State: picked (1 January 2027).** The owner chose a style for every kind of motion in the motion lab (`docs/design/motion-lab.html`). The picks are in "Kinds of motion" below and their numbers live in `MotionPicks` (Cuetra.Presentation/MotionCurves.cs). To change a pick, change the lab's "Now" marker, `MotionPicks` and this file together.

## How to work on motion

1. Find the kind of motion in "Kinds of motion" below. Every animation in Cuetra is one of those kinds. If what you are building is none of them, stop and ask the owner. Do not make a new kind.
2. Use the shared values in `MotionCurves` (Cuetra.Presentation) and `Motion` (Cuetra.Desktop/Views/Motion.cs). Never write a number of milliseconds or a curve in a view.
3. Check every place in "Where each kind is used" that your change touches. A motion pass is done when every row of that list uses its kind, not when the screen you were looking at looks right.
4. Say in `docs/STATUS.md` what you changed and what you could not check (this cloud sandbox cannot run WPF, so the owner's look on Windows is the real check).

## Hard rules

These come from the owner's brief and from the way WPF draws.

1. **Only animate opacity and render transforms.** That means `Opacity` and a `RenderTransform` made of `TranslateTransform`, `ScaleTransform` or `RotateTransform`. Never animate `Width`, `Height`, `Margin`, `Padding`, `LayoutTransform`, `Canvas.Left` or `Canvas.Top`, grid sizes or font sizes. Those redo the layout of the whole window on every frame, which stutters on a busy stream PC. To grow or shrink something, move the things below it with a transform and uncover it with a clip.
2. **Never start from nothing.** Things arriving start at opacity 0 and a little small (94% at least) or a short way off (40 px at most), never at scale 0.
3. **Everything that opens animates when it closes.** Leaving takes about 0.56 times as long as arriving and uses the same curve, so things get out of the way at once.
4. **Motion can be interrupted.** A new animation starts from where the old one is right now (`HandoffBehavior.SnapshotAndReplace`). Nothing snaps back to its start first.
5. **One clock per change.** When a fold opens, the rows below and the rows that appear move together on one timeline, drawn before the first frame, so nothing overlaps or jumps.
6. **Reduce motion turns it all off.** The Windows setting and Cuetra's own switch both stop every animation, including ones Windows plays itself. Nothing waits for an animation to finish before it works.
7. **No motion while the theme changes.** Switching light and dark, or the accent, repaints at once.
8. **No motion from filtering or sorting.** A list rebuilt because the streamer typed in a search box or clicked a column does not animate its rows or roll its numbers.
9. **No motion at startup, and nothing on a page plays again because the page came back.** The page itself slides in on a page switch, but the things on it (folds, rows, counts) show at rest. Only real changes animate.
10. **Drag releases keep their speed.** The dropped row carries on at the speed it was thrown and settles on a spring.
11. **Things come in from where they belong.** Pages and tabs slide the way you went. Popups grow out of their box, right-click menus out of the pointer. A toast comes in from the edge it sits on: the top bar message drops from the top, the voice player at the bottom rises.

## Bans

Do not add any of these, anywhere, even if it looks good on one screen:

- Bounce or wobble on anything except a switch knob or a press, and only if those picks ask for it.
- Crossfading two pages or two tabs into each other.
- Scaling from 0, spinning, flipping cards in 3D.
- Animating height, width, margin or layout of any kind (rule 1).
- Glows, particles, shine sweeps, gradients that move, shaking screens.
- Animating something because it was redrawn rather than because it changed.
- Staggering more than about 8 items. Past that, they arrive together.
- Motion longer than 600 ms for anything the streamer waits on. Only number counts and the goal bar may take that long.
- Timings or curves written in a view (rule 2 of "How to work on motion").

## Shared values

From `MotionCurves`, `MotionPicks` and `Motion`:

| Name | Value | Used for |
| --- | --- | --- |
| Standard | cubic-bezier(0.2, 0, 0, 1) | Changes in place: hover fills, values, bars |
| Enter | cubic-bezier(0.16, 1, 0.3, 1) | Arriving and moving: popups, pages, dialogs, rows |
| Exit | same curve as Enter, shorter | Leaving |
| Spring | stiffness 400, damping 30, mass 0.8, no bounce | The header's Pop |
| Switch | stiffness 1400, damping 36.7, mass 0.8, about 300 ms, a small bounce | Switch knobs |
| Release | stiffness 300, damping 17, mass 0.8, a small bounce | A press letting go |
| Glide | stiffness 260, damping 26, mass 0.8, about 380 ms | Selection marks: pills, underlines, the header dots |
| Drop | stiffness 380, damping 28, mass 0.8, starts at the throw speed | A dropped row settling |
| Page | 24 px in over 300 ms, the old page 16 px out over 165 ms | Page switch |
| Tab | 40 px in over 280 ms, the old tab 28 px out over 155 ms | Tab switch, the Chat window header pages |
| Popup | from 96% (menus 94%) over 300 ms, out to 98% over 200 ms | Dropdowns, popups, right-click menus |
| Dialog | rises 40 px over 300 ms, drops 24 px over 170 ms | Dialogs and windows |
| Fold | 300 ms open, 180 ms closed | Folds, panels that unfold |
| NewLine | 280 ms | New lines pushing the list up |
| HoverOut | 150 ms (in is at once) | Hover |
| Press | down to 94% over 140 ms | Press |
| Toast | 16 px over 300 ms, out over 170 ms | Top bar message, voice player |
| Count | 600 ms | Number change |
| Shake | 0, -6, 6, -4, 4, -2, 0 px over 360 ms | Wrong entry |

## Kinds of motion

"Pick" is the owner's choice from the lab, and what the code does now.

| Kind | Pick |
| --- | --- |
| Page switch | B, slide your way: down the side menu, the new page rises 24 px and a picture of the old one leaves upward; up the menu, the other way round (300 ms). Pages not in the menu rise. |
| Tab switch | B, slide your way: a tab to the right comes in from the right and the old tab leaves to the left (280 ms). Only panels marked `Reveal.Tabs` slide; other swaps fade. |
| Dropdown and popup | B, grow from the box: from 96% out of the edge facing what opened it, no slide (300 ms); out to 98% (200 ms). |
| Right-click menu | B, grow from the pointer: from 94% out of the spot you clicked (300 ms). |
| Dialog | C, rise: up 40 px with no scale (300 ms); drops 24 px as it fades (170 ms). |
| Fold open and closed | B, uncover: the rows below slide and the new rows are uncovered on one clock (300 ms open, 180 ms closed). |
| New line in a list | B, push up: when the list follows its newest line, the lines above glide up by the new line's height while it fades in (280 ms). |
| Hover | B, quick in, slow out: lights up at once, fades away over 150 ms. |
| Press | D, deep and lively: down to 94% (140 ms), back on the Release spring. |
| Switch | B, lively spring: the Switch spring (about 300 ms). |
| Selection glide | D, spring: the Glide spring (about 380 ms). |
| Toast | C, drop from the top: 16 px from the edge it sits on (300 ms). The voice player at the bottom rises. |
| Number change | A, count up (600 ms). Same as before. |
| Wrong entry | A, shake: the message that says what is wrong shakes side to side (360 ms). |
| Tooltip | C, mixed (900 ms). Same as before. |
| Drag and drop | A, spring that keeps your speed: the Drop spring, started at the throw speed. |

## Known breaks of the hard rules

- Timings still written outside `MotionPicks` and `Motion`: the Chat window header's own animations in `Views/HeaderMotion.cs` (recipes choose them), the 0.9 s flash in `Views/Pages.xaml` and the ToggleSwitch track's 160 ms. The waits in `App.xaml.cs`, `Views/Minimap.cs` and `Views/DragRows.cs` are timers, not motion.
- Tooltip waits are set one by one (`RowMenu.cs`, `DragRows.cs`, two in `Pages.xaml`) instead of by one rule.
- `docs/STATUS.md` (29 December 2026, open and close motion) says rows "grow and shrink in height". Check that this is a clip and transform, not a height animation.

## Where each kind is used

This is the map for "nothing missed". It lists every surface by name so a pass can be checked line by line. It is not a status list: progress goes in `docs/STATUS.md`. When you add a window, page, dialog or control style, add it here in the same change.

**Windows.** MainWindow. The side panel windows from `SidePanelWindow.cs`: Chat, Variables, Event Feed. CodeEditorWindow. OverlayPreviewWindow. SpeechPlayerWindow. Each uses Dialog motion to open and close, and its tabs use Tab switch.

**Pages (page switch, plus whatever kinds are on them).** Home, Hub, Live room, Connections overview, Connections, Recipes, Queues, Run history, Commands, Leaderboard, Viewer profile, Timers, Subathon, Currencies, Twitch, YouTube, Kick, Event Feed, Chat, Chat overlay, Chat settings, Activity, Help, User data, Console, Import, Export, Variables, Viewer groups, Overlays, Overlay themes, Canvases, Credits, PNG Tuber, Add to OBS, Place window, AI services, AI assistants, Lights and apps, VTube Studio, Request lists, Discord, Watchers, Webhooks, Captions, Voice control, MIDI, Tip services, Stream Deck, Custom WebSockets, UDP server, HTTP server, WebSocket, Quotes, Voice speak, Voice queue, Voices, Audio filters, Voice viewers, Voice pronunciation, Voice sounds, Voice output, Voice services, Rewards, Redemptions, Rewards modes, Rewards tags, Power-up rewards, Polls, Reward chat, Goals, Spam filter, First words, Watch time, Mods and every mod page, Settings, About.

**Dialogs (45, Dialog motion).** CanvasImport, CommandEditor, Confirm, Connection, Counter, GoalEditor, GoalValues, GroupRules, HttpMapping, IconColor, IncomingWebhook, Look, MenuLayout, MidiDevice, NewFolder, NewRecipe, Personality, PowerUpEditor, Program, Prompt, Pronunciation, QueueEditor, Quote, RecipeEditor, RewardEditor, RunVariable, Scenario, Scenarios, SoundEditor, StateSettings, StepEditor, Tail, TimerEditor, TriggerEditor, UnsavedChanges, Update, ViewerProfile, ViewerVoice, VoiceCommand, VoiceEditor, Watcher, WebSocketPassword, Webhook, WsClient, WsServer.

**Shared control styles in `Themes/Controls.xaml` (Hover and Press unless noted).** PrimaryButton, FlatButton, HelpButton, IconButton, ListRowButton, CardButton, LinkButton, SearchResult, Swatch, ColorDot, Segment (Selection glide), Chip, VariableToggle, ComboToggle and SearchCombo (Dropdown), ToggleSwitch (Switch), TabStripList (Tab switch, Selection glide), SegmentList (Selection glide), StateList (Hover, Selection glide), NavItem (Selection glide), PlainList, GroupedList, GoalList, StepList, IconGrid (Hover, New line, Drag and drop where rows can be moved), SearchBox and every TextBox and PasswordBox (Wrong entry), PickerSlider and ValueSlider, ScrollThumb, GoalBar (Number change), the ContextMenu and MenuItem styles (Right-click menu), the ToolTip style (Tooltip), and the unkeyed styles for ComboBox, CheckBox, RadioButton, Slider, ScrollBar, DataGrid headers and cells.

**Other places.** The 15 popups (search drops, emote box, pickers, suggestion pops): Dropdown. The 46 right-click menus (`RowMenu.cs` and others): Right-click menu. All 904 tooltips: Tooltip. Lists that get new items live (chat, Activity, Event Feed, queues, run history): New line. Folding lists (recipe categories and folders, rewards, sounds, commands, sidebar groups, rows that open for details): Fold. Numbers that change on their own (goals, viewer counts, predictions, the header goal): Number change. Reorderable lists (`DragRows.cs`: steps, recipes, rewards, sounds, goals, tiles): Drag and drop. The top bar message and the voice player: Toast. The Chat window header: its pages use Tab switch, its dots Selection glide, the recipe line Toast and the strip Fold. Every error line in a dialog: Wrong entry.

## Checking motion

- Timings and curves have tests (`MotionCurvesTests`, `NumberRollTests`, `FoldRowTests`). A changed pick changes these tests.
- Not built yet: a `--ui-audit` check that fails on an animation of a layout property or a timing written in a view. Until then, search for them as in "Known breaks".
- The feel can only be checked on Windows. After a motion change, the owner opens the screens it touches with motion slowed down and compares them with the picked style in the lab.
