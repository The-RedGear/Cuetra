# Kick setup

## Read chat (no sign-in)

1. Open Connections > Kick.
2. Type your channel name: the part after `kick.com/` in your channel's address.
3. Press Save and connect.

The status turns to Read only once Cuetra is reading. Commands and recipes with the Kick Chat Message trigger now run from Kick chat.

Cuetra reads Kick chat the same way kick.com's own page does. Kick does not document that part and changes it now and then (it changed the feed's key in October 2026). Cuetra asks kick.com for the current key every time it connects, so a change usually fixes itself. If it does not, the status says so in plain words and Cuetra keeps trying.

If the status says kick.com turned Cuetra away while looking up your channel, type your chat room number under Settings > Chat room number. You can find it at `https://kick.com/api/v2/channels/<your channel>`: it is the `id` inside `chatroom`.

## Let recipes send (optional)

Press Sign in on the Kick page, sign in to Kick in your browser and allow Cuetra. The browser comes back to Cuetra by itself. The sign-in is kept encrypted on this PC (SecretStore), never in `Connections/kick.json`.

Port 53140 must be free while you sign in. If the sign-in says the port is in use, close the program using it and try again.

If the page says sign-in is not set up in this build yet, this copy of Cuetra has no Kick app built in. Use your own (below).

## Using your own Kick app (Advanced)

1. On the Kick page open Advanced, then Open Kick developer settings, and press Create app.
2. Give it any name, for example Cuetra.
3. Redirect URL: `http://localhost:53140/callback` (Advanced has a Copy button). It must match exactly.
4. Tick the permissions for reading user and channel information, changing channel information, writing to chat, banning viewers and managing chat messages. Cuetra asks for exactly these: `user:read channel:read channel:write chat:write moderation:ban moderation:chat_message:manage`.
5. Paste the Client ID and client secret under Advanced and press Save Kick app.
6. Press Sign in (sign out first if you were signed in through Cuetra's app).

Clear the Client ID and press Save Kick app to go back to Cuetra's app.

## What works and what does not yet

Works: reading chat, commands, the Kick Chat Message trigger, roles from badges (broadcaster, moderator, VIP, subscriber), sending with `chat.send`.

Not yet: follows, subs, gifts, Kicks, bans and channel rewards as triggers. Kick sends those only by webhook to a public internet address, which a desktop app does not have without a tunnel. Kick steps beyond sending chat (ban, timeout, title, category) are not built either.

Tested against a fake Kick only. Not tried with the real Kick yet.
