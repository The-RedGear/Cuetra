# Batch summary

Source: Apple Human Interface Guidelines, "Getting started" section (9 pages). Study digest in our own words.

- Every platform page follows the same frame: Display, Ergonomics (viewing distance and posture), Inputs, App interactions (session length, multitasking), System features. Design decisions follow from those five facts, so write them down for your own app first.
- Viewing distance drives size and density: watch and phone about 1 to 2 feet, iPad about 3 feet, TV 8 feet or more. A desktop sits on a desk at arm's length, so it can carry more density, but never so much that people strain to read.
- Desktop (macOS) rules: show more content in fewer nested levels with less modality, let windows resize, hide, show and move, put every command in the menu bar, support keyboard shortcuts and keyboard-only work, support precise pointer edits, and let people personalize toolbars, window layouts, colors and fonts.
- Keep the primary task in focus: fewer onscreen controls, with secondary details and actions reachable in one or two steps.
- Adapt instead of fixing layouts: honor appearance changes (Dark Mode, text size), use margins and safe areas, avoid fixed widths, and let an existing layout grow with available space rather than inventing a new layout per size. Avoid extreme rearrangement when size changes.
- Concrete minimums worth keeping (from the games page): macOS default text 13 pt, minimum 10 pt; macOS default button 28x28 pt, minimum 20x20 pt; iOS default text 17 pt, minimum 11 pt; iOS touch button 44x44 pt, minimum 28x28 pt.
- Good defaults and deferred requests: work well with no setup, pick defaults from the device and the person's accessibility settings, teach in context, and ask for permissions or reviews only at the moment they make sense.
- Use the minimum level of immersion or modality that fits each moment; not every moment needs to be full screen or a takeover.
- Personalization is an accessibility tool: no single configuration suits everyone, so let people tune text size, controls mapping, motion intensity and sound balance. Never rely on color alone.
- Consistency across states: keep functionality and element state the same as the layout changes, keep controls in the same relative positions so people never relearn where actions live, and place controls near the content they affect.

## Getting started

- Index page for the section. Goal stated: make an app or game feel native on every platform it ships on.
- Lists the nine entry points: Design principles, Designing for iOS, iPadOS, macOS, tvOS, visionOS, watchOS, games, and iPhone Duo. (Design principles is covered in a separate batch.)
- Implied method: before designing, learn what distinguishes each target platform, then design to those traits rather than porting one layout everywhere.

**For a Windows desktop app:** Before UI work, write a one-page "platform profile" for Cuetra on Windows (display, ergonomics, inputs, session shape, system features) and check design decisions against it.

## Designing for iOS

Device characteristics:
- **Display:** medium size, high resolution.
- **Ergonomics:** held in one or two hands, rotated between portrait and landscape; viewing distance usually 1 to 2 feet at most.
- **Inputs:** Multi-Touch gestures, virtual keyboard, voice control; people also expect apps to use personal data and motion sensors (gyroscope, accelerometer), and possibly spatial interactions.
- **App interactions:** two shapes of session. Very short (a minute or two to check updates, log data, send a message) and long (an hour or more of browsing, games, media). Several apps are open at once and people switch often.
- **System features to integrate:** Widgets, Home Screen quick actions, Spotlight, Shortcuts, Activity views.

Best practices:
- Limit onscreen controls so the primary task and content dominate; keep secondary details and actions discoverable with very little interaction.
- Adapt smoothly to appearance changes: orientation, Dark Mode, Dynamic Type. Let people pick the configuration that works for them.
- Design for how the device is held: the middle and bottom of the screen are easiest to reach, so swipe-to-go-back and swipe actions on list rows matter.
- With permission, pull data from platform capabilities instead of making people type it (payments, biometric authentication, location).

**For a Windows desktop app:** Keep the main working surface uncluttered and push secondary actions one step away (menus, expanders, details panes). Support short "check the status" sessions as well as long editing sessions: a glanceable dashboard plus deep editors. Respect system theme (light and dark) and text scaling rather than forcing one look.

## Designing for iPadOS

Device characteristics:
- **Display:** large, high resolution.
- **Ergonomics:** held, set on a surface, or on a stand; distance changes with position but is typically within about 3 feet.
- **Inputs:** Multi-Touch, virtual keyboard, attached keyboard, pointing device (trackpad or mouse), Apple Pencil, voice. People often mix several input modes.
- **App interactions:** from a few quick actions to hours of games, media, creative or productivity work. Multiple apps open, often more than one visible at once; people use inter-app features like drag and drop.
- **System features:** Multitasking, Widgets, Drag and drop.

Best practices:
- Use the large display to put content first: minimize modal interfaces and full-screen transitions; place controls within easy reach but out of the content's way.
- Choose size and density of content based on viewing distance and the current input mode.
- Support touch, physical keyboard, trackpad and Pencil; consider interactions that combine input modes.
- Adapt to orientation, multitasking modes (sharing the screen with other apps), Dark Mode and Dynamic Type, and transition cleanly to running on macOS.

**For a Windows desktop app:** Minimize modal dialogs and full-window takeovers; prefer inline editing and side panels. Support drag and drop between panes and from other apps (files, images, sounds) where it saves steps. Make the window work well when snapped to half the screen next to OBS or a browser.

## Designing for macOS

Device characteristics:
- **Display:** typically large and high resolution; people extend the workspace with extra displays (including an iPad via Sidecar).
- **Ergonomics:** used while stationary on a desk or table. On a Mac with a touch display, people reach forward to touch, so touch is used for short, deliberate actions rather than sustained work.
- **Inputs:** primarily keyboard plus pointing device. Also trackpad gestures, touch display, Siri, Voice Control, game controllers.
- **App interactions:** from a few minutes of quick tasks to hours of deep focus. Many apps open at once; people expect smooth transitions between active and inactive states when switching apps.
- **System features:** the menu bar, file management, going full screen, Dock menus.

Best practices (the core desktop guidance):
- Use the big display to show more content in fewer nested levels and with less modality, while keeping information density comfortable so nobody strains to see what they need.
- Let people resize, hide, show and move windows to fit their workflow and display setup; support full-screen mode as a distraction-free context.
- Expose every command through the menu bar so all actions are easy to find.
- Handle keyboard shortcuts to speed up actions and to support keyboard-only work styles.
- Support high-precision input: pixel-accurate selection and editing with a pointer.
- Support standard trackpad and touch-display gestures. For touch, use larger tap targets and controls that expand on touch, but keep the base control size and density unchanged so the interface stays optimized for keyboard and pointer.
- Allow personalization: customizable toolbars, windows configured to show the views people use most, and choice of interface colors and fonts.
- Change log: guidance for touch input added October 28, 2026.

**For a Windows desktop app:** This is the page that maps most directly to Cuetra. (1) Flatten navigation: show lists and details together in one resizable window rather than drilling through nested pages or modal dialogs, and remember window size, position and pane layout. (2) Make every action reachable from a command surface (menu, command palette or context menu) and give frequent actions keyboard shortcuts; the whole app should be usable without a mouse. (3) Keep pointer-optimized density for mouse users and treat touch as a secondary, occasional input; let streamers personalize layout, accent color and font size.

## Designing for tvOS

Device characteristics:
- **Display:** very large, high resolution.
- **Ergonomics:** people sit far away, often 8 feet or more, and sometimes keep interacting while moving around the room.
- **Inputs:** Siri Remote, game controller, voice, and companion apps on other devices.
- **App interactions:** deep immersion in one experience, often for hours, but people also like picture-in-picture to follow another app or video at the same time.
- **System features:** TV app integration, SharePlay, Top Shelf, TV provider accounts.

Best practices:
- Build fluid, familiar interactions around Siri Remote gestures.
- Embrace the focus system: it gently highlights and enlarges the focused item so people always know where they are and what they can do.
- Deliver edge-to-edge artwork, subtle fluid animation and engaging audio; everything must stay clear and legible from across the room.
- Multiuser: make sign-in easy and rare, handle shared sign-in, and switch profiles automatically when the viewer changes (refined September 14, 2022).

**For a Windows desktop app:** Mostly platform-specific. One transferable idea: a clear, always-visible focus indicator so keyboard users know exactly where they are. Also relevant to browser-source overlays shown on stream: design them to be legible at viewing distance and small sizes, with subtle, fluid motion.

## Designing for visionOS

Device characteristics:
- **Space:** an unbounded canvas for windows, volumes and 3D objects, with optional deeply immersive experiences.
- **Immersion:** apps launch by default in the Shared Space (many apps side by side; people open, close and move windows). An app can move to a Full Space where it is the only app; there it can blend 3D content with surroundings, open a portal to another place, or replace the world.
- **Passthrough:** live camera video of the real surroundings; people adjust how much they see with the Digital Crown.
- **Spatial Audio:** the device models the acoustics of the room so audio sounds natural; with permission to access surroundings data, apps can fine-tune it.
- **Eyes and hands:** most actions are look at an object, then make an indirect gesture (tap). Direct gestures (touching with a finger) are also possible.
- **Ergonomics:** everything the wearer sees comes through cameras, so visual comfort is paramount. The system places content relative to the head, whether sitting, standing or lying down; content comes to the person, so they can stay at rest.
- **Accessibility:** VoiceOver, Switch Control, Dwell Control, Guided Access, Head Pointer and more. System components include accessibility by default.
- **Safety:** not for use while operating a vehicle or heavy machinery, or while moving near hazards (balconies, streets, stairs). Designed for ages 13 and older.

Best practices:
- Embrace space, Spatial Audio and immersion while integrating passthrough and eye and hand input naturally.
- For each key moment, choose the minimum level of immersion that suits it: windowed and UI-centric, fully immersive, or in between. Do not make everything fully immersive.
- Use standard windows (planes in space with familiar controls) for contained, UI-centric tasks; dynamic scaling keeps them legible near or far.
- Prioritize comfort:
  - Keep content in the field of view, positioned relative to the head; avoid placing it where people must turn their head or move.
  - Avoid motion that is overwhelming, jarring, too fast, or lacking a stationary frame of reference.
  - Support indirect gestures so hands can rest in the lap or at the sides.
  - If you support direct gestures, keep interactive content close and avoid long periods of direct interaction.
  - Do not encourage a lot of movement in fully immersive experiences.
- Support shared activities with SharePlay, where spatial Personas make participants feel co-present.
- Change log: page added June 21, 2023; artwork updated September 12, 2023; User Guide link added February 2, 2024.

**For a Windows desktop app:** Mostly platform-specific. Transferable: use the least disruptive presentation for each moment (inline before panel, panel before dialog, dialog before full-window takeover). Keep animation calm, never fast or jarring, with a stable frame of reference, which also matters for on-stream overlay effects.

## Designing for watchOS

Device characteristics:
- **Display:** small, on the wrist, easy to read, high resolution.
- **Ergonomics:** worn; usually no more than 1 foot away when the wrist is raised; the other hand interacts. Always On display shows the watch face when the wrist is lowered.
- **Inputs:** Digital Crown for vertical navigation and inspecting data (consistent across watch face, Home Screen and apps); tap, swipe and drag even while moving; the Action button triggers an essential action without looking; shortcuts for routine tasks; sensor data (GPS, blood oxygen, heart, altimeter, accelerometer, gyroscope).
- **App interactions:** many glances per day; interactions often last under a minute. Related experiences (complications, notifications, Siri) are used more than the app itself.
- **System features:** Complications, Notifications, Always On, Watch faces.

Best practices:
- Support quick, glanceable, single-screen interactions that deliver critical information briefly and let people act with one or two gestures.
- Keep navigation hierarchy shallow; use the Digital Crown for vertical scrolling or moving between screens.
- Anticipate needs and use on-device data to surface content relevant now or very soon.
- Use complications for relevant, possibly dynamic data on the watch face, visible on every wrist raise and tappable to jump into the app.
- Use notifications for timely, high-value information and let people act without opening the app.
- Use background color to carry supporting information and materials to show hierarchy and a sense of place.
- Make the app work on its own, adding details and functionality beyond notifications and complications.
- Change log: June 5, 2023, stronger guidance on glanceable focused experiences and Digital Crown navigation.

**For a Windows desktop app:** Transferable ideas for a live-show tool: a glanceable status surface (connections, last events, errors) readable in a second while streaming, and notifications that let the streamer act (retry, open the recipe) without hunting through pages. Keep hierarchy shallow.

## Designing for games

Jump into gameplay:
- Let people play as soon as install finishes: ship as much playable content as possible in the initial install, keep download time to 30 minutes or less, and fetch extra content in the background.
- Provide great defaults: pick resolution from the device, auto-detect paired accessories and controllers, and respect the player's accessibility settings; support the platform's most common interaction methods.
- Teach through play: fold configuration and onboarding into a playable tutorial so people feel successful quickly. Keep any written tutorial as an optional reference, not a prerequisite.
- Defer requests: do not stack up requests before play. Ask for sensor or personal data permission (for example hand tracking) at the moment it is needed, inside the scenario that needs it (for example between the opening cutscene and the first hand-controlled moment). Ask for ratings or reviews only after people have spent quality time with the game.

Look stunning on every display:
- Text must always be legible: strong contrast with the background and at least the platform minimum size.

| Platform | Default text size | Minimum text size |
| --- | --- | --- |
| iOS, iPadOS | 17 pt | 11 pt |
| macOS | 13 pt | 10 pt |
| tvOS | 29 pt | 23 pt |
| visionOS | 17 pt | 12 pt |
| watchOS | 16 pt | 12 pt |

- Buttons must be easy to use: not too small, not too close together. iOS buttons need at least 44x44 pt for touch.

| Platform | Default button size | Minimum button size |
| --- | --- | --- |
| iOS, iPadOS | 44x44 pt | 28x28 pt |
| macOS | 28x28 pt | 20x20 pt |
| tvOS | 66x66 pt | 56x56 pt |
| visionOS | 60x60 pt | 28x28 pt |
| watchOS | 44x44 pt | 28x28 pt |

- Prefer resolution-independent textures and graphics; otherwise match the device resolution. In visionOS prefer vector art that scales with distance and angle.
- Account for device features (rounded corners, camera housing) using platform safe areas.
- In-game menus must adapt to aspect ratios such as 16:10, 19.5:9 and 4:3, stay legible and usable on every device and in both orientations on iPhone and iPad, and not obscure other content. Use dynamic layouts with relative constraints; avoid fixed layouts; build device-specific layouts only when truly needed.
- Design for full screen: on macOS, iOS and iPadOS, full-screen mode hides other apps and system UI; on visionOS a Full Space surrounds the player.

Enable intuitive interactions:
- Support each platform's default interaction method; watch control sizing and menu behavior when moving from pointer to touch.

| Platform | Default interaction | Additional interaction |
| --- | --- | --- |
| iOS | Touch | Game controller |
| iPadOS | Touch | Game controller, keyboard, mouse, trackpad, Apple Pencil |
| macOS | Keyboard, mouse, trackpad | Game controller, touch |
| tvOS | Remote | Game controller, keyboard, mouse, trackpad |
| visionOS | Touch | Game controller, keyboard, mouse, trackpad, spatial game controller |
| watchOS | Touch | none |

- Support physical game controllers (all platforms except watchOS) but always offer alternatives, since not every player can use one.
- On iPhone and iPad, offer touch controls: direct interaction with game elements plus virtual controls overlaid on content.

Welcome everyone:
- Prioritize perceivability through sight, hearing or touch: never rely on color alone for important details; cutscenes need descriptive subtitles or another way to read the content. Related topics: text sizes, color and effects, motion, interactions, buttons.
- Let players personalize: type size, control mapping, motion intensity, sound balance. No single configuration fits everyone. Built-in accessibility technologies work with system frameworks and Unity plug-ins.
- Let players represent themselves: avatars, names and descriptions should cover a wide spectrum of identity and human characteristics.
- Avoid stereotypes in stories and characters (for example enemies defined by race, gender or culture); review for bias and treat real cultures and languages respectfully.

Adopt Apple technologies:
- Game Center (all platforms): progress, achievements, leaderboards, challenges, multiplayer, friend discovery.
- GameSave with iCloud: resume exactly where you left off on another device.
- Core Haptics (iOS, iPadOS, tvOS, visionOS, many controllers): custom haptic patterns, optionally paired with audio.
- Spatial Audio via multichannel audio that adapts to the device.
- Other technologies for unique mechanics: AR, machine learning, HealthKit, location, camera, microphone. Also iCloud and In-App Purchase.
- Change log: page added June 10, 2024; touch controls and Game Center updated June 9, 2025.

**For a Windows desktop app:** (1) Useful out of the box: sensible defaults, auto-detect what is available (OBS, audio devices, platform accounts) and teach in context with a working first recipe instead of a long setup wizard; ask for permissions or accounts only at the moment a feature needs them. (2) Size floor for a desktop pointer app: body text around 13 pt default with 10 pt as an absolute minimum, and interactive targets 28x28 pt default with 20x20 pt minimum (at 96 DPI, 1 pt is about 1.33 px, so about 37 px and 27 px). (3) Accessibility as personalization: never encode state by color alone, and let people adjust text size and motion intensity.

## Designing for iPhone Duo

Overview:
- New dual-display iPhone form factor (page added September 9, 2026): an inner and an outer display, each with its own front camera, joined by a center hinge that supports many holds and poses. iOS guidance still applies.
- Apps built from standard system components that support resizing adapt automatically with little extra work.

Anatomy:
- Outer display is used when closed; the system moves toolbars and tab bars to the side to maximize vertical content space. Controls stay on the side when opened in landscape for consistency between displays.
- The hinge changes available content space as the device folds.
- The outer camera sits in a corner, always visible, vertically aligned with the side controls. The inner camera is under the display and hidden until active.

Device poses:
- Poses include partially folded like a book, laid flat, and standing on edge (six poses illustrated).
- Do not design a custom layout per pose. Use size classes: compact width for the outer display, regular width for the inner display covers every pose. Let the existing layout expand into available space rather than reinventing the app on resize. Preview poses with Device Hub in Xcode.

Best practices:
- Build to resize: two displays, many poses and Split View mean many sizes. Use size classes, layout margins and safe area insets; avoid fixed widths and dependencies on a specific display.
- Consistent experience across displays: same functionality and element state. Keep the information hierarchy, but the larger inner display may show one extra level (Mail shows list or message when closed, both side by side when open).
- Same functionality in every pose: controls may overflow and content may resize or move, but access to the same controls and content must remain.
- Follow the system's vertical layout for toolbars, tab bars and navigation controls.
- Games: playable in every pose. You may lock to portrait or landscape but must fill the screen as the pose changes; keep text and control sizes as consistent as possible; prefer changing aspect ratio over letterboxing or pillarboxing, and if unavoidable, fill the padding with artwork.

Dynamic layouts:
- Use layout margins and safe area insets; avoid fixed widths or anything tied to one display.
- Reserved regions (areas content avoids or components adapt around, similar to iPad window controls):
  - Outer camera: always present; expands into the Dynamic Island for Live Activities; side controls account for it automatically.
  - Inner camera: present only while active; UI moves aside when it activates.
  - Folding region: present when partially open; splits the inner display into usable regions and excludes the center strip.
- Alerts, context menus and sheets move automatically to avoid the fold; split views adjust column widths and margins to the inner display's symmetry. Custom components use the ReservedRegion API.
- Adapt when folding: prefer self-adapting containers (Notes split view equalizes pane widths when folded). In grids, prefer an even number of columns so content divides cleanly at the fold.
- Avoid extreme changes while folding: move only what is needed to stay visible and tappable; small adjustments beat rearrangement, because controls that vanish or jump are hard to track.
- Split views expand on the inner display and collapse to one pane on the outer display, like regular versus compact width on other iPhones.
- Arrangement views hold a primary and secondary view and arrange them by size, orientation and reserved regions:
  - Split arrangement: side by side when wider than tall, stacked when taller than wide. Axes can be limited.
  - Overlay arrangement: one on top of the other; when partially folded, they move to opposite sides. Secondary can be collapsed.
  - Use one when your layout already resembles it (HStack or VStack maps to split, ZStack maps to overlay).
  - Keep navigation containers (navigation split views, tab views) outside arrangement views, wrapping them.

Vertical controls:
- Toolbars, tab bars and navigation controls move to the side edge, except on the inner display in portrait, which has room for normal horizontal bars.
- Side elements, top to bottom: Dynamic Island, status bar, toolbar (with navigation buttons), tab bar.
- With two apps in Split View on the inner display, each places controls on its outer edge (left app on the left).
- Side controls are anchored to the hardware: same position relative to the outer camera, same side even in right-to-left languages.
- Account for asymmetry: use safe areas so controls on either edge never cover content.
- Keep controls' relative positions similar across poses so people do not relearn where actions are.
- Toolbar order on the vertical axis: primary navigation (Back, Close) at the top, then prominent actions (Done), then remaining items in their original groups. The system adds space between items that came from the top bar and the bottom bar.
- Prioritize frequent items: items overflow bottom to top by default; assign visibility priority to groups first, then items within groups. Keep frequent actions (Compose, New Note) and status-carrying items (badges) visible longest.
- Generally do not override default bar placement; familiar positions make the app learnable immediately.
- Full-width layouts are fine where bars are not needed (visual, non-scrolling interfaces) as long as nothing collides with the Dynamic Island or status bar. Calculator goes from 4 columns by 5 rows on iPhone 16 to 5 columns by 4 rows on the outer display. You can mix: full-width background or header, inset scrollable content.
- Group related toolbar items with system groups instead of adding manual fixed spacing; groups adapt to available space.
- Keep controls next to the content they affect (Mail's list controls stay above the list pane, message controls go on the trailing edge).
- Give every non-text toolbar item both a title and a symbol; the title is used in overflow menus and expanded forms.
- Minimize text-only buttons: text labels keep items in a horizontal bar, so prefer symbols where possible.
- When space is tight, decide by experience type: navigation-focused views keep the tab bar and push toolbar items into overflow (default); task-focused views minimize the tab bar to keep task actions.
- Use the system overflow menu and fold any custom overflow menu into it. Reserve the ellipsis symbol for overflow only; other menus get a distinct symbol.

**For a Windows desktop app:** (1) Build every page to resize: no fixed widths, let content grow into space, and collapse a list plus details split to a single pane when the window is narrow, keeping the same functions and state at every size. (2) Toolbar discipline: keep frequent and status-bearing actions visible longest, overflow the rest into one "more" menu marked with an ellipsis (and use the ellipsis for nothing else), give icon buttons a text label for tooltips and overflow, and group related buttons instead of hand-spacing them. (3) Keep controls next to the content they act on, and keep their relative positions stable when the layout changes.
