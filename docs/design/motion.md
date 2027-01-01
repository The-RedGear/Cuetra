# Motion in Cuetra

This is the one reference for how Cuetra moves. Read it before you add, change or remove any animation, and follow it over your own taste. If a rule here is wrong, change this file in the same change as the code and say why in the commit.

**State: draft.** The hard rules and bans below apply now. The look of each kind of motion is waiting for the owner's picks from the motion lab (`docs/design/motion-lab.html`). Where a row in "Kinds of motion" says "Waiting for the lab", keep what Cuetra does today and do not invent a new style.

## How to work on motion

1. Find the kind of motion in "Kinds of motion" below. Every animation in Cuetra is one of those kinds. If what you are building is none of them, stop and ask the owner. Do not make a new kind.
2. Use the shared values in `MotionCurves` (Cuetra.Presentation) and `Motion` (Cuetra.Desktop/Views/Motion.cs). Never write a number of milliseconds or a curve in a view.
3. Check every place in "Where each kind is used" that your change touches. A motion pass is done when every row of that list uses its kind, not when the screen you were looking at looks right.
4. Say in `docs/STATUS.md` what you changed and what you could not check (this cloud sandbox cannot run WPF, so the owner's look on Windows is the real check).

## Hard rules

These come from the owner's brief and from the way WPF draws.

1. **Only animate opacity and render transforms.** That means `Opacity` and a `RenderTransform` made of `TranslateTransform`, `ScaleTransform` or `RotateTransform`. Never animate `Width`, `Height`, `Margin`, `Padding`, `LayoutTransform`, `Canvas.Left` or `Canvas.Top`, grid sizes or font sizes. Those redo the layout of the whole window on every frame, which stutters on a busy stream PC. To grow or shrink something, move the things below it with a transform and uncover it with a clip.
2. **Never start from nothing.** Things arriving start at opacity 0 and 97% scale or 12 px away, never at scale 0.
3. **Everything that opens animates when it closes.** Leaving takes about 0.56 times as long as arriving and uses the same curve, so things get out of the way at once.
4. **Motion can be interrupted.** A new animation starts from where the old one is right now (`HandoffBehavior.SnapshotAndReplace`). Nothing snaps back to its start first.
5. **One clock per change.** When a fold opens, the rows below and the rows that appear move together on one timeline, drawn before the first frame, so nothing overlaps or jumps.
6. **Reduce motion turns it all off.** The Windows setting and Cuetra's own switch both stop every animation, including ones Windows plays itself. Nothing waits for an animation to finish before it works.
7. **No motion while the theme changes.** Switching light and dark, or the accent, repaints at once.
8. **No motion from filtering or sorting.** A list rebuilt because the streamer typed in a search box or clicked a column does not animate its rows or roll its numbers.
9. **No motion at startup or on a page seen before.** A page put back from the page cache shows at rest. Only real changes animate.
10. **Drag releases keep their speed** (once the Drag and drop pick is made): the row carries on at the speed it was thrown and settles on a spring.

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

## Shared values today

From `MotionCurves` and `Motion`:

| Name | Value | Used for |
|---|---|---|
| Standard | cubic-bezier(0.2, 0, 0, 1) | Changes in place: hover fills, values, bars |
| Enter | cubic-bezier(0.16, 1, 0.3, 1) | Arriving and moving: popups, pages, dialogs, rows |
| Exit | same curve as Enter, shorter | Leaving |
| Spring | stiffness 400, damping 30, mass 0.8, no bounce | Switch knobs, presses, the header's Pop |
| Hover | 140 ms | |
| Switch | 180 ms | |
| Open | 320 ms | |
| Close | 180 ms | |
| Layout | 340 ms | |
| Stagger | 35 ms | |

When the lab picks come in, these values change to match them, and this table changes with them.

## Kinds of motion

"Today" is what the code does now. "Pick" is the owner's choice from the lab.

| Kind | Today | Pick |
|---|---|---|
| Page switch | The old page goes at once, the new one fades up 12 px from 99% (320 ms, Enter) | Waiting for the lab |
| Tab switch | The underline glides, the new tab fades up, the old one goes at once | Waiting for the lab |
| Dropdown and popup | Fade and 4 px slide in (150 ms), fade out (100 ms); a picture of the popup fades because WPF hides popups at once | Waiting for the lab |
| Right-click menu | Same as dropdown | Waiting for the lab |
| Dialog | Fades up from 97%, fades and sinks on close, the dimmed window fades | Waiting for the lab |
| Fold open and closed | Rows below slide, new rows settle in 35 ms apart, the arrow turns | Waiting for the lab |
| New line in a list | Fades up 12 px, lines above jump | Waiting for the lab |
| Hover | 140 ms fade both ways | Waiting for the lab |
| Press | Sinks slightly, springs back | Waiting for the lab |
| Switch | Knob on the crisp spring | Waiting for the lab |
| Selection glide | Pill and underlines glide 340 ms, Enter | Waiting for the lab |
| Toast | Top bar message fades | Waiting for the lab |
| Number change | Counts up over 600 ms with the bar | Waiting for the lab |
| Wrong entry | No motion, only the message | Waiting for the lab |
| Tooltip | Mixed waits: 150 ms, 900 ms and the Windows default | Waiting for the lab |
| Drag and drop | The row appears in its slot at once | Waiting for the lab |

## Known breaks of the hard rules

Fix these as part of the first motion slice.

- `src/Cuetra.Desktop/Views/BoxMotion.cs:171` animates the focus ring's `Margin` (rule 1). Use a `ScaleTransform` on the ring instead.
- Timings written outside `Motion.cs`, in 6 files: `App.xaml.cs`, `Views/Pages.xaml`, `Views/OpenClose.cs`, `Views/DragRows.cs`, `Views/Minimap.cs`, `Views/PageTransition.cs` (8 places). Move each to a named value.
- Tooltip waits are set one by one (`RowMenu.cs`, `DragRows.cs`, two in `Pages.xaml`) instead of by one rule.
- `docs/STATUS.md` (29 December 2026, open and close motion) says rows "grow and shrink in height". Check that this is a clip and transform, not a height animation.

## Where each kind is used

This is the map for "nothing missed". It lists every surface by name so a pass can be checked line by line. It is not a status list: progress goes in `docs/STATUS.md`. When you add a window, page, dialog or control style, add it here in the same change.

**Windows.** MainWindow. The side panel windows from `SidePanelWindow.cs`: Chat, Variables, Event Feed. CodeEditorWindow. OverlayPreviewWindow. SpeechPlayerWindow. Each uses Dialog motion to open and close, and its tabs use Tab switch.

**Pages (page switch, plus whatever kinds are on them).** Home, Hub, Live room, Connections overview, Connections, Recipes, Queues, Run history, Commands, Leaderboard, Viewer profile, Timers, Subathon, Currencies, Twitch, YouTube, Kick, Event Feed, Chat, Chat overlay, Chat settings, Activity, Help, User data, Console, Import, Export, Variables, Viewer groups, Overlays, Overlay themes, Canvases, Credits, PNG Tuber, Add to OBS, Place window, AI services, AI assistants, Lights and apps, VTube Studio, Request lists, Discord, Watchers, Webhooks, Captions, Voice control, MIDI, Tip services, Stream Deck, Custom WebSockets, UDP server, HTTP server, WebSocket, Quotes, Voice speak, Voice queue, Voices, Audio filters, Voice viewers, Voice pronunciation, Voice sounds, Voice output, Voice services, Rewards, Redemptions, Rewards modes, Rewards tags, Power-up rewards, Polls, Reward chat, Goals, Spam filter, First words, Watch time, Mods and every mod page, Settings, About.

**Dialogs (44, Dialog motion).** CanvasImport, CommandEditor, Confirm, Connection, Counter, GoalEditor, GoalValues, GroupRules, HttpMapping, IconColor, IncomingWebhook, Look, MenuLayout, MidiDevice, NewFolder, Personality, PowerUpEditor, Program, Prompt, Pronunciation, QueueEditor, Quote, RecipeEditor, RewardEditor, RunVariable, Scenario, Scenarios, SoundEditor, StateSettings, StepEditor, Tail, TimerEditor, TriggerEditor, UnsavedChanges, Update, ViewerProfile, ViewerVoice, VoiceCommand, VoiceEditor, Watcher, WebSocketPassword, Webhook, WsClient, WsServer.

**Shared control styles in `Themes/Controls.xaml` (Hover and Press unless noted).** PrimaryButton, FlatButton, HelpButton, IconButton, ListRowButton, CardButton, LinkButton, SearchResult, Swatch, ColorDot, Segment (Selection glide), Chip, VariableToggle, ComboToggle and SearchCombo (Dropdown), ToggleSwitch (Switch), TabStripList (Tab switch, Selection glide), SegmentList (Selection glide), NavItem (Selection glide), PlainList, GroupedList, GoalList, StepList, IconGrid (Hover, New line, Drag and drop where rows can be moved), SearchBox and every TextBox and PasswordBox (Wrong entry), PickerSlider and ValueSlider, ScrollThumb, GoalBar (Number change), the ContextMenu and MenuItem styles (Right-click menu), the ToolTip style (Tooltip), and the unkeyed styles for ComboBox, CheckBox, RadioButton, Slider, ScrollBar, DataGrid headers and cells.

**Other places.** The 15 popups (search drops, emote box, pickers, suggestion pops): Dropdown. The 46 right-click menus (`RowMenu.cs` and others): Right-click menu. All 904 tooltips: Tooltip. Lists that get new items live (chat, Activity, Event Feed, queues, run history): New line. Folding lists (recipe categories and folders, rewards, sounds, commands, sidebar groups, rows that open for details): Fold. Numbers that change on their own (goals, viewer counts, predictions, the header goal): Number change. Reorderable lists (`DragRows.cs`: steps, recipes, rewards, sounds, goals, tiles): Drag and drop. The top bar message: Toast.

## Checking motion

- Timings and curves have tests (`MotionCurvesTests`, `NumberRollTests`, `FoldRowTests`). A changed pick changes these tests.
- Not built yet: a `--ui-audit` check that fails on an animation of a layout property or a timing written in a view. Until then, search for them as in "Known breaks".
- The feel can only be checked on Windows. After a motion change, the owner opens the screens it touches with motion slowed down and compares them with the picked style in the lab.
