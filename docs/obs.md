# Control OBS Studio

In OBS, enable Tools > WebSocket Server Settings (v5). In Cuetra open Connections > OBS Studio and enter the same host, port (usually 4455) and password. Wait for Connected. Add steps under OBS Studio using exact names from OBS.

| Recipe kind | Arguments | action |
| --- | --- | --- |
| `obs.scene` | scene | none, switches program |
| `obs.source` | scene, source | show, hide, toggle |
| `obs.mute` | input | mute, unmute, toggle |
| `obs.filter` | source, filter | enable, disable, toggle |
| `obs.record` | none besides action | start, stop, toggle |
| `obs.stream` | none besides action | start, stop, toggle |

Simulation sends nothing. Live steps can immediately put you on air. Use trusted triggers only. Each step waits for confirmation. Check OBS before retrying a timeout, especially for toggles. Use unique source names within each scene.

OBS Event (`obs:event`) fires for every subscribed event, including those with dedicated triggers. Check `%obsEvent.eventType%` before acting to avoid feedback loops. Read `%obsEvent.eventData%` as JSON or use fields like `%obsEvent.sceneName%`. Vendor Event (`obs:vendor-event`) also gives `%obsVendorEvent.vendor%`, `%obsVendorEvent.event%` and `%obsVendorEvent.data%` (plugin JSON).
