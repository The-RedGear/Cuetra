# Apple HIG study notes 05: components, layout, navigation, status

Source: Apple Human Interface Guidelines, Components section (Content, Layout and organization, Navigation and search, Status). Digest written in our own words for Cuetra design work. 28 pages.

# Batch summary

- **Use standard components the standard way.** Most of these pages say the same thing: pick the system part that fits the data (list for text, collection for images, outline for hierarchy, split view for levels) and don't invent a custom layout that people have to learn.
- **Text belongs in lists and tables.** Use rows for scannable text. Use grids or collections for images. Columns get noun headings in title case with no punctuation. Let people sort them by clicking the header (click again to reverse) and resize them. Alternating row colors help in wide tables.
- **Selection shows where you are.** In navigation lists and every split-view pane that leads to the detail, keep the selected row highlighted. Option lists flash briefly, then show a checkmark.
- **Progressive disclosure, not clutter.** Keep the common controls visible and put advanced options behind a disclosure triangle with a clear label (for example "Advanced Options"). Use at most one disclosure button per view. Keep sidebars to 2 levels at most. Beyond that, add a content list column.
- **Navigation is not action.** Tab bars and sidebars move between sections. Toolbars hold actions. Never disable or hide a navigation item because its section is empty: keep it and explain the empty state inside.
- **Remember the user's layout.** Keep outline expansion state, pane sizes and sidebar visibility between visits. Every hidden pane needs more than one way back (a toolbar button, a menu command and a keyboard shortcut).
- **Search is live and scoped.** Start searching as the user types. Placeholder text says what can be found. Show recent and suggested terms. Put the best results first, grouped. Default to the broad scope and let people narrow it with scope bars or tokens. On desktop the search field goes on the trailing side of the toolbar, or at the top of the sidebar when it filters the sidebar.
- **Progress must be honest and moving.** Use a determinate indicator when you can, pace it evenly, and never let it sit still. Switch from indeterminate to determinate once the length is known, but never swap a spinner for a bar. Offer Cancel, plus Pause if cancelling loses work, and warn first when cancelling throws work away.
- **Never use color alone.** In charts, gauges and status, back up color with shape, pattern, labels or separators. Write accessibility labels that give real values, not impressions.
- **Make useful text copyable.** Error messages, IDs, IP addresses and serial numbers shown in labels or text views should be selectable.

## Components

- Hub page for all system components, grouped into 8 families: Content, Layout and organization, Menus and actions, Navigation and search, Presentation, Selection and input, Status, System experiences.
- Main idea: system components give a familiar, consistent experience. Customize them, don't replace them.

**For a Windows desktop app:** Build from a small shared set of components grouped by these same families, so every page uses the same list, field and status parts instead of one-off controls.

## Content

- Hub page listing the content components: Charts, Image views, Text views, Web views.

**For a Windows desktop app:** Not applicable (index page only).

## Charts

Anatomy and terms:
- **Mark**: the shape that stands for one data value (bar, line, point). You choose a mark type, and that sets the chart style.
- **Plotting** means drawing the values. The **plot area** is the region that holds the marks.
- **Scale**: the mapping from data (numbers, dates, categories) to visual properties (position, color, height).
- **Axis**: the frame of reference, usually one horizontal and one vertical at the plot edges, each standing for a variable such as time, amount or category.
- **Ticks**: reference points along an axis (for example 0, 50%, 100%). **Grid lines** run from ticks across the plot, so people can estimate values far from the axis.
- Descriptive content: labels (for axes, grid lines, ticks, marks), accessibility labels, titles, subtitles, annotations, and a **legend** for properties that aren't position-based (color or shape meaning categories).

Marks:
- Bar: comparing categories, parts of a whole, or totals over time when each value is a sum (for example steps per day).
- Line: change over time. The slope shows how fast values change and reveals trends.
- Point: individual values as distinct marks. Good for showing how two properties relate and for spotting outliers and clusters.
- Combine marks when it helps, for example points on a line to show both the trend and the individual readings.

Axes:
- **Fixed range** when the min and max mean something for all data (a battery is always 0% to 100%).
- **Dynamic range** when values vary widely and you want the marks to fill the plot (Health Steps scales the top so the biggest day sits near the top).
- Lower bound depends on mark type: bars usually start at zero so heights can be compared. Zero can hide meaningful differences elsewhere (a heart rate chart from zero flattens the resting vs active gap).
- Tick sequences should be familiar steps (0, 5, 10), not odd ones (1, 6, 11), even if both use the same interval.
- Grid density and weight should fit the use: too many lines overwhelm, too few make estimation hard. If people can inspect points interactively, use fewer grid lines and lighter labels so the data stays dominant.

Descriptive content:
- Titles and labels should explain what the chart is for before people read it. This matters most for screen reader users and people with some cognitive disabilities.
- Summarize the main message in plain words (Weather states the next-hour precipitation in a title and subtitle, so the chart is optional detail).

Best practices:
- Hierarchy: data most prominent, axes and descriptions supporting, never competing.
- Compact spaces: give the plot as much width as possible. Keep vertical-axis labels short, move units into the title, and put long category labels inside the plot if they don't hide data.
- Every chart must be accessible. Support screen readers. Apple adds Audio Graphs (tones for values and trend, plus text summaries).
- Interaction is optional extra detail. Never hide critical information behind interaction (Stocks shows the trend, and you can drag a vertical indicator to read exact values).
- Small marks are hard to hit. Make the whole plot area the hit target and let people scrub across it.
- Keyboard and switch navigation: by default focus walks values in data order. Customize the path to be logical (for example along the X axis), and for big datasets let focus move between subsets instead of every point.
- When marks or axes change, animate the change and also announce it some other way, for people who use screen readers or have animations turned off.
- Align the chart's leading edge with the surrounding views. Put vertical grid line labels on their trailing side, or move the Y axis to the trailing side so its labels don't stick out past the leading edge. Anchor a floating label to a grid line with a tick.

Color:
- Never rely only on color. Add shapes or patterns (Health blood pressure: red circles for systolic, black or white diamonds for diastolic).
- Put thin gaps or separators between adjacent color blocks, for example in a stacked single-bar chart (iPhone Storage puts a narrow empty strip between segments).

Accessibility:
- Without Audio Graphs, give an overview: chart type, what each axis means, and the axis bounds.
- An image needs one label. A chart often needs a label per important or interactive element, or per group of marks. A tiny chart used as a button can have a single summary label.
- Label to the chart's purpose: Maps summarizes elevation per section of the route, while Health labels every Steps bar because the exact counts are the point.
- Label writing rules: give context (date, place) with the value without repeating axis names. Avoid subjective words like rapidly, gradually or almost, and use real values instead. Avoid ambiguous formats ("June 6", not "6/6"; "60 minutes", not "60m"). Describe what a series means, not its color. Mention axes in a consistent order (for example always X first).
- Hide visible axis and tick labels from assistive tech, because the value labels and summaries already cover them.

Platform notes:
- No extra rules for iOS, iPadOS, macOS, tvOS, visionOS.
- watchOS: avoid complex chart interaction. Show glanceable info and leave the deep version to the phone app.

**For a Windows desktop app:** Activity, stats or stream analytics charts should lead with a plain-language summary line (for example "42 events in the last hour"), use familiar tick steps, and never encode a status in color alone. Make the whole plot scrubbable with the mouse and give each bar an automation name with the real value and time.

## Image views

- Shows one image (or an animated sequence) on a clear or opaque background. It can stretch, scale, fit or pin the image. Normally not interactive.
- Use it when the job is just showing an image. If an image needs to be clickable, use a system button that shows the image instead of adding click behavior to an image view.
- For icons, use symbols or template icons instead. They're vector or tintable and follow the user's accent color.
- Formats include PNG, JPEG, PDF.
- Text over images: make sure it contrasts, and add a text shadow or a background layer.
- Animated sequences: keep every frame the same size and shape, and prescale to the view size so the system doesn't scale at runtime.

Platform notes:
- macOS: use an **image well** for an editable image (copy, paste, drag in, Delete to clear). Use an **image button** for a clickable image that triggers an instant action.
- tvOS: layered images with transparency give depth.
- visionOS: windows can show 2D, stereoscopic and spatial photos. RealityKit can place images beside 3D content.
- watchOS: prefer SwiftUI animation. WatchKit image sequences are the fallback.

**For a Windows desktop app:** An image the user sets (an alert picture, avatar or overlay art) should behave like an image well: drop a file onto it, paste, and press Delete to clear. Clickable thumbnails should be real buttons with focus and keyboard support, and app icons should come from the shared icon library, not bitmaps.

## Text views

- Multi-line, styled text, optionally editable. Any height, scrolls when the content overflows. Leading-aligned and system label color by default.
- Use a text view for long, editable or specially formatted text. For short text use a label, or a text field if it's editable.
- Keep it legible even when using multiple fonts, colors or alignments. Support text-size changes and test with accessibility settings like bold text.
- Make useful text selectable (error messages, serial numbers, IP addresses).

Platform notes:
- iOS, iPadOS: show the keyboard type that fits the content.
- tvOS: text views are for display only. Editable text uses text fields.
- No extra rules for macOS, visionOS, watchOS.

**For a Windows desktop app:** Error details, logs, chat messages and Activity entries should be selectable read-only text so a streamer can copy them into a bug report. Use a multi-line text box only where the content really is long, such as message templates or scripts.

## Web views

- Embeds HTML or websites inside the app (Mail uses one to render HTML email).
- Back and forward navigation is not on by default. If people will visit several pages, enable it and add visible controls.
- Don't build a web browser out of a web view. A brief in-context visit is fine. Leave real browsing to the system browser.

Platform notes:
- Supported on iOS, iPadOS, macOS, visionOS with no extras. Not supported on tvOS or watchOS.

**For a Windows desktop app:** An embedded WebView2 (for overlay previews or OAuth help pages) should stay a narrow, single-purpose panel with back and forward only if multi-page. Open general links in the user's default browser instead of building browser chrome.

## Layout and organization

- Hub page listing: Boxes, Collections, Column views, Disclosure controls, Labels, Lists and tables, Lockups, Outline views, Split views, Tab views.

**For a Windows desktop app:** Not applicable (index page only).

## Boxes

- A box groups related info and controls with a visible border or background, optionally with a title.
- Keep a box fairly small relative to its container. A box near the window's size stops signaling separation and crowds other content.
- For subgroups inside a box, use padding and alignment, not nested boxes. Nested borders feel busy and cramped.
- Add a short title if it clarifies the relationship. Titles also help screen reader users predict the contents.
- Title style: brief descriptive phrase, sentence case, no ending punctuation. Exception: in a settings pane, end the box title with a colon.

Platform notes:
- iOS, iPadOS: boxes use the secondary and tertiary background colors by default.
- macOS: the box title sits above the box.
- No extras for visionOS. Not supported on tvOS or watchOS.

**For a Windows desktop app:** Settings and editor cards should be one level deep: a card per group with a sentence-case title above it, and spacing (not inner borders) for sub-groups. A card that fills the whole page is a sign it should not be a card.

## Collections

- An ordered set of items in a customizable, visual layout. Best for image-based content.
- Use the standard row or grid layout people expect. Avoid custom layouts that confuse or show off.
- For text, prefer a table or list. It's easier to scan.
- Make items easy to pick: enough padding around images that focus and hover effects stay visible and nothing overlaps.
- Defaults are tap to select, touch and hold to edit, swipe to scroll. Add custom gestures only when needed.
- Animate inserts, deletes and reorders for feedback (standard or custom animations).

Platform notes:
- iOS, iPadOS: layouts can change dynamically, but changes must make sense and be trackable. Avoid changing the layout while someone is using it unless they asked for it.
- No extras for macOS, tvOS, visionOS. Not supported on watchOS.

**For a Windows desktop app:** Galleries such as sounds, overlay themes or icon pickers should use a plain uniform grid with padding wide enough for hover and focus rings. Animate add, remove and reorder, and never reflow the grid under the cursor unless the user caused it.

## Column views

- Also called a browser. Each vertical column is one level of a hierarchy. Parents show a triangle, and selecting one shows its children in the next column. People can go back up to explore other branches.
- Use it for deep hierarchies where people move back and forth between levels a lot and don't need sorting (Finder column view).
- The first column always shows the root level.
- When the selected item has no children, use the next column for a preview or info about it (Finder shows a preview plus created date, modified date, type and size).
- Let people resize columns, especially for long names.
- iPadOS and visionOS should use a split view instead.

Platform notes:
- macOS only. Not supported on iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** Useful for browsing nested data such as variables, OBS scenes and sources, or folder trees: root in the first column, a details panel when a leaf is selected, and resizable columns.

## Disclosure controls

- Show and hide extra info or functionality tied to a control or view.
- Keep the most-used controls at the top level, always visible. Hide advanced ones by default, so the essentials are found fast without overload.

Disclosure triangles:
- Show or hide content tied to a view or a list (Keynote export advanced options, Finder list view folders).
- Collapsed state points inward from the leading edge. Expanded state points down. Click or tap toggles, and the view grows or shrinks to fit.
- Always give it a descriptive label saying what is revealed, for example "Advanced Options".

Disclosure buttons:
- Show or hide functionality tied to one specific control (the macOS Save sheet button next to Save As expands to full location browsing).
- Points down when content is hidden, up when shown.
- Place it next to the content it reveals so the link is obvious.
- No more than one disclosure button per view.

Platform notes:
- No extras for macOS. iOS, iPadOS, visionOS: available through SwiftUI DisclosureGroup. Not supported on tvOS or watchOS.

**For a Windows desktop app:** Step and trigger editors should show the common settings and fold the rest under one labeled expander ("Advanced options"). Use chevron direction consistently: right or leading when collapsed, down when expanded.

## Labels

- Static, non-editable text that people can read and often copy. Used in buttons (Edit, Cancel, Send), list items (often with a symbol or image), and views (introducing a control or describing a task).
- Small, non-editable text is a label. Small editable text is a text field. Large text is a text view.
- Prefer system fonts. Custom styling must stay legible. Text-size support is on by default.
- Use the 4 system label colors to show importance:

| Level | Use |
|---|---|
| Label (primary) | Main information |
| Secondary | Subheadings, supporting text |
| Tertiary | Text for an unavailable item or behavior |
| Quaternary | Watermark text |

- macOS names: labelColor, secondaryLabelColor, tertiaryLabelColor, quaternaryLabelColor.
- Make useful label text selectable (error messages, locations, IP addresses).

Platform notes:
- macOS: a label is a non-editable text field.
- watchOS: system date, time and countdown or count-up timer text components auto-fit the space and update themselves. Good for complications.
- No extras for iOS, iPadOS, tvOS, visionOS.

**For a Windows desktop app:** Define exactly 4 text-color tokens (primary, secondary, tertiary for disabled or unavailable, quaternary for watermarks and placeholders) and use only those. Live counters such as uptime or a countdown should be self-updating text components, and labels showing IDs or errors should be selectable.

## Lists and tables

- Rows in one or more columns. Can be grouped or hierarchical. Support select, add, delete, reorder. Lists often express the app's whole information hierarchy (iOS Settings). Mail on iPad and Mac puts a table inside a split view. Productivity apps use multi-column sortable tables for attributes.

Best practices:
- Text goes in lists and tables because rows are easy to scan. Use collections for items of widely varying size or lots of images.
- Allow editing where sensible. People like to reorder even when they can't add or remove. (iOS and iPadOS need an edit mode before selecting.)
- Selection feedback depends on purpose. Navigation tables keep the selected row highlighted to show the path. Option lists highlight briefly, then show a checkmark.

Content:
- Keep row text short to avoid truncation and wrapping. For long items, show titles only and open the content in a detail view.
- In narrow or resizable tables, think about truncation. A middle ellipsis keeps both the start and end recognizable.
- Multi-column headings: nouns or short noun phrases, title case, no ending punctuation. A single-column table without a header needs a label or header for context.

Style:
- Pick a list style that fits the data and platform: iOS grouped (headers, footers, extra space), watchOS elliptical (rolling-off effect), macOS bordered (alternating row backgrounds for large tables).
- Pick a row style that fits the content (for example a small leading image plus a short label). Use built-in row layouts where they exist.

Platform notes:
- iOS, iPadOS, visionOS: an info button (detail disclosure) only reveals more about a row and does not navigate. Use the chevron disclosure indicator to drill in. Don't add an alphabet index to a table that has trailing controls, because the two collide.
- macOS: let people click a column heading to sort, and click the same heading again to reverse. Let people resize columns. Consider alternating row colors in multi-column tables. Use an outline view, not a table, for hierarchical data.
- tvOS: focused rows grow slightly and may round their corners. Check nearby images still look right, and don't pre-mask corners.
- watchOS: limit row counts but don't hide items people expect (show the most relevant ones plus a "view more"). Keep detail views short if you want vertical paging between them.

**For a Windows desktop app:** Recipe, event and Activity lists should be sortable by header click (click again to reverse), have resizable columns, title-case noun headers, and middle-ellipsis truncation for long names and paths. Navigation lists keep their selection highlighted, and option lists use checkmarks.

## Lockups

- tvOS only. A lockup combines a content view, a header above and a footer below into one focusable unit. All three grow and shrink together on focus.
- Four types: cards, caption buttons, monograms, posters.
- Leave enough space between lockups so a focused (enlarged) one doesn't overlap or push its neighbors.
- Keep sizes consistent within a row or group (matching widths and heights).
- **Cards**: header, footer and content for ratings and reviews.
- **Caption buttons**: an image or text with a title and subtitle below. They tilt with the swipe: up and down in a column, left and right in a row, both ways in a grid.
- **Monograms**: a circular photo plus name for cast and crew, with initials as the fallback. Prefer photos over initials.
- **Posters**: an image, with an optional title and subtitle hidden until focused. Size them to suit the content.

Platform notes:
- Not supported on iOS, iPadOS, macOS, visionOS, watchOS.

**For a Windows desktop app:** Not applicable as a component. Two ideas carry over: leave room for hover or focus growth in grids, and use initials as the fallback avatar for viewers without a profile picture.

## Outline views

- Hierarchical data in a scrolling list of rows and columns. The first column holds the hierarchy (parents with disclosure triangles), and other columns show attributes like size and date modified. Finder list view is the example.
- Good for text content. Often on the leading side of a split view, with details on the other side.
- Use a plain table if the data isn't hierarchical.
- Show the hierarchy in the first column only.
- Column headings: nouns or short noun phrases, title case, no punctuation, and especially no trailing colon. Always have headings when there are multiple columns. A single column without a heading needs a label for context.
- Sorting: click a heading for ascending or descending. Sorting by the primary column sorts within every level (top-level folders, then the contents of each). Clicking a sorted heading reverses it. Secondary sorting can happen behind the scenes.
- Let people resize columns.
- Easy expand and collapse: clicking a triangle opens just that item. Option-click opens it and all its descendants.
- Remember expansion state and restore it next time so people don't have to dig again.
- Consider alternating row colors in wide multi-column outlines.
- Editing: single-click a cell to edit. Double-click can do something else (open the file). Allow reorder, add and remove if useful.
- Truncate with a centered ellipsis rather than clipping.
- For long outlines, add a search field, usually in the toolbar.

Platform notes:
- macOS only.

**For a Windows desktop app:** A recipe or folder tree should remember which groups are expanded between launches, support "expand all" with a modifier (Alt-click or Shift-click on the chevron), and add a toolbar search when the tree gets long.

## Split views

- Several adjacent panes, each holding tables, collections, images or custom views. Usually shows several hierarchy levels at once: select in the primary pane, see contents in the secondary, and optionally details in a tertiary.
- Common pattern: a sidebar of top-level items on the leading side, then child lists, then details. Rarely, panes hold supporting tools around a main canvas (Keynote: slide navigator, presenter notes, inspector).
- Keep the selection highlighted in every pane on the way to the detail view so people stay oriented.
- Consider drag and drop between panes to move content across levels.

Platform notes:
- iOS: use in regular width, not compact (for example not iPhone portrait).
- iPadOS: 2 vertical panes (Mail) or 3 (Keynote). Design for narrow, compact and intermediate widths, since windows resize fluidly, and make navigation between panes logical at each width.
- **macOS**:
  - Panes can be split vertically, horizontally or both, with draggable dividers.
  - Set sensible min and max pane sizes so the divider never shrinks out of sight.
  - Let people hide panes when it helps (Keynote can hide the navigator and notes to focus on editing).
  - Offer several ways to bring a hidden pane back: a toolbar button and a menu command with a keyboard shortcut.
  - Prefer the thin divider, **1 point** wide. Use a thicker one only when strong row lines on both sides would hide a thin divider.
- tvOS: good for filtering (a category list in the primary pane, results in the secondary). Default split is **1/3 primary, 2/3 secondary**, or 1/2 and 1/2. Use one title over the whole split view, not per pane. Center the title when the secondary pane is a collection, and place it above the primary pane when the secondary is a single main view.
- visionOS: prefer a split view over a new window for supplementary info. Use a sheet for a small, must-finish task.
- watchOS: shows either the list or the detail full screen. Open to the most relevant detail (by location, time or recent activity). Put multiple detail pages in a vertical tab view scrolled with the Digital Crown, with a page indicator.

**For a Windows desktop app:** Use a 3-pane layout (navigation, list, details or inspector) with 1 px dividers, sensible min and max widths, and persisted sizes. Every collapsible pane should be restorable from a toolbar button, a View menu item and a shortcut, and the selection stays highlighted in each pane.

## Tab views

- Mutually exclusive panes in the same area, switched by a tabbed control.
- Use for closely related content. The look implies enclosure, so tabs should feel like siblings.
- Controls in a pane affect only that pane. Panes are self-contained.
- Label each tab with what its pane holds: nouns or short noun phrases (sometimes a verb), title case.
- Don't use a pop-up button to switch panes. Tabs take 1 click instead of 2 and show all options at once. A pop-up is fine only when there are too many panes for tabs.
- **No more than 6 tabs.** At 6 or more, use something else (for example a pop-up menu of view options).

Anatomy:
- The tabbed control sits centered on the top edge of the content area. It can be hidden when the app switches panes programmatically. Then the area can be borderless (solid or transparent), bezeled, or bordered with a line.
- Inset the tab view with a margin of window body on all sides. This looks clean and leaves room for unrelated controls. Running it to the window edges is unusual.

Platform notes:
- macOS feature. Not supported on iOS, iPadOS, tvOS, visionOS. On iOS and iPadOS use a segmented control instead.
- watchOS: tab views appear as page controls next to the Digital Crown.

**For a Windows desktop app:** In-page tabs (for example a recipe's Triggers, Steps and Settings) should be 6 or fewer, title-case nouns, with each tab's controls affecting only that tab, and inset from the page edges. Use a dropdown only when the count genuinely exceeds what tabs can hold.

## Navigation and search

- Hub page listing: Path controls, Search fields, Sidebars, Tab bars, Token fields.

**For a Windows desktop app:** Not applicable (index page only).

## Path controls

- macOS only. Shows the file system path of the selected item (Finder View > Show Path Bar, at the bottom of the window, showing the selected item or the window's folder).
- **Standard style**: a linear list of root disk, parent folders and the item, each with icon and name. When too long, it hides the names between the first and last items. If editable, people can drop an item onto it.
- **Pop-up style**: shows the selected item's icon and name, and clicking opens a menu of the root, parents and item. If editable, the menu adds a Choose command, and drag-and-drop also works.
- Place it in the window body, not in the toolbar or status bar (Finder's sits at the bottom of the body, not in a status bar).

Platform notes:
- Not supported on iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** For file pickers (sounds, media, scripts), show the chosen path as a breadcrumb that collapses its middle parts when long and accepts a dropped file, placed in the form body rather than a status bar.

## Search fields

- An editable field with a Search icon, a Clear button and placeholder text. Can use a scope bar and tokens to refine.

Best practices:
- Placeholder text tells people what they can search, reinforcing scope.
- Start searching as people type, so results refine continuously.
- Show suggestions: recent searches before typing, predictive suggestions while typing.
- Simplify results: most relevant first, grouped into categories.
- Let people filter results, for example with a scope bar in the results area.

Scope bars and tokens:
- **Scope bar**: filters between clearly defined categories, broad to narrow (Mail: all mailboxes vs current mailbox).
- Default to the broader scope and let people narrow it.
- **Token**: a search term wrapped as one selectable, editable item that filters other terms (a specific contact in Mail, photos in Messages).
- Pair tokens with suggestions so people discover which tokens exist.

Platform notes:
- iOS: 3 entry points: a tab in the tab bar, a toolbar (bottom or top), or inline with content.
  - Search tab, **standard style**: looks like other tabs and opens a search landing page with suggestions and categories. Good for discovery-heavy apps (Apple TV).
  - Search tab, **button style**: separate button that focuses the field and keyboard right away, then returns to the previous tab on exit. Good for quick lookups.
  - Toolbar: bottom as a field or button that animates into a field above the keyboard. Top (navigation bar) as a button. Prefer the bottom when there's room and search is a priority (Settings alone, Mail and Notes alongside other controls). Use the top when bottom content matters (Wallet passes) or there's no bottom toolbar.
  - Inline: when search applies to one view and placement shows that (Music library filter). Put it above the list it searches and consider pinning it to the top toolbar when scrolling.
- **iPadOS and macOS** (kept consistent between them):
  - Default: search field on the **trailing side of the toolbar**, especially for split-view apps searching across columns (Mail, Notes, Voice Memos) or filtering the detail view (Freeform).
  - Search at the **top of the sidebar** when it filters the sidebar itself (Settings), separating it from a rich detail view.
  - A dedicated search item in the sidebar or tab bar when search needs room for suggestions and categories (Music, TV).
  - In a dedicated search area, focus the field immediately on arrival (except iPad with only the on-screen keyboard).
  - Handle window resizing: the field resizes fluidly. In compact widths keep search where it's most useful (Notes and Mail move it above the content list).
- tvOS: a dedicated search screen with keyboard and results below. Offer popular, contextual and recent suggestions, since typing is painful.
- watchOS: tapping opens full-screen text input, returning on Cancel or Search.
- No extras for visionOS.

**For a Windows desktop app:** Put global search at the trailing end of the top bar and per-list filters directly above their list. Filter live as the user types, with placeholder text naming what's searchable ("Search recipes, steps, variables"). Show recent searches, group results by type, and default to all categories with scope chips to narrow.

## Sidebars

- On the leading side. Navigates between app areas or top-level collections (folders, playlists). Needs lots of space both ways. When space is tight, a tab bar may be better, or a tab bar style that converts into a sidebar.

Best practices:
- Let rich content extend beneath the sidebar (it floats on the glass layer in iOS, iPadOS and macOS), by horizontal scrolling or a background extension effect that mirrors and blurs adjacent content under it. An image stopping hard at the sidebar edge is the wrong way.
- Let people customize which items appear and in what order.
- Group a lot of content with disclosure controls to keep the height manageable.
- Use familiar symbols for items. Make custom icons as custom symbols, not bitmaps.
- Let people hide the sidebar using familiar interactions (iPad edge swipe, a Mac show and hide button, View menu Show Sidebar and Hide Sidebar). Don't hide it by default, so it stays discoverable. visionOS windows usually widen for it, so hiding is rarely needed.
- **No more than 2 levels of hierarchy.** Deeper data gets a split view with a content list between the sidebar and the detail.
- With 2 levels, give each group a short, descriptive title with no extra words.
- Icon color: icons default to the app accent color. On macOS users pick a system accent and expect all sidebar icons to follow it. Fixed colors are fine sparingly when they carry meaning (Mail's VIP icon is yellow).

Platform notes:
- iOS, iPadOS: the adaptable style lets you start as a sidebar or tab bar, with a button to switch. It adapts to rotation and resizing. Consider a tab bar first, since it leaves more room for content, and use its sidebar mode for less-used areas.
- **macOS**:
  - Sidebar row height, text and glyph size come in 3 sizes: small, medium, large. The user can change it via the sidebar icon size in General settings.
  - Consider auto-collapsing the sidebar when the window shrinks (Mail does).
  - Don't put critical info or actions at the bottom of the sidebar, because windows often get moved so the bottom edge is offscreen.
- visionOS: for deep hierarchies, put a sidebar inside a tab, and never let sidebar selections switch the active tab.
- No extras for tvOS. Not supported on watchOS.

**For a Windows desktop app:** Keep the main sidebar to 2 levels with short group titles, let users reorder or pin items, and collapse it automatically on narrow windows, with a toggle button and View menu item to bring it back. Keep anything critical (live status, the Go Live control) out of the very bottom of the sidebar, and let icons follow the theme accent except for a few deliberately colored ones.

## Tab bars

- Navigates between top-level sections and keeps each section's own navigation state when switching.

Best practices:
- For navigation only, never actions. Actions on the current view go in a toolbar.
- Keep it visible across sections so people know where they are. The only exception is a modal covering it temporarily.
- Use only as many tabs as needed. Fewer tabs are easier. For complex structures use a sidebar or a tab bar that adapts to one.
- Avoid overflow: on iOS and iPadOS extra tabs fold into a More tab, which hides content. Limit when that can happen.
- Never disable or hide tab buttons when their content is unavailable, because it makes the UI feel unstable. Show the empty section and explain why.
- Include labels, single words where possible.
- Use symbols for scalable icons, and prefer filled icons. Compact layout puts icons above labels. Regular layout puts them side by side.
- Badges (red oval, white number or exclamation point) only for critical new info, or they lose meaning.
- Don't give tab labels a color similar to the content background. Over colorful content use a monochrome bar or a clearly different accent.

Platform notes:
- iOS: floats at the bottom on a glass background. With an accessory (Music MiniPlayer) it can minimize on scroll down, with the accessory moving inline, and returns on tab tap or scroll to top. A dedicated search tab can sit at the trailing end.
- iPadOS: sits near the top. It can be fixed or convertible to a sidebar. Prefer a tab bar. Allow customizing tabs (Music lets you pin a playlist), with a default of **5 or fewer** for continuity between compact and regular sizes.
- tvOS: customizable background tint, color or image, fonts (including a different selected font), selected and unselected tints, and extra icons like settings and search. Translucent by default with only the selected tab opaque, which gets a drop shadow when focused. Height **68 pt**, top edge **46 pt** from the top of the screen, and both are fixed. Overflow fades on the right edge, and on the left too once scrolling. The bar scrolls offscreen for single-view tabs but stays pinned above split views. Menu on the remote always returns focus to the bar. Live-viewing apps order tabs: live content, then recorded (cloud DVR), then other.
- visionOS: always vertical, fixed to the window's leading side, expanding when looked at (can temporarily cover content). Give every tab a symbol and a short label. A sidebar can live inside a tab, but its selections must not switch tabs.
- No extras for macOS. Not supported on watchOS.

**For a Windows desktop app:** Top-level navigation never greys out or hides a section. An empty Rewards or Connections page stays reachable and explains what to do next. Count badges are reserved for things that need attention (errors, failed sends), and actions live in a per-page toolbar, not in the nav.

## Token fields

- macOS text field that turns typed text into tokens (Mail recipients). Tokens can be selected, dragged to reorder or moved to another field. Suggestions can appear while typing, and picking one inserts a token. Each token can have a context menu (edit the name, mark as VIP, show the contact card). Tokens can also represent search terms.
- Add a context menu with useful info or options on each token.
- A comma converts text to a token by default. Consider adding other triggers, such as Return.
- Suggestions appear immediately by default. Consider a delay, since instant suggestions can distract while typing.

Platform notes:
- Not supported on iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** Fields that take multiple values (allowed users, command aliases, tags, %variables%) should become chips on comma or Enter, offer suggestions after a short delay, and give each chip a right-click menu (edit, remove, details) plus drag to reorder.

## Status

- Hub page listing: Activity rings, Gauges, Progress indicators, Rating indicators.

**For a Windows desktop app:** Not applicable (index page only).

## Activity rings

- Shows one person's daily Move, Exercise and Stand progress. watchOS always shows 3 rings. iOS shows all 3 with a paired watch, otherwise just the Move ring (estimated from steps and workouts from other apps), so history can mix both styles.
- Show them when relevant (health or fitness apps, especially ones that write to HealthKit), for example on workout metric screens or end-of-workout summaries.
- Only for Move, Exercise and Stand. Never reuse or alter them for other data, and never show that data in another ring-like element.
- One person only, and make it clear whose (label, photo or avatar).
- Fixed appearance everywhere:
  - Never change ring colors (no filters, no opacity changes).
  - Always on a black background.
  - Prefer enclosing rings and background in a circle by setting the container's corner radius, not a circular mask.
  - Keep black visible around the outer ring. Add a thin black stroke if needed, with no gradient, shadow or effects.
  - Scale appropriately so they don't look out of place.
  - Adapt the surrounding UI to the rings, never the reverse.
- Matching text colors for ring labels and current or goal values: Move **RGB 250, 17, 79**. Exercise **RGB 166, 255, 0**. Stand **RGB 0, 255, 246**.
- Outer margin must be at least the gap between rings, and nothing may crop or intrude on it.
- Separate other ring-like elements with padding, lines, labels, color or scale.
- Don't send notifications repeating what the Activity app sends, and don't put rings in notifications. Referencing progress in your own unique way is fine.
- Not decoration, not branding (no use in labels, backgrounds, app icons or marketing).

Platform notes:
- iOS through HKActivityRingView. No extras for iPadOS, watchOS. Not supported on macOS, tvOS, visionOS.

**For a Windows desktop app:** Not applicable (Apple fitness only). The general lesson: if a visual stands for one specific metric, never reuse its look for something else.

## Gauges

- Shows a value within a range. Can add context like labeled min and max and a color spectrum (a temperature gauge).
- Circular or linear path. **Standard** style shows an indicator at the value. **Capacity** style fills up to the value. An **accessory** variant looks like watchOS complications (for Lock Screen widgets).
- Write short labels for the current value and both ends of the range. Screen readers read visible labels.
- A gradient fill can communicate meaning (red to blue for hot to cold).

Platform notes:
- **macOS** also has a **level indicator** with styles for capacity, rating, and (rarely) relevance.
  - Capacity **continuous**: a translucent horizontal track filled by a solid bar. Use it for large ranges.
  - Capacity **discrete**: a row of equal rectangular segments, one per unit of capacity, each fully filled or empty, never partial. Large ranges make the segments too small.
  - Default fill is green. You can change color at thresholds (very low, very high, past halfway) for the whole bar, or use the tiered state for several colors in one bar (example: first 1/8 red, next 3/8 yellow, next 1/4 green, last 1/4 empty).
  - Relevance: a shaded bar, for example on search results to compare relevance.
- No extras for iOS, iPadOS, visionOS, watchOS. Not supported on tvOS.

**For a Windows desktop app:** Meters such as API rate limit, queue depth, Premium usage limits or goal progress should label the current value and both ends ("3 of 10 recipes"). Use segments for small counts and a continuous bar for big ranges, and shift color at meaningful thresholds while keeping a text value so color is never the only signal.

## Progress indicators

- Tell people the app isn't stuck. Always transient: shown during the operation, gone when done.
- **Determinate**: known length (file conversion). Bars fill from leading to trailing. Circles fill clockwise.
- **Indeterminate** (activity indicator, spinner): unknown length (loading, syncing). All platforms have the spinning circle. macOS also has an indeterminate bar.

Best practices:
- Prefer determinate, because it lets people decide to wait, come back later or give up.
- Report advancement accurately and evenly. 90% in 5 seconds then the last 10% in 5 minutes feels broken or deceptive.
- Keep it moving. A frozen indicator reads as a frozen app. If something stalls, say what's wrong and what to do.
- Switch an indeterminate bar to determinate once the duration is known.
- Never switch between spinner and bar, because their different shapes and sizes jar the layout.
- An optional description must be accurate and short. Avoid vague words like "loading" or "authenticating".
- Put progress in a consistent place.
- Offer Cancel when stopping is harmless. Add Pause too if cancelling would lose work (a partial download).
- If cancelling loses progress, confirm with an alert offering to cancel or resume.

Platform notes:
- iOS, iPadOS: pull-to-refresh is a hidden spinner revealed by dragging down. Still refresh automatically on a schedule, and don't make people trigger every update. A refresh title is optional, should give real info (Podcasts shows the last update time), and should never explain how to refresh.
- **macOS**: indeterminate can be a bar or a spinner. Prefer a spinner for background tasks or tight spaces (inside a text field, next to a button). Don't label a spinner, since the user just started the action.
- watchOS: white on the background by default, and you can tint it.
- No extras for tvOS, visionOS.

**For a Windows desktop app:** Long jobs such as imports, backups, OBS connects or exports should show a determinate bar with a specific description ("Importing 12 of 40 recipes"), a Cancel button, and a warning before cancelling discards work. Small background work, such as a platform reconnecting, gets an unlabeled inline spinner next to its control, and a stall turns into an Activity message that says what to do.

## Rating indicators

- macOS. A row of symbols (stars by default) showing a rank. No partial symbols: values round to whole symbols. Spacing is fixed, and symbols never stretch or shrink to fill width.
- Let people change ratings inline in lists, without a separate edit screen.
- A custom symbol in place of the star must be clearly a rating, because the star is what people recognize.

Platform notes:
- No extras for macOS. Not supported on iOS, iPadOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** If anything is rated or prioritized (favorite recipes, sound priority), edit it inline in the list with whole stars at fixed spacing, and keep the star unless another symbol is unmistakable.
