# Batch summary

- Interruptions cost attention. Modals, tips, rating prompts, notifications and onboarding all take people out of what they were doing, so each one has to earn its place, stay short and be easy to dismiss.
- Defaults over questions. Pick settings that work for most people, detect what you can (hardware, theme, devices) instead of asking, and push nonessential setup until later.
- Put options where they act. Task-specific options live on the screen they affect; only general, rarely changed settings belong in a settings window.
- Make outcomes predictable and visible. Undo labels name what will be undone, undo shows its result even off screen, print and other actions are dimmed when they cannot run, and active states (like a running workout) look distinct at a glance.
- Never lose user work. Confirm before a modal close would discard content, finish user-started tasks in the background, save and restore context because you never know when people switch away.
- Respect system-wide behavior. Follow the platform's volume, audio routing, silence, accessibility and keyboard conventions instead of making your own versions; do not repurpose standard controls, gestures or haptic patterns.
- Feedback should be consistent, causal and complementary: one signal means one thing, visual, sound and haptic feedback agree, and nothing important is communicated by sound alone.
- Help is contextual and lean: describe the specific action in your app, not how standard controls work; tips max 1 to 2 sentences, tooltips max 60 to 75 characters, tips only for features of 3 actions or fewer.
- One search location with a visible scope, suggestions and recent searches, plus privacy controls (clearable history).
- Frequency limits matter: tips at most about once every 24 hours, rating prompts at least a week or two apart (system caps at 3 per app per 365 days), notifications only for important or time-sensitive completions.

## Modality

What modality is: a separate, dedicated mode that blocks interaction with its parent view and needs an explicit action to leave.

Good reasons to go modal:
- Deliver critical information and get a response when one is needed.
- Let people confirm or adjust the action they just took.
- Run a distinct, narrowly scoped task without losing the previous context.
- Give an immersive or focused space for a complex task.

Components by platform: every platform has alerts. Platforms also have context-specific modal views such as activity views, sheets, confirmation dialogs and action sheets. For a distinct task, iOS, iPadOS and macOS lean on sheets or popovers; iPadOS, macOS and visionOS may simply open a separate window. Full-screen modal is for temporary experiences (viewing media) or multistep tasks (editing). Nonmodal full-screen experiences also exist (see Going full screen).

Rules:
- Go modal only with a clear benefit. It pulls people out of context and demands a dismiss action, so use it only when it helps focus or decisions that affect content or the device.
- Keep modal tasks simple, short, streamlined. A complicated modal makes people forget what they suspended, especially when it hides the previous context.
- Do not build an "app within your app". Avoid a hierarchy of views inside a modal. If subviews are unavoidable, offer a single path through them and do not include buttons that could be mistaken for the dismiss button.
- Full-screen modal suits in-depth content or complex tasks: video, photos, camera views, document markup, photo editing. In visionOS Shared Space it fills a window; in a Full Space it can become more immersive.
- Always provide an obvious way to dismiss, following platform conventions. iOS, iPadOS, watchOS: a button in the top toolbar or swipe down. macOS and tvOS: a button in the main content view.
- Prevent data loss: if closing (by gesture or button) could lose user-created content, explain the situation and give ways to resolve it (for example a choice that includes Save).
- Make the task identifiable: give the modal a title naming its task, optionally with descriptive or guiding text, because people may not return to their previous context right away.
- Let people dismiss one modal before showing another. Stacked modals create clutter, look disorganized and add cognitive load, especially when one hides another. An alert may appear above everything, including other modals, but never show more than one alert at a time.

Platform notes: no extra considerations for any platform. macOS developer reference is Modal Windows and Panels (AppKit).

**For a Windows desktop app:**
- Use modal dialogs only for short, single-purpose tasks with a clear title (for example "Rename recipe"), with the dismiss button in the dialog body per desktop convention, and never stack a second dialog on top of a first.
- If a dialog holds unsaved edits (a recipe or step editor), closing it via X or Esc must prompt with Save, Discard, Cancel instead of dropping the work.
- Avoid multi-level navigation inside a dialog; if an editor needs pages, make it a page or window, not a modal.

## Multitasking

People expect multitasking and may assume the app is broken without it. Nearly every app must handle it well (exceptions: some games and visionOS apps in a Full Space). Since you cannot know when people will switch away, always be ready to save and restore context.

Best practices:
- Pause activities that need attention or participation (games, media viewing) when people switch away; when they come back, resume as if they never left.
- Handle audio interruptions smoothly:
  - Primary interruptions (music, podcasts, audiobooks started elsewhere): pause your audio indefinitely.
  - Short interruptions (for example GPS turn-by-turn prompts): lower volume or pause temporarily, then restore volume or playback when the interruption ends.
- Finish user-initiated tasks in the background (downloads, video processing). If a task needs no more input, complete it before suspending.
- Notifications sparingly. Notify when an important or time-sensitive task the person started finishes after they left. Do not notify for routine or secondary task completion; let people check when they return.

Platform notes:
- watchOS: not supported.
- iOS: Picture in Picture for FaceTime or video while using another app; app switcher.
- iPadOS: several apps' windows can be visible and interactive at once, and one app can have multiple windows. Full-screen mode uses the app switcher; windowed mode has resizable windows arranged like macOS, with system controls for tiling, full screen, minimize and close. The frontmost window is marked by colored window controls and a drop shadow cast on windows behind. PiP floats over everything. Apps do not control or even learn which multitasking configuration people choose, so adapt gracefully to any size.
- macOS: multitasking is the default; people run many apps and switch windows constantly. The system adds drop shadows to layer windows and other visual effects to tell window states apart (see macOS window states).
- tvOS: browse or play content while a show plays in PiP where supported.
- visionOS: multiple apps in the Shared Space; only one window active at a time. The window being looked at becomes active and the previous one becomes more translucent and recedes on the z-axis. Closing a window backgrounds the app without quitting. Closing the Now Playing app's window pauses audio (resume in Control Center). Do not alter window edge appearance (the system uses a feathered mask on inactive windows). Do not pause video when people look away; playback continues like on macOS. Expect your audio to duck when people look away, unless you are the Now Playing app.

**For a Windows desktop app:**
- A streaming automation app runs beside OBS, chat and games: keep running work (triggers, timers, recipes) going when the window is unfocused or minimized, and never pause live behavior because of focus.
- Always save and restore context (open page, selection, window size) so switching away or closing never loses place.
- Only raise a Windows notification for important, person-started outcomes (a long import finished, a connection dropped mid-show), not routine events.

## Offering help

The best experiences need little help, but contextual help is fine when needed.

Best practices:
- Match help to the task. Simple 1 to 2 step tasks: a short inline view describing it. Complex or multistep tasks: a tutorial aimed at larger goals. Tie help to what people are doing right now, and make it easy to dismiss or skip.
- Use relevant, consistent language and images for the current context and input device. Example: with a Siri Remote, do not show game controller imagery. Use platform terms (do not say "click" on iPhone or "tap" on Mac).
- Make help inclusive (see Inclusion).
- Do not bloat help by explaining standard components or patterns. Explain what the standard element does in your app. For unique controls or unusual input use (like holding the remote rotated 90 degrees), orient quickly, preferring animation or graphics over long text.

Tips (small, transient views teaching a feature; TipKit):
- Pick the right type:
  - Popover tip: floats over content, preserves the content flow.
  - Inline tip: embedded in layout, keeps surrounding information visible. Two inline styles: annotation (points at a specific UI element) and hint (not tied to a specific element).
- Use tips only for simple features. More than three actions is probably too complex for a tip.
- Short, actionable, engaging: direct action-oriented language saying what the feature does and how to use it. One or two sentences. No promotional content (anything advertising, selling, or unrelated to the current context) and no content about other features or flows.
- Targeting rules: use parameter-based or event-based eligibility so tips reach only people who benefit (do not show a tip for a feature someone already used). With multiple tips, limit cadence, for example once every 24 hours.
- Symbols: if an image or symbol is associated with the feature, include it, preferring the filled variant (filled star for favorites). But if the tip points directly at a UI element that already shows that image, do not repeat the image in the tip; go text only.
- Buttons in tips can send people to the relevant settings or to more information, such as a setup flow.

macOS and visionOS: tooltips (help tags):
- Appear when the pointer hovers over an element (on Mac, including iPhone and iPad apps running there); in visionOS also on gaze.
- Describe only the control people are pointing at, not nearby controls or a larger task.
- Explain the action the control starts; begin with a verb, such as "Restore default settings" or "Add or remove a language from the list".
- Generally do not repeat the control's name.
- Be brief: aim for at most 60 to 75 characters (localization changes length). Sentence fragments and dropped articles are fine. Needing lots of text is a sign the UI should be simpler.
- Sentence case. For full sentences, skip ending punctuation unless your app's style requires it.
- Consider context-sensitive tooltips, for example different text per control state.

No extra considerations for iOS, iPadOS, tvOS or watchOS.

**For a Windows desktop app:**
- Every icon-only button gets a tooltip: verb first, sentence case, no trailing period, under about 70 characters, state-aware where useful (for example "Pause this recipe" vs "Resume this recipe").
- Teach new or hidden features with small dismissible inline tips (1 to 2 sentences, filled icon, optional button to the related setting), targeted by usage and shown no more than about once a day.
- Help text explains what a control does in Cuetra, never how standard Windows controls work.

## Onboarding

Ideal: people learn by using the app. If onboarding is needed, make it fast, fun and optional. It happens after launch completes, not as part of launch.

Best practices:
- Teach through interactivity: let people safely try the action, discover the feature or test the mechanic, instead of reading instructions.
- Prefer a set of context-specific tips over one onboarding flow. They teach during real progress, focus on one action at a time, and should appear near the UI area they describe (TipKit).
- If a prerequisite flow is unavoidable, keep it brief and enjoyable and do not require memorizing much. Teaching too much overwhelms and is forgotten.
- Make any separate tutorial optional. If skipped on first launch, do not show it again on later launches, but keep it easy to find later (help, account or settings area).
- Keep content about your app, not about how to use the system or device.

Additional content:
- Splash screen only if needed: a beautiful graphic that communicates at a glance, shown just long enough to absorb without feeling like a delay.
- Do not make people wait on large downloads; bundle enough media so they can start immediately whether or not they do onboarding (see Launching).
- Keep licensing details out of onboarding; let the store show agreements. If you must include them, integrate them without disrupting the flow.

Additional requests:
- Postpone nonessential setup and customization; ship reasonable defaults so most people can start right away.
- If the app cannot function without access to private data or resources, consider asking for permission during onboarding, where you can explain why and the benefit. Otherwise ask at the moment people first use the feature that needs it.
- Let people experience the app before asking for ratings or purchases.

No extra platform considerations.

**For a Windows desktop app:**
- First run should get a streamer to a working result fast (for example connect Twitch, run one sample recipe and see it in Activity), with optional, re-openable guidance from Help rather than a long forced tour.
- Ask for each connection or permission (Twitch, OBS, microphone) when its feature is first used, with a one-line reason, unless the app truly cannot work without it.
- Defer optional setup; never show premium or rating prompts during first run.

## Playing audio

People expect audio to adjust automatically as context changes (outputs: internal or external speakers, headphones, Bluetooth, AirPlay; controls: volume buttons, Ring/Silent switch, headphone controls, Control Center slider, accessory controls).

Expectations:
- Silence mode: people want no unexpected sounds (ringtones, message tones) and no nonessential sounds (keyboard clicks, effects, game soundtracks, audible feedback). In silent mode only explicitly started audio plays: media playback, alarms, audio/video messaging.
- Volume: system volume should affect all sound, including in-app effects, however it is adjusted. Exception: iPhone ringer volume, set separately in Settings.
- Headphones: connecting reroutes audio without interruption; disconnecting pauses playback immediately.

Best practices:
- Adjust relative levels inside your mix if needed, but never change overall system volume; system volume governs final output.
- Allow rerouting to other outputs (stereo, car, Apple TV) unless there is a compelling reason not to.
- Use the system volume view (slider plus output routing control); its slider appearance can be customized (MPVolumeView).
- Choose an audio category matching how you use sound, so you do not stop other apps' music needlessly:

| Category | When | Behavior |
| Solo ambient | Nonessential sound that silences others (game soundtrack) | Obeys silence switch, does not mix, no background play |
| Ambient | Nonessential sound that lets other audio continue (game allowing your own music) | Obeys silence switch, mixes, no background play |
| Playback | Essential sound (audiobook, language lessons) | Ignores silence switch, may or may not mix, can play in background |
| Record | Recording (voice notes; may switch to playback for listening) | Ignores silence switch, does not mix, can record in background |
| Play and record | Simultaneous record and play (audio messaging, video calls) | Ignores silence switch, may or may not mix, can record and play in background |

- Respond to external audio controls (Control Center, headphones) only when you are actively playing, in a clear audio context, or connected to Bluetooth or AirPlay. Otherwise do not halt another app's audio.
- Never repurpose audio controls; if you do not support a control, ignore it.
- Custom player controls only for commands the system lacks (custom skip increments, related content like a sports score).
- When your temporary audio interruption ends, signal other apps they can resume (notifyOthersOnDeactivation).

Handling interruptions:
- Decide how to respond to session interruptions. A recorder can ask not to be interrupted by an incoming call unless the person accepts it. Privacy example: closing an iPad Smart Folio mutes the mic and interrupts the session; a VoIP app must end the call and must not silently restart the session (which would unmute the mic) on reopen.
- When an interruption ends, decide whether to auto-resume based on interruption type (resumable like a call, nonresumable like a new playlist) and your app type. Media players check for resumable before resuming; games can resume automatically since their audio was not an explicit user choice (shouldResume).

Platform notes:
- iOS, iPadOS: use system sound services for short sounds and vibrations.
- macOS: notification sounds mix with other audio by default.
- tvOS: audio plays only when people initiate it (in apps, games or calibration); no sounds for alerts or notifications.
- visionOS: subtle, expressive sounds everywhere; Spatial Audio places sound at locations in space. Never convey important information through sound alone (true on every platform). Now Playing app audio pauses when its window closes; other apps' audio can duck when people look away. Prefer playing sound (silence can feel broken). Design custom sounds for custom elements. Use Spatial Audio with both ambient sound and object-anchored sources. Define where sounds originate (sound follows a moved window). Vary repetitive sounds by randomizing pitch and volume at playback rather than authoring many files (the system keyboard does this). Choose fixed sound (feels aimed at the wearer regardless of direction, as in Mindfulness) or tracked sound (comes from an object, changes with distance); tracked is usually more realistic.
- watchOS: system manages playback; short clips while foreground, or longer audio that continues after wrist down or app switch. Encode at 64 kbps HE-AAC. Consider the system Now Playing view, which auto-selects the current or last source, possibly another app or the iPhone.

**For a Windows desktop app:**
- Sound alerts and TTS should use per-sound relative levels and an app master level, never change Windows system volume, and let the streamer pick the output device (for example a stream-only audio device).
- Never rely on a sound alone to report a problem; pair every audio cue with a visible Activity entry.
- Vary frequently repeated sounds (small random pitch or volume shifts) so repeated alerts do not feel grating.

## Playing haptics

Haptics add touch feedback alongside visuals and sound. Examples: iPhone switches, sliders and pickers play haptics automatically; Apple Watch's Taptic Engine plays built-in patterns combined with a tone; Macs with a Force Touch trackpad can play haptics during drags or force clicks that change media control speed. External devices too: game controllers (iPadOS, macOS, tvOS, visionOS), Apple Pencil Pro and some trackpads on certain iPads.

Best practices:
- Use system haptic patterns only for their documented meanings; if none fits, use a generic pattern or a custom one.
- Be consistent: each haptic needs a clear cause and effect so people learn it. Do not use the same pattern for a failure and a success.
- Complement other feedback: match haptic intensity and sharpness to the accompanying animation; sound can be synchronized with haptics.
- Do not overuse; frequent haptics become tiresome. Test with users. The best haptics are barely noticed but missed when turned off.
- In most apps prefer short haptics for discrete events. Long-running haptics dilute meaning and distract (on Apple Pencil Pro they make holding the pencil less pleasant). Long haptics can suit gameplay.
- Make haptics optional: people can turn them off and still fully use the app.
- Be aware the vibration can disrupt the camera, gyroscope or microphone.

Custom haptics (Core Haptics):
- Can vary dynamically with input or context (a jump from a tree hits harder than a jump in place; collisions feel different from approaching footsteps).
- Building blocks: transient events (brief taps or impulses, like the Flashlight button) and continuous events (sustained vibration, like the Messages lasers effect).
- Two parameters: sharpness (soft, rounded, organic vs crisp, precise, mechanical) and intensity (strength). Combine event types, parameters and optional audio.

Platform notes:
- iOS: standard controls play system haptics; feedback generators offer three categories: notification (outcome of a task, like depositing a check or unlocking a vehicle), impact (physical metaphor: a tap as a view snaps into place, a thud for heavy collisions), selection (while a control's value changes).
- macOS (Magic Trackpad, during drag or force click), three patterns:
  - Alignment: a dragged item aligns with something, scaling to fit dimensions, reaching a preferred position, or hitting the start or end, min or max of a scrubber.
  - Level change: moving between discrete pressure levels (for example fast-forward speed steps).
  - Generic: general feedback when the others do not apply.
- watchOS: Series 4 and later give Digital Crown haptic detents (linear by default; some controls like tables give detents as items scroll in). Named haptics with fixed meanings: Notification (something significant needs attention; same as incoming notification), Up (important value rose above a threshold), Down (fell below a threshold), Success, Failure, Retry (failed but can retry), Start (an activity the person can start and stop began, usually followed later by Stop), Stop, Click (dial-like click at set increments; overuse or overlapping clicks confuse).

**For a Windows desktop app:**
- Mostly not applicable (no haptics on typical Windows hardware), but the principle transfers to any feedback signal: each alert sound, flash or toast should have one consistent meaning (success and failure never share a cue), match the visual intensity, stay short, and be turnable off.
- If Cuetra ever drives controller rumble or similar as a show effect, keep it short, event-based and optional.

## Playing video

System video players exist on iOS, iPadOS, macOS, tvOS and visionOS; content can also appear in the TV app. They support aspect-ratio playback modes and, on most platforms, Picture in Picture. Default mode by aspect ratio:
- Aspect fill (full screen, may crop edges): default for wide video, 2:1 through 2.40:1.
- Aspect fit (whole video visible, letterbox or pillarbox as needed): default for standard video (4:3, 16:9, anything up to 2:1) and ultrawide (above 2.40:1).
- visionOS and tvOS players add transport controls (subtitles, audio language, add to library, favorite) and content tabs below them (Info, Episodes, Chapters). In visionOS transport controls are an ornament.

Best practices:
- Use the system player for familiarity. If you truly need a custom player, model its behavior and UI on the system one; small divergences frustrate because habits stop working.
- Always present video at its original aspect ratio. Do not bake letterbox or pillarbox padding into the frame; it makes video smaller in both modes and breaks edge-to-edge contexts like PiP on iPad (examples: padded 4:3 and 21:9 on iPhone Xs).
- Add metadata (image, title, description) only when it adds value, and do not let it obscure playback.
- Support expected interactions for each input device: Space plays or pauses on Vision Pro, Mac, iPhone, iPad and Apple TV with a keyboard; familiar Siri Remote gestures on Apple TV.
- tvOS: put playback actions (like favorite) in a transport control and supplementary info or recommendations in custom content tabs; keep actions to a step or two and content succinct.
- Do not let audio from different sources mix when switching modes (for example PiP video unmuted while a game's music plays). Handle secondary audio correctly (silenceSecondaryAudioHintNotification).

Integrating with the TV app:
- Smooth transition: the TV app fades to black and skips your launch screen, so immediately show your own black screen before playing or resuming.
- Show the chosen content immediately: no splash, detail screens, intros or other barriers. If an interstitial is unavoidable, Select steps through it and Play skips to playback.
- Resume automatically without asking.
- Space on a Bluetooth keyboard plays or pauses.
- Play for the correct profile: switch to the profile the TV app specifies; if none, ask the viewer to choose before playback so it is known next time.
- Resume long clips at the previous end time.
- Loading: avoid loading screens if content loads quickly. If loading takes more than 2 seconds, show a black screen with a centered activity spinner and nothing else. Start playback as soon as enough has loaded and keep loading in the background. Keep any branding minimal on the black background.
- Exiting: people stay in your app, so show a relevant screen: a detail view for what they watched with a resume option, or else a menu listing that content, or your main menu. Prepare the exit view right after receiving the playback notification in case they exit immediately.

Platform notes:
- iOS, iPadOS, macOS: no extra considerations.
- tvOS: logos or noninteractive overlays must defer to content; a small logo or countdown can be fine, large distracting overlays are not. Some displays suffer image retention, so keep overlays short and prefer translucent SDR graphics over bright opaque ones. Interactive overlays (quizzes, surveys, check-ins): wait a minimum of 0.5 seconds to pause media before showing the overlay, and provide a clear way to dismiss and resume.
- visionOS: comfort first: let people choose when to start, use a small resizable playback window, keep surroundings visible. In full immersion, do not let virtual content block the player or its transport controls (ornament near the bottom). Never auto-start a fully immersive video. For scrubbing, provide a thumbnail track with thumbnails 160 px wide. Do not expand an inline player to fill a window (inline video stays 2D with window content visible around it). Use a RealityKit player for splash or transitional video (no controls needed; handles 2D and 3D aspect ratios and captions; can play on custom surfaces).
- watchOS: system manages playback; short clips only while foreground, inline via a movie element or in a separate interface. Clips no longer than 30 seconds. Do not scale video. Encoding: H.264 High Profile; 160 kbps at up to 30 fps; full screen 208x260 px portrait; 16:9 at 320x180 px landscape; audio 64 kbps HE-AAC. Poster images must not look like system controls and should represent the clip's content.

**For a Windows desktop app:**
- Video or media alerts on overlays should keep their original aspect ratio (no baked-in bars) and Space should play or pause any in-app media preview.
- Overlays on stream video should defer to content: small, brief, translucent where possible.
- Skip loading screens for fast loads; for anything over about 2 seconds show a simple centered spinner, and start showing content as soon as it is usable.

## Printing

Apps on iOS, iPadOS, macOS and visionOS can integrate system print functionality with custom printer or document options when needed. Not supported on tvOS or watchOS.

Best practices:
- Make printing discoverable in standard places: a Print item in the macOS File menu; on iOS and iPadOS a toolbar button opening an action sheet. A macOS toolbar Print button is optional, ideally one people add via toolbar customization.
- Offer printing only when possible: if nothing is printable or no printer is available, dim Print in the macOS File menu and remove it from the iOS or iPadOS action sheet. Custom print buttons should dim or hide.
- Show relevant options (page range, copies, two-sided) through the system view, only if the printer supports them.

macOS:
- App-specific options the system lacks go in a custom print panel category with a unique name (such as your app name). Default categories include Layout, Paper Handling, Media & Quality. Example: Keynote offers presenter notes, slide backgrounds, skipped slides.
- For document-specific page settings, consider a page setup dialog (rarely changed size, orientation, scaling for a given document). Do not reimplement system features like orientation or reverse order printing.
- Make interdependencies between options clear (for example two-sided printing makes printing on transparencies unavailable).
- Separate advanced from frequent options; hide advanced behind a disclosure control labeled Advanced Options.
- Consider live previews of a setting's effect (for example a thumbnail updating as a tone control changes).
- Consider saving modified print settings with the document; at minimum keep them until the document closes.

**For a Windows desktop app:**
- Printing itself is rarely relevant to a streaming app, but the patterns transfer: disable (dim) any action that cannot run right now instead of letting it fail, and show options that depend on each other as clearly linked.
- Hide advanced options behind a disclosure labeled "Advanced options", show a live preview of a setting's effect where possible (overlay or alert previews), and remember last-used options per item.

## Ratings and reviews

People check ratings before downloading. A great experience earns good ratings, but timing the request also matters. Signals for timing: launch count or frequency, features explored, tasks completed. People can always rate in the App Store.

Best practices:
- Ask only after demonstrated engagement, such as finishing a level or a significant task. Never on first launch or during onboarding; early asks lack informed opinions and can draw negative reviews.
- Do not interrupt a task or gameplay; find natural break points.
- Do not pester: allow at least a week or two between requests, and ask again only after further engagement.
- Prefer the system prompt (iOS, iPadOS, macOS). It checks for prior feedback, asks for a rating plus optional written review, can be answered or dismissed with one tap or click, lets people opt out for all apps, and is capped at 3 displays per app in any 365-day period (RequestReviewAction).
- Weigh resetting the summary rating on a new version: it reflects the current version but usually leaves fewer ratings, which can discourage downloads.

No extra platform considerations.

**For a Windows desktop app:**
- Ask for a review, upgrade or feedback only after a clear success (for example after a show where recipes ran, or after the tenth successful recipe run), never on first run and never mid-show while live.
- Space any such prompt at least 1 to 2 weeks apart, cap it (for example 3 per year), dismiss in one click, and offer "don't ask again".

## Searching

People search across the device, inside an app, and inside a document. In-app search normally uses a search field. Personalize with recent searches, suggestions, completions or corrections based on earlier searches. Scoping and filtering (by creation date, size, type) helps; see Scope bars and tokens. iOS, iPadOS and macOS apps can also offer find in window or page. Spotlight searches across all apps and the web when you index content.

Best practices:
- If search matters, give it a primary position (Notes puts it in the bottom toolbar beside key actions; Photos and Apple TV give it a dedicated tab).
- Aim for one searchable location for all app content. For clearly distinct sections, a local search can still help (Music's search filters the current view of songs and albums).
- Always show the current search scope through descriptive placeholder text, a scope bar or a title (Mail always shows which mailbox is searched).
- Provide suggestions: recent searches before typing, predictive suggestions while typing, so people type less.
- Consider privacy before showing search history where others might see it; if shown, let people clear it.

Systemwide search:
- Make content searchable in Spotlight by indexing it with descriptive metadata.
- Define metadata for custom file types with a Spotlight File Importer plug-in (CSImportExtension).
- Use Spotlight for advanced in-app file search (for example a button that starts a Spotlight search from the current selection, showing results or a filtered subset in a custom view).
- Prefer system open and save views; they include built-in system-wide search.
- Provide a Quick Look generator for custom file types so previews show in Spotlight and other apps.

No extra platform considerations.

**For a Windows desktop app:**
- Give Cuetra one obvious global search (for example a Ctrl+K or Ctrl+F field) that finds recipes, steps, triggers, variables and settings, with page-level search acting as a filter on the current list.
- Placeholder text always names the scope ("Search recipes", "Search steps"), and show recent searches and live suggestions.
- Keep search history local, private and clearable, since it may appear on a stream capture.

## Settings

People expect things to just work but want customization. System Settings covers global things (appearance, network, accounts, accessibility, language, region) and on some platforms per-app permissions (location, microphone, camera, notifications, Siri, Search). Apps may add a custom settings area for general options (interface style, game saving). Task-specific options belong inside the task.

Best practices:
- Choose defaults that give the best experience to the most people (for example auto-tune game performance to the device instead of asking).
- Minimize the number of settings; too many make the app feel less approachable and make any one setting hard to find.
- Open settings the expected way: Command-Comma with a keyboard on Apple platforms; Esc in games.
- Do not ask for setup info you can detect (connected controller or accessory, Dark Mode).
- Respect system-wide settings and do not duplicate them (accessibility, scrolling behavior, authentication). Duplicates suggest system settings do not apply and that changing yours affects other apps.

General settings: put general, rarely changed options in the custom settings area, since opening it suspends work. Examples: window configuration, game saving behavior, keyboard mappings, account options.

Task-specific options: prefer letting people adjust them on the screen they affect (show or hide parts of the view, reorder items, filter a list). A separate settings area disconnects them from context, forces a task break, and hides the result until people return. In games, players adjust approach as gameplay, not as settings.

System settings: add only the most rarely changed options to the system Settings app; consider a button that opens it directly from your UI.

macOS:
- The Settings item in the App menu opens your settings window, usually with a toolbar of buttons switching between panes of related settings.
- Include Settings in the App menu. Do not put a settings button in a window toolbar (it steals space from frequent commands). Document-level options go in the File menu.
- Dim the settings window's minimize and maximize buttons: Command-Comma reopens it quickly so it need not stay in the Dock, and the window sizes itself to the current pane.
- Use a noncustomizable, always visible toolbar that always shows the active pane button; a stable settings UI helps people find things.
- Update the window title to the visible pane. With a single pane, title it "App Name Settings".
- Reopen to the most recently viewed pane.

watchOS: apps do not add settings to the system Settings app; put a few essential options at the bottom of the main view or in a More menu.

**For a Windows desktop app:**
- Keep the Settings page small and for rare, global choices; put per-recipe, per-page and list options (filters, sort, show or hide) right on the page they affect.
- Detect what you can (OBS running, connected accounts, Windows light or dark theme, reduced motion, text scaling) and follow Windows accessibility settings instead of adding duplicate toggles.
- Open settings with Ctrl+Comma, keep a stable category list that always highlights the active section, show the section name in the title, and reopen to the last section used.

## Undo and redo

Undo and redo reverse actions and encourage safe exploration. People often undo repeatedly until something changes and may forget what each undo targets, so outcomes must be predictable and results highlighted.

Best practices:
- Help people predict the result. iPhone: the shake alert describes the result and lets people confirm or cancel. Menu items: label with the result, such as "Undo Typing" or "Redo Bold".
- Show the result, especially when it affects off-screen content, so people do not think nothing happened and repeat it. Example: after undoing a paragraph deletion that is off screen, scroll to show the restored paragraph.
- Allow many undos. Do not cap unnecessarily; people expect to undo everything since a logical step like opening or saving a document.
- Consider batch reverts: undo a group of related small changes (incremental adjustments to one property) at once, or revert all changes since opening or saving.
- Provide dedicated undo and redo buttons only when needed. People expect system routes: macOS Edit menu, keyboard shortcuts on Mac or iPad, shake on iPhone. If you add buttons, use the standard symbols and put them in a toolbar.

Platform notes:
- Not supported on tvOS or watchOS; nothing extra for visionOS.
- iOS, iPadOS: do not redefine the standard undo and redo gestures (three-finger swipe, shake). The undo alert title is auto-prefixed with "Undo " or "Redo " (with a trailing space); supply one or two words after it, such as "Undo Name" or "Redo Address Change".
- macOS: put Undo and Redo at the top of the Edit menu and support Command-Z (undo) and Shift-Command-Z (redo).

**For a Windows desktop app:**
- Support Ctrl+Z and Ctrl+Y (and Ctrl+Shift+Z) in every editor, with deep multi-step history since the page or recipe was opened, and coalesce rapid slider or typing changes into one undo step.
- Name the action in undo labels and toasts ("Undo delete step", "Redo rename recipe") and scroll to or highlight what changed when undo affects something not in view.
- Offer a "revert to saved" for a whole recipe as a batch undo.

## Workouts

Workout apps should keep people engaged and track progress. Apple Watch is worn in many workouts; iPhone or iPad may be carried for walking, wheelchair pushing or running; larger or stationary devices (iPad Pro, Mac, Apple TV) are used for live or recorded sessions alone or with others. Build with device activity data and familiar components for metrics.

Best practices:
- watchOS: use workout sessions; the app stays on screen between wrist raises, so show the most cared-about data (elapsed or remaining time, calories, distance) and relevant controls (lap or interval markers).
- Do not distract with irrelevant info (workout lists, other app areas) during a workout. Common watch layout across three screens: left has controls (End, Resume, New, Segment); middle has live metrics (for example elapsed time, active calories, heart rate, average pace, elevation, five lines); right has Now Playing music.
- Use a distinct visual appearance for an active workout so it is recognizable at a glance; real-time updating metrics help, and a unique layout further distinguishes it.
- Make pause, resume and stop easy to find and tap, and give clear feedback when a session starts or stops.
- When sensors are unavailable (water blocking heart rate), explain what is still recorded, using language like the system Workout app (for Pool Swim: GPS is not used, heart rate may fail, but calories, laps and distance are still tracked via the accelerometer; or that you earn the calorie equivalent of a brisk walk when readings are unavailable; or that GPS gives distance only for freestyle).
- Show a summary at the end that confirms completion and shows recorded data; Activity rings can show current progress.
- Discard extremely brief sessions (ending a few seconds after start), automatically or by asking whether to save.
- Legibility in motion: large fonts, high-contrast colors, most important info easiest to read.
- Use Activity rings only for their documented purpose; their colors and meanings match the Activity app.

Platform notes: no extra for iOS, iPadOS or watchOS. Not supported on macOS, tvOS or visionOS.

**For a Windows desktop app:**
- Mostly platform-specific, but the "active session" ideas map to a live show: make a running show or recording state unmistakable at a glance (distinct look plus live-updating values), with large, high-contrast key info readable from a distance.
- Keep start, pause and stop controls obvious with clear start and stop feedback, explain plainly when a data source is unavailable and what still works, and show a short summary when a session ends.
