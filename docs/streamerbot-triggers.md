# Streamer.bot triggers in Cuetra

Every trigger Streamer.bot offers (449 of them), the Cuetra trigger each one maps to, and whether Cuetra receives it live today. Every one of them is in Cuetra's Add trigger list and search (Add > Twitch > Ads > Ad Run, and so on): you can put it on a recipe, see the variables it gives, test it with Simulate, and import it from Streamer.bot. Use this page to plan which connection to build next.

This is a planning reference, not a feature list. `docs/STATUS.md` is still the only status document. When a trigger starts arriving live, change its row to Works here and set it live in `src/Cuetra.Core/Recipes/Triggers.tsv` in the same change.

## How to read it

- **Cuetra trigger**: what a recipe would put in `triggers`. `event twitch / raid` means `{ "kind": "event", "source": "twitch", "type": "raid" }`.
- **Status**:
  - **Works**: Cuetra fires this today. **(Twitch chat)** comes over the chat connection; **(EventSub, signed in)** comes over Twitch EventSub while you are signed in as the streamer.
  - **Covered differently**: Cuetra does the same job another way, named in the row.
  - **Simulate only**: in Cuetra's trigger list, with its variables, and it runs from Simulate and from anything that publishes its source and type. Cuetra does not receive it from the platform yet, because that connection (Twitch EventSub, YouTube, Kick and so on) is not built. The app marks these "simulate only".
- **Variables**: the arguments Streamer.bot gives the action. `shared: TwitchUser` means a set Streamer.bot reuses across many triggers, such as the user's name, id and role. In Cuetra these become `%name%` run variables.
- **Since**: the Streamer.bot version that added the trigger, where its docs say.

## Summary

143 work, 4 are covered differently, 302 are simulate only (in the trigger list, not received live yet).

| Area | Triggers | Works | Covered differently |
|---|---|---|---|
| [Twitch](#twitch) | 126 | 98 | 0 |
| [YouTube](#youtube) | 24 | 0 | 0 |
| [Kick](#kick) | 18 | 0 | 0 |
| [Core (Streamer.bot itself)](#core-streamerbot-itself) | 37 | 11 | 4 |
| [OBS Studio](#obs-studio) | 9 | 9 | 0 |
| [Meld Studio](#meld-studio) | 8 | 8 | 0 |
| [Streamlabs Desktop](#streamlabs-desktop) | 7 | 7 | 0 |
| [Integrations](#integrations) | 90 | 6 | 0 |
| [Elgato](#elgato) | 128 | 3 | 0 |
| [Custom triggers](#custom-triggers) | 2 | 0 | 0 |

## Twitch

### Ads

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Ad Run | Trigger for a Twitch Ad Run | event `twitch` / `ads.ad-run` | Works (EventSub, signed in) | `adLength`, `adLengthMs`, `adScheduled`; shared: TwitchBroadcaster | 0.1.10 |
| Upcoming Ad | Trigger for an upcoming Twitch Ad Run | event `twitch` / `ads.upcoming-ad` | Works (EventSub, signed in) | `minutes`, `nextAdAt`, `snoozesLeft`, `adLength`; shared: TwitchBroadcaster | 0.2.3 |

### Channel

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Follow | Trigger for a Twitch Follow | event `twitch` / `channel.follow` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser |  |
| Stream Offline | Trigger for when your stream on Twitch is ended | event `twitch` / `channel.stream-offline` | Works (EventSub, signed in) | `endedAt`; shared: TwitchBroadcaster | 0.1.17 |
| Stream Online | Trigger for when your stream on Twitch is started | event `twitch` / `channel.stream-online` | Works (EventSub, signed in) | `startedAt`, `game`, `gameId`, `tagCount`, `tag#`, `tags`, `tagsDelimited`; shared: TwitchBroadcaster | 0.1.17 |
| Viewer Count Update | Trigger for when your Twitch viewer count updates | event `twitch` / `channel.viewer-count-update` | Works (EventSub, signed in) | `viewerCount`; shared: TwitchBroadcaster | 0.2.0 |

### Channel goal

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Goal Begin | Trigger for the begin of a Twitch goal | event `twitch` / `channel-goal.goal-begin` | Works (EventSub, signed in) | `goal.id`, `goal.type`, `goal.description`, `goal.currentAmount`, `goal.targetAmount`, `goal.startedAt`; shared: TwitchBroadcaster | 0.1.15 |
| Goal End | Trigger for the end of a Twitch goal | event `twitch` / `channel-goal.goal-end` | Works (EventSub, signed in) | `goal.id`, `goal.type`, `goal.description`, `goal.currentAmount`, `goal.targetAmount`, `goal.startedAt`, `goal.endedAt`; shared: TwitchBroadcaster | 0.1.15 |
| Goal Progress | Trigger for the progression of a Twitch goal | event `twitch` / `channel-goal.goal-progress` | Works (EventSub, signed in) | `goal.id`, `goal.type`, `goal.description`, `goal.currentAmount`, `goal.targetAmount`, `goal.startedAt`; shared: TwitchBroadcaster | 0.1.15 |

### Channel power ups

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Custom Power Up Redemption | Trigger for when a custom power-up has been used | event `twitch` / `channel-power-ups.custom-power-up-redemption` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 1.0.5 |

### Channel reward

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Automatic Reward Redemption | Trigger for when default channel point rewards or Power-ups have been used | event `twitch` / `channel-reward.automatic-reward-redemption` | Works (EventSub, signed in) | `rewardType`, `rewardCost`, `unlockedEmoteId`, `unlockedEmoteName`, `userInput`, `gigantifiedEmoteId`, `gigantifiedEmoteName`, `gigantifiedEmoteUrl`; shared: TwitchBroadcaster, TwitchUser, TwitchChat | 0.2.4 |
| Reward Redemption | Trigger for a Twitch Reward Redemption | event `twitch` / `channel-reward.reward-redemption` | Works (EventSub, signed in) | `redemptionId`, `rewardId`, `rewardName`, `rewardPrompt`, `rewardCost`, `counter`, `userCounter`, `rawInput`, `rawInputEscaped`, `rawInputUrlEncoded`, `skipsQueue`, `requiresUserInput`, `maxPerStream`, `maxPerUserPerStream`, `globalCooldown`, `backgroundColor`; shared: TwitchBroadcaster, TwitchUser | 0.0.30 |
| Reward Redemption Updated | Trigger for a Twitch Reward Redemption when it's marked as complete or rejected in Twitch Reward Queue. | event `twitch` / `channel-reward.reward-redemption-updated` | Works (EventSub, signed in) | `redemptionId`, `rewardId`, `rewardName`, `rewardPrompt`, `rewardCost`, `rewardStatus`, `rawInputEscaped`; shared: TwitchBroadcaster, TwitchUser | 0.2.0 |

### Charity

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Charity Completed | Trigger for the Twitch charity completed event | event `twitch` / `charity.completed` | Works (EventSub, signed in) | `charity.stoppedAt`, `charity.currentAmount.value`, `charity.currentAmount.valueMinor`, `charity.currentAmount.currency`, `charity.targetAmount.value`, `charity.targetAmount.valueMinor`, `charity.targetAmount.currency`, `charity.id`, `charity.name`, `charity.description`, `charity.logo`, `charity.website`; shared: TwitchBroadcaster | 0.1.14 |
| Charity Donation | Trigger for the Twitch charity donation event | event `twitch` / `charity.donation` | Works (EventSub, signed in) | `charity.amount.value`, `charity.amount.valueMinor`, `charity.amount.currency`, `charity.campaignId`, `charity.name`, `charity.description`, `charity.logo`, `charity.website`; shared: TwitchBroadcaster | 0.1.14 |
| Charity Progress | Trigger for the Twitch charity progress event | event `twitch` / `charity.progress` | Works (EventSub, signed in) | `charity.currentAmount.value`, `charity.currentAmount.valueMinor`, `charity.currentAmount.currency`, `charity.targetAmount.value`, `charity.targetAmount.valueMinor`, `charity.targetAmount.currency`, `charity.id`, `charity.name`, `charity.description`, `charity.logo`, `charity.website`; shared: TwitchBroadcaster | 0.1.15 |
| Charity Started | Trigger for the Twitch charity started event | event `twitch` / `charity.started` | Works (EventSub, signed in) | `charity.startedAt`, `charity.currentAmount.value`, `charity.currentAmount.valueMinor`, `charity.currentAmount.currency`, `charity.targetAmount.value`, `charity.targetAmount.valueMinor`, `charity.targetAmount.currency`, `charity.id`, `charity.name`, `charity.description`, `charity.logo`, `charity.website`; shared: TwitchBroadcaster | 0.1.15 |

### Chat

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Bits Badge Tier | Triggered when a user's bit badge tier is upgraded | event `twitch` / `chat.bits-badge-tier` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser | 0.2.5 |
| Bot Whispers | Trigger for a Twitch Bot Whisper | event `twitch` / `chat.bot-whispers` | Simulate only | shared: TwitchBroadcaster, TwitchUser | 0.1.14 |
| Chat Message | Trigger for a Twitch Chat Message | event `twitch` / `chat.message` | Works | shared: TwitchChat, TwitchBroadcaster, TwitchUser | 0.0.50 |
| Cheer | Trigger for a Twitch Cheer | event `twitch` / `chat.cheer` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchChat, TwitchUser | 0.1.14 |
| Emote Mode Off | Trigger for when the Twitch Emote Mode is turned Off | event `twitch` / `chat.mode.emote-mode-off` | Works (Twitch chat) | `emoteMode`; shared: TwitchBroadcaster | 0.2.3 |
| Emote Mode On | Trigger for when the Twitch Emote Mode is turned On | event `twitch` / `chat.mode.emote-mode-on` | Works (Twitch chat) | `emoteMode`; shared: TwitchBroadcaster | 0.2.3 |
| First Words | Trigger for a Twitch First Words | event `twitch` / `chat.first` | Works | `firstMessage`; shared: TwitchBroadcaster, TwitchUser, TwitchChat | 0.0.32 |
| Follower Mode Changed | Trigger for when the Twitch Follower Mode is Changed | event `twitch` / `chat.mode.follower-mode-changed` | Works (Twitch chat) | `followerMode`, `followerModeDuration`; shared: TwitchBroadcaster | 0.2.3 |
| Follower Mode Off | Trigger for when the Twitch Follower Mode is turned Off | event `twitch` / `chat.mode.follower-mode-off` | Works (Twitch chat) | `followerMode`, `followerModeDuration`; shared: TwitchBroadcaster | 0.2.3 |
| Follower Mode On | Trigger for when the Twitch Follower Mode is turned On | event `twitch` / `chat.mode.follower-mode-on` | Works (Twitch chat) | `followerMode`, `followerModeDuration`; shared: TwitchBroadcaster | 0.2.3 |
| Modiversary | Trigger for a Twitch Modiversary | event `twitch` / `chat.modiversary` | Simulate only | shared: TwitchBroadcaster, TwitchChat, TwitchUser | 1.0.7 |
| Slow Mode Changed | Trigger for when the Twitch Slow Mode is Changed | event `twitch` / `chat.mode.slow-mode-changed` | Works (Twitch chat) | `slowMode`, `slowModeWaitTime`; shared: TwitchBroadcaster | 0.2.3 |
| Slow Mode Off | Trigger for when the Twitch Slow Mode is turned Off | event `twitch` / `chat.mode.slow-mode-off` | Works (Twitch chat) | `slowMode`, `slowModeWaitTime`; shared: TwitchBroadcaster | 0.2.3 |
| Slow Mode On | Trigger for when the Twitch Slow Mode is turned On | event `twitch` / `chat.mode.slow-mode-on` | Works (Twitch chat) | `slowMode`, `slowModeWaitTime`; shared: TwitchBroadcaster | 0.2.3 |
| Subscriber Mode Off | Trigger for when the Twitch Subscriber Mode is turned Off | event `twitch` / `chat.mode.subscriber-mode-off` | Works (Twitch chat) | `subscriberOnly`; shared: TwitchBroadcaster | 0.2.3 |
| Subscriber Mode On | Trigger for when the Twitch Subscriber Mode is turned On | event `twitch` / `chat.mode.subscriber-mode-on` | Works (Twitch chat) | `subscriberOnly`; shared: TwitchBroadcaster | 0.2.3 |
| Unique Mode Off | Trigger for when the Twitch Unique Mode is turned Off | event `twitch` / `chat.mode.unique-mode-off` | Works (Twitch chat) | `uniqueMode`; shared: TwitchBroadcaster | 0.2.3 |
| Unique Mode On | Trigger for when the Twitch Unique Mode is turned On | event `twitch` / `chat.mode.unique-mode-on` | Works (Twitch chat) | `uniqueMode`; shared: TwitchBroadcaster | 0.2.3 |
| Watch Streak | Triggers when a user shares their watch streak | event `twitch` / `chat.watch-streak` | Works (Twitch chat) | `systemMessage`, `watchStreak`, `channelPointsAwarded`, `watchStreakId`; shared: TwitchBroadcaster, TwitchUser, TwitchChat | 0.2.4 |
| Whispers | Trigger for a Twitch Whisper | event `twitch` / `chat.whispers` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.0.39 |

### Connections

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Bot Chat Connected | Trigger for when the Chat Client is Connected for the Twitch Bot | event `twitch` / `connections.bot-chat-connected` | Works (Twitch chat) | shared: TwitchBroadcaster | 0.2.3 |
| Bot Chat Disconnected | Trigger for when the Chat Client is Disconnected for the Twitch Bot | event `twitch` / `connections.bot-chat-disconnected` | Works (Twitch chat) | shared: TwitchBroadcaster | 0.2.3 |
| Broadcaster Authenticated | Trigger for when the Twitch Broadcaster is Authenticated | event `twitch` / `connections.broadcaster-authenticated` | Works (Twitch chat) | shared: TwitchBroadcaster | 0.2.3 |
| Broadcaster Chat Connected | Trigger for when the Chat Client is Connected for the Twitch Broadcaster | event `twitch` / `connections.broadcaster-chat-connected` | Works (Twitch chat) | shared: TwitchBroadcaster | 0.2.3 |
| Broadcaster Chat Disconnected | Trigger for when the Chat Client is Disconnected for the Twitch Broadcaster | event `twitch` / `connections.broadcaster-chat-disconnected` | Works (Twitch chat) | shared: TwitchBroadcaster | 0.2.3 |
| Broadcaster EventSub Connected | Trigger for when EventSub is Connected for the Twitch Broadcaster | event `twitch` / `connections.broadcaster-eventsub-connected` | Works (EventSub, signed in) | shared: TwitchBroadcaster | 0.2.3 |
| Broadcaster EventSub Disconnected | Trigger for when EventSub is Disconnected for the Twitch Broadcaster | event `twitch` / `connections.broadcaster-eventsub-disconnected` | Works (EventSub, signed in) | shared: TwitchBroadcaster | 0.2.3 |

### Emotes

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| BetterTTV Emote Added | Trigger for when a BetterTTV emote has been added to the channel | event `twitch` / `emotes.betterttv-emote-added` | Simulate only | `emote`, `imageUrl`; shared: TwitchBroadcaster | 0.2.3 |
| BetterTTV Emote Removed | Trigger for when a BetterTTV emote has been removed from the channel | event `twitch` / `emotes.betterttv-emote-removed` | Simulate only | `emote`, `imageUrl`; shared: TwitchBroadcaster | 0.2.3 |
| SevenTV Emote Added | Trigger for when a SevenTV emote has been added to the channel | event `twitch` / `emotes.seventv-emote-added` | Simulate only | `emote`, `imageUrl`; shared: TwitchBroadcaster | 0.2.3 |
| SevenTV Emote Removed | Trigger for when a SevenTV emote has been removed from the channel | event `twitch` / `emotes.seventv-emote-removed` | Simulate only | `emote`, `imageUrl`; shared: TwitchBroadcaster | 0.2.3 |

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Announcement | Trigger for a Twitch Announcement | event `twitch` / `general.announcement` | Works (Twitch chat) | `announceColor`; shared: TwitchBroadcaster, TwitchUser, TwitchChat | 0.1.9 |
| Present Viewers | Trigger for the Twitch present viewers event | event `twitch` / `general.present-viewers` | Simulate only | `isTest`, `isLive`, `users`; shared: TwitchBroadcaster | 0.0.50 |
| Shoutout Received | Trigger for when a Twitch Shoutout is Received | event `twitch` / `general.shoutout-received` | Works (EventSub, signed in) | `viewerCount`; shared: TwitchBroadcaster, TwitchUser | 0.1.17 |
| Stream Update | Trigger for a Twitch Stream Update | event `twitch` / `general.stream-update` | Works (EventSub, signed in) | `status`, `gameUpdate`, `statusUpdate`, `gameId`, `gameName`, `oldStatus`, `oldGameId`, `oldGameName`, `gameBoxArt`, `oldGameBoxArt`; shared: TwitchBroadcaster, TwitchUser | 0.0.30 |

### Guest star

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Guest Star Guest Update | Trigger for when a Guest Star guest receives an update | event `twitch` / `guest-star.guest-update` | Simulate only | `sessionId`, `moderatorUserName`, `moderatorUserLogin`, `moderatorUserId`, `guestUserName`, `guestUserLogin`, `guestUserId`, `slotId`, `state`, `hostVideoEnabled`, `hostAudioEnabled`, `hostVolume`; shared: TwitchBroadcaster, TwitchUser | 0.2.3 |
| Guest Star Session Begin | Trigger for when a Guest Star session begins | event `twitch` / `guest-star.session-begin` | Simulate only | `sessionId`, `startedAt`; shared: TwitchBroadcaster | 0.2.3 |
| Guest Star Session End | Trigger for when a Guest Star session ends | event `twitch` / `guest-star.session-end` | Simulate only | `sessionId`, `startedAt`, `endedAt`; shared: TwitchBroadcaster | 0.2.3 |
| Guest Star Settings Update | Trigger for when the Guest Star settings get updated | event `twitch` / `guest-star.settings-update` | Simulate only | `isModeratorSendLiveEnabled`, `slotCount`, `isBrowserSourceAudioEnabled`, `groupLayout`; shared: TwitchBroadcaster | 0.2.3 |

### Hype train

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Hype Train End | Trigger for when a Twitch Hype Train Ends | event `twitch` / `hype-train.end` | Works (EventSub, signed in) | `level`, `startedAt`, `percent`, `percentDecimal`, `isGoldenKappaTrain`, `isTreasureTrain`, `trainType`, `isSharedTrain`, `isInSharedChat`, `isSharedChatHost`, `top.bits.user`, `top.bits.userName`, `top.bits.userId`, `top.bits.total`, `top.subscription.user`, `top.subscription.userName`, `top.subscription.userId`, `top.subscription.total`, `top.other.user`, `top.other.userName`, `top.other.userId`, `top.other.total`, `id`; shared: TwitchBroadcaster |  |
| Hype Train Level Up | Trigger for when a Twitch Hype Train levels up | event `twitch` / `hype-train.level-up` | Works (EventSub, signed in) | `prevLevel`, `level`, `startedAt`, `expiresAt`, `duration`, `percent`, `percentDecimal`, `isGoldenKappaTrain`, `isTreasureTrain`, `trainType`, `isSharedTrain`, `isInSharedChat`, `isSharedChatHost`, `top.bits.user`, `top.bits.userName`, `top.bits.userId`, `top.bits.total`, `top.subscription.user`, `top.subscription.userName`, `top.subscription.userId`, `top.subscription.total`, `top.other.user`, `top.other.userName`, `top.other.userId`, `top.other.total`, `id`; shared: TwitchBroadcaster, TwitchUser |  |
| Hype Train Starts | Trigger for when a Twitch Hype Train Starts | event `twitch` / `hype-train.start` | Works (EventSub, signed in) | `level`, `startedAt`, `expiresAt`, `duration`, `percent`, `percentDecimal`, `isGoldenKappaTrain`, `isTreasureTrain`, `trainType`, `isSharedTrain`, `isInSharedChat`, `isSharedChatHost`, `allTimeHighLevel`, `allTimeHighTotal`, `top.bits.user`, `top.bits.userName`, `top.bits.userId`, `top.bits.total`, `top.subscription.user`, `top.subscription.userName`, `top.subscription.userId`, `top.subscription.total`, `top.other.user`, `top.other.userName`, `top.other.userId`, `top.other.total`, `id`; shared: TwitchBroadcaster |  |
| Hype Train Update | Trigger for when a Twitch Hype Train updates its progress | event `twitch` / `hype-train.update` | Works (EventSub, signed in) | `level`, `startedAt`, `expiresAt`, `duration`, `percent`, `percentDecimal`, `isGoldenKappaTrain`, `isTreasureTrain`, `trainType`, `isSharedTrain`, `isInSharedChat`, `isSharedChatHost`, `top.bits.user`, `top.bits.userName`, `top.bits.userId`, `top.bits.total`, `top.subscription.user`, `top.subscription.userName`, `top.subscription.userId`, `top.subscription.total`, `top.other.user`, `top.other.userName`, `top.other.userId`, `top.other.total`, `id`; shared: TwitchBroadcaster, TwitchUser |  |

### Moderation

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| AutoMod Message Held | Trigger for when an AutoMod message is held | event `twitch` / `moderation.automod-message-held` | Works (EventSub, signed in) | `messageId`, `category`, `level`, `heldAt`, `rawInput`, `input#`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| AutoMod Message Updated | Trigger for when an update happens on an AutoMod message | event `twitch` / `moderation.automod-message-updated` | Works (EventSub, signed in) | `messageId`, `status`, `category`, `level`, `heldAt`, `rawInput`, `input#`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Blocked Terms Added | Trigger for when an a blocked term has been added | event `twitch` / `moderation.blocked-terms-added` | Works (EventSub, signed in) | `createdAt`, `moderatorUsername`, `moderatorDisplayName`, `moderatorId`, `termCount`, `term.[#]`, `fromAutomod`; shared: TwitchBroadcaster | 0.2.4 |
| Blocked Terms Deleted | Trigger for when an a blocked term has been deleted | event `twitch` / `moderation.blocked-terms-deleted` | Works (EventSub, signed in) | `createdAt`, `moderatorUsername`, `moderatorDisplayName`, `moderatorId`, `termCount`, `term.[#]`, `fromAutomod`; shared: TwitchBroadcaster | 0.2.4 |
| Chat Cleared | Trigger for when the Twitch Chat is Cleared | event `twitch` / `moderation.chat-cleared` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser | 0.1.18 |
| Chat Message Deleted | Trigger for when a Twitch Chat Message is Deleted | event `twitch` / `moderation.chat-message-deleted` | Works (Twitch chat) | `targetMessageId`, `message`; shared: TwitchBroadcaster, TwitchUser | 0.1.18 |
| Moderator Added | Trigger for when a Twitch moderator has been added | event `twitch` / `moderation.moderator-added` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.2.3 |
| Moderator Removed | Trigger for when a Twitch moderator has been removed | event `twitch` / `moderation.moderator-removed` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.2.3 |
| Permitted Terms Added | Trigger for when an a permitted term has been added | event `twitch` / `moderation.permitted-terms-added` | Simulate only | `createdAt`, `moderatorUsername`, `moderatorDisplayName`, `moderatorId`, `termCount`, `term.[#]`, `fromAutomod`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Permitted Terms Deleted | Trigger for when an a permitted term has been deleted | event `twitch` / `moderation.permitted-terms-deleted` | Simulate only | `createdAt`, `moderatorUsername`, `moderatorDisplayName`, `moderatorId`, `termCount`, `term.[#]`, `fromAutomod`; shared: TwitchBroadcaster | 0.2.4 |
| Shield Mode Begin | Trigger for when a Twitch Shield Mode Begins | event `twitch` / `moderation.shield-mode-begin` | Works (EventSub, signed in) | `startedAt`; shared: TwitchBroadcaster | 0.1.15 |
| Shield Mode End | Trigger for when a Twitch Shield Mode Ends | event `twitch` / `moderation.shield-mode-end` | Works (EventSub, signed in) | `endedAt`; shared: TwitchBroadcaster | 0.1.15 |
| Shoutout Created | Trigger for when a Twitch Shoutout is Created | event `twitch` / `moderation.shoutout-created` | Works (EventSub, signed in) | `shoutoutId`, `targetUserId`, `targetUserLogin`, `targetUserDisplayName`, `viewerCount`, `cooldownEndsAt`, `targetCooldownEndsAt`; shared: TwitchBroadcaster, TwitchUser | 0.1.14 |
| Suspicious User Update | Trigger for when a Twitch user's restriction or monitor mode updates. | event `twitch` / `moderation.suspicious-user-update` | Works (EventSub, signed in) | `moderator.userName`, `moderator.login`, `moderator.id`, `lowTrustStatus`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Unban Request Approved | Trigger for when an Unban Request has been approved | event `twitch` / `moderation.unban-request-approved` | Works (EventSub, signed in) | `moderator.userName`, `moderator.login`, `moderator.id`, `message`, `createdAt`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Unban Request Created | Trigger for when an Unban Request has been created | event `twitch` / `moderation.unban-request-created` | Works (EventSub, signed in) | `text`, `createdAt`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Unban Request Denied | Trigger for when an Unban Request has been denied | event `twitch` / `moderation.unban-request-denied` | Works (EventSub, signed in) | `moderator.userName`, `moderator.login`, `moderator.id`, `message`, `createdAt`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| User Banned | Trigger for when a Twitch User is Banned | event `twitch` / `moderation.user-banned` | Works (Twitch chat) | `user`, `userName`, `userId`, `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `reason`; shared: TwitchBroadcaster |  |
| User Timed Out | Trigger for when a Twitch User is Timed Out | event `twitch` / `moderation.user-timed-out` | Works (Twitch chat) | `user`, `userName`, `userId`, `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `reason`, `duration`; shared: TwitchBroadcaster |  |
| User Unbanned | Trigger for when a Twitch user is unbanned | event `twitch` / `moderation.user-unbanned` | Works (EventSub, signed in) | `createdAt`, `createdByDisplayName`, `createdByUsername`, `createdById`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| User Untimed Out | Trigger for when a Twitch user is untimed out. | event `twitch` / `moderation.user-untimed-out` | Works (EventSub, signed in) | `createdAt`, `createdByDisplayName`, `createdByUsername`, `createdById`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| VIP Added | Trigger for when a Twitch VIP gets added. | event `twitch` / `moderation.vip-added` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.2.3 |
| VIP Removed | Trigger for when a Twitch VIP gets removed. | event `twitch` / `moderation.vip-removed` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Warned User | Trigger for when a Twitch user is warned | event `twitch` / `moderation.warned-user` | Works (EventSub, signed in) | `moderator.userName`, `moderator.login`, `moderator.id`, `reason`; shared: TwitchBroadcaster, TwitchUser | 0.2.4 |
| Warning Acknowledged | Triggers when a user acknowledges a warning | event `twitch` / `moderation.warning-acknowledged` | Works (EventSub, signed in) | shared: TwitchBroadcaster, TwitchUser | 0.2.4 |

### Polls

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Poll Archived | Trigger for when a Twitch Poll has been archived | event `twitch` / `polls.poll-archived` | Works (EventSub, signed in) | `poll.Title`, `poll.Id`, `poll.StartedAt`, `poll.endedAt`, `poll.Duration`, `poll.DurationRemaining`, `poll.choices.count`, `poll.choice#.title`, `poll.choice#.id`, `poll.choice#.votes`, `poll.choice#.rewardVotes`, `poll.choice#.totalVotes`, `poll.votes`, `poll.rewardVotes`, `poll.totalVotes`, `poll._json`, `poll.winningIndex`, `poll.winningChoice.id`, `poll.winningChoice.title`, `poll.winningChoice.votes`, `poll.winningChoice.rewardVotes`, `poll.winningChoice.totalVotes`; shared: TwitchBroadcaster | 0.2.4 |
| Poll Completed | Trigger for when a Twitch Poll is completed | event `twitch` / `polls.poll-completed` | Works (EventSub, signed in) | `poll.Title`, `poll.Id`, `poll.StartedAt`, `poll.Duration`, `poll.DurationRemaining`, `poll.choices.count`, `poll.choice#.title`, `poll.choice#.id`, `poll.choice#.votes`, `poll.choice#.rewardVotes`, `poll.choice#.totalVotes`, `poll.votes`, `poll.rewardVotes`, `poll.totalVotes`, `poll.endedAt`, `poll.winningIndex`, `poll.winningChoice.id`, `poll.winningChoice.title`, `poll.winningChoice.votes`, `poll.winningChoice.rewardVotes`, `poll.winningChoice.totalVotes`, `poll._json`; shared: TwitchBroadcaster | 0.0.50 |
| Poll Created | Trigger for when a Twitch Poll is Created | event `twitch` / `polls.poll-created` | Works (EventSub, signed in) | `poll.Title`, `poll.Id`, `poll.StartedAt`, `poll.Duration`, `poll.DurationRemaining`, `poll.choices.count`, `poll.choice#.title`, `poll.choice#.id`, `poll.choice#.votes`, `poll.choice#.rewardVotes`, `poll.choice#.totalVotes`, `poll.votes`, `poll.rewardVotes`, `poll.totalVotes`, `poll._json`; shared: TwitchBroadcaster | 0.0.50 |
| Poll Terminated | Trigger for when a Twitch Poll has been terminated | event `twitch` / `polls.poll-terminated` | Works (EventSub, signed in) | `poll.Id`, `poll.StartedAt`, `poll.Duration`, `poll.DurationRemaining`, `poll.choices.count`, `poll.choice#.title`, `poll.choice#.votes`, `poll.choice#.rewardVotes`, `poll.choice#.totalVotes`, `poll.votes`, `poll.rewardVotes`, `poll.totalVotes`, `poll.endedAt`, `poll.winningIndex`, `poll.winningChoice.id`, `poll.winningChoice.title`, `poll.winningChoice.votes`, `poll.winningChoice.rewardVotes`, `poll.winningChoice.totalVotes`, `poll._json`; shared: TwitchBroadcaster | 0.0.50 |
| Poll Updated | Trigger for when a Twitch Poll is Updated | event `twitch` / `polls.poll-updated` | Works (EventSub, signed in) | `poll.Title`, `poll.Id`, `poll.StartedAt`, `poll.Duration`, `poll.DurationRemaining`, `poll.choices.count`, `poll.choice#.title`, `poll.choice#.votes`, `poll.choice#.rewardVotes`, `poll.choice#.totalVotes`, `poll.votes`, `poll.rewardVotes`, `poll.totalVotes`, `poll._json`; shared: TwitchBroadcaster | 0.0.50 |

### Predictions

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Prediction Canceled | Trigger for when a Twitch Prediction is Canceled | event `twitch` / `predictions.prediction-canceled` | Works (EventSub, signed in) | `prediction.Id`, `prediction.CreatedAt`, `prediction.Title`, `prediction.PredictionWindow`, `prediction.outcome#.id`, `prediction.outcome#.title`, `prediction.outcome#.users`, `prediction.outcome#.points`, `prediction.outcome#.color`, `prediction.LockedAt`, `prediction.EndedAt`, `prediction._json`; shared: TwitchBroadcaster | 0.0.50 |
| Prediction Completed | Trigger for when a Twitch Prediction is Completed | event `twitch` / `predictions.prediction-completed` | Works (EventSub, signed in) | `prediction.Id`, `prediction.CreatedAt`, `prediction.Title`, `prediction.PredictionWindow`, `prediction.outcome#.id`, `prediction.outcome#.title`, `prediction.outcome#.users`, `prediction.outcome#.points`, `prediction.outcome#.color`, `prediction.LockedAt`, `prediction.EndedAt`, `prediction.winningOutcome.id`, `prediction.winningOutcome.title`, `prediction.winningOutcome.users`, `prediction.winningOutcome.points`, `prediction.winningOutcome.color`, `prediction._json`; shared: TwitchBroadcaster | 0.0.50 |
| Prediction Created | Trigger for when a Twitch Prediction is Created | event `twitch` / `predictions.prediction-created` | Works (EventSub, signed in) | `prediction.Id`, `prediction.CreatedAt`, `prediction.Title`, `prediction.PredictionWindow`, `prediction.outcome#.id`, `prediction.outcome#.title`, `prediction.outcome#.users`, `prediction.outcome#.points`, `prediction.outcome#.color`, `prediction._json`; shared: TwitchBroadcaster | 0.0.50 |
| Prediction Locked | Trigger for when a Twitch Prediction is Locked | event `twitch` / `predictions.prediction-locked` | Works (EventSub, signed in) | `prediction.Id`, `prediction.CreatedAt`, `prediction.Title`, `prediction.PredictionWindow`, `prediction.outcome#.id`, `prediction.outcome#.title`, `prediction.outcome#.users`, `prediction.outcome#.points`, `prediction.outcome#.color`, `prediction.LockedAt`, `prediction.EndedAt`, `prediction._json`; shared: TwitchBroadcaster | 0.0.50 |
| Prediction Updated | Trigger for when a Twitch Prediction is Updated | event `twitch` / `predictions.prediction-updated` | Works (EventSub, signed in) | `prediction.Id`, `prediction.CreatedAt`, `prediction.Title`, `prediction.PredictionWindow`, `prediction.outcome#.id`, `prediction.outcome#.title`, `prediction.outcome#.users`, `prediction.outcome#.points`, `prediction.outcome#.color`, `prediction._json`; shared: TwitchBroadcaster | 0.0.50 |

### Pyramid

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Pyramid Broken | Trigger for when a Twitch Pyramid is Broken | event `twitch` / `pyramid.broken` | Works (Twitch chat) | `totalPyramidsBroken`, `pyramidWidth`, `pyramidEmote`, `pyramidOwnerId`, `pyramidOwnerUsername`, `pyramidOwnerDisplayName`; shared: TwitchBroadcaster, TwitchUser |  |
| Pyramid Success | Trigger for when a Twitch Pyramid is Succesfully created | event `twitch` / `pyramid.success` | Works (Twitch chat) | `totalPyramids`, `pyramidWidth`, `pyramidEmote`; shared: TwitchBroadcaster, TwitchUser |  |

### Raid

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Raid | Trigger for when you get raided on Twitch | event `twitch` / `raid` | Works | `viewers`; shared: TwitchBroadcaster, TwitchUser | 0.0.33 |
| Raid Cancelled | Trigger for when a Twitch Raid from your channel to another channel is Cancelled | event `twitch` / `raid.cancelled` | Works (when Cuetra cancels the raid) | `raidUser`, `raidUserName`, `raidUserId`, `raidUserProfileImageURL`, `raidUserProfileImageEscaped`; shared: TwitchBroadcaster | 0.0.36 |
| Raid Send | Triggers when the viewers successfully leave the broadcasters chat and arrive in raidUser's stream. | event `twitch` / `raid.send` | Works (EventSub, signed in) | `raidUser`, `raidUserName`, `raidUserId`, `raidUserProfileImageURL`, `raidUserProfileImageEscaped`, `viewers`; shared: TwitchBroadcaster | 0.0.36 |
| Raid Start | Trigger for when a Twitch Raid from your channel to another channel is Started | event `twitch` / `raid.start` | Works (when Cuetra starts the raid) | `raidUser`, `raidUserName`, `raidUserId`, `raidUserProfileImageURL`, `raidUserProfileImageEscaped`, `viewers`; shared: TwitchBroadcaster | 0.0.33 |

### Shared chat

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Shared Announcement | Triggered When an Announcement Is Made in a Shared Chat | event `twitch` / `shared-chat.announcement` | Works (Twitch chat) | `fromSharedChat`, `role`, `isSubscribed`, `message`, `messageStripped`, `announceColor`; shared: TwitchBroadcaster, TwitchChat, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Chat Message Deleted | Trigger for When a Twitch Chat Message Is Deleted in a Shared Chat | event `twitch` / `shared-chat.message-deleted` | Simulate only | `targetMessageId`, `message`; shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Chat User Banned | Trigger for When a Twitch User Is Banned in a Shared Chat | event `twitch` / `shared-chat.user-banned` | Simulate only | `user`, `userName`, `userId`, `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `reason`; shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Chat User Timed Out | Trigger for When a Twitch User Is Timed Out in a Shared Chat | event `twitch` / `shared-chat.user-timed-out` | Simulate only | `user`, `userName`, `userId`, `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `reason`, `duration`; shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Chat User Unbanned | Trigger for When a Twitch User Is Unbanned in a Shared Chat | event `twitch` / `shared-chat.user-unbanned` | Simulate only | `createdAt`, `createdByDisplayName`, `createdByUsername`, `createdById`; shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Chat User Untimed Out | Trigger for When a Twitch User Is Untimed Out in a Shared Chat | event `twitch` / `shared-chat.user-untimed-out` | Works (EventSub, signed in) | `createdAt`, `createdByDisplayName`, `createdByUsername`, `createdById`; shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Community Sub Gift | Triggered When a User Gifts Community Subscriptions in the Shared Chat | event `twitch` / `shared-chat.community-sub-gift` | Works (Twitch chat) | `tier`, `anonymous`, `gifts`, `totalGifts`, `bonusGifts`; shared: TwitchBroadcaster, TwitchUser, TwitchChat, TwitchSharedChatSource | 0.2.5 |
| Shared Gift Paid Upgrade | Triggered When a User Upgrades Their Gifted Subscription in the Shared Chat | event `twitch` / `shared-chat.gift-paid-upgrade` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Modiversary | Trigger for a Shared Twitch Modiversary | event `twitch` / `shared-chat.modiversary` | Simulate only | shared: TwitchBroadcaster, TwitchChat, TwitchUser, TwitchSharedChatSource | 1.0.7 |
| Shared Pay It Forward | Triggered When a User Pays Forward Their Gifted Subscription in the Shared Chat | event `twitch` / `shared-chat.pay-it-forward` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Prime Paid Upgrade | Triggered When a User Upgrades Their Prime Subscription to a Tier 1, 2, or 3 in the Shared Chat | event `twitch` / `shared-chat.prime-paid-upgrade` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser, TwitchSharedChatSource | 0.2.5 |
| Shared Resub | Triggered When a User Resubscribes in the Shared Chat | event `twitch` / `shared-chat.resub` | Works (Twitch chat) | `tier`, `monthStreak`, `cumulative`, `streakShared`; shared: TwitchBroadcaster, TwitchUser, TwitchChat, TwitchSharedChatSource | 0.2.5 |
| Shared Sub | Triggered When a User Subscribes in a Shared Chat | event `twitch` / `shared-chat.sub` | Works (Twitch chat) | `tier`; shared: TwitchBroadcaster, TwitchUser, TwitchChat, TwitchSharedChatSource | 0.2.5 |
| Shared Sub Gift | Triggered When a User Gifts a Subscription in a Shared Chat | event `twitch` / `shared-chat.sub-gift` | Works (Twitch chat) | `tier`, `anonymous`, `totalSubsGifted`, `monthsGifted`, `cumulativeMonths`, `recipientUser`, `recipientUserName`, `recipientId`, `fromGiftBomb`, `subBombCount`; shared: TwitchBroadcaster, TwitchUser, TwitchChat, TwitchSharedChatSource | 0.2.5 |
| Twitch Shared Chat Session Begin | Trigger for When a Twitch Shared Chat Session Begins | event `twitch` / `shared-chat.session-begin` | Works (EventSub, signed in) | `host.userId`, `host.userLogin`, `host.userName`, `host.isSubscribed`, `host.isModerator`, `host.isVip`; shared: TwitchBroadcaster, TwitchChat, TwitchUser | 0.2.5 |
| Twitch Shared Chat Session End | Trigger for When a Twitch Shared Chat Session Ends | event `twitch` / `shared-chat.session-end` | Works (EventSub, signed in) | `host.userId`, `host.userLogin`, `host.userName`, `host.isSubscribed`, `host.isModerator`, `host.isVip`; shared: TwitchBroadcaster, TwitchChat, TwitchUser | 0.2.5 |
| Twitch Shared Chat Session Update | Trigger for When a Twitch Shared Chat Session Updates | event `twitch` / `shared-chat.session-update` | Works (EventSub, signed in) | `host.userId`, `host.userLogin`, `host.userName`, `host.isSubscribed`, `host.isModerator`, `host.isVip`; shared: TwitchBroadcaster, TwitchChat, TwitchUser | 0.2.5 |

### Subscriptions

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Gift Bomb | Trigger for a Twitch Gift Bomb | event `twitch` / `subscriptions.gift-bomb` | Works (Twitch chat) | `gifts`, `totalGifts`, `gift.recipientUser#`, `gift.recipientUserName#`, `gift.recipientId#`, `anonymous`, `tier`, `systemMessage`, `totalGiftsShared`, `bonusGifts`; shared: TwitchBroadcaster, TwitchUser |  |
| Gift Paid Upgrade | Triggered when a user upgrades their gifted subscription | event `twitch` / `subscriptions.gift-paid-upgrade` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser | 0.2.5 |
| Gift Subscription | Trigger for a Single Twitch Gift Subscription | event `twitch` / `subgift` | Works | `recipientUser`, `recipientUserName`, `recipientId`, `totalSubsGifted`, `monthsGifted`, `fromGiftBomb`, `subBombCount`, `cumulativeMonths`, `anonymous`, `tier`, `random`, `systemMessage`, `totalSubsGiftedShared`; shared: TwitchBroadcaster, TwitchUser |  |
| Pay It Forward | Triggered when a user pays forward their gifted subscription | event `twitch` / `subscriptions.pay-it-forward` | Works (Twitch chat) | shared: TwitchBroadcaster, TwitchUser | 0.2.5 |
| Prime Paid Upgrade | Triggered when a user upgrades their Prime subscription to a Tier 1, 2, or 3 | event `twitch` / `subscriptions.prime-paid-upgrade` | Works (Twitch chat) | `systemMessage`, `upgradeTier`, `upgradeTierString`; shared: TwitchBroadcaster, TwitchUser | 0.2.5 |
| Resubscription | Trigger for a Twitch Resubscription | event `twitch` / `resub` | Works | `tier`, `monthStreak`, `cumulative`, `isMultiMonth`, `multiMonthDuration`, `multiMonthTenure`, `streakShared`; shared: TwitchBroadcaster, TwitchUser, TwitchChat |  |
| Sub Counter Rollover | Trigger for a Twitch Sub Counter Rollover | event `twitch` / `subscriptions.sub-counter-rollover` | Works (Twitch chat) | `subCounter`, `rollover`, `rolloverCount`; shared: TwitchBroadcaster |  |
| Subscription | Trigger for a Twitch Subscription | event `twitch` / `sub` | Works | `tier`, `isMultiMonth`, `multiMonthDuration`, `multiMonthTenure`; shared: TwitchBroadcaster, TwitchUser, TwitchChat |  |

## YouTube

### Broadcast

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Broadcast Added | Trigger for YouTube broadcast being created | event `youtube` / `broadcast.added` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast | 0.2.4 |
| Broadcast Ended | Trigger for YouTube broadcast ending | event `youtube` / `broadcast.ended` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast |  |
| Broadcast Monitoring Ended | Trigger for ending the monitoring of a YouTube broadcast | event `youtube` / `broadcast.monitoring-ended` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast | 0.2.4 |
| Broadcast Monitoring Started | Trigger for starting the monitoring of a YouTube broadcast | event `youtube` / `broadcast.monitoring-started` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast | 0.2.4 |
| Broadcast Removed | Trigger for YouTube broadcast being removed | event `youtube` / `broadcast.removed` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast | 0.2.4 |
| Broadcast Started | Trigger for YouTube broadcast starting | event `youtube` / `broadcast.started` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast |  |
| Broadcast Updated | Trigger for YouTube broadcast changes | event `youtube` / `broadcast.updated` | Simulate only | shared: YouTubeBroadcaster, YouTubeBroadcast |  |
| Statistics Updated | Trigger for changes to YouTube broadcast stats | event `youtube` / `broadcast.statistics-updated` | Simulate only | `likeCount`, `dislikeCount`, `viewCount`, `favoriteCount`, `commentCount`, `concurrentViewers`; shared: YouTubeBroadcaster, YouTubeBroadcast |  |

### Chat

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| First Words | Trigger for a YouTube chatter's first message | event `youtube` / `chat.first-words` | Simulate only | `messageId`, `message`, `publishedAt`, `rawInput`, `rawInputEscaped`, `input#`, `input#Escaped`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| Jewels Gifted | Trigger for a when jewels have been spent to send a gift to the broadcaster | event `youtube` / `chat.jewels-gifted` | Simulate only | `publishedAt`, `gift.jewelsAmount`, `gift.name`, `gift.url`, `gift.durationInSeconds`, `gift.durationInNanoSeconds`, `gift.hasVisualEffect`, `gift.isCombo`, `gift.comboCount`, `gift.altText`, `gift.altTextLanguage`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster | 1.0.5 |
| Message | Trigger for incoming YouTube chat messages | event `youtube` / `chat.message` | Simulate only | `messageId`, `message`, `publishedAt`, `parts`, `emotes`; shared: YouTubeUser, YouTubeBroadcaster, YouTubeBroadcast |  |
| Super Chat | Trigger for YouTube Super Chat events | event `youtube` / `chat.super-chat` | Simulate only | `messageId`, `message`, `publishedAt`, `tier`, `amount`, `microAmount`, `currencyCode`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| Super Sticker | Trigger for YouTube Super Sticker events | event `youtube` / `chat.super-sticker` | Simulate only | `messageId`, `publishedAt`, `tier`, `amount`, `microAmount`, `currencyCode`, `stickerId`, `stickerAltText`, `stickerLanguage`, `stickerImageUrl`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| New Sponsor | Trigger for YouTube sponsor events | event `youtube` / `general.new-sponsor` | Simulate only | `messageId`, `publishedAt`, `isUpgrade`, `levelName`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| New Subscriber | Trigger for new YouTube subscriptions | event `youtube` / `general.new-subscriber` | Simulate only | shared: YouTubeUser, YouTubeBroadcaster |  |
| Present Viewers | Trigger for YouTube viewer changes | event `youtube` / `general.present-viewers` | Simulate only | `isTest`, `isLive`, `users`; shared: YouTubeBroadcaster |  |
| Sponsor Only Ended | Trigger for sponsor only mode ending | event `youtube` / `general.sponsor-only-ended` | Simulate only | `messageId`, `publishedAt`; shared: YouTubeBroadcast, YouTubeBroadcaster |  |
| Sponsor Only Started | Trigger for sponsor only mode starting | event `youtube` / `general.sponsor-only-started` | Simulate only | `messageId`, `publishedAt`; shared: YouTubeBroadcast, YouTubeBroadcaster |  |
| User Banned | Trigger for YouTube user banned events | event `youtube` / `general.user-banned` | Simulate only | `banType`, `banDuration`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| User Timed Out | Trigger for YouTube user timedout events | event `youtube` / `general.user-timed-out` | Simulate only | `banDuration`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster | 1.0.5 |

### Membership

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Gift Membership Received | Trigger for new YouTube gift memberships | event `youtube` / `membership.gift-membership-received` | Simulate only | `id`, `tier`, `gifterUser`, `gifterUserName`, `gifterUserId`, `gifterUserType`, `gifterProfileUrl`, `gifterIsSponsor`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| Member Milestone | Trigger for YouTube member milestone events | event `youtube` / `membership.member-milestone` | Simulate only | `messageId`, `publishedAt`, `months`, `levelName`, `message`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |
| Membership Gift | Trigger for YouTube gift memberships | event `youtube` / `membership.gift` | Simulate only | `id`, `count`, `tier`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |

### Polls

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Poll Closed | Trigger that occurs when a poll is closed | event `youtube` / `polls.poll-closed` | Simulate only | `poll.question`, `poll.totalVotes`, `poll.options.count`, `poll.option0.text`, `poll.option0.votes`, `poll.option1.text`, `poll.option1.votes`, `poll.winningOption.text`, `poll.winningOption.votes`; shared: YouTubeUser, YouTubeBroadcast, YouTubeBroadcaster |  |

## Kick

### Channel

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Follow | Trigger for a Kick Follow | event `kick` / `channel.follow` | Simulate only | shared: KickBroadcaster, KickUser |  |
| Stream Offline | Trigger for when your Kick stream ends | event `kick` / `channel.stream-offline` | Simulate only | `startedAt`, `endedAt`, `title`; shared: KickBroadcaster |  |
| Stream Online | Trigger for when your Kick stream starts | event `kick` / `channel.stream-online` | Simulate only | `startedAt`, `title`, `category.name`, `category.id`, `category.thumbnail`; shared: KickBroadcaster |  |
| Viewer Count Update | Trigger for when your Kick viewer count updates | event `kick` / `channel.viewer-count-update` | Simulate only | `viewerCount`; shared: KickBroadcaster |  |

### Channel reward

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Reward Redemption | Trigger for a Kick Channel Reward Redemption | event `kick` / `channel-reward.reward-redemption` | Simulate only | `reward.id`, `reward.title`, `reward.description`, `reward.cost`, `reward.backgroundColor`, `reward.skipsQueue`, `reward.requiresUserInput`, `rawInput`, `rawInputEscaped`, `rawInputUrlEncoded`; shared: KickBroadcaster, KickUser | 1.0.2 |

### Chat

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Chat Message | Trigger for a Kick Chat Message | event `kick` / `chat.message` | Simulate only | `isInternal`; shared: KickBroadcaster, KickUser, KickChat |  |
| First Words | Trigger for a Kick First Words | event `kick` / `chat.first-words` | Simulate only | `firstMessage`; shared: KickBroadcaster, KickUser, KickChat |  |

### Emotes

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| SevenTV Emote Added | Trigger for when a SevenTV emote has been added to the Kick channel | event `kick` / `emotes.seventv-emote-added` | Simulate only | `emote`, `imageUrl`; shared: KickBroadcaster |  |
| SevenTV Emote Removed | Trigger for when a SevenTV emote has been removed from the Kick channel | event `kick` / `emotes.seventv-emote-removed` | Simulate only | `emote`, `imageUrl`; shared: KickBroadcaster |  |

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Channel Update | Trigger for a Kick Channel Update | event `kick` / `general.channel-update` | Simulate only | `categoryUpdated`, `categoryId`, `categoryName`, `categoryThumbnail`, `oldCategoryId`, `oldCategoryName`, `oldCategoryThumbnail`, `statusUpdated`, `status`, `oldStatus`; shared: KickBroadcaster, KickUser |  |
| Present Viewers | Trigger for the Kick present viewers event | event `kick` / `general.present-viewers` | Simulate only | `isTest`, `isLive`, `users`, `title`, `viewerCount`, `startedAt`, `categoryId`, `categoryName`, `categoryThumbnail`; shared: KickBroadcaster |  |

### Kicks

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Kicks Gifted | Trigger for a Kicks Gifted event | event `kick` / `kicks.gifted` | Simulate only | `kicks.amount`, `kicks.name`, `kicks.type`, `kicks.tier`, `kicks.pinnedTimeSeconds`, `kicks.createdAt`, `rawInput`, `rawInputEscaped`, `rawInputUrlEncoded`, `input.count`, `input#`, `inputEscaped#`, `inputUrlEncoded#`; shared: KickBroadcaster, KickUser | 1.0.2 |

### Moderation

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| User Banned | Trigger for Kick user banned events | event `kick` / `moderation.user-banned` | Simulate only | `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `reason`; shared: KickUser, KickBroadcaster |  |
| User Timed Out | Trigger for when a Kick User is Timed Out | event `kick` / `moderation.user-timed-out` | Simulate only | `createdAt`, `createdById`, `createdByUsername`, `createdByDisplayName`, `duration`, `reason`; shared: KickUser, KickBroadcaster |  |

### Subscriptions

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Gift Resubscription | Trigger for a Kick Resubscription | event `kick` / `subscriptions.resubscription` | Simulate only | `expiresAt`, `duration`, `monthsSubscribed`, `badgeCount`, `badge`; shared: KickBroadcaster, KickUser |  |
| Gift Subscription | Trigger for a Kick Gift Subscription | event `kick` / `subscriptions.gift-subscription` | Simulate only | `recipient.userName`, `recipient.userLogin`, `recipient.userId`, `recipient.profilePicture`, `recipient.platform`, `subscribedAt`, `expiresAt`; shared: KickBroadcaster, KickUser |  |
| Mass Gift Subscription | Trigger for a Kick Mass Gift Subscription | event `kick` / `subscriptions.mass-gift-subscription` | Simulate only | `recipient.#.userName`, `recipient.#.userLogin`, `recipient.#.userId`, `recipient.#.profilePicture`, `recipient.#.platform`, `subscribedAt`, `expiresAt`, `count`; shared: KickBroadcaster, KickUser |  |
| Subscription | Trigger for a Kick Subscription | event `kick` / `subscriptions.subscription` | Simulate only | `expiresAt`, `duration`, `monthsSubscribed`, `badgeCount`, `badge`; shared: KickBroadcaster, KickUser |  |

## Core (Streamer.bot itself)

### Commands

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Command Cooldown | Trigger for when a Command is on Cooldown | event `cuetra` / `commands.command-cooldown` | Works | `command`, `commandId`, `commandSource`, `commandType`, `cooldownLeft`, `globalCooldownLeft`, `userCooldownLeft`; shared: TwitchUser, TwitchBroadcaster, YouTubeUser, YouTubeBroadcaster, KickUser, KickBroadcaster |  |
| Command Triggered | Trigger for when a Command is Triggered | a `command` trigger on the recipe | Covered differently | `command`, `commandId`, `commandName`, `commandSource`, `commandType`, `msgId`, `rawInput`, `rawInputEscaped`, `rawInputUrlEncoded`, `input#`, `inputEscaped#`, `inputUrlEncoded#`, `counter`, `userCounter`, `match.count`, `match[]`; shared: TwitchReply, TwitchUser, TwitchBroadcaster, YouTubeUser, YouTubeBroadcaster, KickUser, KickBroadcaster |  |

### File folder watcher

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Changed | Trigger for when a File/Folder Watcher is Changed | event `cuetra` / `file-folder-watcher.changed` | Simulate only | `watcherFolder`, `watcherFilter`, `fullPath`, `fileName`, `fileSize`, `changeType`, `empty`, `lineCount`, `line#`, `lineEscaped#` |  |
| Created | Trigger for when a File/Folder Watcher is Created | event `cuetra` / `file-folder-watcher.created` | Simulate only | `watcherFolder`, `watcherFilter`, `fullPath`, `fileName`, `changeType` |  |
| Deleted | Trigger for when a File/Folder Watcher is Deleted | event `cuetra` / `file-folder-watcher.deleted` | Simulate only | `watcherFolder`, `watcherFilter`, `fullPath`, `fileName`, `changeType` |  |
| Renamed | Trigger for when a File/Folder Watcher is Renamed | event `cuetra` / `file-folder-watcher.renamed` | Simulate only | `watcherFolder`, `watcherFilter`, `oldFullPath`, `oldFilename`, `fullPath`, `fileName`, `changeType` |  |

### File io

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| File Tail Changed | Trigger for a Change from a File Tail | event `cuetra` / `file-io.file-tail.changed` | Simulate only | `filePath`, `fileName`, `line` | 0.2.3 |

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Streamer.bot Started | Trigger for when Streamer.bot is Started | event `cuetra` / `cuetra-started` | Works | none | 0.2.0 |
| Test | Trigger for a Test trigger | the Test button, or Simulate | Covered differently | `isTest` | 0.2.0 |

### Global variables

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Global Variable Created | Triggered when a global variable has been created | event `cuetra` / `global-variables.global-variable-created` | Works | `global.name`, `global.value`, `global.persisted`, `global.lastWrite` |  |
| Global Variable Deleted | Triggered when a global variable has been deleted | event `cuetra` / `global-variables.global-variable-deleted` | Works | `global.name`, `global.persisted` |  |
| Global Variable Updated | Triggered when a global variable has been updated | event `cuetra` / `global-variables.global-variable-updated` | Works | `global.name`, `global.newValue`, `global.oldValue`, `global.persisted`, `global.lastWrite` | 0.2.1 |
| User Global Variable Updated | Triggered when a user global variable has been updated | event `cuetra` / `global-variables.user-global-variable-updated` | Works | `global.name`, `global.newValue`, `global.oldValue`, `global.persisted`, `global.lastWrite`, `global.userId`, `global.userType`, `global.userLogin`, `global.userName` | 0.2.3 |

### Groups

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Added | Triggers when a new group gets added. | event `cuetra` / `groups.added` | Works | `group.id`, `group.name`, `group.bots` | 0.2.5 |
| Cleared | Triggers when a group gets cleared. | event `cuetra` / `groups.cleared` | Simulate only | `group.id`, `group.name`, `group.bots` | 0.2.5 |
| Removed | Triggers when a group gets removed. | event `cuetra` / `groups.removed` | Works | `group.id`, `group.name`, `group.bots` | 0.2.5 |
| Users Added | Triggers when a user gets added to a group. | event `cuetra` / `groups.users-added` | Works | `group.id`, `group.name`, `group.bots`, `group.user.count`, `group.user#.userId`, `group.user#.user`, `group.user#.userName`, `group.user#.userType`, `group.user#.isSubscribed` | 0.2.5 |
| Users Removed | Triggers when a user gets removed from a group. | event `cuetra` / `groups.users-removed` | Works | `group.id`, `group.name`, `group.bots`, `group.user.count`, `group.user#.userId`, `group.user#.user`, `group.user#.userName`, `group.user#.userType`, `group.user#.isSubscribed` | 0.2.5 |

### Inputs

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Key Press | Trigger for hotkey combinations | event `cuetra` / `inputs.key-press` | Windows hotkey | `modifier`, `hasCtrl`, `hasAlt`, `hasShift`, `key` | 1.0.0 |
| Mouse Click | Triggered when a mouse button is clicked | event `cuetra` / `inputs.mouse-click` | Simulate only | `mouse.button`, `mouse.clicks`, `mouse.x`, `mouse.y` | 1.0.0 |

### Midi

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| MIDI Message | Trigger for incoming MIDI events | event `cuetra` / `midi.message` | Simulate only | `name`, `deviceName`, `timestamp`, `commandCode`, `commandCodeNum`, `channel`, `rawMessage`, `noteName`, `noteNumber`, `velocity`, `velocityNormal`, `controllerName`, `controllerNumber`, `value`, `valueNormal` | 0.1.15 |

### Processes

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Process Started | Trigger for when a Process is Started | event `cuetra` / `processes.process-started` | Simulate only | `name`, `executable`, `path`, `fullPath`, `processId`, `parentProcessId` | 0.2.0 |
| Process Stopped | Trigger for when a Process is Stopped | event `cuetra` / `processes.process-stopped` | Simulate only | `name`, `executable`, `path`, `fullPath`, `processId`, `parentProcessId` | 0.2.0 |

### Quotes

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Added | Trigger for when a Quote is Added | event `cuetra` / `quotes.quote-added` | Simulate only | `quote`, `quoteId`, `quoteUser`, `quoteGame`, `quoteTime` |  |
| Show | Trigger for when a Quote is Shown | event `cuetra` / `quotes.show-quote` | Simulate only | `quote`, `quoteId`, `quoteUser`, `quoteGame`, `quoteTime` |  |

### Schedule

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Cron | Schedule a trigger using a Cron expression | a `timer` trigger (Schedule timer, time of day and weekdays only) | Covered differently | `expression`, `triggeredAt` | 1.1.0 |
| Timed Actions | Trigger for a Timed Action | a `timer` trigger (countdown with Repeat) | Covered differently | `timerId`, `timerName`, `counter` |  |

### System

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Clipboard Changed | Trigger for clipboard changed | event `cuetra` / `system.clipboard-changed` | Simulate only | `formats.count`, `formats.0`, `formats.1`, `formats.2`, `formats.3`, `formats.4`, `containsText`, `containsImage`, `containsAudio`, `clipboard.text`, `error` |  |
| Toast Activation | Trigger for a Toast Activation | event `cuetra` / `system.toast-activation` | Simulate only | `toast.id`, `toast.title`, `toast.message`, `toast.attribution`, `toast.iconPath`, `toast.localIconPath` | 0.2.0 |

### Voice control

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Command | Trigger for a Voice Control Command | event `cuetra` / `voice-control.command` | Simulate only | `spokenText`, `spokenTextConfidence`, `spokenTextConfidencePercent`, `altPhraseText#`, `altPhraseConfidence#`, `altPhraseConfidencePercent#`, `spokenTextInput`, `spokenCommand` | 0.2.0 |
| Dictation | Trigger for a Voice Control Dictation | event `cuetra` / `voice-control.dictation` | Simulate only | `spokenText`, `spokenTextConfidence`, `spokenTextConfidencePercent`, `altPhraseText#`, `altPhraseConfidence#`, `altPhraseConfidencePercent#`, `spokenTextInput`, `spokenCommand` | 0.2.0 |

### Websocket

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| WebSocket Custom Server Connection Closed | Trigger for when a Websocket Custom Server Connection is Closed | event `cuetra` / `websocket.custom-server.connection-closed` | Simulate only | shared: CustomWebsocketServer | 0.0.41 |
| WebSocket Custom Server Connection Opened | Trigger for when a Websocket Custom Server Connection is Opened | event `cuetra` / `websocket.custom-server.connection-opened` | Simulate only | shared: CustomWebsocketServer | 0.0.41 |
| WebSocket Custom Server Message | Trigger for a Websocket Custom Server Connection Message | event `cuetra` / `websocket.custom-server.message` | Simulate only | `data`; shared: CustomWebsocketServer | 0.0.41 |
| Websocket Client Closed | Trigger for when the Websocket Client connection is Closed | event `cuetra` / `websocket.client.websocket-client-closed` | Simulate only | shared: WebsocketClient | 0.0.41 |
| Websocket Client Message | Trigger for a the Websocket Client Message | event `cuetra` / `websocket.client.websocket-client-message` | Simulate only | `message`; shared: WebsocketClient | 0.0.41 |
| Websocket Client Open | Trigger for when the Websocket Client connection is Opened | event `cuetra` / `websocket.client.websocket-client-opened` | Simulate only | shared: WebsocketClient | 0.0.41 |

## OBS Studio

In OBS, enable Tools > WebSocket Server Settings. In Cuetra Settings > OBS Studio, enter the host, port (usually 4455) and password, enable the connection and apply. Use a trusted network. Cuetra retries after three seconds. Scene changes follow the program scene, not preview. The previous scene and Studio version can be blank if unavailable.

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| OBS Connected | Trigger for when OBS is Connected | event `obs` / `connected` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion` | 0.2.0 |
| OBS Disconnected | Trigger for when OBS is Disconnected | event `obs` / `disconnected` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host` | 0.2.0 |
| OBS Event | Trigger for an OBS Event | event `obs` / `event` | OBS WebSocket | `obs.id`, `obs.name`, `obs.host`, `obsEvent.*` | 0.2.0 |
| OBS Recording Started | Trigger for when an OBS Recording is Started | event `obs` / `recording-started` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion` | 0.2.0 |
| OBS Recording Stopped | Trigger for when an OBS Recording is Stopped | event `obs` / `recording-stopped` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion` | 0.2.0 |
| OBS Scene Changed | Trigger for when an OBS Scene is Changed | event `obs` / `scene-changed` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion`, `obs.sceneName`, `obs.oldSceneName` | 0.2.0 |
| OBS Streaming Started | Trigger for when an OBS Streaming is Started | event `obs` / `streaming-started` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion` | 0.2.0 |
| OBS Streaming Stopped | Trigger for when an OBS Streaming is Stopped | event `obs` / `streaming-stopped` | Works (OBS WebSocket v5) | `obs.id`, `obs.name`, `obs.host`, `obs.studioVersion`, `obs.websocketVersion` | 0.2.0 |
| Vendor Event | A plugin in OBS sends a vendor event | event `obs` / `vendor-event` | OBS WebSocket | `obsVendorEvent.vendor`, `obsVendorEvent.event` | 0.2.4 |

## Meld Studio

Open Meld Studio on this PC. In Connections > Meld Studio, select Connect. Cuetra uses Meld's [documented WebChannel API](https://github.com/MeldStudio/streamdeck/blob/main/WebChannelAPI.md) on port 13376 and reconnects automatically. Steps under Meld Studio switch scenes, show or hide layers, mute audio tracks, and toggle recording and streaming. Use exact names from Meld Studio.

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | Trigger for when Meld Studio is Connected | event `meld` / `connected` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |
| Disconnected | Trigger for when Meld is Disconnected | event `meld` / `disconnected` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |
| Event | Trigger for various events in Meld Studio | event `meld` / `event` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host`, `meld.event` (what changed: `session`, `isRecording` or `isStreaming`), `meld.value` (its new value as JSON) | 0.2.5 |
| Recording Started | Trigger for when Meld begins recording | event `meld` / `recording-started` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |
| Recording Stopped | Trigger for when Meld stops recording | event `meld` / `recording-stopped` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |
| Scene Changed | Trigger for when the Scene is changed in Meld Studio | event `meld` / `scene-changed` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host`, `meldStudio.sceneName`, `meldStudio.oldSceneName` | 0.2.5 |
| Streaming Started | Trigger for when Meld begins streaming | event `meld` / `streaming-started` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |
| Streaming Stopped | Trigger for when Meld stops streaming | event `meld` / `streaming-stopped` | Meld WebChannel | `meldStudio.id`, `meldStudio.name`, `meldStudio.host` | 0.2.5 |

## Streamlabs Desktop

Open Streamlabs Desktop on this PC. In Connections > Streamlabs Desktop, enable automatic connection and select Save and apply. Cuetra uses the [documented local pipe](https://github.com/stream-labs/desktop/blob/master/docs/README.md) and reconnects automatically. Steps under Streamlabs Desktop switch scenes, show or hide sources, mute audio sources in the current scene, and start or stop recording and streaming. Use exact names from Streamlabs Desktop.

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Streamlabs Desktop Connected | Trigger for when Streamlabs Desktop is Connected | event `slobs` / `connected` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |
| Streamlabs Desktop Disconnected | Trigger for when Streamlabs Desktop is Disconnected | event `slobs` / `disconnected` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |
| Streamlabs Desktop Recording Started | Trigger for when a Streamlabs Desktop Recording is Started | event `slobs` / `recording-started` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |
| Streamlabs Desktop Recording Stopped | Trigger for when a Streamlabs Desktop Recording is Stopped | event `slobs` / `recording-stopped` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |
| Streamlabs Desktop Scene Changed | Trigger for when the Streamlabs Desktop Scene is Changed | event `slobs` / `scene-changed` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host`, `sd.sceneName` | 0.2.3 |
| Streamlabs Desktop Streaming Started | Trigger for when a Streamlabs Desktop Streaming is Started | event `slobs` / `streaming-started` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |
| Streamlabs Desktop Streaming Stopped | Trigger for when a Streamlabs Desktop Streaming is Stopped | event `slobs` / `streaming-stopped` | Works (local pipe) | `sd.id`, `sd.name`, `sd.host` | 0.2.3 |

## Integrations

### Crowdcontrol

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Coin Exchange | When a CrowdControl user exchanges for CrowdControl's Coin currency | event `crowdcontrol` / `coin-exchange` | Simulate only | `coinType`, `exchangeSource`, `anonymous`, `bonus` |  |
| Effect Failure | Trigger for a Crowd Control Effect Failure | event `crowdcontrol` / `effect-failure` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp` | 0.2.0 |
| Effect Request | Trigger for a Crowd Control Effect Request | event `crowdcontrol` / `effect-request` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp` | 0.2.0 |
| Effect Success | Trigger for a Crowd Control Effect Success | event `crowdcontrol` / `effect-success` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp` | 0.2.0 |
| Game Session End | Trigger for when a Crowd Control Game Session Ends | event `crowdcontrol` / `game-session-end` | Simulate only | `gameSessionId` | 0.2.0 |
| Game Session Start | Trigger for when a Crowd Control Game Session Starts | event `crowdcontrol` / `game-session-start` | Simulate only | `gameSessionId` | 0.2.0 |
| Timed Effect Ended | Trigger for when a Crowd Control Timed Effect is Ended | event `crowdcontrol` / `timed-effect-ended` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category[0]`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp`, `status`, `timeRemaining` | 0.2.0 |
| Timed Effect Started | Trigger for when a Crowd Control Timed Effect is Started | event `crowdcontrol` / `timed-effect-started` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category[0]`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp`, `status`, `timeRemaining` | 0.2.0 |
| Timed Effect Updated | Trigger for when a Crowd Control Timed Effect is Updated | event `crowdcontrol` / `timed-effect-update` | Simulate only | `requestID`, `effect.effectID`, `effect.type`, `effect.name`, `effect.duration`, `effect.note`, `effect.category[0]`, `effect.description`, `effect.price`, `effect.image`, `price`, `unitPrice`, `game.gameID`, `game.name`, `gamePack.gamePackID`, `gamePack.name`, `gamePack.platform`, `target.ccUID`, `target.name`, `target.profile`, `target.originID`, `target.image`, `requester.ccUID`, `requester.name`, `requester.profile`, `requester.originID`, `requester.image`, `timestamp`, `status`, `timeRemaining`; shared: TwitchUser | 0.2.0 |

### Donordrive

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Donation | Trigger for a DonorDrive Donation | event `donordrive` / `donation` | Simulate only | `donorName`, `donorAvatarUrl`, `donorIsAnonymous`, `recipientName`, `donorMessage`, `donorAmount`, `isTeam`, `isParticipant`, `profileName`, `profileTeamName`, `eventName`, `goal`, `donations`, `raised` | 0.1.5 |
| Incentive | Trigger for a DonorDrive Incentive | event `donordrive` / `incentive` | Simulate only | `donorName`, `donorAvatarUrl`, `donorIsAnonymous`, `recipientName`, `donorMessage`, `donorAmount`, `isTeam`, `isParticipant`, `profileName`, `profileTeamName`, `eventName`, `goal`, `raised`, `isIncentive`, `incentive.id`, `incentive.isActive`, `incentive.amount`, `incentive.description`, `incentive.image`, `incentive.quantity`, `incentive.quantityClaimed`, `incentive.links.donate`, `incentive.startDate`, `incentive.endDate` | 0.1.5 |
| Profile Updated | Trigger for when your DonorDrive Profile is Updated | event `donordrive` / `profile-updated` | Simulate only | `name`, `teamName`, `eventName`, `goal`, `donations`, `raised`, `isTeam`, `isParticipant` | 0.1.5 |

### Fourthwall

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Fourthwall Donation | Trigger for a FourthWall Donation | event `fourthwall` / `donation` | Simulate only | `fw.createdAt`, `fw.donationId`, `fw.shopId`, `fw.username`, `fw.email`, `fw.message`, `fw.amount`, `fw.currency`, `fw.status` | 0.2.3 |
| Gift Draw Ended | Trigger for a gift draw ending on Fourthwall | event `fourthwall` / `gift-draw-ended` | Simulate only | none | 0.2.4 |
| Gift Draw Started | Trigger for a gift draw starting on Fourthwall | event `fourthwall` / `gift-draw-started` | Simulate only | none | 0.2.4 |
| Gift Purchase | Trigger for a FourthWall Gift being purchased | event `fourthwall` / `gift-purchase` | Simulate only | `fw.createdAt`, `fw.Id`, `fw.shopId`, `fw.friendly`, `fw.email`, `fw.username`, `fw.statmessageus`, `fw.currency`, `fw.subtotal`, `fw.shipping`, `fw.tax`, `fw.donation`, `fw.discount`, `fw.total`, `fw.offer.id`, `fw.offer.name`, `fw.offer.slug`, `fw.offer.description`, `fw.offer.imageUrl`, `fw.gifts[0].status`, `fw.gifts[0].id`, `fw.gifts[0].orderId`, `fw.gifts[0].orderFriendlyId`, `fw.gifts[0].winner`, `fw.gifts[1].status`, `fw.gifts[1].id`, `fw.gifts[1].winner`, `fw.gifts[2].status`, `fw.gifts[2].id`, `fw.gifts[2].winner`, `fw.gifts[3].status`, `fw.gifts[3].id`, `fw.gifts[3].promotionId`, `fw.gifts[3].winner` | 0.2.3 |
| Newsletter Subscribed | Trigger for a user subscribing to your newsletter on Fourthwall | event `fourthwall` / `newsletter-subscribed` | Simulate only | `fw.isTest`, `fw.createdAt`, `fw.shopId`, `fw.email` | 0.2.4 |
| Order Placed | Trigger for a FourthWall Order being placed | event `fourthwall` / `order-placed` | Simulate only | `fw.createdAt`, `fw.updatedAt`, `fw.orderId`, `fw.shopId`, `fw.friendly`, `fw.checkoutId`, `fw.status`, `fw.email`, `fw.emailMarketingOptIn`, `fw.username`, `fw.statmessageus`, `fw.currency`, `fw.subtotal`, `fw.shipping`, `fw.tax`, `fw.donation`, `fw.discount`, `fw.total`, `fw.variants[#].id`, `fw.variants[#].name`, `fw.variants[#].sku`, `fw.variants[#].image`, `fw.variants[#].unitPrice`, `fw.variants[#].currencyCode`, `fw.variants[#].quantity`, `fw.variants[#].attributes.description`, `fw.variants[#].attributes.color`, `fw.variants[#].attributes.colorSwatch`, `fw.variants[#].attributes.size`, `fw.variants[#].stock`, `fw.source` | 0.2.3 |
| Order Updated | Trigger for a FourthWall Order being updated (eg. Shipped) | event `fourthwall` / `order-updated` | Simulate only | `fw.createdAt`, `fw.UpdatedAt`, `fw.orderId`, `fw.shopId`, `fw.friendly`, `fw.checkoutId`, `fw.status`, `fw.email`, `fw.emailMarketingOptIn`, `fw.username`, `fw.statmessageus`, `fw.currency`, `fw.subtotal`, `fw.shipping`, `fw.tax`, `fw.donation`, `fw.discount`, `fw.total`, `fw.variants[#].id`, `fw.variants[#].name`, `fw.variants[#].sku`, `fw.variants[#].image`, `fw.variants[#].unitPrice`, `fw.variants[#].currencyCode`, `fw.variants[#].quantity`, `fw.variants[#].attributes.description`, `fw.variants[#].attributes.color`, `fw.variants[#].attributes.colorSwatch`, `fw.variants[#].attributes.size`, `fw.variants[#].stock`, `fw.source`, `fw.update` | 0.2.3 |
| Product Created | Trigger for a FourthWall product being created | event `fourthwall` / `product-created` | Simulate only | `fw.createdAt`, `fw.updatedAt`, `fw.productId`, `fw.shopId`, `fw.name`, `fw.description`, `fw.slug`, `fw.state`, `fw.images[#]`, `fw.variants[#].id`, `fw.variants[#].name`, `fw.variants[#].sku`, `fw.variants[#].image`, `fw.variants[#].unitPrice`, `fw.variants[#].currencyCode`, `fw.variants[0].stockType`, `fw.variants[#].attributes.description`, `fw.variants[#].attributes.color`, `fw.variants[#].attributes.colorSwatch`, `fw.variants[#].attributes.size`, `fw.variants[#].attributes.weight`, `fw.variants[#].stock` | 0.2.3 |
| Product Updated | Trigger for a FourthWall product being updated | event `fourthwall` / `product-updated` | Simulate only | `fw.createdAt`, `fw.updatedAt`, `fw.productId`, `fw.shopId`, `fw.name`, `fw.description`, `fw.slug`, `fw.state`, `fw.images[#]`, `fw.variants[#].id`, `fw.variants[#].name`, `fw.variants[#].sku`, `fw.variants[#].image`, `fw.variants[#].unitPrice`, `fw.variants[#].currencyCode`, `fw.variants[0].stockType`, `fw.variants[#].attributes.description`, `fw.variants[#].attributes.color`, `fw.variants[#].attributes.colorSwatch`, `fw.variants[#].attributes.size`, `fw.variants[#].attributes.weight`, `fw.variants[#].stock` | 0.2.3 |
| Subscription Changed | Trigger for a FourthWall subscription being changed | event `fourthwall` / `subscription-changed` | Simulate only | `fw.createdAt`, `fw.id`, `fw.shopId`, `fw.nickname`, `fw.email`, `fw.amount`, `fw.currency`, `fw.interval`, `fw.type` | 0.2.3 |
| Subscription Expired | Trigger for a FourthWall subscription expiring | event `fourthwall` / `subscription-expired` | Simulate only | `fw.createdAt`, `fw.id`, `fw.shopId`, `fw.nickname`, `fw.email`, `fw.amount`, `fw.currency`, `fw.interval`, `fw.type` | 0.2.3 |
| Subscription Purchased | Trigger for a FourthWall subscription being purchased | event `fourthwall` / `subscription-purchased` | Simulate only | `fw.createdAt`, `fw.id`, `fw.shopId`, `fw.nickname`, `fw.email`, `fw.amount`, `fw.currency`, `fw.interval`, `fw.type` | 0.2.3 |
| Thank You Sent | Trigger for a Fourthwall Thank You Sent | event `fourthwall` / `thank-you-sent` | Simulate only | `fw.isTest`, `fw.id`, `fw.shopId`, `fw.mediaUrl`, `fw.username`, `fw.email`, `fw.message`, `fw.type` | 0.2.4 |

### Hyperateio

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | When the HypeRate.io integration has connected | event `hyperateio` / `connected` | Simulate only | none | 0.2.5 |
| Disconnected | When the HypeRate.io integration has disconnected | event `hyperateio` / `disconnected` | Simulate only | none | 0.2.5 |
| Heart Rate Pulse | Trigger for a HypeRate Heart Rate Pulse | event `hyperateio` / `heart-rate-pulse` | Simulate only | `heartRate` | 0.1.5 |
| Twitch Clip Created | Trigger for a HypeRate creating a Twitch Clip | event `hyperateio` / `twitch-clip-created` | Simulate only | `clipUrl` | 0.2.4 |

### Ko fi

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Commission | Trigger for a Ko-Fi commission | event `ko-fi` / `commission` | Simulate only | `messageId`, `timestamp`, `from`, `isPublic`, `message`, `amount`, `currency` | 0.1.8 |
| Donation | Trigger for a Ko-Fi Donation | event `ko-fi` / `donation` | Simulate only | `messageId`, `timestamp`, `from`, `isPublic`, `message`, `amount`, `currency` | 0.1.8 |
| Resubscription | Trigger for a Ko-Fi Resubscription | event `ko-fi` / `resubscription` | Simulate only | `messageId`, `timestamp`, `from`, `isPublic`, `message`, `amount`, `currency`, `tier` | 0.1.8 |
| Shop Order | Trigger for a Ko-Fi Shop Order | event `ko-fi` / `shop-order` | Simulate only | `messageId`, `timestamp`, `from`, `isPublic`, `message`, `amount`, `currency`, `itemCount`, `item#` | 0.1.8 |
| Subscription | Trigger for a Ko-Fi Subscription | event `ko-fi` / `subscription` | Simulate only | `messageId`, `timestamp`, `from`, `isPublic`, `message`, `amount`, `currency`, `tier` | 0.1.8 |

### Pallygg

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Campaign Tip | Trigger for when a tip has been received | event `pallygg` / `campaign-tip` | Simulate only | `tipId`, `tipDisplayName`, `tipNetAmount`, `tipNetAmountInCents`, `tipNetAmountFormatted`, `tipMessage`, `tipGrossAmount`, `tipGrossAmountInCents`, `tipGrossAmountFormatted`, `tipProccessingFee`, `tipProccessingFeeInCents`, `tipProccessingFeeFormatted`, `createdAt`, `campaignId`, `campaignTitle`, `campaignSlug`, `campaignUrl` | 0.2.4 |
| Connected | Trigger for when the Pally.gg integration has connected | event `pallygg` / `connected` | Simulate only | none | 0.2.4 |
| Disconnected | Trigger for when the Pally.gg integration has been disconnected | event `pallygg` / `disconnected` | Simulate only | none | 0.2.4 |

### Patreon

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Follow Created | This event triggers when you get a follow in Patreon. | event `patreon` / `follow-created` | Simulate only | `entitledTiers[#].Attributes.title`, `entitledTiers[#].Attributes.description`, `entitledTiers[#].Attributes.amount_cents`, `entitledTiers[#].Attributes.created_at`, `entitledTiers[#].Attributes.discord_role_ids`, `entitledTiers[#].Attributes.edited_at`, `entitledTiers[#].Attributes.image_url`, `entitledTiers[#].Attributes.patron_count`, `entitledTiers[#].Attributes.post_count`, `entitledTiers[#].Attributes.published`, `entitledTiers[#].Attributes.published_at`, `entitledTiers[#].Attributes.remaining`, `entitledTiers[#].Attributes.requires_shipping`, `entitledTiers[#].Attributes.unpublished_at`, `entitledTiers[#].Attributes.url`, `entitledTiers[#].Attributes.user_limit`, `entitledTiers[#].id`, `entitledTiers[#].type`; shared: PatreonEventId, PatreonUser, PatreonUserAttributes, PatreonMemberAttributes |  |
| Follow Deleted | This event triggers when a follow gets deleted in Patreon. | event `patreon` / `follow-deleted` | Simulate only | `entitledTiers[#].Attributes.title`, `entitledTiers[#].Attributes.description`, `entitledTiers[#].Attributes.amount_cents`, `entitledTiers[#].Attributes.created_at`, `entitledTiers[#].Attributes.discord_role_ids`, `entitledTiers[#].Attributes.edited_at`, `entitledTiers[#].Attributes.image_url`, `entitledTiers[#].Attributes.patron_count`, `entitledTiers[#].Attributes.post_count`, `entitledTiers[#].Attributes.published`, `entitledTiers[#].Attributes.published_at`, `entitledTiers[#].Attributes.remaining`, `entitledTiers[#].Attributes.requires_shipping`, `entitledTiers[#].Attributes.unpublished_at`, `entitledTiers[#].Attributes.url`, `entitledTiers[#].Attributes.user_limit`, `entitledTiers[#].id`, `entitledTiers[#].type`; shared: PatreonEventId, PatreonUser, PatreonUserAttributes, PatreonMemberAttributes |  |
| Pledge Created | This event triggers when a pledge is created in Patreon. | event `patreon` / `pledge-created` | Simulate only | `entitledTiers[#].Attributes.title`, `entitledTiers[#].Attributes.description`, `entitledTiers[#].Attributes.amount_cents`, `entitledTiers[#].Attributes.created_at`, `entitledTiers[#].Attributes.discord_role_ids`, `entitledTiers[#].Attributes.edited_at`, `entitledTiers[#].Attributes.image_url`, `entitledTiers[#].Attributes.patron_count`, `entitledTiers[#].Attributes.post_count`, `entitledTiers[#].Attributes.published`, `entitledTiers[#].Attributes.published_at`, `entitledTiers[#].Attributes.remaining`, `entitledTiers[#].Attributes.requires_shipping`, `entitledTiers[#].Attributes.unpublished_at`, `entitledTiers[#].Attributes.url`, `entitledTiers[#].Attributes.user_limit`, `entitledTiers[#].id`, `entitledTiers[#].type`; shared: PatreonEventId, PatreonUser, PatreonUserAttributes, PatreonMemberAttributes |  |
| Pledge Deleted | This event triggers when a pledge is deleted in Patreon. | event `patreon` / `pledge-deleted` | Simulate only | `entitledTiers[#].Attributes.title`, `entitledTiers[#].Attributes.description`, `entitledTiers[#].Attributes.amount_cents`, `entitledTiers[#].Attributes.created_at`, `entitledTiers[#].Attributes.discord_role_ids`, `entitledTiers[#].Attributes.edited_at`, `entitledTiers[#].Attributes.image_url`, `entitledTiers[#].Attributes.patron_count`, `entitledTiers[#].Attributes.post_count`, `entitledTiers[#].Attributes.published`, `entitledTiers[#].Attributes.published_at`, `entitledTiers[#].Attributes.remaining`, `entitledTiers[#].Attributes.requires_shipping`, `entitledTiers[#].Attributes.unpublished_at`, `entitledTiers[#].Attributes.url`, `entitledTiers[#].Attributes.user_limit`, `entitledTiers[#].id`, `entitledTiers[#].type`; shared: PatreonEventId, PatreonUser, PatreonUserAttributes, PatreonMemberAttributes |  |
| Pledge Updated | This event triggers when a pledge is updated in Patreon. | event `patreon` / `pledge-updated` | Simulate only | `entitledTiers[#].Attributes.patron_count`, `entitledTiers[#].Attributes.post_count`, `entitledTiers[#].Attributes.published`, `entitledTiers[#].Attributes.published_at`, `entitledTiers[#].Attributes.remaining`, `entitledTiers[#].Attributes.requires_shipping`, `entitledTiers[#].Attributes.unpublished_at`, `entitledTiers[#].Attributes.url`, `entitledTiers[#].Attributes.user_limit`, `entitledTiers[#].id`, `entitledTiers[#].type`, `entitledTiers[#].updatedToTier`; shared: PatreonEventId, PatreonUser, PatreonUserAttributes, PatreonMemberAttributes |  |

### Pulsoid

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Heart Rate Pulse | Trigger for a Pulsoid Heart Rate Pulse | event `pulsoid` / `heart-rate-pulse` | Simulate only | `measuredAt`, `heartRate` | 0.1.5 |

### Shopify

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Order Created | Trigger for when a Shopify Order is Created | event `shopify` / `Order-Created` | Simulate only | `shopify.created_at`, `shopify.event`, `shopify.id`, `shopify.email`, `shopify.closed_at`, `shopify.updated_at`, `shopify.number`, `shopify.note`, `shopify.total_price`, `shopify.subtotal_price`, `shopify.currency`, `shopify.financial_status`, `shopify.confirmed`, `shopify.total_discounts`, `shopify.total_line_items_price`, `shopify.buyer_accepts_marketing`, `shopify.name`, `shopify.referring_site`, `shopify.landing_site`, `shopify.total_price_usd`, `shopify.order_number`, `shopify.line_items[#].id`, `shopify.line_items[#].variant_id`, `shopify.line_items[#].title`, `shopify.line_items[#].quantity`, `shopify.line_items[#].sku`, `shopify.line_items[#].variant_title`, `shopify.line_items[#].vendor`, `shopify.line_items[#].fulfillment_service`, `shopify.line_items[#].product_id`, `shopify.line_items[#].requires_shipping`, `shopify.line_items[#].taxable`, `shopify.line_items[#].gift_card`, `shopify.line_items[#].name`, `shopify.line_items[#].variant_inventory_management`, `shopify.line_items[#].product_exists`, `shopify.line_items[#].fulfillable_quantity`, `shopify.line_items[#].grams`, `shopify.line_items[#].price`, `shopify.line_items[#].total_discount`, `shopify.line_items[#].fulfillment_status`, `shopify.line_items[#].price_set.shop_money.amount`, `shopify.line_items[#].price_set.shop_money.currency_code`, `shopify.line_items[#].price_set.presentment_money.amount`, `shopify.line_items[#].price_set.presentment_money.currency_code`, `shopify.line_items[#].total_discount_set.shop_money.amount`, `shopify.line_items[#].total_discount_set.shop_money.currency_code`, `shopify.line_items[#].total_discount_set.presentment_money.amount`, `shopify.line_items[#].total_discount_set.presentment_money.currency_code`, `shopify.line_items[#].admin_graphql_api_id`, `_json` | 0.1.14 |
| Order Paid | Trigger for when a Shopify Order is Paid | event `shopify` / `Order-Paid` | Simulate only | `shopify.created_at`, `shopify.event`, `shopify.id`, `shopify.email`, `shopify.closed_at`, `shopify.updated_at`, `shopify.number`, `shopify.note`, `shopify.total_price`, `shopify.subtotal_price`, `shopify.currency`, `shopify.financial_status`, `shopify.confirmed`, `shopify.total_discounts`, `shopify.total_line_items_price`, `shopify.buyer_accepts_marketing`, `shopify.name`, `shopify.referring_site`, `shopify.landing_site`, `shopify.total_price_usd`, `shopify.order_number`, `shopify.line_items[#].id`, `shopify.line_items[#].variant_id`, `shopify.line_items[#].title`, `shopify.line_items[#].quantity`, `shopify.line_items[#].sku`, `shopify.line_items[#].variant_title`, `shopify.line_items[#].vendor`, `shopify.line_items[#].fulfillment_service`, `shopify.line_items[#].product_id`, `shopify.line_items[#].requires_shipping`, `shopify.line_items[#].taxable`, `shopify.line_items[#].gift_card`, `shopify.line_items[#].name`, `shopify.line_items[#].variant_inventory_management`, `shopify.line_items[#].product_exists`, `shopify.line_items[#].fulfillable_quantity`, `shopify.line_items[#].grams`, `shopify.line_items[#].price`, `shopify.line_items[#].total_discount`, `shopify.line_items[#].fulfillment_status`, `shopify.line_items[#].price_set.shop_money.amount`, `shopify.line_items[#].price_set.shop_money.currency_code`, `shopify.line_items[#].price_set.presentment_money.amount`, `shopify.line_items[#].price_set.presentment_money.currency_code`, `shopify.line_items[#].total_discount_set.shop_money.amount`, `shopify.line_items[#].total_discount_set.shop_money.currency_code`, `shopify.line_items[#].total_discount_set.presentment_money.amount`, `shopify.line_items[#].total_discount_set.presentment_money.currency_code`, `shopify.line_items[#].admin_graphql_api_id`, `_json` | 0.1.14 |

### Speakerbot

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| connected | Triggers when Speaker.bot successfully connects to Streamer.bot | event `speakerbot` / `connected` | Simulate only | none | 0.2.5 |
| disconnected | Triggers when Speaker.bot disconnects from Streamer.bot for any reason | event `speakerbot` / `disconnected` | Simulate only | none | 0.2.5 |

### Streamelements

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | Trigger for when StreamElements is Connected | event `streamelements` / `connected` | Works (StreamElements WebSocket) | none | 0.2.1 |
| Disconnected | Trigger for when StreamElements is Disconnected | event `streamelements` / `disconnected` | Works (StreamElements WebSocket) | none | 0.2.1 |
| Merch | Trigger for when a Merch item is bought in StreamElements | event `streamelements` / `merch` | Simulate only | `merchUsername`, `merchAvatar`, `merchAmount`, `merchCurrency`, `merchMessage`, `merchQuantity`, `merchItems`, `merchItem#.name`, `merchItem#.price`, `merchItem#.quantity` | 0.2.1 |
| Tip | Trigger for a StreamElements Tip | event `streamelements` / `tip` | Works (StreamElements WebSocket) | `tipUsername`, `tipAvatar`, `tipAmount`, `tipCurrency`, `tipMessage` | 0.2.1 |

### Streamerbot remote

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Remote Instance Connected | Triggers when a remote Streamer.bot instance connects | event `streamerbot-remote` / `remote-instance-connected` | Simulate only | `instanceId`, `instanceName`, `instanceVersion`, `instanceOs` | 0.2.4 |
| Remote Instance Disconnected | Triggers when a remote Streamer.bot instance disconnects | event `streamerbot-remote` / `remote-instance-disconnected` | Simulate only | `instanceId`, `instanceName`, `instanceVersion`, `instanceOs` | 0.2.4 |
| Remote Instance Trigger | Triggers when a remote Streamer.bot instance trigger gets sent | event `streamerbot-remote` / `remote-instance-trigger` | Simulate only | `instanceId`, `instanceName`, `instanceVersion`, `instanceOs` | 0.2.4 |

### Streamlabs

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Charity Donation | Trigger for when a charity donation occurs through Streamlabs | event `streamlabs` / `charity-donation` | Simulate only | `charityDonationFrom`, `charityDonationAmount`, `charityDonationCurrency`, `charityDonationFormattedAmount`, `charityDonationMessage`, `charityDonationGif`, `charityDonationIconClassName`, `charityDonationCreatedAt` | 0.2.3 |
| Connected | Trigger for when Streamlabs is Connected | event `streamlabs` / `connected` | Works (Streamlabs Socket API) | none | 0.2.1 |
| Disconnected | Trigger for when Streamlabs is Disconnected | event `streamlabs` / `disconnected` | Works (Streamlabs Socket API) | none | 0.2.1 |
| Donation | Trigger for a Streamlabs Donation | event `streamlabs` / `donation` | Works (Streamlabs Socket API) | `donationFrom`, `donationAmount`, `donationCurrency`, `donationFormattedAmount`, `donationMessage` |  |
| Merchandise | Trigger for when a Merchandise item is bought in Streamlabs | event `streamlabs` / `merchandise` | Simulate only | `merchandiseFrom`, `merchandiseMessage`, `merchandiseProduct`, `merchandiseImageUrl`, `merchandiseImageEscaped` |  |

### Streamloots

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Card Redeemed | Trigger for when a card is redeemed in StreamLoots | event `streamloots` / `card-redeemed` | Simulate only | none | 1.0.5 |
| Pack Gifted | Trigger for when a pack is gifted in StreamLoots | event `streamloots` / `pack-gifted` | Simulate only | none | 1.0.5 |
| Pack Purchased | Trigger for when a pack is purchased in StreamLoots | event `streamloots` / `pack-purchased` | Simulate only | none | 1.0.5 |

### Throne

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Contribution Purchased | Triggered when a contribution is purchased through the Throne integration | event `throne` / `contribution-purchased` | Simulate only | `throne.gifterLogin`, `throne.amount`, `throne.creatorId`, `throne.creatorLogin`, `throne.message`, `throne.itemName`, `throne.itemThumbnailUrl`, `throne.currency`, `throne.createdAt` | 1.0.5 |
| Gift Crowdfunded | Triggered when a gift is crowdfunded through the Throne integration | event `throne` / `gift-crowdfunded` | Simulate only | none | 1.0.5 |
| Gift Purchased | Triggered when a gift is purchased through the Throne integration | event `throne` / `gift-purchased` | Simulate only | `throne.gifterLogin`, `throne.isSurpriseGift`, `throne.price`, `throne.creatorId`, `throne.creatorLogin`, `throne.message`, `throne.itemName`, `throne.itemThumbnailUrl`, `throne.currency`, `throne.createdAt` | 1.0.5 |

### Tipeeestream

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Donation | Trigger for a TipeeeStream Donation | event `tipeeestream` / `donation` | Simulate only | `tipeeStreamId`, `timestamp`, `username`, `avatar`, `amount`, `fees`, `currency`, `message` | 0.1.8 |

### Tits

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | Trigger for when both the Websocket and Events connections have been made | event `tits` / `connections.connected` | Simulate only | none | 0.2.3 |
| Events Connected | Trigger for when the Events has been connected | event `tits` / `connections.events-connected` | Simulate only | none | 0.2.3 |
| Events Disconnected | Trigger for when the Events has been disconnected | event `tits` / `connections.events-disconnected` | Simulate only | none | 0.2.3 |
| Item Hit | Trigger for when your character is hit by an item in T.I.T.S. | event `tits` / `item-hit` | Simulate only | `itemId`, `itemName`, `triggerId`, `triggerName`, `strength`, `direction.x`, `direction.y`, `direction.z` | 0.2.3 |
| Trigger Activated | Trigger for when a trigger is activated in Throwing System | event `tits` / `trigger-activated` | Simulate only | `triggerId` | 0.2.4 |
| Trigger Ended | Trigger for when a trigger has ended in Throwing System | event `tits` / `trigger-ended` | Simulate only | `triggerId` | 0.2.4 |
| Websocket Connected | Trigger for when the Websocket has been connected | event `tits` / `connections.websocket-connected` | Simulate only | none | 0.2.3 |
| Websocket Disconnected | Trigger for when the Websocket has been disconnected | event `tits` / `connections.websocket-disconnected` | Simulate only | none | 0.2.3 |

### Treatstream

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Treat | Trigger for a TreatStream Treat | event `treatstream` / `Treat` | Simulate only | `username`, `timestamp`, `type`, `message` | 0.1.8 |

### Voicemod

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | Triggers when StreamerBot connects to VoiceMod | event `voicemod` / `connected` | Simulate only | none | 0.2.4 |
| Connected | Triggers when StreamerBot disconnects from VoiceMod | event `voicemod` / `disconnected` | Simulate only | none | 0.2.4 |
| Soundboard Changed | Triggers whenever a voice has been loaded. | event `voicemod` / `voice-loaded` | Simulate only | `voice.id`, `voice.name` | 0.2.4 |
| Soundboard Changed | Triggers whenever the Soundboard has been changed | event `voicemod` / `soundboard-changed` | Simulate only | `soundboard.id`, `soundboard.name` | 0.2.4 |

### Vtube studio

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Background Changed | This event triggers when the background is changed in VTube Studio. | event `vtube-studio` / `background-changed` | Simulate only | `backgroundName` |  |
| Connected | Triggers when VStudio Studio connects to Streamer.bot | event `vtube-studio` / `connected` | Simulate only | none |  |
| Disconnected | Triggers when VStudio Studio disconnects from Streamer.bot | event `vtube-studio` / `disconnected` | Simulate only | none |  |
| Hotkey Triggered | Triggers every time a hotkey is triggered manually by the user (keyboard/hand-gesture) or via the hotkey-trigger-API | event `vtube-studio` / `hotkey-triggered` | Simulate only | `hotkeyId`, `hotkeyName`, `hotkeyAction`, `hotkeyFile`, `hotkeyTriggeredByAPI`, `isLive2DItem`; shared: VTubeModel |  |
| Item Event | Triggers every time certain actions are done with/by an item | event `vtube-studio` / `item-event` | Simulate only | `itemEventType`, `itemInstanceId`, `itemFileName`, `position.x`, `position.y` | 0.2.3 |
| Model Animations | Triggers when a VStudio Model performs an animation | event `vtube-studio` / `model-animation` | Simulate only | `animationEventType`, `animationEventTime`, `animationEventData`, `animationName`, `animationLength`, `isIdleAnimation`, `isLive2DItem`; shared: VTubeModel |  |
| Model Clicked | Triggers every time the model is clicked. Depending on the config, it also triggers when you click anywhere in the VTS window even if the click wasn't on the model. | event `vtube-studio` / `model-clicked` | Simulate only | `modelLoaded`, `modelWasClicked`, `mouseButtonId`, `clickPosition.X`, `clickPosition.Y`, `windowSize.X`, `windowSize.Y`, `clickedArtMeshCount`; shared: VTubeModel | 0.2.4 |
| Model Configuration Changed | Triggers when the user manually changes the settings/config of the currently loaded VTube Studio model | event `vtube-studio` / `model-configuration-changed` | Simulate only | `hotkeyConfigChanged`; shared: VTubeModel |  |
| Model Loaded | This event triggers when a model is loaded in VTube Studio. | event `vtube-studio` / `model-loaded` | Simulate only | `modelLoaded`; shared: VTubeModel |  |
| Model Unloaded | This event triggers when a model is unloaded in VTube Studio. | event `vtube-studio` / `model-unloaded` | Simulate only | `modelLoaded`; shared: VTubeModel |  |
| Tracking Status Changed | Triggers every time the face tracker finds/loses the face or hands | event `vtube-studio` / `tracking-status-changed` | Simulate only | `faceFound`, `leftHandFound`, `rightHandFound` |  |

## Elgato

### Camera hub

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| AR Lens Changed | When the selected `AR Lens` is changed for EpocCam | event `elgato` / `camera-hub.webcam.ar-lens-changed` | Simulate only | `arLens`, `arLensIndex`, `oldARLens`, `oldARLensIndex`, `success` |  |
| Anti Flicker Changed | When the `Anti Flicker` setting of the selected Webcam is enabled or disabled | event `elgato` / `camera-hub.webcam.anti-flicker-changed` | Simulate only | none |  |
| Auto Exposure Disabled | When the `Auto Exposure` of the selected Webcam is disabled | event `elgato` / `camera-hub.webcam.auto-exposure-disabled` | Simulate only | `autoExposure` |  |
| Auto Exposure Enabled | When the `Auto Exposure` of the selected Webcam is enabled | event `elgato` / `camera-hub.webcam.auto-exposure-enabled` | Simulate only | `autoExposure` |  |
| Auto Focus Disabled | When the `Auto Focus` of the selected Webcam is disabled | event `elgato` / `camera-hub.webcam.auto-focus-disabled` | Simulate only | `autoFocus` |  |
| Auto Focus Enabled | When the `Auto Focus` of the selected Webcam is enabled | event `elgato` / `camera-hub.webcam.auto-focus-enabled` | Simulate only | `autoFocus` |  |
| Auto Scroll Chapter Disabled | When the auto scroll for chapters is disabled | event `elgato` / `camera-hub.prompter.auto-scroll-chapter-disabled` | Simulate only | none |  |
| Auto Scroll Chapter Enabled | When the auto scroll for chapters is enabled | event `elgato` / `camera-hub.prompter.auto-scroll-chapter-enabled` | Simulate only | none |  |
| Auto Scroll Disabled | When the auto scroll is disabled | event `elgato` / `camera-hub.prompter.auto-scroll-disabled` | Simulate only | none |  |
| Auto Scroll Enabled | When the autoscroll is enabled | event `elgato` / `camera-hub.prompter.auto-scroll-enabled` | Simulate only | none |  |
| Auto White Balance Disabled | When the `Auto White Balance` of the selected Webcam is disabled | event `elgato` / `camera-hub.webcam.auto-white-balance-disabled` | Simulate only | `autoWhiteBalance` |  |
| Auto White Balance Enabled | When the `Auto White Balance` of the selected Webcam is enabled | event `elgato` / `camera-hub.webcam.auto-white-balance-enabled` | Simulate only | `autoWhiteBalance` |  |
| Background Color Changed | When the background colour displayed on the Elgato Prompter is changed | event `elgato` / `camera-hub.prompter.background-color-changed` | Simulate only | `color.a`, `color.r`, `color.g`, `color.b`, `colorHtml`, `oldColor.a`, `oldColor.r`, `oldColor.g`, `oldColor.b`, `oldColorHtml` |  |
| Bitrate Changed | When the selected `Bitrate` changed for EpocCam | event `elgato` / `camera-hub.webcam.bitrate-changed` | Simulate only | `bitrate`, `bitrateIndex`, `oldBitrate`, `oldBitrateIndex`, `success` |  |
| Brightness Changed | When the `Brightness` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.brightness-changed` | Simulate only | `brightness`, `oldBrightness` |  |
| Brightness Changed | When the brightness of the Elgato Prompter's display is changed | event `elgato` / `camera-hub.prompter.brightness-changed` | Simulate only | `brightness`, `oldBrightness` |  |
| Channels Changed | When the Twitch channels are added or removed to the Chat mode of the Elgato Prompter | event `elgato` / `camera-hub.prompter.channels-changed` | Simulate only | none |  |
| Connected | When an Elgato Prompter has been connected | event `elgato` / `camera-hub.prompter.connected` | Simulate only | `deviceId`, `friendlyName` |  |
| Connected | When the CameraHub integration has connected | event `elgato` / `camera-hub.connected` | Simulate only | none |  |
| Contrast Changed | When the `Contrast` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.contrast-changed` | Simulate only | `contrast`, `oldContrast` |  |
| Contrast Changed | When the contrast of the Elgato Prompter's display is changed | event `elgato` / `camera-hub.prompter.contrast-changed` | Simulate only | `contrast`, `oldContrast` |  |
| Crosshair Color Changed | When color of the crosshair is changed | event `elgato` / `camera-hub.prompter.crosshair-color-changed` | Simulate only | `color.a`, `color.r`, `color.g`, `color.b`, `colorHtml`, `oldColor.a`, `oldColor.r`, `oldColor.g`, `oldColor.b`, `oldColorHtml` |  |
| Crosshair Disabled | When the crosshair is disabled | event `elgato` / `camera-hub.prompter.crosshair-disabled` | Simulate only | none |  |
| Crosshair Enabled | When the crosshair is enabled | event `elgato` / `camera-hub.prompter.crosshair-enabled` | Simulate only | none |  |
| Crosshair Image Changed | When the image used for the crosshair is changed | event `elgato` / `camera-hub.prompter.crosshair-image-changed` | Simulate only | `crosshairImageName`, `crosshairImageFile`, `crosshairImageIndex`, `oldCrosshairImageName`, `oldCrosshairImageFile`, `oldCrosshairImageIndex` |  |
| Device Orientation Changed | Whan the `Mirror` and/or `Flip` effect on the selected Webcam has been enabled or disabled | event `elgato` / `camera-hub.webcam.device-orientation-changed` | Simulate only | `flipped`, `mirrored` |  |
| Disconnected | When an Elgato Prompter has been disconnected | event `elgato` / `camera-hub.prompter.disconnected` | Simulate only | none |  |
| Disconnected | When the CameraHub integration has been disconnected | event `elgato` / `camera-hub.disconnected` | Simulate only | none |  |
| Exposure Auto Lock Disabled | Whan `Automatic Exposure` has been unlocked | event `elgato` / `camera-hub.webcam.exposure-auto-lock-disabled` | Simulate only | `locked` |  |
| Exposure Auto Lock Enabled | Whan `Automatic Exposure` has been locked | event `elgato` / `camera-hub.webcam.exposure-auto-lock-enabled` | Simulate only | `locked` |  |
| Flash Disabled | When the `Flash` of the selected Epoccam based Webcam is disabled | event `elgato` / `camera-hub.webcam.flash-disabled` | Simulate only | `flashEnabled` |  |
| Flash Enabled | When the `Flash` of the selected Epoccam based Webcam is enabled | event `elgato` / `camera-hub.webcam.flash-enabled` | Simulate only | `flashEnabled` |  |
| Flipped | When the `Flip` effect on the selected Webcam has been enabled or disabled | event `elgato` / `camera-hub.webcam.flipped` | Simulate only | `flipped` |  |
| Focus Changed | When the Fo`cus value of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.focus-changed` | Simulate only | `focus`, `oldFocus` |  |
| Font Changed | When the font used has been changed | event `elgato` / `camera-hub.prompter.font-changed` | Simulate only | `fontName`, `oldFontName` |  |
| Font Color Changed | When the color of the font has changed | event `elgato` / `camera-hub.prompter.font-color-changed` | Simulate only | `color.a`, `color.r`, `color.g`, `color.b`, `colorHtml`, `oldColor.a`, `oldColor.r`, `oldColor.g`, `oldColor.b`, `oldColorHtml` |  |
| Font Size Changed | When the size of the font has changed | event `elgato` / `camera-hub.prompter.font-size-changed` | Simulate only | `fontSize`, `oldFontSize` |  |
| Horizontal Margin Changed | When the horizontal margin of the display contents has changed | event `elgato` / `camera-hub.prompter.horizontal-margin-changed` | Simulate only | `horizontalMargin`, `oldHorizontalMargin` |  |
| ISO Changed | When the `ISO` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.iso-changed` | Simulate only | `iso`, `oldIso` |  |
| Lens Changed | When the selected `Lens` changed for EpocCam | event `elgato` / `camera-hub.webcam.lens-changed` | Simulate only | `lens`, `lensIndex`, `lens`, `lensIndex` |  |
| Line Spacing Changed | When the line spacing of the text displayed has changed | event `elgato` / `camera-hub.prompter.line-spacing-changed` | Simulate only | `lineSpacing`, `oldLineSpacing` |  |
| Live ISO Changed | When the `ISO` of the selected Webcam is changed when `Automatic Exposure` is enabled | event `elgato` / `camera-hub.webcam.live-iso-changed` | Simulate only | `iso`, `oldIso` |  |
| Live Shutter Speed Changed | When the `Shutter Speed` of the selected Webcam is changed when `Automatic Exposure` is enabled | event `elgato` / `camera-hub.webcam.live-shutter-speed-changed` | Simulate only | `shutterSpeed`, `oldShutterSpeed` |  |
| Live White Balance Changed | When the `White Balance` of the selected Webcam is changed when `Automatic Exposure` is enabled | event `elgato` / `camera-hub.webcam.live-white-balance-changed` | Simulate only | `whiteBalance`, `oldWhiteBalance` |  |
| Live White Balance Tint Changed | When the `White Balance Tint` value of the selected Webcam is changed when `Automatic Exposure` is enabled | event `elgato` / `camera-hub.webcam.live-white-balance-tint-changed` | Simulate only | `whiteBalanceTint`, `oldWhiteBalanceTint` |  |
| Mirrored | Whan the `Mirror` effect on the selected Webcam has been enabled | event `elgato` / `camera-hub.webcam.mirrored` | Simulate only | `mirrored` |  |
| Mode Changed | When the mode of the Elgato Prompter has changed | event `elgato` / `camera-hub.prompter.mode-changed` | Simulate only | `mode`, `modeString`, `oldMode` |  |
| Noise Reduction Disabled | When the `Noise Reduction` setting of the selected Webcam is disabled | event `elgato` / `camera-hub.webcam.noise-reduction-disabled` | Simulate only | `noiseReduction` |  |
| Noise Reduction Enabled | When the `Noise Reduction` setting of the selected Webcam is enabled | event `elgato` / `camera-hub.webcam.noise-reduction-enabled` | Simulate only | `noiseReduction` |  |
| Opacity Changed | When the opacity value of the Elgato Prompter is changed | event `elgato` / `camera-hub.prompter.opacity-changed` | Simulate only | `opacity`, `opacity` |  |
| Overscan Changed | When the `Overscan` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.overscan-changed` | Simulate only | `overscan`, `oldOverscan` |  |
| Pan Changed | When the `Pan` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.pan-changed` | Simulate only | `pan`, `oldPan` |  |
| Saturation Changed | When the `Saturation` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.saturation-changed` | Simulate only | `brightness`, `oldBrightness` |  |
| Scroll Speed Changed | When the scrolling speed has been changed | event `elgato` / `camera-hub.prompter.scroll-speed-changed` | Simulate only | `speed`, `oldSpeed` |  |
| Selected Channel Changed | When the selected Twitch channel ahs changed | event `elgato` / `camera-hub.prompter.selected-channel-changed` | Simulate only | `channelId`, `channelName` |  |
| Selected Chapter Changed | When the selected chapter has changed | event `elgato` / `camera-hub.prompter.selected-chapter-changed` | Simulate only | `selectedChapter`, `chapterCount` |  |
| Selected Script Changed | When the selected script has changed | event `elgato` / `camera-hub.prompter.selected-script-changed` | Simulate only | `uniqueId`, `scriptName` |  |
| Selected Webcam Changed | The Selected Webcam has changed in Elgato CameraHub | event `elgato` / `camera-hub.webcam.selected-webcam-changed` | Simulate only | `deviceId`, `deviceName` |  |
| Sharpness Changed | When the `Sharpness` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.sharpness-changed` | Simulate only | `sharpness`, `oldSharpness` |  |
| Shutter Speed Changed | When the `Shutter Speed` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.shutter-speed-changed` | Simulate only | `shutterSpeed`, `oldShutterSpeed` |  |
| Snapshot Taken | Whan a snapshot is taken within Elgato CameraHub | event `elgato` / `camera-hub.webcam.snapshot-taken` | Simulate only | none |  |
| Tilt Changed | When the `Tilt` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.tilt-changed` | Simulate only | `tilt`, `oldTilt` |  |
| Vertical Margin Changed | When the vertical margin of the display contents has changed | event `elgato` / `camera-hub.prompter.vertical-margin-changed` | Simulate only | `verticalMargin`, `oldVerticalMargin` |  |
| Webcam Activated | Whan a Webcam is ready for use in Elgato CameraHub | event `elgato` / `camera-hub.webcam.activated` | Simulate only | `deviceId`, `deviceName`, `deviceInUse` |  |
| Webcam Deactivated | Whan a Webcam is no longer ready for use in Elgato CameraHub | event `elgato` / `camera-hub.webcam.deactivated` | Simulate only | `deviceId`, `deviceName`, `deviceInUse` |  |
| White Balance Changed | When the `White Balance` of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.white-balance-changed` | Simulate only | `whiteBalance`, `oldWhiteBalance` |  |
| White Balance Tint Changed | When the `White Balance Tint` value of the selected Webcam is changed | event `elgato` / `camera-hub.webcam.white-balance-tint-changed` | Simulate only | `whiteBalanceTint`, `oldWhiteBalanceTint` |  |
| Zoom Changed | Whan the zoom value for the selected Webcam has changed | event `elgato` / `camera-hub.webcam.zoom-changed` | Simulate only | `zoomValue`, `zoomPercent`, `oldZoomValue`, `oldZoomPercent`, `maximumZoom` |  |

### Control center

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Brightness Changed | Triggers when the brightness has changed in Elgato Control Center | event `elgato` / `control-center.brightness-changed` | Simulate only | none | 1.1.0 |
| Device Added | Triggers when a new device is added to Elgato Control Center | event `elgato` / `control-center.device-added` | Simulate only | none | 1.1.0 |
| Device Configuration Changed | Triggers when the configuration of a device in Elgato Control Center has changed | event `elgato` / `control-center.device-configuration-changed` | Simulate only | none | 1.1.0 |
| Device Power State Changed | Triggers when the power state of a device in Elgato Control Center has changed | event `elgato` / `control-center.device-power-state-changed` | Simulate only | none | 1.1.0 |
| Device Powered Off | Triggers when a device in Elgato Control Center is powered off | event `elgato` / `control-center.device-powered-off` | Simulate only | none | 1.1.0 |
| Device Powered On | Triggers when a device in Elgato Control Center is powered on | event `elgato` / `control-center.device-powered-on` | Simulate only | none | 1.1.0 |
| Device Removed | Triggers when a device is removed from Elgato Control Center | event `elgato` / `control-center.device-removed` | Simulate only | none | 1.1.0 |
| Device Renamed | Triggers when a device in Elgato Control Center is renamed | event `elgato` / `control-center.device-renamed` | Simulate only | none | 1.1.0 |
| Temperature Changed | Triggers when the temperature of a device in Elgato Control Center has changed | event `elgato` / `control-center.temperature-changed` | Simulate only | none | 1.1.0 |

### Stream deck

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Stream Deck Connected |  | event `elgato` / `stream-deck.connected` | Works (Stream Deck plugin) | `streamDeckClient`, `streamDeckFrom` |  |
| Stream Deck Disconnected |  | event `elgato` / `stream-deck.disconnected` | Works (Stream Deck plugin) | `streamDeckClient`, `streamDeckFrom` |  |
| Stream Deck Info |  | event `elgato` / `stream-deck.info` | Works (Stream Deck plugin) | `streamDeckClient`, `streamDeckFrom`, `streamDeckInfo` |  |

### Studio

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Connected | Triggers when Elgato Studio has connected | event `elgato` / `studio.connected` | Simulate only | none | 1.1.0 |
| Disconnected | Triggers when Elgato Studio has disconnected | event `elgato` / `studio.disconnected` | Simulate only | none | 1.1.0 |
| Level Changed | Triggers when the level has changed in Elgato Studio | event `elgato` / `studio.level-changed` | Simulate only | none | 1.1.0 |
| Preview Volume Changed | Triggers when the preview volume has changed in Elgato Studio | event `elgato` / `studio.preview-volume-changed` | Simulate only | none | 1.1.0 |
| Preview Volume Mute Changed | Triggers when the preview volume mute status has changed in Elgato Studio | event `elgato` / `studio.preview-volume-mute-changed` | Simulate only | none | 1.1.0 |
| Preview/Fullscreen Changed | Triggers when the preview or fullscreen view has changed in Elgato Studio | event `elgato` / `studio.preview-fullscreen-changed` | Simulate only | none | 1.1.0 |
| Recording Changed | Triggers when the recording status has changed in Elgato Studio | event `elgato` / `studio.recording-changed` | Simulate only | none | 1.1.0 |
| Recording Finished | Triggers when a recording in Elgato Studio has finished | event `elgato` / `studio.recording-finished` | Simulate only | none | 1.1.0 |
| Snapshot Taken | Triggers when a snapshot is taken in Elgato Studio | event `elgato` / `studio.snapshot-taken` | Simulate only | none | 1.1.0 |

### Wave link

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Input Level Meter Changed |  | event `elgato` / `wave-link.input-level-meter-changed` | Simulate only | none |  |
| Input Mute Changed |  | event `elgato` / `wave-link.input-mute-changed` | Simulate only | none |  |
| Input Name Changed |  | event `elgato` / `wave-link.input-name-changed` | Simulate only | none |  |
| Input Volume Changed |  | event `elgato` / `wave-link.input-volume-changed` | Simulate only | none |  |
| Microphone Balance Changed |  | event `elgato` / `wave-link.microphone-balance-changed` | Simulate only | none |  |
| Microphone Gain Changed |  | event `elgato` / `wave-link.microphone-gain-changed` | Simulate only | none |  |
| Microphone Mute Changed |  | event `elgato` / `wave-link.microphone-mute-changed` | Simulate only | none |  |
| Microphone Output Volume Changed |  | event `elgato` / `wave-link.microphone-output-volume-changed` | Simulate only | none |  |
| Microphone Setting Changed |  | event `elgato` / `wave-link.microphone-setting-changed` | Simulate only | none |  |
| Output Level Meter Changed |  | event `elgato` / `wave-link.output-level-meter-changed` | Simulate only | none |  |
| Output Mute Changed |  | event `elgato` / `wave-link.output-mute-changed` | Simulate only | none |  |
| Output Switched |  | event `elgato` / `wave-link.output-switched` | Simulate only | none |  |
| Output Volume Changed |  | event `elgato` / `wave-link.output-volume-changed` | Simulate only | none |  |
| Selected Output Changed |  | event `elgato` / `wave-link.selected-output-changed` | Simulate only | none |  |
| Wave Link Connected |  | event `elgato` / `wave-link.connected` | Simulate only | none |  |
| Wave Link Disconnected |  | event `elgato` / `wave-link.disconnected` | Simulate only | none |  |
| Wave Link Filter Added |  | event `elgato` / `wave-link.filter-added` | Simulate only | none |  |
| Wave Link Filter Bypass State Changed |  | event `elgato` / `wave-link.filter-bypass-state-changed` | Simulate only | none |  |
| Wave Link Filter Changed |  | event `elgato` / `wave-link.filter-changed` | Simulate only | none |  |
| Wave Link Filter Deleted |  | event `elgato` / `wave-link.filter-deleted` | Simulate only | none |  |

### Wave link 3

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Channel Effects Changed | Triggers when a channel effects have changed in Wave Link 3 | event `elgato` / `wave-link-3.channels.channel-effects-changed` | Simulate only | none | 1.1.0 |
| Channel Mute Changed | Triggers when a channel mute status has changed in Wave Link 3 | event `elgato` / `wave-link-3.channels.channel-mute-changed` | Simulate only | none | 1.1.0 |
| Channel Updated | Triggers when a channel has been updated in Wave Link 3 | event `elgato` / `wave-link-3.channels.channel-updated` | Simulate only | none | 1.1.0 |
| Channel Volume Changed | Triggers when a channel volume has changed in Wave Link 3 | event `elgato` / `wave-link-3.channels.channel-volume-changed` | Simulate only | none | 1.1.0 |
| Channels Changed | Triggers when any channel effects have changed in Wave Link 3 | event `elgato` / `wave-link-3.channels.channels-changed` | Simulate only | none | 1.1.0 |
| Connected | Triggers when Wave Link 3 has connected | event `elgato` / `wave-link-3.connected` | Simulate only | none | 1.1.0 |
| Create Profile Requested | Triggers when a request to create a new profile is received in Wave Link 3 | event `elgato` / `wave-link-3.system.create-profile-requested` | Simulate only | none | 1.1.0 |
| DSP Effects Changed | Triggers when DSP effects have changed in Wave Link 3 | event `elgato` / `wave-link-3.inputs.dsp-effects-changed` | Simulate only | none | 1.1.0 |
| Disconnected | Triggers when Wave Link 3 has disconnected | event `elgato` / `wave-link-3.disconnected` | Simulate only | none | 1.1.0 |
| Focused App Changed | Triggers when the focused application has changed in Wave Link 3 | event `elgato` / `wave-link-3.system.focused-app-changed` | Simulate only | none | 1.1.0 |
| Input Device Updated | Triggers when an input device has been updated in Wave Link 3 | event `elgato` / `wave-link-3.inputs.input-device-updated` | Simulate only | none | 1.1.0 |
| Input Devices Changed | Triggers when any input devices have changed in Wave Link 3 | event `elgato` / `wave-link-3.inputs.input-devices-changed` | Simulate only | none | 1.1.0 |
| Input Gain Changed | Triggers when the gain of an input device has changed in Wave Link 3 | event `elgato` / `wave-link-3.inputs.input-gain-changed` | Simulate only | none | 1.1.0 |
| Level Meter Updated | Triggers when the level meter has been updated in Wave Link 3 | event `elgato` / `wave-link-3.system.level-meter-updated` | Simulate only | none | 1.1.0 |
| Main Output Device Changed | Triggers when the main output device has changed in Wave Link 3 | event `elgato` / `wave-link-3.outputs.main-output-device-changed` | Simulate only | none | 1.1.0 |
| Mix Updated | Triggers when a mix has been updated in Wave Link 3 | event `elgato` / `wave-link-3.mixes.mix-updated` | Simulate only | none | 1.1.0 |
| Mixes Changed | Triggers when any mixes have changed in Wave Link 3 | event `elgato` / `wave-link-3.mixes.mixes-changed` | Simulate only | none | 1.1.0 |
| Output Device Updated | Triggers when an output device has been updated in Wave Link 3 | event `elgato` / `wave-link-3.outputs.output-device-updated` | Simulate only | none | 1.1.0 |
| Output Mix Changed | Triggers when an output mix has changed in Wave Link 3 | event `elgato` / `wave-link-3.outputs.output-mix-changed` | Simulate only | none | 1.1.0 |

## Custom triggers

### General

| Streamer.bot trigger | What it is | Cuetra trigger | Status | Variables | Since |
|---|---|---|---|---|---|
| Custom | Trigger for a Custom Event | event `custom` / `custom` | Works (Fire custom event step), named by `eventName` | `eventName` | 0.2.0 |
| Custom Code Event | Trigger for a Custom Code Event | event `custom` / `code-event` | Simulate only | none | 0.2.0 |

## Left out

Streamer.bot's docs mark these as removed, so they are not listed above:

- twitch/ads/ad-mid-roll (1.0.0)
- twitch/community-goal/contribution (1.0.0)
- twitch/community-goal/ended (1.0.0)
- twitch/connections/broadcaster-pubsub-connected (1.0.0)
- twitch/connections/broadcaster-pubsub-disconnected (1.0.0)

## Where this came from

Built from the trigger reference in Streamer.bot's public docs (github.com/Streamerbot/docs, `streamerbot/3.api/2.triggers`), checked against Streamer.bot 1.1.0. Nothing here was taken from Streamer.bot's program files.
