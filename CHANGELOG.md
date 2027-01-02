# What's new in Cuetra

Every update, newest first. The next update's section is filled in as work lands: add a line under it in the same change as the feature or fix. `tools\release.ps1` uses that section as the release notes, so it is what streamers see in Cuetra updates and on GitHub.

## 0.1.0-alpha.61

Released 1 January 2027.

- New recipe is a bigger window that shows every kind of recipe while you name it. Type the name, press Up or Down to pick Switch, Cycle, Counter, Deck and the rest without leaving the name box, and the right side says what the picked kind does, how one use of it goes and what streamers make with it. Enter makes it, Esc cancels. The kinds under the New arrow open the same window on that kind.

## 0.1.0-alpha.60

Released 1 January 2027.

- Voice control no longer hears every sentence as one of your commands. Before, with a command like "testing", anything you said ran it or showed as "testing" in Heard. Now Heard shows the words you really said, marked No command when they match none.
- Voice control has a Microphone box: pick which mic it listens to, or Windows default. If the mic is unplugged, the status says so.
- Voice control has a Voice AI card: add Talk to your AI with one button, then set its wake phrase, the recipes the AI may run, which ones ask first, its personality and AI service, and whether it answers out loud (in which voice), in chat, or both. It changes the Talk to your AI recipe itself, so Open recipe shows the same settings and you can still add your own steps.
- Recipes have tags: Edit recipe > Tags, from the same list rewards and commands use. Tag a recipe Voice AI and Talk to your AI can run it, whatever category it is in. AI: do what I said takes tags anywhere it takes group names, in Recipes it may run and Ask first. Renaming a tag on Modes > Tags renames it on recipes too.
- Used by, under a recipe's triggers: set what else runs the recipe without leaving it. The Voice AI switch lets Talk to your AI run it (it tags the recipe Voice AI, and adds Voice AI to Talk to your AI's list if that list does not have it yet). Say makes a voice phrase that runs it, with its own voice command and trigger; clear it to take both away. Tags are saved as you pick them. If the AI still runs the recipe through its category, turning the switch off says so. Shut, Used by is one line that says what runs the recipe; Change opens it.
- Voice AI card: Pick recipes lists every recipe that is on, with a switch for each. Switching one on tags it Voice AI so the AI can run it; one that runs through a category stays on and says which. It does the same as the Voice AI switch under a recipe's Used by.
- Stream modes can turn off whole recipes, whatever starts them. Tick Off in a mode under a recipe's Used by, or pick it under Recipes it turns off on Modes. A mode's tags now turn off recipes with that tag too. A skipped recipe says why in Activity, and a chat command still gets the mode's reply.
- Run C#, Run Python and Run JavaScript: Stop after counts from when your code starts, so a busy PC that is slow to start or compile no longer stops your code early.
- A recipe that changes its own variable from a Global variable updated trigger is stopped after 20 times in a row, even when a busy PC runs it slower than 20 times a second. Before, a slow loop like that never stopped.
- Live captions with AssemblyAI: turning captions off no longer loses the last words.
- Live captions: when OBS is reading captions.txt at the moment Cuetra writes it, Cuetra writes the newest words again a moment later instead of leaving old words on screen.
- Updates: when a new version does not start, Cuetra puts the old version back even if Windows keeps a file busy for a moment, instead of leaving a mix of old and new files for you to fix.
- Moving or closing your show right after the leaderboard changed no longer writes leaderboard.txt into the old show folder.
- The Leaderboard has an Achievements tab. Make goals from anything the Leaderboard counts, like 100 messages, 5 hours of watch time or 10 uses of !hydrate, for all time or for each day, week or month, and give a reward in one of your currencies. When a viewer reaches one they get the reward, Activity says so, and the new Achievement unlocked trigger fires with %achievement%, %user% and %reward%, so a recipe can cheer them in chat or play an alert. Each viewer unlocks it once, or once per day, week or month. Turn achievements on or off, edit or delete them, and see who unlocked each one. Before you save, the editor says how many viewers already reach the goal.

## 0.1.0-alpha.59

Released 1 January 2027.

- Vouchers and Discounts: every chat message it sends can be changed. The Vouchers and Discounts pages have a Chat messages form that lists what each message can use, like {viewer} and {item}. Leave one empty to stop sending it. A step can also have its own message, with %variables% too.

## 0.1.0-alpha.58

Released 1 January 2027.

- Your own pages can become widgets: press Make widget on a page's card under Your own pages, or pick the new Your page widget in New widget. The page's folder comes with it, so Gearworks pages that share files still load.
- Every widget card has a Size and an On switch. Copy a widget for a second size, like a chat box at 600 x 250 under the webcam and one at 600 x 800 on the intermission scene. Off fades the widget out on its own link and on every canvas with it, and it stays off after a restart.
- New step Turn widget on or off (Overlays): on, off or toggle, for rewards, hotkeys and Stream Deck buttons. The Gearworks Wheel slides in and out with it.
- New trigger Widget turned on or off (Core > Overlays): runs a recipe when a widget is switched on or off, by its card or a step. Pick one widget or any.
- Each widget card has a Fade box: how many seconds it takes to fade out or in, 0 for at once.
- Vouchers and Discounts: Give a prize from the pool can be told to give a Voucher or a Discount, and a set percent off, so one wheel slot can always be a free gizmo and another always 25% off a gizmo, both picked from your prize pool.
- Vouchers and Discounts: the Discounts page has an On sale panel on the right. Search and pick commands, rewards, recipes or reward tags with the same tabs as the prize pool, and give each a percent off for everyone. Price with discount uses whichever takes the most off: the viewer's coupon, the item's sale or the channel sale.
- Mod pages with a panel on the right use the width of the window: the panel grows with it instead of staying narrow beside empty space.
- Talk to your AI out loud: the new step AI: do what I said, and the starter recipe Talk to your AI on the Voice page. Say Hey Cuetra, lightning strike on sniper, and the AI runs one of the recipes in your Voice AI group on the viewer it meant, even when speech heard the name a little wrong. Someone in chat is picked before someone who is not, and if a name could be two people it asks which one instead of guessing. It only runs recipes you listed, and it answers you out loud. For push to talk, put Listen for speech before it in a recipe a Stream Deck button or hotkey runs: it uses what was heard.
- AI: do what I said can run up to 5 recipes from one sentence, in order, like give bob 500 coins then play the airhorn, and passes amounts and other words to each the way its chat command would get them (%input1% and on). If any viewer in the list cannot be found, none of them run.
- AI: do what I said has Ask first: list the recipes or groups that need a yes, or all. It asks "Are you sure?" and waits 30 seconds. Say yes to run it, or no to drop it.
- AI reply no longer drags your variables into every answer. It still sees the song, volume and other show info, but only brings it up when the message asks about it, so a plain "test" gets a normal reply instead of a remark about your Spotify.

## 0.1.0-alpha.57

Released 1 January 2027.

- Vouchers and Discounts has a prize pool. On the Vouchers page, the Prize pool panel on the right lists what viewers can win: search, then pick from tabs for Commands, Rewards, Recipes and Tags, and press + to add one. Its settings open right there: a weight, whether it gives a voucher, a discount or either, and the percent off, like 10-50 or 25. A tag means any reward with that tag. The new step Give a prize from the pool picks one by weight and gives the viewer a matching voucher or discount coupon, ready for Use voucher and Price with discount. The mod now asks to see your commands, rewards, recipes and tags, so turn it on again on the Mods page.
- Vouchers and Discounts: Gone after, Coupon lasts and a coupon's Lasts now use the same time box as the Delay step, a number with unit buttons like Hours and Days, so 2 days no longer means typing 48.
- Mod makers: a mod page can have a panel on the right (Page.Side), a search can filter as the streamer types (live), forms can have a duration box (Form.Duration), and a mod with the new "library" need can list your commands, rewards, recipes and tags.
- Modes are simpler and have their own page, Modes, right under Live. Put your stream in a mode, like Shared chat or Sponsored, and it turns off the rewards and commands you picked for it: tick them one by one, pick reward tags, or turn off every reward or every command. Switch back to Normal and everything comes back. The mode button in the top bar shows the mode you are in and switches it in one click. Your old reward modes move over by themselves.
- A command that a mode turns off does nothing, Activity says why, and you can set a short reply for chat. Rewards on Twitch pause while a mode turns them off.
- New Stream mode changed trigger, so a recipe can post a note in chat or change a scene when you switch modes. Set reward mode is now Set stream mode.
- The Modes tab on Rewards is now Rewards > Scenes. The reward editor has one list, "Off in these stream modes", instead of two mode lists.
- Tags are simple labels now, for commands as well as rewards. Pick a tag or type a new one in the reward or command editor, then tick it in a stream mode to turn off everything that has it, like tagging spammy commands and rewards for Shared chat mode. Tags moved to Modes > Tags, which shows what has each tag.
- The tag switches (Auto, Off, On), "Off while these tags are on" and the Switch reward tag step are gone, since stream modes do that job. A tag you had switched Off now pauses its rewards, and Activity lists anything else that changed. Recipes that switched a tag off now pause its rewards, and on or auto resumes them. The Stream Deck Tag key pauses and resumes every reward with the tag.
- Quick action buttons in the Chat window, on a viewer card and in the Events feed no longer wait for the last click to finish. Click as often as you like and each click runs the recipe again.
- The Leaderboard and viewer profiles have an Edit switch for fixing numbers by hand when something went wrong. On the Leaderboard, balance, watch time, messages, rewards, bits and subs turn into boxes; on a profile, every number does, including words, cheers, sub months, gifted subs, raids and days active. Type a number and press Enter or click away to save it. Points changes go in the points ledger, watch time changes never set off milestones, and the rest show in the viewer's History as Corrected. The Leaderboard counts all time and holds still while you edit, then re-sorts when you turn Edit off.
- Save (Ctrl+S) no longer freezes Cuetra while it makes a backup. Your edits are written right away and the backup is made in the background, which matters when your show holds big overlay videos. A note says when the backup is done, or if it failed. Pressing Save again while a backup is still going saves your edits without starting a second backup, and closing Cuetra waits for the backup to finish.
- Copy icon and color and Paste icon and color now work on everything with an icon or color: commands, timers, queues, voices, sounds, rewards, chat quick action buttons and their categories and folders, not only recipes. The Icon and color window has Copy and Paste buttons too, so a look copied on one page or window pastes in any other, including editors for steps, rewards, voices and goals.
- Follows and subs that come in while Cuetra is closed are no longer missed. At the next start Cuetra asks Twitch who followed or subscribed since it was last connected and runs your Follow, Subscription and Gift sub recipes for them, so a "give new followers Cog Coins" recipe still pays out. They carry caughtUp = true (and followedAt for follows) so a recipe can tell. Nobody is given twice, and the first start only notes where things stand. Turn it off or change the limit of 200 on Connections > Twitch; Activity says how many were caught up and names anyone left out. Twitch does not keep resub messages, sub months or gift bomb details, so those cannot be caught up.

## 0.1.0-alpha.56

Released 1 January 2027.

- Right-clicking a row in a recipe's list of states opens its own menu again (Test, Turn off, Settings, Move up, Move down, Delete). Before, it only offered Add.
- Cases, variants, cards, cues and goals each have an on and off switch in the list. An off one is skipped when the recipe picks by itself, and Test still runs it. A deck leaves off cards out of its count, like "2 of 2".
- The new window button beside the list opens the recipe's states in their own window: a roomy list with a switch, Settings, Move up, Move down and Delete on every row, next to the picked one's steps. It follows the recipe you pick on the Recipes page.
- New trigger, Core > Test: it never fires by itself and holds arguments, like rawInput = Mowbrizzle_, for trying a recipe out. Right-click it > Simulate this trigger, or Run this test for real. A user, userName or rawInput argument is also who the run is from.
- Get profile image now works in simulations: a simulated viewer with a real name gets their real picture.
- Dropdowns that showed text like "TriggerInfo { Id = ... }" when closed now show the name, like "Twitch > Channel Points". In Edit scenario the role switches sit two to a row so their labels no longer run into each other.

## 0.1.0-alpha.55

Released 1 January 2027.

- Recipes with states list them down the left of the Steps panel instead of in tabs. Each row has the full name and a line saying what it does: a card's chance and whether it is drawn, a case's values, a variant's rule, a cue's time, a goal's number, or when a stage moves on. Switch, hold and momentary recipes get an On and Off toggle instead. In a narrow window the list folds into a dropdown. Right-click a row to move it up or down.
- A deck's pill reads "4 of 5" instead of "4 of 5 left", and a deck with every card drawn shows as full instead of "0 of 5", since the next draw shuffles them all back in.

## 0.1.0-alpha.54

Released 1 January 2027.

- Fixed: one of your own pages on a canvas could not load files it shares with the pages beside it, like `../shared/js/...`, so a page that worked at its own address showed nothing in OBS through its canvas link. A page in a folder of UserData/Overlays now gets that whole top folder on its canvas. A canvas made before this is fixed the next time you Open the page from Your own pages.

## 0.1.0-alpha.53

Released 1 January 2027.

- Pages can bring their own test buttons. Put a `cuetra-tests.json` file beside a page in UserData/Overlays, and Overlays > Canvas > Test and console shows its tests in a This page list, each with its own fields (typed in, or picked from a list). A test sends an overlay event, a WebSocket broadcast or runs one of your recipes simulated, and %names% in it are filled from its fields, your global variables and the test user. A field left empty leaves that setting out, so the page uses its own default. Saving the file updates the list.

## 0.1.0-alpha.52

Released 1 January 2027.

- Variants recipes: each variant now has its own settings window. Press + to add one, or the gear (or double-click the tab) for the one shown. Pick any variable for it to look at, like %artist% or %userName%, how to compare (is, is not, contains, starts with, ends with) and its values. Different variants can look at different variables.
- Variants recipes: Delete variant is now in the variant's settings window, as well as on the tab's right-click menu.
- Fixed: the Chat button on a canvas's Test bar did nothing you could see. It now sends a practice chat line, so a chat overlay or your own chat page on the canvas shows it, and your chat recipes still run, simulated.

## 0.1.0-alpha.51

Released 1 January 2027.

- A new Viewer Groups page. Broadcaster, Moderators, VIPs and Subscribers now work like your own groups: add anyone by hand (a friend who is not a mod on Twitch), take anyone out and they stay out even while Twitch still lists them, and give them rules. Each group shows its ways in with a switch and a count: Twitch's list, the badge on a chat line, you as broadcaster (Moderators), rules and by hand. The table says how each person is in the group, with filters for From Twitch, Badge, By rule, By hand and Kept out. Right-click someone to keep them in whatever Twitch says, let them back in, open their profile or add them to another group.
- Group settings for every group but Everyone: icon and color, which platforms count, and whether people the rules added stay when they stop matching. Read from Twitch again reads your moderators and VIPs at once.
- Recipes can now add and remove viewers in Broadcaster, Moderators, VIPs and Subscribers, and If viewer is in group works for any viewer name, not only the one who ran the recipe.
- A new recipe type, Variants: one list of steps on the Base tab, plus variant tabs that change some of their settings. For example, a now-playing header that uses a different animation only when a certain artist plays. Each run looks at a value you pick (Edit recipe > Pick a variant by, like %artist%) and the first variant that matches swaps in its settings; when none matches, Base runs as it is. Open a step on a variant tab to change it for that variant only, and right-click > Back to Base to undo it. Fix a step once on Base and every variant keeps the fix.
- The Leaderboard and viewer profiles show each viewer's badges, the same pictures as in chat (your channel's own sub badges included). Hover one to see what it is. Your bot shows as a moderator when Twitch lists it.

## 0.1.0-alpha.50

Released 1 January 2027.

- Raid Start and Raid Cancelled triggers now fire for real. Raid Start fires when Cuetra starts a raid (the Start raid step or /raid in the Chat window), with the channel you are raiding, its picture and how many viewers are going along. Raid Cancelled fires when Cuetra cancels it (Cancel raid or /unraid) and says who the raid was for. Twitch does not tell apps about raids started on Twitch itself, so those do not fire them.
- Fixed: you and your bot did not show in the Moderators group. Cuetra now reads your moderators and VIPs from Twitch when you sign in, follows mods and VIPs you add or remove on Twitch, and remembers them for the next start. The Viewer Groups page lists who is in Broadcaster, Moderators and VIPs, and viewer profiles, the Leaderboard and the group steps see them too.
- Your own chat pages on a canvas (a Code or Folder layer with cuetra.js) now know who wrote each line: every chat.line has the viewer's login, their roles (broadcaster, moderator, vip, subscriber) and whether it is their first message, so a page can color or place lines by role.

## 0.1.0-alpha.49

Released 31 December 2026.

- AI reply has Wait for its whole queue, under Wait until it ends, like Speak text. The recipe carries on only after the last answer from that step has been read, including answers from viewers who asked while it was talking. On a one at a time queue the next answer lines up right away instead of waiting its turn, so a puppet on screen stays up until chat has had all its answers.
- Fixed: replies from AI reply and Send message never reached chat when they answered a message you typed in Cuetra. Twitch said "Message cannot be replied to." because it never saw that message's id. Those now go out as a plain message, and Activity says why. When Twitch refuses any other reply, Cuetra sends the same words again as a plain message so chat still gets them.
- The voice player is now a small card floating over the bottom of the page, so it no longer pushes the page up when someone starts talking. Hide it from the card, and show or hide it on any page with the speaker button on the Activity bar. A dot on that button means something is being said while the player is hidden.
- The Chat window header moves: its pages slide in from the arrow you pressed, the page dots glide, a recipe's line drops in, and the strip opens and closes smoothly instead of jumping.
- A new look for how Cuetra moves, chosen in the motion lab: pages and tabs slide the way you went, drop-downs grow out of their box and right-click menus out of the spot you clicked, dialogs rise into place, buttons press in deeper and spring back, switches spring across, new chat lines push the older ones up, the top bar message drops in from the top, a wrong entry shakes its message, and a dragged row keeps its speed as it settles.
- Reduce motion now also turns off the Chat window header's animations.

## 0.1.0-alpha.48

Released 31 December 2026.

- Show in chat header's animations have their own settings. Slide in, fade and pop: slow, normal or fast. Slide in: comes in from below, above, the left or the right. Pop: bounce on or off. Typewriter: letters a second and a blinking cursor. Scroll across: scroll speed, right to left or left to right, and Ends: when its time is up, or after 1, 2 or 3 passes, so it leaves as soon as the text has gone all the way by. The step window only shows the settings of the animation you picked.
- AI reply knows what is going on in your show. It sees your variables, so "what song is this?" gets the song from your song variable. It sees the Leaderboard too: the viewer asking's points, watch time, how many times they redeemed each reward or used each command, and their place on each board, plus the top 5 of each board, so "how many times have I redeemed Hydrate?" and "who has the most points?" get real answers. It reads the last 20 chat messages so it can join in on what chat is talking about. It works these into a natural sentence to the viewer instead of reading out values, and says it does not know rather than guessing a number. Each can be turned off or limited on the step (Let it see your variables, Only these variables, Let it see viewer stats, Recent chat to remember). Variables with token, secret or password in the name are never sent, and chat older than 2 hours is left out.
- The arrow keys work while you type in a search box or a drop-down: Up and Down move the highlight through the list, the cursor stays in the box, and Enter picks the highlighted row. This covers Search to add step or trigger, drop-downs you can type in, and drop-downs with a search box.
- OBS scene and viewer group rules are picked from a list, never typed. Each pick shows as a chip you can take off. Without OBS connected, the scene rule says to connect it to get your scenes. Viewers and skip words are added with Enter and show as chips too.
- The Not while rule reads top to bottom: pick what to wait for, then "If one is going: skip it or wait".
- Empty drop-downs say what to pick, like "Add a viewer group".
- Gives your steps in the trigger window folds away like it does in step windows.
- Long window titles stay on one line: they get a little smaller and end in "..." if they still do not fit, with the whole title on hover.
- The sentence at the top of the trigger window stays short with many rules: it says the first two and how many more, and Show all reads the whole thing.

## 0.1.0-alpha.47

Released 31 December 2026.

- Every builder on Overlays is laid out like the Canvas editor: PNG Tuber, Chat overlay, Credits, Captions and the data widgets (Goal, Timer, Viewers, Counter, Variable, Top list) all have the back arrow, name and help at the top, Add to OBS and Copy browser source on the right, your pieces on the left, the stage in the middle, settings on the right and a Test bar along the bottom.
- Category bars in Recipes and the other grouped lists light up all the way to the right edge when you hover them.
- Menus, drop-downs and the Search to add trigger or step lists show clearly which item the Tab or arrow keys are on. Search results get a tinted row with an accent bar on the left.
- 14 more trigger rules: only or skip these viewers, skip yourself, followers only, watch time, points, skip words, OBS scene, viewer count, time into the stream, a variable check, not during ads, times per stream (in all or for each viewer) and dates. The new rules that read the show sit under The show in Add a rule.
- Windows and menus always open on the screen: a window that would open or grow past an edge is moved back inside, and a menu taller than the screen scrolls.
- New trigger rule, Not while: hold a trigger back while another recipe runs, any recipe in a category runs, any other recipe runs, or the alert overlay shows. Pick Skip it or Wait until it ends. Activity says what was held back and why, and a waiting one runs as soon as the way is clear (it gives up after 10 minutes).

## 0.1.0-alpha.46

Released 31 December 2026.

- The trigger window is now a rule builder: it shows only the rules you added, one line each, and a sentence at the top reads the trigger back. Add a rule lists the rest, and the two or three rules people use most on that trigger sit under it.
- New trigger rules: a range for bits, raid viewers, sub months, tips and other amounts (at least, at most or between), sub tier (Tier 1, 2, 3 or Prime), first time only (this stream or ever), a chance, every Nth time, hours, days, only or never viewers in your groups, and only while you are live.
- Every trigger, not just commands, can have its own cooldown.
- A shared command can be edited right in the trigger window that shares it. The change is saved to the recipe that made it, and every recipe sharing it gets it.
- Cheer now lists %bits% under Gives your steps.
- Chat settings: deleted messages can be crossed out, dimmed or hidden, and a mod clearing chat gets its own choice of the same three. The OBS chat dock follows both.
- The Chat window shows emoji in color, skin tones and families included.
- New Help page, in the File menu or with F1: short guides to get started, and every page, trigger, step and variable in Cuetra, with search. Each trigger shows the variables it gives and which of your recipes use it, with New recipe with this and Simulate buttons.
- Try it on Help: type a message like Thanks %user% for %viewers% viewers and see what it becomes, with the same sample viewer Simulate uses. Names Cuetra does not know are pointed out.
- Every page's ? card has More in Help, right-click a trigger or step for Open in Help, and Ctrl+K finds Help topics too.
- Fixed: if a slow slash command or quick action finished while you were typing your next chat message, it erased what you typed.

## 0.1.0-alpha.45

Released 31 December 2026.

- Global variable triggers (created, updated, deleted, and viewer variable updated) now have a Which variable box, so a recipe can react to one variable instead of every one.
- Recipes, folders and categories: right-click and pick Copy icon and color, then Paste icon and color on another to give it the same look.
- Add trigger no longer lists triggers that do not work live yet (the ones marked simulate only). They come back by themselves as each one starts working. A recipe that already has one still opens and says so.
- Mod triggers, like Spotify's Song changed, now show their own name and the mod's name instead of "Not in Cuetra's list", and no longer list viewer variables like %user% when no viewer sets them off.
- The Spotify logo, and any mod's own icon, now shows next to its steps and triggers in the Add menus.
- Trigger windows are tidier: the title bar shows where the trigger comes from (Twitch's logo, a mod's own icon) and its On switch. The Event list is gone for triggers you picked from the Add menu, since it already says what they are.
- Trigger windows only ask what applies: which platform only when more than one can send it, and Who can set it off and Ignore bots only when a viewer sets it off. Platforms are listed by name with their logos.
- What a trigger gives your steps is folded at the bottom, each variable with what it holds. Click one to copy it.
- Dialogs no longer show a scroll bar when everything already fits.
- Long window titles, like WebSocket Custom Server Connection Opened, wrap onto two lines instead of being cut off.
- A recipe's Command trigger can now use a command you already made: pick it from the Command list. Both recipes run when someone uses it, with that command's cooldown and who can use it, and Edit command opens it. It keeps working even if the recipe that made it is turned off.
- The Command trigger window is laid out in sections: what viewers type, Only when, Who can set it off, then folded Viewers and groups, Cooldown and counting (now with the cooldown itself) and Matching.
- Fixed: every command made from a recipe's Add trigger got the same inside id.
- Step windows show where the step comes from under its name, with its logo or icon.
- On and off settings in step windows are rows with the switch on the right. {x} appears when you point at a row.
- Send message keeps all its switches in one card. Pin for shows just below it while Pin it is on.
- Pin any Twitch chat message from the Chat window: right-click it, then Pin message, for 1, 5 or 30 minutes or until the stream ends.
- New step: Pin message (Twitch). It pins any chat message by its id, the one that started the recipe by default.
- Step windows list what they give the next steps in a folded section at the bottom. Click one to copy it.
- Favorites in the Add step and Add trigger menus: Ctrl+click any step or trigger to keep it at the top. Ctrl+click it again to take it off.
- The Add step menu starts with Building blocks: Group, If, Delay, Set variable, Run another recipe and Send message. The Add trigger menu starts with the most used triggers.

## 0.1.0-alpha.44

Released 31 December 2026.

- Spotify mod 1.1.2: the Spotify page no longer breaks with "Cannot access child value" while a song from your PC plays, and podcasts now show as playing. A slow or busy Spotify can no longer get the mod stopped: the page says Spotify is slow and the mod tries again on its own, and when Spotify asks Cuetra to slow down, it waits instead of asking again. Ads, empty queues and lists with hidden items no longer break anything.
- Mod pages: if a mod sends something Cuetra cannot draw, the page now says so with a Refresh hint instead of staying stuck.
- Mods that crash or stop answering now start again on their own, after 2, 10 and then 30 seconds, and Activity says so. A mod that keeps stopping (four times in 10 minutes) stays stopped until you press Start again, so a broken mod never loops.

## 0.1.0-alpha.43

Released 31 December 2026.

- Mod pages open much faster, like the Spotify page: long lists show their first 25 rows with a Show more button, and album and playlist pictures load in the background at the size they show, so the window never waits for them.
- Spotify mod 1.1.1: the Spotify page no longer breaks while a song from your PC (a local file) is playing. It shows the song with no heart, and Like song and Add to playlist say Spotify cannot do that with files from your PC.

## 0.1.0-alpha.42

Released 31 December 2026.

- Pages open faster: the last 12 pages you opened are kept ready, so clicking back to one is up to 10 times quicker, and it keeps your scroll place.
- Mod pages with pictures, like the Spotify page, are quicker: album and playlist pictures load at the size they show and are kept, so lists that change no longer download every picture again.
- Overlays now has just two pages, Canvas and Widgets. Your own HTML pages (once on Workspace) are listed on Canvas under Your own pages, and Open puts one on a canvas of its own in the canvas builder. Test and console is still on each page's card. Themes moved to a Themes tab on Widgets, and Chat, Alerts, Credits and Captions widgets pick their theme right on their card.
- Canvas: fixed the editor freezing so nothing could be clicked, scrolled or deleted. It happened when a picked layer's settings were just tall enough to need a scrollbar.
- Canvas: right-click a layer for Duplicate, Copy, Hide, Lock and Delete. The page menu has them too for the layer picked on the stage.
- Canvas: the New canvas button on an empty Canvas page works again, and the list is read again each time you come back, so a new canvas always shows.
- PNG Tuber: the page menu has Delete this avatar..., so an avatar can be deleted without digging through the Avatar panel.
- Step settings: typing in a dropdown that already has a pick, like a Scene, now replaces the pick and shows only the names that match.
- OBS steps: once a scene is picked, like in Source visibility, the Source list shows only what is in that scene.
- OBS filter steps: with a %variable% source, the Filter box now says to type the filter's name, instead of saying the source has no filters.

## 0.1.0-alpha.41

Released 31 December 2026.

- Canvases: an overlay editor with layers, its own sidebar icon and a right-click menu.
- Canvases: moves, with a keyframe timeline and easing.
- Canvases: recipe steps that show, hide, move and retext layers and play moves, and a Test bar that tries them live.
- Canvases: a Widgets library. Make a widget once, place it on any canvas, change it once for all of them.
- PNG Tuber: it is a widget now. Edit it from Overlays > Canvas > Widgets; the PNG Tuber page is gone. If you already have an avatar, a PNG Tuber widget is made for you.
- Chat overlay, Credits and Captions are widgets now too: edit them from Overlays > Canvas > Widgets, or search for them. Your OBS links still work.
- Data widgets: show a goal, timer, viewers, a counter, any variable or a top list as a bar, ring, number, pill, blocks or ticker, with your theme's colors or your own. A Counter is a number variable with +1, -1 and Reset buttons.
- Every widget card has Add to OBS, so a widget goes into OBS without a canvas.
- Overlays > Canvases is called Canvas now. If you hid it, it stays hidden.
- Canvas: crop pictures, videos, widgets and web pages. Double-click a layer or press Crop, then drag the edges.
- Canvas: masks. Show a layer only inside a circle, rounded box, star, heart, a PNG, or the layer below it (text filled with video), with a soft edge or inside out.
- Canvas: a pen tool. Draw your own lines and shapes with corners and curves, edit their points, and draw a line on over time in a move.
- Canvas: share a canvas or widget as one file, with its pictures, videos, sounds and widgets. Import shows what is in it, warns about code, and always comes in as a copy.
- Canvas: folders for layers. Ctrl+click to pick several layers and move or delete them together, Ctrl+G puts them in a folder that hides, fades and moves everything in it.
- Recipes: step groups. Right-click a step > Group > Put in a new group, then Rename it, fold it (it stays folded after a restart), move it, or turn the whole group off. Steps move in and out of a group from the same menu, and Ungroup puts them back. A group runs exactly like the same steps without it.
- Open in new window brings the whole place, with its pages as tabs.
- Spotify mod 1.1.0: full control from recipes. Play any playlist, album, artist, song or your Liked Songs by name or link, jump in a song, volume and mute, shuffle, repeat, switch devices, add to the queue, like songs, add to playlists, save albums, follow artists, search, and read your playlists, recent and top songs. New triggers when the volume, device, shuffle, repeat or playlist changes, and when a song is about to end. Sign in to Spotify once more for the new steps.
- The Spotify page is now a full player: cover, song and playlist, a progress bar you can drag, shuffle, previous, play, next, repeat and like, volume and the device to play on. Tabs show what is up next, your playlists with play and shuffle, search, recently played and your account. It follows Spotify by itself while open.
- Mods can make live pages: pictures, progress bars, sliders, drop-downs, tabs, lists and search boxes, with icon buttons.
- Canvases: Add > Picture link shows a picture from a web address or a variable, like `%spotifyCover%` for the album cover playing now. Text and pictures with variables now change on stream the moment the variable does.

## 0.1.0-alpha.40

Released 31 December 2026.

- Mods: the first mod, Spotify. Sign in with your own Spotify app, see what is playing, play, pause and skip from recipes, and react when the song changes.
- Mods can check on things every few seconds, keep sign-ins in Cuetra's secret store, and have their own logo.
- Mod pages show in the left bar at once, can be moved to any place with Show in, and are found by search.
- A mod made for a newer Cuetra says so, instead of showing compiler errors.
- Accurate live captions with AssemblyAI, on Controls > Captions.
- Voice control page: commands with their words, and a Heard log.
- Chat overlay and Credits pages in the PNG Tuber layout, with test lines, saved looks and moves.
- Open in new window: right-click a page in the left menu.
- PNG Tuber: show and hide each get their own speed, and so can every piece.
- Browser sources keep working after Cuetra restarts.

## 0.1.0-alpha.39

Released 30 December 2026.

- Add to OBS: puts a browser source in OBS for you, and Cuetra keeps its links working.

## 0.1.0-alpha.38

Released 30 December 2026.

- Smoother PNG Tuber stage and show and hide.
- Search no longer sits under the update button.

## 0.1.0-alpha.37

Released 30 December 2026.

- PNG Tuber: hidden stays hidden, pieces can repeat, and Try it plays on the stage.

## 0.1.0-alpha.36

Released 30 December 2026.

- Speak: Wait for its whole queue works on a one-at-a-time recipe queue.
- PNG Tuber: four settings tabs with one job each, and an avatar no longer vanishes after show and hide.

## 0.1.0-alpha.35

Released 30 December 2026.

- Run another recipe skips a recipe that is turned off.
- PNG Tuber: drops in the parts list land where you let go, and show and hide are made of pieces that play together.

## 0.1.0-alpha.34

Released 30 December 2026.

- PNG Tuber: flipped pictures stay in place in the browser source.

## 0.1.0-alpha.33

Released 30 December 2026.

- PNG Tuber: the Motion tab is a list like Filters, with a slider per motion, on and off, and Add motion.
- OBS on another PC: Cuetra says when Windows Firewall turns other PCs away, with a Let other PCs in button.
- Fixed: picking another PNG Tuber motion to adjust no longer crashes Cuetra.

## 0.1.0-alpha.32

Released 30 December 2026.

- PNG Tuber: show and hide each avatar on stream with pop, fade or cut, a hotkey, a step and a trigger.
- PNG Tuber: each motion has its own strength, speed, start, play and end, and the right side has Layer, Motion, Look and Avatar tabs.
- Chat window: scrolling away from the newest line no longer snaps back.

## 0.1.0-alpha.31

Released 30 December 2026.

- PNG Tuber editor: undo and redo, keys, snap to grid, folding panels, frame rate and several motions at once. Each avatar copies its own browser source.
- Browser sources on another PC: OBS on a second PC can load them.
- VTube Studio, Lumia Stream and IFTTT connections and steps.
- Speech to text: Listen for speech, Stop listening and a Speech heard trigger. Live captions with a browser source and captions.txt.
- Request lists, stream summary and live stats, with variables, text files and browser source data.
- OBS: set transition, Studio Mode, preview scene and Transition now.
- Audio levels everywhere: Get audio level, variables, /audio.json and audio.txt.
- New triggers: active window changed, chat quiet, chat busy, viewer count, and a scene on for a while.
- Get pronouns, and pronouns after names in the Chat window.
- 22 more CPH methods for C# scripts.

## 0.1.0-alpha.30

Released 30 December 2026.

- PNG Tuber: an avatar that talks when you do, with expressions, hotkeys, parts, blinking, motion, filters, more than one avatar, packs and mods.
- OBS audio levels: an Audio level trigger and an If audio level step.

## 0.1.0-alpha.29

Released 30 December 2026.

- Name dropdowns everywhere, recipes picked by name, Speak waits for its queue, and a chat menu.

## 0.1.0-alpha.28

Released 30 December 2026.

- Side menu: the chosen pill glides from the line you left.

## 0.1.0-alpha.27

Released 30 December 2026.

- Speak: Simple, Lines and Advanced. Filters before a voice apply to it.
- Select several steps at once, Switch to on Run recipe, and renames follow everywhere.

## 0.1.0-alpha.26

Released 30 December 2026.

- Dialogs keep one size, side windows stay usable, and Variables opens beside the main window.
- Voice output: sound effects play on their own output, so a talking avatar only hears voices.

## 0.1.0-alpha.25

Released 30 December 2026.

- Speak: build a message as lines of voice, words, sound and filters. Preview plays the whole message.
- Filter tags take values, Play again and Save audio on Speak.

## 0.1.0-alpha.24

Released 30 December 2026.

- Speak: recent messages with Copy and Use again, Up brings back what you typed, and a queue right-click menu.
- Original sound weight, %filters%, and OBS events named in the Console.

## 0.1.0-alpha.23

Released 29 December 2026.

- Filter weights, and [echo] tags turn filters on in spoken text.
- Speak uses filters, and Viewer voices has three sections.

## 0.1.0-alpha.22

Released 29 December 2026.

- Set run variable: Auto type and %name% names.
- Hear a filter preset on a voice.

## 0.1.0-alpha.21

Released 29 December 2026.

- Smoother motion: sliding folds and gliding selection.

## 0.1.0-alpha.20

Released 29 December 2026.

- Open and close motion everywhere, a spring for switches, and numbers that count up.

## 0.1.0-alpha.19

Released 29 December 2026.

- Recipes: separate New and Simulate buttons, a practice state and type icons. Chat fixes.

## 0.1.0-alpha.18

Released 29 December 2026.

- Type-to-pick boxes find close names, with no lag typing a scene or source.

## 0.1.0-alpha.17

Released 29 December 2026.

- Add menus: reorder and hide areas in Settings, apps as their own areas with logos.

## 0.1.0-alpha.16

Released 29 December 2026.

- OBS filters: pick Source or Scene first, and hide apps you don't use.

## 0.1.0-alpha.15

Released 29 December 2026.

- One Icon and color row at the top of every editor.

## 0.1.0-alpha.14

Released 29 December 2026.

- Chat header uses the shared icons and colors.

## 0.1.0-alpha.13

Released 29 December 2026.

- Chat header: reminders until done, icons, preview, pinned, hype train and timer pages.
- Variables window with live values.
- Leaderboard keeps simulated viewers off, and can remove a viewer for good.
- Five timing problems fixed in the app.

## 0.1.0-alpha.12

Released 29 December 2026.

- Activities tabs, header strip pages, Show in chat header and a color picker.
- Live: inner scenes fold under their parent, and scenes and audio can be dragged into your own order.

## 0.1.0-alpha.11

Released 29 December 2026.

- Mods: add-ons with their own steps, triggers, pages and data.
- Live: a new layout with a mixer strip per input, filters and stream time.
- Twitch ads: Ads page, schedule, countdowns, snoozes and steps.
- Twitch chat GIFs in the Chat window, OBS dock and overlay.
- Audio filters and sound folders.
- Leaderboard tracking per recipe, and goal bars that ease to new values.
- A new look for Cuetra updates.

## 0.1.0-alpha.10

Released 29 December 2026.

- Sound effects can go up to 200% volume.

## 0.1.0-alpha.9

Released 28 December 2026.

- Home is the landing page again, and Live groups scenes and audio.
- Simulate runs scene and other local steps.

## 0.1.0-alpha.8

Released 28 December 2026.

- Fixed Play sound test, Simulate steps, action search names and OBS pickers.

## 0.1.0-alpha.7

Released 28 December 2026.

- A reworked left menu.

## 0.1.0-alpha.6

Released 28 December 2026.

- Simulate chat with saved chat lines and quick actions.
- Saved chat in folders, with a time to keep it.
- Overlay themes, Twitch polls and predictions from Rewards, custom viewer groups, and a Goals page.
- Viewers can pick their voice, and bad words are replaced in speech.
- Live StreamElements and Streamlabs tip triggers.

## 0.1.0-alpha.5

Released 28 December 2026.

- Cuetra asks Twitch for VIP access, and the recipe list stays usable in a short window.

## 0.1.0-alpha.4

Released 28 December 2026.

- UserData and Backups sit beside Cuetra.exe, and a backup can be restored by dragging it in.
- Shorter recipe errors.

## 0.1.0-alpha.3

Released 28 December 2026.

- Fixed subathon time and stuck OBS text files.

## 0.1.0-alpha.2

Released 28 December 2026.

- Fixed the update helper and GitHub upload.

## 0.1.0-alpha.1

Released 28 December 2026.

- The first alpha: recipes, triggers and steps for Twitch, Kick, YouTube and OBS, a Stream Deck plugin, rewards with modes and tags, Twitch Power-ups and Guest Star, Meld Studio, and updates from GitHub inside Cuetra.
