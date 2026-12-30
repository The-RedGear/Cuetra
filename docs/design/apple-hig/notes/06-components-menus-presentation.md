# Apple HIG study notes 06: Menus and actions, Presentation

Source: Apple Human Interface Guidelines, Components > Menus and actions, and Components > Presentation. Notes written in our own words as a study digest. 22 pages.

# Batch summary

- Every command lives somewhere permanent. Context menus, Dock menus, toolbars, menu bar extras and dynamic (modifier) items are shortcuts only. The full command set must also be reachable from the main interface (on Mac: the menu bar).
- Prominence is scarce. One or two prominent buttons per view, one primary toolbar action on the trailing edge, at most about three groups in a toolbar or context menu. Use style, not size, to mark the preferred choice.
- Never give the default (Return key) role to a destructive button. Destructive items go last in menus, first in action sheets, and always come with a clearly titled Cancel.
- Interrupt rarely. Alerts only for critical, actionable news; never at launch; never for common undoable deletes; never for pure information. Prefer inline status indicators and undo.
- Labels are verbs, short, title case, no articles. A trailing ellipsis means "more input needed in another view". Show/Hide labels must reflect current state. Menu titles one word where possible.
- Pick the right container: popover for small transient tasks (one at a time, never stacked), sheet for a scoped modal task (one at a time, Cancel plus Done), panel or inspector for repeated adjust-and-observe work, new window for self-contained long tasks, alert for critical problems.
- Menus: important items first, logically related items grouped with separators, submenus only one level deep and about five items, icons all-or-none within a group. Menu bar shows disabled items; context menus hide them.
- Hit targets of at least 44x44 pt (60x60 pt in visionOS). Every custom button needs a press state.
- Do not invent custom window chrome, custom edit menus or duplicate system actions. Matching the platform imperfectly feels broken.
- Never lose work silently: auto-save when a nonmodal popover closes, confirm before a swipe-dismiss discards unsaved sheet edits, support undo and redo.

## Menus and actions

- Collection page grouping: Activity views, Buttons, Context menus, Dock menus, Edit menus, Home Screen quick actions, Menus, Ornaments, Pop-up buttons, Pull-down buttons, The menu bar, Toolbars.

**For a Windows desktop app:** Not applicable (index page).

## Activity views

- An activity view (share sheet) lists tasks for the current context: share targets (Messages etc.), actions (Copy, Print), and quick access to frequent apps. Opened from a Share (Action) button, shown as a sheet or a popover depending on device and orientation.
- Apps can add app-specific activities; the system lists app-specific actions before generic system-wide ones (Add to Files, AirPlay). People can edit and reorder the list themselves.
- Apps can ship share and action app extensions usable inside other apps. macOS has no activity view, but Mac apps can still provide share and action extensions.
- Best practices:
  - Do not duplicate actions the system already offers (for example a second Print). If yours is similar but different, give it a distinct title such as "Print Transaction".
  - Use a symbol for custom activities. A custom interface icon is centered in roughly a 70x70 pixel area.
  - Titles: one verb or a short verb phrase. Long titles wrap and then truncate. No company or product name in an action title. (Share activities, by contrast, show the company or service name under the icon.)
  - Only show relevant activities. You cannot reorder system tasks, but you can exclude ones that do not apply (no Print if printing makes no sense) and choose which custom tasks appear at a given moment.
  - Use the standard Share button to open it; do not invent a second route to the same thing.
- Share and action extensions:
  - Share extension: send current content to an app, account or service. Action extension: do a content-specific task in place (bookmark, copy link, edit an inline image, translate selection).
  - iOS and iPadOS: both appear in the share sheet. macOS: share extensions come from a toolbar Share button or a Share item in a context menu; action extensions come from hovering over embedded content (like an image in a Mail compose window), a toolbar button, or a Finder quick action.
  - Prefer the system composition view for share extensions. Action extensions should include the app name, and any custom UI should borrow elements from the main app so the connection is obvious.
  - Keep interaction to a few steps; a one-tap or one-click post is ideal.
  - No extra modal views on top of the extension (the extension is already modal). An alert is the only acceptable exception.
  - Share extensions get the app icon automatically; action extensions should use a symbol or interface icon that names the task.
  - The activity view closes as soon as the task finishes. Long work continues in the background with status visible in the main app. Notify only about problems, not routine completion.
- Platforms: iOS, iPadOS, visionOS only. Not in macOS, tvOS, watchOS.

**For a Windows desktop app:** Do not wrap system features (copy, print, open in Explorer) in look-alike custom actions; if a custom variant exists, name it specifically ("Copy Overlay URL"). Long-running exports or uploads should continue in the background with status shown in the app (for example Activity), and only failures should raise a notification.

## Buttons

- A button starts an instant action. It is defined by three attributes: style (size, color, shape), content (symbol, text, or both), and role (semantic meaning that may affect looks). Toggles, pop-up buttons and segmented controls are related but distinct components.
- Best practices:
  - Leave enough space around each button to see and hit it. Minimum hit region 44x44 pt; 60x60 pt in visionOS.
  - Every custom button needs a visible press state, or it feels dead.
- Style:
  - Use a prominent (accent-filled) style for the single most likely action. Keep prominent buttons to one or two per view; more raises cognitive load.
  - Distinguish the preferred option by style, not by size. Buttons in a choice set should be the same size; mixed sizes side by side look inconsistent.
  - Do not color button labels like a colorful content background; on vivid content keep labels monochrome.
- Content:
  - Every button must make its purpose clear through an icon, a text label, or both.
  - macOS and visionOS show a tooltip after a short hover: a brief phrase saying what the button does.
  - Use familiar icons for familiar actions (square.and.arrow.up for Share).
  - Use text when a few words say it better than an icon. Title-style capitalization, ideally starting with a verb ("Add to Cart").
- Roles: Normal (no special meaning), Primary (the default, most likely choice, uses accent color), Cancel (cancels the current action), Destructive (can destroy data, uses system red).
  - Give the primary role to the most likely button so Return confirms it; in a temporary view (sheet, editable view, alert) Return can then also close the view.
  - Never give the primary role to a destructive button, even if it is the most likely choice, because people press prominent buttons without reading.
- iOS, iPadOS: a button can show an activity indicator for actions that do not finish instantly, optionally with an altered label ("Checkout" becomes "Checking out..."). The indicator appears beside the label and replaces the button image.
- macOS specifics:
  - Push button: the standard Mac button. Text, symbol, icon, image, or text plus image. Can be the default button and can be tinted.
  - Flexible-height push button only for tall or multi-line content (two lines of text, tall icon). Same corner radius and padding as normal push buttons.
  - Add a trailing ellipsis to a push button title when it opens another window, view or app (the ellipsis signals more input follows).
  - Consider spring loading: with a Magic Trackpad, people drag items over a button and force click to activate it without dropping the items.
  - Square (gradient) button: acts on a view, such as adding or removing table rows. Symbols or icons only, never text. Can behave as push button, toggle or pop-up. Placed inside or directly beneath the view it affects. Not for toolbars or status bars (use a toolbar item). No introductory label needed.
  - Help button: round, fixed size, question mark, opens app help. Use the system one. Open the help topic for the current context, or the top of help if none applies. At most one per window. Never in the window frame (toolbar, status bar). No introductory text. Placement: in a dialog with dismissal buttons (OK, Cancel), lower corner opposite those buttons and vertically aligned with them; in a dialog without dismissal buttons, lower-left or lower-right; in a settings window or pane, lower-left or lower-right.
  - Image button: an image, symbol or icon inside a view; can act as push button, toggle or pop-up. Not in the window frame (use a toolbar item there). Leave about 10 pixels of padding between image edges and button edges so near-miss clicks still register. Usually no system border. Any label goes below the button.
- visionOS: buttons have a visible background and play sounds. Shapes: icon-only uses a circle; text-only uses rounded rectangle or capsule; icon plus text uses capsule. Four visual interaction states, plus a gaze tooltip (not needed for text buttons). No custom hover effects.
  - Sizes: Mini 28 pt, Small 32 pt, Regular 44 pt, Large 52 pt, Extra large 64 pt. Circular supports all five; text-only capsule supports Small, Regular, Large; icon plus text capsule supports Regular, Large; rounded rectangle supports Small, Regular, Large.
  - Prefer buttons with a visible contrasting fill, except inside toolbars, context menus, alerts or ornaments. On a glass window use thin material behind the button; floating in space use glass.
  - Do not make custom buttons white with black content; that look is reserved for the toggled-on state.
  - Prefer circle or capsule shapes (corners pull the eye away from the center). A lone button should be a capsule.
  - Button centers at least 60 pt apart; buttons 60 pt or larger get 4 pt of padding so hover effects do not overlap. Avoid rows or stacks of small or mini buttons.
  - Vertical stack of text buttons: rounded rectangles. Horizontal row: capsules.
  - Use standard controls for familiar sounds, since there are no haptics.
- watchOS: inline buttons are capsules with a contrasting material. Put corner buttons in a toolbar (system moves time and title, applies Liquid Glass). Primary actions should be full width. Two buttons sharing a row use equal height and short content. Toolbar buttons are for navigation to related areas or contextual secondary actions. Stacks of one- and two-line buttons use the same height.

**For a Windows desktop app:** One accent-filled primary button per view (Save, Run Test), never on a destructive action, and wire it to Enter only when it is safe; Escape should map to Cancel. Keep a 44x44 minimum hit area (WPF: pad small icon buttons with an invisible hit zone) and give every custom button hover and pressed states plus a tooltip for icon-only buttons. Add a trailing ellipsis to buttons that open another dialog ("Edit Trigger..."), and keep add or remove buttons for a list directly under that list.

## Context menus

- A context menu offers item-specific commands without cluttering the UI, but it is hidden by default, so people may not know it exists. Revealed by touch-and-hold or pinch-and-hold (iOS, iPadOS, visionOS), Control-click, or secondary click.
- Best practices:
  - Only the most relevant, likely commands for this item in this context; not advanced or rare ones. (Mail message: reply and move, not mailbox management or filtering.)
  - Keep it short; long menus are hard to scan.
  - Support context menus consistently everywhere; partial support makes people think something is broken.
  - Every context menu item must also exist in the main UI. On macOS, the menu bar lists every command, including all context menu commands.
  - Submenus: at most one level, with a title that predicts its contents.
  - Hide unavailable items rather than dimming them (unlike regular menus). macOS exception: Cut, Copy and Paste may appear dimmed.
  - Put the most used items nearest the point where the menu opens; if the menu opens above the content, consider reversing the order.
  - Do not show keyboard shortcuts in context menus; show them in the main menus.
  - Use separators to group; aim for no more than about three groups.
  - iOS, iPadOS, visionOS: put destructive items (Delete, Remove) at the end and mark them destructive so the system can draw them red.
- Content: context menus rarely have a title. Add one only if it clarifies the effect, such as showing the count of selected items a command will affect. Each item needs a short clear label. Use the same standard icons as the system for Copy, Share, Delete.
- iOS, iPadOS: offer either a context menu or an edit menu on an item, not both. iPadOS can use a context menu on empty space to create new objects (Files: new folder between items). A preview can appear beside the commands; prefer a graphical preview that confirms the target, and match the preview's clipping path to its shape so corners do not change while it animates in (the screen behind dims).
- macOS: often called a contextual menu.
- visionOS: consider a context menu instead of an extra panel or inspector window to reduce clutter. Avoid menus taller than the window (they would cover system controls above and below it). Specialist apps can justify longer menus; simple apps should keep them short.
- Not in watchOS.

**For a Windows desktop app:** Give every list row (recipes, triggers, steps, connections) a right-click menu with its few most likely actions, hide items that do not apply, put Delete last in red, and keep it to about three separator groups. Do the same on every comparable list so the feature is predictable. Never make the context menu the only path: each item must also exist as a visible button or main menu command.

## Dock menus

- On Mac, secondary-clicking an app's Dock icon shows a Dock menu with system items (which vary by whether the app is open, for example current windows or New Window) plus custom items. iOS and iPadOS have the analogous Home Screen quick actions.
- Label items briefly and organize logically, as with all menus.
- Custom Dock items must also exist elsewhere (menu bar or UI), since many people never use the Dock menu.
- Choose high-value items: list open or recent windows to jump to, and a few actions useful when the app is not frontmost or has no windows (Mail: Get New Mail, New Message).
- macOS only.

**For a Windows desktop app:** The Windows equivalents are the taskbar jump list and the tray icon menu. Put only a few high-value, background-useful items there (open the main window, pause all recipes, reconnect), and make sure each also exists inside the app.

## Edit menus

- An edit menu acts on selected content (text, images, files, contact cards, charts, map locations) and offers Copy, Select, Translate, Look Up and similar. iOS, iPadOS and visionOS can detect data types and add matching actions (an address adds Get Directions).
- Platform forms: iOS shows a compact horizontal bar (touch-and-hold or double-tap), expandable by a trailing chevron into a context menu. iPadOS shows the horizontal bar for touch, but opens straight into a context menu for keyboard or pointer. macOS provides edit commands through a context menu during editing and through the Edit menu in the menu bar. visionOS uses pinch-and-hold for a horizontal bar or a context menu. Not in tvOS or watchOS.
- Best practices:
  - Use the system edit menu; a custom copy of it is redundant and confusing.
  - Reveal it with the standard interactions people already know (touch-and-hold, pinch-and-hold, secondary click), not a custom gesture.
  - Show only relevant commands; remove or dim ones that do not apply (no Copy or Cut without a selection, no Paste with an empty clipboard).
  - Put custom commands next to related system commands (custom formatting after the system format commands). Do not add too many.
  - Let people select and copy static text that is useful elsewhere (captions, statuses), but not control labels.
  - Support undo and redo, because edit commands run without confirmation.
  - Do not add separate controls that duplicate edit menu commands; save that space for less known actions.
  - Distinguish deletion types: Delete equals pressing the Delete key; Cut copies to the clipboard first, then removes.
- Content: custom commands get short verb labels.
- iOS, iPadOS: make sure the menu works in both the horizontal and vertical styles. The menu appears above or below the selection with a pointer to the target; you cannot change its shape but you can move it so it does not hide important content.
- macOS: Edit menu ordering is defined on The menu bar page.

**For a Windows desktop app:** Rely on the standard WPF text box context menu and Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+Z, Ctrl+Y rather than building copies. Let users select and copy read-only text that matters (Activity messages, error details, variable values, overlay URLs) but not button labels. Every destructive edit should be undoable instead of confirmed.

## Home Screen quick actions

- Touch-and-hold (or a 3D Touch press) on an app icon shows quick actions plus system items for removing the app and editing the Home Screen.
- Each action: title, an interface icon on the left or right depending on the icon's screen position, and an optional subtitle. Text is always left-aligned in left-to-right languages. Actions can update dynamically (Messages lists recent conversations).
- Best practices:
  - Offer compelling, high-value tasks. People expect at least one; the maximum is four.
  - Dynamic changes must be predictable (based on location, recent activity, time of day, settings).
  - Titles must state the result instantly ("Directions Home", "New Message"). Use a subtitle for extra context (Mail shows unread status). No app name or filler, keep it short to avoid truncation, plan for localization.
  - Use a familiar icon, preferably SF Symbols; custom icons use the Quick Action Icon Template.
  - No emoji instead of a symbol: emoji are full color while quick action symbols are monochrome and adapt to Dark Mode.
- iOS and iPadOS only.

**For a Windows desktop app:** Not applicable directly, but the same rules suit a jump list or tray menu: at most a handful of result-named, predictable actions with monochrome icons, never emoji.

## Menus

- A menu reveals options on interaction, saving space. People expect each item to be a command, option or state for the current selection or context. Pop-up buttons, pull-down buttons, context menus and menu bar menus are specialized menus; this guidance applies to all of them.
- Labels:
  - Items may include a symbol and, in apps, the keyboard shortcut. Games rarely show shortcuts because they handle varied input devices.
  - Some iOS, iPadOS, visionOS layouts allow a few icon-only items.
  - Write short, clear labels. Actions use a verb or verb phrase (View, Close, Select).
  - Use title-style capitalization: capitalize every word except articles, coordinating conjunctions and short prepositions, and always capitalize the last word.
  - Drop articles ("View Settings", not "View the Settings").
  - Show unavailable items as dimmed and inert. If every item in a menu is unavailable, the menu itself stays openable so people can learn what it contains.
  - Add an ellipsis (the single character) when the action needs more input in another view before it completes.
- Icons:
  - Use standard icons for standard actions (Share, Print, Search).
  - Use icons sparingly and on purpose: for the most common actions and key features, file system locations, connected devices, visual concepts (rotate, flip), and user content (folders, documents). If no icon clearly fits, use none (do not decorate days of the week with random symbols).
  - Within one group, give icons to all items or none.
- Organization:
  - Put important or frequent items first; people scan from the top.
  - Group related items and separate groups with a separator (a line or a gap).
  - Keep related commands together even if usage differs (Paste and Match Style stays with Copy, Cut, Paste).
  - Watch length. Split an overly long menu or use a submenu. Exception: user-defined or generated content (History, Bookmarks) can be long and scroll.
- Submenus:
  - Marked by a trailing chevron; functionally identical to menus.
  - Use sparingly. A good trigger: a term repeats in more than two items of a group ("Sort by Date", "Sort by Score", "Sort by Time" becomes "Sort by" with Date, Score, Time). Put the repeated term in the parent label.
  - Keep to one level. If a submenu has more than about five items, consider a separate menu.
  - The submenu item stays openable even if all its children are unavailable.
  - Use a submenu rather than indenting items.
- Toggled items:
  - A single item with a changing label can replace a pair (Show Map / Hide Map).
  - Add a verb if the label is ambiguous between state and action ("Turn HDR On" rather than "HDR On").
  - Sometimes show both items so both states are visible, with only the applicable one enabled (Take Account Online / Take Account Offline).
  - Use checkmarks for attributes in effect (Format > Font styles).
  - Offer one item that clears multiple toggled attributes (Plain).
- In-game menus: navigate with the platform's default interaction; make sure menus stay readable and tappable at every screen size, enlarging targets when content is scaled down.
- iOS, iPadOS layouts: Small (top row of four icon-only items above a list), Medium (top row of three icon-plus-short-label items above a list), Large (default, everything in a list). Use Medium for three frequent important actions (Notes: Scan, Lock, Pin). Use Small only for tightly related group actions (Bold, Italic, Underline, Strikethrough) with clear symbols.
- visionOS: Small or Large layouts. Menus can be presented from 3D content, can extend beyond window bounds (as on macOS), and can use a breakthrough effect to stay visible over occluding content. Show menus near the content they control. Prefer the subtle breakthrough effect (the automatic default); prominent can disrupt and cause discomfort; none can hide the menu.
- No extra considerations for macOS, tvOS, watchOS.

**For a Windows desktop app:** Write every menu item as a short title-case verb phrase with no articles, a trailing ellipsis when a dialog follows, and a dimmed (not hidden) state in main menus. Use icons only where they really clarify, all-or-none per group, from the shared icon library. Use one submenu level at most, introduce one when a word repeats in three or more items ("Sort by"), and use changing labels or checkmarks for toggles ("Show Activity Panel" / "Hide Activity Panel").

## Ornaments

- visionOS only. An ornament floats parallel to and slightly in front of its window, moves with the window, and does not scroll with window content. It can attach to any edge and hold buttons, segmented controls and other views. The system builds toolbars, tab bars and video controls from ornaments.
- Use an ornament for frequently needed controls or info in a fixed, uncluttered place (Music's Now Playing controls).
- Keep it visible in general; hiding is acceptable while people are immersed in content such as a video or photo.
- With multiple ornaments, protect the window's visual balance; limit their number, or move their elements into the window.
- Keep the ornament no wider than its window, or it can collide with side elements like a tab bar.
- Borderless buttons work well on the ornament's glass background; the system applies the hover effect.
- Use the system toolbar and tab bar (which already become ornaments) unless a custom component is required.
- Not supported on iOS, iPadOS, macOS, tvOS, watchOS.

**For a Windows desktop app:** Not applicable (visionOS only). The loose lesson: a small, always-in-the-same-place control strip attached to a pane (for example a persistent live-status or now-playing strip) helps people find frequent controls.

## Pop-up buttons

- A pop-up button shows a menu of mutually exclusive options; after a choice the menu closes and the button shows the current selection.
- Use it for a flat list of exclusive options or states that affect content or the surrounding view. Use a pull-down button instead for a list of actions, multi-select, or submenus.
- Provide a sensible default that most people want.
- Make the options predictable without opening: an introductory label or a descriptive button label.
- Good when space is limited and options need not be visible all the time.
- A Custom option can hold rarely needed extra choices; explanatory text can sit below the list.
- iPadOS: inside a popover or modal view, a pop-up button can replace a disclosure row that would navigate to a detail view, when the option set is small and well defined.
- No extra notes for iOS, macOS, visionOS. Not in tvOS or watchOS.

**For a Windows desktop app:** A WPF ComboBox is the pop-up button: use it only for one-of-many choices (which platform, which OBS scene), always with a label and a useful default, and add a "Custom..." entry rather than more controls for edge cases. Never put actions in a ComboBox.

## Pull-down buttons

- A pull-down button shows a menu of actions or items directly related to its purpose; choosing one closes the menu and runs the action.
- Use it to clarify the target or customize the action: Add (choose what to add), Sort (choose attribute), Back (choose a location further back). For exclusive non-command choices, use a pop-up button.
- Do not hide all of a view's actions in one pull-down; primary actions must be visible.
- Length: at least three items to make the extra click worthwhile. For one or two items use buttons, toggles or switches instead. Too many items slows people down.
- Add a menu title only if it adds meaning.
- Mark destructive items (red text) and confirm them: the system shows an action sheet (iOS) or popover (iPadOS) to confirm or cancel, in a different location, which prevents accidents.
- Icons after the label only where they clarify; SF Symbols keep alignment with text at all sizes.
- iOS, iPadOS: a pull-down can also open from a gesture on a button (Safari's Tabs button touch-and-hold). A More button (ellipsis) saves space for secondary items but hurts discoverability, since the ellipsis does not predict contents; weigh the trade-off.
- No extra notes for macOS, visionOS. Not in tvOS or watchOS.

**For a Windows desktop app:** Use a split or drop-down button for "Add" style actions ("Add Step" opening step categories, "Add Trigger" opening platforms) with at least three entries. Keep the main actions of a page as visible buttons rather than burying them in a "..." menu, and route destructive entries through a confirmation.

## The menu bar

- On Mac (and iPad) the menu bar holds the app's top-level menus. Mac users learn what an app does from it, so consistency is essential. iPad mirrors Mac ordering and shortcut patterns.
- Order: AppName, File, Edit, Format, View, app-specific menus, Window, Help. macOS adds the Apple menu at the leading side and menu bar extras at the trailing side.
- Best practices:
  - Support the standard menus and their order; the system implements many standard items (Edit > Copy for text fields).
  - Always show the same set of items. Disable items that do not apply instead of hiding them, so people learn what the app can do.
  - Use system icons for standard actions (Copy, Share, Delete).
  - Support the standard shortcuts for standard items (Copy, Cut, Paste, Save, Print). Add custom shortcuts only when needed.
  - Prefer one-word menu titles; multi-word titles use title case. Spacing varies with display size and extras.
- App menu (app name shown in bold), in order:
  - About AppName: About window with copyright and version. App name 16 characters or fewer, no version number in the item. Followed by a separator so it sits alone.
  - Settings...: app-level settings only; document settings go in File.
  - Optional app-specific configuration items, after Settings in the same group.
  - Services (macOS): submenu of context services.
  - Hide AppName, Hide Others, Show All (macOS).
  - Quit AppName; Option changes it to Quit and Keep Windows. Use the same short name as About.
- File menu (rename or remove if the app has no files), in order:
  - New Item: name the item type (Calendar: New Event, New Calendar).
  - Open: ellipsis if a chooser opens.
  - Open Recent: submenu of recognizable document names, no paths, most recent first, with Clear Menu.
  - Close: Option makes Close All; in tabbed windows Close Tab replaces Close (Option: Close Other Tabs); consider a Close Window item too.
  - Close File: close a file and all its windows, if multiple views of a file are possible.
  - Save: auto-save periodically; prompt for name and location for new documents; for multiple formats use a format pop-up in the Save sheet.
  - Save All.
  - Duplicate: Option makes Save As. Prefer Duplicate over Save As, Export, Copy To, Save To, which blur the relationship between files.
  - Rename..., Move To...
  - Export As...: name, location and format; the current doc stays open and the export does not open. Reserve it for formats the app does not normally handle.
  - Revert To: submenu of recent versions and the version browser when autosave is on.
  - Page Setup...: per-document print parameters (paper size, orientation). Global or frequently changed settings (printer, copies) belong in the Print panel.
  - Print...: standard Print panel (print, fax, PDF).
- Edit menu (useful even in non-document apps). Decide whether Find belongs here or in File (if it searches files or objects). Order:
  - Undo and Redo, each naming the target ("Undo Paste and Match Style", "Undo Typing").
  - Cut (to clipboard, replacing it), Copy, Paste (clipboard unchanged, repeatable), Paste and Match Style.
  - Delete: removes without using the clipboard. Name it Delete, not Erase or Clear, to match the Delete key.
  - Select All.
  - Find submenu: Find, Find and Replace, Find Next, Find Previous, Use Selection for Find, Jump to Selection.
  - Spelling and Grammar submenu, Substitutions submenu (Smart Quotes, Smart Dashes, Smart Links, Data Detectors, Text Replacement and more), Transformations (Make Uppercase, Make Lowercase, Capitalize), Speech (Start Speaking, Stop Speaking).
  - Start Dictation and Emoji & Symbols are added automatically at the bottom.
- Format menu (omit if no formatted text): Font submenu (Show Fonts, Bold, Italic, Underline, Bigger, Smaller, Show Colors, Copy Style, Paste Style) and Text submenu (alignment, Writing Direction, ruler items).
- View menu: customizes the appearance of all windows; it does not navigate or manage windows (that is the Window menu).
  - Provide it even if only one view function exists (for example only Enter/Exit Full Screen).
  - Show/Hide labels must match the current state (Show Toolbar when hidden, Hide Toolbar when visible).
  - Order: Show/Hide Tab Bar, Show All Tabs/Exit Tab Overview, Show/Hide Toolbar, Customize Toolbar, Show/Hide Sidebar, Enter/Exit Full Screen.
- App-specific menus sit between View and Window (Safari: History, Bookmarks).
  - List every custom command in the menu bar even if it exists elsewhere, including rare and advanced ones: it aids discovery, allows shortcuts, and supports Full Keyboard Access.
  - Mirror the app's hierarchy in menu order (Mail: Mailbox, Message, Format).
  - Order from most general or common to most specialized.
- Window menu: navigate and arrange windows; it does not customize (View) or close (File) them.
  - Provide it even with one window; include Minimize and Zoom for keyboard users.
  - Consider show/hide items for panels (font and color panels are already in Format).
  - Order: Minimize (Option: Minimize All), Zoom (Option: Zoom All; never use Zoom for full screen), Show Previous Tab, Show Next Tab, Move Tab to New Window, Merge All Windows, Enter/Exit Full Screen (only if there is no View menu), Bring All to Front (Option: Arrange in Front), then open windows in alphabetical order, excluding panels and modal views.
- Help menu (trailing end): Help Book format adds an automatic search field. Items: Send AppName Feedback to Apple, AppName Help, then a separator and a small number of extra items (registration, release notes), or link to those from inside the help.
- Dynamic menu items (change while holding Control, Option, Shift or Command):
  - Never the only way to do something; they are hidden shortcuts for advanced actions.
  - Use mainly in menu bar menus, not context or Dock menus.
  - Require only one modifier key.
  - macOS sizes the menu to the widest item, including dynamic variants.
- iPadOS: menu bar hidden until revealed (pointer to top edge or swipe down), centered, no extras, window controls appear in it when full screen, no Apple menu, and the app menu lacks About, Services and visibility items.
  - Everything must also be reachable in the UI because the menu bar is often hidden; dynamic items need a hardware keyboard. Do not use the menu bar as a junk drawer.
  - AppName > Settings opens the app's page in iPadOS Settings; in-app preferences get a separate item beneath it.
  - Tabbed apps can list each tab in the View menu with key bindings.
  - Use submenus more often than on Mac, because iPad rows are taller.
- macOS: the Apple menu is first and fixed. When space is tight, the system prioritizes menus and essential extras, tightening spacing and truncating titles if needed. In full screen the menu bar hides until the pointer reaches the top.
- Menu bar extras (macOS): an icon in the menu bar, opposite your menus, present while the app runs even if not frontmost. The system may hide extras for space.
  - Use a symbol or icon drawn in black and clear so the system can tint it for light, dark and selected states. Menu bar height is 24 pt.
  - Clicking it shows a menu, not a popover, unless the feature is too complex for a menu.
  - Let people decide whether it appears (a setting, optionally offered during setup).
  - Do not depend on it being visible or in a known position.
  - Expose the same functions elsewhere too (for example a Dock menu, which is always available while running).
- Not supported in iOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** The menu bar's real lesson is a complete, discoverable command map: every command, including rare ones, should be findable in one consistent place (a command palette, main menu or overflow), with standard shortcuts (Ctrl+S, Ctrl+Z, Ctrl+F) and disabled rather than hidden items. A tray icon (the menu bar extra equivalent) should be opt-in, open a menu rather than a flyout, and never be the only route to a feature. Name undo precisely ("Undo Delete Step") and order app-specific areas from general to specific, mirroring the object hierarchy (show, recipe, step).

## Toolbars

- A toolbar is one or more sets of controls along the top or bottom of a view, grouped into sections. It holds three kinds of content: the view title, navigation controls (back, forward, search), and actions (bar items: buttons and menus). A tab bar, by contrast, switches app areas.
- Best practices:
  - Choose items deliberately; avoid crowding. Decide which items move to the overflow menu as width shrinks. macOS and iPadOS add the overflow menu automatically: do not add one yourself, and do not design layouts that overflow by default.
  - A More menu can hold less important actions, but try to fit everything first and add it only if truly needed.
  - On iPadOS and macOS, consider toolbar customization, especially for apps with many items, advanced features, or long sessions (editing commands vary by work style).
  - Minimize custom toolbar backgrounds and tinted controls; let the content layer drive appearance and use a scroll edge effect to separate toolbar from content.
  - Do not color item labels like a vivid content background; keep them monochrome there.
  - Prefer standard components; their corner radii are concentric with the bar's corners. Custom components must match that concentricity.
  - Optionally hide toolbars for distraction-free use, contextually, with a reliable way to bring them back.
- Titles:
  - Give each window a useful title to confirm location and tell windows apart. Leaving it empty is fine if content already gives context (Notes untitled in a single window; separate windows get the first line as title).
  - Never title a window with the app name.
  - Keep titles under 15 characters, a word or short phrase.
- Navigation:
  - Navigation toolbars sit at the top and often include search. In iOS this is a navigation bar.
  - Use the standard Back and Close buttons with their standard symbols, no "Back" or "Close" text. Custom versions must look and behave the same and be used consistently.
- Actions:
  - Prioritize commands for the main tasks: the most frequent ones, or those for the most important objects.
  - Each control's meaning must be obvious. Prefer simple recognizable symbols over text, except for actions symbols do not express well (Edit).
  - Prefer borderless system symbols; the section is already the container and hover and selection states are automatic.
  - Use the prominent style for one key action (Done, Submit) on the trailing side. Only one primary action.
- Item groupings (three locations):
  - Leading edge: back and sidebar toggle at the far leading edge, then the title, then optionally a document menu (Duplicate, Rename, Move, Export). Not customizable, always available.
  - Center: common controls (and the title if not leading). Customizable on macOS and iPadOS, and collapses into the overflow menu when narrow.
  - Trailing edge: must-stay items, inspector toggles, optional search, the More menu (which also hosts customization), and the primary action. Always visible at every width.
  - Group by function and frequency (Keynote: presentation, playback, insertion sections).
  - Give navigation and critical actions (Done, Close, Save) their own distinct, familiar sections.
  - Keep groupings consistent across platforms.
  - Aim for a maximum of three groups.
  - Separate text-labeled actions from symbol actions and from each other with fixed space, or they read as one merged control.
- iOS: include only essentials and use a More menu; large titles shrink to standard on scroll and grow back at the top.
- iPadOS: a toolbar and tab bar can share the top row.
- macOS: the toolbar lives in the window frame, below or merged with the title bar; titles can sit inline with controls; toolbar items have no bezel. Every toolbar item must also exist as a menu bar command, because toolbars can be customized or hidden. Not every menu command deserves a toolbar slot.
- visionOS: toolbar along the bottom of the window above window controls, slightly in front, with a variable blur behind. Items show a symbol or text; looking at a symbol reveals its label. Prefer the system toolbar. No vertical toolbars (tab bars are vertical there). Keep windows from shrinking below the toolbar width, since there is no menu bar. Show context-specific toolbar controls in modal states and restore the normal ones after. Avoid pull-down menus in the toolbar (they can cover window controls).
- watchOS: toolbar buttons in the top corners or along the bottom stay visible above scrolling content. A scrolling toolbar button stays hidden until people scroll up; use it for an important action that is related to but not the main purpose of the view (Mail: New Message atop the Inbox).

**For a Windows desktop app:** Each page's command bar should have at most three groups: navigation and context on the left, common actions in the middle, and the one accent-styled primary action plus search and a "More" overflow on the right, which should never be hidden as the window narrows. Use borderless icons from the shared icon set with tooltips, keep text-labeled buttons visually separated, and title pages with short names under 15 characters, never "Cuetra". Every toolbar command should also be reachable elsewhere (menu, command palette, context menu).

## Presentation

- Collection page grouping: Action sheets, Alerts, Page controls, Panels, Popovers, Scroll views, Sheets, Windows.

**For a Windows desktop app:** Not applicable (index page).

## Action sheets

- An action sheet is a modal set of choices tied to an action the person just started. (SwiftUI: a confirmation dialog, available everywhere; UIKit: the action sheet style of UIAlertController on iOS, iPadOS, tvOS.)
- Use an action sheet, not an alert, for choices about an intentional action (cancelling a Mail draft: Delete Draft or Save Draft). Alerts are for unexpected problems or changes and do not offer alternative choices.
- Use sparingly; each one interrupts.
- Keep the title to one line; long titles truncate or scroll.
- Add a message only if needed; title plus context usually suffices.
- Provide a Cancel button when an action could destroy data. Cancel goes at the bottom (top-left corner in watchOS). SwiftUI adds Cancel by default.
- Make destructive choices prominent: destructive style, placed at the top where they are most noticed.
- iOS, iPadOS: use an action sheet (not a menu) for choices arising from an action; menus are for when people choose to open them. Avoid scrolling action sheets (too many options, and accidental taps while scrolling).
- watchOS: title, optional message, Cancel, plus buttons styled Default (no special meaning), Destructive, or Cancel (dismiss without action). At most four buttons including Cancel, so no more than three other choices.
- No extra notes for macOS, tvOS. Not in visionOS.

**For a Windows desktop app:** When a user action has follow-up choices (closing an unsaved recipe editor: Save, Discard, Cancel), present those specific choices in a small confirmation dialog rather than a generic OK/Cancel alert. Keep the title to one line, show the destructive option clearly, and always offer Cancel.

## Alerts

- An alert delivers critical information needed right now: a problem, a warning about data loss, or confirming a purchase or other important action the person started.
- Best practices:
  - Use sparingly; each alert must contain only essential info and useful actions.
  - Not for purely informational messages. Show non-actionable info in context (Mail shows a tappable indicator when the server is unreachable).
  - No alerts for common, undoable actions even if destructive (deleting an email). Do alert for uncommon destructive actions that cannot be undone.
  - No alerts at launch. Show problems like no network another way, for example cached or placeholder data with a quiet label.
- Content: every platform has a title, optional informative text, and up to three buttons. Text fields are possible on iOS, iPadOS, macOS, visionOS. Icons and accessory views on macOS and visionOS. macOS adds a suppression checkbox and a Help button.
  - Tone: direct, neutral, approachable; not vague, not accusatory, not downplaying severity.
  - Title: clear and specific about what happened, where and why, without being wordy. Never just "Error" or "Error 329347 occurred". No more than two lines. A full-sentence title uses sentence case and ending punctuation; a fragment uses title case and no ending punctuation.
  - Informative text only if it adds value; short, complete sentences, sentence case, punctuated.
  - Do not explain the buttons; clear text and titles suffice. If guidance is unavoidable, say "choose" (device-neutral) and name the button by its exact title, no quotes.
  - Text field only if input is needed to resolve the situation (for example a secure password field).
- Buttons:
  - One or two words describing the result, preferably verbs tied to the alert text ("View All", "Reply", "Ignore"). Title case, no ending punctuation.
  - "OK" only for purely informational alerts; avoid "Yes" and "No". Always "Cancel" for the button that cancels.
  - Avoid OK as the default button unless purely informational; specific verbs ("Erase", "Convert", "Clear", "Delete") make the consequence clear.
  - Placement: most likely button on the trailing side of a row or top of a stack. Default button always trailing in a row, top in a stack. Cancel usually leading in a row, bottom in a stack.
  - Destructive style only for destructive actions the person did not deliberately choose. If they deliberately chose it (Empty Trash), the confirm button is not styled destructive, so Return can confirm their intent.
  - Whenever a destructive action is present, include Cancel. Do not make Cancel the default. To force reading, make no button default. A single-button alert that is also default uses Done, not Cancel.
  - Offer other ways to cancel: Escape or Command-Period on a keyboard (iOS, iPadOS, macOS, visionOS), going to the Home Screen (iOS, iPadOS), Menu on the remote (tvOS).
- iOS, iPadOS: use an action sheet for choices about an intentional action (Mail draft: delete edits or draft, save, or return to editing). Avoid scrolling alerts; keep titles short and messages brief even at large text sizes.
- macOS: the app icon appears automatically (replaceable with another icon or symbol). You can let people suppress repeating alerts, add an accessory view, and add a Help button. Use the caution symbol (exclamationmark.triangle) sparingly, only when extra attention is truly needed such as possible unexpected data loss, and not for tasks whose purpose is to overwrite or remove data (save, empty trash).
- visionOS: in the Shared Space the alert sits slightly in front of the app window and stays anchored if the window moves; in a Full Space it is centered in view. Accessory views max 154 pt tall with a 16 pt corner radius.

**For a Windows desktop app:** Reserve modal alerts for rare, irreversible or truly critical moments (deleting a whole show profile, a failed save); report routine problems such as a dropped Twitch connection inline in Activity or a status chip, never as a startup popup. Title the alert with what happened and what it affects (not "Error"), use verb buttons ("Delete Recipe", "Cancel"), never Yes/No, and only make Cancel the Escape target, never the Enter default. For repeating alerts, offer a "Don't show again" checkbox and use the warning icon sparingly.

## Page controls

- A row of indicator dots, one per page in a flat ordered list; a solid dot marks the current page. Dots are equally spaced and clipped if there are too many. Handles any page count, useful for user-created lists.
- Use only for sequential ordered pages; not for hierarchy or non-sequential relationships (use a sidebar or split view).
- Center it horizontally near the bottom of the view or window.
- Do not show too many: more than about 10 dots cannot be counted at a glance. With more than 10 peer pages, use another layout such as a grid.
- Custom indicators:
  - You can set a custom default image for all dots and a different image for a specific page (Weather: location.fill for the current location).
  - Keep custom images simple: no complex shapes, negative space, text or inner lines.
  - Customize the default only if it adds meaning (bookmark.fill if every page holds bookmarks).
  - No more than two different indicator images in one control.
  - Do not color indicators; let the system handle contrast.
- iOS, iPadOS: the current dot is highlighted to show relative position; edge dots shrink when there are more pages than fit (roughly half and quarter size at the ends). Tap to either side of the current dot to go next or previous (iPadOS pointer can target any dot); scrub (touch and drag) to move through pages, and scrubbing past an end jumps to the first or last page. Do not animate page transitions while scrubbing (lag and flashing); animate only for taps. Background styles: Automatic (background only while interacting; when the control is not the main navigation), Prominent (always; only when it is the primary navigation), Minimal (never; position only). Do not support scrubbing with Minimal, since there is no feedback.
- tvOS: use for collections of full-screen peer pages; extra controls make focus hard.
- visionOS: shows pages and current page but is not interactive.
- watchOS: at the bottom for horizontal paging or beside the Digital Crown for vertical tab views, showing position within the page and among pages. Prefer vertical pagination with a clear purpose per page. Consider limiting each page to one screen height; put variable-height pages after fixed-height ones.
- Not supported in macOS.

**For a Windows desktop app:** Mostly not applicable on desktop. If a first-run or onboarding wizard uses step dots, keep it under about 10 steps, center the dots at the bottom, and do not animate when users jump across many steps.

## Panels

- macOS only. A panel floats above other windows with supplementary controls, options or information for the active window or selection. Less prominent than a main window; a dark translucent HUD style exists for some cases. On other platforms use a modal view instead.
- Best practices:
  - Use for quick access to important controls or info about the content being worked on (settings for the selected item).
  - Use a panel for an inspector, which follows the current selection and updates live. An Info window, which keeps fixed contents when the selection changes, should be a regular window. A split view pane can also host an inspector.
  - Prefer direct adjustment controls (sliders, steppers) over typing text or selecting items, which take multiple steps.
  - Give it a short noun or noun phrase title in title case ("Fonts", "Colors", "Inspector"); panels need a title bar so people can move them.
  - When the app becomes active, bring all its open panels to the front; when inactive, hide them.
  - Show/hide commands for panels can go in the Window menu, but panels are not listed among documents there.
  - Usually no minimize button.
  - Refer to panels by title, without the word "panel": menu items "Show Fonts", "Show Inspector". In help, use the title, or add "window" for clarity ("Fonts window").
- HUD-style panels: same role, dark translucent look, for highly visual or immersive apps (QuickTime inspector).
  - Prefer standard panels. Use a HUD only in media apps (movies, photos, slides), when a standard panel would hide essential content, or when no controls are needed (most system controls do not match a HUD, except the disclosure triangle).
  - Keep one style across modes (if HUD in full screen, stay HUD out of it).
  - Use little color; small high-contrast accents only.
  - Keep HUDs small; never cover the content being adjusted or compete with it.
- Not supported in iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** An inspector pane that follows the current selection (the selected step or trigger) is the right pattern for adjust-and-observe editing; favor sliders, toggles and pickers over free text there. Floating tool windows should hide when the app is inactive, carry short noun titles, and be referred to by name ("Show Variables"), not as "panel". A compact dark HUD only makes sense over live video previews, and it must stay small.

## Popovers

- A popover is a transient view over content, opened by clicking or tapping a control or area.
- Best practices:
  - Small amounts of info or functionality, a few related tasks (calendar event: change date, time, calendar). It closes after the interaction.
  - Good for content needed only temporarily instead of a space-hungry sidebar or panel.
  - Point the arrow as directly as possible at the source element; ideally cover neither it nor essential content.
  - Close, Cancel or Done buttons only when they add clarity (save vs discard). Otherwise it closes on outside click or tap, or on selecting an item. If multiple selections are allowed, stay open until explicit dismissal or an outside click.
  - Always save work when a nonmodal popover closes automatically; discard only on an explicit Cancel.
  - One popover at a time. Never cascade or nest popovers. Close the open one before opening another.
  - Nothing may appear over a popover except an alert.
  - Let one click or tap close one popover and open another, especially across adjacent bar buttons.
  - Size it to its content and arrow; the system may adjust size.
  - Animate size changes between condensed and expanded states so it does not look like a replacement.
  - Do not say "popover" in help; refer to the task or control ("Select the Show button").
  - Never use a popover for warnings; people can miss or dismiss it. Use an alert.
- iOS, iPadOS: avoid popovers in compact size classes; use a full-screen modal such as a sheet instead.
- macOS: popovers can be detachable, turning into a panel when dragged that stays visible while people work elsewhere. Consider allowing it; keep the detached panel looking close to the original.
- No extra notes for visionOS. Not in tvOS or watchOS.

**For a Windows desktop app:** Use WPF Popups or flyouts for small quick edits (rename, pick a color or icon, quick variable insert), anchored to their source control, one at a time, never nested, and never for warnings. Auto-save whatever was entered when a flyout closes by outside click, and discard only on an explicit Cancel. Consider letting a frequently used flyout (such as the variable picker) detach into a small floating window.

## Scroll views

- A scroll view shows content larger than its bounds, moving vertically or horizontally. It has no look of its own, but shows a translucent scroll indicator once scrolling starts, indicating beginning, middle or end position (iOS, iPadOS, macOS, visionOS, watchOS).
- Best practices:
  - Support standard scrolling gestures and keyboard shortcuts everywhere. Custom scrolling must keep the elastic (rubber-band) indicator behavior people expect.
  - Make scrollability obvious, for example by letting partial content peek at the edge.
  - Never nest scroll views with the same orientation. Horizontal inside vertical (or the reverse) is fine.
  - Consider page-by-page scrolling: page size usually equals the view's height or width, minus an overlap unit (a line of text, a row of glyphs, part of an image) to keep context.
  - Auto-scroll only to help people find their place: when an operation selects or moves the insertion point out of view (search results), when typing starts at an off-screen insertion point, when the pointer drags past the edge during selection (follow it), or when people scroll away from a selection and then act on it. Scroll only as far as needed; if part of a selection is visible, do not force the whole thing into view.
  - If zoom is supported, set sensible minimum and maximum scales.
- Scroll edge effects (iOS, iPadOS, macOS): visual separation between floating UI such as toolbars and the content scrolling behind. Styles: automatic (default), hard (more opaque blur with a defined edge), soft (variable blur fading out).
  - Prefer automatic; it gives a more opaque separation for dense toolbars, text outside Liquid Glass controls, and pinned table headers. If using soft, test legibility thoroughly.
  - Use only when content scrolls behind floating elements; they are not decoration, overlays or darkening.
  - One per view. In split views each pane may have one, kept at a consistent height for alignment.
- iOS, iPadOS: show a page control in page-by-page mode, and hide the scroll indicator on that same axis to avoid redundancy.
- macOS: the indicator is called a scroll bar. In space-tight panels, small or mini scroll bars are fine, but all controls in that panel must share that size.
- tvOS: no visible indicators; the system scrolls to keep the focused item visible.
- visionOS: small fixed-size indicator, a bit thicker than iOS, always in a predictable spot (vertically centered on the trailing edge, or horizontally centered at the bottom). Looking at it and dragging enables a jog bar that controls scroll speed with tick marks. Increase tight margins so it does not overlap content. Look to Scroll: eye-driven scrolling near the view's edges; opt in per scroll view; use for reading or browsing views, not for control-dense or precise lists (Notes uses it in the note body, not the list); be consistent across similar views; prefer full-width or full-height scroll areas or clear boundaries; remove parallax or scroll-driven animations first.
- watchOS: prefer vertical scrolling via the Digital Crown. Use vertically stacked tab views for full-screen paging; the page indicator next to the Crown expands into a scroll indicator for long pages. Consider one screen height per page; place variable-height pages after fixed ones.

**For a Windows desktop app:** Never nest same-direction ScrollViewers (a vertically scrolling list inside a vertically scrolling page creates scroll traps in WPF); give inner lists a fixed height or let the outer page own the scroll. When the app selects something off-screen (a search hit, a new Activity entry the user jumped to, a validation error), scroll just enough to bring it into view. Let content peek at edges so scrollability is obvious, and keep keyboard scrolling (PageUp, PageDown, Home, End) working.

## Sheets

- A sheet handles a scoped task closely tied to the current context (supply info needed to finish an action, attach a file, choose a save location), then returns to the parent.
- Anatomy: always modal on macOS, tvOS, visionOS, watchOS. Can be nonmodal on iOS and iPadOS (Notes' format sheet edits the note while open).
  - Cancel (or Close): dismiss without saving. Common in most sheets.
  - Done: dismiss after finishing or explicitly saving.
  - Back: go to the previous step of a multi-step flow or to a parent; not a dismiss button.
- Best practices:
  - For complex or long flows, use something else: a full-screen modal on iOS and iPadOS (media, camera, multi-step editing), a new window or full screen on macOS (a separate window for document editing, full screen for media), a Full Space on visionOS.
  - Show only one sheet at a time from the main UI. If a sheet action needs another sheet, close the first, then optionally reopen it after the second closes.
  - For supplementary items that affect the parent while it stays interactive, use a nonmodal view: split view in visionOS, panel in macOS, nonmodal sheet in iOS and iPadOS.
  - Always pair Done with Cancel (or Back in later steps). A lone Done implies finishing is the only exit.
  - Never show Cancel, Done and Back together.
- iOS, iPadOS: single-view sheets put Cancel at the leading edge of the top toolbar and Done at the trailing edge. Multi-step: first step Cancel leading with Done (inactive until ready) trailing; middle steps Back leading with inactive Done; final step Back leading with active Done.
  - Resizable sheets expand by scrolling or dragging the grabber, resting at detents: large (fully expanded) and medium (about half). Custom detents are possible. Large is supported automatically; adding medium allows both; medium alone prevents full expansion.
  - On iPhone, consider the medium detent for progressive disclosure (share sheet shows top items at medium). Skip it when full height is needed (Mail and Messages compose).
  - Include a grabber on resizable sheets; tapping it cycles detents and it works with VoiceOver.
  - Support swipe-down to dismiss; if there are unsaved changes, confirm with an action sheet.
  - On iPadOS prefer the page or form sheet styles (default size, centered over a dimmed background).
- macOS: a rounded card floating over its dimmed parent window, blocking that window only; people expect to use other app windows meanwhile.
  - Open at a sensible default size since people rarely resize sheets; support resizing when expanding content helps.
  - When a sheet opens, bring its parent forward (and the document's modeless panels). Let people bring other windows forward without dismissing the sheet.
  - If people repeatedly enter input and check results (find and replace one at a time), use a panel instead of a sheet.
- visionOS: floats in front of and dims its parent window, taking interaction focus. Do not slide it up from the bottom edge; center it in view. Default size should preserve context (not covering most or all of the window), resizable optionally.
- watchOS: full-screen, semitransparent with a blurring, desaturating material over the covered content. Use only when a custom title or custom content is needed; otherwise use an alert or action sheet. Keep it brief and occasional, never for navigation. If changing the default Cancel label, prefer an SF Symbol and avoid anything that looks like a back button or page title.

**For a Windows desktop app:** Use a modal dialog for a short scoped task (add a connection, name a new recipe) at a sensible default size, one dialog at a time, never dialog-on-dialog. Always pair the confirm button with Cancel, mark multi-step wizards with Back plus a Next or Done that stays disabled until valid, and confirm before closing a dialog with unsaved edits. Long or open-ended work (editing a full recipe) belongs in its own page or window, and adjust-and-observe tasks belong in a non-modal panel.

## Windows

- A window presents views and components. On iPadOS, macOS and visionOS it bounds app content, separates it from the system, and enables multitasking; the system supplies frames and controls to open, close, resize and move.
- Two conceptual types: primary window (main navigation, content and actions) and auxiliary window (one specific task or area, no navigation to other areas, usually a close button when done).
- Best practices:
  - Windows must adapt fluidly to different sizes for multitasking.
  - Open new windows at the right moments (Mail opens Compose in a new window to keep the source email visible). Do not open new windows by default without reason; it clutters.
  - Offer an option to open content in a new window, for example from a context menu or the File menu.
  - Do not build custom window frames or controls or imitate system ones; imperfect copies feel broken.
  - Call them "windows" in user-facing text, never "scenes" or other internal terms.
- iPadOS: Full screen mode (windows fill the screen, switch via the app switcher) or Windowed mode (free resizing, multiple windows, positions remembered even after closing). Window controls appear at the leading edge of the toolbar when windowed, so move leading toolbar buttons inward when they appear. Consider a gesture (pinch) to open content in a new window. Apps that only show one file can present it without their own window, but must support multiple windows.
- macOS: people run many apps at once and constantly move, resize, minimize and reveal windows.
  - Anatomy: a frame (window controls and toolbar, draggable to move; edges usually resize) above a body area. Rarely, a bottom bar is part of the frame below the body.
  - States: Main (the app's frontmost window, one per app), Key (the active window receiving input, one on screen at a time; may be a panel rather than the main window; clicking the Dock icon makes only the most recently used window key), Inactive (not in the foreground). Key windows show colored close, minimize and zoom controls; main-but-not-key and inactive windows show gray. Inactive windows drop vibrancy and look subdued and farther away.
  - Some panels (Colors, Fonts) become key only when people click their title bar or a component needing keyboard input.
  - Custom windows must reproduce these state appearances; system components do it automatically.
  - Avoid critical info or actions in a bottom bar, since windows are often positioned with the bottom off screen. If used, show only a little info about the window's content or selection (Finder status bar: item count, selected count, free space). For more, use an inspector on the trailing side of a split view.
- visionOS: default window (window) and volumetric window (volume), both able to show 2D and 3D; plain style lacks the glass background. The system sets the first window's position; people move them freely.
  - Windows: upright glass plane with close button, window bar and resize controls; can add Share button, tab bar, toolbar, ornaments; dynamic scale keeps apparent size consistent. Use windows for familiar UI tasks; use a volume for bounded 3D (game board). Keep the glass background (removing it hurts legibility; opaque feels heavy). Default size 1280x720 pt, placed about two meters away with an apparent width of about three meters; pick an initial size with little empty space and a shape fitting the content (Keynote wide, Safari tall). Set minimum and maximum sizes so layouts never overlap or become unusable. Keep 3D depth shallow in windows (it gets clipped); use a volume for deep content.
  - Volumes: viewable from any angle; close button and bar turn to face the viewer. Use for rich 3D. Place 2D content so it works from many angles, or pin it with attachments. Usually dynamic scaling; fixed scaling (the default) for real-world objects like retail products. visionOS 2 and later show a glowing baseplate on look, helping find edges and the resize control; skip it for full-bleed content or custom baseplates. visionOS 2 and later allow an ornament on a volume in addition to toolbar and tab bar, anchored (for example topBack, bottomFront) so it stays put relative to the viewer; not on the same edge as a toolbar or tab bar, and preferably only one extra. Baseplate alignment: parallel to the floor for low-interaction content, tilting toward the viewer's gaze for interactive content (comfortable even reclining).
- Not supported in iOS, tvOS, watchOS.

**For a Windows desktop app:** Keep the standard Windows title bar and caption buttons behavior (snap layouts, drag, resize, maximize) rather than a custom imitation; if the chrome is customized, it must still show a clear active versus inactive state. Set a sensible minimum window size so layouts never overlap, and let secondary content (a recipe editor, Activity) optionally open in its own window from a context menu without making that the default. Keep critical controls out of a bottom status bar, which is only for small summaries such as connection count or "3 recipes running".
