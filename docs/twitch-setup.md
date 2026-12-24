# Twitch setup

## Your account (all you need)

Open **Connections > Twitch** and press **Sign in with Twitch** on the Broadcaster account card. Your browser opens on Twitch's page with the code already filled in; press **Authorize**. That's it: Cuetra joins your own channel, reads chat, subs, raids, cheers and mod actions, connects to Twitch EventSub for follows, channel point rewards, hype trains, polls, predictions and the rest, and recipes can reply as you. The sign-in is stored encrypted for your Windows user in `UserData/Secrets/twitch-account.secret`, and Cuetra reconnects by itself next time.

## Signed in before EventSub was added?

Twitch only sends follows, rewards, polls and the like to apps you gave permission to. A sign-in from before Cuetra asked for those permissions still chats, but those events stay off, and Activity lists what is missing. Press **Log out** on the Broadcaster card and sign in again; Twitch shows the new list of permissions once. The Twitch page says how many kinds of event EventSub is listening for.

EventSub only runs for your own channel. If you set a different channel under Advanced to just read it, chat events still work, EventSub does not.

## Bot account (optional)

If you want recipe messages to come from a second account (for example PinkPinion), press **Sign in with Twitch** on the Bot account card. Cuetra does **not** open your browser for this, because your browser is probably logged in as your main account. Instead it copies the sign-in link:

1. Paste the link into a private window, or another browser, where you log in as the bot.
2. Press **Authorize**. Cuetra continues by itself.

**Copy link** on either card does the same for your own account, if your default browser is logged in as someone else.

From then on, everything recipes say is sent by the bot. The bot's own messages never trigger recipes, so it cannot loop. Make the bot a moderator in your channel so it gets the higher rate limit (100 messages per 30 seconds instead of 20). Each card shows the account's picture, name and channel type (Partner, Affiliate). **Log out** signs it out; right-click a card to copy the login or user id. The arrow opens the details.

## Settings

- **Connect when Cuetra starts**: on by default.
- **First Words** opens the First Words page (also under Services): pick the platforms, set rules per viewer group, and see who has spoken. Recipes with an event trigger of type `chat.first` greet them. **Reset** there makes everyone's next message count as their first again.
- **Bots to ignore**: logins whose messages never trigger recipes. Nightbot, StreamElements and your bot are already ignored.

Under **Advanced**:

- **Join a different channel**: leave empty to use your own channel. Fill it in to join another channel, or to read a channel without signing in at all.
- **Twitch app Client ID**: leave empty. Only needed while this copy of Cuetra has no built-in Twitch app (see below).

Settings without secrets live in `UserData/Connections/twitch.json`.

## For whoever builds Cuetra: the built-in Client ID

Every app that signs in to Twitch needs a Client ID. Streamer.bot works the same way: it ships its own registered app's Client ID, which is why its users only ever click and approve. The Client ID is public, not a secret, so it ships inside Cuetra and streamers never see it. To set it once:

1. Go to https://dev.twitch.tv/console/apps/create.
2. Name: `Cuetra`. OAuth Redirect URL: `http://localhost` (required by the form, not used). Category: Chat Bot.
3. **Client Type: Public.** This is what allows the sign-in Cuetra uses (device code, no client secret).
4. Copy the Client ID into `src/Cuetra.Twitch/TwitchApp.cs` and rebuild.

## Troubleshooting

All of these show up in Activity under Twitch or Connection.

- **"Twitch rejected the sign-in"**: the sign-in was revoked or expired. Sign in again.
- **"Twitch refused the sign-in request"**: the Client ID is wrong, or the Twitch app is not a Public client.
- **"Holding a chat message ... rate limit"**: recipes are sending faster than Twitch allows. They are delayed, not dropped.
- **Twitch says your message is identical to the previous one**: Twitch blocks repeating the same text within 30 seconds.
