# Setting up YouTube

1. Open Connections > YouTube and press Sign in.
2. Your browser opens Google's page. Pick the account your channel is on (if Google asks, pick the channel, not the person) and allow Cuetra.
3. The browser says "Signed in to YouTube" and Cuetra shows your channel's name.

The sign-in is saved encrypted on this PC (UserData/Secrets), never in Connections/youtube.json.

If the page says sign-in is not set up in this build yet, this copy of Cuetra has no Google app built in. Use your own (below).

## Going live

Cuetra looks for your live broadcast once a minute. When you go live, it starts reading chat and the YouTube page says "Reading live chat". Chat from before that is not replayed.

## The daily limit

Google gives every app a daily limit, and each chat read uses some of it. Read chat every on the YouTube page sets how often Cuetra reads: slower reads use less. When the limit runs out, the YouTube page says so; it comes back after midnight Pacific time.

## Using your own Google app (Advanced)

Only needed if you want a daily limit of your own, or your copy of Cuetra has no Google app built in. It is free and takes about ten minutes, once.

1. On the YouTube page open Advanced, then Open Google Cloud Console, and sign in with any Google account.
2. Make a new project, for example "Cuetra".
3. On the YouTube Data API v3 page, press Enable.
4. Set up the OAuth consent screen: External, a name and your email. Under Test users, add the Google account your channel is on.
5. Make an OAuth client ID of type Desktop app.
6. Paste its Client ID and client secret under Advanced, press Save Google app, then Sign in (sign out first if you were signed in through Cuetra's app).
7. Google may say the app is not verified. It is your own app, so press Continue.

With your own app, Google's free limit is 10,000 units a day, and each chat read costs about 5: at one read every 10 seconds that is about 5.5 hours of live chat a day. You can ask Google for more under APIs and services > YouTube Data API v3 > Quotas. While your app is in Testing, Google ends sign-ins after 7 days and the page asks you to sign in again; publishing the app on the consent screen stops that.

Clear the Client ID and press Save Google app to go back to Cuetra's app.

## Taking Cuetra's access away

Sign out on the YouTube page. To remove the access completely, open Google account permissions from that page (myaccount.google.com/connections) and remove Cuetra.
