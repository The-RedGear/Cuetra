# Batch summary

- Machine learning features need a designed answer for being wrong. Plan for mistakes, offer easy corrections that take effect at once and are remembered, explain where a suggestion came from in plain facts, and hide results when confidence is low. Take extra care with proactive suggestions.
- Feedback options should name their consequence ("Suggest less pop music"), not a vague feeling ("Dislike"). Explicit feedback is always optional, it acts right away, and it persists.
- Calibration or setup happens once, early, only when the feature cannot work without it. Give a clear goal, show progress, step in with help when it stalls, confirm success, and let people cancel without blame.
- Ask for sign-in, accounts, identity and personal data only when there is a clear payoff, as late as possible, and only for what you truly need. Say whether each piece of data is required or optional, and never block optional refusals.
- Voice and assistant responses: clear, short, specific, no humor or filler, no app name, must work spoken with no screen, and errors say what actually went wrong ("we're out of chicken noodle soup").
- Screen reader support means labels on every key control, descriptions only for meaningful images, decorative images hidden, logical grouping and reading order, real headings, and announcements when content changes.
- Time-critical flows (checkout, shared sessions) never make people wait on background preparation. Let them pick the option right away and show determinate progress when you have it, indeterminate when you do not.
- Interruptions are reserved for things people must know now. No marketing in assistant replies, change notifications, or status messages.
- Use plain words, not technical ones ("scan the toy", not "scan the NFC tag"). Instruction text is one short, complete, sentence-case sentence that changes for repeat attempts.
- Desktop conventions: every command lives in a menu, every object has a context menu, important actions sit at the top, keyboard navigation and shortcuts are expected, and layouts should use wide windows with multiple columns and inspectors instead of popovers.

## iMessage apps and stickers

- An iMessage app or sticker pack runs inside a Messages conversation, and also inside effects in Messages and FaceTime. It can ship alone or as an extension of an iOS/iPadOS app.
- One primary experience per iMessage app. People are mid-conversation, so the function must be obvious and instant. If you have several unrelated functions or content sets, make separate iMessage apps.
- Good candidates: shareable content from your main app (shopping list, trip plan) or small group decisions (where to eat, which movie).
- Two views: compact (below the transcript, about the height of the keyboard) and expanded (most of the window). Put the most used items in compact; save extras for expanded.
- Text editing generally belongs only in the expanded view, so the keyboard does not cover the app content.
- Stickers: expressive, inclusive, versatile. They must stay legible on any background and when rotated or scaled. Transparency helps them blend with text, photos and other stickers.
- Give every sticker a localized alternative description so VoiceOver can speak it.
- Icon: supply square corners; the system masks rounded corners. Sizes (pixels):
  - Messages and notifications: 148x110 (@2x), 143x100 (@2x), 120x90 (@2x) and 180x135 (@3x), 64x48 (@2x) and 96x72 (@3x), 54x40 (@2x) and 81x60 (@3x)
  - Settings: 58x58 (@2x), 87x87 (@3x)
  - App Store: 1024x1024
- Sticker sizes, all at @3x (system downsamples to @2x and @1x): Small 300x300, Regular 408x408, Large 618x618. Pick one size for the whole pack, never mix. Grid density: small shows about 8 to 12 in three rows, regular 6 (two rows of three), large about 2 per row.
- Max sticker file size 500 KB.
- Formats: PNG (8-bit transparency, no animation), APNG (8-bit transparency, animation), GIF (single-color transparency, animation), JPEG (no transparency, no animation).
- Platforms: iOS and iPadOS only. Not on macOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** Any embedded mini panel (for example a compact Activity or chat side panel) should show the most used actions in its compact state and move editing to an expanded state. Every image-like asset a user picks from (stickers, emotes, alert images) needs a text description for screen readers.

## Live Photos

- A Live Photo stores extra frames and audio from just before and after the shot; pressing it plays the motion.
- Edits and effects must apply to every frame. If you cannot do that, offer converting it to a still photo.
- Keep the Live Photo whole. Do not break it into separate frames or separate audio; every app should present it the same way.
- Sharing: let people preview the full Live Photo before sharing, and always offer sharing as a plain still.
- Show a progress indicator while it downloads and a clear signal when it is playable.
- Where Live Photos are not supported, show the still version; do not fake the experience.
- Distinguish Live Photos from stills with a hint of motion (you must build your own motion effect). If motion is impossible, use the system badge, with or without the "Live" text. Never show a play button that looks like video playback.
- Badge placement: same spot on every photo, usually a corner.
- Platforms: iOS, iPadOS, macOS, tvOS. Not watchOS. visionOS can view but not capture.

**For a Windows desktop app:** Show download or loading progress and a clear "ready" state for media assets (sounds, videos, overlay media). Keep status badges in one consistent corner across all tiles, and never use a control that looks like Play unless it actually plays.

## Mac Catalyst

- Mac Catalyst turns an iPad app into a Mac app. Best candidates already support: drag and drop, keyboard navigation and shortcuts (Mac users expect both), multitasking layouts (groundwork for free window resizing), and multiple scenes (become multiple windows).
- Poor candidates depend on gyroscope, accelerometer, rear camera, HealthKit, ARKit, or are centered on marking up, handwriting or navigation.
- What you get automatically: pointer and keyboard focus, window management, toolbars, rich text with copy/paste and editing context menus, file management, menu bar menus, app settings in the system Settings app. System elements (split view, file browser, activity view, form sheet, contextual actions, color picker) take on a Mac look.
- Idioms:
  - iPad idiom ("Scale Interface to Match iPad"): default; content scales to 77%, so 17pt iPad body text becomes 13pt on Mac. Less detailed text and graphics.
  - Mac idiom: renders at 100%, sharper text and art, more Mac-like controls, better performance and power for graphics-heavy apps. Costs layout work.
- When switching to the Mac idiom: audit and expect to change layout; consider a separate asset catalog for Mac; adjust font sizes (100% can look too big); use text styles, avoid fixed font, view or layout sizes; check images at full size.
- Only use appearance customizations that exist on both iPadOS and macOS controls.
- Go beyond showing the iPad layout in a Mac window.
- Navigation:
  - iPad uses split views (2 or 3 columns: primary sidebar, optional supplementary, content), tab bars (flat, bottom), page controls (dots).
  - Replace a tab bar with a sidebar split view (preferred, also consistent with iPad) or a segmented control (fine for a flat hierarchy).
  - List top-level sections in the View menu so they stay reachable.
  - Offer Next and Previous buttons alongside swipe gestures for paging.
- Input mapping: tap becomes left or right click; touch and hold becomes click and hold; pan becomes click and drag; pinch and rotate map to trackpad pinch and rotate (both touches go to the view under the pointer).
- Make a macOS-style app icon.
- Layout for wide screens: split one column into several, reflow side by side as the window grows (regular width and height size classes), put an inspector next to content instead of a popover.
- Move controls from the main UI into the window toolbar, and also list their commands in menu bar menus.
- Top-down flow: most important actions and content near the top of the window.
- Move buttons off the side and bottom edges; the reachability reason for them does not apply on Mac.
- Menus: Mac users expect every command in the menu bar. Pop-up and pull-down menus convert automatically; context menus convert too. Add more context menus, since Mac users expect one on every object.
- Platforms: iPadOS and macOS only.

**For a Windows desktop app:** Every command should be reachable from a menu or command surface and have a keyboard shortcut, and every object (recipe, step, trigger, connection) should have a right-click context menu with its relevant actions. Use wide windows: multi-column layouts, inspectors beside content rather than popups, primary actions at the top, and Next/Previous buttons wherever a gesture or scroll is the only way to page.

## Machine learning

Planning
- ML features depend on the model as much as on the UI. Model behavior is slow to change, so keep the intended experience in view and be ready to change data and metrics.
- You cannot script fixed reactions for dynamic data; you design how the app interprets data and responds. Patterns split into inputs (feedback, calibration) and outputs (mistakes, corrections, options, confidence, attribution, limitations).

Role of ML: classify each feature on five axes
- Critical vs complementary: does the app still work without it? (Keyboard suggestions are complementary; Face ID is critical.) The more central, the higher the expected accuracy; side features get more forgiveness.
- Private vs public: the more sensitive the data, the worse a wrong result (a bad health warning causes anxiety; a bad music pick is trivial). Sensitive features must prioritize accuracy. Privacy always applies.
- Proactive vs reactive: proactive gives unrequested results (suggested shortcuts); reactive responds to action (typing suggestions). People tolerate less junk from proactive features, so they may need more data.
- Visible vs invisible: visible features let people judge reliability as they pick results; invisible ones (quiet topic suggestions) are hard to judge and hard to get feedback on.
- Dynamic vs static: dynamic models improve as people use them (often with calibration and feedback); static ones improve only with app updates.

Explicit feedback (people answer a specific request)
- Favorites and social reactions are actually implicit feedback, because people do them for their own goals.
- Ask only when necessary; prefer implicit signals.
- Always voluntary.
- Describe each option and its consequence in simple, direct words: "Suggest less pop music", "Suggest more thrillers", "Mute politics for a week". Avoid vague words like "dislike" (unclear consequence, hard to translate).
- Icons can support a label, but never use an icon alone.
- Offer several options, ideally getting progressively more specific.
- Act immediately and persist: hide what they rejected everywhere in the app, and show that you remember.
- Feedback can also tune when and where results appear, not just which.

Implicit feedback (learned from behavior)
- Keep it secure; it can be sensitive.
- Tell people how you get and share their information and give ways to limit it. Cross-app effects can surprise people and look like data sharing.
- Do not let it shrink exploration; reinforcing current behavior helps short term but hurts long term.
- Combine several signals before inferring intent (viewing, sharing and adding a photo to an album does not prove they like it).
- Withhold suggestions based on private or sensitive topics, because devices and accounts are shared.
- Weight recent feedback first; fall back to history when recent data is missing.
- Update predictions at a pace that fits the mental model: typing suggestions instantly, song recommendations not constantly (feels rushed).
- Expect feedback to shift when you change the UI, even a button move.
- Watch for confirmation bias: behavior only shows what the UI lets people see and do.

Calibration (setup info the feature needs, like a face scan)
- Use only if the feature cannot work without it; otherwise learn via feedback.
- Secure the data.
- Explain why you need it: stress what the feature does, not how it works.
- Collect the bare minimum.
- Ask once, early. Exception: calibrating against an object or place (a new baseball field) may repeat.
- Make it quick: get a few key facts and infer the rest; do not ask for things people must look up; do not ask for hard actions.
- Give an explicit goal and show progress toward it.
- If progress stalls, give actionable help immediately; never imply fault; always leave a clear next step.
- Confirm success and point straight to using the feature.
- Cancel at any time with no judgment and no "you canceled" message; they can try again next time.
- Let people edit or delete calibration data, including outside the calibration flow.

Mistakes
- Anticipate them, help people handle them, and learn from them only when learning does not make behavior unpredictable.
- Tools: limitations (set expectations), corrections (succeed anyway), attribution (explain source), confidence (decide presentation), feedback (learn about unknown mistakes).
- Match the remedy to the seriousness (a bad word suggestion vs. a route that makes you miss a flight).
- Make frequent or predictable mistakes easy to fix.
- Keep the feature current with changing tastes and domain trends, ideally with no work from people.
- Fix mistakes without cluttering the UI; a wrong attribution magnifies the original mistake.
- Proactive features need extra care: unrequested errors feel like loss of control.
- Improving one area can degrade another (better at dogs, worse at cats); expect mistakes to shift as models evolve.

Corrections
- Use familiar, easy controls; show the steps the automation took so people can use the same controls to refine or undo (Photos highlights the crop controls it used).
- Show the corrected result instantly and persist it so they never repeat the fix.
- Let people correct their corrections, with the same instant, persistent response.
- If correcting takes more effort than doing the task by hand, people abandon the feature.
- Never lean on corrections to cover low-quality results.
- Learn from corrections only when it will truly improve results.
- Prefer guided corrections (pick from suggested alternatives, like speech-to-text options) over freeform ones (adjust the crop yourself); combining both is fine.

Multiple options
- Contexts: suggested (proactive recommendations), requested (reactive next steps like typing suggestions), corrections.
- Prefer diverse options (Maps offers no-toll, scenic, highway routes).
- Avoid too many; ideally all fit on one screen with no scrolling.
- Most likely option first, using confidence and context (time, location). Consider preselecting the first.
- Make options easy to tell apart with short descriptions that highlight differences; group into scannable categories if there are many.
- Learn from selections when it does not hurt the experience; repeated wrong options erode trust.

Confidence
- Not every model outputs confidence; compute it if useful. First verify confidence actually tracks result quality (check thresholds, compare versions). If unsure, do not show confidence.
- Low-quality results shown prominently erode trust.
- Translate numbers into familiar concepts: "Because you listen to pop music" beats "97% match".
- If attribution does not help, imply confidence by ranking. If you must show it, use semantic categories ("high chance", "low chance").
- Show real numbers only where people expect stats (weather, sports, polls).
- Best: turn confidence into an actionable suggestion ("This is a good time to buy", "Consider waiting for a better price").
- Change presentation by threshold: high confidence shows results directly; lower confidence asks people to confirm first (Photos face grouping).
- Set a confidence floor below which proactive suggestions are not shown at all.

Attribution
- States the basis for a result without explaining the model ("Because you've read mysteries").
- Purposes: change behavior, soften mistakes, build a mental model, grow trust.
- Use it to help people choose among multiple options ("New books by authors you've read").
- Not too specific (feels like surveillance, extra work) and not too general (useless, impersonal).
- Factual and objective; never claim to know feelings or beliefs: "Because you've read nonfiction", not "Because you love nonfiction".
- Avoid percentages and jargon unless the domain is statistical (weather, sports, elections, science).

Limitations
- Two kinds: things done poorly and things not done at all. A mismatch with expectations looks like a bug.
- Set expectations before use (in marketing or in context) for rare but serious limits; use attributions for minor ones.
- Show how to get good results: placeholder text that hints at valid input ("Photos, People, Places..."), live guidance during use (Memoji says "Low light", move closer), and alternatives instead of an empty "no results".
- Explain why a result was poor so the feature does not seem randomly broken.
- Consider telling people when a limitation is removed so they retry things they had learned to avoid.
- Platforms: all, no differences.

**For a Windows desktop app:** For the AI assistant, show attribution in plain facts ("Based on your raid recipe"), gate proactive suggestions behind a confidence floor, and make every suggestion correctable in one step with the fix applied instantly and remembered. Feedback buttons should name their effect ("Stop suggesting this step", "Suggest fewer chat replies") rather than a thumbs down alone. When the assistant cannot do something, say why and what to try instead, and use placeholder text to show the kinds of requests it handles.

## Maps

Best practices
- Make maps interactive (zoom, pan, rotate); non-interactive overlays that block the map break expectations.
- Emphasis styles: default (fully saturated, matches the Maps app, good for few custom elements) or muted (desaturated, lets rich custom content stand out).
- Help people find places: search plus category filters (a mall map with clothing, housewares, electronics, jewelry, toys).
- Mark selected elements clearly with outline and color change.
- Cluster nearby points into one pin showing a count; clusters split as people zoom in.
- Keep the Apple logo and legal link visible (temporary cover is fine). Padding: 7 pt on the sides, 10 pt above and below. They should look fixed to the map, not move with your UI. With a movable bottom card, place them 10 pt above the card's lowest resting position. They are not shown on maps under 200x100 pixels.

Custom information
- Annotations: default is a red marker with white pin; you can retint to your brand and swap the glyph for a string or image. Keep string glyphs to 2 to 3 characters.
- Make custom info about standard map features independently selectable (system features are treated separately from your annotations).
- Overlay levels: above roads (default; below buildings and trees, shows what is beneath) or above labels (hides everything under it; for abstract content or hiding irrelevant areas).
- Ensure contrast between custom controls and the map: thin stroke, light drop shadow, or blend modes on the map.

Place cards (hours, phone, address and more)
- Can appear in the map when a place is selected, including for system points of interest, territories and physical features. Websites can embed a map with a place card for one place.
- Styles: automatic (system picks by map size); callout (popover beside the place, either full or compact; unspecified means automatic callout); caption (just an "Open in Apple Maps" link); sheet.
- Full callout shows as a popover on iPadOS and macOS and as a sheet on iOS.
- Pick a style that fits the map: small map with many pins suggests compact callout.
- Check different devices and window sizes; set a minimum width for full callouts to stop overflow.
- Avoid repeating info your UI already shows; use compact or caption instead.
- Keep the selected location visible; offset the card and point it at the place.
- Place cards outside a map (lists, store locators) must include a map inside the card.
- Signal that a card is available with location cues: place name plus address and a details button, or a map pin icon next to the name.

Indoor maps (malls, stadiums, airports)
- Add detail as zoom increases; large areas (rooms, buildings) at all zooms, small features and labels later.
- Distinguish area types with color plus icons.
- Multi-level venues need a floor picker; use short floor numbers rather than names.
- Show surroundings for orientation; dim and recolor non-interactive surroundings.
- Support routing to nearby transit, parking, and handoff to Apple Maps.
- Limit scrolling beyond the venue; keep part of the indoor map on screen; tune limits per zoom level.
- Match your app's style; do not imitate Apple Maps.

Platforms
- watchOS: maps are static snapshots set at design time with the region chosen at runtime; tapping opens Maps; up to 5 annotations. Fit the whole element on screen with no scrolling, and show the smallest region containing all points.

**For a Windows desktop app:** Patterns carry over to any dense canvas (for example a workshop or flow board): cluster overlapping items into one badge with a count that expands on zoom, add detail progressively as people zoom in, clearly outline and recolor the selected item, and give floating controls a thin stroke or soft shadow so they stand out from busy content. A detail card that opens from a selection should not cover the thing that was selected.

## NFC

- NFC lets devices a few centimeters apart exchange data; iOS apps can read tags on real objects (toys, store signs, inventory).
- In-app reading supports single or multiple objects while the app is active, using a system scanning sheet ("Ready to Scan").
- Do not tell people to touch the object; the phone only needs to be near. Say "scan" and "hold near", not "tap" or "touch".
- Avoid technical terms (NFC, Core NFC, near-field communication, tag). Say "Scan the [object]" and "Hold your iPhone near the [object] to learn more about it."
- Scanning sheet text: one complete sentence, sentence case, ending punctuation, names the object, short to avoid truncation, and changes on repeat scans ("Now hold your iPhone near another [object].").
- Background tag reading: the system watches for tags whenever the screen is lit and shows a notification that hands data to your app. Not available when a scan sheet is open, Wallet or Apple Pay is in use, cameras are in use, in Airplane Mode, or when locked after restart.
- Support both background and in-app scanning; some devices lack background reading.
- Platforms: iOS and iPadOS only.

**For a Windows desktop app:** Use the streamer's words, not protocol names, in instructions (say "Connect your Twitch account", not "Authorize the EventSub WebSocket"). Instruction prompts should be one short complete sentence that updates for the next attempt ("Now press the next button on your Stream Deck").

## Photo editing

- Photo-editing extensions modify photos and videos inside Photos. Edits always save as new files and keep the original.
- Flow: photo in edit mode, tap extension icon, pick from action menu, extension opens modally with a top toolbar; dismissing either saves or cancels.
- Confirm cancel when edits exist: warn that changes will be lost. No confirmation if nothing changed.
- Do not add your own top toolbar; one already exists, and a second wastes space and confuses.
- Let people preview the result before closing.
- Use your app icon as the extension icon so people trust its source.
- Platforms: iOS, iPadOS, macOS. Not tvOS, visionOS, watchOS.

**For a Windows desktop app:** Only ask "Discard changes?" when there are unsaved changes, never on a clean editor. Keep originals safe (save edits as new versions or undoable writes), and let people preview an edit, such as an overlay or alert, before applying it.

## ResearchKit

- ResearchKit offers prebuilt screens and transitions for medical research study apps. (Apple notes the guidance is not legal advice.)
- Onboarding is seen once, so it must be clear, and always in this order: 1 Introduction, 2 Eligibility, 3 Informed consent, 4 Permission to access data.
- Introduction: explain subject and purpose with a call to action; let existing participants log in and resume.
- Eligibility: check as early as possible so ineligible people skip consent; ask only necessary requirements in simple language with easy input.
- Consent: make sure people understand before agreeing; meet App Store and review board requirements. Split long forms into sections (data gathering, data use, benefits, risks, time commitment, how to withdraw), each with a plain overview and an optional Learn More for detail. The full form must be viewable before agreeing.
- Optional quiz to check understanding, mirroring questions asked in person.
- After agreement: confirmation dialog, then signature and contact details; most apps email a PDF copy of the consent.
- Permissions: explain why you need location, Health or other data; never request non-critical data; ask for notification permission if needed.
- Surveys: state the number of questions and estimated time; one question per screen; show progress; keep short (several short surveys beat one long one); question in standard font, explanation slightly smaller; tell people when it is done.
- Active tasks (speaking, finger tapping, walking, memory tests): clear simple instructions, state requirements (time of day, conditions), make completion obvious.
- Profile screen: edit changing data (weight, sleep), reminders of upcoming activities, easy way to leave the study, access to consent and privacy policy.
- Dashboard: encouraging progress (daily, weekly, activity results, comparison to aggregate results). Profile and dashboard reachable at all times.
- Platforms: iOS and iPadOS only.

**For a Windows desktop app:** First-run setup should go in a fixed order, check fit or requirements early, and break long explanations into short sections with an optional "Learn more". Multi-step wizards should say how many steps there are and how long they take, show progress, use one question per step, and clearly mark completion.

## SharePlay

- SharePlay lets people do an app activity together on their own devices in sync, alongside FaceTime or Messages. Activities start from an in-app control, a FaceTime call, or a shared link. People without the app are invited to download it; paid content needs each participant's own access.
- For real-time togetherness. For async collaboration, let people share or save the activity afterward (Freeform board live, then a link).
- Choose shared view (watching, browsing) or role-based views (each game player has their own perspective).
- Work across Apple platforms, settings and communication methods.
- Easy start: a recognizable button with the SharePlay symbol; also the share sheet; in visionOS the Share button next to the window bar.
- Frictionless join: get people straight to the shared content; any sign-in, download or subscribe step goes in a view that dismisses as soon as done. Offer provisional access or Family Sharing for non-subscribers. Defer optional setup (profiles after joining a match).
- Short, clear invitation descriptions (title, short summary, poster), brief enough not to truncate.
- When one person changes things for everyone, show why and who (paused for all; initials beside contributions in Freeform).
- Term usage: noun ("Join SharePlay") or verb in a control ("SharePlay Movie"). No adjectives (not "virtual" or "spatial"), no altered forms (SharePlayed, SharePlays, SharePlaying).

Platforms
- iOS, iPadOS, macOS: support Picture in Picture or a background window for shared video.
- Not watchOS.
- visionOS: standard windows share via screen mirroring by default; adopt SharePlay for volumes and immersive content. Shared context puts content in the same relative spot for everyone; align windows and volumes.
  - Prefer starting from a window (easy Share button); immersive starts need custom UI.
  - Conflicts: if only one person can hold a tool, do not show UI to grab control; people negotiate by voice or gesture. Use a simple predictable rule such as last change wins.
  - Keep views and immersion in sync; when someone goes into a private immersive view, swap their Persona for a contact photo and keep FaceTime Audio running.
  - If an immersion change would interrupt someone mid-task, prompt them to join when ready; others move at once.
  - Comfort and accessibility settings (volume, subtitles) are per person and never affect others.
  - Clear control to leave and rejoin; a windowed version allows multitasking.
  - Personas: Vision Pro remote users may be spatial Personas or contact photos; other devices show 2D video; co-located people see each other via passthrough. Support people without a spatial Persona; offer UI alternatives to facial expressions or gestures.
  - Spatial templates: side-by-side (along a curve facing content, less nonverbal interaction, for watching), surround (circle around central content, for tabletop games, rich verbal and nonverbal), conversational (circle with content at the edge, for being together while the app does something in the background like music).
  - Split complex activities into stages with their own templates; transitions only from a person's explicit action; keep transitions rare and smooth with a fade out and in plus reorientation cues.
  - Custom templates: seats apply only to spatial Personas. Guide co-located people with position markers. Control seat orientation (default faces content center). Up to 5 spatial Personas, so define 5 seats up front and keep seats after people leave; add spectator seats for limited-player activities. Seats at least 1 meter apart (too close swaps Persona for a contact photo). Order seat filling so partial occupancy looks balanced (not strictly left to right). Keep roles (player, spectator, team) independent of seats; reserve a fixed seat only when a role truly needs it (game host).

**For a Windows desktop app:** When one person's action changes shared state (a mod triggers a recipe, a co-streamer edits a scene), show who did what in the Activity entry. Joining or connecting should land people on the useful content right away, with any sign-in in a step that closes itself once done. Personal comfort settings like volume or captions stay per person.

## ShazamKit

- ShazamKit matches audio against the Shazam catalog or a custom catalog. Uses: visuals that match the music genre, captions or sign language synced to audio for accessibility, syncing in-app content with media in learning or retail.
- Microphone access requires a permission request that explains why (example: syncing exercises with a teacher's videos; buttons "Not Now" and "Allow").
- Stop recording as soon as you have the sample; people do not expect the mic to stay on.
- Let people opt in before saving recognized songs to their iCloud library, even though your app is shown as the source.
- Platforms: all.

**For a Windows desktop app:** Any microphone or audio capture (voice commands, transcription for the assistant) should explain why at the permission moment, run only as long as needed, and show clearly when it is live. Ask before writing anything into the user's other accounts or libraries.

## Sign in with Apple

- Lets people sign in or up with their Apple Account, skipping forms, email verification and passwords. If you ask for name and email, people can share a random private relay address that forwards to their real inbox. Supports Face ID, Touch ID, Optic ID, with built-in two-factor. Apple does not profile people with it. Available on all platforms, including non-Apple ones.

Offering it
- Ask for sign-in only for real value; give a short, friendly reason (personalization, more features, sync).
- Delay sign-in as long as possible; let people explore first (a streaming app lets people browse before signing in to watch).
- If an account is required, explain why, have them set up the account first, then offer sign-in methods.
- Support linking an existing account: suggest it when the shared email matches an existing account, or offer it in account settings after a username and password login.
- Commerce: ask for an account only after purchase; offer creation on the order confirmation page; do not re-ask for name and email already given in Apple Pay.
- After sign-in completes, welcome them and let them use the account at once; do not ask for non-required info.
- Show the current sign-in method, for example "Using Sign in with Apple" in account settings.

Collecting data
- Minimize requests; explain why you need extra data and display what you received.
- State clearly whether data is required (legal or contractual: terms acceptance, region, birth date, real-identity laws) or optional (and what benefit it gives).
- Never ask for a password unless they stopped using Sign in with Apple.
- Respect private relay addresses; do not ask for a personal email. For support or retail flows: show the relay address in your app, point to the "Apps using Apple Account" list in the Apple Account settings (under Password & Security), or use other IDs like order or phone number.
- Ask for optional data later, in context (phone number for text updates, social info for playing with friends). Declining must never block features.
- Be transparent: greet them with the name or email they shared; if you do not visibly use data you asked for, people wonder why.

Buttons
- Prominent: no smaller than other sign-in buttons, no scrolling to reach it.
- System buttons give approved look, correct proportions, automatic localization, adjustable corner radius (iOS, macOS, web), and a built-in VoiceOver label.
- Titles: "Sign in with Apple", "Sign up with Apple", "Continue with Apple" (iOS, macOS, tvOS, web); watchOS only "Sign in". Pick one and use it consistently.
- Styles: white (all platforms, for dark backgrounds), white with outline (iOS, macOS, web; for white or light backgrounds; not on dark or saturated), black (all platforms; for light backgrounds; never on dark). watchOS "black" is the system dark gray to contrast with the pure black watch background.
- Corner radius adjustable from square to capsule to match your buttons.
- Minimum size: 140 pt wide (140 px @1x, 280 px @2x), 30 pt tall (30 px @1x, 60 px @2x), margin at least 1/10 of the button height. Titles vary in length by locale.

Custom buttons
- Allowed for alignment with other providers, logo-only buttons, or matching font, bezel, background. Must be instantly recognizable; App Review checks them.
- Use only Apple's downloadable logo artwork (PNG, SVG, PDF; black and white; with built-in padding). Never draw your own logo, never use the logo itself as a button, match logo file height to button height, do not crop, do not add vertical padding.
- Must keep: approved titles only; shape (logo plus text is always rectangular; logo-only can be circle or rectangle); logo and title both black or both white.
- May change: title font, weight, size; all caps; background (still black or white overall, subtle texture or gradient OK); corner radius; bezel stroke and shadow.
- Logo plus text: vector SVG/PDF at any height; PNG only at 44 pt height (iOS default and recommended). Logos come in small, medium, large. Title font size is 43% of button height (height is 233% of font size, rounded); examples: 44 pt button with 19 pt font, 56 pt button with 24 pt font. Keep the default capitalization (first word and "Apple" capitalized) unless the whole UI is all caps. Vertically center the title, then add the logo at full button height. Inset the logo to align with other providers if needed. Right margin after title at least 8% of button width. Same 140 x 30 pt minimum and 1/10 height margin.
- Logo-only: SVG/PDF at any size; PNG only at 44x44 pt. Always 1:1; do not add horizontal padding; use a mask for circle or rounded shapes; never crop the padding. Margin at least 1/10 of button height.
- Platforms: all.

**For a Windows desktop app:** Let streamers explore Cuetra before asking them to connect or sign in, ask for each account connection only when a feature needs it with a one-line reason, and show which account and method is connected in settings. Mark every requested field as required or optional, and never block features when optional data is declined. Third-party sign-in buttons should be equal in size and prominence and follow each provider's brand rules.

## Siri

- Siri finds info and performs quick actions by voice, from the Dynamic Island, or in the Siri app. Siri AI (Apple Intelligence) understands natural language and context, can act on what is on screen, chain follow-ups ("Add this photo to my Landscapes album", then "And email it to Josh"), and reach deep features faster than menus ("Make this black and white").
- Apps expose actions (intents) and content (entities) through App Intents, which also feed Spotlight and Shortcuts. App schemas are preset templates in common domains (email, music, photos) that unlock built-in natural language handling.
- Context: annotate on-screen views with entities so Siri knows what "this" refers to; donate entities to the on-device Spotlight index; donate actions people take so Siri can predict and suggest them later.

Best practices
- Find your most popular actions and the contexts they happen in (hands-free, specific device) to prioritize what to expose.
- Use the terms people recognize (track vs song vs podcast).
- Share relevant content, not everything: recent searches, favorites, bookmarks, wishlist. Email or messaging may justify the whole catalog.
- No ads, marketing or upsells in Siri content.
- Only write custom responses if the built-in ones fall short.
- Use App Shortcuts for functions outside the schema domains. Optional intent properties can enrich responses (for example a playback control snippet), but may not appear in non-visual contexts.

Response writing
- Clear and descriptive about what will happen. Customize follow-up questions: "Which soup?" beats "Which one?"
- As short as possible; people hear repeats during follow-ups and errors. Drop details the conversation already covers. No filler, no jokes.
- Work both spoken and on screen; the voice version must stand alone with nothing essential left to visuals.
- Inclusive: avoid unneeded pronouns ("Who should I send it to?" not "What's his or her name?").
- Long option lists: ask an open-ended narrowing question instead of reading them all ("What kind of shoes are you interested in?").
- Device-independent wording; requests can start on one device and finish on another.
- Leave out your app name; the system already attributes it.
- No offensive language; respect parental controls; remember others may hear spoken replies.
- Specific errors: "Sorry, we're out of chicken noodle soup" beats "Sorry, we can't complete your order."

Editorial
- Call Siri "Siri", never she, him or her.
- Never impersonate Siri, copy its functions, or sound like Apple. Do not use reserved phrases like "Call 911" or "Hey Siri".
- When localizing "Hey Siri", translate only "Hey"; Siri is never translated. Examples: Dis Siri (French), Oye Siri (Spanish), Ehi Siri (Italian), Hej Siri (Danish, Swedish), Hei Siri (Finnish, Norwegian), Hé Siri (Dutch), E aí Siri (Brazilian Portuguese), Hai Siri (Malay), Hey Siri (English, German, Japanese, Turkish), plus Arabic, Korean, Russian, Thai and Chinese forms.

**For a Windows desktop app:** Write AI assistant replies that are short, specific and free of jokes or filler, state exactly what will happen or what went wrong ("No recipe named Raid Alert", not "Something went wrong"), and use specific follow-up questions ("Which scene?"). Expose the app's actions and the current on-screen context to the assistant so "this recipe" or "this step" resolves correctly, and surface the actions people use most. Never put upsells or Premium pitches inside assistant answers.

## Tap to Pay on iPhone

- Merchants accept contactless payments on iPhone with no extra hardware. Requires a supported payment service provider (PSP), an entitlement, and ProximityReader APIs (directly or via the PSP SDK, which may supply its own UI). Works alongside existing hardware.

Enabling
- Merchants must accept terms before device configuration; check status and show the acceptance flow only when needed.
- Get terms accepted before any customer-facing flow, for example from in-app messages or onboarding ("Enable Tap to Pay on iPhone", "Try a test transaction").
- Only admin users see the terms. Non-admins get a message that admin access is needed. Enterprise setups can accept via web or another app on any device.
- If the PSP requires a newer iOS, prompt to update first, then present terms.

Educating
- Provide a tutorial covering supported payment types and how to accept each. Offer it via Learn More, automatically after terms acceptance, automatically for new users, and in a consistent spot like help or settings.
- Use Apple's approved marketing assets or the ProximityReaderDiscovery API (kept current and localized by Apple).
- A custom tutorial must show: starting checkout for each payment type, positioning the customer's card or wallet, PIN entry including accessibility mode. End with a chance to accept terms if not yet done.

Checkout (time-sensitive)
- Prepare to offer other payment methods, handle checkout before the feature is enabled, allow checkout while configuration runs, and show pre-payment actions that affect the total.
- Always show the Tap to Pay option, enabled or not; tapping it shows terms if needed, then opens the payment screen after configuration.
- Avoid waits: configure at app launch and again every time the app returns to the foreground.
- Option stays selectable during background configuration; show progress after selection. Usually indeterminate, but determinate when the API reports progress ("Preparing Tap to Pay on iPhone").
- With multiple payment methods, keep the button visible without scrolling. If it is the only method, open it automatically at checkout.
- Help set up Tap to Pay and hardware readers together; let merchants switch methods inside checkout without visiting settings.
- Label: "Tap to Pay on iPhone", or "Tap to Pay" if space is tight. If it is the only method, existing Charge or Checkout buttons may launch it. Icon (when buttons have icons): SF Symbols wave.3.right.circle or wave.3.right.circle.fill. Never the Apple logo. Use this label only for payments.
- Button color and shape can match your app.
- Finalize the amount (tips and similar) before opening the payment screen; show the final total there. Pre-payment choices (payment type) go after the button tap and before the payment screen.

Results
- After a successful tap (and PIN, if needed) the system shows a checkmark and hands encrypted data to your app for the PSP; failures show an error screen. Your app shows results or alternatives.
- Start processing immediately (you can get the result before the checkmark animation ends).
- Authorization can take several seconds; show an "Authorizing" progress indicator after the system animation finishes for a smooth handoff.
- Clearly show declined or approved (green check, red X). Declines come from insufficient funds, suspected fraud, wrong PIN. Offer digital receipts (QR code, text message).
- If the tap cannot complete (unreadable card, unsupported network, amount limit, no online PIN), offer: alternate payment such as cash, another method like hardware or a payment link, or retry with another card.
- Regional cases (Strong Customer Authentication may request a PIN after the tap; Offline PIN markets may need PIN fallback) go through your PSP.
- Errors the merchant must fix: describe the problem and recommend a fix (outdated iOS: suggest updating).
- Easy path to help: in-app or web help content and a contact-support action.

Other interactions
- Reading a card with no amount (look up, store card, verify, refund): use generic labels like "Look Up", "Store Card", "Verify", "Refund", never "Tap to Pay".
- Loyalty card transactions on their own need a separate, clearly labeled button ("Loyalty Card"), without payment terms in the label ("Tap to Pay on iPhone - Loyalty" is wrong).
- Platforms: iOS only.

**For a Windows desktop app:** For live-show actions, prepare connections in the background at startup and on resume, and let the streamer pick an action immediately while showing progress (determinate when known) instead of greying it out. When something fails, show a plain cause, a recommended fix, and alternate paths, plus a clear route to help or Report a Problem. Give buttons for different intents distinct labels so a streamer cannot hit the wrong one under pressure.

## VoiceOver

- VoiceOver is the Apple screen reader for blind and low-vision people; also works in Unity games via Apple's plug-ins.

Descriptions
- Give every key element an alternative label (not visible on screen). System controls have generic labels; replace them with labels that say what your control does. Label all custom elements. Keep labels current as UI and content change.
- Describe meaningful images, but only the information the image itself carries (nearby captions are read separately).
- Charts and infographics: a concise description of what it shows; make any interactive exploration available to VoiceOver too.
- Hide purely decorative images from VoiceOver to save time and reduce load.

Navigation
- Every page gets a unique, short title describing its content and purpose (the first thing announced). Use accurate section headings to convey hierarchy.
- Expose groupings, order and links that are only visual (proximity, alignment). VoiceOver reads in the locale's reading order (top to bottom, left to right in US English); without grouping it reads all images then all captions, with grouping each image with its caption.
- Announce visible content or layout changes so people's mental map stays accurate.
- Support the rotor: identify headings, links and other content types so people can jump between them; the rotor also opens the braille keyboard.

Platforms
- visionOS: with VoiceOver on, apps with custom gestures receive no hand input by default, so people can explore by voice. Direct Gesture mode lets apps take hand input directly, disabling standard VoiceOver gestures. Do not rely on custom gestures being available.

**For a Windows desktop app:** Set AutomationProperties.Name (and HelpText where useful) on every icon button, tile and custom control with a label that says what it does, hide decorative icons from the automation tree, and give each page a unique title and real headings. Group each item with its caption or status in the automation tree, and raise live-region or automation notifications when content changes, such as a new Activity entry or a recipe toggling.

## Wallet

- Wallet stores payment cards, IDs, transit cards, tickets, keys and more on iPhone and Apple Watch. Apps can add custom passes, verify identity, and show order receipts and tracking.

Passes
- Offer to add new passes with one tap when an action creates one (ticket purchase, rewards signup). For frequent predictable actions (flight check-in), add in the background after one-time permission; Wallet notifies each time. Offer a custom preview view with an Add to Apple Wallet button if people want to review first.
- Passes created elsewhere (website, other device): suggest adding next time the app opens. If declined, do not ask again.
- Add related passes as a group (multi-leg flights, event ticket sets).
- Show an Add to Apple Wallet button wherever pass info appears, for people who declined or removed it. Email and web badge exist.
- Link from your app to the pass in Wallet, labeled like "View in Wallet".
- Set expiration date, relevant date and voided state correctly; Wallet hides expired passes (with a way to revisit).
- Always get permission before deleting passes (setting for manual vs automatic removal, or an alert).
- Give relevance info (time, place) so the pass shows on the Lock Screen when needed (gym card on arrival); event tickets can start a Live Activity.
- Keep passes current (gate changes, delays).
- Change messages interrupt, so send them only for time-critical changes (gate change yes, support phone number no). Never for marketing. Available per field.

Pass anatomy
- Pass fields define content and layout; semantic tags describe content to the system (enables surfacing and featured actions like directions or event guides). Semantic tags are required for poster event tickets and semantic boarding passes (automatic layout); still include pass fields for older iOS.
- Supplemental info can go in sheets linked from the front; the back holds rarely needed info like legal text.
- Field areas: logo and logo text (visible when collapsed), header (critical, visible when collapsed), primary (most important), secondary and auxiliary (useful, less critical), footer (supplemental, such as "Family" or "Annual"), back (details).

Designing passes
- Clean and simple, at home in Wallet; do not copy the physical card. Pass Designer (Mac) builds boarding passes, coupons, event tickets, store cards, generic and poster generic passes from templates.
- Must work on every device; Apple Watch shows less. Do not put essentials in elements that may not show; do not pad images (watchOS crops white space).
- Uncluttered front: essentials (event date, balance) in the header; quick-access info on the front; rarely needed info in the info sheet.
- Instantly identifiable: brand colors, images, icons, full-art backgrounds.
- Enough text contrast on solid colors and on images.
- Device-neutral language ("Slide to view" fails on Watch).

Pass styles
- Boarding: flights, train, bus, boat, transit; one trip each. Semantic tags for airline, pass fields for others.
- Coupon: offers and discounts.
- Event ticket: one event or a season; supports full-art (poster) background; non-poster uses fields, background image and thumbnail.
- Store card: loyalty, discount, points, gift cards; show balance if any.
- Poster generic: full background image, its own field layout, for anything not fitting other styles.
- Generic: gym card, coat-check ticket and similar.

Pass images (PNG at @2x and @3x)
- Images are for visuals only; embedded text is inaccessible and may not show. Use fields and tags for text; add barcodes via Pass Designer or API, not baked into images.
- Keep files small (passes arrive by email and web).
- Provide a pass icon (used on Lock Screen, Mail, Wallet); app icon is fine.
- Logo (logo.png): non-semantic airline, other boarding, coupons, non-poster events, generic, store cards. Width 50 to 160 pt, height 50 pt. Usually a horizontal text logo. No inner drop shadows.
- Primary logo (primaryLogo.png): semantic passes only (airline boarding, poster event, poster generic). Width 30 to 126 pt, height 30 pt.
- Secondary logo (secondaryLogo.png): poster event ticket, bottom trailing corner, issuer or organizer. Width 12 to 135 pt, height 12 pt.
- Icon (icon.png): all styles, square 38 x 38 pt; system rounds corners.
- Strip (strip.png): coupon and store card, 375 x 144 pt. Text may overlay it: keep areas behind text clean, put key visuals toward the bottom or trailing edge, no embedded text.
- Thumbnail (thumbnail.png): event ticket and generic; square artwork with rounded corners, transparent PNG; width 60 to 90 pt, height 90 pt.
- Background, non-poster (background.png): event tickets, 343 x 503 pt.
- Background, poster (artwork.png): poster event and poster generic, 358 x 448 pt. Keep content in the safe area; a material strip covers the bottom; plan around the barcode.
- Footer (footer.png): airline boarding only, 268 x 15 pt.

Order tracking
- Wallet shows orders placed in your app or site and updates on status changes; iOS 17+ supports starting tracking from your app or site. Dashboard of active and completed orders with details.
- Supply as much order data as matches your process (descriptions, status, contacts, shipping and pickup details, ETAs, addresses, tracking numbers, pickup instructions).
- Make adding easy: auto-add after Apple Pay; "Track with Apple Wallet" button on confirmation, status and tracking pages or emails. Re-adding opens the existing order.
- Show order info immediately after purchase, even if pending; use a status like "Check back later for full order details."
- Provide fulfillment info as soon as known and keep status current; statuses include Order Placed, Processing, Ready for Pickup, Picked Up, Out for Delivery, Delivered, Issue, Canceled.
- Logo: 300 x 300 pixels, PNG or JPEG, nontransparent background.
- Product images: 300 x 300 pixels, PNG or JPEG, plain depiction on a solid nontransparent background (no busy lifestyle shots).
- Brief text (may truncate); clear, approachable, localized; price must match what the customer confirmed.
- Link to an order management area via universal link (works without the app).
- Describe each line item (price, name, image) so people can verify the order; fulfillments list only their own items; PDF receipts can attach to transactions.
- Supply a prioritized list of your apps; the system links the highest installed one, or the first if none are installed.
- Avoid duplicate notifications (suppress Wallet notifications if your app is installed).
- Multiple contact methods: website link required; optionally Messages for Business, phone, email, support page. Shown as a Contact menu.
- Tracking: each fulfillment is shipping or pickup; give ETA plus a direct carrier tracking link (not just a number), a scannable pickup barcode in Wallet, and clear pickup or receiving instructions.
- Keep the fulfillment screen focused on tracking; promotions come second.
- Carrier name in `carrier` if known, otherwise the default "Track Shipment". Use detailed statuses (`onTheWay`, `outForDelivery`, `delivered`) when known, `shipped` when not. Include a tracking link when available.
- Status messages: approachable, accurate, tied to the status, in brand voice. For Issue or Canceled, be direct: why and what to do.

Identity verification
- iOS 16+: an ID in Wallet can verify identity inside an app or App Clip without leaving context. Apple does not create or see the ID; apps get encrypted data.
- Verify with Wallet button opens a sheet describing the request with share or cancel.
- Show it only when the device supports it; have a fallback verification method.
- Ask only at the exact moment it is needed (during the transaction that needs it, not at account creation).
- Purpose string: brief, complete, direct, specific sentence, sentence case, active voice, ending period. Examples: federal law requires identity verification to prevent fraud; state law requires checking driving privileges.
- Ask only for needed data: request "at least age X", not birth date.
- State whether and how long you keep the data (a period, indefinitely, or only during verification); the sheet shows it.
- Button types: Verify Age with Apple Wallet (transaction completes after age check, such as a car lease), Verify Identity with Apple Wallet (completes after identity check, such as car rental), Continue with Apple Wallet (one step among others needing extra info such as a Social Security number), Verify with Apple Wallet (completes the flow but other labels do not fit, such as a government service signup). All have a multiline variant for tight spaces. Always white text on black; outlined variant for dark backgrounds; adjustable corner radius.

Platforms
- Not tvOS. watchOS: passes in a scrolling card carousel; added even without a watch app. Tap for a scrolling details screen. Layout rows: logo plus essential field, primary field, secondary and auxiliary fields; overflow goes to details. watchOS crops strip images to the card ratio and may crop white space. Per style: boarding (logo plus time, origin and destination, passenger and seat), coupon (logo plus expiry, strip, third row unused), store (logo, strip, member name and number), event (logo plus start date, event info, attendee and seat), generic (logo plus expiry, strip, name and number).

**For a Windows desktop app:** Interrupt only for time-critical changes (a connection dropped mid-show, not a cosmetic update), and never send marketing through status or notification channels. Ask before deleting user items, and if a suggestion is declined (for example "add this recipe to your library"), do not ask again. Status messages for problems should say why and what to do next, and the collapsed or compact view of any card should carry its single most important fact.
