# Apple HIG study notes, batch 02: Foundations

Pages covered (12): Foundations, App icons, Branding, Dark Mode, Icons, Images, Inclusion, Immersive experiences, Privacy, Right to left, SF Symbols, Spatial layout.

These are study notes in our own words. Numbers and names come from the source pages.

# Batch summary

- Simplicity wins at every scale: app icons, interface icons, document icons and symbols should each carry one idea with a minimal number of shapes, and must stay readable down to 16x16 px.
- Consistency is a feature: one icon family with matched size, detail level, stroke weight and perspective, weights that match the adjacent text, and the same core design across every appearance and platform.
- Never hard-code colors. Use semantic, appearance-aware colors with light and dark variants. Contrast floor is 4.5:1, target 7:1 for custom colors and small text. Respect the system light or dark choice instead of adding an in-app theme toggle.
- Branding defers to content: accent color only on primary actions and status indicators, no logo sprinkled around, no splash screen as a brand moment, familiar components with standard behavior.
- Let the system do the effects. Do not bake in shadows, glows, bevels or selected states that the platform already renders, and use vector art (SVG or PDF) for anything that must scale.
- Ask for access only when a feature needs it, at the moment the person reaches for it, with a specific active-voice sentence that says why. Keep secrets in the OS secure store, never plain text.
- Write for everyone: address people as "you", define or remove jargon, drop idioms and humor that do not translate, avoid gendered and stereotyped content, and remember disability is a spectrum that includes temporary and situational cases.
- Mirroring for right-to-left is about meaning: flip things that express reading order, progress or forward and back; never flip logos, real-world objects, universal marks, photos, or the digits within a number.
- Motion and depth must earn their place: symbol animations should each communicate one specific thing, be used sparingly, and match the app's tone.
- Give people control of intensity: let them choose when to go more immersive or more focused, provide a clearly labeled exit, and prefer gentle, trackable transitions.

## Foundations

- Hub page only. Lists the 18 foundation topics: Accessibility, App icons, Branding, Color, Dark Mode, Icons, Images, Immersive experiences, Inclusion, Layout, Materials, Motion, Privacy, Right to left, SF Symbols, Spatial layout, Typography, Writing.
- Framing: these are the fundamental building blocks that every other part of the guidelines (components, patterns, platforms) relies on.

**For a Windows desktop app:** Use the same list as an audit checklist for Cuetra: every page and dialog should be checked against accessibility, color, dark and light appearance, icons, images, inclusion, layout, materials, motion, privacy, RTL readiness, typography and writing.

## App icons

Purpose: the app icon is the identity anchor that appears everywhere in the system (home screen, search, notifications, settings, share sheets).

Layer design
- Icons are built from a background layer plus one or more foreground layers. On iOS, iPadOS, macOS and watchOS the system adds Liquid Glass effects (specular highlights, refraction, translucency) that adapt to size and may change between OS versions.
- tvOS icons use 2 to 5 layers for a parallax effect when focused. visionOS icons use a background plus 1 or 2 upper layers and get system shadows and an embossed look from the upper layers' alpha.
- Tooling: Icon Composer (ships with Xcode) for iOS, iPadOS, macOS, watchOS: define background, place foreground layers, set effects, annotate default, dark and mono variants, preview across OS versions, export. tvOS and visionOS use image stacks in Xcode, plus Parallax Previewer and Parallax Exporter.
- Foreground layer shapes should have crisp, defined edges. Soft or feathered edges make system highlights and shadows look wrong.
- Vary opacity in foreground layers to add depth. Import opaque layers and set transparency inside the tool so you can see how it interacts with effects.
- Background: should stand out and support the foreground. Solid colors or gradients are usually enough. If you import a background image it must be full-bleed and opaque. Gradients must still look good under system lighting.
- Prefer vector layers (SVG, PDF). Convert text to outlines. For mesh gradients and raster art use PNG (lossless).

Formats
- Two options on iOS, iPadOS, macOS, watchOS: a flat bitmap (PNG) or a layered Icon Composer file. Layered gives control over which elements get glass effects and how color behaves across appearances.
- If you supply a flat bitmap, the system tries to split it into two layers (foreground and background). It applies glass only to large simple foreground shapes, not to text or thin lines.

Shape
- iOS, iPadOS, macOS: square canvas, system masks rounded corners to match other system curves and the device bezel. tvOS: landscape rectangle with rounded corners. visionOS and watchOS: square canvas masked to a circle.
- Always deliver unmasked, square (or rectangular for tvOS) layers. Pre-masked art breaks highlights and causes jagged edges.
- Keep primary content centered so masking and corner changes never clip it, especially for circular icons. Use Apple's production template grids.

Design
- Find one core concept and express it with very few shapes. Fine detail looks busy under system shadows and vanishes at small sizes. Do not feel obliged to fill the canvas; a simple background is fine.
- Keep the icon visually consistent across every platform you ship on so people never mistake it for a different app.
- Filled, overlapping shapes (with some transparency or blur) give depth. A filled shape on a filled shape reads better than a filled shape inside an outline.
- Text only when essential to the brand. Text does not localize, is not accessible, is often too small. A single initial letter can work. Do not add words like "Watch", "Play", "New" or platform labels. tvOS text must sit on the top layer so parallax does not crop it.
- Prefer illustration over photos. Avoid very thin lines and sharp corners, which degrade at small sizes. Do not just reproduce standard UI controls or screenshots.
- Do not depict Apple hardware.

Visual effects
- Do not paint your own specular highlights, drop shadows between layers, bevels, blurs or glows. The system's are dynamic, yours are static and may clash. If you do add custom effects, test carefully.
- Group layers when an effect should apply to several at once; groups get extra glass controls.

Appearances
- iOS, iPadOS, macOS offer default, dark, clear and tinted appearances (six total: default, dark, clear light, clear dark, tinted light, tinted dark). The system generates any variant you do not provide.
- Keep core features identical across appearances. Do not swap elements in and out per variant.
- Dark and tinted versions should sit comfortably next to system icons. Dark is more subdued, clear and tinted more so. Start from the light icon, use complementary colors, avoid overly bright images. Colored backgrounds usually give the best contrast in dark icons.
- Alternate icons (iOS, iPadOS, tvOS, compatible visionOS apps) can be offered in settings, for example per sports team. Each must still clearly be your app. On iOS and iPadOS each alternate needs its own dark, clear and tinted variants and passes app review.

Platform notes
- iOS, iPadOS, macOS: nothing extra beyond the above.
- tvOS: keep a safe zone around content, because focus scaling and motion crop edges. Foreground layers get cropped more than background.
- visionOS: do not draw a hole or concave shape on the background; system shadows make it pop out instead of recede.
- watchOS: avoid a black background; lighten it so the icon does not vanish into the black watch face.

Specifications
- iOS, iPadOS, macOS: square layout, rounded-rectangle mask, 1024x1024 px, layered, six appearances listed above.
- tvOS: landscape rectangle, rounded-rectangle mask, 800x480 px, layered parallax.
- visionOS: square layout, circular mask, 1024x1024 px, layered 3D.
- watchOS: square layout, circular mask, 1088x1088 px, layered.
- System auto-scales down to smaller sizes for settings, notifications and so on.
- Color spaces: sRGB (color), Gray Gamma 2.2 (grayscale), Display P3 (wide gamut, all except visionOS).

**For a Windows desktop app:** Keep Cuetra's app icon to one bold concept with a simple solid or gradient background, no baked-in text, and verify it reads at 16x16 (taskbar, tray, Alt-Tab) as well as at large sizes. Produce it from vector source with a centered safe area so different masks or small sizes never clip it. Make sure it holds up against both light and dark taskbars.

## Branding

- Express brand through voice and tone in all written text (for example plain words, simple sentences, occasional exclamation marks if that fits the brand).
- Accent color sparingly. Overusing the brand color on every control overwhelms the UI and dilutes meaning. Reserve it for primary actions and status indicators (unread badges, the selected tab icon). Brand color can live in the content layer instead of the controls.
- A custom font is fine if it is legible at every size and supports accessibility features like bold text and dynamic type sizes. A common pattern: brand font for headlines and subheads, system font for body and captions because system fonts are tuned for small sizes.
- Use familiar, standard components. If you restyle one for brand, keep its sizing, placement and behavior familiar for the platform.
- Branding always yields to content. Do not spend screen space on elements that only show a brand asset.
- Use standard patterns consistently: UI in expected places, standard symbols for common actions, standard navigation and modality. Even a stylized UI stays approachable this way.
- Do not repeat the logo throughout the app unless it gives needed context. People know which app they are in; use the space for information and controls.
- Do not use the launch screen as a brand moment; it vanishes too fast. If you want a branded moment, use a welcome or onboarding screen.
- Follow Apple trademark rules; no Apple trademarks in app names or images.
- Platform notes: none for any platform, including macOS.

**For a Windows desktop app:** Keep Cuetra's accent color for the primary action on each page, selection, and live status (connected, on air, errors), not for every button. Do not put the logo on every page or make a branded splash; use a first-run welcome instead. Brand through voice in UI text and through standard, predictable controls.

## Dark Mode

Core rules
- Do not add an app-only light or dark setting. It doubles the work for people and makes the app look broken when it ignores the system choice.
- Look good in both modes, and handle switching while the app is running (Auto mode changes appearance over the day).
- Test legibility in both modes, including with Increase Contrast and Reduce Transparency on, separately and together. Dark text on dark backgrounds is the usual failure; Increase Contrast in dark mode can sometimes reduce contrast between dark text and dark backgrounds.
- Rare exception: a permanently dark UI can make sense for immersive media viewing (for example a stock chart app or a video viewer) so the chrome recedes.

Colors
- Dark palettes use dimmer backgrounds and brighter foregrounds. Dark colors are not simple inversions of light ones; some invert, some do not.
- Use semantic colors that adapt (macOS examples: labelColor, controlColor; iOS: separator). For custom colors, define a named color with both a light and a dark variant. Avoid hard-coded values.
- Contrast: never below 4.5:1. For custom foreground and background pairs aim for 7:1, especially for small text.
- Content images with white backgrounds: darken them slightly so they do not glow in a dark context.

Icons and images
- Prefer system symbols, which adapt automatically when tinted with dynamic colors or vibrancy.
- Make separate light and dark versions of an icon when needed. Example: a dark droplet icon needs a thin light outline to be visible on a dark background; a full moon needs a subtle dark outline on light backgrounds.
- Full-color images and illustrations: reuse one asset if it works in both modes; otherwise adjust or provide light and dark versions under one named asset.

Text
- Use the system label colors: primary, secondary, tertiary, quaternary. They adapt automatically.
- Use system text fields and text views rather than drawing text yourself, so text adjusts to backgrounds and vibrancy automatically.

Platform notes
- tvOS: nothing extra. Dark Mode is not supported on visionOS or watchOS.
- iOS, iPadOS: two background sets, base (dimmer, recedes) and elevated (brighter, advances). Popovers, sheets, multitasking and multiple windows switch to elevated automatically. Prefer system backgrounds so these depth cues still work.
- macOS: with the graphite accent color, window backgrounds pick up a subtle tint from the desktop picture (desktop tinting). Give custom components that have a visible background or bezel a little transparency, but only in their neutral, uncolored state. Do not add transparency to colored states, or their color will shift as the window moves or the wallpaper changes.

**For a Windows desktop app:** Follow the Windows light or dark setting by default rather than forcing users into an in-app theme toggle, and react live when it changes. Route every color through theme tokens with light and dark variants (no hex literals in views), check 4.5:1 minimum and 7:1 for small text in both themes and with Windows high-contrast on. Provide outline or alternate versions of icons and thumbnails that disappear on dark backgrounds.

## Icons

Interface icons (glyphs) are simple, streamlined images that stand for one item, action or mode. They are drawn in black and clear; the system colors the black areas.

Best practices
- Highly simplified, recognizable design using familiar metaphors tied directly to the action or content.
- Visual consistency across every icon in the app, custom or system: same size, detail level, stroke weight and perspective. Adjust dimensions per icon so visual weight balances (a light, airy alarm clock may need to be slightly taller than a solid heart).
- Match icon weight to the weight of adjacent text unless you deliberately want to emphasize one.
- Optical alignment: asymmetric icons (for example a download arrow heavy at the bottom) look off-center when geometrically centered. Nudge them and bake the adjustment into the asset as padding so that centering the asset centers the icon optically. Adjustments are a few pixels but noticeable.
- Do not supply a separate selected-state icon for standard toolbars, tab bars and buttons; the system draws selection itself. Only make one if truly needed.
- Inclusive imagery: gender-neutral human figures, nothing that is hard to recognize across cultures.
- Text in icons only when essential (for example a letter for a text-formatting command). Localize any characters. For an icon that suggests a block of text, draw it abstractly and supply a mirrored version for RTL.
- Custom icons in vector format (PDF or SVG) so they scale for high resolution automatically. PNG does not scale, so it would need multiple sizes. Alternatively, build a custom symbol with a scale that matches adjacent text.
- Always provide an accessibility label (alt text) for custom icons so screen readers can describe them.
- Do not draw replicas of Apple hardware; if you must, use Apple's official resources.

Standard icons (SF Symbol names for common actions)
- Editing: Cut `scissors`; Copy `document.on.document`; Paste `document.on.clipboard`; Done and Save `checkmark`; Cancel and Close `xmark`; Delete `trash`; Undo `arrow.uturn.backward`; Redo `arrow.uturn.forward`; Compose `square.and.pencil`; Duplicate `plus.square.on.square`; Rename `pencil`; Move to and Folder `folder`; Attach `paperclip`; Add `plus`; More `ellipsis`.
- Selection: Select `checkmark.circle`; Deselect and Close `xmark`; Delete `trash`.
- Text formatting: Superscript `textformat.superscript`; Subscript `textformat.subscript`; Bold `bold`; Italic `italic`; Underline `underline`; Align Left `text.alignleft`; Center `text.aligncenter`; Justified `text.justify`; Align Right `text.alignright`.
- Search: Search `magnifyingglass`; Find, Find and Replace, Find Next, Find Previous, Use Selection for Find `text.page.badge.magnifyingglass`; Filter `line.3.horizontal.decrease`.
- Sharing: Share and Export `square.and.arrow.up`; Print `printer`.
- Accounts: Account, User, Profile `person.crop.circle`.
- Ratings: Dislike `hand.thumbsdown`; Like `hand.thumbsup`.
- Layer ordering: Bring to Front `square.3.layers.3d.top.filled`; Send to Back `square.3.layers.3d.bottom.filled`; Bring Forward `square.2.layers.3d.top.filled`; Send Backward `square.2.layers.3d.bottom.filled`.
- Other: Alarm `alarm`; Archive `archivebox`; Calendar `calendar`.
- Takeaway: one action, one icon, used the same way everywhere. Save and Done share a checkmark; Cancel, Close and Deselect share an X.

macOS: document icons
- Custom document types can have a document icon: a page with the top-right corner folded. If you do not provide one, macOS composites your app icon plus the file extension.
- A set of document icons can distinguish several file types (Xcode does this for projects, AR objects, Swift files).
- Build from any mix of background fill, center image and text; the system layers, masks and adds the folded corner.
- Keep designs simple with a small palette of distinct colors. Icons can be as small as 16x16 px.
- A single expressive background fill with no center image can be very effective (Xcode, TextEdit).
- Simplify small sizes: fewer, thicker lines aligned to the pixel grid at intermediate sizes; drop fine details entirely at 16x16.
- Keep important content out of the top-right corner, where the fold is drawn.
- Background fill sizes: 512x512 @1x and 1024x1024 @2x; 256x256 and 512x512; 128x128 and 256x256; 32x32 and 64x64; 16x16 and 32x32.
- Center image is half the canvas (16x16 for a 32x32 icon). Sizes: 256x256 @1x and 512x512 @2x; 128x128 and 256x256; 32x32 and 64x64; 16x16 and 32x32.
- Margin of about 10% of the canvas on each side; the image should occupy about 80% (for a 256x256 canvas, about 205x205). Parts may extend into the margin for optical alignment.
- Optional short descriptive term replaces an unfamiliar extension at the bottom (SceneKit uses "scene" instead of "scn"). The system scales it to fit and uppercases every letter, so keep it short.
- Other platforms: nothing extra.

**For a Windows desktop app:** Use one icon library (Cuetra's IconLibrary) with consistent size, stroke weight and detail, weight-matched to adjacent text, and bake optical-centering padding into asymmetric glyphs. Map one icon per action across the whole app (one delete icon, one add icon, one duplicate icon) and give every icon-only button an AutomationProperties name. If Cuetra registers file types (recipe or theme exports), give them simple document icons that stay legible at 16x16.

## Images

Resolution
- A point is an abstract unit; on 2D displays it maps to a number of pixels depending on density. In visionOS a point is an angle so content scales with distance.
- Scale factors: @1x is 1 pixel per point, @2x is 2:1, @3x is 3:1. A 10x10 pt circle is 10x10 px at @1x, 20x20 at @2x, 30x30 at @3x.
- Provide high-resolution versions of every bitmap for every device. Name with the @1x, @2x, @3x suffix.
- Scale factors by platform: iPadOS and watchOS @2x; iOS @2x and @3x; visionOS @2x or higher; macOS and tvOS @1x and @2x.
- Design at the lowest resolution and scale up. Put vector control points on whole values so they stay pixel-aligned at 2x and 3x (which are multiples of 1x).

Formats
- Bitmap or raster: de-interlaced PNG.
- PNG that does not need full 24-bit color: 8-bit palette.
- Photos: JPEG (optimized) or HEIC.
- Stereo or spatial photos: stereo HEIC.
- Flat icons, interface icons, flat art needing high-res scaling: PDF or SVG.

Best practices
- Embed a color profile in each image so colors render as intended on different displays.
- Test on a range of real devices; images can look pixelated, stretched or compressed in ways design tools hide.

Platform notes
- iOS, iPadOS, macOS: nothing extra beyond the table above.
- tvOS: layered images (2 to 5 layers) drive the parallax focus effect: focused items lift, sway and shine; after inactivity unfocused content dims and the focused item expands. App icon must be layered; other focusable images (including Top Shelf) strongly encouraged. Runtime-downloaded layered images use `.lcr` files made with `layerutil`, never embedded. Use standard views and focus APIs to get parallax for free. Foreground for prominent elements and text, middle for secondary content and shadows, background opaque (required, error otherwise). Keep layering subtle; parallax should be almost unnoticeable. Leave a safe zone. Preview throughout and on a real TV.
- visionOS: images render at a huge range of sizes and angles, pixels rarely map 1:1. App icon has 2 to 3 layers. Prefer vector for 2D art. If raster, @2x looks fine at normal distance but not up close; higher resolution costs file size and performance, especially above @6x, and needs high-quality filtering. Spatial photos: use stereo HEIC with spatial metadata; put text over them with the feathered glass background; consider viewing comfort when adjusting disparity; show them in standalone views (sheet or window), not inline, or with generous spacing; spatial scenes can take several seconds to generate, so use them for specific moments, not many at once; keep UI minimal when immersive; prefer large, centered spatial scenes for a stronger parallax.
- watchOS: avoid transparency to keep files small (bake in a solid background) except for template images like complications and menu icons, where transparency defines where color goes. Use autoscaling PDFs designed for 40mm and 42mm at 2x; scale by screen: 38mm 90%, 40mm 100%, 41mm 106%, 42mm 100%, 44mm 110%, 45mm 119%, 49mm 119%.

**For a Windows desktop app:** Windows runs at many DPI scales (100%, 125%, 150%, 175%, 200% and more), so prefer vector (XAML paths, SVG) for icons and UI art, and supply multiple raster sizes only for things like the app icon. Align vector geometry to whole pixels at 100% so it stays crisp at higher scales. Test images and thumbnails on a real high-DPI monitor and a standard one.

## Inclusion

Inclusive by design
- Start from people's goals and perspectives; use empathy to find where words or images may be confusing or carry unintended meaning.
- Perspectives come from shared human dimensions: age; gender and gender identity; race and ethnicity; sexuality; physical attributes; cognitive attributes; permanent, temporary and situational disabilities; language and culture; religion; education; political or philosophical views; social and economic context (12 dimensions).
- Inoffensive is not the same as inclusive. Aim for a welcoming experience, not just the absence of offense. Treat it as iterative and be willing to revise assumptions.

Welcoming language
- Check tone from different viewpoints. An academic tone can signal that only highly educated people are welcome. Be clear, direct, respectful.
- Address people as "you" and "your". Avoid "the user" or "the player", which feels distant. Reserve "we" and "our" for the company or software, or it can sound presumptuous or condescending.
- Define specialized or technical terms before using them and make definitions easy to find; better, use plain language, which is also easier to translate.
- Replace colloquial idioms with plain language; they are culture-specific, hard to translate, and some have exclusionary origins.
- Be cautious with humor: subjective, hard to translate, can confuse, grow tiresome on repetition, or offend.

Being approachable
- No prerequisite skills or knowledge to start, with a clear path to go deeper.
- Present a clear, straightforward interface that fits the platform.
- Build in ways to learn: an onboarding flow that teaches step by step, but lets experienced people skip straight to content.

Gender identity
- Avoid unnecessary gender references. Rewrite "his or her" sentences around a neutral plural noun ("Subscribers can post recipes"). This also helps localization into gendered languages.
- Avoid gendering avatars, emoji, glyphs, characters; give people tools to customize them.
- Depict generic people with non-gendered figures.
- Only ask for gender when truly required (health, legal), and offer inclusive options such as nonbinary, self-identify, and decline to state; consider letting people give pronouns.

People and settings
- Show a range of people (race, body type, age, physical capability). Avoid occupational and role stereotypes.
- Watch settings and objects; heavy affluence can feel out of touch. Prefer relatable places and items.

Avoiding stereotypes
- Everyone has unconscious biases; inclusive design means noticing where they shape decisions.
- Example: a family-account app that assumes a mother, father and biological children excludes other families.
- Subtle example: security questions like favorite college subject or first car assume shared experiences. Use universal ones (favorite activity, first friend's name, quality that describes you).

Accessibility
- Support system accessibility features (screen reader, display accommodations, captions, switch control, speak screen).
- Do not assume a disability means someone does not want your experience.
- Each disability is a spectrum (vision ranges from low vision to blindness and includes color blindness, blur, light sensitivity, peripheral loss).
- Everyone experiences disability at times: aging, temporary (ear infection), situational (noisy train).
- Represent people with disabilities, and never use a disability as a metaphor for something negative.
- People-first writing: describe accomplishments and goals before mentioning a disability; ask how specific people or communities self-identify.
- Prioritize simplicity and perceivability: familiar, consistent interactions; content perceivable by sight, hearing or touch.

Languages
- People choose a language and a region (for date, time, currency formatting). Internationalize first, then localize text and resources.
- Inclusive habits (plain language, no gender references, varied people, no culture-specific content) make localization easier. System symbol sets include language-specific and RTL-ready glyphs.
- Color meanings vary by culture (white can mean mourning in some places, purity or peace in others). If color carries meaning, verify it means the same in every locale.

Platform notes: none for any platform, including macOS.

**For a Windows desktop app:** Write Cuetra's UI to the streamer as "you", with "we" only for Cuetra itself, and replace engineering jargon or define it inline (this matches the project's writing rules). Keep onboarding skippable for experienced Streamer.bot users while giving newcomers a guided path. Use gender-neutral defaults for any avatars or example names, and never rely on color alone to carry meaning.

## Immersive experiences

visionOS only. Summary kept brief but complete.

Concepts
- Apps launch in the Shared Space (alongside other apps, like a Mac desktop) or a Full Space (only your app, others hidden). Apps can move between them at any time.
- Passthrough shows real surroundings via cameras. The Digital Crown lets people recenter (press and hold) or briefly hide everything to see surroundings (double-click), and adjust immersion.
- Comfort systems: in `mixed` immersion, content in front of you dims briefly if you get too close to a physical object. In `progressive` and `full`, a boundary of about 1.5 meters from the starting head position; approaching it fades the experience and increases passthrough; crossing it replaces the visuals with the app icon until the person returns or recenters.

Immersion styles
- Dimmed passthrough: dim or tint surroundings (black by default, custom tint possible) to focus attention without hiding other apps, or to deepen focus in a Full Space.
- `mixed` in a Full Space: unbounded 3D content blended with passthrough; can request room and object data. No boundary; nearby content goes semi-opaque near physical objects.
- `progressive`: custom environment partially replaces passthrough; immersion adjustable with the Crown within a default 120 to 360 degree range or a custom range; portrait or landscape; about 1.5 m boundary.
- `full`: 360-degree environment fully replaces passthrough; about 1.5 m boundary.

Best practices
- Offer multiple ways to use the app and support accessibility features.
- Prefer launching in the Shared Space or `mixed`; let people choose when to increase immersion.
- Reserve immersion for meaningful moments (browse photos in a window, go immersive to view one).
- Draw attention with dimming, tinting, motion, scale and spatial audio; start subtle and escalate only with reason.
- Passthrough tints (visionOS 2 and later) should be subtle, not bright or dramatic.

Comfort
- Keep content in the field of view; keep motion comfortable.
- Pick a style that fits the movement expected; minor movement is fine; avoid `progressive` or `full` if people may need to go beyond 1.5 m.
- Do not require people to move; bring objects to them instead.
- In `mixed`, do not block too much passthrough; if you must, switch to `progressive` or `full`.
- Blending with surroundings or hand data needs ARKit and explicit permission.

Transitions
- Smooth, predictable, visually trackable transitions; no sudden jumps.
- People choose when to enter or exit; provide a clear, prominent exit (Keynote's rehearsal Exit button). Do not force people to use system controls to leave.
- Label the exit clearly: back to a less immersive view, or quit entirely. If exit also quits, offer pause or save first.

Virtual hands
- Match real hand positions and gestures. Be careful with oversized hands (block content, feel clumsy, seem too close to the face). If tracking drops, fade virtual hands out and show the real ones; fade back in when tracking returns. Never leave frozen hands.

Environments
- Minimize distracting motion and high-contrast detail; concentrate quality where attention should go, lower quality and dim elsewhere.
- Proximity signals interactivity: near objects invite touch, far ones do not.
- Keep animation subtle (drifting clouds); avoid motion at the edges of vision.
- Make the space expansive to avoid claustrophobia.
- Spatial audio for atmosphere; avoid obvious loops; lower or stop it when other audio plays.
- Avoid flat 360-degree images (no sense of scale); prefer lit meshes and shaders. Always include a ground plane. Avoid repeating the same assets.

Platform notes: visionOS only; not supported on iOS, iPadOS, macOS, tvOS, watchOS.

**For a Windows desktop app:** Platform-specific, but two ideas transfer to Cuetra's focus or "show mode" style views: let the streamer choose when to enter a more focused mode and give a clearly labeled exit that says where it goes, and draw attention with subtle cues first (dim, scale, motion) escalating only when something truly needs attention.

## Privacy

Context: Apple requires a privacy disclosure for every app on the store; people read it before downloading.

Best practices
- Request only the data you truly need, only once people show interest in the feature, and as narrowly as possible.
- Be transparent about how data is collected and used; respect privacy features people choose (hide email, mail privacy) and understand tracking obligations.
- Process on device where possible to avoid risky server round trips.
- Use system privacy protections and security best practices (for example platform-managed encryption and key management).

Requesting permission
- Things that need permission: personal data (location, health, financial, contacts, identifying info); user content (email, messages, calendar, contacts, gameplay, music activity, home data, audio, video, photos); protected resources (Bluetooth, home automation, Wi-Fi, local network); camera and microphone; visionOS ARKit data in a Full Space; the advertising identifier.
- The system shows a standard alert with your explanation; people can review and change choices later in Settings, Privacy.
- Ask only when clearly needed, ideally when the person uses the feature.
- Avoid asking at launch unless the app cannot function without it and the reason is obvious (navigation app and location).
- Purpose string: one brief, complete, specific sentence in active voice, sentence case, ending with a period. Good: says what the app does and why ("records overnight to detect snoring"). Bad: vague passive ("needed for a better experience") or bare command ("Turn on microphone access").

Pre-alert screens
- Optional custom screen before the system alert when context alone is not enough (camera, mic, location, contacts, calendar, tracking).
- Only one button, clearly leading to the system alert, titled "Continue" or "Next", never "Allow" (that tricks people into tapping Allow on the real alert).
- No other actions, no close or cancel, unless legally required for consent.

Tracking requests
- If tracking at launch, show the system alert before collecting any tracking data.
- Never precede it with a misleading screen. Rejected patterns: incentives ("get a $100 credit"), fake request screens, images of the alert, annotations pointing at Allow. A legal consent screen before or after is allowed.

Location button (iOS, iPadOS, watchOS)
- A system button grants one-time location access for the current task. First tap shows an explanatory alert once; after that each tap gives one-time permission without re-confirming.
- Use it for lightweight, feature-specific sharing (attach location to a post, find a store, identify a plant).
- Customizable: system title choice ("Current Location", "Share My Current Location"), filled or outlined glyph, background and title colors, corner radius. Nothing else.
- System warns on low contrast or too much translucency. Text must fit without truncation at every accessibility text size and in every language. If the button keeps failing checks, the system stops granting location from it.

Protecting data
- Do not rely on passwords alone; prefer passkeys; otherwise require two-factor; use biometrics for apps people stay signed in to.
- Store sensitive data in the system keychain.
- Never store passwords or secrets in plain-text files, even with restricted file permissions.
- Do not invent custom authentication; use system features (passkeys, platform sign-in, password autofill).

Platform notes
- iOS, iPadOS, tvOS, watchOS: nothing extra.
- macOS: sign apps distributed outside the store with a valid Developer ID so the system can verify them. Use app sandboxing (required for the Mac App Store) to limit access and protect from malware. Do not assume who is signed in: fast user switching means several people can be active on one machine.
- visionOS: ARKit runs system-wide but sends data to apps only in a Full Space; plane estimation, scene reconstruction, image anchoring and hand tracking need permission. Gaze is private: hover effects show without revealing where people look until they tap. Back camera gives blank input; front camera feeds spatial personas only with permission. Replace camera features with import options.

**For a Windows desktop app:** Keep tokens and secrets in Cuetra's SecretStore (Windows secure storage), never plain-text config, and use platform OAuth flows rather than custom auth. Ask for platform scopes, microphone or other access only when the streamer turns on the feature that needs it, with a one-sentence active-voice reason. Code-sign the installer (Windows equivalent of Developer ID) and keep user data per Windows account.

## Right to left

System UI frameworks mirror automatically for RTL (Arabic, Hebrew). Standard layouts may need no changes. These rules cover fine-tuning.

Text alignment
- If the system does not do it, mirror text alignment: left-aligned in LTR becomes right-aligned in RTL.
- Align a paragraph (3 or more lines) by its own language, not the UI direction. One- and two-line blocks follow the UI direction. An English paragraph in an Arabic UI stays left-aligned.
- All items in a list use the same alignment, even items in another script.

Numbers and characters
- Different RTL locales use different numerals: Hebrew uses Western Arabic digits; Arabic may use Western or Eastern Arabic digits, varying by country and region. Number-heavy apps should pick the right system per locale; others can rely on system formatting.
- Never reverse the digits within a number (541, phone numbers, card numbers).
- Do reverse the order of numerals that show progress or counting direction (rating stars 1 to 5, slider tick labels, ordered sequences). Never mirror the digit glyphs themselves.

Controls
- Flip progress controls (sliders, progress bars) and swap their start and end glyphs (quiet and loud speaker icons trade sides and face the other way).
- Flip ordered navigation: back points right in RTL; next and previous swap.
- Do not flip controls that mean a real direction or point at a screen area ("to the right" always points right).
- Balance mixed scripts: Arabic and Hebrew have no capitals and look small beside all-caps Latin; increase the RTL font size by about 2 points.

Images
- Do not flip photos, illustrations or general artwork; it changes meaning (a flipped globe is wrong) and may violate copyright. If the image depends on reading direction, make a new version.
- Reverse the positions of images whose order means something (chronological, alphabetical, favorites).

Interface icons
- System symbols include RTL variants and Arabic and Hebrew localized versions; custom symbols can declare directionality.
- Flip icons that represent text or reading direction (left-aligned bars become right-aligned).
- Localize icons that contain actual letters (signature, rich text, text cursor). If letters are unrelated to reading, design a text-free alternative.
- Flip icons that show forward or backward motion (speaker sound waves emanate toward the reading direction).
- Never flip logos (confusing and legally risky) or universal marks like the checkmark.
- Generally do not flip real-world objects (clocks; right-handed tools like a pencil; a game controller). Most people are right-handed, so do not mirror tools.
- Complex icons: think per component. A negation slash keeps the same backslash in both directions. A badge that represents real UI flips with the UI; a badge that modifies meaning should move if staying put unbalances the icon (cart flips left, its plus badge moves to the top-left). Handed tools (a magnifying glass) keep their orientation while the base image flips.

Platform notes: none for any platform, including macOS.

**For a Windows desktop app:** If Cuetra is ever localized to Arabic or Hebrew, WPF's FlowDirection handles most mirroring, but audit icons per these rules (flip back, next, progress and text icons; never flip the logo, checkmark, clocks or platform logos like Twitch or YouTube). Never reverse digits in numbers like viewer counts, IDs or timestamps. Even without RTL, chat messages from viewers can be in Arabic or Hebrew, so chat and overlay text should align each message by its own language.

## SF Symbols

Apple's library of thousands of symbols designed to align with the San Francisco font at every weight and size; usable in toolbars, tab bars, menus and inline text. Availability depends on OS version. License forbids using symbols (or lookalikes) in app icons, logos or trademarks.

Rendering modes (4)
- Symbols are split into layers (for example `cloud.sun.rain.fill`: primary cloud, secondary sun, tertiary rain).
- Monochrome: one color for everything.
- Hierarchical: one color at different opacities per layer level (example: about 100%, 50%, 25%) for depth.
- Palette: two or more colors, one per layer; with only two colors on a three-level symbol, secondary and tertiary share.
- Multicolor: intrinsic meaningful colors (leaf green, trash-slash red for data loss); some layers still accept custom colors.
- System colors keep symbols adapting to accessibility settings, vibrancy and dark mode.
- Check that the chosen mode stays legible at each size and on each background; automatic picks a preferred mode, but verify.

Gradients
- SF Symbols 7 and later: smooth linear gradient generated from one source color, works in all modes and for custom symbols; looks best at larger sizes.

Variable color
- Colors layers progressively as a value moves between 0 and 100 percent thresholds, to show changing quantities (capacity, signal, volume). Example: `speaker.wave.3` shows zero to three waves; the speaker body opts out.
- Use it for change, not depth. Use hierarchical mode for depth.

Weights and scales
- 9 weights from ultralight to black, matching the San Francisco font weights. 3 scales (small, medium default, large) relative to the font's cap height. 27 combinations total.
- Change scale to adjust emphasis versus adjacent text without breaking weight matching at the same point size.

Design variants
- Outline (most common, text-like, no solid areas); fill (solid areas, more emphasis); slash (unavailable or off); enclosed in circle, square or rectangle (helps legibility at small sizes). Enclosed and slash combine with outline or fill.
- Script variants for Latin, Arabic, Hebrew, Hindi, Thai, Chinese, Japanese, Korean, Cyrillic, Devanagari and several Indic numeral systems; switch automatically with language.
- Use outline next to text (toolbars, lists); fill for emphasis, selection with accent color, iOS tab bars, swipe actions. Often the containing view picks the variant (tab bar fill, toolbar outline).

Animations
- Work on all symbols, modes, weights, scales and custom symbols; can play once or repeat until a condition; speed and reverse are configurable.
- Appear and Disappear: fade in or out of view.
- Bounce: brief elastic scale up or down then back; plays once by default; says an action happened or is needed.
- Scale: changes size and stays changed until reset; attention to selection or feedback on choosing.
- Pulse: varies opacity of annotated layers (or all) over time; ongoing activity.
- Variable color: steps layer opacity, cumulative (layers stay lit) or iterative (one at a time); progress or activity such as playback, connecting, broadcasting; can autoreverse and hide inactive layers. Open-loop layer arrangements versus closed-loop (circular) for seamless repeating.
- Replace: swaps symbols. Down-up (state change), up-up (state change with forward progress), off-up (emphasize the next available state or action).
- Magic Replace: default; smart transition between related shapes (slash draws on or off, badges appear); falls back to down-up for unrelated symbols, with a configurable fallback direction.
- Wiggle: back and forth along an axis; highlight an overlooked change or call to action, or reinforce direction.
- Breathe: opacity and size rise and fall; living status such as an active recording. Pulse is opacity only.
- Rotate: whole symbol or just a part (fan blades by layer); confirms a task is working.
- Draw On and Draw Off (SF Symbols 7 and later): draw along guide points; all layers, staggered, or one at a time; progress (download) or reinforcing meaning (arrow).
- Use animations judiciously; too many overwhelm. Each must have a clear purpose; consider how it may be read and whether combinations confuse. Use them to convey information compactly. Match the app's tone and brand.

Custom symbols
- Start from the template of a similar symbol and edit in a vector tool. Apple product symbols can be displayed but not customized (flagged with an Info badge).
- Annotate layers with colors or hierarchy levels to support rendering modes.
- Match system symbols in detail, optical weight, alignment, position, perspective. Aim for simple, recognizable, inclusive, directly related to its meaning.
- Use negative side margins for optical horizontal alignment when badges widen a symbol; name margins per configuration, for example "left-margin-Regular-M".
- For layer animation, annotate layers; Z-order sets variable color order (front-to-back or back-to-front); group related layers.
- Test all animation presets. Draw whole shapes and use erase layers for gaps (do not cut out the overlapped person in a two-person icon).
- Do not bake in enclosures or badges; use the component library.
- Provide accessibility labels. Do not replicate Apple products.

Platform notes: none for any platform, including macOS.

**For a Windows desktop app:** Treat Cuetra's IconLibrary like a symbol system: outline icons beside text, filled icons for selected or emphasized states, a slash variant for off or unavailable, and sizes and weights tied to the text they sit next to. Reserve icon animation for status that matters on a live show (a breathe or pulse for "live" or "recording", rotate for "connecting", a single bounce when a recipe fires), and keep them rare and purposeful. Use a variable-fill style icon for levels like volume or connection strength rather than inventing new graphics.

## Spatial layout

visionOS only.

Field of view
- Field of view (what is visible without moving the head) varies by person and fit; the system does not report it.
- Center important content; avoid distracting motion or bright high-contrast objects in the periphery.
- Do not anchor content to the head (feels confining); anchor it in the space so people can look around.

Depth
- People read depth from distance, occlusion and shadow; the system adds color temperature, reflections and shadows. Small amounts of depth even in 2D windows look more natural. Use RealityKit for real 3D, or volumes (windows without frames).
- Depth cues must be accurate; conflicting cues cause discomfort.
- Use depth for hierarchy (a sheet comes forward while the window recedes on the z-axis).
- Avoid depth on text; floating text is hard to read.
- Make depth add value: good for separating large elements (toolbars, tab bars), poor for small ones (a raised symbol in a button hurts legibility). Each depth change makes eyes refocus, which tires them if frequent.

Scale
- Dynamic scale: windows grow as they move away and shrink as they come close, keeping the same apparent size. Fixed scale: real-world behavior, shrinks with distance.
- In visionOS a point is an angle, enabling dynamic scaling.
- Use fixed scale sparingly, for non-interactive objects that must look life-size (a product preview).

Best practices
- Avoid too many windows: overwhelming and hard to relocate.
- Prioritize indirect gestures (look and pinch) over direct touch, which tires arms. Reserve direct gestures for nearby objects meant for brief close manipulation.
- Rely on the Digital Crown press to recenter; nothing for the app to do.
- Space interactive elements for comfortable gaze targeting: centers at least 60 points apart with 16 points or more between regular-size buttons. Never let controls overlap other interactive elements.
- Allow use with minimal or no physical movement.
- Place large floor-based immersive content on a horizontal plane aligned to the floor.

Platform notes: not supported on iOS, iPadOS, macOS, tvOS, watchOS.

**For a Windows desktop app:** Mostly not applicable. Transferable ideas: avoid spawning many windows (keep Cuetra's work in one main window with in-place panels), use elevation only to separate large layers like dialogs and sidebars rather than small controls or text, and keep generous spacing between adjacent clickable controls so they never crowd or overlap.
