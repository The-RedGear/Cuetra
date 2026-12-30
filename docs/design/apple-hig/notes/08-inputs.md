# Apple HIG study notes: Inputs

Source: Apple Human Interface Guidelines, Inputs section (14 pages). Study digest written in our own words.

# Batch summary

- Never depend on one input method. Every page repeats it: gestures, touch, eyes, motion, nearby interactions and game controllers all need a fallback, and on Mac everything must work from keyboard plus pointer alone.
- Standard behaviors stay standard. Do not repurpose familiar gestures, system trackpad gestures or standard keyboard shortcuts for app-specific actions, and do not invent a custom gesture for something a standard one already covers.
- Custom shortcuts and gestures are for the few most frequent app-specific actions only. They supplement visible controls (a shortcut swipe plus a Back button), never replace them.
- Modifier key discipline on desktop: Command is the main modifier, Shift is secondary and related, Option is for rare power features, Control is avoided. List them in the order Control, Option, Shift, Command.
- Feedback must be immediate and visible. A gesture, crown turn, press or hover with no visual response reads as broken. Unavailable actions must look clearly unavailable, and say why when possible.
- Accidental input is common (double tap, squeeze, resting a thumb on a remote). Map easy-to-trigger inputs only to nondestructive, undoable actions, and never let hover alone trigger an action.
- Focus belongs to the person. Do not move focus without their input, except to a nearby item when the focused one disappears during keyboard or arrow navigation. Use a focus ring for text and search fields and a full-row highlight for lists.
- Hit regions should be generous and contiguous: about 12 pt padding around bezeled elements and 24 pt around bezel-less ones. Touch targets at least 44x44 pt for frequent controls and 28x28 pt for minor ones.
- Pointer and hover effects should be purposeful and consistent: system effects for standard-looking controls, no decorative effects, no instructional text attached to the pointer, and annotations (like live width and height) only when they add information.
- Short, verb-first action labels (max three words, title case, present tense, no articles) are the pattern wherever the system lists your actions.

## Inputs

- Overview page only. It lists the 13 input topics: Action button, Apple Pencil and Scribble, Camera Control, Digital Crown, Eyes, Focus and selection, Game controls, Gestures, Gyroscope and accelerometer, Keyboards, Nearby interactions, Pointing devices, Remotes.
- The framing: people control apps and enter data through many different input methods, and each has its own conventions.

**For a Windows desktop app:** The input topics that matter on a desktop are keyboards, pointing devices, focus and selection, and touch as a secondary input. Treat those four pages as the core references.

## Action button

- Hardware button on supported iPhone and Apple Watch models. Runs an App Shortcut or a system function (for example flashlight). On Apple Watch Ultra it also supports activity actions such as workouts and dives.
- The person picks its function at device setup and can change it later in Settings. Pressing it runs the chosen App Shortcut the same way Siri or Spotlight would.
- Think of it as a fast path to a function someone uses regularly.
- Offer a set of your app's essential functions as actions (example: "Start Egg Timer" in a cooking app). Do not offer an "open the app" shortcut: the system already provides that, plus app icon, widgets and complications.
- Action labels: title-style capitalization, start with a verb, present tense, no articles or prepositions, as short as possible, maximum three words. Example: "Start Race", not "Started Race" or "Start the Race".
- Let the system teach people how to set it up. Do not duplicate the Settings guidance or system tips in your own content.
- Platforms: not supported in iPadOS, macOS, tvOS, visionOS.
- iOS: let actions run without leaving the current context, using Live Activities and custom snippets. Example: "Set Timer" asks for a duration then starts a Live Activity countdown without opening Clock.
- watchOS: first press can drop a waypoint, start a dive, or begin a specific workout. Later presses can do secondary actions such as marking a segment or moving to the next part of a multi-part workout.
  - A secondary function should follow logically from the first press and make sense in context, since people often press without looking. Think hard before offering more than one secondary function: it raises cognitive load.
  - Use later presses to add functionality, not to stop or end the task. Put "stop" in the interface instead.
  - Pressing the Action button and side button together should pause the current activity. Exception: diving apps, where pausing could be dangerous (losing track of depth or time underwater).

**For a Windows desktop app:** Label quick actions (hotkeys, deck buttons, recipe actions) with short verb-first names, max three words, such as "Start Raid Alert". A repeated press of the same trigger should advance or support the action, not silently stop it; put stopping in the UI.

## Apple Pencil and Scribble

- iPad only (not supported in iOS, macOS, tvOS, visionOS, watchOS). Pencil gives pixel-level precision for notes, sketching, painting and markup. Scribble turns handwriting into text in any text field, on device and private.
- Best practices:
  - Support what people naturally try with real pens and pencils, such as writing in margins.
  - Let people decide when to switch between Pencil and finger. Controls must respond to Pencil too, otherwise they look broken or out of battery. (Scribble itself is Pencil-only.)
  - Mark immediately when the tip touches the screen. No button tap or special mode first.
  - Respond to tilt (altitude), pressure (force), orientation (azimuth) and barrel roll. Map pressure to continuous properties such as opacity or brush size, and keep it simple.
  - Visual feedback must look like direct, immediate manipulation of the touched content, never an action somewhere else on screen.
  - Design for left and right hands: do not put controls where either hand covers them, or let people move the controls.
- Hover:
  - Use hover to preview what the mark will be (size, color).
  - Avoid changing the preview continuously as height changes; it is distracting and does not clarify anything.
  - Never use hover to trigger an action, especially a destructive one. Hover is imprecise.
  - Preview a value near the middle of a dynamic range (opacity, flow). Max pressure previews can hide the area; min pressure previews can be invisible.
  - Hover can surface relevant controls near the mark, for example a menu of tool sizes on squeeze or a keyboard modifier, so the hand does not travel.
  - Prefer hover previews for Pencil only, not for a pointing device, so the two do not look the same.
- Double tap:
  - Respect the person's system setting. Default is toggle current tool and eraser; alternatives are toggle current and previous tool, show or hide the color picker, or nothing.
  - If those settings do not fit your app, you can still use double tap to switch modes (example: raise and lower modes of a 3D mesh tool).
  - Custom double-tap behavior needs a control to choose it, a visible indication of the current mode, should be discoverable, and must be off by default.
  - Never use double tap to change content, since it can happen by accident. Prefer easily undone actions; never destructive ones.
- Squeeze (Apple Pencil Pro):
  - Only works when the iPad screen is on and the Pencil is not touching it, so people may not be looking at the result.
  - People may map squeeze to an App Shortcut instead of your action.
  - One quick squeeze, one discrete action. Not held, not repeated, because squeezing hard is tiring. Show the result promptly.
  - Show any revealed UI (like a context menu) near the Pencil tip.
  - Nondestructive and easy to undo, since accidental squeezes happen.
- Barrel roll (Pencil Pro): only for changing the mark itself (for example rotating a highlighter angle). Never for navigation or showing controls.
- Scribble:
  - Works by default in all standard text components (text fields, text views, search fields, web editable fields) except password fields. Custom fields should not require a tap before writing.
  - Make it available anywhere text entry feels natural, even without a visible field (example: writing in blank space below the last reminder to create a new one).
  - Do not distract while writing: no autocompletion suggestions while writing, hide placeholder text as soon as writing starts.
  - Keep the field still while someone writes. If it must move or resize, wait until they pause.
  - No autoscrolling of text while writing or selecting.
  - Give enough room to write: enlarge the field before writing starts or during a pause, never while writing.
- Custom drawing (PencilKit):
  - Canvas colors adapt to Dark Mode by default. When drawing over existing content like a PDF or photo, turn off the adaptation so markup stays sharp.
  - In compact environments the tool picker has no undo and redo, so add them to a toolbar. Consider the standard 3-finger undo and redo gesture too.

**For a Windows desktop app:** Hover should only preview, never act. Fields should not jump, resize or autoscroll while someone is typing in them; defer layout changes until they pause.

## Camera Control

- iPhone 16 and iPhone 16 Pro hardware control. Opens your camera experience. A light press shows an overlay extending from the bezel; a light double press shows the available controls; sliding the finger on the control adjusts the value.
- Not supported in iPadOS, macOS, watchOS, tvOS, visionOS.
- Anatomy: two control types. A slider for a range of values (for example contrast). A picker for discrete options (for example grid on or off). The system also offers optional standard zoom and exposure controls.
- Best practices:
  - Use SF Symbols for controls; custom symbols are not supported. Symbols show the function, not the current state.
  - Keep control names short. Labels follow Dynamic Type, and long ones can cover the viewfinder.
  - Show units or symbols with slider values (EV, %, or a custom string) so the value has context.
  - Define prominent values (most used, or evenly spaced like major zoom steps); the slider snaps to them more easily.
  - Leave room for the overlay next to the control in both portrait and landscape. Keep your UI out of those areas and let the viewfinder fill the screen.
  - Minimize distractions: when the overlay shows, do not duplicate its sliders and toggles in your own UI.
  - Enable or disable controls by mode (for example disable video controls in photo mode). Controls cannot be added or removed at runtime.
  - Put the most used controls in the middle and less used ones at the sides. The system remembers the last control used in your app.
  - Provide a locked camera capture extension so the control can launch your camera from the lock screen, Home Screen, or other apps.

**For a Windows desktop app:** Always show units next to numeric values (ms, %, dB, px). For sliders, consider snap points at common values. Disable, rather than remove, controls that do not apply to the current mode.

## Digital Crown

- Hardware input on Apple Vision Pro and Apple Watch. Not supported in iOS, iPadOS, macOS, tvOS.
- Vision Pro: system uses only (apps do not get crown data). Adjust volume, adjust immersion in a portal, Environment, or Full Space app, recenter content, open Accessibility settings, exit to Home View.
- Apple Watch:
  - Since watchOS 10 the crown is the primary navigation input: Smart Stack widgets on the face, vertical app list on Home Screen, vertically paginated tabs, lists and variable-height pages inside apps.
  - Apps cannot respond to crown presses; those are reserved for the system (for example Home Screen).
  - Most models give haptic detents while turning. Default is linear detents at fixed distances; some system controls like tables give a detent per new row.
  - Anchor app navigation to the crown with vertical lists, tabs and scroll views, and always back it up with touch equivalents.
  - Where navigation is not needed, use the crown to inspect data (example: World Clock advances the time of day at a location).
  - Always give visual feedback to crown turns, or people assume it does nothing.
  - Match update speed to turning speed for precise control; never change values so fast people cannot pick one.
  - Use default haptics when they fit. Turn detents off if they clash with your animation. Tables can switch to linear detents when row heights vary a lot.

**For a Windows desktop app:** Scroll-wheel adjustments of values should give visible feedback on every notch and scale with wheel speed without overshooting. Otherwise Not applicable.

## Eyes

- visionOS only (not iOS, iPadOS, macOS, tvOS, watchOS). Looking at an element targets it; the system shows a hover effect meaning an indirect tap will act on it.
- Some components expand on look (tab bar reveals labels; a button can show a tooltip). A single tab highlights before the bar expands so it can be selected first.
- Privacy: apps are not told where someone looks before they tap. System components report the tap.
- Focus effects (keyboard or controller navigation) are a separate system from the hover effect.
- Best practices:
  - Always offer multiple ways to interact, including accessibility features.
  - Visual comfort: keep needed objects in the field of view. Avoid forcing many fast eye movements over a wide area or across depths. Full Space apps can request head pose to place content.
  - Place content you read or use over time at least 1 meter away. Only place content close if it is used briefly.
  - Prefer standard components, which respond consistently to gaze.
- Making items easy to see:
  - Minimize visual noise and especially motion, which pulls the eyes (particularly in peripheral vision). Revealing content next to a button being looked at can pull the gaze away.
  - Space interactive items: at least 16 pt margin around each item, or centers at least 60 pt apart.
  - Avoid repeating patterns or textures across the whole field of view; eyes lock onto elements and depth looks wrong.
- Encouraging interaction:
  - Use subtle cues to draw attention to the likely item: near center, gentle motion, more contrast, color or scale variation. Noticeable, not flashy.
  - Prefer rounded shapes for interactive items; eyes drift to corners on square shapes.
  - Multi-element components (image plus label) need one containing shape the system can highlight as a whole.
- Custom hover effects:
  - You define two states (with and without effect). The system applies it outside your process, so your app never knows when it is showing and cannot run code on look (example: a hover can show a favorite symbol but cannot perform favoriting).
  - Use custom effects for special moments only. Too many dilute impact, distract, and can cause discomfort.
  - Choose a delay: none (default) for subtle or inviting effects like a slider knob appearing; short for things people may act on quickly like tab bar expansion; long for extra information like tooltips.
  - Keep at least one primary view unchanged between states for visual stability.
  - Test thoroughly, ideally on device.

**For a Windows desktop app:** Keep interactive items spaced so they are easy to target, and avoid motion right next to where someone is looking or clicking. Tooltips should appear after a longer delay than lightweight hover highlights.

## Focus and selection

- Focus shows which object an interaction will target, enabling component-by-component navigation with keyboard, remote or controller.
- Focusing often also selects, except where auto-selecting would cause a disruptive context change such as opening a view. In tvOS, selecting is a separate press.
- iPadOS and macOS show focus with a ring or highlight; tvOS uses parallax depth. The combination is called a focus system or focus model.
- Not supported in iOS or watchOS.
- Best practices:
  - Rely on system focus effects; build custom ones only if absolutely necessary.
  - Do not move focus without the person's input. Exception: when navigating with discrete directional input (keyboard, remote, controller) and the focused item disappears, move focus to a nearby item one step away. Otherwise, when the focused item disappears, just hide the focus indicator.
  - Match the platform's focus scope. On iPadOS and macOS, Full Keyboard Access lets people reach every control, so app-level focus only needs content elements (list items, text fields, search fields), not buttons, sliders, toggles. On tvOS, every element must be focusable.
  - Match platform visuals. iPadOS and macOS: a focused list item uses white text with an accent-color background highlight; unfocused items use normal text color with a gray highlight.
  - Use a focus ring for text and search fields; use a full-row highlight in lists and collections. A ring can work for an item that fills a cell, like a photo.
- iPadOS (15 and later):
  - Focus groups represent areas (sidebar, grid, list). Tab moves between focus groups. Arrow keys move between items within the current group.
  - Tab order follows reading order: leading to trailing, top to bottom. Adjust custom views so the order makes sense; group a vertical stack as one focus group if focus should go down it before moving sideways.
  - Give the most important item in a group higher priority so it gets focus when the group does.
  - Halo effect (focus ring): outline that follows the item shape; can be refined for rounded corners or custom paths and repositioned if clipped or covered (for example by a badge).
  - Highlighted appearance: text in accent color; it indicates focus but is not technically a focus effect.
- tvOS:
  - In full-screen content, gestures act on the content, not focus.
  - Avoid a pointer; use focus for menus. If a pointer is required (for example gameplay), make it highly visible and integrated.
  - Up to five visually distinct focus states: unfocused (less prominent), focused (elevated, lit, animated, often larger, so supply larger assets and leave room), highlighted (instant feedback on press, for example brief color invert), selected (activated, for example a filled heart), unavailable (inactive, cannot be focused or chosen).
- visionOS: same focus system as iPadOS and tvOS for keyboards and controllers; gaze uses hover, not focus.

**For a Windows desktop app:** Make Tab move between regions (sidebar, list, editor) and arrow keys move within a region, in reading order, with the most important item receiving focus first. Never steal focus on your own; when a focused list item is deleted, move focus to its neighbor. Use a focus ring on text inputs and full-row accent highlights in lists.

## Game controls

- Support physical controllers and the platform's default input. Not everyone owns a controller, and players like their familiar input method. Controllers work on every platform except watchOS.
- Touch controls (iOS, iPadOS; Touch Controller framework):
  - Decide whether virtual overlay controls are needed. They help games with many actions or movement; otherwise prefer direct interaction (tap an object to select it instead of a select button).
  - Place buttons within safe areas, away from the Home indicator and Dynamic Island. Frequent buttons near the thumb but outside the circular zones used for movement and camera. Secondary controls such as menus at the top.
  - Minimum size: 44x44 pt for frequent controls, 28x28 pt for less important ones like menus.
  - Always show a press state visible even under the finger (for example a glow), combined with sound and haptics.
  - Use symbols that show the action (a weapon for attack), not abstract shapes or controller names like A, X, R1.
  - Show and hide controls based on context; hide unavailable actions; for example hide movement controls until the screen is touched.
  - Combine functions into one control using double tap or touch and hold for variants (hold for a powered attack); merge walk and sprint into one control. Avoid simultaneous or sequential multi-button presses.
  - Movement on the left side, camera on the right, each with the largest possible input area. Movement thumbstick appears wherever the thumb lands; camera pans by direct touch rather than a virtual stick.
- Physical controllers:
  - Always have a fallback to the default input: touch on iPhone and iPad, keyboard plus trackpad or mouse on Mac, remote on Apple TV, eyes and hands on Vision Pro.
  - tvOS and visionOS games may require a controller (App Store shows a "Game Controller Required" badge). People can still launch without one, so detect and gracefully prompt to connect.
  - Detect paired controllers automatically rather than requiring manual setup.
  - Show the connected controller's own labels and colors, not generic names.
  - UI navigation mapping outside gameplay, on all Apple platforms: A activates a control; B cancels or goes back; left shoulder goes to the screen or section on the left; right shoulder goes to the one on the right; either thumbstick or the D-pad moves selection; Home or logo is reserved for the system; Menu opens settings or pauses. X, Y, and both triggers have no defined UI role.
  - With multiple controllers, show glyphs for the one actively in use; in multiplayer, use the right labels for each player's controller; list buttons together if referring to several controllers.
  - Prefer symbols over text for controller buttons.
- Keyboards (games):
  - Prioritize single-key commands, easy while also using a mouse. First letters work well (I for Inventory, M for Map); put the main action on Space because it is large.
  - Test comfort on an Apple keyboard: a binding using Control on other keyboards may belong on Command on a Mac, since Command sits next to Space and is easy to reach with W, A, S, D.
  - Consider key proximity: place high-value commands near W, A, S, D; group related actions on adjacent keys (number keys for inventory categories).
  - Let players customize key bindings, with sensible defaults.
- Platforms: nothing extra for iOS, iPadOS, macOS, tvOS. Not supported in watchOS.
- visionOS: spatial controllers (for example PlayStation VR2 Sense) should mirror hand input: look plus trigger for indirect interaction, reach out plus trigger for direct interaction.

**For a Windows desktop app:** If hotkeys can be bound, allow full customization with sensible defaults, and favor easy single keys or simple combos for frequent actions. When showing a controller or deck button, display that device's own labels or a symbol for the action, not internal codes. Detect connected devices automatically instead of asking for manual setup.

## Gestures

- Basic gestures (tap, swipe, drag) exist on every platform; people expect them to work everywhere.
- Best practices:
  - Offer more than one way to do things (voice, keyboard, Switch Control). Do not assume someone can perform a given gesture.
  - Respond consistently with expectations: tap activates or selects. Do not use a familiar gesture for an app-unique action, and do not invent a gesture for a standard action like pressing a button or scrolling.
  - Be as responsive as possible: give feedback during the gesture that predicts the result and, if needed, shows how far or what kind of movement completes it.
  - Show when a gesture is unavailable, or people think the app froze or they did it wrong (example: a locked object should show it is locked; an unavailable button must look clearly different from an available one).
- Custom gestures:
  - Only when necessary, for frequent specialized tasks not covered by existing gestures (games, drawing). Must be discoverable, easy to perform, distinct from other gestures, and never the only way to do something important.
  - Make them easy to learn with teaching moments and real-world testing. If it is hard to explain simply, it is too hard.
  - Shortcut gestures supplement standard controls, they do not replace them (example: edge swipe to go back, while still keeping the Back button).
  - Do not conflict with system gestures (watchOS edge swipe, visionOS hand roll for overlays). Games and immersive experiences can defer system gestures in specific cases.
- iOS and iPadOS extra gestures: three-finger swipe left is undo, right is redo; three-finger pinch in is copy, pinch out is paste; four-finger swipe switches apps (iPadOS only); shake is undo or redo. Simultaneous gesture recognition can help games (joystick plus fire buttons), rarely other apps.
- macOS:
  - Primary inputs are keyboard and pointing device. Magic Trackpad, Magic Mouse and touch-surface controllers support gestures. Macs with touch displays, and iPads via Sidecar, allow touch as a secondary input.
  - When supporting touch, keep the layout and control sizes the same. People switch inputs often, so the interface must stay stable.
  - Enlarge tap targets, not the controls, so touches slightly outside the visual bounds still land. Standard controls do this automatically.
  - Consider expandable controls: for small or dense controls, show a temporary touch-sized version on tap that stays usable while held and lingers briefly after release. Standard steppers, sliders and dials do this automatically.
  - Touch must never be the only way to reach a feature; everything works with keyboard and pointer. Conversely, give touch equivalents for pointer-only actions such as shift-drag or hover menus.
  - Reuse gestures people already know from iPhone, iPad or Mac trackpad, and check they do not conflict with macOS system gestures.
  - Custom gestures must work on both touch and trackpad; use modifier keys where needed.
- tvOS: standard gestures via the Siri Remote or touch-surface controllers.
- visionOS:
  - Indirect gestures: look to target, then pinch fingers to act from any distance, with little movement. Prefer them for UI and common components.
  - Direct gestures: physically touch objects within reach. Tiring to keep arms raised, so best for infrequent use. All standard gestures have direct versions.
  - Direct gestures: touch selects or activates; touch and hold opens a context menu; touch and drag moves; double touch previews or selects a word; swipe reveals actions, dismisses or scrolls; two-hand pinch and drag together or apart zooms; two-hand pinch and drag in a circle rotates.
  - Support standard gestures (tap first) everywhere. Offer both indirect and direct where possible; reserve direct and custom gestures for close-up objects or game motions.
  - Do not require specific body movements or positions; offer alternatives.
  - Custom gestures need a Full Space and permission for hand data. Prioritize comfort (raised arms tire quickly, repeated motions strain joints); be careful with multi-finger or two-hand gestures and offer simpler alternatives; do not require a specific hand.
  - visionOS 2 and later: looking at the palm and gesturing opens Home and Control Center overlays (looking up from visionOS 1 remains as an accessibility option). Keep the area around the hand clear; avoid anchoring content to hands or wrists. Full Space immersive apps can defer the overlay so a tap is required first (visionOS 1 apps defer by default). Be careful with hand, wrist and forearm roll motions, which are reserved for overlays.
- watchOS double tap (watchOS 11 and later): scrolls lists and scroll views, advances vertical tabs, and can run a designated primary action (toggle or button) in an app, widget or Live Activity in the Smart Stack; in notifications it runs the first nondestructive action. Do not set a primary action in views with lists, scroll views or vertical tabs. Choose the most used button as the primary action (example: play/pause).
- Standard gestures across platforms:
  - Tap (all six platforms): activate a control, select an item.
  - Swipe (all): reveal actions and controls, dismiss, scroll.
  - Drag (all): move a UI element.
  - Touch or pinch and hold (all): reveal extra controls or functions.
  - Double tap (all): zoom in, zoom out if already zoomed, open an item on a touch Mac, primary action on Apple Watch Series 9 and later and Ultra 2 and later.
  - Zoom (all but watchOS): zoom or magnify.
  - Rotate (all but watchOS): rotate a selected item.
- macOS trackpad versus touch display equivalents:
  - Select: primary click / tap.
  - Open: double click / double tap.
  - Scroll: two fingers up or down / one finger up or down.
  - Zoom: pinch / pinch.
  - Rotate: two fingers around each other / same.
  - Context menu: secondary click / touch and hold.
  - Drag: click and drag / touch and hold, then drag.

**For a Windows desktop app:** Every feature must work from keyboard and mouse alone; touch, if supported, is secondary and must not change the layout or control sizes, only enlarge hit targets. Make unavailable actions visibly unavailable and explain why. Any shortcut gesture (drag-to-reorder, double-click to edit) needs a visible control doing the same thing.

## Gyroscope and accelerometer

- Motion data available in iOS, iPadOS and watchOS; tvOS apps can read the Siri Remote gyroscope.
- Use motion data only for a real benefit (fitness feedback, enhanced gameplay). Do not collect it just to have it.
- Accessing motion data requires explanatory copy shown in a system permission prompt the first time; people can allow or deny.
- Outside active gameplay, do not use motion to directly manipulate the interface: hard to repeat precisely, physically hard for some people, and costs battery.
- No extra platform considerations listed.

**For a Windows desktop app:** Any permission request should explain in plain words why the data is needed, and only collect data that gives the user a clear benefit. Otherwise Not applicable.

## Keyboards

- Physical keyboards connect to every device except Apple Watch. Mac users use one constantly, iPad users often. Many games and heavy text entry benefit.
- A keyboard shortcut is a primary key plus one or more modifiers (Control, Option, Shift, Command). In games, single-key shortcuts are called key bindings.
- Best practices:
  - Support Full Keyboard Access (iOS, iPadOS, macOS, visionOS): navigate and activate windows, menus, controls and system features with only the keyboard. Test by enabling it in Accessibility settings.
  - On iPadOS, support keyboard navigation in text fields, text views, sidebars, collection and custom views, but not for controls like buttons, segmented controls, switches. Full Keyboard Access handles those, plus gesture interactions like drag and drop.
  - Respect standard shortcuts. For a frequent unique action, create a new shortcut instead of repurposing a standard one. Games still keep standards like Command-Q but should allow rebinding.
- Do not repurpose standard shortcuts, unless the standard action makes no sense in your app (example: an app without text editing can use Command-I for Get Info instead of Italic).
- Standard macOS shortcuts (full list):
  - Space: Command-Space shows or hides Spotlight. Shift-Command-Space varies. Option-Command-Space shows Spotlight results window. Control-Command-Space shows the Special Characters window.
  - Tab: Shift-Tab moves through controls in reverse. Command-Tab moves to the next most recently used app. Shift-Command-Tab moves backward through open apps. Control-Tab moves focus to the next group of controls in a dialog, or the next table when Tab moves between cells. Control-Shift-Tab moves focus to the previous group.
  - Esc: cancel the current action or process. Option-Command-Esc opens Force Quit.
  - Eject: Control-Command-Eject quits all apps (after saving) and restarts. Control-Option-Command-Eject quits all apps (after saving) and shuts down.
  - F1: Control-F1 toggles full keyboard access.
  - F2: Control-F2 focuses the menu bar.
  - F3: Control-F3 focuses the Dock.
  - F4: Control-F4 focuses the active or next window. Control-Shift-F4 focuses the previously active window.
  - F5: Control-F5 focuses the toolbar. Command-F5 toggles VoiceOver.
  - F6: Control-F6 focuses the first or next panel. Control-Shift-F6 focuses the previous panel.
  - F7: Control-F7 temporarily overrides keyboard access mode in windows and dialogs.
  - F8, F9, F10: vary. F11: show desktop. F12: hide or show Dashboard.
  - Grave accent: Command-` activates the next window of the front app. Shift-Command-` activates the previous window. Option-Command-` focuses the window drawer.
  - Hyphen: Command-Hyphen decreases selection size. Option-Command-Hyphen zooms out when screen zoom is on.
  - Command-Left bracket left-aligns. Command-Right bracket right-aligns. Command-Pipe centers.
  - Command-Colon shows the Spelling window. Command-Semicolon finds misspelled words.
  - Command-Comma opens the app's settings window. Control-Option-Command-Comma decreases screen contrast.
  - Command-Period cancels an operation. Control-Option-Command-Period increases screen contrast.
  - Command-Question mark opens the app's Help menu.
  - Option-Command-Forward slash toggles font smoothing.
  - Shift-Command-Equal sign increases selection size. Option-Command-Equal sign zooms in when screen zoom is on.
  - 3: Shift-Command-3 captures the screen to a file. Control-Shift-Command-3 captures the screen to the clipboard.
  - 4: Shift-Command-4 captures a selection to a file. Control-Shift-Command-4 captures a selection to the clipboard.
  - 8: Option-Command-8 toggles screen zoom. Control-Option-Command-8 inverts screen colors.
  - A: Command-A selects all items or all characters in a field. Shift-Command-A deselects all.
  - B: Command-B toggles bold.
  - C: Command-C copies. Shift-Command-C shows the Colors window. Option-Command-C copies text style. Control-Command-C copies formatting settings to the clipboard.
  - D: Option-Command-D shows or hides the Dock. Control-Command-D shows the Dictionary definition of the selected word.
  - E: Command-E uses the selection for find.
  - F: Command-F opens Find. Option-Command-F jumps to the search field. Control-Command-F enters full screen.
  - G: Command-G finds next. Shift-Command-G finds previous.
  - H: Command-H hides the app's windows. Option-Command-H hides all other apps.
  - I: Command-I toggles italic, or shows an Info window. Option-Command-I shows an inspector window.
  - J: Command-J scrolls to the selection.
  - M: Command-M minimizes the active window. Option-Command-M minimizes all of the app's windows.
  - N: Command-N opens a new document.
  - O: Command-O shows the open-document dialog.
  - P: Command-P prints. Shift-Command-P shows Page Setup.
  - Q: Command-Q quits the app. Shift-Command-Q logs out. Option-Shift-Command-Q logs out without confirmation.
  - S: Command-S saves (new document or a version). Shift-Command-S duplicates or Save As.
  - T: Command-T shows the Fonts window. Option-Command-T shows or hides a toolbar.
  - U: Command-U toggles underline.
  - V: Command-V pastes at the insertion point. Shift-Command-V pastes as (for example Paste as Quotation). Option-Command-V applies one object's style to the selection. Option-Shift-Command-V pastes and matches the surrounding text style. Control-Command-V applies formatting settings.
  - W: Command-W closes the active window. Shift-Command-W closes a file and its windows. Option-Command-W closes all of the app's windows.
  - X: Command-X cuts to the clipboard.
  - Z: Command-Z undoes. Shift-Command-Z redoes (when undo and redo are separate commands).
  - Right arrow: Command-Right switches to the Roman script layout. Shift-Command-Right extends selection to the next semantic unit (usually end of line). Shift-Right extends one character right. Option-Shift-Right extends to end of word, then next word. Control-Right moves focus to another value or cell, such as in a table.
  - Left arrow: Command-Left switches to the system script layout. Shift-Command-Left extends to the previous semantic unit (usually start of line). Shift-Left extends one character left. Option-Shift-Left extends to start of word, then previous word. Control-Left moves focus to another value or cell.
  - Up arrow: Shift-Command-Up extends upward to the next semantic unit (usually start of document). Shift-Up extends to the line above at the same horizontal position. Option-Shift-Up extends to start of paragraph, then the next paragraph. Control-Up moves focus to another value or cell.
  - Down arrow: Shift-Command-Down extends downward to the next semantic unit (usually end of document). Shift-Down extends to the line below. Option-Shift-Down extends to end of paragraph, then next paragraph (including the paragraph terminator in cut, copy, paste). Control-Down moves focus to another value or cell.
- Input source shortcuts (not tied to menu commands): Control-Space toggles current and last input source. Control-Option-Space goes to the next input source. Any modifier plus Command-Space varies. Command-Right arrow and Command-Left arrow switch between Roman and system script layouts.
- Custom shortcuts:
  - Only for the most frequently used app-specific commands. Too many makes the app seem hard to learn.
  - Use modifiers the expected way: Command while dragging moves items as a group; Shift while drag-resizing locks aspect ratio; holding an arrow key moves the selection by the smallest app unit until released.
  - Modifier roles: Command is the main modifier for custom shortcuts. Shift is a secondary modifier that complements a related shortcut. Option is for less common commands and power features, used sparingly. Control should be avoided because the system uses it for many features (focus movement, screenshots).
  - Some languages need modifiers to type certain characters (French keyboard: Option-5 makes "{"). Command is usually safe; avoid extra modifiers on characters that are not on all keyboards; if you must use a non-Command modifier, use it only with letters.
  - Order multiple modifiers as Control, Option, Shift, Command.
  - Do not add Shift for the upper character of a two-character key; name the upper character instead. Example: Help is Command-Question mark, not Shift-Command-Slash (Command-Slash is Hide Status Bar).
  - Let the system localize shortcuts for the connected keyboard and mirror them for right-to-left layouts.
  - Do not build a shortcut for an unrelated command by adding a modifier to an existing one (Shift-Command-Z must stay related to undo and redo).
- Platforms: nothing extra for iOS, iPadOS, macOS, tvOS. Not supported in watchOS.
- visionOS: holding Command on a connected keyboard shows a shortcut interface grouped into system menu categories (File, Edit, View), all categories in one view, listing only available commands that have shortcuts. Write shortcut titles that make sense without a submenu title for context. A physical keyboard also brings up a virtual overlay with typing completion and other controls.

**For a Windows desktop app:** Map the Mac table to Windows conventions (Ctrl in place of Command): Ctrl+Z undo, Ctrl+Y or Ctrl+Shift+Z redo, Ctrl+S save, Ctrl+F find, Ctrl+N new, Ctrl+W close, Ctrl+A select all, Ctrl+C/X/V clipboard, Esc cancel, F1 help, Ctrl+Comma for settings is increasingly common; never repurpose these. Add custom shortcuts only for the handful of most frequent actions, primary modifier Ctrl, Shift as a related variant, Alt sparingly, and do not use Win key combos. Write shortcut names that stand alone, list modifiers in a fixed order (Windows convention: Ctrl+Alt+Shift+Key), and do not create unrelated commands by adding Shift to a standard shortcut.

## Nearby interactions

- Uses Ultra Wideband and the Nearby Interaction framework to react to nearby people and devices (example: bring iPhone near HomePod mini to hand off music). Requires the person's permission. Device identifiers are random and last only for the session.
- Best practices:
  - Find inspiration in the physical version of the task (bringing devices together to transfer).
  - Use distance, direction and context (example: share sheet suggests the closest contact the person is facing, combined with frequent and recent contacts).
  - Let feedback sharpen as distance shrinks (Find My moves from a direction arrow to a pulsing circle when close).
  - Give continuous, uninterrupted feedback that responds to movement.
  - Blend visual, audio and haptic feedback: visual when looking at the screen, audio and haptics when looking at the environment.
  - Never make a nearby interaction the only way to do a task.
- Device usage:
  - Encourage portrait orientation (landscape reduces accuracy), preferably with implicit visual hints rather than an explicit instruction.
  - The sensor has a directional field of view similar to the Ultra Wide camera on iPhone 11 and later. Outside it you may get distance but not direction.
  - People, animals or large objects between devices reduce accuracy; mention this in onboarding.
- Platforms: nothing extra for iPadOS. Not supported in macOS, tvOS, visionOS. iOS gives distance and direction. watchOS gives distance only, and the app must be in the foreground.

**For a Windows desktop app:** Not applicable, apart from the general rule that no single sensing or automatic input should be the only way to do a task, and live status feedback should be continuous rather than intermittent.

## Pointing devices

- Mac users combine pointer and keyboard. On iPad and Vision Pro, a pointer adds to touch, eyes and gestures rather than replacing them.
- Best practices:
  - Respond to mouse and trackpad gestures consistently with the system (for example "swipe between pages" behaves the same for documents, webpages, images).
  - Do not redefine systemwide trackpad gestures (Dock, Mission Control), even in games. Users can customize them.
  - Keep the experience consistent across gestures, eyes, pointer and keyboard; people switch freely.
  - Let the pointer reveal and hide auto-hiding controls (for example a minimized toolbar reappears under the pointer; video controls appear on pointer move).
  - Modifier-key behavior must be the same regardless of input (Option-drag duplicates whether dragged by touch or pointer).
- Platforms: nothing extra for iOS. Not supported in tvOS or watchOS.
- iPadOS:
  - Pointer adapts to context and supplements touch.
  - Support band (rectangle drag) multiple selection in custom views when needed; standard nonlist collection views do it already.
  - Distinguish pointer from finger only when it adds value (example: click a precise seek point on a video scrubber).
  - Pointer shape defaults to an arrow and changes over specific regions (I-beam over text).
  - Content effects: highlight puts a Liquid Glass shape behind the control under the pointer (default for bar buttons, tab bars, segmented controls, edit menus); lift scales the element up with a shadow below and a specular highlight on top (default for standalone Liquid Glass controls, app icons, Control Center buttons); hover applies custom scale, tint or shadow without changing the pointer shape.
  - Pointer accessories are small secondary indicators (for example resize arrows). Keep their images clear and simple. Animate between accessories to show a state change (plus to circle.slash when adding becomes unavailable).
  - Use highlight for groups of controls in a Liquid Glass container, lift for standalone Liquid Glass controls or small opaque-background elements, hover for large elements with tuned scale, tint, shadow.
  - Use system pointer appearances for standard buttons and text areas.
  - Hit regions: about 12 pt padding around elements with a bezel, about 24 pt around elements without a bezel (or symbols). Too small feels fiddly; too large feels sticky.
  - Make hit regions of adjacent custom bar buttons contiguous so the highlight does not flicker between them.
  - Custom elements that behave like standard ones should use standard effects, or they look broken.
  - Use pointer effects consistently (same experience in every drawing area).
  - No gratuitous decorative pointer or content effects.
  - Keep custom pointer shapes simple and instantly understandable.
  - Consider useful annotations next to the pointer (X and Y values over a graph; width and height when resizing, as Keynote does).
  - Never attach instructional text to the pointer.
  - Balance scale, shadow and spacing in hover effects: scale only elements with room to grow (not table rows); with little space, use tint only; never use shadow without scale, because an unscaled element with a shadow does not look elevated.
- macOS standard mouse and trackpad interactions (people can customize and toggle many):
  - Primary click (mouse and trackpad): select or activate.
  - Secondary click (both): context menus.
  - Scrolling (both): move content in any direction.
  - Smart zoom (both): zoom web page or PDF.
  - Swipe between pages (both): back and forward between pages.
  - Swipe between full-screen apps (both): move between full-screen apps and spaces.
  - Mission Control (both; double-tap mouse with two fingers, or swipe up with three or four fingers on trackpad).
  - Trackpad only: lookup and data detectors (force click with one finger or tap with three fingers); tap to click; force click (press firmly for Quick Look or lookup, variable pressure for pressure-sensitive controls such as variable speed media); pinch with two fingers to zoom; rotate with two fingers in a circle; swipe from the edge for Notification Center; swipe down with three or four fingers for App Expose; pinch with thumb and three fingers for the apps list; spread with thumb and three fingers to show desktop.
- macOS standard pointer styles and meanings:
  - Arrow: standard selection and interaction.
  - Closed hand: dragging to reposition content in a view. Open hand: dragging to reposition is possible.
  - Context menu: a context menu is available; usually shown only while Control is held.
  - Cross (crosshair): precise rectangular selection.
  - Disappearing item: the dragged item will vanish on drop (any original it references is unaffected).
  - Drag copy: drop will duplicate rather than move; appears when Option is held during drag.
  - Drag link: drop creates an alias; appears with Option and Command during drag.
  - Horizontal I-beam: text selection and insertion in horizontal text. Vertical I-beam: same for vertical layouts.
  - Operation not allowed: cannot drop here.
  - Pointing hand: content is a link.
  - Resize: up, down, up down for horizontal dividers (row resize); left, right, left right for vertical dividers (column resize); north, south, east, west, and the four diagonals for frame edges and corners. Single-direction versions mean the frame has hit its minimum or maximum and can only move one way; two-direction versions mean either way.
  - Zoom in and zoom out: magnify or shrink a canvas or object.
- Touch support for hidden controls on Mac (controls that appear only on pointer hover):
  - Only add touch support for essential hidden controls. Not for static info like tooltips, and not for things touch can already do another way (swiping a carousel instead of its arrow buttons). Do not make hidden controls permanently visible just for touch.
  - Tapping the general area reveals the control. Reveal only controls relevant to the current content. Hide again when done, or after a few seconds of no use.
  - Keep the current selection when revealing a control and when tapping it, since the control may act on that selection.
  - Put essential hidden controls in a short context menu as a dependable route (touch and hold opens it).
  - Sidebars: tapping a section header or row does what a click does and reveals that item's hidden controls, kept visible until touch leaves the sidebar or the pointer is used again. Tapping where a hidden control sits reveals it without activating; a second tap activates.
  - Tabbed windows: tapping anywhere reveals the selected tab's close button until the pointer is used again; if that tab closes, show the close button on the newly selected tab.
- visionOS: attached pointer and keyboard work alongside eyes and hands. Looking at an element then moving the pointer focuses that element automatically. Gaze sets the pointer's window context. The pointer hides during trackpad or mouse gestures and reappears where the person is looking when moved.

**For a Windows desktop app:** Set the right cursor for each region (I-beam over text, hand only for links, resize cursors on splitters and window edges, grab hand on draggable cards, not-allowed during invalid drops) and give clickable elements roughly 12 px padding (24 px for icon-only, bezel-less buttons) with contiguous hit regions in toolbars. Anything revealed only on hover (row action buttons, delete icons) must also be reachable by keyboard and a right-click context menu, and revealing it must not change the selection. Keep hover effects functional and modest: tint for dense rows, scale only where there is space, no decorative cursor effects or cursor tooltips with instructions.

## Remotes

- Siri Remote is Apple TV's primary input: buttons plus a clickpad with a touch surface for swipe and press. Not supported in iOS, iPadOS, macOS, visionOS, watchOS.
- Best practices:
  - Standard gestures for standard actions outside gameplay.
  - Stay consistent with tvOS focus; always move focus in the same direction as the gesture.
  - Give clear feedback for gestures (resting a thumb shows where to swipe down for an info area).
  - New gestures only when sensible, mostly in games.
  - Press is intentional (choose, confirm, game actions). Tap is fine for navigation or extra info, but taps happen accidentally (resting a thumb, picking up, handing over the remote), so avoid responding to taps during live video.
  - Positional taps (up, down, left, right zones) only when intuitive and discoverable.
  - Back opens the parent of the current screen (the app hierarchy parent, not necessarily the previous screen); at top level that is the Apple TV Home Screen. During active gameplay, Back opens an in-game pause menu instead (to avoid accidental exits), and pressing Back in that menu closes it and resumes. Press and hold Back always goes Home.
  - Play/Pause must play, pause and resume during media playback.
- Gestures: swipe scrolls with momentum based on strength; swiping on the edge scrolls very fast. Press activates or selects; press before swiping enters scrubbing.
- Button behavior, app versus game:
  - Touch surface swipe: navigate and change focus / D-pad behavior.
  - Touch surface press: activate, go deeper / primary button.
  - Back: previous screen or Home Screen / pause or resume, previous screen, main menu, or Home.
  - Play/Pause: start, pause, resume media / secondary button, skip intro video.
- Compatible remotes with channel buttons: "guide" or "browse" opens your EPG; "page up" and "page down" move through the EPG while browsing and change channels while content is playing. Do not give those buttons other meanings while browsing. Taps on the upper or lower touch area also browse the EPG. If you have no EPG, the system sends presses to the default guide app.

**For a Windows desktop app:** Back or Escape should go to the logical parent screen, not just the previous one, and during a live or running state an accidental Escape should not abort anything important; show a confirm or pause step instead. Ignore light, accidental inputs during live operation and require deliberate presses for actions that affect the show.
