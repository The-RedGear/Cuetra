# Batch summary

Pages covered: Technologies (index), AirPlay, Always On, App Clips, Apple In-App Purchase, Apple Pay, Augmented reality, CareKit, CarPlay, Game Center, Generative AI, HealthKit, HomeKit, iCloud, ID Verifier.

- **Value first, payment second.** Every commerce page (App Clips, In-App Purchase, Apple Pay) says the same thing: let people get real value before you ask for money, an account, or an install. Ask at a natural pause, never mid-task, and never repeatedly.
- **Price honesty is not optional.** Show the total billing amount for every item, the duration, what happens when a trial ends, and the renewal date. Never pitch an upgrade to someone who already pays, and make cancelling as easy to find as subscribing.
- **Refunds and help without barriers.** A purchase-help screen can offer fixes and alternatives, but the refund action must be visible without scrolling or digging, and you must not guess at the outcome.
- **AI needs disclosure, control and fallbacks.** Label where AI is used, say what it can and cannot do, keep the person in charge (Edit, Undo, Retry), confirm before anything irreversible, warn that output can be wrong, and keep the app useful without AI.
- **Specific progress messages beat vague ones.** "Summarizing key themes from your notes" is better than "Processing...". Errors say what happened and what to do next, in plain words with no jargon (AR's "Unable to find a surface" instead of "Unable to find a plane").
- **Ask for data only when it is needed, and only the minimum.** HealthKit, CareKit, HomeKit and ID Verifier all say: request permission in context, explain why in a sentence or two, ask for the smallest thing (an age threshold, not a birth date), and let the system's own settings be the single place to manage access.
- **Sync should be invisible but trustworthy.** iCloud: assume people want everything synced, do not make them manage individual files, warn before deletes that spread to every device, resolve conflicts automatically when possible and show both versions clearly when not, and say quietly when changes are not syncing.
- **Never overwrite someone's data in another system without permission.** HomeKit: defer to the source of truth, reflect outside changes automatically, show conflicts side by side, and ask before writing back.
- **Use the platform's vocabulary and do not invent synonyms.** Game Center, HomeKit and Apple Pay all give fixed term lists. Consistent names (and avoiding internal or developer terms in UI) keep the mental model clear.
- **Brand and trademark discipline.** Third-party marks and buttons are used unaltered, with clear space (commonly 1/10 of the height), never as decoration or as a button unless they are designed as one, and always less prominent than your own app identity.

---

## Technologies

- Index page that lists the Apple technologies, features and services an app or game can integrate. No design rules of its own.
- Full list: AirPlay, Always On, App Clips, Apple In-App Purchase, Apple Pay, Augmented reality, CareKit, CarPlay, Game Center, Generative AI, HealthKit, HomeKit, iCloud, ID Verifier, iMessage apps and stickers, Live Photos, Mac Catalyst, Machine learning, Maps, NFC, Photo editing, ResearchKit, SharePlay, ShazamKit, Sign in with Apple, Siri, Tap to Pay on iPhone, VoiceOver, Wallet.
- This batch covers the first 14 of those (AirPlay through ID Verifier).

**For a Windows desktop app:** Not applicable (index only). Useful as a map: the pages most relevant to a paid, AI-assisted desktop app are In-App Purchase, Generative AI and iCloud.

## AirPlay

Wireless streaming of media from iOS, iPadOS, macOS and tvOS to Apple TV, HomePod and AirPlay-compatible TVs and speakers.

**Best practices**
- Prefer the system media player. It already gives standard controls, chapters, subtitles, captions and AirPlay. Build a custom player only when the system one truly cannot do the job.
- Offer the full range of resolutions in the HLS playlist so the receiving device can pick the right one. Example given: content that looks fine at 720p on a phone looks poor on a 4K TV.
- Only stream what people expect. Background loops and short in-app-only clips should not go to the TV.
- Support both streaming and mirroring for maximum flexibility.
- Support remote control events (play, pause, fast forward from the lock screen, Siri, HomePod).
- Keep playing when the app goes to the background or the device locks. Do not start mirroring automatically: people must choose to send their screen.
- Do not interrupt another app's audio or video unless you are starting immersive content. Autoplaying launch or inline video plays locally only and lets existing playback continue.
- Keep the rest of the app usable during playback, and make sure other in-app videos do not start and interrupt the stream when people navigate away.
- If you must build a custom player, its AirPlay button must match the system one in look and behavior, with distinct states for starting, playing and unavailable. Use only Apple symbols. Place the AirPlay icon in the lower-right corner of the player (iOS 16 and iPadOS 16 and later).

**Icons**
- Three variants: black (on white or light backgrounds when other tech icons are black), white (on dark backgrounds when other tech icons are white), custom color (when other tech icons share that color). Audio and video versions exist.
- Position it consistently with other technology icons; if they sit inside shapes, so can AirPlay.
- Never use the icon or the name in custom buttons or interactive elements. Noninteractive references only.
- Name can sit below or beside the icon if other technologies are labeled that way. Use your layout's font. Do not put the icon inside text or use it in place of the word.
- Your app's identity must be more prominent than AirPlay.

**Writing about it**
- "AirPlay": one word, capital A and P. All caps only if the whole layout is all caps.
- Always a noun. Right: "Use AirPlay to listen on your speaker". Wrong: "AirPlay to your speaker", "You can AirPlay with...".
- Use "works with", "use", "supports", "compatible". Right: "compatible with AirPlay", "AirPlay-enabled speaker". Wrong: "[App] has AirPlay".
- "Apple AirPlay" is allowed. Mention it when it adds clarity or in technical specs.

**Platforms:** iOS, iPadOS, macOS, tvOS, visionOS with no extra notes. Not on watchOS.

**For a Windows desktop app:** Do not auto-play or interrupt media the streamer did not start, and never start sending content to an output (for example an overlay or OBS) without an explicit choice. Keep the rest of the app fully usable while something is playing or running. Name third-party technologies as nouns with "works with" or "supports", keep them visually less prominent than Cuetra's own identity.

## Always On

On devices with an Always On display, the system keeps showing an app's interface, dimmed and low-motion, after people stop interacting.

- iPhone 14 Pro and 14 Pro Max: when the phone is face up and idle, Lock Screen items (widgets, Live Activities) stay visible.
- Apple Watch: when the wrist drops, the watch face dims but the app stays visible if it is frontmost or running a background session.
- Notifications still appear; a tap exits Always On.

**Best practices**
- Hide sensitive information (bank balances, health data), including anything that could show in a notification.
- Keep other personal info glanceable when useful (workout pace and heart rate, flight arrival, ride arrival). People can turn the feature off if they want nothing visible.
- Keep key content legible and dim the rest: dim secondary text, images and color fills; drop row backgrounds; replace rich images and big color areas with dimmed colors.
- Keep the layout consistent. Do not make jarring changes when entering or leaving Always On. Show interactive controls in an unavailable state rather than removing them. Update rarely and subtly (a sports app updates the score, not play-by-play). Motion is extra distracting on a face-up phone sitting on a table.
- Ease motion into a resting state instead of freezing it instantly, so it does not look broken.

**Platforms:** iOS and watchOS only. Not in iPadOS, macOS, tvOS, visionOS.

**For a Windows desktop app:** Mostly not applicable. Transferable lesson: when the app is idle, minimized or shown on stream, hide secrets (tokens, account details) from anything a viewer could see, and when a state change disables controls, grey them out instead of removing them so the layout does not jump.

## App Clips

A small, instantly available slice of an app or game for a quick task or a demo, with no full install. Stays on the device for a limited time, preserves privacy.

**Discovery and launch**
- Physical: App Clip Code (best, recognizable and trusted), NFC tag, QR code.
- On device: Siri Suggestions (location-based, with permission), Maps, Smart App Banners on websites, App Clip cards in Safari, links shared in Messages. From iOS 17 an app can include links and previews that launch another app's App Clip.
- Good fits: finite, in-the-moment tasks (rent a bike, order coffee ahead, order from a food truck poster, pay at a restaurant table, museum AR or audio commentary). Also demos before purchase (a game tutorial plus first level, a free workout and meditation, a text editor that can create and save one document).

**Designing it**
- People must be able to finish the task or the demo inside the clip. Never require the full app to complete a task or a level.
- Essential features only; advanced features stay in the full app. A demo shows the features that best represent the product.
- Not for marketing alone. Must deliver real value. No ads.
- Avoid web views. If you only have web content, link to the website instead.
- Linear, focused UI: no tab bars, complex navigation or settings. Minimal screens and form fields.
- On launch, go straight to the most relevant part for the context.
- Usable immediately: bundle required assets, no splash screen, no waiting.
- Keep it small for fast launch, especially on slow networks. Trim code and assets, avoid extra downloads.
- Shareable: support links to specific points, encourage sharing.
- Easy payment: support Apple Pay for express checkout and no-typing shipping info.
- Do not require an account up front. If needed, ask after the task, and keep fields minimal (Sign in with Apple).
- When the full app is installed it replaces the clip, and future invocations open the app. The app must feel familiar and must not add steps, for example no second login.

**Privacy**
- No background operations allowed.
- Store as little data as possible, securely. Do not rely on previously stored data: the system may have deleted the clip and its data between launches. Keep login info off the device, securely.
- Consider Sign in with Apple and Apple Pay for privacy-respecting sign in and payment.

**Promoting the full app**
- Clips are not on the Home screen; the system removes them after inactivity. The App Clip card and a system banner on first launch already link to the App Store. You may add an in-clip overlay (SKOverlay).
- Do not hurt the experience by pushing the install. For demos, let people finish the demo first.
- Recommend the app at a natural pause or when a task completes.
- Be polite: do not ask repeatedly, do not interrupt a task, do not use push notifications to ask. Explain what the full app adds.

**Notifications**
- Clips can schedule and receive notifications for up to 8 hours after launch.
- Ask for longer permission only if the task spans more than a day (example: reminder to return a rental car).
- No promotional notifications. Only in response to an explicit user action. If the task finished in the clip, maybe send none.
- Notifications must relate directly to the task (delivery status for a food order).

**Clips for businesses (platform providers)**
- One clip can power many business experiences. The business's branding leads; tone down the platform's own branding.
- Handle people using several businesses or locations: offer a way to switch between recent ones, verify location on launch.

**App Clip card content**
- Image must explain what the clip does. Prefer photography or graphics (or a photo of the location), not a UI screenshot.
- No text in the header image (not localizable, hard to read, unattractive).
- Image: 1800x1200 px, PNG or JPEG, no transparency.
- Title up to 30 characters, subtitle up to 56 characters, both required.
- Action button verb: View (media, informational or educational), Play (games), Open (everything else).

**App Clip Codes**
- Always use Apple's generated designs. Two designs: badge with the App Clip logo, or without the logo when space is tight. Default color pairs or custom foreground and background.
- Variants: scan-only (camera glyph in center; scan with Camera or Code Scanner) and NFC-integrated (iPhone glyph in center; hold the phone near it, or scan).
- Use NFC-integrated where people can physically reach it: tabletops, near registers, storefront windows, signage, gift cards, coupons. Use scan-only where it is out of reach or digital: posters, ads, behind counters, digital displays, email, social posts.
- Include the logo when clear space allows. Use the no-logo design on disposable paper or plastic items and on gambling or drinking items (playing cards, poker chips, bar coasters). The logo only ever appears below the code as part of the badge, never alone.
- Flat or cylindrical surfaces only. On a cylinder the code width must not exceed one-sixth of the circumference (60 degrees).
- Keep it flat and rigid. Avoid paper, plastic or fabric that folds; mount on a rigid card. Stickers must adhere well.
- Good lighting for scan-only codes; do not force wide-angle scanning.
- Unobstructed: no overlaid text, logos or images. Never animate or dim it.
- Upright only; do not rotate it or tilt the center glyph.
- Minimum sizes: printed 3/4 inch (1.9 cm) diameter; digital 256x256 px as PNG or SVG; NFC tag at least 35 mm diameter, which means a printed code of at least 1.37 inches (3.48 cm).
- Distance to size ratio no more than 20:1, ideally 10:1. Example: scanning from 40 inches (101 cm) needs at least a 4 inch (10.16 cm) code.
- Next to a QR code or other scannable item, make the App Clip Code at least as large.
- Clear space equals the gap between the center glyph and the circular code. Leave room between adjacent codes.
- Add a simple call to action, especially without the logo. Templates: "Scan to [do X]", "Scan using the camera on your iPhone or iPad to [do X]", NFC: "Hold your iPhone near the [object] to launch an App Clip that [does X]".
- Trademark rules: title case for "App Clips" and "App Clip Code", no Apple trademarks in your app name or images.
- Never design your own or modify a generated code: no filters, color changes, glows, shadows, gradients, reflections. Keep the aspect ratio and scale every attribute, including stroke widths.
- Three colors per code: foreground, background, and a generated third color. Tools refuse to generate low-contrast combinations and can suggest a foreground for your background.

**Printing**
- Test printed codes from many angles before distributing.
- Matte, non-textured materials. Avoid gloss, shine, reflective or holographic overlays, thin laminates. Use matte laminate if laminating. Outdoors: UV-resistant materials or coatings.
- Professional printing: flexographic. Desktop: inkjet.
- Rasterize SVG at 600 ppi minimum; print at 300 dpi minimum. Level and calibrate the printer; avoid misaligned color channels, wrong gamma, artifacts, elliptical distortion. On receipt printers, print as close to the paper's maximum bounds as possible.
- SVGs are sRGB. Convert to CMYK with relative colorimetric (media-relative) intent; "Generic CMYK ICC profile" for CMYK printers or "Gracol 2013 ICC profile" for CMYKOV; allow CIELab Delta E tolerance of 2.5.
- Grayscale-only printer: generate grayscale codes (color codes printed in gray are less reliable).
- NFC-integrated: Type 5 NFC tags, at least 35 mm.
- Large batches: small test runs, templates that print the encoded URL and SVG filename beside each code, a mapping file from SVG to URL, careful versioning and change tracking.
- Calibration test sheets: one with text boxes for each default color pair, one with two grayscale bars. Light or missing grays mean the printer needs calibration or is unsuitable.

**Legal**
- Only codes from App Store Connect or the App Clip Code Generator tool, following these rules, are approved. Apple may change the design.
- Stop displaying a code when its clip is no longer active.
- Do not use the code or its elements in your company or product name, do not register it, do not use it in ways that harm Apple or confuse the source. Do not add symbols to it. Do not translate Apple trademarks; legal notices may be translated with approval.

**Platforms:** iOS and iPadOS. Not in macOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** A free tier or trial should let a streamer finish a real task end to end (run a full recipe live) before any upgrade ask, and the upgrade prompt belongs at a natural pause, never mid-show and never repeated. Go straight to the most relevant screen on launch with no splash wait, and do not require an account before the app is useful. When a free user later upgrades, keep their setup and sign-in exactly as it was, with no extra steps.

## Apple In-App Purchase

Paying for digital goods and services inside an app. Items can also be promoted on the App Store.

- In-App Purchase is for virtual goods (premium content, digital subscriptions). Apple Pay is for physical goods, real-world services and donations.
- Four product types: consumable (gems, lives; used up and rebuyable), non-consumable (premium features; never expire), auto-renewable subscriptions (renew each period until cancelled), non-renewing subscriptions (time-limited access such as a battle pass; bought again to extend).
- Advanced Commerce API exists for huge, frequently updated, multi-creator catalogs or subscriptions with optional add-ons.

**Best practices**
- Let people experience the app before buying. For subscriptions, consider limited free access.
- The store should feel like part of the app, in the app's own style, not a different place.
- Short, plain product names and descriptions that do not truncate or wrap.
- Show the total billing price for every purchase, whatever the type.
- Show the store only when the person can actually pay. If they cannot (for example parental restrictions), hide the store or explain why it is unavailable.
- Use the system confirmation sheet; never modify or copy it. It prevents accidental purchases.

**Family Sharing**
- Up to five additional family members can share auto-renewable subscriptions and non-consumables.
- Mention it where people learn about the product (put "Family" or "Shareable" in the name, mention it at sign-up).
- Explain the benefit and how to join. Existing subscribers with sharing off (the default) get an invite notice from Apple; family members can be notified about shared content.
- Write messages that make sense to both the purchaser and family members ("Your family subscription includes...").

**Help and refunds**
- Offer a custom purchase-help screen: fix missing purchases, FAQ, feedback, contact support, plus a link to the system refund flow. Example list: Missing a Purchase, Frequently Asked Questions, Request a Refund, Submit Feedback, Contact Us.
- Label the action simply: "Refund" or "Request a Refund". The system flow already makes clear the request goes to Apple.
- Help people find the purchase: show product image, name, description and original purchase date for recent purchases.
- Alternatives are fine (immediate fulfillment, a make-good item), but always make clear a refund can still be requested.
- Do not make the refund button hard to reach: no scrolling or extra screen to find it.
- Do not describe or predict Apple's refund policy or outcomes. You may link to Apple's refund instructions.
- System flow asks for a reason (did not mean to buy, a child bought without permission, does not work as expected, not received, other), warns access may be lost, and promises a status email within 48 hours.

**Auto-renewable subscriptions**
- Show subscription value during onboarding with a strong call to action and a clear summary of terms.
- Offer a range of content, service levels and durations.
- Let people try first: freemium, metered paywall (for example a monthly article limit) or free trial. Example plans shown: annual $29.99 with a 1-week trial and 50% savings versus monthly $4.99.
- Prompt at relevant moments, such as nearing a free limit, and keep subscribe entry points available throughout.
- Only pitch subscribing to non-subscribers; otherwise people think their plan lapsed. If the same subscription is sold in other apps or on the web, offer sign-in so nobody thinks they must pay twice.

**Effortless sign-up**
- Distinct, short, self-explanatory plan names, each with price and duration. Introductory offers list the intro price, its duration and the standard price after.
- Ask only for essential information at sign-up; defer the rest.
- tvOS: send a code to another device instead of typing on the TV.
- Sign-up screen must include: subscription name, duration and what each period provides; billing amount localized for each territory and currency; a way for existing subscribers to sign in or restore purchases. Plus links to Terms of Service and Privacy Policy (also in App Store metadata).
- Put billing totals in the most prominent position; per-period breakdowns in subordinate positions for comparison.
- Explain free trials clearly, especially that payment starts automatically when the trial ends; state the trial length and the amount billed after.
- Put a subscribe option in settings, where people look for it.

**Offer codes (iOS, iPadOS)**
- Give new, existing and lapsed subscribers free or discounted access through online or offline channels (email, events, printed on products).
- One-time use codes: unique, generated in App Store Connect, redeemable by URL, in app, or in the App Store. Good for small or restricted distribution.
- Custom codes: your own (NEWYEAR, SPRINGSALE), redeemable by URL or in app only. Good for mass campaigns. Alphanumeric ASCII only, no special characters (including Chinese or Arabic characters).
- Explain offer details plainly. Tell people where to redeem custom codes (not in App Store account settings).
- Support in-app redemption: you only build the button that opens the system flow ("Redeem Code" on paywall, onboarding or settings). The system screens show something like "1 month free, then $4.99 per month".
- Supply a promotional image (otherwise the app icon is used).
- After redemption, put people straight into their new benefits: welcome new subscribers, tour new features for upgraders. Be ready for people who subscribe before ever opening the app; make any required account creation smooth.

**Managing subscriptions**
- Let people upgrade, downgrade or cancel without leaving the app. It is also a natural place for help and alternative offers.
- Show a summary: plan, price and especially the next renewal date, near the manage option in settings or account. Example settings screen: app name, level, price, next billing date, then Manage Subscription, Restore Purchase, Redeem Code.
- Prefer the system management UI.
- On cancel attempts you may remind people what they lose, suggest another plan or offer a discount; after cancellation, a later personalized win-back offer is fine.
- Always make cancelling easy. A buried or unrecognizable manage option feels like obstruction.

**watchOS**
- Same required sign-up info as other platforms.
- Be honest about differences between device versions; do not imply the watch experience equals the phone one.
- A modal sheet can hold all required info in one scrolling view, with a default Close button back to free content. Custom views also need Close or Cancel.
- Make options easy to compare: one button per option (each locked to its description), or a list with one option per row and a single button whose title updates to the selection.

**For a Windows desktop app:** On the Premium screen, show each plan's full price, period, what is included, trial length and exact charge when the trial ends, plus Restore or Sign in for existing supporters, and never show upgrade prompts to people who already have Premium. Put a clear subscription summary (plan, price, next renewal date) and an easy-to-find Manage or Cancel action in settings, and a help screen whose refund or support option is visible without scrolling. Prompt for Premium at relevant moments (hitting a free limit, opening a locked feature) and land people directly in their unlocked features after purchase or code redemption.

## Apple Pay

Secure payment for physical goods, services, donations and subscriptions, in apps and any browser. People authorize with Face ID, Touch ID, Optic ID, a double-click on Apple Watch, or in browsers a nearby iPhone or Watch, or by scanning a code.

**Offering it**
- Offer it wherever it is supported; never show it where it is not.
- If you check that the person has an active card, Apple Pay must be the primary (not necessarily only) option everywhere you check, and in the same flow, not a separate step. Preselecting it is fine.
- Apple Pay buttons only start payment or Apple Pay setup. Tapping one without setup offers setup.
- A custom payment button must not say "Apple Pay" or show its logo; then show the Apple Pay mark or mention Apple Pay in text on the same page.
- The mark only signals acceptance. Never use it as a button.
- Never hide the button or make it look disabled. If something is missing (size, color), explain after the tap.
- Declare Apple Pay as a payment option in website semantic markup. Websites must have a privacy statement and follow acceptable use rules.

**Streamlined checkout**
- Keep checkout inside your branded flow; avoid new pages or windows (people think they were sent to another site).
- If available, assume people want it: list it first, larger, or separated by a line.
- Buy buttons on product pages for single items, excluding the cart; remove the item from the cart if it was there.
- Express checkout shows the sheet immediately for the whole cart with one shipping method and destination.
- Support coupon and promo codes on the payment sheet, especially for express checkout.
- Collect required options before the button. If missing, highlight the problem with warning text and jump to the field.
- Collect optional info (gift messages, delivery notes) before or after, since the sheet cannot.
- Multiple shipping methods or destinations per item: gather before the sheet.
- In-store pickup: choose the location first, then show its address read-only on the sheet.
- Prefer Apple Pay's contact and shipping data; it is assumed current.
- Do not require an account before purchase. Offer registration on the confirmation page, prefilled from checkout data.
- Report results in the sheet with fixable error messages (bad address).
- Show a confirmation or thank-you page: thanks, ship timing, how to check status. Optional mention like "1234 (Apple Pay)" or "Paid with Apple Pay".

**Payment sheet**
- Only essential information. Do not ask for shipping on a digital gift card; it implies something physical.
- Show the active code or allow entering one.
- Shipping methods with description, cost, optional delivery or pickup date range, using correct calendar and time zone.
- Pickup windows can be offered as a date and time range.
- Line items explain extra charges, discounts, pending costs, add-on donations, recurring and future payments (label, cost, and frequency for recurring). Not an itemized product list.
- Keep line items short, one line where possible.
- "Pay [Business Name]" on the total line, matching the bank statement name.
- Intermediaries: "Pay [End Merchant] (via [Your Business])".
- If the final cost can change after authorization (ride fare, tip), explain it and show a subtotal marked "Amount Pending"; preauthorized amounts must be shown accurately.
- Handle errors gracefully. Do not add your own spinners; the sheet shows progress.

**Website icon**
- Used during authorization (notably Handoff) and in Wallet for subscriptions: 60x60 pt, 120x120 px @2x and 180x180 px @3x.

**Errors**
- Validate when the sheet appears, when fields change, and after authentication. Before authorization only card type and a redacted shipping address are available, so validate what you can early and always show errors on failure.
- Do not force your business rules: ignore irrelevant extra data and infer missing data. Example: accept Zip+4 when you need 5 digits; accept phone numbers with or without dashes and country code.
- Send a custom message and the correct status code so the system highlights the right field.
- Be specific: "Zip code doesn't match city" instead of "Address is invalid"; "Shipping not available for this state". Noun phrases, sentence case, no ending punctuation, 128 characters or fewer.
- On cancellation or timeout, cancel any in-progress payment; people restart with the button.

**Subscriptions**
- Fixed amounts, or variable where allowed. Initial authorization may include discounts and fees.
- Make billing frequency and terms clear before the sheet; frequency can show on it.
- Line items restate frequency, discounts and upfront fees. If nothing is charged now, say when billing will happen.
- Trials: line items for the trial amount ($0 if free), the regular amount and the date regular billing starts.
- The total line shows what is charged right now.
- Only show the sheet for changes that cost more; decreases or no change need no authorization.
- Billing agreement field is a short plain-language summary, not formal terms; leave blank when unsure.

**Donations**
- Approved nonprofits only. Line item like "Donation $50.00".
- Preset amounts ($25, $50, $100) plus Other Amount.

**Buttons**
- Always use the system API: approved captions, fonts, colors, proportional scaling, auto localization, adjustable corner radius, built-in VoiceOver text. Never draw your own.
- Types: Buy, Pay (bills, invoices), Check Out, Continue (match sibling buttons), Book, Donate, Subscribe, Reload, Add Money, Top Up, Order, Rent, Support, Contribute, Tip, and plain Apple Pay (smaller minimum width or no call to action; also the automatic fallback). Some show the default card image.
- Set Up Apple Pay button: for supported devices not yet set up, in Settings, profile or an interstitial page.
- Styles: automatic (follows system appearance), black (light backgrounds with enough contrast, never dark), white with outline (light backgrounds lacking contrast, not dark or saturated), white (dark backgrounds).
- At least as large as other payment buttons, no scrolling needed to see it.
- Side by side: Apple Pay to the right of Add to Cart. Stacked: above it.
- Corner radius can match your other buttons, from square to capsule.
- Minimums: plain Apple Pay 100 pt wide (100 px @1x, 200 px @2x) by 30 pt tall (30 px @1x, 60 px @2x). Book, Buy, Check Out, Donate, Set Up and Subscribe variants 140 pt wide (140 px @1x, 280 px @2x) by 30 pt. Margins at least 1/10 of button height. Localized titles vary in length; if too small, the system swaps in the plain button (no swap for Set Up).

**Mark**
- Signals acceptance among other payment brand marks. Only height may change, and it must be equal to or larger than other marks. No width, radius, ratio changes, symbols, border removal, shadows, glows, reflections, flips, rotation or animation.
- Clear space at least 1/10 of its height; do not share a border with other graphics.

**Writing about it**
- "Apple Pay": two words, capital A and P; never plural or possessive. All caps only to match an all-caps style.
- Never use the Apple logo in place of the word Apple. In the US use the registered mark (R) on first body mention, but not in a checkout selection list.
- Use your own font and size; do not mimic Apple's typography.
- Do not translate it.
- Text-only Apple Pay in a payment chooser only if every option is text-only; otherwise use the mark.

**Platforms:** iOS, iPadOS, macOS, visionOS, watchOS. Not tvOS.

**For a Windows desktop app:** If Premium checkout opens a web payment page, keep the hand-off clearly branded and explained so it does not feel like being sent somewhere unknown, and never require account creation before paying. Payment and validation errors must name the exact field and the fix ("Zip code doesn't match city"), be forgiving of format, and stay under about 128 characters. For subscriptions or trials, show what is charged today, what is charged later, and the date it starts, and do not ask for re-authorization when a change costs nothing extra.

## Augmented reality

Camera-based experiences that place virtual 3D objects in the real world (ARKit). Guidance is for iOS and iPadOS.

- Offer AR only on capable devices. AR-first apps should be limited to ARKit devices. Optional AR features should simply not appear on unsupported devices, rather than showing an error.

**Best practices**
- Give the display to the scene; avoid clutter.
- Realistic objects: detailed lifelike textures, correct scale, placed on detected surfaces, match lighting and camera grain, soft top-down shadows, update as the camera moves. Render at 60 frames per second so objects do not jump or flicker.
- Prefer small or coarse reflective surfaces, since reflections are approximations.
- Use sound and haptics to confirm contact; background music can add immersion.
- Minimize text in the environment.
- Extra info or controls go in screen space (fixed position, easy to find).
- Persistent controls can be indirect 2D controls, placed so people need not change grip, and translucent to avoid blocking the scene (Measure app mixes translucent and opaque).
- Expect varied environments (small rooms, no flat surfaces). State requirements up front; consider different feature sets per environment.
- Comfort: avoid holding the device close or at awkward angles for long; keep game levels short with downtime.
- Introduce movement gradually.
- Safety: avoid encouraging large, sudden or sweeping motions.

**Coaching**
- Use the system coaching view during initialization and relocalization after interruptions.
- Hide unrelated UI while coaching shows.
- Custom coaching is allowed; model it on the system view.

**Placing objects**
- Show when to find a surface, then a placement indicator aligned with the detected plane.
- Place immediately with current data, then refine subtly; nudge objects back if placed past a surface edge.
- Guide to offscreen objects with visual or audio cues (an edge indicator pointing the way).
- Do not try to align precisely with surface edges; edges are estimates that change.
- Use plane classification (furniture only on "floor", game board on "table").

**Interactions**
- Prefer direct manipulation; indirect controls can work better when people are moving.
- Standard gestures: one-finger drag to move, two-finger rotate to spin.
- Keep it simple: limit movement to the 2D surface and rotation to one axis.
- Accept gestures near small, thin or distant objects as targeting them.
- Allow scaling only when it makes sense (fantasy scenes yes, real furniture preview no). Never use scaling to fake distance.
- Test for conflicts between similar gestures (pinch versus rotate).
- Movement should follow the scene's physics; objects stay attached to surfaces and never vanish or jump while being moved, rotated or resized.
- Use motion and proximity too (a character turns to look at an approaching person).

**Multiuser**
- Maps merge automatically. Consider people occlusion. Let late joiners enter via implicit map merging.

**Real-world objects**
- Reference images or 3D objects can trigger content (a poster spawns ships, a sculpture summons a guide).
- When a detected image disappears, wait up to one second before fading out attached objects to avoid flicker.
- Keep 100 or fewer active reference images; switch sets by context (for example by museum area, using location with permission).
- Limit images that need tracked positions; use tracked images only when the image may move or attached content is small relative to it.

**Communicating**
- No jargon (ARKit, world detection, tracking). Friendly alternatives: "Unable to find a surface. Try moving to the side or repositioning your phone." instead of "Unable to find a plane. Adjust tracking."; "Tap a location to place the [object]." instead of "Tap a plane to anchor an object."; "Try turning on more lights and moving around." instead of "Insufficient features."; "Try moving your phone more slowly." instead of "Excessive motion detected."
- In 3D, prefer 3D hints (a rotation ring around the object) over 2D text overlays; use text only if people ignore contextual hints.
- Critical text in screen space. Text in 3D faces the viewer and keeps the same size at any distance.
- Offer a "tap for more" indicator where details exist.

**Interruptions**
- Tracking stops during interruptions; objects may reappear wrong. Relocalization tries to restore them.
- Use coaching to help people return the device to its earlier pose.
- Hide objects during relocalization, show them again in their new positions.
- Embed non-AR tasks inside AR to avoid leaving it (change upholstery without exiting).
- Let people cancel relocalization; provide a reset if coaching fails.
- If the front camera loses a face for more than about half a second, show a visual indicator with minimal text.

**Problem resolution**
- Always offer a reset; never make people wait for conditions to improve.
- Suggest fixes in friendly words: insufficient features, "turn on more lights and move around"; excessive motion, "move your phone slower"; slow surface detection, "move around, add light, point at a textured surface".

**Icons and badges**
- AR glyph only for starting ARKit experiences; only size and color may change. Clear space 10% of glyph height.
- AR badges (with "AR" text, or glyph-only) mark items viewable in AR. Do not alter or recolor. Prefer the full badge; glyph-only for tight spaces.
- Badge only when the collection mixes AR and non-AR items. Same corner every time, visible but not covering important detail. Clear space 10% of badge height.

**Platforms:** iOS, iPadOS. Not macOS, tvOS, watchOS. visionOS uses ARKit with permission for surfaces, hand tracking, custom gestures.

**For a Windows desktop app:** Mostly not applicable. Transferable lessons: hide features the system cannot support instead of showing errors (for example a connection or OBS feature when the software is missing, or explain clearly), and write status and error text in friendly, everyday words with a concrete next step rather than technical terms. Always give a way to reset or start over when something gets stuck.

## CareKit

Framework for care-plan apps (chronic illness, recovery, wellness). CareKit 2.0 has CareKit UI (prebuilt views) and CareKit Store (on-device database of patients, care plans, tasks, contacts), synced automatically with the UI.

**Data and privacy**
- Must provide a clear privacy policy URL at submission.
- Get permission before using data from system features, and protect all data whether entered or gathered.
- HealthKit: request access only when needed and in context (ask for weight when logging weight, not at launch); request every time, since permissions can change. Add a few short sentences to the system permission screen explaining why and the benefit; do not build look-alike permission screens. Manage health sharing only through system privacy settings; no in-app screens that change data flow.
- Motion data (with permission): standing, walking, running, cycling, driving; step count, pace, flights climbed; custom physical therapy measures.
- Photos (with permission) to share progress with a care team, for example periodic injury photos.
- ResearchKit: surveys, tasks, charts and an informed consent module.

**Views**
- Three categories, each used only for its purpose: Tasks (prescribed actions and logging), Charts (progress), Contact views (call, message, email, map).
- A view has a header (text, symbol, disclosure indicator, optional bottom separator) and a vertical content stack. Layout constraints are handled for you.

**Tasks**
- Fields: Title (required, for example "Ibuprofen"), Schedule (required, "Four times a day"), Instructions (optional, "Take 1 tablet every 4-6 hours (not to exceed 4 tablets daily)"), Group ID (optional, for example medication or exercise).
- Five styles: simple (one step; title, subtitle, button that fills with a checkmark; no content stack), instructions (simple plus text like "Take on an empty stomach"), log (a button to log events, automatic timestamps), checklist (multistep list with descriptions and done buttons, instructions below), grid (compact multistep buttons with short titles, instructions below, exposes its collection view for custom UI).
- Color can reinforce meaning (medications versus activities) but never be the only signal.
- Accurate yet simple: marketing drug names over chemical names; drop redundant words like "take" when context implies them.
- Add videos or images for complex tasks.

**Charts**
- Bar, scatter, line; each with title, subtitle, axis markers, data set; current and historical, auto-updating.
- Highlight narratives and trends (medication count versus pain level).
- Short, non-repeating labels (BPM on the axis, not every point).
- Distinct colors, not shades of one color for different meanings; sufficient contrast.
- Legend when colors are not obvious.
- Always state time units somewhere (axis label if not per value).
- Consolidate large data sets; offset or restructure when very small values get lost next to very large ones.

**Contacts**
- Simple and detailed styles. Color can categorize care team members.

**Notifications**
- Minimize them; combine several items into one when possible.
- Offer a detail view so people can act (mark pending tasks done) without opening the app.

**Symbols and branding**
- Built-in symbols (phone, message, envelope, clock) work best; grid view can show custom symbols, ideally SF Symbols (pill for medication, walking person for exercise).
- Custom symbols must relate to the app or health, never decorative or a corporate logo.
- Branding subtle, through color and tone. No advertising.

**Platforms:** iOS, iPadOS. Not macOS, tvOS, visionOS, watchOS.

**For a Windows desktop app:** Charts (for example stream stats) should use short labels, units on the axis, distinct colors with a legend, and grouping for large data sets, and never rely on color alone. Combine notifications instead of sending one per event, and let people act on them directly. Ask for permissions only at the moment a feature needs them, with a one or two sentence reason.

## CarPlay

Apps on the car display for directions, calls, messages, audio, designed for use while driving. Apps use system templates (audio, communication, navigation); the system renders them and handles all screen sizes and input hardware (touch, knobs, touch pads). CarPlay audio and video apps also run on Apple HomeView unchanged.

**iPhone interactions**
- No interaction on the phone while CarPlay is active; any setup happens before driving.
- Never block CarPlay waiting for phone input; the phone may be in a bag or trunk. Problems that need the phone wait until the car stops.
- Everything must work with the phone locked.

**Audio**
- Coexists with the car radio and navigation prompts.
- Do not autoplay unless the app plays a single source or is resuming interrupted audio. Do not start an audio session until ready, since it silences other sources.
- Start playing as soon as enough is buffered; the system highlights the selection with a spinner meanwhile.
- Show Now Playing once audio is ready; load metadata in the background.
- Resume after temporary interruptions (phone call) if audio was playing; do not resume after permanent ones (Siri starts another playlist).
- You may balance relative levels but never change overall volume.

**Layout**
- System scales everything to look about the same size. Common screens: 800x480 (5:3), 960x540 (16:9), 1280x720 (16:9), 1920x720 (8:3).
- High-value info in a clean, scannable layout; no clutter.
- Consistent appearance; similar functions look similar.
- Primary content large and actionable, placed in the upper half.

**Color**
- Limited palette tied to the logo.
- Interactive and noninteractive elements must not share a color.
- Test in a real car in varied lighting (night glare, direct sun washing out low contrast).
- Look good in light and dark; CarPlay may switch automatically.
- Inclusive color for different color perception.

**Icons**
- Landscape and portrait, @2x (low res) and @3x (high res) assets for everything.
- Mirror the iPhone icon. No black background; lighten it or add a border.
- Icon sizes: 120x120 px @2x, 180x180 px @3x.

**Errors**
- Handle gracefully, report only when truly necessary, and report on the car display. Never tell people to pick up the phone.

**Platforms:** iOS only.

**For a Windows desktop app:** Not applicable as a platform, but the "operator is busy" mindset fits a live streamer: during a show, never require attention-heavy input to keep things running, never auto-start audio that steals output, and surface problems clearly in the main window rather than sending people elsewhere to read them. Never use the same color for clickable and non-clickable elements, and test the theme in both light and dark, including on a stream capture.

## Game Center

Apple's social gaming network: progress, friends, invitations, discovery (Games app, App Store, notifications). Built with GameKit using system UI or custom UI.

**Access**
- On launch, check sign-in and initialize the player if not signed in; this maximizes discovery (Top Played chart, friend recommendations).
- Access point: Apple-designed control that opens the Game Overlay (iOS, iPadOS, macOS) or full-screen dashboard (visionOS, tvOS).
- Show it in menus (main menu, settings), not during gameplay, splash screens, cinematics or pre-menu tutorials.
- Fixed in any of the four corners; it has collapsed and expanded sizes, so keep important controls clear of it. visionOS positions vary by game type.
- Consider pausing the game while the overlay or dashboard is open.

**Custom UI**
- Can deep-link into overlay or dashboard areas (leaderboards, profile).
- Use official artwork unaltered.
- Terminology (use left, avoid right): Game Center (not GameKit, GameCenter, game center; use system translation); Game Center Profile (not Profile, Account, Player Info; system translation of Game Center, localize Profile); Achievements (not Awards, Trophies, Medals); Leaderboards (not Rankings, Scores, Leaders); Challenges (not Competitions); Add Friends (not Add, Add Profiles, Include Friends).

**Achievements**
- Four states: locked, in-progress, hidden, completed. System groups into Completed and Locked.
- Display order follows upload order; match the common path through the game.
- Title and description limited to two lines each, truncated beyond. Title case for titles, sentence case for descriptions.
- Progressive achievements get encouraging system messages ("more than halfway...").
- Unique, high-quality art for each; missing art shows a placeholder.
- Circular mask, keep content centered. iOS, iPadOS, macOS, visionOS: PNG, TIF or JPG; sRGB or P3; 72 DPI minimum; 512x512 pt (1024x1024 px @2x); mask diameter 512 pt (1024 px). tvOS: 320x320 pt (640x640 px @2x); mask 200 pt (400 px).

**Leaderboards**
- Classic (all-time best, never ends; best rhythm score, most coins in a run, longest endless-run time) or recurring (resets on your interval; daily puzzles, seasonal events, weekly mode boards).
- Use leaderboard sets grouped by difficulty, activity type, or genre or theme.
- Unique image per leaderboard. iOS, iPadOS, macOS: JPEG, JPG or PNG; sRGB or P3; 72 DPI; 512x512 pt (1024x1024 px @2x); cropped area 512x312 pt (1024x624 px). tvOS: layered animated images; 659x371 pt (1318x742 px) image, focused 618x348 pt (1236x696 px), unfocused 548x309 pt (1096x618 px). Keep key content safe from cropping in sets and focus effects.

**Challenges**
- Built on leaderboards; time-limited competitions with friends.
- Short skill-based activities of 1 to 5 minutes, playable solo (fastest lap, most enemies in a round, fewest mistakes on a daily puzzle).
- Track the most recent attempt, not overall progress or personal best, so regular players do not get an unfair edge.
- Deep-link to the exact mode or level; run required onboarding or tutorial first and tell players they will jump into the challenge after.
- Art: keep primary content away from the title and description overlay; localize any text. JPEG, JPG or PNG; sRGB or P3; 72 DPI; 1920x1080 pt (3840x2160 px @2x); cropped area 1465x767 pt (2930x1534 px). A system gradient sits at the bottom of the card.

**Multiplayer**
- Real-time and turn-based; access through party codes, overlay, dashboard, Games app.
- Party codes are alphanumeric, typically eight characters (like "2MP4-9CMF"). Allow joining late, leaving early, returning; show the current code in game; allow manual entry.
- Support in-game invites (nearby, recent, friends, contacts) or custom UI.
- Activity art uses the same specs as challenges: 1920x1080 pt (3840x2160 px), cropped 1465x767 pt (2930x1534 px).

**tvOS:** optional dashboard top image, a logo or wordmark (not the app icon), 600x180 pt (1200x360 px @2x), PNG, TIF or JPG, sRGB or P3, 72 DPI.
**watchOS:** GameKit works but there is no system Game Center UI on the watch; content shows on the paired iPhone.

**For a Windows desktop app:** For viewer games, leaderboards or challenges a streamer runs (for example chat point competitions), consider recurring boards that reset daily or weekly, challenges of 1 to 5 minutes that score the latest attempt so newcomers can compete, and join codes that allow joining late. Pick one term for each concept and never mix synonyms in the UI (for example always "Leaderboard", never also "Rankings"). Keep titles and descriptions within two lines.

## Generative AI

Using models to create or transform text, images and more (editing text, stories, images, AI dialog for game characters).

**Best practices**
- Design responsibly: consider direct and indirect effects on people and society. Outputs vary with tiny input changes or even the same input, and requests are unpredictable, so robust real-world behavior is harder than a prototype. Aim for inclusive, careful, private experiences.
- Keep people in control: honor clear in-scope requests, handle sensitive content carefully, let people dismiss unwanted content and revert or retry transformations, and clearly mark where AI is used.
- Inclusive: models favor common data and can carry bias. Ask people for the attributes you need instead of inferring personal or cultural traits; ask before assuming (gender identity, relationship type). Test with diverse people.
- Use AI only where it clearly adds value (time saved, better communication, creativity).
- Work well without AI: when AI is complementary, offer a non-AI path (regular emoji alongside Genmoji, normal notifications alongside summaries).

**Transparency**
- Say where the app uses AI so people choose knowingly. Never let people believe AI output or interaction is human. Follow regional disclosure regulations.
- Set expectations about capabilities and limits: short intro tutorial, curated starter suggestions for open-ended prompts, state known limitations up front, show how to get good results and why weak results happen.

**Privacy**
- Choose the model type for privacy as well as capability. On-device: private, fast, offline. Server: more power or context. For server use, process locally where possible, minimize what is sent, tell people data may leave the device, show what is shared, and explain storage and training use.
- Ask permission before using personal or usage data; use the minimum; always offer an opt-out. Explicit permission for storing sensitive data or using it to improve models. Understand third parties' privacy practices. Outputs may leak sensitive data. Stricter rules for kids' apps.
- Explain clearly and concisely how data is used and stored, the benefit of sharing, and whether it trains or improves the model.

**Models and datasets**
- Evaluate capabilities early and hands-on; general versus task-specific models. Availability can depend on device, network and battery (Foundation Models needs a compatible device with Apple Intelligence on).
- Choose diverse datasets, know their origin, hold licenses, give people choices about their data, and budget time to test for bias and misinformation.

**Inputs**
- Guide people with varied example inputs that hint at what is possible.
- Hallucinations: tell people output may contain errors (dates, facts about people). Scope requests tightly; avoid asking for facts unless the model has verified, current data; avoid AI where a made-up answer could cause harm.
- Irreversible or risky actions: consider the cost of mistakes. Do not automate destructive actions (deleting photos) or hard-to-undo ones (purchases on someone's behalf). Ask for confirmation before significant actions. Follow model usage policies and local regulations.

**Outputs**
- Easy refine or revert: Edit, Undo, Retry, Adjust near the content, and a clear signal when a correction took effect.
- When output is blocked or poor, coach people toward better requests (Image Playground: "Unable to use that description") and offer example requests.
- Reduce harm through design and testing: test out-of-scope, unrelated, vague, poorly phrased, sensitive, controversial and deliberately harmful requests; set and challenge policies; feed findings back.
- Avoid reproducing copyrighted content: build on models with protections, curate inputs (pre-approved prompts), instruct the model to avoid mimicking specific content or styles.
- Plan for latency: generative models are slower than real-time ML; show a loading experience or generate in the background while people continue.
- Specific progress messages ("Finding substitutions for ingredients", "Summarizing key themes from your notes") instead of "Processing...". On failure, plain-language explanation and a clear next step.
- Consider multiple meaningfully different results to choose from, for control and to close the gap between interpretation and intent.

**Continuous improvement**
- Improve over time: some fixes (blocked word lists) can ship independently of app releases; bigger changes align with releases. Plan fine-tuning, retesting and prompt engineering when switching base models. Test every model update.
- Collect feedback on outputs: voluntary, non-interrupting placement, quick thumbs up and down, optional detailed feedback; act on it quickly.
- Keep the model separable from the experience so models can be swapped as capabilities change.

**Platforms:** no extra notes for any platform.

**For a Windows desktop app:** Label the AI assistant clearly as AI, state what it can and cannot do with starter example prompts, and keep a non-AI path for everything it helps with (people can still build recipes by hand). The assistant must never take destructive or hard-to-undo actions (deleting recipes, sending chat, spending, going live) without an explicit confirmation, and every generated result needs Edit, Undo or Retry plus specific progress text ("Building a raid alert recipe") and plain-language failure messages with a next step. Tell people exactly what data is sent to a server model and whether it is stored or used for training, ask before using personal data, and offer optional thumbs up and down feedback.

## HealthKit

Central repository for health and fitness data on iOS, iPadOS, watchOS. Apps can read and write with permission.

- Do not request health data unless the app provides health or fitness functionality. Example: a nutrition app reads weight and activity to set calorie goals and writes logged calories back.

**Privacy**
- Must request permission and protect data, then keep trust by showing clearly how it is used.
- Clear privacy policy URL at submission.
- Request only when needed and in context (weight access when logging weight, not at launch). Request each time, since permissions change.
- Add a few short sentences to the system permission screen explaining why and the benefit; no custom look-alike screens.
- Manage sharing only through system privacy settings; no in-app screens that affect data flow.

**Activity rings**
- Only for Move, Exercise and Stand; never for other data, and never show those three in another ring-like element.
- One person only, with a clear label, photo or avatar showing whose.
- Not decoration (no labels or backgrounds), not branding (no app icons or marketing).
- Never alter ring or background colors, filters or opacity; design the surroundings to fit. Scale appropriately.
- Outer margin at least the distance between rings; nothing may crop or intrude. To show in a circle, round the container's corners instead of masking.
- Separate other ring styles with padding, lines, labels, color or scale.
- Activity notifications only with app-specific info; never repeat system progress updates or show rings in notifications.

**Apple Health icon**
- Apple-provided only; do not mimic.
- Show the name "Apple Health" near it.
- No smaller than other health app icons in the same view.
- Not a button; only signals compatibility.
- No masks, circular shapes, borders, overlays, gradients, shadows or effects.
- Clear space at least 1/10 of its height; do not composite onto other graphics.
- Not within text or as a stand-in for the words.
- Never show Health app images or screenshots.

**Editorial**
- Say "Apple Health" or "the Apple Health app".
- Do not say "HealthKit" to users; it is a developer term. Say "works with the Apple Health app" or "uses data from the Apple Health app".
- "Apple Health": two words, capital A and H; all caps only to match an all-caps style.
- Use the system's translation of Health.

**Platforms:** iOS, iPadOS, watchOS. Not macOS, tvOS, visionOS.

**For a Windows desktop app:** Never show developer framework names to users (say "works with Twitch" or "connects to OBS", not internal API or library names). Request access to accounts or data only when a feature first needs it, with a short reason, and let one settings place be the single source of truth for what is connected.

## HomeKit

Control of home accessories via Siri and the Home app. Apps can help with setup, naming, configuration, custom features, automations and support.

**Object model and terms (use these exactly)**
- Home: root of a hierarchy; a person can have several homes (home, office, other places).
- Room: just a meaningful name (Bedroom, Office), no size or location.
- Accessory: a physical device; category is its type (thermostat, fan, light). Help assign category when needed, for example a switch takes the category of what it controls.
- Service: a controllable feature (light, door); some accessories have several. Never say "service" in UI; use descriptive names like "garage door opener". Siri uses service names.
- Characteristic: a controllable attribute (speed, brightness). Never say "characteristic" in UI.
- Service group: services controlled as a unit ("reading lamps").
- Action: changing a characteristic.
- Scene: a set of actions across accessories ("Movie Time", "Good Morning"). The API calls it "action set"; always say "scene" in UI.
- Automation: accessories react to location, time, another accessory, or a sensor.
- Zone: optional group of rooms ("upstairs").

**Model rules**
- Respect the hierarchy even if your UI is organized differently, because people need locations for voice control.
- Surface room and zone info in accessory detail views, not buried settings.
- Account for multiple homes in detail views.
- Do not duplicate home settings or make people set things up again; defer to the Home app.

**Setup**
- Use the system setup flow (naming, network, pairing, room, category, favorites in a few steps).
- Purpose string explaining access, for example "Lets you control this accessory with the Apple Home app and Siri across your Apple devices."
- No required account or personal info; optional accounts for extra cloud services only after setup.
- Honor the chosen setup path; do not force other platforms' setup during it.
- System setup first, then an optional custom post-setup experience for unique features.

**Naming**
- Suggest good names; never company names or model numbers.
- Validate renames: only letters, numbers, spaces and apostrophes; start and end with a letter or number; no emoji. Right: "Reading lamp", "2nd garage door". Wrong: emoji lamp, "#2 garage door". On failure, briefly explain and suggest alternatives.
- Discourage location in names ("kitchen light"); help move it into the room or zone assignment.

**Siri**
- After setup, show a few example phrases using the chosen names.
- Later, teach more complex phrases in context (in a scene view: say "Hey Siri, set 'Movie Time'").
- Siri understands homes, rooms, zones, services, scenes, categories and characteristics (brighter, dim, open, occupancy), even "It's dark in here" via the current HomePod room.
- Suggest zones and service groups where useful.
- Offer shortcuts only for features HomeKit lacks (ordering AC filters), never duplicates; explain the difference between HomeKit voice control and shortcuts.

**Custom functionality**
- Be clear what your app does versus what the Home app does (build a scene with your lights, then suggest adding shades and TV in the Home app).
- If your database differs, defer to HomeKit and reflect outside changes automatically. If people must resolve a conflict, show it visually (old and new names side by side).
- Ask permission before writing to the HomeKit database; never overwrite without explicit direction.
- Cameras: do not cover the image (alerts are fine); show a microphone button only if two-way audio is supported.

**Icons**
- HomeKit icon for setup and instructional content; Apple Home app icon when referring to the app or linking to its App Store page. Apple-provided only.
- Black, white, or custom color variants, matching other tech icons; treat consistently with them (in shapes if they are).
- Noninteractive only (except the Home app icon linking to the App Store).
- Not inline in text or as a word replacement; it may lead a line. Name below or beside, in your font.

**Writing**
- Your app is more prominent than HomeKit or Apple Home.
- Trademark rules: no Apple marks in your app name or images; exact names, singular, not possessive, not translated; no category descriptors (say iPad, not tablet); no implied sponsorship; correct credit lines in legal text; mention Apple devices and OS only in specs or compatibility. Right: "from your iPhone or iPad"; wrong: "from your iOS devices".
- "HomeKit": one word, capital H and K. "Apple Home": two words. All caps only to match an all-caps style.
- Not a descriptor: "work with HomeKit", "HomeKit-enabled thermostat", "use HomeKit with [App]"; not "HomeKit lightbulbs".
- HomeKit does not act: "Back door is unlocked with HomeKit", not "HomeKit unlocked the back door".
- "Apple HomeKit" allowed. "HomeKit" fine in setup and instructions ("Open HomeKit settings").
- First mention "Apple Home app", later "the Home app"; never just "Open Home".

**Platforms:** no extra notes for any platform.

**For a Windows desktop app:** When Cuetra mirrors data owned by another system (OBS scenes, Twitch rewards, Streamer.bot imports), reflect outside changes automatically, show conflicts side by side for the streamer to choose, and never write back or overwrite without explicit permission. Validate names people type with simple rules and, on failure, explain briefly and suggest working alternatives. After setup, show a couple of concrete examples built from the streamer's own names (for example "try typing !hello in chat") to teach what is possible.

## iCloud

Content (photos, documents, more) available on every device with no manual syncing. Core idea: transparency, people just assume they have the latest version.

- Make it effortless: people enable iCloud in Settings and expect apps to just work. If a choice is needed, ask once on first launch: all data in iCloud, or none.
- Do not ask which individual documents to keep in iCloud; automate file management.
- Keep content current, balanced against storage and bandwidth. For very large documents, let people choose when to download, show that a newer version exists, and give subtle progress if a download takes more than a few seconds.
- Respect paid storage: store only what people create and understand, not app resources or regenerable content. Backups include every app's Documents folder, so be selective about what goes there.
- When iCloud is off or in Airplane Mode, no alert is needed, but unobtrusively note that changes will not reach other devices until access returns.
- Store app state and settings too (last page read), but only settings people want on all devices; some differ between work and home.
- Warn and confirm before deleting, since deletion removes the document everywhere.
- Resolve conflicts automatically where possible; otherwise an unobtrusive notice that makes versions easy to compare and pick, as early as possible.
- Include cloud content in search results.
- Games: save progress in iCloud, for example with GameSave, which syncs saves and offers built-in alerts for offline and conflict issues, or custom UI on its data.

**Platforms:** no extra notes for any platform.

**For a Windows desktop app:** If Cuetra syncs or backs up show data (for example a Premium cloud backup), make it all-or-nothing and automatic rather than per-file, quietly show when it is offline or not syncing, and confirm before any delete that will remove something everywhere. Resolve version conflicts automatically when safe, otherwise show both versions clearly and early, and never fill the user's storage with regenerable caches. Sync only settings that make sense on every PC.

## ID Verifier

iPhone apps can read ISO 18013-5 compliant mobile IDs in person, without extra hardware, from iOS 17 (for example venue staff verifying age).

- Benefits: customers share only the minimum data and never hand over a card or their device; Apple handles certificate issuance, management and validation for a trusted, consistent flow.
- Display Only request: data (name, age, portrait) shows in system UI on the verifier's phone for visual confirmation and is never sent to the app.
- Data Transfer request: only with a legal requirement to store or process data (address, date of birth); needs an extra entitlement.

**Best practices**
- Ask only for what you need. For a minimum age, request an age threshold, not the age or birth date. Over-asking erodes trust.
- If eligible, register with Apple Business Register so your official name and logo appear in the customer's verification UI.
- Start with a button labeled "Verify Age" (simple age check) or "Verify Identity" (detailed check, for example name and birth date at car rental pickup). No symbols for the transport (NFC, QR) and never the Apple logo.
- In Display Only, let the verifier record the result with buttons like "Matches Person" and "Doesn't Match Person" so the app gets an approved or rejected value.

**Platforms:** iOS only.

**For a Windows desktop app:** Not applicable as a technology. General lesson: request the smallest possible piece of data for the job (for example a yes or no "is a subscriber" check instead of full account details from a platform), and label action buttons with what they do ("Verify Age") rather than how they do it.
