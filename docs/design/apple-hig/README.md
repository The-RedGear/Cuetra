# Apple Human Interface Guidelines: study notes

All 172 pages of developer.apple.com/design/human-interface-guidelines, read in full on 2026-12-29 and written up in our own words, with every concrete number kept. Each page section ends with "For a Windows desktop app", meaning what carries over to Cuetra. This is a reference, not Cuetra policy: where it conflicts with `docs/STATUS.md`, AGENTS.md or the approved art direction, those win.

| File | Pages |
| --- | --- |
| [00-priority-pages](notes/00-priority-pages.md) | Design principles, Layout, Materials, Typography, Color, Accessibility, Motion, Writing |
| [01-getting-started](notes/01-getting-started.md) | Getting started, designing for iOS, iPadOS, macOS, tvOS, visionOS, watchOS, games, iPhone Duo |
| [02-foundations](notes/02-foundations.md) | App icons, Branding, Dark Mode, Icons, Images, Inclusion, Immersive experiences, Privacy, Right to left, SF Symbols, Spatial layout |
| [03-patterns-a](notes/03-patterns-a.md) | Charting data, Collaboration, Drag and drop, Entering data, Feedback, File management, Full screen, Launching, Live-viewing apps, Loading, Accounts, Notifications |
| [04-patterns-b](notes/04-patterns-b.md) | Modality, Multitasking, Offering help, Onboarding, Audio, Haptics, Video, Printing, Ratings, Searching, Settings, Undo and redo, Workouts |
| [05-components-layout-nav-status](notes/05-components-layout-nav-status.md) | Charts, image, text and web views, boxes, collections, column views, disclosure, labels, lists and tables, lockups, outline views, split views, tab views, path controls, search fields, sidebars, tab bars, token fields, activity rings, gauges, progress, ratings |
| [06-components-menus-presentation](notes/06-components-menus-presentation.md) | Activity views, buttons, context, dock and edit menus, quick actions, menus, ornaments, pop-up and pull-down buttons, menu bar, toolbars, action sheets, alerts, page controls, panels, popovers, scroll views, sheets, windows |
| [07-components-input-system](notes/07-components-input-system.md) | Color wells, combo boxes, digit entry, image wells, pickers, segmented controls, sliders, steppers, text fields, toggles, virtual keyboards, app shortcuts, complications, controls, Live Activities, notifications, snippets, status bars, Top Shelf, watch faces, widgets |
| [08-inputs](notes/08-inputs.md) | Action button, Pencil, Camera Control, Digital Crown, eyes, focus and selection, game controls, gestures, motion sensors, keyboards (full shortcut table), nearby interactions, pointing devices, remotes |
| [09-technologies-a](notes/09-technologies-a.md) | AirPlay, Always On, App Clips, In-App Purchase, Apple Pay, AR, CareKit, CarPlay, Game Center, Generative AI, HealthKit, HomeKit, iCloud, ID Verifier |
| [10-technologies-b](notes/10-technologies-b.md) | iMessage apps, Live Photos, Mac Catalyst, Machine learning, Maps, NFC, Photo editing, ResearchKit, SharePlay, ShazamKit, Sign in with Apple, Siri, Tap to Pay, VoiceOver, Wallet |

## The ideas that run through every page

1. **Eight principles:** Purpose, Agency, Responsibility, Familiarity, Flexibility, Simplicity (which is not minimalism), Craft, Delight (which is not decoration).
2. **Hierarchy comes from order, alignment, grouping and disclosure.** Most important items go top and leading. Advanced options sit under one labeled expander. Navigation (sidebar, tabs) only moves between sections, and actions live in a toolbar.
3. **Same features at every size.** A narrow window shows less, never does less. Panes collapse but can always be brought back, and the layout is remembered between launches.
4. **Every command has a permanent home** (the menu bar on Mac) plus keyboard access. Context menus, toolbars and hover buttons are shortcuts to it, never the only route. Standard shortcuts are never repurposed.
5. **Prominence is scarce.** One or two accent-filled actions per view, and the default button is never destructive. Color carries one meaning and is never the only signal.
6. **Interrupt in proportion to importance.** Status goes inline, next to its object. Alerts are only for critical, actionable problems. Warn only before an unexpected, permanent loss, and otherwise rely on undo. Never more than one modal at a time, and nothing that auto-dismisses on a timer is the only record.
7. **Honest progress and state.** Show the layout right away and keep the rest of the app usable while things load. Use determinate progress with a specific description and offer Cancel. Autosave, and restore state on relaunch.
8. **Words:** a fixed term list and voice. Buttons are verbs that name the result ("Order", not "OK"). No "we", no "oops", no blame. Errors sit next to the problem and say how to fix it. Every empty state gives a next step and a button.
9. **Accessibility numbers:** text contrast 4.5:1 (3:1 for 18pt+ or bold). Text scales to 200%. macOS body text 13pt (minimum 10), controls 28x28 (minimum 20x20), about 12pt padding around bordered controls and 24pt around bare ones. Full keyboard operation and labels for screen readers. Respect reduce-motion settings.
10. **Motion is purposeful, brief, cancelable and optional.** It never plays on frequent interactions and never makes people wait.
11. **Trust:** ask for permissions, accounts and data at the moment a feature needs them, with a one-line reason. Show value before any paywall, show price and renewal plainly, and make cancelling easy. AI features are labeled, correctable, undoable and always have a manual alternative.
