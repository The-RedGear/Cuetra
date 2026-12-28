# Twitch setup

## Your account (all you need)

Open **Connections > Twitch** and press **Sign in with Twitch** on the Broadcaster account card. Your browser opens on Twitch's page with the code already filled in; press **Authorize**. That's it: Cuetra joins your own channel, reads chat, subs, raids, cheers and mod actions, connects to Twitch EventSub for follows, channel point rewards, hype trains, polls, predictions and the rest, and recipes can reply as you. The sign-in is stored encrypted for your Windows user in `UserData/Secrets/twitch-account.secret`, and Cuetra reconnects by itself next time.

## Staying signed in

A Twitch sign-in lasts about four hours. Cuetra checks it with Twitch when it connects and every hour after that (Twitch asks apps to do this), and renews it quietly before it runs out, so a long stream never loses chat, events or Twitch steps. Activity shows "Renewed the Twitch sign-in" when it does.

- If your PC slept through a check and Twitch refuses the old sign-in, chat, EventSub and Twitch steps renew it once and carry on.
- If Twitch is down, Cuetra keeps your sign-in and checks again every few minutes. You are never signed out by an outage.
- You are only signed out when Twitch says the sign-in is no longer valid: you disconnected Cuetra under Twitch Settings > Connections, changed your password, or did not use Cuetra for 30 days. Activity says so, in red, and the account card asks you to sign in again.

## Signed in before EventSub was added?

Twitch only sends follows, rewards, polls and the like to apps you gave permission to. A sign-in from before Cuetra asked for those permissions still chats and keeps every event it already had, but the new ones stay off. Activity, the top bar and a banner on Connections > Twitch say which. Press **Sign in again** on the banner, then **Authorize**; there is no need to log out first, and Twitch shows the new list of permissions once. The Twitch page says how many kinds of event EventSub is listening for.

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

Every app that signs in to Twitch needs a Client ID. Streamer.bot works the same way: it ships its own registered app's Client ID, which is why its users only ever click and approve. The Client ID is public, not a secret, so it ships inside Cuetra and streamers never see it.

Done on 24 December 2026: the "Cuetra" app on the owner's Twitch developer console (Public client, category Broadcaster Suite). Its Client ID is in `src/Cuetra.Twitch/TwitchApp.cs`. If it ever has to be made again:

1. Go to https://dev.twitch.tv/console/apps/create.
2. Name: `Cuetra`. OAuth Redirect URL: `http://localhost` (required by the form, not used). Category: Broadcaster Suite.
3. **Client Type: Public.** This is what allows the sign-in Cuetra uses (device code, no client secret).
4. Copy the Client ID into `src/Cuetra.Twitch/TwitchApp.cs` and rebuild.

## Troubleshooting

All of these show up in Activity under Twitch or Connection.

- **"Twitch rejected the sign-in"**: the sign-in was revoked or expired and could not be renewed. Sign in again.
- **"Twitch no longer accepts this sign-in"**: disconnected on Twitch, password changed, or unused for 30 days. Sign in again on Connections > Twitch.
- **"Twitch could not renew the sign-in right now"**: a problem on Twitch's side. Nothing to do: Cuetra keeps the sign-in and tries again.
- **"The sign-in code expired"**: the code was not approved within 30 minutes. Press Sign in again.
- **"Twitch refused the sign-in request"**: the Client ID is wrong, or the Twitch app is not a Public client.
- **"Holding a chat message ... rate limit"**: recipes are sending faster than Twitch allows. They are delayed, not dropped.
- **Twitch says your message is identical to the previous one**: Twitch blocks repeating the same text within 30 seconds.
