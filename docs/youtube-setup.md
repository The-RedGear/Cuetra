# Setting up YouTube

Cuetra reads and sends YouTube live chat through your own Google app. Google gives every app its own daily limit, so your chat never shares a limit with other streamers. It is free and takes about ten minutes, once.

## 1. Make the Google app

1. Open the Google Cloud Console (Connections > YouTube > Open Google Cloud Console) and sign in with any Google account.
2. Make a new project, for example "Cuetra".
3. On the YouTube Data API v3 page, press Enable.
4. Go to APIs and services > OAuth consent screen. Pick External, give it a name (Cuetra) and your email. Under Test users, add the Google account your channel is on. You can leave the app in Testing.
5. Go to Credentials > Create credentials > OAuth client ID. Application type: Desktop app. Name it Cuetra and press Create.
6. Copy the Client ID and the client secret.

## 2. Sign in

1. In Cuetra, open Connections > YouTube, paste the Client ID and client secret, and press Save Google app.
2. Press Sign in. Your browser opens Google's page. Pick the account your channel is on (if Google asks, pick the channel, not the person) and allow Cuetra.
3. Google may say the app is not verified. It is your own app, so press Continue.
4. The browser says "Signed in to YouTube" and Cuetra shows your channel's name.

The client secret and the sign-in are saved encrypted on this PC (UserData/Secrets). Connections/youtube.json holds only the Client ID and settings.

## 3. Go live

Cuetra looks for your live broadcast once a minute. When you go live, it starts reading chat and the YouTube page says "Reading live chat". Chat from before that is not replayed.

## The daily limit

Google's free limit is 10,000 units a day per app, and each chat read costs about 5. At one read every 10 seconds (the default) that is about 5.5 hours of live chat a day. Raise Read chat every on the YouTube page for longer streams, or ask Google for more under APIs and services > YouTube Data API v3 > Quotas. When the limit runs out, the YouTube page says so; it comes back after midnight Pacific time.

## While the app is in Testing

Google ends sign-ins for apps in Testing after 7 days. When that happens, the YouTube page asks you to sign in again. To stop that, publish the app on the OAuth consent screen (Google may ask you to verify it first).

## Taking Cuetra's access away

Sign out on the YouTube page. To remove the access completely, open Google account permissions from that page (myaccount.google.com/connections) and remove Cuetra.
