# Webhooks

A webhook is an address another app or service calls when something happens. Cuetra runs the recipes that listen for it. Set them up on Connections > Webhooks.

## Make one

1. Press **New webhook** and name it after what will call it, like `Ko-fi` or `Stream Deck`.
2. Make a recipe with the **Webhook received** trigger (Core) and type the webhook's name, or leave it empty for any webhook.
3. Press **Copy address** and paste it into the app or service.

Each address looks like `http://127.0.0.1:18765/hook/k3fx9q2m/<secret key>`. The key is kept encrypted on this PC (SecretStore), never in `webhooks.json`, a recipe or Activity. Anyone with the address can start your recipe, so keep it off stream. If it leaks, right-click the webhook > **Make a new address**.

## What a call gives your recipe

| What was sent | Becomes |
|---|---|
| JSON `{"scene":"BRB","count":3}` | `%scene%`, `%count%` |
| Nested JSON | `%shipping.name%`, `%items.0.name%`, `%items.count%` |
| A form (`application/x-www-form-urlencoded`) | each field; a field holding JSON is opened too, so Ko-fi's `data` gives `%from_name%`, `%amount%` and `%data.from_name%` |
| The address's `?scene=Game` | `%scene%` |
| Headers | `%header.x-github-event%` and so on (not cookies or authorization) |

Always set: `%webhookName%`, `%webhookMethod%` (GET, POST, PUT, PATCH), `%webhookFrom%` (`this PC` or `the internet`), `%webhookBody%` (the raw body), `%webhookQuery%` and `%webhookContentType%`.

The webhook's row shows which variables its last call set, and right-click > **Copy the last call's variables** copies them with their values. **Send test** makes a real call from this PC, so its recipes run.

Cuetra answers 200 right away. A wrong address gets 404, a webhook that is off gets 503, more than 60 calls a minute to one webhook get 429, and a body that is not valid JSON gets 400. Each of these shows in Activity.

## From this PC

Anything on this PC can call the address: a Stream Deck **Website** action (GET is fine, add `?scene=BRB`), a script, `curl`, Touch Portal, another app.

## From the internet

Online services (Ko-fi, Patreon, Fourthwall, IFTTT, Zapier, GitHub) cannot reach your PC by themselves. Two ways to fix that:

**The free Cloudflare quick tunnel.** Install cloudflared once (`winget install Cloudflare.cloudflared`), then press **Start tunnel**. No account needed. Its address changes every time it starts, so copy the public addresses again after a restart. Tick **Start the tunnel when Cuetra starts** to have it come up by itself.

**Your own tunnel.** For an address that stays the same, point a Cloudflare named tunnel, ngrok, Tailscale Funnel or similar at `http://127.0.0.1:18765`, and paste its public `https://` address under **Your own tunnel**.

Only webhooks with **Public** on answer through a tunnel. The others answer only on this PC. The webhook server answers nothing but `/hook/...` addresses, so a tunnel never shows your overlays, alerts or anything else.

## Sending to a webhook

To call another service's webhook from a recipe, use **Fetch URL** (method POST, a JSON body), or **Post to Discord** for Discord.
