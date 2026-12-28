/* Cuetra Stream Deck plugin. Talks to Elgato Stream Deck and to Cuetra's Stream Deck server. */
(function (root) {
  const LONG_PRESS_MS = 800;
  const ACTIONS = {
    action: "com.cuetra.streamdeck.action",
    sw: "com.cuetra.streamdeck.switch",
    indicator: "com.cuetra.streamdeck.indicator",
    actionDial: "com.cuetra.streamdeck.action-dial",
    controlDial: "com.cuetra.streamdeck.control-dial",
    timer: "com.cuetra.streamdeck.timer",
    voice: "com.cuetra.streamdeck.voice",
    mode: "com.cuetra.streamdeck.mode",
    tag: "com.cuetra.streamdeck.tag",
  };

  function lookOn(settings) {
    return !settings || settings.useLook !== "off";
  }

  function holdMode(settings) {
    return !!(settings && settings.press === "hold");
  }

  function findRecipe(show, action) {
    if (!show || !action) return null;
    const list = show.recipes || show.actions || [];
    return list.find(function (r) { return (action.id && r.id === action.id) || (action.name && r.name === action.name); }) || null;
  }

  function lookTitle(recipe) {
    if (!recipe) return "";
    if (recipe.display) return String(recipe.display);
    if (recipe.type && recipe.type !== "Normal") return String(recipe.type);
    return recipe.name || "";
  }

  function lookLit(recipe) {
    if (!recipe) return true;
    if (recipe.enabled === false) return false;
    if (recipe.lit === false) return false;
    if (recipe.lit === true) return true;
    if (recipe.onOff) return !!recipe.on;
    return true;
  }

  function isOnOffType(type) {
    return type === "Switch" || type === "Hold" || type === "Momentary";
  }

  function uuid() {
    if (root.crypto && crypto.randomUUID) return crypto.randomUUID();
    return "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, function (c) {
      const r = Math.random() * 16 | 0;
      return (c === "x" ? r : (r & 3 | 8)).toString(16);
    });
  }

  function applyValue(current, incoming) {
    if (incoming === "" || incoming === null || incoming === undefined) return { value: "", reset: true };
    const text = String(incoming);
    const m = /^(\+=|-=|\*=|\/=)(-?\d+(?:\.\d+)?)$/.exec(text);
    if (!m) return { value: text, reset: false };
    const n = Number(current);
    const d = Number(m[2]);
    const base = Number.isFinite(n) ? n : 0;
    let next = base;
    if (m[1] === "+=") next = base + d;
    else if (m[1] === "-=") next = base - d;
    else if (m[1] === "*=") next = base * d;
    else if (d !== 0) next = base / d;
    return { value: String(next), reset: false };
  }

  function clamp(n, min, max) {
    if (Number.isFinite(min) && n < min) n = min;
    if (Number.isFinite(max) && n > max) n = max;
    return n;
  }

  function parseArgs(text) {
    const args = {};
    String(text || "").split(/\r?\n/).forEach(function (line) {
      const t = line.trim();
      if (!t) return;
      const i = t.indexOf("=");
      if (i < 1) return;
      args[t.slice(0, i).trim()] = t.slice(i + 1).trim();
    });
    return args;
  }

  function formatNumber(value, locale) {
    const n = Number(value);
    if (!Number.isFinite(n)) return String(value ?? "");
    try { return n.toLocaleString(locale || undefined); } catch (e) { return String(n); }
  }

  const api = {
    LONG_PRESS_MS: LONG_PRESS_MS, ACTIONS: ACTIONS, uuid: uuid, applyValue: applyValue, parseArgs: parseArgs,
    formatNumber: formatNumber, clamp: clamp, chosenKind: function (id) { return id || "any"; },
    lookOn: lookOn, findRecipe: findRecipe, lookTitle: lookTitle, lookLit: lookLit, holdMode: holdMode, isOnOffType: isOnOffType
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  root.CuetraDeck = api;

  if (typeof connectElgatoStreamDeckSocket !== "function" && typeof root.connectElgatoStreamDeckSocket !== "function") return;

  let sd = null;
  let pluginUUID = "";
  const keys = {};
  const sockets = {};
  let globalSettings = { instances: [], locale: "", title: "" };
  let show = { recipes: [], timers: [], modes: [], tags: [], mode: "", voice: {} };

  function sendSd(msg) { if (sd && sd.readyState === 1) sd.send(JSON.stringify(msg)); }

  function keyOf(context) {
    if (!keys[context]) keys[context] = { context: context, settings: {}, history: [], pressedAt: 0, longFired: false, state: 0 };
    return keys[context];
  }

  function buttonId(k) {
    if (!k.settings.buttonId) {
      k.settings.buttonId = uuid();
      sendSd({ event: "setSettings", context: k.context, payload: k.settings });
    }
    return k.settings.buttonId;
  }

  function instances() { return Array.isArray(globalSettings.instances) ? globalSettings.instances : []; }

  function chosen(settings) {
    const id = settings.instance || "any";
    const all = instances();
    if (id === "all") return all;
    if (id === "any") {
      const live = all.filter(function (i) { return sockets[i.id] && sockets[i.id].readyState === 1; });
      return live.length ? [live[0]] : all.slice(0, 1);
    }
    return all.filter(function (i) { return i.id === id; });
  }

  function imageSrc(image, cb) {
    if (!image) { cb(""); return; }
    const t = String(image).trim();
    if (/^data:/i.test(t) || /^https?:\/\//i.test(t)) { cb(t); return; }
    if (/^<svg/i.test(t)) {
      try { cb("data:image/svg+xml;base64," + btoa(unescape(encodeURIComponent(t)))); }
      catch (e) { cb(t); }
      return;
    }
    const ws = Object.keys(sockets).map(function (id) { return sockets[id]; }).find(function (s) { return s && s.readyState === 1; });
    if (!ws) { cb(t); return; }
    ask(ws, "ResolveImage", { image: t }).then(function (r) { cb((r && r.image) || t); }).catch(function () { cb(t); });
  }

  function connectInstance(inst) {
    if (!inst || !inst.host) return;
    const key = inst.id;
    const cur = sockets[key];
    if (cur && (cur.readyState === 0 || cur.readyState === 1) && cur._host === inst.host && cur._port === inst.port) return;
    if (cur) try { cur.close(); } catch (e) {}
    const port = inst.port || 8059;
    const ws = new WebSocket("ws://" + inst.host + ":" + port + "/");
    ws._host = inst.host; ws._port = port; ws._id = key; ws._wait = {};
    sockets[key] = ws;
    ws.onopen = function () {
      ask(ws, "GetActions").then(function (r) { ws._actions = (r && r.actions) || []; pushInspector(); paintAll(); }).catch(function () {});
      ask(ws, "GetShow").then(function (r) { takeShow(r, ws); }).catch(function () {});
      ask(ws, "StreamDeckInfo", { devices: lastDevices }).catch(function () {});
    };
    ws.onmessage = function (ev) {
      let msg; try { msg = JSON.parse(ev.data); } catch (e) { return; }
      if (msg.id && ws._wait[msg.id]) { ws._wait[msg.id](msg); delete ws._wait[msg.id]; return; }
      if (msg.event) onServerEvent(msg, ws);
    };
    ws.onclose = function () {
      pushInspector();
      setTimeout(function () {
        if (instances().some(function (i) { return i.id === inst.id && i.host === inst.host && i.port === inst.port; })) connectInstance(inst);
      }, 2000);
    };
    ws.onerror = function () { try { ws.close(); } catch (e) {} };
  }

  let reqId = 1;
  function ask(ws, request, extra) {
    return new Promise(function (resolve, reject) {
      if (!ws || ws.readyState !== 1) { reject(new Error("not connected")); return; }
      const id = String(reqId++);
      ws._wait[id] = function (msg) { if (msg.status === "error") reject(new Error(msg.error || "error")); else resolve(msg); };
      const body = Object.assign({ request: request, id: id }, extra || {});
      ws.send(JSON.stringify(body));
      setTimeout(function () { if (ws._wait[id]) { delete ws._wait[id]; reject(new Error("timeout")); } }, 8000);
    });
  }

  function connectAll() {
    Object.keys(sockets).forEach(function (id) {
      if (!instances().some(function (i) { return i.id === id; })) {
        sockets[id].close();
        delete sockets[id];
      }
    });
    instances().forEach(connectInstance);
  }

  function ensureLocalInstance() {
    if (instances().length) return;
    globalSettings.instances = [{ id: "local", name: "This PC", host: "127.0.0.1", port: 8059 }];
    sendSd({ event: "setGlobalSettings", context: pluginUUID, payload: globalSettings });
  }

  function runOn(settings, action, args) {
    if (!action || !(action.id || action.name)) return;
    chosen(settings).forEach(function (inst) {
      const ws = sockets[inst.id];
      ask(ws, "DoAction", { action: action, args: args, buttonId: args.sdButtonId }).catch(function () {});
    });
  }

  function mergeArgs(k, extra) {
    const args = Object.assign({}, parseArgs(k.settings["args:" + (extra && extra._slot || "")] ?? k.settings.args ?? ""), extra || {});
    delete args._slot;
    args.sdButtonId = buttonId(k);
    return args;
  }

  function slotAction(settings, slot) {
    const a = settings["action:" + slot];
    if (Object.prototype.hasOwnProperty.call(settings, "action:" + slot)) return a && (a.id || a.name) ? a : null;
    if (slot === "keydown" || slot === "on" || slot === "off" || slot === "dialPress") return settings.action;
    return null;
  }

  function drawIndicator(k) {
    const s = k.settings;
    const type = s.indicatorType || "value";
    const color = s.textColor || "#ffffff";
    const canvas = drawCanvas();
    const ctx = canvas.getContext("2d");
    ctx.fillStyle = s.bgColor || "#1a1a1a";
    ctx.fillRect(0, 0, 144, 144);
    if (s.bgImage) { drawImage(ctx, s.bgImage); }
    ctx.fillStyle = color;
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    if (type === "sparkline") {
      const hist = k.history;
      ctx.strokeStyle = color;
      ctx.lineWidth = 3;
      ctx.beginPath();
      hist.forEach(function (v, i) {
        const x = hist.length < 2 ? 72 : 8 + i * (128 / (hist.length - 1));
        const min = Math.min.apply(null, hist.concat([0]));
        const max = Math.max.apply(null, hist.concat([1]));
        const y = 120 - ((v - min) / (max - min || 1)) * 90;
        if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
      });
      ctx.stroke();
    } else {
      ctx.font = type === "text" ? "22px sans-serif" : "32px sans-serif";
      const shown = type === "text" ? String(s.value ?? "") : formatNumber(s.value ?? "", globalSettings.locale);
      ctx.fillText(shown, 72, 72, 132);
    }
    sendSd({ event: "setImage", context: k.context, payload: { image: canvas.toDataURL("image/png") } });
  }

  function drawCanvas() {
    if (typeof OffscreenCanvas !== "undefined") return new OffscreenCanvas(144, 144);
    const c = document.createElement("canvas"); c.width = 144; c.height = 144; return c;
  }

  function drawImage(ctx, src) {
    const img = new Image();
    img.onload = function () { ctx.drawImage(img, 0, 0, 144, 144); };
    img.src = src;
  }

  function applyBackground(k, image, color, state) {
    imageSrc(image, function (src) {
      const canvas = drawCanvas();
      const ctx = canvas.getContext("2d");
      ctx.fillStyle = color || "#000000";
      ctx.fillRect(0, 0, 144, 144);
      function finish() {
        const payload = { image: canvas.toDataURL("image/png") };
        if (state !== undefined && state !== null && state !== "") payload.state = Number(state);
        sendSd({ event: "setImage", context: k.context, payload: payload });
      }
      if (!src) { finish(); return; }
      const img = new Image();
      img.onload = function () { ctx.drawImage(img, 0, 0, 144, 144); finish(); };
      img.onerror = function () { finish(); };
      img.src = src;
    });
  }

  function matching(buttonId) {
    return Object.keys(keys).map(function (c) { return keys[c]; }).filter(function (k) { return buttonIdOf(k) === buttonId; });
  }
  function buttonIdOf(k) { return (k.settings && k.settings.buttonId) || ""; }

  function takeShow(next, source) {
    if (!next) return;
    show = {
      recipes: next.recipes || next.actions || show.recipes,
      timers: next.timers || show.timers,
      modes: next.modes || show.modes,
      tags: next.tags || show.tags,
      mode: next.mode || show.mode,
      voice: next.voice || show.voice,
    };
    if (source) {
      source._show = show;
      source._actions = show.recipes;
    }
    pushInspector();
    paintAll();
  }

  function paintAll() {
    Object.keys(keys).forEach(function (c) { paintKey(keys[c]); });
  }

  function paintKey(k) {
    if (!k || !lookOn(k.settings)) return;
    if (k.settings.bgImage) return;
    const recipe = findRecipe(show, (k.settings.action || {}));
    if (k.action === ACTIONS.timer) {
      const t = (show.timers || []).find(function (x) { return x.id === k.settings.timer || x.name === k.settings.timer; });
      if (!t) return;
      drawLook(k, t.iconSvg, t.color || "#3B82F6", t.display || t.name, t.name, t.lit !== false && t.state === "Running");
      return;
    }
    if (k.action === ACTIONS.voice) {
      const v = show.voice || {};
      const label = k.settings.voiceAction === "skip" ? "Skip" : k.settings.voiceAction === "stop" ? "Stop" : (v.paused ? "Paused" : "Voice");
      drawLook(k, null, v.paused ? "#5a3a12" : "#3B82F6", v.paused ? "Paused" : String(v.waiting || 0), label, !v.paused);
      return;
    }
    if (k.action === ACTIONS.mode) {
      const on = show.mode && k.settings.mode && show.mode.toLowerCase() === String(k.settings.mode).toLowerCase();
      drawLook(k, null, "#2d6a4f", k.settings.mode || show.mode || "Mode", on ? "On" : "Mode", !!on);
      return;
    }
    if (k.action === ACTIONS.tag) {
      const tag = (show.tags || []).find(function (x) { return x.name === k.settings.tag; });
      const state = tag ? tag.state : "auto";
      drawLook(k, null, "#2d6a4f", state, k.settings.tag || "Tag", state === "on");
      return;
    }
    if (!recipe) return;
    const title = k.settings.title || lookTitle(recipe) || recipe.name;
    drawLook(k, recipe.iconSvg, recipe.lookColor || recipe.color || "#3B82F6", title, recipe.name, lookLit(recipe));
    if ((k.action === ACTIONS.sw || isOnOffType(recipe.type)) && isOnOffType(recipe.type)) {
      k.state = recipe.on ? 1 : 0;
      sendSd({ event: "setState", context: k.context, payload: { state: k.state } });
    }
  }

  function grayOff(ctx) {
    try {
      const img = ctx.getImageData(0, 0, 144, 144);
      const d = img.data;
      for (let i = 0; i < d.length; i += 4) {
        const y = 0.3 * d[i] + 0.59 * d[i + 1] + 0.11 * d[i + 2];
        const v = Math.round(y * 0.42);
        d[i] = d[i + 1] = d[i + 2] = v;
      }
      ctx.putImageData(img, 0, 0);
    } catch (e) {}
  }

  function drawLook(k, svg, color, title, fallback, lit) {
    const on = lit !== false;
    const canvas = drawCanvas();
    const ctx = canvas.getContext("2d");
    ctx.fillStyle = on ? (color || "#3B82F6") : "#1a1a1a";
    ctx.fillRect(0, 0, 144, 144);
    function finish() {
      if (!on) grayOff(ctx);
      ctx.fillStyle = on ? "#ffffff" : "#c8c8c8";
      ctx.textAlign = "center";
      ctx.font = "16px sans-serif";
      const text = String(title || fallback || "");
      if (text) ctx.fillText(text, 72, 128, 132);
      sendSd({ event: "setImage", context: k.context, payload: { image: canvas.toDataURL("image/png") } });
      if (!k.settings.title && text) sendSd({ event: "setTitle", context: k.context, payload: { title: text } });
    }
    if (!svg) { finish(); return; }
    const src = /^data:|^https?:/i.test(svg) ? svg : ("data:image/svg+xml;base64," + btoa(unescape(encodeURIComponent(svg))));
    const img = new Image();
    img.onload = function () { ctx.drawImage(img, 36, 18, 72, 72); finish(); };
    img.onerror = function () { finish(); };
    img.src = src;
  }

  function onServerEvent(msg, source) {
    if (msg.event === "live") { takeShow(msg, source); return; }
    const id = msg.buttonId;
    if (!id) return;
    matching(id).forEach(function (k) {
      if (msg.event === "setTitle") {
        const payload = { title: String(msg.title ?? "") };
        if (msg.state !== undefined && msg.state !== null && msg.state !== "") payload.state = Number(msg.state);
        sendSd({ event: "setTitle", context: k.context, payload: payload });
      } else if (msg.event === "setBackground") {
        applyBackground(k, msg.image, msg.color, msg.state);
      } else if (msg.event === "setState") {
        k.state = Number(msg.state) || 0;
        sendSd({ event: "setState", context: k.context, payload: { state: k.state } });
      } else if (msg.event === "toggleState") {
        k.state = k.state ? 0 : 1;
        sendSd({ event: "setState", context: k.context, payload: { state: k.state } });
      } else if (msg.event === "setValue") {
        const next = applyValue(k.settings.value, msg.value);
        k.settings.value = next.value;
        if (next.reset) k.history = [];
        else if (k.action === ACTIONS.indicator && (k.settings.indicatorType || "value") === "sparkline") {
          const n = Number(next.value);
          if (Number.isFinite(n)) {
            k.history.push(n);
            const steps = Number(k.settings.chartSteps) || 10;
            while (k.history.length > steps) k.history.shift();
          }
        }
        if (k.action === ACTIONS.controlDial) showDial(k);
        else if (k.action === ACTIONS.indicator) drawIndicator(k);
        sendSd({ event: "setSettings", context: k.context, payload: k.settings });
      } else if (msg.event === "showOk") sendSd({ event: "showOk", context: k.context });
      else if (msg.event === "showAlert") sendSd({ event: "showAlert", context: k.context });
    });
  }

  let lastDevices = [];

  function fire(k, slot, extra) {
    extra = extra || {};
    if ((k.action === ACTIONS.indicator || k.action === ACTIONS.controlDial) && extra.value === undefined)
      extra.value = String(k.settings.value ?? "");
    const action = slotAction(k.settings, slot);
    if (!action) return;
    const args = mergeArgs(k, Object.assign({ _slot: slot }, extra));
    runOn(k.settings, action, args);
  }

  function fireHold(k, does) {
    const action = k.settings.action || slotAction(k.settings, "keydown");
    if (!action) return;
    const args = mergeArgs(k, { stateDo: does });
    runOn(k.settings, action, args);
  }

  function pressCuetra(k) {
    const inst = chosen(k.settings);
    if (k.action === ACTIONS.timer) {
      inst.forEach(function (i) { ask(sockets[i.id], "DoTimer", { timer: k.settings.timer, press: k.settings.timerPress || "toggle" }).catch(function () {}); });
      return true;
    }
    if (k.action === ACTIONS.voice) {
      inst.forEach(function (i) { ask(sockets[i.id], "DoVoice", { action: k.settings.voiceAction || "toggle" }).catch(function () {}); });
      return true;
    }
    if (k.action === ACTIONS.mode) {
      inst.forEach(function (i) { ask(sockets[i.id], "DoMode", { mode: k.settings.mode }).catch(function () {}); });
      return true;
    }
    if (k.action === ACTIONS.tag) {
      inst.forEach(function (i) { ask(sockets[i.id], "DoTag", { tag: k.settings.tag }).catch(function () {}); });
      return true;
    }
    return false;
  }

  function showDial(k) {
    const type = k.settings.dialType || "indicator";
    const n = Number(k.settings.value);
    const text = type === "text" ? String(k.settings.value ?? "") : (Number.isFinite(n) ? formatNumber(n, globalSettings.locale) : String(k.settings.value ?? "0"));
    let bar = 0;
    if (Number.isFinite(n)) {
      const min = k.settings.min === "" || k.settings.min === undefined ? 0 : Number(k.settings.min);
      const max = k.settings.max === "" || k.settings.max === undefined ? 100 : Number(k.settings.max);
      bar = max === min ? 0 : Math.max(0, Math.min(100, ((n - min) / (max - min)) * 100));
    }
    sendSd({ event: "setFeedback", context: k.context, payload: { value: text, indicator: type === "indicator" ? bar : 0 } });
  }

  function onKeyDown(msg) {
    const k = keyOf(msg.context);
    k.action = msg.action;
    k.settings = Object.assign(k.settings, msg.payload.settings || {});
    k.pressedAt = Date.now();
    k.longFired = false;
    buttonId(k);
    if (msg.action === ACTIONS.sw) {
      if (holdMode(k.settings)) {
        fireHold(k, "on");
      }
      return;
    }
    if (pressCuetra(k)) return;
    if (holdMode(k.settings)) {
      const recipe = findRecipe(show, k.settings.action || slotAction(k.settings, "keydown"));
      if (recipe && isOnOffType(recipe.type)) fireHold(k, "on");
      else fire(k, "keydown");
      return;
    }
    fire(k, "keydown");
    k.longTimer = setTimeout(function () {
      k.longFired = true;
      fire(k, "longpress");
    }, LONG_PRESS_MS);
  }

  function onKeyUp(msg) {
    const k = keyOf(msg.context);
    k.settings = Object.assign(k.settings, msg.payload.settings || {});
    if (k.longTimer) { clearTimeout(k.longTimer); k.longTimer = null; }
    if (msg.action === ACTIONS.timer || msg.action === ACTIONS.voice || msg.action === ACTIONS.mode || msg.action === ACTIONS.tag) return;
    if (holdMode(k.settings)) {
      const recipe = findRecipe(show, k.settings.action || slotAction(k.settings, "keydown"));
      if (recipe && isOnOffType(recipe.type)) fireHold(k, "off");
      return;
    }
    if (msg.action === ACTIONS.sw) {
      k.state = msg.payload.state || 0;
      fire(k, k.state ? "on" : "off", { state: String(k.state) });
      return;
    }
    const extra = {};
    if (msg.action === ACTIONS.indicator) extra.value = String(k.settings.value ?? "");
    fire(k, "keyup", extra);
  }

  function onDial(msg, slot, ticks) {
    const k = keyOf(msg.context);
    k.action = msg.action;
    k.settings = Object.assign(k.settings, msg.payload.settings || {});
    buttonId(k);
    const extra = {};
    if (ticks !== undefined) extra.ticks = String(ticks);
    if (msg.action === ACTIONS.controlDial) {
      if (ticks) {
        const step = Number(k.settings.step) || 1;
        const min = k.settings.min === "" || k.settings.min === undefined ? NaN : Number(k.settings.min);
        const max = k.settings.max === "" || k.settings.max === undefined ? NaN : Number(k.settings.max);
        let n = Number(k.settings.value);
        if (!Number.isFinite(n)) n = 0;
        n = clamp(n + ticks * step, min, max);
        k.settings.value = String(n);
        sendSd({ event: "setSettings", context: k.context, payload: k.settings });
        showDial(k);
      }
      extra.value = String(k.settings.value ?? "");
    }
    fire(k, slot, extra);
  }

  function pushInspector() {
    Object.keys(keys).forEach(function (c) {
      const actions = [];
      chosen(keys[c].settings).forEach(function (i) {
        const ws = sockets[i.id];
        if (ws && ws.readyState === 1) (ws._actions || []).forEach(function (a) { actions.push(a); });
      });
      const connections = instances().map(function (i) { return { id: i.id, connected: !!(sockets[i.id] && sockets[i.id].readyState === 1) }; });
      const selectedShow = chosen(keys[c].settings).map(function (i) { return sockets[i.id]; }).find(function (ws) { return ws && ws.readyState === 1 && ws._show; });
      sendSd({ event: "sendToPropertyInspector", context: c, action: keys[c].action, payload: { actions: actions, connections: connections, instances: instances(), settings: keys[c].settings, global: globalSettings, show: selectedShow ? selectedShow._show : { timers: [], modes: [], tags: [] } } });
    });
  }

  root.connectElgatoStreamDeckSocket = function (port, uuid, registerEvent, info) {
    pluginUUID = uuid;
    try {
      const parsed = typeof info === "string" ? JSON.parse(info) : info;
      lastDevices = (parsed && parsed.devices) || [];
    } catch (e) { lastDevices = []; }
    sd = new WebSocket("ws://127.0.0.1:" + port);
    sd.onopen = function () { sendSd({ event: registerEvent, uuid: uuid }); sendSd({ event: "getGlobalSettings", context: uuid }); };
    sd.onmessage = function (ev) {
      let msg; try { msg = JSON.parse(ev.data); } catch (e) { return; }
      const e = msg.event;
      if (e === "didReceiveGlobalSettings") {
        globalSettings = Object.assign({ instances: [], locale: "" }, msg.payload.settings || {});
        if (!Array.isArray(globalSettings.instances)) globalSettings.instances = [];
        ensureLocalInstance();
        connectAll();
        pushInspector();
      } else if (e === "willAppear") {
        const k = keyOf(msg.context);
        k.action = msg.action;
        k.settings = Object.assign({}, msg.payload.settings || {});
        k.state = msg.payload.state || 0;
        buttonId(k);
        if (k.settings.title) sendSd({ event: "setTitle", context: k.context, payload: { title: String(k.settings.title) } });
        if (k.settings.bgImage || k.settings.bgColor) applyBackground(k, k.settings.bgImage, k.settings.bgColor);
        if (msg.action === ACTIONS.indicator) drawIndicator(k);
        if (msg.action === ACTIONS.controlDial) showDial(k);
        paintKey(k);
      } else if (e === "willDisappear") {
        delete keys[msg.context];
      } else if (e === "didReceiveSettings") {
        const k = keyOf(msg.context);
        k.action = msg.action;
        k.settings = Object.assign(k.settings, msg.payload.settings || {});
        if (k.settings.title) sendSd({ event: "setTitle", context: k.context, payload: { title: String(k.settings.title) } });
        if (k.settings.bgImage || k.settings.bgColor) applyBackground(k, k.settings.bgImage, k.settings.bgColor);
        if (msg.action === ACTIONS.indicator) drawIndicator(k);
        if (msg.action === ACTIONS.controlDial) showDial(k);
        paintKey(k);
        pushInspector();
      } else if (e === "keyDown") onKeyDown(msg);
      else if (e === "keyUp") onKeyUp(msg);
      else if (e === "dialRotate") onDial(msg, (msg.payload.ticks || 0) >= 0 ? "rotateUp" : "rotateDown", msg.payload.ticks || 0);
      else if (e === "dialDown") onDial(msg, "dialPress");
      else if (e === "dialUp") onDial(msg, "dialRelease");
      else if (e === "touchTap") onDial(msg, msg.payload.hold ? "touchHold" : "touchTap");
      else if (e === "propertyInspectorDidAppear") {
        const k = keyOf(msg.context);
        k.action = msg.action;
        Object.keys(sockets).forEach(function (id) {
            ask(sockets[id], "GetShow").then(function (r) { takeShow(r, sockets[id]); }).catch(function () {});
          ask(sockets[id], "GetActions").then(function (r) { sockets[id]._actions = r.actions || []; pushInspector(); }).catch(function () {});
        });
        pushInspector();
      } else if (e === "sendToPlugin") {
        const p = msg.payload || {};
        if (p.command === "saveGlobal") {
          globalSettings = Object.assign(globalSettings, p.global || {});
          sendSd({ event: "setGlobalSettings", context: pluginUUID, payload: globalSettings });
          connectAll();
          pushInspector();
        } else if (p.command === "reconnect") {
          instances().forEach(function (inst) { const ws = sockets[inst.id]; if (ws) try { ws.close(); } catch (err) {} connectInstance(inst); });
        } else if (p.command === "test") {
          const k = keyOf(msg.context);
          const slot = p.slot || "keydown";
          const selected = slotAction(k.settings, slot);
          const reply = function (text) { sendSd({ event: "sendToPropertyInspector", context: k.context, action: k.action, payload: { testResult: text } }); };
          if (!selected) { reply("Choose a recipe first."); return; }
          const targets = chosen(k.settings);
          if (!targets.length) { reply("No Cuetra connection selected."); return; }
          const extra = { _slot: slot, sdButtonId: buttonId(k) };
          if (k.action === ACTIONS.sw) extra.state = slot === "on" ? "1" : "0";
          if (k.action === ACTIONS.indicator || k.action === ACTIONS.controlDial) extra.value = String(k.settings.value ?? "");
          if (k.action === ACTIONS.controlDial) extra.ticks = "0";
          Promise.all(targets.map(function (i) {
            return ask(sockets[i.id], "DoAction", { action: selected, args: mergeArgs(k, extra), buttonId: extra.sdButtonId });
          })).then(function () { reply("Cuetra accepted the interaction."); }).catch(function (err) { reply("Test failed: " + err.message); });
        } else if (p.command === "resetId") {
          const k = keyOf(msg.context);
          k.settings.buttonId = uuid();
          sendSd({ event: "setSettings", context: k.context, payload: k.settings });
          pushInspector();
        }
      }
    };
  };
})(typeof window !== "undefined" ? window : globalThis);
