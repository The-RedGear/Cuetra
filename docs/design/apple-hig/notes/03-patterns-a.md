# Apple HIG study notes 03: Patterns, part A

Source: Apple Human Interface Guidelines, Patterns section (overview plus the first 12 pattern pages). Paraphrased study digest, not a copy.

# Batch summary

- Match the weight of feedback to the weight of the news. Passive status sits inline near the thing it describes, alerts are for critical and actionable problems only, and a warning appears only when data loss is both unexpected and permanent.
- Success is assumed, failure must be explained. Confirm completion only for significant tasks, and when something cannot be done, say why and how to fix it.
- Never make people wait on a blank screen. Show something immediately (placeholder, skeleton, the previous state), load in the background, keep the rest of the app usable, and use determinate progress when the duration is known.
- Restore state on relaunch: windows in the same position and size, scroll positions, the last selected item. People should land exactly where they left off.
- Work is preserved by default. Autosave periodically, on close, and on switching away. Make explicit Save unnecessary, and if it is necessary, show clearly that changes are unsaved.
- Reduce typing. Pull data from the system, prefill sensible defaults, prefer pickers and menus to free text, accept paste and drag, validate as people type, and disable Continue until required data is present.
- Drag and drop should work wherever people try it, always have a menu or keyboard alternative, give continuous feedback (drag image after about 3 points of movement, highlight only valid targets, a count badge for multiple items), and be undoable.
- Be honest about urgency and permission. Notifications get an accurate interruption level, marketing needs explicit opt-in and never uses an urgent level, and accounts are asked for as late as possible with a clear path to delete them.
- Live content must look live and start fast: one click or zero to start, a visible "live" marker, instant feedback on switching, and consistent ordering of secondary actions.
- Keep charts simple and consistent. Use familiar chart types, add a plain-language headline, reveal detail on demand, and keep the same colors and style when the same data appears in several charts.

## Patterns

- The Patterns section is an index of guidance for common user tasks and experiences, as opposed to individual components.
- Full list of pattern topics (25): Charting data, Collaboration and sharing, Drag and drop, Entering data, Feedback, File management, Going full screen, Launching, Live-viewing apps, Loading, Managing accounts, Managing notifications, Modality, Multitasking, Offering help, Onboarding, Playing audio, Playing haptics, Playing video, Printing, Ratings and reviews, Searching, Settings, Undo and redo, Workouts.
- This batch covers the first 12 topics. Modality through Workouts are covered in other notes files.

**For a Windows desktop app:**
- Treat these patterns as cross-cutting behaviors (feedback, loading, saving, drag and drop) that every page of the app should handle the same way, rather than as per-page decisions.

## Charting data

Purpose: a chart turns complex information into something people can grasp without reading a lot of text, and can carry some of the product's personality.

When to chart:
- Good uses: spotting trends over historical or predicted values, showing the current state of a process or quantity that changes over time, comparing categories or the same item at different times.
- If people only need the raw values and not insight about them, use a scrollable, searchable, sortable list or table instead of a chart.
- Use a chart when there is a key point to highlight. Charts draw the eye, so make sure that attention pays off with a clear message.

Keep it simple:
- Do not cram data in. Overloaded charts hide the relationships you want to show.
- Reveal more gradually: let people pick a level of detail or a subset. For interactive charts, consider a progression of versions, each with more capability than the last, so people learn step by step.
- Every chart must be accessible: accessibility labels describing values and parts of the chart, plus accessible elements so assistive tech users can interact with it. A visible text summary helps but never replaces those labels.

Designing effective charts:
- Prefer common types (bar, line) that people already know how to read.
- If the chart is novel, teach it. Example: Activity rings animate one ring at a time on first pairing to show which metric each ring maps to.
- Look at the data at three levels: macro (totals, averages), mid (useful subsets), individual points (call out specific values). Surfacing all three invites exploration.
- Add descriptive text: title, subtitle, annotations, and a short headline that states the takeaway (Weather's "chance of light rain in the next hour" style summary above the hourly chart).
- Size follows purpose: large enough for labels, annotations, and the interactions you support (changing scope, exploring). Small charts are fine for glanceable info or as a preview that opens a bigger version.
- Consistency across charts with a similar purpose: same type and style, so learning one teaches the others. Change type or style only to signal a real difference.
- Continuity for one dataset shown several ways: same chart type, colors, annotations, layout, and wording, so the small summary chart and its expanded view clearly belong together (Health Trends example).

Platform notes: no extra guidance for any platform, macOS included.

**For a Windows desktop app:**
- For stream stats (viewers, chat rate, recipe runs), lead each chart with a one-line plain-language headline ("Chat was busiest at 9 pm") and keep the chart itself to one simple bar or line.
- Use one consistent chart style and color mapping across the app, so the mini chart on a dashboard card and the full chart on its detail page look like the same data.
- If people just need to look up values (an Activity log), use a sortable, searchable table, not a chart.

## Collaboration and sharing

Context: Apple routes sharing through the system share sheet and Messages, and a Collaboration button that appears once content is shared. Works with CloudKit, iCloud Drive, or a custom backend (custom backends need universal links). SharePlay covers live shared activities.

Best practices:
- Put the Share button somewhere obvious and convenient, typically the toolbar. Since iOS 16, iPadOS 16, and macOS 13 the share sheet or sharing popover includes choosing the sharing method and setting permissions.
- Customize the share sheet only to expose the sharing types you support, for example "send a copy" alongside "collaborate". For custom collaboration, include the file or a plain text version of it so "send copy" works.
- Summarize permissions in a short phrase, such as "Only invited people can edit" or "Everyone can make changes". The system shows this phrase on a button that opens the detailed options.
- Keep the detailed sharing options few and grouped: who can access, edit versus read only, whether collaborators can invite others. Minimal custom choices.
- As soon as collaboration starts, show the Collaboration button prominently, next to the Share button. It reminds people the content is shared and shows who is involved.
- The collaboration popover has 3 sections: top lists collaborators with Messages and FaceTime buttons, middle holds your custom items, bottom has the manage button. Add custom items only if essential (Notes shows a summary of recent updates and a link to more activity).
- The manage button defaults to "Manage Shared File"; you may retitle it if that fits better. CloudKit gives you a management view for free, otherwise build your own for changing settings and adding or removing people.
- Consider posting collaboration events into Messages (content changed, membership changed, someone mentioned), each with a link that opens the relevant view.

Platform notes:
- iOS, iPadOS, macOS: nothing extra. Not available on tvOS.
- visionOS: the current window is streamed to collaborators by default in the Shared Space; if someone moves to a Full Space, the stream pauses for others until they come back.
- watchOS: use the SwiftUI share link to show the system share sheet.

**For a Windows desktop app:**
- When sharing a recipe, theme, or overlay pack, describe access in one short phrase ("Anyone with the file can import this") rather than a wall of options.
- Put Share or Export in a predictable toolbar spot on each shareable item, and once something is shared (a linked mod or co-host), show a persistent indicator of who else is involved.

## Drag and drop

Concepts:
- The source is where content is picked up, the destination is where it lands. They can be in the same container, different containers in the same app, or different apps.
- Move versus copy: after a move the content exists only at the destination, after a copy it exists in both. Default rule: same container moves, different container copies, between apps always copies.
- Input methods differ: pinch and hold in visionOS (including depth); touch, pointer, and Full Keyboard Access on iOS and iPadOS; Universal Control between Mac and iPad; on Mac a pointing device, Full Keyboard Access, VoiceOver, or a touch display.

Best practices:
- Support drag and drop broadly. People try it everywhere. System text fields and text views support it automatically.
- Always offer another way to do the same thing, such as menu commands for copy and move, and expose sources and drop targets to assistive technology.
- Choose move or copy deliberately. Follow the defaults unless there is a strong reason, and pick whichever is least likely to frustrate or lose data.
- Support dragging several items at once where it makes sense. macOS also allows gathering items from several apps into one drag. iPadOS lets people add items to a drag that is already in progress.
- Make drops undoable. If an operation cannot be undone, ask for confirmation first (Finder confirms dropping into a write-only folder, since the person cannot get the item back out). Where undo is impossible, consider a way to reverse the effect afterward (Photos lets people cancel sharing after dropping into a shared stream).
- Offer dragged content in several representations, ordered best to worst fidelity, so the destination takes the best it supports. Example order: PDF vector, then lossless PNG with transparency, then lossy JPEG. A rich native object (a chart) followed by a flat image of it.
- Consider spring loading: hovering dragged content over a button or segmented control activates it (Calendar: drag an event over Day, Week, Month, Year). On Mac with a Magic Trackpad this is a force click while holding the item; on iPad it is hovering.

Feedback during the drag:
- Show a drag image once the pointer has moved about 3 points. Make it a translucent version of the content so it differs from the original and lets people see targets underneath. Keep it until the drop.
- Optionally reshape the drag image to preview the result (a photo grows to the size it will take in the document). Drag flocking groups multiple items visually and ungroups on drop. Do not make the image change constantly or drastically.
- Show whether a target accepts the content: an insertion point or a highlighted container only when the drop is valid; nothing, or an explicit not-allowed symbol (circle with a slash), when it is not. Show the highlight only while hovering the target and remove it when the drag leaves. With many possible targets, highlight one at a time.
- On an invalid or failed drop, give visual feedback: animate the item back to its source if visible, or scale it up and fade it out as if it evaporated.

Accepting drops:
- Auto scroll a long scrolling destination while the drag is over it; stop when the drag leaves the container.
- Take the richest representation you can use (native chart object if supported, otherwise the image).
- Extract only the relevant part (dragging a contact into a mail recipient field keeps only name and email, not street address).
- With a hardware keyboard, check Option at drop time: holding Option forces a copy within the same container; releasing it before the drop reverts to a move.
- If the transfer takes time, show progress, and in lists, tables, and collections put a placeholder at the drop location so people know where the item will appear.
- If a drop starts a task (dropping onto Print), show that it started and report progress.
- Dropped text keeps its styling when both sides support the same styles; otherwise it adopts the destination's style.
- Selection after a drop: the dropped content stays selected at the destination so people can act on it. Same-container move: it disappears from the old spot. Same-container copy: deselect the original. Different container: deselect in the source.

Platform notes:
- Not supported on tvOS or watchOS.
- iOS, iPadOS: allow several simultaneous drag activities; people can keep adding items to an in-progress drag (with flocking feedback) and you must accept multiple simultaneous drops.
- macOS (desktop specific):
  - Consider allowing drags out to the Finder, producing a file your app can reopen (Calendar exports an event as an .ics file). Text can become a clipping, a temporary container in the Finder; clippings are unrelated to the Clipboard.
  - Allow dragging a background selection from an inactive window without activating that window first. Background selections look different from active ones.
  - Allow dragging an unselected item out of an inactive window without disturbing that window's existing selection.
  - Consider a count badge (small filled oval with a number) on multi-item drags; update the number if the target only accepts some of the items.
  - Change the pointer to signal the outcome: copy, drag link, disappearing item, operation not allowed.
  - Let people select and drag in one motion; no pause should be needed between selecting a single item and dragging it.
- visionOS: when content is dropped into empty space, launch your app to handle it if possible (a URL opens Safari, previewable content opens Quick Look).

**For a Windows desktop app:**
- Every drag action (reordering recipe steps, dropping a file onto a sound or media step, moving recipes between groups) needs a menu or keyboard equivalent and must be undoable.
- Give continuous drag feedback: a translucent ghost after a small movement threshold, an insertion line or highlight only over valid targets, a "not allowed" cursor elsewhere, a count badge when dragging several items, and a snap-back animation on an invalid drop.
- Keep the dropped item selected at its new spot, and accept files dragged in from Explorer (audio, images, recipe files), taking only the relevant data.

## Entering data

Goal: make it easy to give information and hard to make mistakes. Two levers: gather as much as possible in advance, and support every input method.

Best practices:
- Get it from the system when you can: settings, or with permission, location or calendar. Do not ask for what you can look up.
- Be clear about what you need: a placeholder showing the format (like a sample email address) or a label ("Email"). Prefill reasonable defaults to cut decisions and speed entry.
- Use a secure field for sensitive data; it masks each character with a small filled dot. tvOS can also mask digit entry. visionOS shows secure input only to the wearer and blurs it when mirroring with AirPlay.
- Never prefill a password field. Ask for it, or use biometrics or the keychain.
- Prefer choices over typing: pickers, menus, and other selectors are faster than typing, even with a keyboard available.
- Accept drag and drop and paste as input wherever possible.
- Validate as people go. Check each value as soon as it is entered and flag problems immediately rather than after a long form is submitted. For numbers, use a formatter that only accepts digits and can present decimals, percentages, or currency consistently.
- Make required data obvious: for example, keep Next or Continue disabled until the required fields are filled.

Platform notes:
- iOS, iPadOS, tvOS, visionOS, watchOS: nothing extra.
- macOS (desktop specific): use an expansion tooltip to show the full text of a field whose contents are clipped or truncated. It behaves like a normal tooltip, appearing when the pointer rests on the field. This also applies to iOS and iPadOS apps running on a Mac.

**For a Windows desktop app:**
- In step settings, prefer dropdowns and pickers (scenes, sources, rewards, variables) over free typing, prefill sensible defaults, and validate each field inline the moment it changes, naming the problem next to the field.
- Keep Save or Continue disabled with a short reason until required fields are filled, use masked fields for tokens and never prefill them, and show the full value in a tooltip when a field truncates it.

## Feedback

Feedback tells people what is happening, what they can do next, what an action did, and how to avoid mistakes. It covers: current status, success or failure of important actions, warnings about harmful actions, and chances to fix a problem.

Core principle: match the delivery to the significance. Status is passive and available on demand; a possible data loss warning must interrupt.

Best practices:
- Make all feedback accessible by using several channels at once: color, text, sound, haptics. That way it reaches people who muted the device, looked away, or use a screen reader.
- Integrate status into the interface near what it describes, so people do not need to act or change context to see it (Mail shows last update time and unread count in the mailbox toolbar).
- Alerts are for critical, ideally actionable information. They interrupt by design, so match importance to interruption. Overused alerts lose their power.
- Warn only when an action could cause data loss that is unexpected and irreversible. Do not warn when loss is the expected result (Finder does not warn every time you move a file to the Trash).
- Confirm completion only for significant actions (a successful payment). Since people expect success, they mainly need to hear about failures.
- When a command cannot be performed, say so and explain why (Maps explains it cannot route from a place to the same place).

Platform notes:
- iOS, iPadOS, macOS, tvOS, visionOS: nothing extra.
- watchOS: avoid indeterminate progress (spinners), which make people think they must keep watching. Instead, tell them they will get a notification when it finishes.

**For a Windows desktop app:**
- Show connection and recipe status inline (a status dot and last event time on each connection, a run count on each recipe) instead of popups; reserve modal dialogs for things like deleting a recipe group or losing unsaved work.
- When a recipe step fails or a chat send is rejected, the Activity entry should say what failed, why, and what to do next, using text plus color plus icon rather than color alone.
- Do not toast every successful action; confirm only significant ones (an import finished, a backup restored).

## File management

Context: document-based apps create, edit, and save files, and people also manage files outside the app (Finder on Mac, Files on iPhone, iPad, Vision Pro). watchOS and tvOS have no document browser.

Creating and opening files:
- Provide New and Open through menus and keyboard shortcuts. On macOS these live in the menu bar File menu; on iPadOS they appear in the overlay shown when holding Command on a hardware keyboard. Also include an Add (+) button for creating a new document regardless of shortcuts; on macOS put the add action in the File menu.
- If you need a custom file browser, respect the platform's file system model. You can open on the most relevant spot (Documents, iCloud, last used folder), but let people browse anywhere.

Saving work:
- People should trust that work is kept unless they cancel or delete it. Avoid requiring an explicit save: autosave periodically while editing, on close, and when switching apps.
- Hide file extensions by default but let people show them, and reflect that choice in every open and save interface.

Quick Look previews:
- Quick Look gives previews of files, sometimes interactive (listen to audio, mark up a photo, rotate a 3D model).
- Use a Quick Look viewer so people can preview attached files your app cannot open, without leaving the app.
- If you create custom file types, provide a Quick Look generator so Finder, Files, and Spotlight can preview them.

Platform notes:
- tvOS, visionOS, watchOS: nothing extra.
- iOS, iPadOS document launcher (iOS 18 and iPadOS 18 and later): a full-screen launcher with 3 parts: a title card (app name plus 2 app-specific buttons), a background image with optional accessory images around the card, and a sheet with a file browser plus optional custom toolbar controls.
  - Assign the card's buttons to the most important actions: the primary usually creates a new document, the secondary offers more options (for example start writing versus choose a template).
  - Make the background clearly distinct from accessories and card: solid color, gradient, or pattern, nothing busy.
  - Place accessories carefully, in front and behind for depth, but keep the app name and both buttons fully visible; avoid clutter; test all screen sizes and orientations.
  - Animate sparingly: gentle, repeating motion such as a soft breathing or swaying effect.
- iOS, iPadOS file provider extension: shows your files to other apps for import, export, open, and move.
  - Show only documents relevant to the current context (only PDFs for a PDF editor), optionally with modification date, size, and local or remote status.
  - Let people choose a destination when exporting or moving, unless everything lives in one folder; optionally allow creating subfolders.
  - Do not add a custom top toolbar; the modal already has one.
- macOS custom file management (desktop specific):
  - Use the standard open and save panels unless there is an important reason not to.
  - A custom open interface should be convenient: offer Open Recent alongside Open, filtering criteria, and multi-select. The Open button can be retitled to describe the task (for example Insert).
  - Provide a save interface for changing name, format, and location. New documents are named "Untitled" until renamed. Default to a sensible location and offer a format choice if you support several.
  - You can add an accessory view with extra options to the Save dialog (Mail's option to include attachments).
- macOS Finder Sync extensions: show sync status badges on items, add contextual menu items for file tasks, and add toolbar buttons for global actions like starting a sync.
- macOS autosave off: people can turn off autosave with the "Ask to keep changes when closing documents" setting. Then you must show that a document has unsaved changes and present a save dialog on close, quit, log out, or restart.
  - Indicate unsaved changes with a dot on the window's close button and next to the document name in the Window menu. Do not show the dot when autosave is on, because it falsely implies action is needed.
  - Either way you may append "Edited" to the title bar text, but remove it as soon as an autosave or explicit save happens.

**For a Windows desktop app:**
- Autosave recipe and settings edits (through the atomic writer) on every meaningful change and on window close, so the streamer never has to remember to save; if an explicit save step remains anywhere, show a clear unsaved marker and prompt on close.
- Import and export dialogs should open in a sensible default folder, remember the last used location, offer recent items, and let people browse anywhere; show only relevant file types.
- Preview what an import contains (recipes, sounds, themes) before applying it, the equivalent of a Quick Look.

## Going full screen

Context: iPhone, iPad, and Mac offer full-screen modes that hide system UI. Apple TV and Watch are already full screen. Vision Pro uses window resizing and the Digital Crown for immersion instead.

Best practices:
- Offer full screen when it helps: games, media viewing (video, slideshows), or deep focused tasks.
- Adapt the layout to the bigger space if needed, but never resize the window programmatically. Adjust proportions rather than changing which items appear, and keep changes subtle so the switch is not jarring.
- Keep essential controls reachable so people can finish their task without leaving full screen (media playback controls always visible or easy to reveal).
- Except in games, let people reveal the Dock in full screen on iPadOS and macOS. Games may ask iPadOS to ignore the first bottom-edge swipe, or hide the Dock entirely on macOS.
- When people switch away and come back, help them resume. Games and slideshows should pause automatically when people leave.
- Let people decide when to exit. Full screen should not end automatically when people switch away or finish an activity.
- Temporarily hide toolbars and navigation to put content first (full-screen photos, reading), and restore them with a familiar action: tap, swipe down, or moving the pointer to the top edge. Keep controls visible when they are essential.

Platform notes:
- Not supported in tvOS, visionOS, or watchOS.
- iOS, iPadOS: the Home indicator hides shortly after entering the app and reappears when people touch the bottom area; one swipe exits. Keep that default. If it causes accidental exits, require two swipes instead.
- macOS (desktop specific):
  - Use the system full-screen implementation; it handles details like the camera housing at the top center of some Mac displays.
  - Games must not change the display mode when going full screen; it does not improve performance and people expect to control it.
  - Always let people choose to enter full screen, via the window's Enter Full Screen button, the View menu item, or Control-Command-F. Avoid a custom menu of window modes. Games may add their own full-screen toggle.

**For a Windows desktop app:**
- If you offer a distraction-free or full-screen view (an on-stream dashboard or Activity monitor), let people enter and exit it themselves (F11 is the Windows convention), keep critical controls such as stopping a running recipe reachable, and never resize the window on its own.
- Restore window size, position, and maximized state exactly as the user left them.

## Launching

Launching runs from opening the app (including any initial download) until the first screen is ready. Onboarding, if any, comes after.

Best practices:
- Launch instantly. People may not wait more than a couple of seconds.
- Provide a launch screen only where the platform requires one (iOS, iPadOS, tvOS). macOS, visionOS, and watchOS do not need one.
- If you want a splash screen (a branded graphic), show it at the start of onboarding, or right after launch completes if there is no onboarding. It is not the launch screen.
- Restore the previous state on restart in fine detail: scroll position, windows in the same state and location. Do not make people retrace their steps.

Launch screens (not applicable to macOS, visionOS, watchOS):
- Downplay it. Its only job is to make the app feel fast and ready. It is not onboarding, a splash screen, or art.
- Make it nearly identical to the first screen to avoid a visible flash. If the app first shows a solid color, the launch screen is just that color. Match the current orientation and light or dark appearance.
- No text, since the static launch screen is never localized.
- No advertising or branding unless the logo is a fixed part of the first screen. It should not resemble a splash or About window.

Platform notes:
- macOS, watchOS: nothing extra.
- iOS, iPadOS: launch in the device's current orientation if both are supported; if only one is supported, launch in it and let people rotate. Landscape-only apps must work in both landscape directions.
- tvOS: the launch screen is static (not layered). Live-viewing apps can auto start new or recently watched live content after a few seconds of inactivity.
- visionOS: consider opening in the Shared Space even for fully immersive apps, to give context and loading time and a control to enter the Full Space when people choose.

**For a Windows desktop app:**
- Show the main window immediately, with layout in place and connections showing "Connecting" inline, rather than a splash screen that blocks while platforms connect. If a startup window exists, make it look like the first screen, not an ad.
- Reopen on the same page, selected recipe, scroll position, window size and position, and theme the streamer left, so a mid-show restart drops them right back where they were.

## Live-viewing apps

Focus: in every screen, prioritize live content and make it instantly distinguishable from on-demand (VOD) content.

Best practices:
- Feature live content prominently and minimize the time from launch to playback. Putting live content in the first tab means at most one tap to watch.
- Playback should need one tap or none: for example a Watch Now button over featured or recent live content that disappears instantly and goes to immersive full-screen playback.
- Make live content look live. Playing it is the best cue, but also mark it: a row titled "Live" with a badge, symbol, or sash on each item.
- Consider showing progress of the in-progress live program so people know where they will join and how much remains.
- Offer secondary actions (record, restart, download, favorite) but keep playback primary. Keep the order identical everywhere, for example Watch, Start Over, Record, Favorite. Show other airtimes so people can plan.
- A content footer for browsing channels during playback:
  - subtle treatment such as darkening so text stays legible over the video;
  - mark the currently playing item (badge, or tinted progress bar);
  - use the same categories as the program guide;
  - simple symmetric invoke and dismiss (if swipe up opens, swipe down closes).
- Give instant visual feedback on channel change, both to confirm the destination and to cover stream loading time.
- Match audio to context: live audio continues while browsing within the live area, but stops when people leave the live tab.

Electronic program guide (EPG):
- On open, make the current program, channel, and time easy to spot and make returning to playback instant.
- Make browsing effortless: page, scroll, or jump; offer My Channels or Favorites groups.
- Group by familiar categories (Movies, TV Shows, Kids, Sports, Popular), and use the same categories in the content footer.
- Keep content playing while browsing, in picture in picture or in the background.

Cloud DVR:
- Start and stop recording from the info panel during live viewing.
- Record future programs from a details view, with a choice of just this program or all future episodes.
- Let people tailor what is recorded: only this episode, only new episodes, only games with certain teams.
- In the DVR area, allow playing and deleting content and adjusting recording settings from the details view.
- Offer DVR management settings, such as deleting watched content or content older than a chosen number of days, and ideally automatic storage management that overwrites the oldest or already watched items.

Platform notes: no extra considerations for any platform, macOS included.

**For a Windows desktop app:**
- Anything that reflects the live show (stream status, live chat, current scene) should be visibly marked as live, with a badge or indicator, and kept distinct from history or test data such as simulated runs.
- Keep secondary actions on events and recipes in one consistent order everywhere, with the main action first and prominent, and give instant visual confirmation when the streamer switches scene or profile, even before the effect lands.
- Offer retention controls for stored history (Activity, recordings): clear entries older than N days, or roll over automatically.

## Loading

Ideal: loading finishes before people notice it.

Best practices:
- Show something as soon as possible. A blank screen reads as a broken app. Use placeholder text, graphics, or animations and replace them as real content arrives.
- Let people do other things while content loads in the background (a game loads the next level while players read about it or use a menu).
- If a long wait is unavoidable, make it interesting: tips, hints, introductions to new features. Estimate the remaining time accurately so this content does not run out early or have to repeat.
- Download large assets in the background (Apple's Background Assets framework) right after install, during updates, or at other non-disruptive times, to shorten install and launch.

Showing progress:
- Make it clear that content is loading and roughly how long it will take. For anything longer than a moment or two, use a progress indicator: determinate when the duration is known, indeterminate when not.
- Games may use a custom loading view styled to match the game.

Platform notes:
- iOS, iPadOS, macOS, tvOS, visionOS: nothing extra.
- watchOS: aim to avoid loading indicators and show content immediately; if content needs a second or two, an indicator beats a blank screen.

**For a Windows desktop app:**
- Pages should render their layout and cached data instantly with skeleton placeholders for anything still loading (stream info, emote lists, reward lists), never a blank page or a full-page blocking spinner.
- Use a determinate progress bar for known-length work (importing a pack, downloading an update) and keep the rest of the app usable meanwhile.

## Managing accounts

Principle: require an account only if core functionality needs it; otherwise let people use the product without one. Apple suggests Sign in with Apple when an account is needed.

Best practices:
- Explain why an account is needed and what people gain, in a brief friendly message on the sign-in view.
- Delay sign-in as long as possible. Let people explore first (a shopping app requires sign-in only at purchase).
- Without Sign in with Apple, prefer passkeys (people provide just a user name, no password). If you must use passwords, add two-factor authentication.
- Name the authentication method on the button: "Sign In with Face ID", not just "Sign In".
- Mention only methods available on this device; check capabilities and use the matching term.
- Generally do not add an in-app toggle to opt into biometrics; that is a system setting and a duplicate is confusing.
- Do not use the word "passcode" for account authentication; people associate it with unlocking the device and may think you want that code.

Deleting accounts:
- If people can create an account in the app, they must be able to delete it there, not merely deactivate it. Follow regional legal requirements, including the right to be forgotten.
- If law requires keeping some data or a specific deletion process, explain what is kept and the process.
- Provide a clear way to start deletion in the app. If that is impossible, link directly to the deletion web page, and do not bury it in the privacy policy or terms.
- Revoke Sign in with Apple tokens on deletion.
- Keep in-app and web deletion flows equally simple; neither should be longer or harder.
- Consider allowing scheduled deletion (to use remaining service or wait for renewal), but always also offer immediate deletion.
- Tell people when deletion will finish and notify them when it is done.
- Explain billing: subscriptions keep billing through Apple until canceled, even after account deletion; people must cancel or request a refund. Explain how to cancel and manage purchases. Deletion must be supported even if the subscription was bought elsewhere.

TV provider accounts:
- Use system-level TV Provider Authentication when sign-in is required.
- Avoid a sign-out option when people are signed in at system level; if you must have one, it should send people to the TV Provider page of the system settings.
- Never tell people to sign out via the privacy controls; those govern which apps can access the account, not sign-out.

Platform notes:
- iOS, iPadOS, macOS, visionOS: nothing extra.
- tvOS: people use a remote, so ask for the minimum. Prefer signing in from another device (associated domains let Apple TV get suggested credentials). With shared accounts (tvOS 16 and later), use the current user's profile automatically instead of asking each time. For more than a little information, send people to a website on another device; for email, use the email keyboard screen that lists recent addresses.
- watchOS: use iCloud Keychain sync so user names and passwords autofill and settings persist.

**For a Windows desktop app:**
- Let streamers use the app fully before asking them to connect or sign in to anything beyond what a feature needs, and explain in one line what each connection unlocks.
- Sign-in buttons should name the method ("Connect with Twitch") and offer only what is available; provide a clear, easy way to disconnect and delete stored credentials and account data, with an explanation of what is kept.

## Managing notifications

Baseline: permission is required before sending any notification. People can change that choice in settings and can silence everything (except government alerts in some regions).

Focus and scheduling:
- A Focus filters notifications during a reserved period (sleep, work, reading, driving). Scheduled delivery lets people get alerts immediately or batched into a summary at chosen times.
- People choose which contacts and apps can break through a Focus, and can allow all Time Sensitive alerts through.
- A Focus may delay the alert, but the notification itself is available immediately.
- Notification types: communication notifications (calls, messages; adopt SiriKit intents so people can customize behavior with Siri) and noncommunication notifications (everything else). Communication alerts are timed by sender; noncommunication ones by interruption level.

The 4 interruption levels for noncommunication notifications:
- Passive: view at leisure (a restaurant suggestion).
- Active (default): nice to know on arrival (a sports score update).
- Time Sensitive: directly affects the person and needs attention now (account security issue, package delivery).
- Critical: urgent health and safety, extremely rare, usually from government agencies or health and home management apps. Requires a special entitlement.

Behavior per level:

| Level | Overrides scheduled summary | Breaks through Focus | Overrides Ring/Silent switch |
| Passive | No | No | No |
| Active | No | No | No |
| Time Sensitive | Yes | Yes | No |
| Critical | Yes | Yes | Yes |

Best practices:
- Build trust by assigning urgency honestly. People can turn everything off, and inflated urgency for low-priority news erodes trust.
- Use Time Sensitive only for things happening now or within 1 hour. The first time one arrives, the system explains it and offers to turn it off, and it periodically asks people to reevaluate.

Marketing notifications:
- No marketing or promotion without explicit consent. Interested people can opt in to offers or events.
- Never send marketing at the Time Sensitive level; it must never break through Focus or scheduling.
- Ask permission with an alert, modal, or other interface describing what you will send and offering a clear opt in or out.
- Provide an in-app settings screen where people can change notification choices later.

Platform notes:
- iOS, iPadOS, macOS, tvOS, visionOS: nothing extra.
- watchOS: iPhone notification settings apply to the same apps on the Watch by default; people manage them in the Watch app on iPhone or swipe left on a notification for options like Mute 1 Hour or Turn off Time Sensitive.

**For a Windows desktop app:**
- Rank in-app and Windows toast notifications by real urgency: most events (a follow, a recipe ran) are passive Activity entries; only show a toast or interrupt when something needs action now (a platform disconnected mid-stream, a recipe keeps failing). Respect Windows Focus Assist and Do Not Disturb.
- Never use notifications for promotion (Premium upsells) without opt-in, and give a settings page where each notification type can be turned on or off.
