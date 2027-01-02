# Parity with Streamer.bot

Every feature Streamer.bot documents, and whether Cuetra has it. This is the checklist: nothing is "done" here unless a test proves it works (see AGENTS.md). Update it in the same change as the code, like STATUS.md.

Source: Streamer.bot's public docs at docs.streamer.bot (sub-action index, guide pages, C# methods index), read 23 December 2026 and the sub-action lists read again on 27 December 2026, plus file and setting names from the owner's Streamer.bot 1.10 folder (PLAN.md 5c). Streamer.bot itself was not decompiled.

**Status words**
- **Yes**: a Cuetra step or feature does this, with a test.
- **Part**: Cuetra does some of it, or does it in the app but not as a step.
- **No**: missing.

Every Yes here is built and tested, but tested means against a local fake unless STATUS.md "How sure we are" says live-verified. Only Twitch sign-in, chat and EventSub subscriptions are live-verified so far. A trigger in the list or a simulation that passes is not a Yes for the real platform.

**Trigger settings:** Streamer.bot's per-trigger filters that Cuetra has as trigger rules: bits, viewer, month and amount ranges (at least, at most, between), sub tiers (1, 2, 3, Prime), message contains, platform, roles, viewer groups, bots, command matching and counters, and cooldowns. Cuetra adds first time only, a chance, every Nth time, hours, days, only while live and a block list (Not while: a recipe, a category, any other recipe or the alert overlay; skip or wait), on any trigger.

## Totals

| Area | Streamer.bot | Cuetra Yes | Part | No |
|---|---|---|---|---|
| Sub-actions (steps) | 434 | 271 | 19 | 144 |
| Triggers that fire from the real platform | 439 | 181 | | 258 (simulate only) |
| Integrations and stream apps | 31 | 3 (OBS, Streamlabs Desktop, Meld Studio) | 6 (Twitch; YouTube: chat and chat events; Kick: chat in and out; Discord: Basic Webhook only; StreamElements: tips; Streamlabs: donations) | 22 |
| Servers (WebSocket, HTTP, UDP) | 3 | 2 (HTTP server: every documented request and shared folders; UDP server: DoAction) | 1 (WebSocket server: recipes, events, globals, chat, credits, password, in the documented request format) | 0 |
| C# methods for scripts | about 690 | 85 | | about 605. The 85: SetArgument, TryGetArg, GetGlobalVar, SetGlobalVar, UnsetGlobalVar, LogInfo, LogWarn, LogError, LogDebug, LogVerbose, SendMessage, RunAction, RunActionById, Wait, PlaySound (returns 0), ObsSetSourceVisibility, ObsSetFilterState, WebsocketBroadcastJson, WebsocketBroadcastString, EnableAction, DisableAction, EnableActionById, DisableActionById, EnableReward, DisableReward, UpdateRewardTitle, UpdateRewardCost, UpdateRewardBackgroundColor, TwitchGetUserInfoByLogin, TwitchGetUserInfoById, TwitchGetExtendedUserInfoByLogin, TwitchGetExtendedUserInfoById, TwitchGetBroadcaster, ObsSendRaw, ObsSetGdiText, ObsSetColorSourceColor, EnableCommand, DisableCommand, CommandGetCounter, CommandResetCounter, CommandResetAllUserCounters, EnableTimer, DisableTimer, EnableTimerById, DisableTimerById, GetActions, TwitchGetRewards, UsersInGroup, SetTwitchUserVarById, TwitchAddVip, TwitchRemoveVip, SetChannelTitle, TwitchPollCreate, TwitchPollTerminate, TwitchPollArchive, TwitchPredictionCreate, TwitchPredictionLock, TwitchPredictionCancel, TwitchPredictionResolve, DiscordPostTextToWebhook, TtsSpeak, GetViewerStats, GetTopViewers, SetTwitchUserVar, GetTwitchUserVar, GetTwitchUserVarById, UnsetTwitchUserVar, UnsetTwitchUserVarById, SendAction, TwitchReplyToMessage, TwitchAnnounce, TwitchTimeoutUser, TwitchBanUser, TwitchUnbanUser, Between, ObsSetScene, ObsGetCurrentScene, ObsIsStreaming, ObsIsRecording, ObsStartRecording, ObsStopRecording, ObsStartStreaming, ObsStopStreaming, ObsShowSource, ObsHideSource (scripting.md). GetViewerStats and GetTopViewers are Cuetra names: Streamer.bot has no CPH for the Leaderboard history. Cuetra's own API (args, cuetra.Say, Step, Log, Stop) runs any step by its kind |

The docs' sidebar badges give higher sub-action counts (622 in all) than the titles the pages list. On 27 December 2026 every area was read again: the 18 Points sub-actions (Points: User, Admin, Bulk, Groups, Leaderboards) sit on their own pages, which the Core index does not link, so they were counted as 5 lines before; they are now listed one by one, which took the total from 421 to 434. The other areas' lists matched. Recheck when the docs fill in their "Documentation Needed" pages.

**Cuetra has that Streamer.bot does not:** Achievements on the Leaderboard (goals from any Leaderboard stat, all time or each day, week or month, with a currency reward and an Achievement unlocked trigger; Cuetra's own trigger, so not in the Streamer.bot trigger totals). Audio filters built in (pitch, speed, reverb, echo, low-pass, high-pass, telephone, distortion, robot, lo-fi) on sounds, voices, Play sound and Speak text, with presets on Voice > Audio filters. Undo and redo (Ctrl+Z, Ctrl+Y) for recipes, categories, folders, triggers, steps, commands, timers, queues, voices, sounds, rewards and quick actions, and copy and paste of all of them, with the shortcuts in every right-click menu and in Settings. Incoming webhooks with secret keys and a tunnel for online services (docs/webhooks.md). AI assistants (a local MCP server for Claude, Cursor and other AI apps, docs/ai-assistants.md). The AI steps: AI reply (Claude answers in a personality you write, only when a recipe asks), Ask AI, Summarize chat and If AI flags a message, plus triggers for what AI apps do in Cuetra. A %variable% in any switch, list or slider setting ({x}), checked when the recipe runs. Failed runs point at the step that failed: a red dot on the recipe, the step outlined, and Show step from the Activity error. A Leaderboard with every viewer's full history (chat, commands, rewards, recipes, points, support, variables), sortable and filterable by any stat, with a Hide not present switch and a profile per viewer. Per recipe Track on leaderboards, off by default, so a recipe that runs for everyone does not crowd the board, with past runs counted when it is turned on. Talk to your AI out loud: AI: do what I said picks one of the recipes you allow and the viewer you meant, found in chat or on the Leaderboard even when speech mishears the name, and never guesses between two people.

**Steps Cuetra has that Streamer.bot does not:** turn a widget on or off everywhere it shows (Turn widget on or off, and a Widget turned on or off trigger), math (add, subtract, multiply, divide, mod, min, max, round, absolute), text (length, upper, lower, trim, replace), run variable helpers (append, change by amount, fallback for blank text), race-safe "charge points" (refuses when the viewer cannot afford it), browser overlay alert, countdowns you can add time to or end at an exact time, a Subathon page with a hype train timer and subathon steps and triggers (time left reached, running for, ended), timers on browser sources and in text files for OBS, pick from a weighted list with no-repeat rounds, send to your own overlay pages, chat votes with a Vote ended trigger, wait for a chat answer, scoreboards, keyword sounds, watch time per viewer (this stream and all time) with Watch time reached milestones that fire once per viewer, If watch time is at least, and Get, Add and Reset watch time, Get viewer stats and Top viewers by a stat (any Leaderboard stat, or uses of one command or reward), Get profile image (`viewer.profile-image`, sets `%profileImage%` on Twitch, YouTube and Kick), and the Live room's scene, audio and output buttons, Set input volume (`obs.volume`) and Audio monitoring (`obs.monitor`), and Create Custom Power-up and Delete Custom Power-up (`twitch.power-up-create`, `twitch.power-up-delete`), because Twitch only lets an app change the Custom Power-ups that app made, and Change reward tag (`rewards.tag`) for rewards you marked with your own tag names, Set stream mode (`rewards.mode`) for the stream modes on Modes, which turn off the rewards, commands and whole recipes you picked (also from a recipe's Used by), with a Stream mode changed trigger, and Set reward scene (`rewards.scene`) for the scenes you created on Rewards > Scenes, and tags on rewards, commands and recipes (Modes > Tags) that a stream mode turns off together. For Twitch ads: If an ad is running, If snoozes are left, If an ad is coming up and Wait for the ad to end (`twitch.ad-if-running`, `twitch.ad-if-snoozes`, `twitch.ad-if-soon`, `twitch.ad-wait`), the triggers Ad ended, Ad coming up (a time you pick), Ad schedule changed, Ad snoozes changed and Preroll free time changed, and an Ads page with the next ad, Run now, Snooze, snoozes and pre-roll free time, a text file and a browser source (TwitchAdsTests).

## Sub-actions

### Core (88): Yes 84, Part 2, No 2

| Group | Sub-action | Cuetra |
|---|---|---|
| | Delay | Yes, `wait` (`amount` and `unit`: milliseconds, seconds, minutes, hours; DelayTests) |
| Action Queues | Clear Action Queue | Yes, `queue.clear` (SwitchStepTests) |
| | Force Next Action | Yes, `queue.force` next |
| | Force Random Action | Yes, `queue.force` random |
| | Get Queue Pending Count | Yes, `queue.count` (%queueWaiting%, %queueRunning%) |
| | Get Queue State | Yes, `queue.if` (SwitchStepTests) |
| | Set Action Queue Blocking State | Yes, `queue.blocking`, until Cuetra closes (the saved setting stays) |
| | Set Action Queue Pause State | Yes, `queue.state` pause, resume or toggle, and right-click a queue |
| | Shuffle Actions In Queue | Yes, `queue.shuffle` |
| Actions | Get Action Group State | Yes, `recipe.group.if` (CoreStepTests) |
| | Get Action State | Yes, `recipe.if` |
| | Run Action | Yes, `run` |
| | Set Action Group State | Yes, `recipe.group.state` |
| | Set Action State | Yes, `recipe.state` (saved, lasts after a restart) |
| | Set Sub-Action State | Yes, `step.state` by step number, saved |
| | Set Sub-Action Weight | Yes, `step.weight`, saved; right-click > Weight on a step in a random group or recipe |
| Arguments | Set Argument | Yes, `set` (Set run variable), with Auto Type; imports keep it |
| Commands | Get Command Group State | Yes, `command.group.if` |
| | Get Command State | Yes, `command.if` |
| | Get Commands | Yes, `command.list` (%commands%, %commandCount%, by group) |
| | Set Command Group State | Yes, `command.group.state` |
| | Set Command State | Yes, `command.state` (by command or alias) |
| C# Code | Execute C# Code | Part: Run C# (scripting.md) compiles and runs C# in its own process, with a code editor. Streamer.bot scripts (CPHInline, Execute, Init, Dispose, Newtonsoft.Json, your own DLLs) run unchanged when they use the 63 CPH methods built so far, and Save result as is Save Result to Variable (CphScriptTests). Missing: the other CPH methods, keeping the script alive between runs, Precompile on Application Start. Cuetra also runs Python and JavaScript |
| | Execute C# Method | Yes, `code.csharp-method`: a named method of a Run C# step in this recipe or another, with Save result as (CphScriptTests) |
| File I/O | File Exists | Yes, `file.exists` (FileStepTests) |
| | Folder Exists | Yes, `file.exists` with Look for: folder |
| | Read Lines From File | Yes, `file.read` (whole file or every line) |
| | Read Random Line From File | Yes, `file.read` random line |
| | Read Specific Line From File | Yes, `file.read` line number |
| | Write To File | Yes, `file.write` (add a line, add text, replace) |
| File Tail | Set File Tail State | Yes, `file-tail.state` on, off or toggle, saved (FileWatcherTests). Cuetra also has `file-watcher.state` |
| Globals | Clear Non-Persisted Globals | Yes, `global.clear-temp` |
| | Clear Non-Persisted User Globals | Yes, `viewer.clear-temp`, for viewer variables set with Remember after restart off (VariableAndGroupTests) |
| | Global (Get) | Yes, `global.get` with a fallback, and `%global.name%` in any text |
| | Global (Set) | Yes, `global.set`, `global.add` |
| Logic | Break | Yes, `stop` |
| | Get Input | Yes, `input.get` with a fallback |
| | Get Random Number | Yes, `random.integer` |
| | If/Else | Yes, `if` |
| | Loop Break | Yes, `loop.break` (LoopStepTests) |
| | Loop Continue | Yes, `loop.continue` |
| | Switch | Yes, `switch` with `case` steps inside |
| | While | Yes, `while` with a safety limit. Cuetra also has `repeat` and `foreach` |
| MIDI | Control Change, Generic Event, Note On (3) | Yes, `midi.control-change`, `midi.send`, `midi.note-on` with Duration and Send Note Off (MidiTests) |
| | Sysex Event | No (its docs page is empty) |
| Misc | Comment | Yes, `comment` |
| | Log | Yes, `log` |
| Network | Fetch URL | Yes, `web.fetch` with any method, headers, a body and a JSON value to pick (FetchStepTests) |
| | UDP Broadcast | Yes, `udp.send` (one address or 255.255.255.255 for every device) |
| Points: User | Award Points | Yes, `points.add` with Use multipliers (PointsStepsTests) |
| | Check Points | Yes, `points.check`, an If / else with Stop the recipe like Break Action on Failure |
| | Delete Points | Yes, `points.reset` (the balance goes to 0, and a viewer at 0 leaves the leaderboard) |
| | Get Points | Yes, `points.get`, for the viewer who ran it or any name |
| | Get User Multiplier | Yes, `points.multiplier` (the highest of the viewer's group multipliers) |
| | Reset User Points | Yes, `points.reset` this viewer |
| | Set Points | Yes, `points.set` |
| | Spend Points | Yes, `points.spend` with Stop the recipe when they cannot afford it |
| | Transfer Points | Yes, `points.transfer`, only when the giver has enough |
| | Update Points | Yes, `points.add` (a minus amount takes points), with Use multipliers |
| Points: Admin | Get Points Definition | Yes, `points.currency` |
| | Reset Points Definition | Yes, `points.reset` everyone |
| Points: Bulk | Award Points to All | Yes, `points.give-all` (viewers here now or everyone seen, by platform, with multipliers) |
| Points: Groups | Award Points to Group | Yes, `points.give-group` |
| | Get Group Multiplier, Set Group Multiplier, Remove Group Multiplier (3) | Yes, `points.group-multiplier` get, set or remove, saved with the currency |
| Points: Leaderboards | Get Points Leaderboard | Yes, `points.top` with How many and Skip the first, and each place in %topName1%, %topPoints1% |
| Quotes | Add, Delete, Get, Get Count (4) | Yes, `quote.add`, `quote.delete`, `quote.get` (number, random or words), `quote.count` (QuoteTests), and a Quotes page |
| Signals | Send Local Signal, Wait For Local Signal (2) | Yes, `signal.send`, `signal.wait` with a time limit |
| Sounds | Play Sound | Yes, `sound.play` |
| | Play Sound From Folder | Yes, `sound.play` with a folder (shuffle, random or in order), and each sound in the folder can have its own volume and weight |
| | Stop All Sound Playback | Yes, `sound.stop`: Cuetra plays one recipe sound at a time, and this stops it |
| | Stop Sound Playback | Part: `sound.stop` stops the sound playing now. Stopping only a sound with a given name is not built (Cuetra plays one at a time, so a newer sound has already replaced an older one) |
| System | Keyboard Press | Yes, `keys.press` (KeyboardStepTests, desktop app only) |
| | Run a Program | Yes, `code.program` (ProgramStepTests) |
| | Toast Notification | Yes, `notify.show` (NotifyStepTests, desktop app only) |
| Timers | Set Timer State | Yes, `timer.start`, `timer.pause`, `timer.reset`. Cuetra also has `timer.add`, `timer.set` and `timer.create` |
| Triggers | Custom Event Trigger | Yes, `event.fire` with the Custom event trigger (CustomEventTests) |
| | Set Trigger State | Yes, `trigger.state` (by number, command or name) |
| Users | Clear Users From Group | Yes, `group.clear` (GroupStepsTests) |
| Voice Control | Set Voice Control Command State | Yes, `voice-control.command-state` (VoiceControlTests). Cuetra also has `voice-control.listen` to start or stop listening |
| | Set Voice Control Command | No (its docs page only describes the Commands dialog) |

### Twitch (102): Yes 89, Part 7, No 6

**Yes** (tests in `TwitchStepTests`, against a fake Twitch API):

| Group | Sub-action | Cuetra |
|---|---|---|
| Channel | Set Channel Title | `twitch.title` |
| | Set Channel Game | `twitch.category` (suggests the closest name when it does not match) |
| | Set Channel Branded Content | `twitch.branded` |
| | Create Clip | `twitch.clip` |
| | Create Stream Marker | `twitch.marker` |
| Tags | Add, Remove, Set, Clear Channel Tags (4) | `twitch.tags` |
| Chat | Send Message to Channel, Reply To Message | `chat.send`, with Send as bot and Fall back to broadcaster like Streamer.bot's switches |
| | Pin Chat Message | `twitch.pin` pins any message by its id (%msgId% by default), for 30 seconds to 30 minutes or until the stream ends; `chat.send` with Pin it pins the message it sends; the Chat window's right-click Pin message does the same by hand (TwitchEverydayStepTests, ChatWindowTests) |
| | Send Announcement to Channel | `twitch.announce` |
| | Clear Chat Messages | `twitch.clear-chat` (and `twitch.delete-message` for one message) |
| Moderation | Chat Modes | `twitch.chat-mode` |
| | Shield | `twitch.shield` |
| | Timeout User, Ban User, Unban User, UnTimeout User (4) | `twitch.timeout`, `twitch.ban`, `twitch.unban` |
| | Warn User | `twitch.warn` |
| | Add VIP, Remove VIP | `twitch.vip` |
| | Add Moderator, Remove Moderator | `twitch.mod` |
| | Add Suspicious Status, Remove Suspicious Status (2) | `twitch.suspicious`: monitor, restrict or clear. Needs a fresh Twitch sign-in for its permission |
| | Send Shoutout | `twitch.shoutout` |
| Raid | Start Raid, Cancel Raid | `twitch.raid`, `twitch.raid-cancel`. Both fire the Raid Start and Raid Cancelled triggers, with who the raid is for (TwitchRaidTests) |
| Ads | Run Commercial | `twitch.ad` (any length 1 to 180, takes a %variable%; TwitchAdsTests) |
| | Snooze Ad | `twitch.ad-snooze` (also sets the next ad time and snoozes left; TwitchAdsTests) |
| | Get Ad Schedule, Get Pre-roll Free Time | `twitch.ad-schedule` (next ad, last ad, length, pre-roll free time, snoozes and when the next snooze comes; TwitchAdsTests) |
| Followers | Get Follower Count, Get Latest Follower | `twitch.followers` |
| | Get Follow Age Info for Target | `twitch.follow-age` |
| Subscribers | Get Subscriber Count | `twitch.subscribers` |
| User | Get User Info for Target | `twitch.user-info` |
| User Groups | Add User To Group | `group.add` (the viewer who ran the recipe or any name; can create the group; tests in `GroupStepsTests`) |
| | Remove User From Group | `group.remove` |
| | User In Group | `group.if`, an If / else, for any group; a named viewer counts by the platform's lists and hand adds, the run's own viewer by their badge too |
| Rewards | Set Cost | `rewards.change` with Twitch price (or points price for Cuetra points). Tests in `RewardTests` and `TwitchRewardsTests` |
| | Set Enabled, Set Paused | `rewards.change` with turn on, turn off, pause or resume |
| | Update Redemption Status | `rewards.done` and `rewards.refund`, also the Done and Refund buttons on Rewards |
| | Set Title, Set Prompt, Set Background Color, Set Global Cooldown, Set Max Per Stream, Set Max Per User Per Stream (6) | `rewards.change` with rename, description, color, cooldown, max per stream or max per viewer (RewardTests) |
| | Get Reward Info | `rewards.get` |
| Channel | Add Viewer Count | `twitch.stream-info` (%viewerCount%, %isLive%, for your channel or another) |
| Charity | Get Latest Charity Campaign | `twitch.charity` (needs a fresh Twitch sign-in for its permission) |
| User | Add Broadcaster Information | `twitch.broadcaster` |
| | Add Random Users | `twitch.random-viewers` from everyone in chat now, never you |
| | Get Team Info for Target | `twitch.team` |
| | Set Group Enabled, Set Group Paused | `rewards.group` with turn on, turn off, pause or resume |
| | Reset Counter, Reset User Counters (Part) | `rewards.reset-counts` starts every reward's per-stream count over together, or with a reward named, that reward's count and every viewer's count for it at once (RewardTests). Resetting only the viewer counts of one reward is not built |
| Polls | Create Poll | `twitch.poll-create`, with extra votes for Channel Points. Tests in `TwitchPollTests` |
| | Terminate Active Poll, Archive Active Poll | `twitch.poll-end` with Show results or Hide results |
| | Get Active Poll | `twitch.poll-get`: winner (or tie), votes, results line |
| Predictions | Create | `twitch.prediction-create` |
| | Lock | `twitch.prediction-lock` |
| | Resolve Last, Resolve Last By Title | `twitch.prediction-resolve`, by the outcome's name or number |
| | Cancel | `twitch.prediction-cancel` (everyone gets their points back) |
| | Get Active | `twitch.prediction-get`: winner, points, people, results line |
| Chat | Get Pinned Chat Message | `twitch.pin-get`. Tests for this row and the ones below in `TwitchEverydayStepTests` |
| | Update Pinned Message Duration | `twitch.pin-time` |
| | Unpin Chat Message | `twitch.unpin` |
| Clips | Get Clip Download Urls | `twitch.clip-download` (needs a fresh Twitch sign-in for its permission) |
| Sub Counter | Get Count, Set Count | `twitch.sub-counter-get`, `twitch.sub-counter-set`, with the Sub Counter Rollover trigger live |
| Subscribers | Get Latest Subscriber | `twitch.latest-subscriber`: the last one Cuetra saw itself |
| User | Add Present User | `twitch.present-viewer`, by place in the chat list |
| Guest Star | Get Settings, Update Settings, Get Session, Create Session, End Session, Get Invites, Send Invite, Delete Invite, Assign Slot, Update Slot, Delete Slot (11) | `twitch.guest-settings-get`, `twitch.guest-settings`, `twitch.guest-session-get`, `twitch.guest-session-create`, `twitch.guest-session-end`, `twitch.guest-invites`, `twitch.guest-invite`, `twitch.guest-invite-delete`, `twitch.guest-slot`, `twitch.guest-slot-move`, `twitch.guest-slot-delete`. Needs a fresh Twitch sign-in. Tests in `TwitchGuestStarTests` |
| | Update Slot Settings (Part) | `twitch.guest-slot-settings`: audio, video and live. Twitch's public slot settings do not change volume. Get session shows the volume Twitch reports |
| Custom Power-Ups | Get Info | `twitch.power-up-get`. Works on every Custom Power-up. Tests in `TwitchPowerUpTests` |
| | Set Enabled (Part), Set Paused (Part), Update (Part) | `twitch.power-up-enabled`, `twitch.power-up-paused`, `twitch.power-up-update`. Twitch only lets an app change a Custom Power-up that app made, so these work on power-ups made with Create Custom Power-up. A power-up made on Twitch's own page is refused with that reason. Update changes title, Bits, prompt, color, viewer message, and the per-stream, per-viewer and cooldown limits. Needs a fresh Twitch sign-in |

Not yet tried against the real Twitch, only the fake. Streamer.bot imports bring over Get Pinned Chat Message, Unpin Chat Message, sub counter Get Count and Get Latest Subscriber. The other Twitch sub-actions still become note steps; mapping them is next. Guest Star and Custom Power-up imports stay notes too, because the export does not show their settings.

**No:**

- **Custom Power-Ups (4):** Reset Counter, Reset User Counters, Set Group Enabled, Set Group Paused. Twitch's public Custom Power-up API returns this stream's redemption count, and it has no call to reset that count or a viewer's count. The power-up object has no group, and Streamer.bot's group steps take a group name that Twitch does not document
- **Rewards (2):** Configure Rewards, Update (the Rewards page edits every setting by hand; steps change one setting at a time)

### OBS Studio (29): Yes 29

| Sub-action | Cuetra |
|---|---|
| Recording | Yes, `obs.record` |
| Streaming | Yes, `obs.stream` |
| Set Active Scene | Yes, `obs.scene` |
| Set Source Filter State | Yes, `obs.filter` |
| Set Source Mute State | Yes, `obs.mute` |
| Set Source Visibility State | Yes, `obs.source` |
| Set GDI Text | Yes, `obs.text` (also FreeType 2 text sources) |
| Create Record Chapter | Yes, `obs.chapter` |
| Get Current Scene | Yes, `obs.get-scene` (%obsScene%, %obsPreviewScene%) |
| Get Status | Yes, `obs.status` (%obsStreaming%, %obsRecording%, %obsRecordingPaused%, times) |
| Raw | Yes, `obs.raw` (%obsResponse%) |
| Take Screenshot | Yes, `obs.screenshot` |
| Set Replay Buffer State | Yes, `obs.replay` (start, stop, toggle, save) |
| Get Scene Item Properties | Yes, `obs.item-properties` |
| Hide Scene's Sources, Hide Group's Sources | Yes, `obs.hide-all` |
| Set Random Scene Source Visible, Set Random Group Source Visible | Yes, `obs.random-source` |
| Set Scene Filter State | Yes, `obs.filter` with Filter on set to Scene |
| Set State of a Random Filter | Yes, `obs.random-filter` |
| Hide Source's Filters | Yes, `obs.filters-off` |
| Flip Source, Rotate Source | Yes, `obs.flip`, `obs.rotate` |
| Set Browser Source URL, Set Color Source Color, Set Image Source File, Set Media Source File | Yes, `obs.browser-url`, `obs.color`, `obs.image`, `obs.media-file` |
| Set Media State | Yes, `obs.media` |
| Set Source Audio Track State | Yes, `obs.audio-track` |

Tests for the 22 added in December 2026: `ObsStepsTests`, against a fake OBS that answers requests like OBS WebSocket 5. Not yet tried on a real OBS. Cuetra also has Set transition, Studio Mode, Set preview scene and Transition now, which Streamer.bot does only through Raw requests.

### Streamlabs Desktop (16): Yes 16

| Sub-action | Cuetra |
|---|---|
| Recording | Yes, `slobs.record` |
| Streaming | Yes, `slobs.stream` |
| Set Active Scene | Yes, `slobs.scene` |
| Set Source Mute State | Yes, `slobs.mute`, `slobs.unmute` |
| Set Source Visibility State | Yes, `slobs.source` |
| Set State of a Random Filter | Yes, `slobs.random-filter` (%sdFilter%) |
| Hide Group's Sources | Yes, `slobs.hide-group` |
| Set Random Group Source Visible | Yes, `slobs.random-source` (%sdSource%) |
| Get Current Scene | Yes, `slobs.get-scene` (%sdScene%) |
| Set Scene Filter State | Yes, `slobs.scene-filter` |
| Flip Source | Yes, `slobs.flip` (horizontal, vertical or both) |
| Hide Source's Filters | Yes, `slobs.filters-off` |
| Rotate Source | Yes, `slobs.rotate` (-360 to 360, optional add to the current angle) |
| Set Browser Source URL | Yes, `slobs.browser-url` |
| Set GDI Text | Yes, `slobs.text` |
| Set Source Filter State | Yes, `slobs.filter` |

Tests in `StreamlabsPipeTests`, against a local fake of Streamlabs Desktop over the named pipe. Not yet tried on a real Streamlabs Desktop.

### Meld Studio (15): Yes 14, No 1

Yes, fake-tested in `MeldTests`: Recording (`meld.record`), Streaming (`meld.stream`), Show Scene (`meld.scene`), Set Layer Visibility State (`meld.layer`), Set Track Muted State (`meld.mute`), Get Current Scene (`meld.get-scene`, sets `%currentScene%`), Get Status (`meld.status`, sets `%meldStudio.isConnected%`, `%meldStudio.isRecording%` and `%meldStudio.isStreaming%`; a disconnected Meld stops the step instead of setting connected to false), Record Clip (`meld.clip`, 0 to 90 seconds, empty for the longest clip), Take Screenshot (`meld.screenshot`), Take Vertical Screenshot (`meld.screenshot-vertical`), Set Effect Enabled State (`meld.effect`), Set Browser Layer URL (`meld.browser-url`), Set Media Layer Source (`meld.media`), Set Layer Track Muted State (`meld.layer-mute`).
No: Set Text. Meld's published WebChannel API lists a layer's browser URL and media source, and `setProperty` can set a property, but the published layer schema has no text property. Cuetra does not set text until Meld documents it.
Not yet tried on a real Meld Studio.

### YouTube (12): Yes 11, No 1

Yes: Send Message to Channel (`chat.send` answers in YouTube chat when YouTube started the recipe, or with platform `youtube`), Set Title (`youtube.title`), Set Description (`youtube.description`), Ban User (`youtube.ban`), Timeout User (`youtube.timeout`). Also `youtube.delete-message`. Viewers are found by channel id or by the name they last showed in chat. Create Poll (`youtube.poll-create`: question up to 100 characters, 2 to 4 choices up to 35, one open poll at a time, 20 quota units; YouTube's public API has no poll timer, so End poll closes it), End Poll (`youtube.poll-end`, 20 quota units), Add Broadcaster Information (`youtube.broadcaster`: channel id, title, handle, description and picture). User Groups: Add User To Group (`group.add`), Remove User From Group (`group.remove`), User In Group (`group.if`): a YouTube viewer on the run, or a channel id that starts with UC. Tests in `YouTubeTests`, against a fake YouTube. Polls are fake-tested only; a live poll needs quota on the Google app, which the owner may not have yet.
No: Set Title and Description (use the two steps one after the other).

### Kick (27): Yes 14, No 13

**Yes** (tests in `KickTests`, against a fake Kick):

| Group | Sub-action | Cuetra |
|---|---|---|
| Chat | Send Message | `chat.send` answers in Kick chat when Kick started the recipe, or with platform `kick`; needs the sign-in on Connections > Kick |
| | Reply | `chat.send` with Reply to the viewer |
| Channel | Set Title | `kick.title` |
| | Set Category | `kick.category`, by name |
| Moderation | Ban | `kick.ban` |
| | Timeout | `kick.timeout`, in minutes |
| | Unban and Untimeout | `kick.unban` lifts either |
| | Delete message | `kick.delete-message` |
| User | Add Broadcaster Information | `kick.broadcaster` |
| | Add Random Users | `kick.random-viewers` from people who have chatted since Cuetra connected, never you. Kick's official API has no chatters list |
| | Get User Info for Target | `kick.user-info`. Kick does not return following, moderator, VIP or subscription |
| User Groups | Add User To Group | `group.add` (the Kick viewer who ran the recipe or any name) |
| | Remove User From Group | `group.remove` |
| | User In Group | `group.if` |

Not yet tried against the real Kick, only the fake.

**No:**

- **Rewards (13):** Configure, Get Info, Reset Counter, Reset User Counters, Set Background Color, Set Cost, Set Description, Set Enabled, Set Group Enabled, Set Group Paused, Set Paused, Set Title, Update. Kick's public API can create, update, delete and list channel rewards (`/public/v1/channels/rewards`) and accept or reject redemptions, but that needs `channel:rewards:read` and `channel:rewards:write`, which are not in Cuetra's current Kick sign-in (`user:read channel:read channel:write chat:write moderation:ban moderation:chat_message:manage`). Reward events still need webhooks (session 16). No rewards UI that does nothing.

### Elgato (46): Yes 7, No 39

Yes: Set Title (`streamdeck.set-title`), Set Background (`streamdeck.set-background`), Set State (`streamdeck.set-state`), Toggle State (`streamdeck.toggle-state`), Set Value (`streamdeck.set-value`), Show OK (`streamdeck.show-ok`), Show Alert (`streamdeck.show-alert`). The Cuetra Stream Deck plugin runs recipes from Action, Action Switch, Status Indicator, Action Dial and Control Dial keys, with a Button ID, Press, Release and Hold tabs, and the same Set Title through Show Alert steps. It adds Cuetra keys for recipe looks (built-in, imported and icones.js.org icons, colored on and darkened black and white off), hold and release, live Switch, Cycle, Hold, Momentary, Stages, Router, Counter, Deck and Timeline state, timers, voice, stream modes and tags (StreamDeckTests; docs/stream-deck.md). Streamer.bot's official plugin cannot connect: its wire protocol is not public.

No: the nine Stream Deck MCP sub-actions (Execute MCP Action, MCP Get Action Info, MCP Get Device Info, MCP Get Visible Page, MCP Set Action Icon, MCP Set Action State, MCP Set Action Title, MCP Set Device Brightness, MCP Switch Profile). Camera Hub (EpocCam, Prompter, Webcam), Control Center (Brightness, Power, Temperature), Studio (Open Storage Location, Preview, Recording, Take Snapshot), Wave Link 3 (Channels, Inputs, Mixes, Outputs), Wave Link (16: filter state and bypass, input, microphone and output info, mute input, microphone and output, input and output volume, microphone balance, gain and output volume, monitor device).

### Integrations (45): Yes 5, Part 11, No 29

Yes: Discord Basic Webhook, `discord.send` (DiscordTests); Pronouns Add Pronouns for User, `pronouns.get` Get pronouns, with the same variables and Variable Prefix, from alejo.io, kept for an hour (PronounsTests); Lumia Stream Send Command (`lumia.command`, chat command, chatbot command or alert, with a list of your Lumia commands) and Set To Default (`lumia.default`); IFTTT Notification (Basic) as Send IFTTT event (`ifttt.send`), through IFTTT's Webhooks service with your own key instead of the Streamer.bot website (LightsAndAppsTests, against a pretend Lumia and IFTTT).

Part: VTube Studio (9 of 10: Color Tint and Reset Tints as `vts.tint`, white puts colors back; Get Current Model as `vts.get-model`; Load Model `vts.model`; Move Model `vts.move`; Expression `vts.expression`; Hotkeys by name or id as `vts.hotkey`; through VTube Studio's own plugin API with Connect and Allow, VTubeStudioTests against a pretend VTube Studio; the step names are Cuetra's own, matched to Streamer.bot's by what they do), Lumia Stream Set Color (`lumia.color`: color, brightness, fade, duration and which lights, picked from Lumia's list; no Skip Queue, which Lumia's API docs do not describe), IFTTT Notification (Advanced) as Send IFTTT event with fields (`ifttt.send-json`, your own JSON fields, not Streamer.bot's Argument1Name ingredients).

Mtion (Get Active Clubhouse, Send Trigger); OBSBOT (Gimbal, Power, Take Snapshot, Zoom); Streamfog (Backgrounds, Lenses, Outfits); Streamlabs Spin Wheel; T.I.T.S. (6 trigger and throw items); Voicemod (12: voices, sounds, background effect, censor, hear my voice, mute, voice changer); VTube Studio Raw Request.

### Smaller apps and Streamer.bot's own (25): Yes 1, No 24

- **Joysticktv (29 in the docs):** channel, chat, moderation, tip goals, tip menus, users. Counted separately below, lowest priority.
- **PolyPop (1):** Trigger Alert.
- **Settings (4):** Pick Color, Reset Credits (Yes: `credits.reset`, CreditsTests), Reset First Words (Cuetra can reset First Words on its page, no step), Set Voice Control Input.
- **Speaker.bot (7):** Activate VoiceGate Profile, Clear Pending, Set Enabled, Set Paused, Speak, Speak (UDP), Stop Speaking. Still No: Cuetra does not talk to Speaker.bot. It reads aloud on its own instead, on the Voice page (the first piece of Yaploq built in): named Windows voices and voices from ten online services (ElevenLabs, Azure, Google, Polly, TTS.Monster, UberDuck, Watson, CereProc, Acapela, VoiceStudio; VoiceServicesTests) with [tag] switching, one speech queue with pause, pause after this, skip, clear and stop, replay, captions, text files, the steps `tts.speak`, `tts.stop`, `tts.control`, `tts.queue` and `tts.voices`, Speech triggers and CPH.TtsSpeak (SpeechQueueTests, SpeechStepTests), viewers picking their own voice from the ones you allow (ViewerPickTests), and spam filter word rules that replace, bleep or leave out words, or skip the message (SpeechSpamTests, WordMatcherTests). Those are Cuetra extras, so they are not in the totals; CPH.TtsSpeak is counted with the C# methods.
- **Streamer.bot Decks and Remote (13):** deck items and pages (10), Send Remote Signal, Send Remote Trigger, Wait For Remote Signal. Cuetra's answer to Remote is the two-PC design in PLAN.md section 4.

## Triggers

From `src/Cuetra.Core/Recipes/Triggers.tsv`, which lists every trigger in Streamer.bot's public trigger reference. "Live" means it fires from the real platform today; the rest can only be fired with Simulate.

| Area | Live | Total |
|---|---|---|
| Twitch | 103 | 120 |
| OBS Studio | 9 | 9 |
| Meld Studio | 8 | 8 |
| Streamlabs Desktop | 7 | 7 |
| Cuetra (core) | 30 | 33 |
| YouTube | 13 | 24 |
| Kick | 1 | 18 |
| Elgato | 3 | 128 |
| Integrations | 6 | 90 |
| Custom | 1 | 2 |
| **All** | **181** | **439** |

## Features and settings

| Area | Streamer.bot | Cuetra |
|---|---|---|
| Actions | Name, group, queue, enabled, random with weights, concurrent, always run, exclude from history; duplicate, copy ID; sub-action groups; move and drag | Yes (recipes, categories, folders, all four options, drag, duplicate, copy recipe id, step groups) |
| Sub-action editing | Favorites, copy, paste, duplicate, enable per step, random group | Part (copy, cut, paste and duplicate with Ctrl+C, Ctrl+X, Ctrl+V and Ctrl+D, into another recipe or another Cuetra window with every setting kept, turn a step off, undo and redo, random group with weights, step groups that are named, fold and stay folded, move and turn off as one, with steps moved in and out from the right-click menu). No: favorites |
| Queues | Pending and completed counts, pause, pause all, resume all, blocking, clear pending, pending view | Part (blocking, pause, counts, Run History). No: pause all, clear pending, pending view |
| Action History | Columns, inspect variables, requeue, clear | Yes |
| Triggers | Input types, test trigger (F5), copy and paste, enable all, trigger viewer, custom triggers from code | Part (test with Simulate, a Core > Test trigger with Name and Value arguments like Streamer.bot's, turn a trigger off, copy, cut, paste and duplicate, also between recipes and Cuetra windows, a trigger viewer window by source and type with a filter). No: enable or disable all, custom triggers |
| Variables | Run, global (persisted and not), per-viewer, generic variables, .NET formats, `$math()`, `$length()`, `$parse()`, global viewer | Part (run, global remembered and until restart, per-viewer, a Variables window with Remembered, Until restart, Per viewer and Built in tabs, counts, a Type column, a filter and a right-click menu to copy, change or delete). No: format strings, inline functions |
| Commands | Aliases, Basic or Regex, Start, Exact, Anywhere, ignore bot and internal, counters, case sensitive, sources, cooldowns, permissions, reset counters | Yes for most, on the Commands page's own editor: one per line, Words or Pattern, where in the message, the recipe it runs, a group, allow or deny by role, viewer group and name, its own cooldown (for everyone and per viewer, mods can skip), several platforms, counters kept or not, case sensitive, ignore bots, and a box to try a chat line before saving. Cuetra never answers its own messages, so Ignore Internal is always on. No: per-source choice inside Twitch (whispers, sub messages) |
| Hotkeys | Keyboard and mouse triggers, keyboard press step | Part (keyboard trigger and keyboard press step). No: mouse |
| Voice control | Phrases, confidence, locale, device, logger | Part (Controls > Voice control: commands with several phrases, Exact, Start or Anywhere, on or off, their own confidence; one confidence for all, language, listen when Cuetra opens, Dictation, the microphone to listen to, the last thing heard on the page). No: Stop After, the speech log view |
| MIDI | In and out devices, auto open, reopen, event learn | Part (Controls > MIDI: MIDI In and MIDI Out devices by name, open when Cuetra opens, open again when plugged back in, MIDI Message with every documented variable and a device filter, the last message shown to learn a pad). No: a saved event list with Ignore Channel and Ignore Data (use an If step on %noteNumber% or %channel%), Retry Interval setting |
| Import and export | Import strings and files, include and overwrite, export packages with name, author, version | Yes (Cuetra files and Streamer.bot imports) |
| Backups | Automatic on open and update, restore, cloud backups | Part (the whole show on Save and before an update, an import or a restore; restore by dragging a zip into the Cuetra folder, docs/updates.md). No: automatic on open, restore button, cloud |
| Credits | Event recording, users present, top cheers and points, auto reset | Yes: follows, subs, gifts, cheers (top first), Super Chats and tips, members, raids, rewards, moderators, VIPs and chatters from every platform, recipe-made sections, auto reset on going live, a Credits page and a rolling /credits browser source (CreditsTests). Points totals are not listed |
| Quotes | Quote commands and steps | Yes: the four steps, the Quote Added and Quote Shown triggers, a Quotes page to browse, find, add, edit and delete, and starter !quote and !addquote recipes (QuoteTests) |
| Timers | Interval, random interval, chat lines needed | Yes (countdowns, schedules, repeat). No: random interval, chat lines needed |
| Users and points | Viewers, groups, points with admin and bulk | Yes (viewers, groups that can fill themselves by rules (GroupRulesTests), multi-currency, and a Leaderboard with a full history and profile per viewer, read in recipes with `viewer.stats` and `viewer.top`, in C# with GetViewerStats and GetTopViewers, and on stream at /leaderboard, ViewerHistoryTests, plus Achievements on the Leaderboard, a Cuetra extra, AchievementTests). No: bulk and admin tools |
| First Words | Auto reset, reset step | Yes (service page). No: auto reset after hours, step |
| Pronouns | Lookup and variables | Yes: Get pronouns (`pronouns.get`) from alejo.io, with `%pronouns%`, every form and lower case, `%userFound%` (PronounsTests). Chat settings > Pronouns shows them after Twitch names in the Chat window |
| File watchers, file tails, process watcher | Triggers on file and process changes | Part: Recipes > Watchers has file and folder watchers (Changed, Created, Deleted, Renamed, filter, subfolders, read the file, read as JSON, only values that changed) and file tails, all five triggers live (FileWatcherTests). Its Programs section is the process watcher: Process Started and Process Stopped live with Streamer.bot's variables, Start, Stop and start when Cuetra opens (ProcessWatcherTests). Missing: Streamer.bot imports fire for any watcher, and Set File Tail State is not mapped on import |
| Speech to text | Whisper, push to talk | Part: Listen for speech (`stt.listen`) with Windows speech recognition, Stop listening, push to talk from a Hotkey trigger, the Speech heard trigger, a text file and `/speech-to-text.json` (SpeechToTextTests, against a pretend microphone). No Whisper, and no hold-to-talk key |
| Chat window | Multi-platform tabs, send to selected or all, slash commands, emotes, quick actions, highlights, OBS dock, overlay mode, custom CSS | Part (Twitch, YouTube and Kick in one window with All and per-platform tabs; Send to chips with As bot, Ctrl+Enter sends to every chat; slash commands that run on every chosen platform, like /title on all three, with a list as you type / or !; badge pictures from Twitch and drawn badges for YouTube and Kick; Twitch and Kick emotes, BTTV, FFZ and 7TV each with its own switch; quick actions on the chat bar, a viewer, a message or an event, as icons; first chat and mention highlights; subs, raids, cheers, follows and Super Chats in the feed; an Events tab like the Event Feed, and the Event Feed as its own window (see Event Feed); chat pauses when you scroll up and counts the new messages until you jump back; hover and right-click moderation; tabs along the top with the cog opening settings and their side menu, like Streamer.bot; only connected platforms get a tab; quick actions made in Chat settings by picking a recipe (or New recipe), with title, icon, color and platform; quick actions on your own messages too; your badges and emotes on your own messages; animated GIF emotes with an Animate emotes switch; emotes drawn inside the message box as you type; Send to as platform logos inside the message box; an emote panel with search, sources, Used lately and channel emotes; typing :name lists matching emotes, your channel's first, and :name: becomes the emote; Twitch's own badge pictures even before sign-in; newest at the top or at the bottom; a Player switch under the box; Chat settings inside the window behind the gear; the whole chat window as an OBS dock (Custom Browser Docks) with its quick actions, moderation, emotes in the box, history and settings, behind a key you can replace; the last 2000 lines back after a restart, until /clear; all chat saved in folders by platform and month, one text file per day, kept as long as you choose (ChatLogTests); status toasts under the header strip for the hype train, running timers, polls, predictions, chat votes, ads, goals and charity, each hideable, ChatToastTests). A Chat settings page: highlights per message type with their own colors (first chat, mention, keywords, returning, reply, cheer, reward, mod, VIP, sub), events per kind and one by one per platform (in chat, in the Events tab, or both), Quick actions by place with New button, a Chat overlay for OBS (a /chat browser source with lines on screen, fade out, text size, box, platform dot, badges and events, and a live preview), text size, spacing, time stamps, name colors, deleted messages, emote size, hide bots or commands. A viewer card when you click a name: their messages, Leaderboard stats and account details, quick actions for viewers, ban, unban and one-click timeouts, and on Twitch VIP, moderator, shoutout and warn (not in the OBS dock yet). A header strip under the tabs with pages you pick and order (goals from the Goals page, Twitch YouTube and Kick viewer counts, your text with %variables%, the next ad, a running poll or prediction), arrows, dots and the mouse wheel to move between them or a switch every 15, 30 or 60 seconds, and an off switch; recipes take it over for a while with Show in chat header, with a color and an animation, each animation with its own speed, direction, bounce, cursor or scroll passes (ChatHeaderTests, ChatHeaderPagesTests; Cuetra's own). A platform viewer count shows only while that platform is connected. Twitch chat GIFs show in the Chat window, the OBS dock and the chat overlay, played, still or as their name only (Chat settings > GIFs), with %hasGif%, %gifUrl% and %gifTitle% and a GIF filter on chat triggers (ChatGifTests; Cuetra's own, Streamer.bot documents no GIF support). No: animated WebP emotes (they show their first frame), overlay mode, custom CSS, header strip in the OBS dock, status toasts in the OBS dock |
| Event Feed | Its own window from the top bar, with every event, filters and right-click actions | Yes: Event Feed between Chat and Variables in the top bar opens its own window with the events the Chat window's Events tab shows, newest first, from the saved history too; chips per kind (subs, raids, cheers and tips, members, follows, redemptions, other) and per platform, remembered; search; time and date per line; hover buttons and right-click with your On an event and On a viewer quick actions, Shout out on a Twitch raid, copy (EventFeedTests) |
| Decks | Web-based button deck | No |
| HTML overlay | Overlay app with modules | Part (browser alerts page with `overlay.alert`; a chat overlay at /chat; a leaderboard at /leaderboard plus /leaderboard.json, leaderboard events and Overlays/Text/leaderboard.txt; your own pages in UserData/Overlays get events from `overlay.send`, votes, scoreboards and the leaderboard; Your own pages on Overlays > Canvas previews and tests pages with a console, shows the OBS address, and Pop out shows the HTML page in its own window; the Themes tab on Overlays > Widgets changes the look of the built-in overlays (OverlayThemesTests); Overlays > Canvas, an overlay editor with layers for pictures, GIFs, video, sound, text, shapes, code, project folders and web pages, as many canvases as you like, each its own browser source (CanvasTests). No modules) |
| WebSocket server | Requests and events, authentication | Part: Dev tools > WebSocket server on port 8080 answers Hello, the documented password challenge, GetInfo, GetActions, DoAction, ExecuteCodeTrigger, GetCodeTriggers, GetCommands, Subscribe, UnSubscribe, GetEvents, GetGlobals, GetGlobal, GetActiveViewers, GetBroadcaster, SendMessage, GetCredits, ClearCredits and TestCredits, with recipes as actions (WebSocketTests, a real WebSocket client). Event data fields are Cuetra's own. Send to WebSocket apps step and CPH.WebsocketBroadcastJson and WebsocketBroadcastString send to every app, as a General.Custom event (JSON parsed into data) to apps subscribed to it, as Streamer.bot does, and as written to the rest. Other requests answer with an error (docs/websocket.md) |
| WebSocket clients and custom servers | Connect to other apps, serve your own | Yes: Dev tools > Custom WebSockets. Your own servers (name, port, endpoint, on when Cuetra opens) fire WebSocket Custom Server Connection Opened, Closed and Message (%data%, %wsSessionId%, %wsServerName%); clients (address, connect when Cuetra opens, try again) fire Websocket Client Open, Closed and Message (%message%, %wsClientName%). Steps: Send to WebSocket server (one session or everyone), Send to WebSocket client, Set WebSocket server state, Set WebSocket client state. Streamer.bot does not document its sub-actions for these yet, so the steps are Cuetra's (CustomWebSocketTests, real WebSockets) |
| HTTP server | Run actions, serve files, credits | Yes: Dev tools > HTTP server (port 7474, Host, start when Cuetra opens) answers DoAction, GetActions, GetCredits, TestCredits, ClearCredits and ClearFirstWordsCache, and shares folders at an address (Mappings). Pages from other sites are turned away (HttpServerTests, a real socket; docs/http.md). The webhook server (port 18765) also runs recipes through the Webhook received trigger |
| UDP server | Run actions | Yes: Dev tools > UDP server (port 4242, start when Cuetra opens) runs a recipe for {"request":"DoAction","action":{...},"args":{...}}, args as variables. Cuetra also fires UDP message received for any other message, with a JSON message's fields as variables (UdpServerTests, real UDP messages; docs/http.md) |
| Startup switches | No login, headless, reset window, shutdown | Part (headless runner, `--userdata`) |
| App settings | Tray, close confirmation, splash, hidden tabs, colors, defaults for actions and commands, log level, backup folder, update channel, masked variables, audio device, code editor font | Part (theme, accent, and hidden tabs as Settings > Navigation: hide places, pages and the cards on Connections, Reset, and hidden pages stay hidden when they move to another place; NavigationTests, NavigationMovesTests. Settings > Windows: open Chat and open Event Feed when Cuetra starts, and Keep Variables off stream, which keeps the Variables window out of screen capture like "Disable Capturing of Variable Viewer Window". Settings > Steps: a default Comment color (a comment can also have its own), a Turned-off step color in place of the fade, and Duplicated steps go right after the step or at the end, like "Duplicate Sub-Action Location"; EventFeedTests). Most missing |
| Twitch platform | Broadcaster and bot accounts, rewards page, polls, predictions, pyramids, sub counter, emote handlers (BTTV, 7TV, FFZ), present viewers | Part (accounts, events, present viewers from Twitch's chatters list, used for watch time, and a Rewards place: rewards in categories, folders and groups with price, limits, this stream's count and On and Paused switches on each row, tags as labels on rewards and commands on Modes > Tags you can add, rename and remove, scenes on Rewards > Scenes you can add, rename, remove and pick, stream modes on Modes that turn rewards, commands and recipes off, by hand or by tag, and game and scene rules, an editor that picks those names, with Twitch's 45 and 200 character counts, and Persist Counter and Persist User Counter as Keep the count between streams and Keep each viewer's count (%rewardCounter%, %rewardViewerCounter%), a Power Up Rewards page, a Redemptions page and a Redeem in chat page; Cuetra points work from any chat). Polls and predictions are steps, with their triggers live, and a page runs them by hand with live results and saved ones (Activities > Polls and predictions, `PollsPageTests`). The Present Viewers trigger fires on each live check. The sub counter works through its steps and the Rollover trigger. No: pyramids or a sub counter page and text file. Emote handlers: BTTV, 7TV and FFZ emotes show in the Chat window |
| YouTube platform | Accounts, stream info, first words, present viewers | Part (one signed-in channel with one Sign in button through Cuetra's built-in Google app, or your own under Advanced, live chat in and out, Super Chats, Super Stickers, memberships, bans, timeouts and members-only mode as triggers). While live, the Chat header strip reads the YouTube viewer count. No: stream info as a step, first words, present viewers, a bot account |
| Kick platform | OAuth plus webhooks | Part (chat read from the channel name with no sign-in, the way kick.com's own page reads it; sending through Kick's official API after one Sign in button through Cuetra's built-in Kick app, or your own under Advanced; the Chat Message trigger live). Signed in, the Chat header strip reads the Kick viewer count. No: webhooks, so no follows, subs, gifts, Kicks or rewards events yet |
| OBS, Streamlabs, Meld | Named connections, host, port, password or token, auto connect, reconnect, retry, default, force, update all actions, status panel | Yes, except "update all actions to this connection" |

**StreamElements and Streamlabs:** Part. Tip and Donation, Connected and Disconnected are live, over each service's own WebSocket with the token from its website (TipTests). No: StreamElements Merch, Streamlabs Merchandise and Charity Donation, which stay simulate only.

**Mods (a Cuetra extra, not in the totals):** Streamer.bot has no add-on system. Cuetra mods add their own steps, triggers, pages and saved data, each in its own process with a permission list, and mod pages can have a panel on the right. With the library permission a mod can read your commands, rewards, recipes and tags, which the Vouchers and Discounts prize pool uses (docs/mods.md; ModTests, VoucherModTests, ModPagesTests, ModPageBlocksTests).

**Integrations, none built yet:** Crowd Control, DonorDrive, Elgato (Camera Hub, Wave Link, Studio, Control Center), Fourthwall, HypeRate, IFTTT, Ko-fi, Lumia Stream, Pally.gg, Patreon, Pulsoid, Shopify, Speaker.bot, StreamFog, StreamLoots, Throne, TipeeeStream, T.I.T.S., TreatStream, Voicemod, VTube Studio, OBSBOT, PolyPop, Mtion. Several of these reach Streamer.bot through its own website; Cuetra connects to each service's public API or webhooks directly. The Stream Deck plugin is built (docs/stream-deck.md).

## Order of work

Most used first. Each batch ships with tests and updates the counts above.

1. **The everyday stream.** Twitch channel, chat, moderation, raid, clips, markers, shoutouts, ads, followers and subscribers (done: 34 sub-actions; still to map in Streamer.bot imports). OBS remaining (23). (Custom events, Discord webhook, Run a Program, Switch, While, Break, Continue, Keyboard Press, Toast, Fetch URL, file read and write, and steps that turn recipes, triggers, commands and queues on and off: done.)
2. **Interactive.** Twitch rewards, polls and predictions, with a rewards page. Quotes (done). Credits (done). Globals get and clear. Viewer group steps. Run code (PLAN.md section 10). WebSocket and HTTP servers, so Stream Deck and other tools can start recipes.
3. **More platforms.** YouTube and Kick: connections, chat, events, steps. Streamlabs Desktop remaining steps (done: all 16). Meld Studio remaining steps (done except Set Text, which Meld's published API does not document).
4. **Integrations and inputs.** Speaker.bot and online voices (Cuetra already speaks with Windows voices), VTube Studio, Voicemod, StreamElements and Streamlabs tips (done), Ko-fi (needs a choice, see STATUS.md), Elgato Wave Link, MIDI (done), voice control (done), file and process watchers (done), decks. Stream Deck plugin done (docs/stream-deck.md).
5. **Low use.** Guest Star, Joysticktv, PolyPop, Streamfog, Mtion, T.I.T.S.

Doing it better is part of each batch: name pickers that read from the connected app, a Test button on every step, and plain-words errors with a Fix button (PLAN.md section 5).
