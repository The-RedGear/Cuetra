# Apple HIG study notes 07: Selection and input components, System experiences

Source: Apple Human Interface Guidelines, pages in the "Selection and input" and "System experiences" groups. Paraphrased digest, not a copy. Sizes are in points (pt) unless marked px.

# Batch summary

- Pick the control by the shape of the choice: 2 opposing states is a toggle or checkbox, 2 to 5 exclusive options is radio buttons or a segmented control, a short list is a pop-up or pull-down, a medium to long list is a picker, a huge set is a searchable list or table, free text plus suggestions is a combo box.
- Pair imprecise controls with precise ones: a slider gets a text field and stepper beside it, a stepper gets a field for large jumps, Shift-click multiplies the step (about 10x).
- Never let color carry meaning alone. Toggles, complications and widgets all may render tinted, monochrome or desaturated, so state needs shape, fill, checkmark, text or icon too.
- Labels: noun or noun phrase, title case for segments and buttons, sentence case plus a colon for macOS control labels. Placeholder text is a hint, not a label, because it vanishes once typing starts.
- Validate at the right moment: format fields (email) when focus leaves, rules fields (username, password) before focus leaves. Use number formatters and do not assume locale formatting.
- Glanceable surfaces (widgets, Live Activities, controls, notifications) show one purpose, the most important data first, update only when data really changes, and deep link straight to the exact spot in the app.
- Interruptions are earned: no duplicate notifications for the same thing, alert only for updates people must not miss, no ads or promos in glanceable surfaces, end ongoing status as soon as the task ends.
- Privacy on shared screens: anything visible to bystanders (lock screen, always-on, short looks) shows a generic summary and redacts personal details.
- Recurring numbers: segments 5 to 7 max (5 on phone), radio sets 2 to 5, notification actions up to 4, App Shortcuts up to 10, animations up to 2 s, widget margin 16 pt (tight 11 pt), widget text at least 11 pt, line weights at least 2 pt on tiny glyphs, snippet height up to 400 pt.
- Confirmation UI: name the primary button by its result ("Order", not "OK"), keep destructive actions rare and clearly marked, and put the most common action first.

## Selection and input

Collection page. Members: color wells, combo boxes, digit entry views, image wells, pickers, segmented controls, sliders, steppers, text fields, toggles, virtual keyboards.

**For a Windows desktop app:** Use this list as the inventory of input primitives every settings page should be built from, before inventing a custom control.

## Color wells

- A color well is a swatch button that opens a color picker (system or custom) to set the color of text, shapes, guides or other elements.
- Prefer the system picker: it is familiar and lets people keep a saved palette available across all apps.
- macOS: clicking the well highlights it to show it is active, then opens the picker; after a choice the well shows the new color. Wells accept drag and drop, both well to well and picker to well.
- Supported on iOS, iPadOS, macOS, visionOS. Not on tvOS or watchOS.

**For a Windows desktop app:** A color setting should be a swatch that shows the current value, highlights while its picker is open, and updates the moment a color is chosen. Use one shared color picker everywhere (with saved colors) rather than one per page. Support dragging a color from one swatch to another if cheap.

## Combo boxes

- A text field fused with a pull-down button: people type a custom value or pick from a predefined list. Typed custom values are not added to the list.
- Default the field to a meaningful value taken from the list (it need not be the first item). Empty is allowed but weaker.
- Introduce it with a label in title-style capitalization ending in a colon.
- Offer the most likely choices in the list, while still allowing free entry.
- List items must not be wider than the field, or the field truncates them.
- macOS only. Not on iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** Use an editable ComboBox for inputs like "OBS scene name" or "reward title" where suggestions exist but free text is valid. Pre-fill with a sensible suggestion, size the field to fit the longest suggestion, and do not silently add typed values to the suggestion list.

## Digit entry views

- A full-screen view (tvOS) asking for a series of digits such as a PIN, using a digit keyboard, with an optional title and prompt above the digit row.
- Use secure digit fields (show asterisks) whenever the data is sensitive.
- The title and prompt must say why the digits are needed.
- tvOS only.

**For a Windows desktop app:** Mostly not applicable. General point: any code or PIN entry should be masked when sensitive and should state why it is being asked for.

## Image wells

- An editable image view: select it to copy, paste or delete its image; drag a new image onto it without selecting first.
- If an image is required, restore the default image when people clear it.
- If copy and paste are supported, the standard Edit menu items and keyboard shortcuts must work.
- macOS only.

**For a Windows desktop app:** An image slot (overlay image, alert picture) should accept drag and drop, Ctrl+C, Ctrl+V and Delete, and fall back to a visible default image when cleared instead of going blank.

## Pickers

- A picker shows one or more scrollable lists of distinct values; order and values follow the device language and region.
- Size rule: short list, use a pull-down button instead (a picker is too heavy); medium to long list, a picker fits; very large set, use a list or table, which can grow in height and can carry an index for jumping to sections.
- Make values predictable and logically ordered (for example alphabetical countries) because most values are hidden before interaction.
- Show the picker in context, near the field being edited, at the bottom of a window or in a popover. Do not switch views to show it.
- Date pickers: the minute list defaults to 60 values (0 to 59). You may coarsen the interval if it divides 60 evenly, for example 15 minutes (0, 15, 30, 45).
- iOS, iPadOS date picker styles: Compact (button that opens a modal editor, value shown in accent color, good when space is tight; several edits allowed before tapping outside to confirm), Inline (wheels for time only, calendar for dates), Wheels (also accepts keyboard entry), Automatic (system decides).
- Date picker modes: Date (month, day, year), Time (hours, minutes, optional AM/PM), Date and time, Countdown timer (hours and minutes up to 23 h 59 min, not available in inline or compact).
- macOS: two styles. Textual, for tight space and precise known date or time entry. Graphical, for browsing days in a calendar, choosing a date range, or when a clock face look suits.
- tvOS: pickers through SwiftUI. watchOS: wheel style navigated by the Digital Crown; can show an outline, caption and scroll indicator; long lists appear as a button that opens the list, and the Crown can scrub without tapping.

**For a Windows desktop app:** Choose list control by list length: dropdown for short sets, a searchable picker for medium sets, a filterable list or table for large sets (for example a list of all triggers). Keep the picker beside the field it edits. For time-based settings, offer sensible step sizes (15 minutes, 5 seconds) instead of every value.

## Segmented controls

- A row of 2 or more segments, each acting as a button, usually equal width, holding text or images, optionally with labels below.
- Three behaviors: single choice, multiple choice (macOS only, for example bold, italic, underline), or momentary action buttons with no selected state (for example Reply, Reply All, Forward).
- Use for closely related choices that affect one object, state or view, for example attributes in an inspector or actions in a toolbar.
- Good when grouping and visible selection state matter, since the group stays together at any window size.
- Do not mix types: no action segments in a selection control and no selection state in an action control.
- Limit segments: about 5 to 7 in a wide interface, about 5 on iPhone.
- Keep segment widths equal and content sizes similar; keep icon and title widths consistent.
- Content: use text or images, not a mix in one control. Labels are nouns or noun phrases in title case. A text segmented control needs no introductory label.
- iOS, iPadOS: good for switching closely related subviews (for example Event versus Reminder in a sheet). For separate app sections use a tab bar.
- macOS: add introductory text when purpose is unclear; when segments are icons, consider a label under each segment and a tooltip per segment. Use a tab view, not a segmented control, for view switching in the main window area; segmented controls are fine for switching views in a toolbar or inspector. Consider spring loading (drag items over a segment and force click to activate it, then keep dragging).
- tvOS: for filtering screens prefer a split view; keep other focusable elements away from segmented controls because focus alone selects a segment.
- visionOS: icon segments show a tooltip with your descriptive text when looked at.
- Not on watchOS.

**For a Windows desktop app:** Use segmented controls for 2 to 5 related modes in an inspector or toolbar (for example "Chat / Events / Both"), with equal widths and either all text or all icons. Every icon-only segment needs a tooltip. Use real tabs, not a segmented control, to switch the main content area of a page.

## Sliders

- A horizontal track with a thumb moving between a minimum and maximum; the track fills with color from minimum up to the thumb. Optional end icons show what min and max mean.
- Customize track color, thumb, tint and end icons only when it adds meaning (for example small image icon on the left, large on the right for an image size slider).
- Directions are fixed by convention: minimum on the leading side and maximum on the trailing side for horizontal sliders; minimum at the bottom and maximum at the top for vertical ones. 0 percent leading, 100 percent trailing.
- For wide ranges, add a text field showing the exact value (editable) and a stepper for whole-number nudges.
- iOS, iPadOS: do not build your own volume slider; use the system volume view, which also switches audio output.
- macOS: sliders can have tick marks. Linear slider thumb is a narrow lozenge; circular slider thumb is a small circle, with tick marks as evenly spaced dots around the edge.
- macOS: give live feedback while dragging (for example Dock icons resize as the Size slider moves).
- macOS: horizontal for a fixed start and end (opacity 0 to 100 percent). Circular for repeating or unbounded values (rotation 0 to 360 degrees, or spin counts where 4 spins equals 1440 degrees).
- macOS: introduce with a label in sentence case ending in a colon. Use tick marks for scale and accuracy. Label ticks with numbers or words only as needed; often only min and max; for nonlinear scales use periodic labels. Add a tooltip showing the thumb value on hover.
- visionOS: prefer horizontal sliders (side to side gestures are easier).
- watchOS: discrete steps or continuous bar with plus and minus buttons on the sides; custom glyphs may replace plus and minus.
- Not on tvOS.

**For a Windows desktop app:** Every slider for volume, opacity, delay or speed should show its exact value in an editable box next to it, update the preview live while dragging, and show the value in a tooltip on hover. Keep min on the left and max on the right. Add tick marks with min and max labels for scales people need to hit precisely.

## Steppers

- A two-segment plus and minus control that changes an incremental value. It shows no value itself, so it sits beside a field that does.
- Make it obvious which value the stepper changes.
- For values that can vary widely, pair it with an editable text field (for example print copies).
- macOS: for large ranges support Shift-click to change by a bigger step, for example 10 times the normal increment.
- Supported on iOS, iPadOS, macOS, visionOS. Not on watchOS or tvOS.

**For a Windows desktop app:** Number inputs (cooldowns, counts, durations) should be a NumericUpDown-style box: editable text plus up and down arrows, arrow keys to step, Shift to step by 10. Keep the value and its unit visible right next to the arrows.

## Text fields

- A rectangular area for entering or editing a small, specific piece of text (name, email). For longer text use a text view.
- Placeholder text can hint at purpose ("Email"), but it disappears on typing, so add a separate persistent label too.
- Always use a secure field for sensitive data such as passwords.
- Size the field to the expected amount of text so its size hints at how much to type.
- Space multiple fields evenly, leave room so each label clearly belongs to its field, stack vertically when possible, and use consistent widths (for example first and last name one width, address and city another).
- Tab order must follow a logical sequence (the system usually handles it).
- Validate when it makes sense: if only digits are allowed, tell people when they type something else. Email: validate when focus moves to another field. Username or password: validate before focus leaves.
- Use a number formatter for numeric data: restricts input to numbers and formats decimals, percentages or currency. Do not hard-code presentation; it varies by locale.
- Line breaks: default clips overflow. Alternatives: wrap at character or word, or truncate with an ellipsis at start, middle or end.
- Offer an expansion tooltip on hover to show the full clipped or truncated text.
- On touch platforms show the right keyboard type. On tvOS and watchOS minimize text entry; prefer buttons or lists.
- iOS, iPadOS: show a Clear button at the trailing end; leading end images indicate purpose, trailing end buttons add features (for example Bookmarks).
- macOS: when text input should pair with a list of choices, use a combo box.
- watchOS: show a text field only when necessary; prefer a list of options.

**For a Windows desktop app:** Every field gets a persistent label (placeholder is only a hint), a width matching its expected content, a clean tab order, and validation timed to the field type. Mask tokens and keys with a password box. When text is truncated, show the full value in a tooltip on hover.

## Toggles

- A toggle switches between two opposing states with a distinct look for each. Styles include switch and checkbox; buttons can also behave as toggles.
- Use only for managing a two-state setting that affects content or a view. For choosing among list items use another control such as a pop-up button.
- Make clear what the toggle affects; context usually suffices, macOS often adds a label. Toggle-style buttons use an icon and change appearance (usually background) by state.
- State difference must be obvious: add or remove a fill, show or hide the background shape, change inner details like a checkmark or dot. Never rely on color alone.
- iOS, iPadOS: use the switch style only in list rows (the row text is the label). Change the default green only when needed, for example to the accent color, keeping enough contrast with the off look. Outside lists, use a toggle-style button (for example a filter button that gains a highlight when on) with no explanatory label.
- macOS: switch, checkbox and radio buttons are all available. Use them in the window body, never in the window frame (not in toolbars or status bars).
- macOS switches: use for emphasized settings because a switch is visually heavier; good for turning a whole group of settings on or off. In a grouped form, use a mini switch for a single row so row heights match other controls; for a hierarchy use a regular switch for the parent and mini switches for children. Do not replace existing checkboxes with switches.
- macOS checkboxes: small square, empty when off, checkmark when on, dash when mixed. Usually a title on the trailing side; in editable checklists may have no title. Prefer checkboxes over switches for hierarchies of settings, aligned on the leading edge with indentation for dependents. For more than two exclusive options use radio buttons. Introduce an unclear group with a label whose baseline aligns with the first checkbox. A parent checkbox shows mixed when its children differ (for example a "styles" master over bold, italic, underline).
- macOS radio buttons: small circle plus label, usually in groups of 2 to 5, mutually exclusive. Filled circle selected, empty deselected; a mixed dash exists but is rarely useful (use a checkbox for mixed state). Use checkboxes for multiple selection. More than about 5 options, switch to a pop-up button. For a single on or off setting prefer one checkbox; only when a checkbox cannot express both states use a labelled pair of radio buttons. In horizontal layouts give every radio button the width of the longest label.

**For a Windows desktop app:** Use a switch for big, emphasized on and off settings (for example enabling a whole recipe or connection) and checkboxes for lists of related options and parent and child hierarchies, with a mixed state on the parent. Use radio buttons for 2 to 5 exclusive choices and a dropdown beyond 5. Keep these controls in page content, not in the title bar or status bar, and make on versus off differ by shape or fill, not just color.

## Virtual keyboards

- On devices without a hardware keyboard the system offers task-specific virtual keyboards (an email keyboard adds "@", ".", even ".com"). Virtual keyboards do not support keyboard shortcuts.
- You can replace the keyboard with a custom input view inside your app, or (iOS, iPadOS, tvOS) ship a systemwide custom keyboard extension.
- Match keyboard to content; declaring a semantic content type also improves autocorrection. Types listed: ASCII capable, ASCII capable number pad, decimal pad, default, email address, name phone pad, number pad, numbers and punctuation, phone pad, Twitter (adds @ and #), URL (adds . / .com), web search (adds Go).
- Customize the Return key label when it clarifies the action, for example a Search return key when the field starts a search.
- Custom input views (for example a numeric pad in a spreadsheet) must make obvious sense, or people wonder why the system keyboard is gone. Play the standard key click sound; people can turn it off globally in the Sounds page of the system settings.
- Custom keyboards: work in any app except secure text fields and phone number fields; people can install several and switch. Use them only for systemwide novelty (new input method or unsupported language); for in-app only, build an input view instead. Provide an obvious way to switch keyboards, like the Globe key. Do not duplicate the Emoji/Globe and Dictation keys the system already places below the keyboard. Teach usage with a tutorial in the app, not inside the keyboard.
- iOS, iPadOS: use the keyboard layout guide so fields and buttons stay visible above the keyboard. An input accessory bar above the keyboard should hold only task-relevant controls; use Liquid Glass on it if the rest of the app does (a standard toolbar gets it automatically) and standard padding.
- tvOS: linear keyboard with the Siri Remote, grid keyboard with other devices; digit entry views get a digit keyboard. visionOS: keyboard floats in its own movable window, no layout work needed. watchOS: keyboard only on large enough screens, otherwise dictation or Scribble; keyboard type cannot change but content type can; paired iPhone can be used for typing.
- Not on macOS.

**For a Windows desktop app:** Not applicable for keyboards themselves. Transferable ideas: label the Enter action by what it does (for example "Search" or "Send"), and never let a popup or on-screen element cover the field or button the user is typing into.

## System experiences

Collection page. Members: App Shortcuts, complications, controls, Live Activities, notifications, snippets, status bars, Top Shelf, watch faces, widgets.

**For a Windows desktop app:** These are the surfaces where an app shows up outside its own window; the Windows equivalents are toast notifications, tray icon and menu, jump lists, global hotkeys and always-on-top mini windows.

## App Shortcuts

- An App Shortcut exposes a key function or content to the whole system: Siri, Spotlight, the Shortcuts app, the Action button on iPhone or Apple Watch, or squeezing Apple Pencil.
- Available immediately after install, even before first launch; can later reflect personal choices (for example recent contacts).
- Built on App Intents. Each shortcut bundles one or more actions (for example lights off plus lock doors at bedtime). Up to 10 App Shortcuts per app. People can also build their own custom shortcuts by chaining your actions with other apps' actions.
- For common domains, adopt app schemas so Apple Intelligence and Siri can surface features contextually; use App Shortcuts for unique features outside those schemas.
- Offer shortcuts for the most common and important tasks; ideally completable without leaving the current context, but opening the app is fine for multistep tasks.
- One optional parameter at most, with predictable, familiar values, since people cannot see the list (for example "Start [morning, daily, sleep] meditation").
- If an optional value is missing, ask a follow-up: suggest the most recent or time-appropriate option as default with a short list of alternatives.
- Keep voice phrases simple; if a phrase is awkward aloud it is too hard. Avoid two parameters; ask for extra info in a later step.
- Make shortcuts discoverable with occasional in-app tips when people do the related action.
- Responses: Siri dialogue, snippets (static info or options, for example weather or order confirmation), Live Activities (ongoing info like timers). Put all critical info in the full dialogue text for audio-only devices (AirPods, HomePod).
- Writing: activation phrases brief, memorable, with natural variants, must include the app name (for example two phrasings for creating a document). Write "App Shortcuts" and "Shortcuts" in title case and plural; write individual "shortcuts" in lowercase.
- iOS, iPadOS: shortcuts appear in Spotlight Top Hit and a Shortcuts area, each with an SF Symbol or a preview image. Order by importance; the system later reorders by usage.
- macOS: App Shortcuts not supported, but App Intents actions are, and people can build custom shortcuts on Mac. Not on tvOS.

**For a Windows desktop app:** Expose the top few streamer actions (start a recipe, mute alerts, run a test event) through global hotkeys or a tray menu, ordered by importance, each taking at most one simple parameter. Surface a hint the first time someone does the action by hand, telling them a shortcut exists. When a shortcut runs, report the full result in text (Activity) so it is clear without watching the screen.

## Complications

- A complication shows timely data on the watch face every time the wrist is raised. Most faces hold at least 1, some 4 or more. Since watchOS 9 they are grouped into families (circular, corner, inline, rectangular) with recommended layouts; legacy templates exist for older watchOS and do not take the wearer's color. Prefer WidgetKit for watchOS 9 and later.
- Show essential, dynamic, always-current data; launching the app is secondary. Static complications get removed.
- Support every family you can; where you have no useful data, show an image such as the app icon that still launches the app.
- Offer multiple complications per family (for example one per triathlon segment, each deep linking to its area), which also enables curated shareable watch faces.
- Give each complication its own deep link.
- Privacy: always-on screens are visible to others; let people hide sensitive data.
- Data comes as a timeline of entries with display times; updates per day and stored entries are limited, so pick times wisely (for example meeting info 1 hour before; forecast at forecast time).
- Gauges: closed style for a percentage of a whole (battery); open style for arbitrary min and max (speed); segmented style for an app-defined range with rapid changes (noise).
- Tinted mode: system applies one solid color to text, gauges and images and desaturates full-color images unless you supply tinted versions. Do not use color as the only carrier of meaning; provide alternative tinted images when desaturation looks bad. Expect some people to prefer tinted mode.
- Line widths 2 pt or more; thinner lines are hard to read at a glance, especially in motion.
- Provide static placeholder images for every complication (used before data exists and in the selection carousel); placeholder size may differ from real image size.
- Circular (regular), sizes for 40mm / 41mm / 44mm / 45mm and 49mm: image 42 / 44.5 / 47 / 50 pt square; closed gauge 27 / 28.5 / 31 / 32; open gauge 11 / 11.5 / 12 / 13; stack (not text) 28x14 / 29.5x15 / 31x16 / 33.5x16.5. Circular mask applied. Curved bezel text can span nearly 180 degrees before truncating. Default text: Rounded, Medium, 12 / 12.5 / 13 / 14.5 pt.
- Circular extra large (X-Large face): image 120 / 127 / 132 / 143 pt; open gauge 31 / 33 / 33 / 37; closed gauge 77 / 81.5 / 87 / 91.5; stack 80x40 / 85x42 / 87x44 / 95x48. Default text Rounded, Medium, 34.5 / 36.5 / 36.5 / 41 pt. Some fields support multicolor text.
- Circular family placeholders (40/42mm, 41, 44, 45/49): circular and bezel 42 / 44.5 / 47 / 50; extra large 120 / 127 / 132 / 143. No 38mm values.
- Corner: circular image 32 / 34 / 36 / 38; gauge 20 / 21 / 22 / 24; text 20 / 21 / 22 / 24; placeholder 20 / 21 / 22 / 24. Circular mask. Default text Rounded, Semibold, 10 / 10.5 / 11 / 12 pt.
- Inline, utilitarian small (corner rectangle, for example Chronograph, Simple faces), sizes for 38 / 40-42 / 41 / 44 / 45-49mm: flat 9 to 21 x 9, 10 to 22 x 10, 10.5 to 23.5 x 21, N/A, 12 to 26 x 12; ring 14, 14, 15, 16, 16.5; square 20, 22, 23.5, 25, 26. Utilitarian large (text along the bottom with a leading icon): flat same as small flat (41mm is 10.5 to 23.5 x 10.5).
- Rectangular: large region for charts and graphs (for example a 24-hour heart rate graph with high-contrast white and red data and low-contrast gray grid). From watchOS 10 may appear in the Smart Stack: use a meaningful background, relevance intents, and a Smart Stack optimized layout. Sizes 40 / 41 / 44 / 45-49mm: large image with title 150x47 / 159x50 / 171x54 / 178.5x56; without title 162x69 / 171.5x73 / 184x78 / 193x82; standard body and text gauge 12 / 12.5 / 13.5 / 14.5 square. Large images get a 4 pt corner radius automatically. Default text Rounded, Medium, 16.5 / 17.5 / 18 / 19.5 pt.
- Legacy circular small (38 / 40-42 / 41 / 44 / 45-49): ring 20, 22, 23.5, 24, 26; simple 16, 18, 19, 20, 21.5; stack 16x7, 17x8, 18x8.5, 19x9, 19x9.5; placeholder same as simple.
- Legacy modular small: ring 18, 19, 20, 21, 22.5; simple 26, 29, 30.5, 32, 34.5; stack 26x14, 29x15, 30.5x16, 32x17, 34.5x18; placeholder same as simple.
- Legacy modular large (up to 3 rows): columns, standard body and table all 11 to 32 x 11, 12 to 37 x 12, 12.5 to 39 x 12.5, 14 to 42 x 14, 14.5 to 44 x 14.5.
- Legacy extra large: ring 63, 66.5, 70.5, 73, 79; simple 91, 101.5, 107.5, 112, 121; stack 78x42, 87x45, 92x47.5, 96x51, 103.5x53.5; placeholder same as simple. In stack sizes the width is a maximum. All px values are 2x the pt values.
- watchOS only.

**For a Windows desktop app:** Not applicable as a platform feature. Transferable: tiny status glyphs (tray icon, status pills) should use strokes of at least 2 px, never encode state by color alone, and show a recognizable placeholder before live data arrives.

## Controls

- A control is a button or toggle reachable from Control Center, the Lock Screen or the Action button. Buttons run an action, link into the app, or open a camera experience on a locked device. Toggles flip between two states.
- Anatomy: symbol, title, optional value (for example light name plus On or Off). Control Center shows the symbol, and title and value at larger sizes; Lock Screen shows the symbol only; the Action button shows the symbol and value in the Dynamic Island.
- Offer controls for actions that pay off without opening the app (for example starting a Live Activity).
- Update the control when tapped, when the action finishes, or via push, and show when an action is still in progress.
- The symbol must convey the action alone since title and value may be hidden. Toggles need on and off symbols (for example garage open and closed).
- Animate symbol changes: toggles animate between states; buttons with duration animate continuously until done.
- Pick a brand tint; it colors the toggle symbol when on and the Action button display.
- If a control needs configuration (which light), prompt on first add; allow reconfiguring anytime.
- Action button hint text uses verbs.
- If title or value varies, supply a placeholder used in the gallery and before assignment.
- Redact title and value on a locked device when personal or security-related; optionally redact symbol state (then shows off state).
- Require authentication for security actions (door locks, car start).
- Locked camera (iOS 18 and later): only capture works while locked; anything else needs unlock. Reuse the in-app camera UI, and explain how to add the control.
- iOS, iPadOS, macOS. Not on watchOS, tvOS, visionOS.

**For a Windows desktop app:** Quick-action buttons (tray menu, Stream Deck style tiles) need an icon that works without a label, a distinct on and off icon for toggles, a visible busy state while the action runs, and an immediate state refresh when it completes. Ask for required configuration (which scene, which source) the first time the action is added.

## Live Activities

- Tracks an ongoing activity, event or task at a glance with frequent updates over a few hours, with light interaction (delivery ETA, live score, workout with pause).
- Starts on iPhone or iPad and appears in: Lock Screen, Home Screen, Dynamic Island and StandBy (iPhone); menu bar (Mac); Smart Stack (Apple Watch); CarPlay Dashboard.
- Must support four presentations: Compact (Dynamic Island with one activity, split into leading and trailing parts around the camera), Minimal (multiple activities, up to 3 shown, one attached and others detached as circles or ovals), Expanded (on touch and hold), Lock Screen (banner at the bottom of the Lock Screen, layout like expanded; on devices without Dynamic Island it briefly overlays as a banner for alerts). StandBy uses minimal, then on tap the Lock Screen presentation scaled 2x, with a custom background extended to full screen.
- Use for tasks with a clear start and end, short to medium duration, not over 8 hours.
- Show only the most important glanceable info; details live in the app behind a tap.
- No ads or promotions.
- Avoid sensitive info; show an innocuous summary or redact, with a user setting to show more.
- Match the app's look in both light and dark. A logo mark appears without a container; never the full app icon.
- Do not add in-app elements that point at the Dynamic Island.
- Text: large and heavier, medium weight or more; small text sparingly.
- Layout: adapt to sizes; use only the space needed. Limited width contexts (Dynamic Island in landscape): fit compact and minimal inside a 28 pt circle using abbreviations or graphics; if both sides do not fit, provide leading only and the trailing hides.
- Use Apple templates with default margins and text sizes. Use even, concentric margins; rounded elements near corners should match the container radius rather than hard-coded values. Separate blocks with an inset container shape or a thick line; never draw to the island's edge. Tip: blur non-rounded content while positioning it in a design tool.
- Grow and shrink height on the Lock Screen and in expanded view as information appears (for example rideshare adds driver details once found).
- Colors: compact, minimal and expanded backgrounds cannot be customized (Dynamic Island is opaque black); Lock Screen background can, but keep contrast, especially on always-on reduced-luminance displays. Use bold brand colors for text and objects. Tint the key line (the outline in dark mode) to match content.
- Animation: system and custom animations up to 2 seconds; none on always-on reduced luminance. Use animations to reinforce updates (numeric transitions for scores, fade a timer at zero). Animate layout changes by moving existing elements rather than removing and re-adding. Avoid overlap; for lists, animate the moved item and fade others.
- Interactivity: a tap opens the exact related screen. Only include buttons or toggles for essential, directly related actions people trigger once or pause and resume (music, workout, live recording); prefer a single interactive element. Offer a response button when an update invites one (contact driver).
- Start at expected times (after an order, when a followed match begins), and give an easy in-app way to turn it off (unfollow); otherwise people disable Live Activities entirely in Settings.
- Offer an App Shortcut that starts it.
- Update only when content changes.
- Alert only for essential updates (alerts light the screen and play a sound); never send a push notification for the same update.
- Track multiple events in one activity that rotates content rather than many separate activities.
- End immediately when the task ends. After ending it vanishes from Dynamic Island and CarPlay but stays up to 4 hours on Lock Screen, Mac menu bar and Smart Stack; set a custom dismissal time proportional to duration, usually 15 to 30 minutes (rideshare: 30 minutes for summary and tip).
- Presentation: design iPhone first, then refine for StandBy, CarPlay, Watch.
- Compact: most important dynamic info (two team logos and score); leading and trailing read as one unit with consistent color and type; keep narrow and snug to the camera with no padding; balance both sides (shorten units, reduce precision); both sides link to the same screen.
- Minimal: stay recognizable; show live data (remaining time) rather than only a logo.
- Expanded: keep relative positions from compact so expansion is predictable; wrap tightly around the camera.
- Lock Screen: do not mimic notification layouts; use custom colors sparingly over personalized wallpapers; check dark mode and always-on; verify the auto-generated dismiss button color; standard margin is 14 pt (tighter allowed for graphics or buttons).
- StandBy: custom layout for the larger scale; prefer default background (blends with bezel and lets the system scale bigger); keep standard margins, do not extend graphics to the edge; check Night Mode, which applies a red tint.
- CarPlay: compact leading and trailing merge into one layout; interactive elements are disabled; consider a custom small family layout for bigger text; if likely used while driving, prefer timely content over buttons. Sizes 240x78, 240x100, 170x78 pt. Test Smart Display Zoom configs: widescreen 1920x720, portrait 900x1200, standard 800x480.
- macOS: appears in the Mac menu bar using compact, minimal and expanded; clicking opens iPhone Mirroring. Mac uses the iOS dimensions.
- watchOS: appears at the top of the Smart Stack combining compact leading and trailing; tap opens the watch app or a full-screen view with a button to open the iPhone app. Custom watch layout can show more and add a button or toggle, but it also applies to CarPlay, where interactivity is disabled. Focus on progress, interactive timer controls, significant updates.
- iOS sizes (screen 430x932 / 393x852): compact each side 62.33x36.67 / 52.33x36.67; minimal 36.67 to 45 x 36.67; expanded 408 / 371 wide by 84 to 160 tall; Lock Screen same as expanded; limited width 28x28.
- iPadOS Lock Screen: 1366x1024 screen 500 x 84 to 160; 1194x834, 1012x834, 1080x810, 1024x768 screens 425 x 84 to 160.
- watchOS Smart Stack: 40mm 152x69.5; 41mm 165x72.5; 42mm 176x72.5; 44mm 173x76.5; 45mm 184x80.5; 46mm 194x80.5; 49mm Ultra 3 and 4 198x81.5; 49mm Ultra 1 and 2 191x81.5.
- Not on tvOS or visionOS.

**For a Windows desktop app:** A "now running" mini view (for example a live overlay status or a countdown pill) should show one or two key values with bold text, update only when data changes, animate changes within 2 seconds by moving existing elements, and disappear soon after the event ends. Give one clear way to turn it off, and never fire a separate notification for the same update it already shows.

## Notifications

- Timely, high-value info understandable at a glance. Requires user consent first; people then set styles and delivery timing per urgency.
- Forms: banner or view on Lock Screen, Home Screen, Home View or desktop; app icon badge; Notification Center item. Communication notifications (calls, messages) show contact avatars and group names instead of the app icon.
- Be concise and informative.
- Never send repeat notifications for the same thing, even if ignored; people will turn all of them off.
- Do not tell people to go do a task in the app; offer notification actions for simple tasks instead.
- Errors go in an alert, not a notification.
- When the app is in the foreground, notifications do not show; surface the info quietly (bump a badge, insert data into the current view, as Mail adds a message to the list).
- No sensitive, personal or confidential content.
- Content: title shows at the top; for communications the sender name fills it; otherwise the app name shows if you give no title. Titles short, glanceable, useful (headline, event name, subject), title-style capitalization, no ending punctuation. If the only title would be generic ("New Document"), omit it and let the app name show.
- Body: complete sentences, sentence case, proper punctuation, do not pre-truncate (the system does).
- Hidden previews: people can hide previews; the system shows only the icon and "Notification", so supply a generic body like "Friend request", "New comment", "Reminder", "Shipment", in sentence case.
- Do not include your app name or icon in content; the system shows the icon.
- Optional sound: short, distinctive, professionally produced, or a system sound; never the only carrier of important info. Vibration cannot be added programmatically.
- Actions: a detail view can hold up to 4 buttons (for example Snooze). Make them common, time-saving tasks; labels are short title-case phrases describing the result, no app name, brief to avoid truncation, localizable. No action that just opens the app. Prefer nondestructive; destructive ones get a distinct look and need context. Give each a simple icon, shown on the trailing side of the title.
- Badges: filled oval with a count of unread notifications only, never weather, dates, prices or scores. Not the only channel for essential info (badges can be turned off). Keep current; clear when read; setting the count to zero clears related items from Notification Center. Never fake a badge-like element.
- watchOS: short look (wrist raised, brief, discreet, no sensitive title, not the only channel for critical info) and long look (scrollable, more detail, dismiss by tap or lowering wrist). Long look can be static or dynamic; structure fixed with a sash at top and Dismiss at the bottom. Rich long looks can carry animations. Always provide a static interface, prefer a dynamic one too (static is the fallback offline). Sash can be colored or blurred (blurred suits a photo at top). Content background defaults to transparent; to match system notifications use white at 18% opacity. Up to 4 custom actions plus the system Dismiss. Double tap runs the first nondestructive action, so put the most common action first (for example extend parking by 5 minutes, 15 minutes or an hour, most common first).
- No extra considerations for iOS, iPadOS, macOS, tvOS, visionOS.

**For a Windows desktop app:** Windows toasts should be rare and worth it: one per real event, never repeated, never for errors (use an in-app error entry or dialog), and no secrets in the text. When the app window is in front, skip the toast and update the page quietly instead. Toast action buttons (up to 4, ideally fewer) should be short verb phrases describing the result, most common first, never just "Open".

## Snippets

- Compact views shown after an action via Siri, Spotlight or the Shortcuts app, attached to an app intent.
- Two types: confirmation (confirm or cancel, may include options) and result (info, no further action). Every snippet intent ends with a result; confirmation is optional.
- Anatomy: dialogue (Siri's spoken text, placed above the view by default), custom view (may include buttons to modify, learn more or act), system buttons (confirmation: secondary Cancel plus a primary button with a custom label; result: one Done button).
- Ensure contrast against the system background in light and dark, and consistent margins.
- Keep content short; custom views no taller than 400 pt; remember text grows with the person's text size setting. For more detail in a result, deep link into the app.
- Label the primary button by its outcome ("Order", not "OK" or "Proceed"); default label is Continue if unspecified.
- Convey purpose visually in the custom view; do not depend on showing the spoken dialogue text, and prefer omitting it from the visual.
- iOS, iPadOS, macOS. Not on tvOS, visionOS, watchOS.

**For a Windows desktop app:** Confirmation dialogs should name the primary button by its result (for example "Delete recipe", "Send to chat") with a secondary Cancel, and stay short. Result popups show the outcome and a single Done, with a link into the full detail rather than cramming it in.

## Status bars

- The strip at the top edge showing time, carrier, battery.
- Its background is transparent by default; keep it readable and do not let content behind it look interactive. Prefer a scroll edge effect that blurs content behind it.
- Hide it temporarily for full-screen media (as Photos does).
- Never hide it permanently; restore with a simple discoverable gesture (a single tap).
- iOS, iPadOS only.

**For a Windows desktop app:** Mostly not applicable. Transferable: if content scrolls under a header or title bar, blur or fade it so the header stays readable and nothing under it looks clickable; any full-screen or preview mode must have an obvious way back.

## Top Shelf

- The top area of the Apple TV Home Screen showing rich content for the app in focus in the Dock. Full-screen Top Shelf lets people swipe full-screen previews, play trailers, see more info. Templates are in Apple Design Resources.
- Get people straight into content: carousel actions and carousel details include a primary play button and a More Info button by default.
- Feature new content; do not promote what was already bought, rented or watched.
- Personalize: recommendations, resume playback, return to active gameplay.
- No ads or prices; show prices only after people show interest.
- Prefer dynamic content and layered images over static images.
- Without full-screen content, supply at least one static fallback image: 2320x720 pt (2320x720 px @1x, 4640x1440 px @2x); tvOS flips and blurs it to fit 1920 px width at 16:9. Do not imply interactivity in it; it is not focusable.
- Dynamic layouts: full-screen carousel with two buttons and optional details, a row of focusable content, or scrolling banners.
- Carousel actions: for content people already know (user photos, a familiar franchise). Provide a succinct title and optional brief subtitle (date range, show name).
- Carousel details: adds info like plot, cast, metadata. Title near the top identifies what is playing; a short phrase or attribution above it ("Featured on My App") is allowed.
- Sectioned content row: one labeled row, focusable, label shows on focus, subtle remote movement animates the image, multiple labels possible. Load enough images to span the full width; include at least one label. Sizes: poster 2:3 actual 404x608, focused 380x570, unfocused 333x570; square 1:1 actual 608x608, focused 570x570, unfocused 500x500; 16:9 actual 908x512, focused 852x479, unfocused 782x440 (pt equals px at 1x, double at 2x). Mixed sizes scale up to the tallest; a 16:9 image becomes 500 px high next to poster or square.
- Scrolling inset banner: near full-width images auto-scrolling on a timer until focused, looping; focus plus circular gesture gives lighting and 3D parallax for layered images; swipe pans. Use 3 to 8 images (fewer than 3 feels weak, more than 8 hard to navigate). No labels, so text must be in the image (on its own layer if layered) and also in the accessibility label. Size: actual 1940x692, focused 1740x620, unfocused 1740x560 pt (x2 for @2x).
- tvOS only.

**For a Windows desktop app:** Not applicable as a platform feature. Transferable: a "featured" or carousel area should show new and personal content, never ads, keep 3 to 8 items, and put any text baked into images into accessible names too.

## Watch faces

- The watch face is the primary watchOS view, customized with complications; people keep different faces for different activities.
- watchOS 7 and later: configured faces can be shared (for example an instructor sharing a fitness face), from your app, site, Messages, Mail or social media.
- Share faces that feature your complications, ideally several of them, optionally with accent color, images or styles. If the app is not installed, the system prompts to install it.
- Show a preview of each shared face (email it to yourself from the Watch app to get one with an illustrated bezel, or composite a high-fidelity bezel from Apple Design Resources).
- Cover all devices: some faces need Series 4 or later (California, Chronograph Pro, Gradient, Infograph, Infograph Modular, Meridian, Modular Compact, Solar Dial), Explorer needs Series 3 with cellular or later; offer a similar config on a face available for Series 3 and earlier, and label which devices each supports.
- On an incompatible choice the system returns an error; immediately offer a compatible alternative instead of showing an error, and tell people up front they may get an alternative.
- watchOS only.

**For a Windows desktop app:** Not applicable as a platform feature. Transferable: shareable presets (themes, recipe packs) should come with a preview image, say what they require, and when something is incompatible, offer the nearest working alternative rather than failing with an error.

## Widgets

- Widgets show timely, glanceable content and focused actions outside the app: iPhone and iPad Home Screen and Lock Screen, Mac desktop and Notification Center, Vision Pro surfaces, Apple Watch Smart Stack, Apple HomeView Home Screen and Modular face.
- Design considerations: which sizes, which contexts, which rendering modes and color treatments.
- System family sizes and contexts: Small (iPhone Home Screen, Today View, StandBy, CarPlay, HomeView; iPad Home Screen, Today View, Lock Screen; Mac desktop and Notification Center; Vision Pro surfaces). Medium and Large (iPhone and iPad Home Screen and Today View; Mac desktop and Notification Center; Vision Pro). Extra large (iPad, Mac, Vision Pro; not iPhone). Extra large portrait (Vision Pro only).
- Accessory sizes: circular (iPhone and iPad Lock Screen; Watch complications and Smart Stack), corner (Watch complications only), inline (Lock Screens; Watch complications), rectangular (Lock Screens; Watch complications and Smart Stack).
- Appearances: full color, monochrome with tint, or clear translucent. Home Screens offer light, dark, clear (desaturated plus Liquid Glass) and tinted (desaturated plus chosen tint). Vision Pro: 3D framed object with glass or paper coating, optional palette tint. iPad Lock Screen: monochrome, no tint. StandBy and HomeView Modular: scaled up, background removed, red monochrome in low light.
- Rendering modes: full color (no color changes); accented (background replaced by tint or Liquid Glass, views split into accent and primary groups, each a solid color); vibrant (Lock Screens, StandBy low light, Mac desktop: desaturated and colored for the background).
- Mode by platform: iPhone full color on Home Screen, Today, StandBy and CarPlay (background removed), accented on Home Screen and Today, vibrant on Lock Screen and StandBy Night Mode. iPad full color and accented on Home Screen and Today, vibrant on Lock Screen. Watch full color and accented in Smart Stack and complications, no vibrant. Mac full color in desktop and Notification Center, no accented, vibrant on desktop. Vision Pro full color and accented, no vibrant. HomeView full color and accented on Home Screen and Modular (background removed), vibrant in Modular Night Mode.
- Best practices: a simple idea tied to the app's main purpose (Weather shows high, low, conditions). Give real content and actions plus deep links; an icon clone adds nothing. Prefer data that changes through the day. Occasional delight (special treatment on birthdays). Multiple sizes only if each adds value; do not just stretch small content; one great size beats all sizes. Balance density: not sparse, not crammed; go larger or use graphics if dense. Stay on the main purpose even in larger sizes (Calendar always centers on events). Brand lightly; if a logo is needed (for example multiple sources), a small one in the top-right corner. Decide between auto content and user configuration (Stocks configurable, Podcasts automatic). Do not mimic widgets inside the app. Tell people when signing in unlocks more ("Sign in to view reservations").
- Updates: periodic, not real time, and the system may change limits. Match frequency to data change and viewing (tide info hourly is fine). If people check more often than you can update, show a "last updated" time. Let the system refresh dates and times. Show content fast; do not hide stale data behind placeholders. Animate updates up to 2 seconds.
- Interactivity: tap or click opens the app; buttons and toggles act in place (Reminders checkboxes); taps elsewhere open the app. Keep it simple; deep link to the exact relevant spot; avoid app-like layouts; make targets big enough to hit confidently. Inline accessory widgets have one tap target.
- Margins: standard 16 pt for most widgets; tighter 11 pt for grouped graphics, buttons or background shapes. Mac desktop and Lock Screen (including StandBy) use smaller margins. Match content corner radius to the widget using a container-relative shape. iOS resizes large-device designs down for small devices; iPadOS renders large then scales down.
- Text: prefer the system font, text styles and SF Symbols; custom fonts sparingly (custom for big text, system for small works well). Minimum 11 pt. Never rasterize text (scaling and VoiceOver). iOS, iPadOS, visionOS widgets support Dynamic Type from Large to AX5.
- Color: enhance without competing with content; you can set colors for the editing UI. Never depend on color for meaning (monochrome, tint, watch inversion), use text and icons too. Full-color images sparingly; reserve for media like album art, and smaller than the widget.
- Full-color mode: support light and dark with light and dark backgrounds, semantic colors or asset variants.
- Accented mode: split views into accent and primary groups; iPhone, iPad, Mac tint both white; Watch tints primary white and accent in the face color.
- Vibrant mode: pixel opacity sets material strength (transparent passes through); brightness sets vibrancy (brighter gray, more contrast). Render content at full opacity; white or light gray for primary, darker grays for secondary; use opaque grays rather than white at partial opacity; check grayscale contrast.
- Previews and placeholders: realistic gallery preview (real or realistic simulated data). Placeholders combine static UI with semi-opaque shapes (bars of varied width for text, circles or squares for images). Description starts with an action verb ("See the current weather...", "Keep track of..."), no "This widget shows", approachable, sentence case. Group all sizes under one description. Optionally tint the Add button with a brand color.
- iOS, iPadOS: Lock Screen widgets follow complication principles; deliver info, not just a launcher; design widgets and complications together. Three Lock Screen styles: inline text above the clock, circular and rectangular below. Support Always-On with reduced luminance using gray levels with enough contrast. For real-time tracking use Live Activities (shared frameworks, build them together).
- StandBy and CarPlay: two small widgets side by side scaled to fill; same small widget with background removed works in CarPlay; large glanceable text matters. Limit rich images and color for meaning; scale and rearrange text for distance; mark background removable. Low light gives red monochrome.
- HomeView: small family widgets with iPhone appearance. Modular face holds up to 4 widgets, possibly from different household members' iPhones, one Modular face per household; each member gets a personal Home Screen.
- visionOS: widgets are persistent 3D objects on surfaces at real-world scale. Full color by default, accented when tinted with system palettes; elevated widgets allow frame width choice; no system light or dark mode but widgets can add their own theme option. Design for the room (poster-like Music widget, small desk widget). Test all palettes and lighting; check untinted elements in every palette. Two distance thresholds: simplified (far: fewer details, bigger type, no buttons or toggles) and default (near: more details, smaller type); keep shared elements across both. Pick sizes for the location (small for desk, extra large for art). People can scale 75 to 125 percent; use print-style hierarchy and high-res assets. Mounting: elevated (default; on horizontal surfaces tilts back with soft shadow; on walls sits flush like a frame) or recessed (walls only, set into the surface like a window); choose per content (elevated for reminders, media, data; recessed for ambient content like weather); opt out per widget; recessed-only cannot go on tables; declare styles per configuration. Test elevated designs at every frame width since layout cannot react to it. Treatments: paper (print-like, darkens and lightens with room light; for art) and glass (foreground stays bright and full color; for information-rich widgets like news headlines).
- watchOS: Smart Stack default background is black; use a meaningful custom color (Stocks red for down, green for up). Provide relevance signals (location, workouts) so the system surfaces the widget.
- iOS sizes (screen: small, medium, large, circular, rectangular, inline): 430x932 and 428x926: 170x170, 364x170, 364x382, 76x76, 172x76, 257x26. 414x896: 169x169, 360x169, 360x379, 76x76, 160x72, 248x26. 414x736: 159x159, 348x157, 348x357, 76x76, 170x76, 248x26. 393x852 and 390x844: 158x158, 338x158, 338x354, 72x72, 160x72, 234x26. 375x812 and 360x780: 155x155, 329x155, 329x345, 72x72, 157x72, 225x26. 375x667: 148x148, 321x148, 321x324, 68x68, 153x68, 225x26. 320x568: 141x141, 292x141, 292x311, no accessories.
- iPadOS sizes (canvas then device; small, medium, large, extra large): 768x1024 and 744x1133: canvas 141, 305.5x141, 305.5, 634.5x305.5; device 120, 260x120, 260, 540x260. 810x1080: canvas 146, 320.5x146, 320.5, 669x320.5; device 124, 272x124, 272, 568x272. 820x1180 and 834x1194: canvas 155, 342x155, 342, 715.5x342; device 136, 300x136, 300, 628x300. 834x1112: canvas 150, 327.5x150, 327.5, 682x327.5; device 132, 288x132, 288, 600x288. 954x1373 and 970x1389 (More Space zoom): 162, 350x162, 350, 726x350 both. 1024x1366: canvas 170, 378.5x170, 378.5, 795x378.5; device 160, 356x160, 356, 748x356. 1192x1590 (More Space): 188, 412x188, 412, 860x412 both. Single numbers are squares.
- visionOS sizes (pt, and mm at 100 percent): small 158x158 (268x268 mm), medium 338x158 (574x268), large 338x354 (574x600), extra large 450x338 (763x574), extra large portrait 338x450 (574x763).
- watchOS Smart Stack sizes: same as the Live Activities table (40mm 152x69.5 up to 49mm Ultra 3 and 4 198x81.5).
- macOS: no extra considerations beyond the above (desktop and Notification Center, vibrant on desktop, smaller desktop margins). Not on tvOS.

**For a Windows desktop app:** Any dashboard card or always-on-top mini panel should have one purpose, a few glanceable values, a "last updated" time when data can be stale, 16 px padding (11 px for tight groups), text no smaller than 11 px, and a click that lands on the exact related page. Loading states should be skeleton shapes that keep the card recognizable, not a blank or spinner. Do not stretch a small card's content to fill a big one; design each size on purpose.
