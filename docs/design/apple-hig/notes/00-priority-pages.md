# Apple HIG study notes: priority pages

Pages: Design principles, Layout, Materials, Typography, Color, Accessibility, Motion, Writing. Read in full on 2026-12-29 from developer.apple.com/design/human-interface-guidelines. Notes are a digest in our own words, not a copy.

# Batch summary

- Eight principles anchor everything: Purpose, Agency, Responsibility, Familiarity, Flexibility, Simplicity, Craft, Delight. They are tools to weigh tradeoffs, not rules.
- Hierarchy comes from order (top, leading side first), alignment, indentation, grouping, and progressive disclosure. Keep functionality the same at every window size, only change how much is visible.
- Controls float in their own layer above content. Do not put the "control" material inside content, and use effects sparingly.
- Color is semantic: one meaning per color, every color has light, dark, and high-contrast variants, and color is never the only signal.
- Accessibility numbers: 4.5:1 contrast for text up to 17pt, 3:1 for 18pt+ or bold. Desktop controls 28x28 default, 20x20 minimum. Text should scale to 200%.
- Motion must have a purpose, be brief, be cancelable, be optional, and avoid frequent interactions. Respect Reduce Motion by swapping slides for fades.
- Writing: pick a voice and a term list, vary tone by situation, use verbs on buttons, no "we", no "oops", errors say how to fix it and sit next to the problem, empty states give the next step.

---

## Design principles

Reintroduced June 8, 2026. Each principle has a one-line idea and a few specifics.

- **Purpose (make something meaningful):** know what the product is for and keep asking if the design serves it. Focus on the most important features and make them excellent. Look at existing solutions and do not just rebuild them; find what sets you apart.
- **Agency (let people do it their way):** get people straight to the task, stay unobtrusive. Do not lock people into flows or modes; any guided flow must be skippable or escapable. Build forgiveness in: undo, return to a previous state, no lost time or work.
- **Responsibility (act in people's interest):** be transparent from the first interaction about what the product does and why. Explain every permission request. Collect only what is needed, anticipate misuse, put protections in.
- **Familiarity (build on what people know):** reuse real-world and software concepts. Once a look or behavior is established, apply it everywhere. Always give clear feedback: show availability, show change, use system patterns for alerts and choices.
- **Flexibility (adapt to contexts):** design for everyone, accessibility from the start. Keep controls in predictable positions as layouts adapt; use natural animation to ease transitions. Support many inputs (keyboard, pointer, touch, voice). Give each platform equal care.
- **Simplicity (clear and direct):** simplicity is not minimalism. Keep important things close and let the rest fall away. Use the exact words needed. Establish hierarchy with recognizable controls and consistent structure so people know where they are and what comes next.
- **Craft (care about details):** deliberate decisions in visuals, animation, wording, and audio. Prototype early, discard what fails, test in real settings for durability and performance. Shipping is not the finish line; keep the product current.
- **Delight (make it human):** decide the emotion you want (energize, calm, thrill). Create defining moments, even in an error message. Delight is not decoration; never let it get in the way of the task. Delight is the sum of freedom, safety to explore, familiar metaphors, and smooth transitions.

**For a Windows desktop app:** Use these eight as the review checklist for any new page. "Agency" means every wizard or onboarding flow needs a skip or exit and every destructive action needs undo. "Simplicity is not minimalism" supports keeping key controls visible rather than hiding everything.

## Layout

**Visual hierarchy**
- Put the most important items at the top and on the leading side (left in left-to-right languages). Prefer standard components so right-to-left flips automatically.
- Alignment tells people things are related; indentation tells them something is subordinate. Use both deliberately.
- Group related items with negative space, container shapes, or separator lines.
- Progressive disclosure: disclosure triangles, menus, nested views, or scrollable sections to reduce what shows at first.
- Separate controls from content. Apple now uses Liquid Glass for the control layer and a "scroll edge effect" (blur and fade where content scrolls under controls) instead of putting a solid or semi-opaque fill behind controls. Full-bleed background content should extend under sidebars and toolbars.
- If a sidebar or inspector would hide an important part of a background image, a "background extension" effect mirrors and blurs the image beneath the sidebar.

**Adaptability**
- Things to handle: window and screen sizes, orientation, aspect ratio, external displays, resizable windows, text-size changes, locale (direction, date and number formats, text length).
- Layout should stay familiar when resizing or moving to another display. Respect safe areas, margins, layout guides.
- Prepare for big text: side-by-side views may need to stack vertically, rows grow taller, single-line rows wrap to multiple lines.
- Test the largest and smallest layouts first, plus localizations and text sizes.
- Background art: never distort aspect ratio; scale to fill, and expect very wide or very tall windows.

**Size classes (iOS and iPadOS)**
- Each axis is compact or regular. Decide layout from available space, never from device type or orientation.
- Consider every combination.
- **Keep functionality identical across sizes**; only the amount visible changes. With more room, switch a tab bar to a sidebar or pull items out of an overflow menu. Keep the layout recognizable to the platform even when resized.

**Guides and safe areas**
- Layout guides give standard margins and limit text width for readability. Safe areas avoid hardware and bars.

**Platform notes**
- macOS: do not put controls or critical info at the bottom of a window (people drag windows partly off screen). Avoid content behind the camera housing at the top edge.
- tvOS: safe area inset 60pt top and bottom, 80pt sides. Grids use 40pt horizontal spacing and at least 100pt vertical spacing. Unfocused content widths: 2 columns 860pt, 3 is 560, 4 is 410, 5 is 320, 6 is 260, 7 is 217, 8 is 184, 9 is 160. Extra spacing above titled rows; consistent spacing; partially hidden items equal width on both sides.
- visionOS: support resizing; keep content centered at very large sizes; min and max sizes are fine to prevent overlap but not to block resizing. Use 3D sparingly and inset. Supplemental content goes in an adjacent window, not an ornament. Button centers at least 60pt apart.
- watchOS: no more than 3 glyph buttons or 2 text buttons in a row. Autorotate views meant to be shown to others (like a QR code).

**For a Windows desktop app:** Never put the only copy of a critical control (like Save or Go live) at the bottom edge. When the window gets narrow, collapse a sidebar to icons or move items into a "More" menu, but never remove a feature. Test every page at the minimum window size and at 200% text scaling.

## Materials

- A material creates depth by letting background color pass through, separating foreground (text, controls) from background.
- Two kinds: **Liquid Glass** (a functional layer for controls and navigation that floats above content) and **standard materials** (blur, vibrancy, blend modes for structure inside the content layer).

**Liquid Glass**
- Never in the content layer. Exception: transient controls like sliders and toggles take on the glass look only while being used.
- Use sparingly on custom controls; limit to the most important functional elements, since overuse distracts from content.
- Two variants: **regular** (blurs and adjusts luminosity, used by most system parts, use when legibility is at risk or there is a lot of text, like alerts, sidebars, popovers) and **clear** (very translucent, only over rich media like photos and video).
- With clear glass over bright content, add a dark dimming layer at **35% opacity**. Over dark content or media players with their own dimming, skip it.
- Reduce Transparency and Increase Contrast settings change how glass looks.

**Standard materials**
- Choose by meaning and intended use, never by the color it happens to give, since system settings change appearance.
- Put vibrant (system-adjusted) colors on top of materials for legibility. A plain gray icon on a translucent button can vanish.
- Thicker (more opaque) materials give better contrast for small text and fine detail. Thinner ones keep more context visible.

**Platform notes**
- iOS and iPadOS: four standard materials: ultraThin, thin, regular (default), thick. Vibrancy levels for labels: label, secondary, tertiary, quaternary. Fills: fill, secondary, tertiary. One separator vibrancy. Avoid quaternary labels on thin and ultraThin (contrast too low).
- macOS: several purpose-named materials, vibrant versions of all system colors. Two blending modes: behind window and within window. Test where vibrancy actually helps.
- tvOS: glass on navigation and focused items. ultraThin for full-screen light views, thin for light overlays, regular for overlays, thick for dark overlays.
- visionOS: windows use a fixed "glass" material, no separate dark mode. Prefer translucency over opaque fills. Thin material for interactive and selected items, regular to separate sections like a sidebar, thick for a dark element over regular. Three vibrancy levels: label (standard), secondary (footnotes, subtitles), tertiary (inactive only).
- watchOS: keep the default material backgrounds on full-screen modals.

**For a Windows desktop app:** Treat the navigation and toolbar layer as visually distinct from the content (Windows has Mica and Acrylic as rough analogues). Use translucent or tinted surfaces only for a few key chrome elements, never on cards in the content area. Whenever text sits on a translucent or tinted surface, check its contrast in both themes.

## Typography

**Legibility**
- Default and minimum sizes: iOS and iPadOS 17pt and 11pt. **macOS 13pt and 10pt.** tvOS 29 and 23. visionOS 17 and 12. watchOS 16 and 12.
- Thin fonts need bigger sizes. Avoid Ultralight, Thin, Light; prefer Regular, Medium, Semibold, Bold.
- Test in context; if hard to read, go bigger, raise contrast, or add a background shape behind text (for example, a label over busy art).

**Hierarchy**
- Use weight, size, and color for hierarchy, and keep the relative hierarchy intact when text size changes.
- Use as few typefaces as possible.
- When text grows, grow what matters (content), not everything (tab titles do not need to grow).

**System fonts**
- SF (sans, with Pro, Compact, Mono, and several script variants, plus rounded versions) and New York (serif). Variable fonts with dynamic optical sizing; weights from Ultralight to Black; SF widths include Condensed and Expanded. SF Symbols match text weights.
- Text styles bundle weight, size, and leading into a hierarchy. Use them; modify with traits like bold or loose and tight leading. Loose leading for wide columns and long passages; tight leading only for short text in constrained rows; **never tight leading at 3 or more lines**.
- Do not embed system fonts; reference them. In mockups, apply tracking values (the system does it automatically in a running app).

**Custom fonts:** must be legible at the minimum sizes and must support the same accessibility behaviors (text scaling, Bold Text).

**Dynamic Type** (not on macOS)
- Layout must adapt to every size. Meaningful icons grow with text. Minimize truncation: show as much at the largest accessibility size as at the largest standard size. Do not truncate in scrollable areas unless there is a way to read the rest.
- At large sizes, stack text above secondary items (glyphs, timestamps) and reduce column count.
- Keep primary items at the top regardless of size.

**macOS built-in text styles** (size / line height, weight, emphasized weight)
- Large Title 26/32 Regular (Bold). Title 1 22/26 Regular (Bold). Title 2 17/22 Regular (Bold). Title 3 15/20 Regular (Semibold).
- Headline 13/16 **Bold** (Heavy). Body 13/16 Regular (Semibold). Callout 12/15 Regular (Semibold). Subheadline 11/14 Regular (Semibold).
- Footnote 10/13 Regular (Semibold). Caption 1 10/13 Regular (Medium). Caption 2 10/13 **Medium** (Semibold).
- macOS also offers font variants that match system controls: control content, label, menu, menu bar, message, palette, title bar, tooltips, user document, user fixed pitch, bold system, system.

**iOS default ("Large") Dynamic Type** (size / leading): Large Title 34/41, Title 1 28/34, Title 2 22/28, Title 3 20/25, Headline 17/22 Semibold, Body 17/22, Callout 16/21, Subhead 15/20, Footnote 13/18, Caption 1 12/16, Caption 2 11/13. Scale runs xSmall (Body 14) to xxxLarge (Body 23), then AX1 to AX5 (Body 28, 33, 40, 47, 53). Emphasized weights: Bold for titles, Semibold for the rest.

**tvOS styles**: Title 1 76/96, Title 2 57/66, Title 3 48/56, Headline 38/46, Subtitle 1 38/46, Callout 31/38, Body 29/36, Caption 1 25/32, Caption 2 23/30 (mostly Medium weight).

**watchOS**: SF Compact (Rounded in complications). Default Body 16/18.5 on 40 to 42mm watches; scale from xSmall to AX3.

**Tracking (SF Pro and macOS, in 1/1000 em)**: positive below 12pt (+41 at 6pt, +12 at 10pt, +6 at 11pt), 0 at 12pt, negative from 13pt to 23pt (-6 at 13pt, -26 at 17pt, -23 at 20pt, -4 at 23pt), positive again from 24pt (+14 around 28 to 30pt), tapering to 0 at 80pt+. New York runs the opposite way at large sizes (down to -18 at 220pt+). Rounded fonts track wider.

**visionOS**: prefer 2D text; bold text when not on a background (no shadows); billboard labels so they face the viewer; bolder body and title styles plus Extra Large Title 1 and 2.

**For a Windows desktop app:** A Windows-equivalent scale: body around 13 to 14px with a 16 to 20px line height, never below about 10 to 11px, and headings built from weight steps as much as size steps. Do not use Light or Thin weights for UI text. Supporting Windows text scaling means rows grow and wrap rather than clip, and icons that carry meaning scale too.

## Color

**Best practices**
- One color, one meaning. If the brand color marks interactive things, do not use it on static text.
- Every color must work in light, dark, and increased contrast. Custom colors need light and dark variants plus a higher-contrast version of each. Provide both even if the app ships in one appearance.
- Test under bright and dim lighting (bright rooms mute colors, dark rooms make them pop) and on different displays and color profiles (sRGB vs P3; True Tone shifts white point).
- Artwork and translucency change how nearby colors read; adjust nearby UI colors accordingly (Maps uses dark UI over satellite imagery).
- If people pick colors, use the system color picker.

**Inclusive color**
- Never color alone for meaning, interactivity, or state: add labels or glyph shapes.
- Watch contrast and color-blind pairings.
- Colors mean different things in different cultures (red is a gain in Chinese stock apps, a loss in English).

**System colors**
- Do not hard-code system color values; they change between releases.
- Dynamic system colors are named by purpose (background levels, label, link, separator), not appearance. Do not repurpose them (separator color is not a text color).

**Liquid Glass color**
- Glass has no color by default; it picks up content behind it. You can tint it like stained glass to emphasize a primary action (the system does this for prominent buttons).
- Use color on glass sparingly: status indicators and primary actions only. Tint the background of a primary button rather than its text. **Do not tint the backgrounds of several controls.**
- Over colorful backgrounds, keep toolbars and tab bars monochrome or pick a clearly different accent. Over mostly monochrome content, the brand color makes a good accent.
- Keep the resting state (top of a scroll view) fully legible even if colorful content later scrolls under controls.

**Color management**
- Embed color profiles in images; sRGB is accurate on most displays. Use Display P3 at 16 bits per channel PNG for wide color. Provide separate assets per color space if similar P3 colors or gradients clip on sRGB.

**iOS backgrounds:** two sets (system and grouped), each with primary (whole view), secondary (groups inside it), tertiary (groups inside groups). Foreground: label, secondary, tertiary, quaternary label, placeholder text, separator, opaque separator, link.

**macOS dynamic colors** (named by role): alternate selected control text, alternating content backgrounds (row striping), control accent (the user's chosen accent), control background (large elements like tables), control, control text, disabled control text, find highlight, grid, header text, highlight, keyboard focus indicator, label, link, placeholder text, quaternary, secondary, tertiary label, selected content background, selected control, selected control text, selected menu item text, selected text background, selected text, separator, shadow, text background, text, under page background, unemphasized selected content and text (for non-key windows), window background, window frame text.
- App accent color (macOS 11+): applies to buttons, selection, sidebar icons when the user's accent setting is "multicolor"; otherwise the user's choice overrides it, except fixed-color sidebar icons that carry meaning.

**Other platforms:** tvOS: limited palette coordinated with the logo; do not rely on color for focus (use scale and motion). visionOS: color sparingly on glass, prefer bold text and large areas for color, balance brightness in immersive scenes. watchOS: background color only when it communicates, avoid full-screen color on long-lived screens.

**System color values (light / dark, RGB):** Red 255,56,60 / 255,66,69. Orange 255,141,40 / 255,146,48. Yellow 255,204,0 / 255,214,0. Green 52,199,89 / 48,209,88. Mint 0,200,179 / 0,218,195. Teal 0,195,208 / 0,210,224. Cyan 0,192,232 / 60,211,254. Blue 0,136,255 / 0,145,255. Indigo 97,85,245 / 109,124,255. Purple 203,48,224 / 219,52,242. Pink 255,45,85 / 255,55,95. Brown 172,127,94 / 183,138,102. Increased-contrast light variants are much darker (for example green 0,137,50, yellow 161,106,0, blue 30,110,244); increased-contrast dark variants are lighter and softer.
**iOS grays (light / dark):** Gray 142,142,147 both. Gray2 174,174,178 / 99,99,102. Gray3 199,199,204 / 72,72,74. Gray4 209,209,214 / 58,58,60. Gray5 229,229,234 / 44,44,46. Gray6 242,242,247 / 28,28,30.

**For a Windows desktop app:** Build the palette as semantic tokens (background levels, label levels, separator, accent, status) with light, dark, and high-contrast values, and audit for any token used for two meanings. Only one tinted primary action per view; everything else neutral. Pair every status color with an icon or word, and respect the Windows accent and high-contrast settings.

## Accessibility

An accessible interface is intuitive (familiar, consistent), perceivable (never one channel only), and adaptable (follows system settings, allows personalization). Audit with an accessibility inspector.

**Vision**
- Let text and icons scale; target **at least 200%** enlargement (140% on watchOS).
- Use the platform default and minimum sizes (macOS 13pt and 10pt). Thin weights need larger sizes.
- Contrast (WCAG AA, used by Apple's inspector): text up to 17pt, **4.5:1**. Text 18pt and up, **3:1**. Any bold text, **3:1**. If the default scheme cannot meet this, at least provide a high-contrast scheme when Increase Contrast is on. Check both light and dark. APCA is an accepted alternative metric.
- Prefer system colors (they have accessible variants).
- Never color alone: add shapes or icons. Red-green and blue-orange pairings are the risky ones. Consider letting people customize chart or character colors.
- Label everything for the screen reader.

**Hearing**
- Never put crucial info in audio only. Offer captions, subtitles, audio descriptions, transcripts as appropriate; let people style caption text.
- Pair audio cues with haptics and with visual cues (point to where to act).

**Mobility**
- Control sizes (default / minimum): iOS 44x44 / 28x28. **macOS 28x28 / 20x20.** tvOS 66x66 / 56x56. visionOS 60x60 / 28x28. watchOS 44x44 / 28x28.
- Spacing matters as much as size: about **12pt padding around bezeled controls, about 24pt around borderless ones**.
- Simple gestures for common actions; always an on-screen alternative to a gesture (a button as well as swipe).
- Support voice control (label elements well), automation (shortcuts), and mobility tech: screen reader, full keyboard access, pointer control, switch control.

**Speech**
- Everything must work with the keyboard alone. Do not override system shortcuts.
- Support switch control.

**Cognitive**
- Simple, consistent interactions; prefer familiar gestures to custom ones.
- **Avoid auto-dismissing UI on timers**; prefer explicit dismissal.
- Games: difficulty and reaction-time accommodations.
- No autoplay audio or video without discoverable controls; offer a global opt-out.
- Respect "dim flashing lights" in video.
- Respect Reduce Motion: cut automatic and repeating animation, zooming, scaling, peripheral motion. Tighter springs, motion tied directly to gestures, no animated depth changes, fades instead of slides, no animating in and out of blur.
- Assistive Access (simplified mode): strip to core features, one interaction per screen, confirm hard-to-undo actions twice.

**visionOS:** comfort first: keep UI in the field of view, horizontal over vertical layouts, slow peripheral animation, gentle camera motion, never head-lock content, avoid large repetitive gestures.

**For a Windows desktop app:** Hit 4.5:1 for normal text in both themes, keep click targets at least about 20x20 (28x28 preferred) with breathing room, and make every feature reachable by keyboard with a visible focus ring. Toasts and notices that disappear on a timer should also be available somewhere persistent, such as an Activity log. Honor the Windows "show animations" setting and high-contrast themes.

## Motion

- Many system components animate automatically and adapt to accessibility settings and input type (glass responds more strongly to touch than to trackpad).
- **Purposeful:** never motion for its own sake; excessive animation distracts and can cause discomfort.
- **Optional:** never the only carrier of important information; back it up with audio or haptics.

**Feedback**
- Motion should be realistic and match the gesture (a view revealed by sliding down is dismissed by sliding up, not sideways).
- Brief and precise beats big and showy.
- **Avoid adding motion to frequent interactions** in apps; system controls already have subtle animation.
- **Let people cancel motion**; never force waiting for an animation, especially a repeated one.
- Animated symbols are fine where they add meaning.

**Platform capabilities**
- Games: steady 30 to 60 fps by default on each platform; let people trade visuals for performance or battery.

**visionOS:** avoid motion in peripheral vision; for large moving objects, raise translucency or lower contrast; fade out and in to relocate; do not rotate the virtual world (use instant direction changes during a quick fade); give a stationary frame of reference; avoid sustained oscillation, especially around **0.2 Hz**.
**watchOS:** layout animations include built-in easing that cannot be changed.

**For a Windows desktop app:** Keep page transitions and hover effects short (well under about 250ms) and never block input while they play. No animation on things clicked dozens of times per session, such as list rows or toggles. Every animated status, like a live pulse, also needs a static cue such as a label or icon.

## Writing

**Getting started**
- Define the app's voice from its audience; keep a list of common terms and stick to it.
- Vary tone by situation (serious for errors and payments, light for achievements).
- Be clear: cut every unneeded word, read it aloud.
- Write for everyone: plain language, no jargon, no gendered terms, localization-friendly.

**Best practices**
- Each screen has one purpose; most important info first; split multiple ideas across screens.
- Action-oriented: active voice, verbs on buttons ("Send" beats "Let's do it!"). Links describe the destination, never "Click here".
- Build language patterns and reuse them.
- Pick a capitalization style per element type (title case is formal, sentence case casual) and apply consistently.
- Multi-step flows: start with something like "Get Started", use "Continue" or "Next" consistently, finish with "Done".
- Possessives ("my", "your") are usually unnecessary ("Favorites" not "Your Favorites"). **Never "we"** ("Unable to load content" not "We're having trouble...").
- Use correct device verbs (tap vs click).
- **Empty states** give a clear next step, ideally with a button; do not put crucial info there since it disappears.
- **Errors:** prevent them first; place the message next to the problem; no blame; say how to fix it ("Choose a password with at least 8 characters" beats "That password is too short"); no "oops" or "uh-oh". If wording cannot fix a common error, redesign the interaction.
- Choose delivery by urgency: notification, alert, action sheet.
- **Settings labels:** practical names; if more is needed, describe what happens when it is on (people infer off). Link directly to a setting rather than describing where it is.
- **Text fields:** label every field, use hint text with an example ("name@example.com") or a description; show errors right beside the field, phrased as instructions ("Use only letters for your name"), never robotic ("Invalid name").

**For a Windows desktop app:** Activity and error messages should say what happened and what to do next, with no "we", no "oops", and no blame. Button labels are verbs, and each multi-step setup uses one consistent Next/Done vocabulary. Every empty list (no recipes, no events) gets a one-line next step plus a button.
