# Control OBS Studio

In OBS, enable Tools > WebSocket Server Settings (v5). In Cuetra open Connections > OBS Studio and enter the same host, port (usually 4455) and password. Wait for Connected. Add steps under OBS Studio using exact names from OBS.

| Recipe kind | Arguments | action |
| --- | --- | --- |
| `obs.scene` | scene | none, switches program |
| `obs.source` | scene, source | show, hide, toggle |
| `obs.mute` | input | mute, unmute, toggle |
| `obs.volume` | input, volume (dB, -100 to 26) | none, sets the volume |
| `obs.monitor` | input | off, monitor only, monitor and output |
| `obs.filter` | on (`source` or `scene`, default source), then source or scene, filter | enable, disable, toggle |
| `obs.record` | none besides action | start, stop, toggle |
| `obs.stream` | none besides action | start, stop, toggle |

Simulate on Recipes really switches scenes and runs the other OBS steps that stay on this PC: sources, mute, filters, text, media and screenshots. It does not send chat, change points, start or end a stream, or start or stop recording. A raw OBS request that could put you live stays a note. If OBS is not connected, Switch scene fails and Activity says to connect OBS Studio. A simulated follow or other simulated event still sends nothing. Live steps can immediately put you on air. Use trusted triggers only. Each step waits for confirmation. Check OBS before retrying a timeout, especially for toggles. Use unique source names within each scene.

OBS Event (`obs:event`) fires for every subscribed event, including those with dedicated triggers. Check `%obsEvent.eventType%` before acting to avoid feedback loops. Read `%obsEvent.eventData%` as JSON or use fields like `%obsEvent.sceneName%`. Vendor Event (`obs:vendor-event`) also gives `%obsVendorEvent.vendor%`, `%obsVendorEvent.event%` and `%obsVendorEvent.data%` (plugin JSON).

## Live: scenes and audio

Live shows every scene and every input with audio. For each input it shows whether it is in a scene on air (OBS's `InputActiveStateChanged`), its mute state, its volume and its monitoring, and you can change all of them there. Level bars come from OBS's `InputVolumeMeters`, which Cuetra asks for only while Live is open and Level meters is on, and stops asking for when you leave. Levels never reach triggers or Activity. After the first load, a change to one input or one scene updates that row only. The top bar shows how long the stream and the recording have run, from OBS's `outputDuration` when Cuetra connects.

## Headless runner

`cuetra-runner` connects the default connection from Connections > OBS Studio (or the first one) when it starts, with the password saved in the desktop app. OBS steps and OBS triggers then work the same as in the desktop app. Steps that name another connection fail with a message saying only that one is connected here. It does the same for the default Streamlabs Desktop and Meld Studio connections (Streamlabs token from the desktop app).

## Live check: a follow switches the scene

This is the check that moves "Twitch follow to OBS" from tested against fakes to live-verified. It takes about five minutes and needs a second Twitch account to follow with.

1. Install OBS Studio 30 or newer. Make a scene called `Follow cam` and keep another scene on air.
2. In OBS, open Tools > WebSocket Server Settings, turn on Enable WebSocket server, and click Show Connect Info.
3. In Cuetra, add the connection on Connections > OBS Studio with that port and password. Wait for Connected.
4. Sign in with Twitch on Connections > Twitch and press Connect. The Twitch page should say EventSub is listening.
5. Make a recipe with the trigger Twitch > Channel > Follow and the step OBS Studio > Switch scene, scene `Follow cam`, and turn it on.
6. Follow your channel from the second account (unfollow first if it already follows).
7. Expected within a few seconds: OBS switches to `Follow cam`, Activity shows the follow and the recipe run, and Run History shows the run as completed.
8. Close OBS and follow again from a third account, or unfollow and follow. Expected: the run fails and Activity says the OBS connection is not connected and to press Connect on Connections > OBS Studio.

Write the date and the OBS and Cuetra versions in STATUS.md under "How sure we are" once steps 7 and 8 behave as expected.

