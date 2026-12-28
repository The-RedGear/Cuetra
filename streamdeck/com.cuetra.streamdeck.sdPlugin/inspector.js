let websocket = null;
let uuid = "";
let action = "";
let settings = {};
let globalSettings = { instances: [], locale: "" };
let actions = [];
let show = { timers: [], modes: [], tags: [], recipes: [] };
let editingId = "";
let tab = "keydown";
let online = 0;
let listError = "";
let pane = "key";
let extraArgs = [];

function send(msg) { if (websocket && websocket.readyState === 1) websocket.send(JSON.stringify(msg)); }
function save() { send({ event: "setSettings", context: uuid, payload: settings }); }
function $(id) { return document.getElementById(id); }

function isSwitch() { return action === "com.cuetra.streamdeck.switch"; }
function isDial() { return action === "com.cuetra.streamdeck.action-dial" || action === "com.cuetra.streamdeck.control-dial"; }
function isCuetra() {
  return action === "com.cuetra.streamdeck.timer" || action === "com.cuetra.streamdeck.voice"
    || action === "com.cuetra.streamdeck.mode" || action === "com.cuetra.streamdeck.tag";
}

function slot() {
  if (isSwitch()) return tab === "on" || tab === "off" ? tab : "off";
  if (isDial()) return $("dialInteraction").value;
  return tab === "keyup" || tab === "longpress" ? tab : "keydown";
}

function recipeLabel(a) {
  const kind = a.type && a.type !== "Normal" ? " (" + a.type + (a.display ? " " + a.display : "") + ")" : "";
  return a.name + kind + (a.enabled === false ? " (off)" : "");
}

function fillSelect(sel, currentId, query) {
  const q = String(query || "").trim().toLowerCase();
  sel.innerHTML = "<option value=\"\">Pick a recipe</option>";
  const groups = {};
  actions.forEach(function (a) {
    const hay = ((a.group || "") + " " + (a.folder || "") + " " + a.name).toLowerCase();
    if (q && hay.indexOf(q) < 0) return;
    const g = a.group || "Recipes";
    (groups[g] = groups[g] || []).push(a);
  });
  Object.keys(groups).sort().forEach(function (g) {
    const og = document.createElement("optgroup");
    og.label = g;
    groups[g].forEach(function (a) {
      const o = document.createElement("option");
      o.value = a.id;
      o.textContent = recipeLabel(a);
      og.appendChild(o);
    });
    sel.appendChild(og);
  });
  sel.value = currentId || "";
}

function currentPick() {
  const s = slot();
  if (s === "keydown" || s === "dialPress") return settings["action:" + s] || settings.action || {};
  return settings["action:" + s] || {};
}

function fillActions() {
  fillSelect($("action"), currentPick().id, $("recipeSearch").value);
}

function fillInstances() {
  const sel = $("instance");
  sel.innerHTML = "<option value=\"any\">Any Connection</option><option value=\"all\">All Connections</option>";
  (globalSettings.instances || []).forEach(function (i) {
    const o = document.createElement("option");
    o.value = i.id; o.textContent = i.name + " (" + i.host + ":" + i.port + ")";
    sel.appendChild(o);
  });
  sel.value = settings.instance || "any";
  $("online").textContent = online + " Online";
  $("online").className = "online" + (online ? " ok" : "");
  const list = $("instanceList");
  list.innerHTML = "";
  (globalSettings.instances || []).forEach(function (i) {
    const row = document.createElement("div");
    row.className = "row";
    row.innerHTML = "<span>" + i.name + "</span><div class=\"inline\"><span class=\"grow\">" + i.host + ":" + i.port + "</span></div>";
    const edit = document.createElement("button"); edit.type = "button"; edit.textContent = "Edit";
    edit.onclick = function () { editingId = i.id; $("instName").value = i.name; $("instHost").value = i.host; $("instPort").value = i.port; };
    const del = document.createElement("button"); del.type = "button"; del.textContent = "Remove";
    del.onclick = function () {
      globalSettings.instances = (globalSettings.instances || []).filter(function (x) { return x.id !== i.id; });
      send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
      fillInstances();
    };
    row.lastChild.appendChild(edit); row.lastChild.appendChild(del); list.appendChild(row);
  });
}

function fillNamed(id, rows, valueKey, labelKey, current) {
  const sel = $(id);
  sel.innerHTML = "<option value=\"\">Pick one</option>";
  (rows || []).forEach(function (row) {
    const o = document.createElement("option");
    o.value = row[valueKey] || row;
    o.textContent = row[labelKey] || row;
    sel.appendChild(o);
  });
  sel.value = current || "";
}

function parseArgs(text) {
  const rows = [];
  String(text || "").split(/\r?\n/).forEach(function (line) {
    const t = line.trim();
    if (!t) return;
    const i = t.indexOf("=");
    if (i < 1) return;
    rows.push({ name: t.slice(0, i).trim(), value: t.slice(i + 1).trim() });
  });
  return rows;
}

function formatArgs(rows) {
  return rows.filter(function (r) { return r.name; }).map(function (r) { return r.name + "=" + (r.value || ""); }).join("\n");
}

function lockedArgs() {
  const rows = [{ type: "String", name: "sdButtonId", value: settings.buttonId || "", locked: true }];
  if (isSwitch()) rows.push({ type: "String", name: "state", value: "", locked: true });
  if (action === "com.cuetra.streamdeck.indicator") rows.push({ type: "String", name: "value", value: settings.value || "", locked: true });
  if (action === "com.cuetra.streamdeck.control-dial") {
    rows.push({ type: "String", name: "value", value: settings.value || "", locked: true });
    rows.push({ type: "String", name: "ticks", value: "", locked: true });
  }
  return rows;
}

function drawArgs() {
  const body = $("argRows");
  body.innerHTML = "";
  lockedArgs().concat(extraArgs).forEach(function (row, i) {
    const tr = document.createElement("tr");
    if (row.locked) {
      tr.innerHTML = "<td>String</td><td>" + row.name + "</td><td>" + (row.value || "") + "</td><td></td>";
    } else {
      const idx = i - lockedArgs().length;
      tr.innerHTML = "<td>String</td><td></td><td></td><td></td>";
      const name = document.createElement("input"); name.value = row.name || "";
      name.onchange = function () { extraArgs[idx].name = name.value; saveArgs(); };
      const value = document.createElement("input"); value.value = row.value || "";
      value.onchange = function () { extraArgs[idx].value = value.value; saveArgs(); };
      const del = document.createElement("button"); del.type = "button"; del.textContent = "x";
      del.onclick = function () { extraArgs.splice(idx, 1); saveArgs(); drawArgs(); };
      tr.children[1].appendChild(name);
      tr.children[2].appendChild(value);
      tr.children[3].appendChild(del);
    }
    body.appendChild(tr);
  });
}

function saveArgs() {
  settings["args:" + slot()] = formatArgs(extraArgs);
  if (slot() === "keydown") settings.args = settings["args:keydown"];
  save();
}

function loadArgs() {
  extraArgs = parseArgs(settings["args:" + slot()] || (slot() === "keydown" ? settings.args : "") || "");
  drawArgs();
}

function showKind() {
  const cuetra = isCuetra();
  $("recipeFields").hidden = cuetra;
  $("cuetraFields").hidden = !cuetra;
  $("timerFields").hidden = action !== "com.cuetra.streamdeck.timer";
  $("voiceFields").hidden = action !== "com.cuetra.streamdeck.voice";
  $("modeFields").hidden = action !== "com.cuetra.streamdeck.mode";
  $("tagFields").hidden = action !== "com.cuetra.streamdeck.tag";
  $("pressTabs").hidden = cuetra || isSwitch() || isDial();
  $("switchTabs").hidden = !isSwitch();
  $("dialRow").hidden = !isDial();
  $("holdRow").hidden = cuetra || isDial() || isSwitch() || action === "com.cuetra.streamdeck.indicator";
  $("indicatorFields").hidden = action !== "com.cuetra.streamdeck.indicator";
  $("dialValueFields").hidden = action !== "com.cuetra.streamdeck.control-dial";
  $("chartRow").hidden = $("indicatorType").value !== "sparkline";
  $("rangeRow").hidden = $("dialType").value === "text";
  fillNamed("timer", show.timers, "id", "name", settings.timer);
  fillNamed("mode", (show.modes || []).map(function (m) { return { id: m, name: m }; }), "id", "name", settings.mode);
  fillNamed("tag", (show.tags || []).map(function (t) { return { id: t.name, name: t.name + " (" + t.state + ")" }; }), "id", "name", settings.tag);
  const n = actions.length;
  if (listError && !n) $("status").textContent = "Connected, recipe list failed: " + listError;
  else if (!online) $("status").textContent = "Not connected";
  else if (!n && !cuetra) $("status").textContent = "No recipes yet";
  else $("status").textContent = "";
}

function showPane(next) {
  pane = next;
  $("keyPane").hidden = pane !== "key";
  $("globalPane").hidden = pane !== "global";
  $("ioPane").hidden = pane !== "io";
  $("backKey").hidden = pane === "key";
  $("globalOpen").hidden = pane !== "key";
}

function picked(id) {
  const a = actions.find(function (x) { return x.id === id; });
  return a ? { id: a.id, name: a.name } : {};
}

function readForm() {
  settings.buttonId = $("buttonId").value;
  settings.title = $("title").value;
  settings.bgColor = $("bgColor").value;
  settings.bgImage = $("bgImage").value;
  settings.instance = $("instance").value;
  settings.useLook = $("useLook").checked ? "on" : "off";
  settings.press = $("holdRelease").checked ? "hold" : "press";
  settings.timer = $("timer").value;
  settings.timerPress = $("timerPress").value;
  settings.voiceAction = $("voiceAction").value;
  settings.mode = $("mode").value;
  settings.tag = $("tag").value;
  const pick = picked($("action").value);
  settings["action:" + slot()] = pick;
  if (slot() === "keydown" || slot() === "dialPress") settings.action = pick;
  if (action === "com.cuetra.streamdeck.indicator") {
    settings.indicatorType = $("indicatorType").value;
    settings.value = $("value").value;
    settings.chartSteps = $("chartSteps").value;
    settings.textColor = $("textColor").value;
  }
  if (action === "com.cuetra.streamdeck.control-dial") {
    settings.dialType = $("dialType").value;
    settings.value = $("dialValue").value;
    settings.min = $("min").value;
    settings.max = $("max").value;
    settings.step = $("step").value;
  }
}

function markTabs() {
  [$("pressTabs"), $("switchTabs")].forEach(function (box) {
    Array.prototype.forEach.call(box.querySelectorAll("button"), function (b) {
      b.className = b.getAttribute("data-slot") === tab ? "on" : "";
    });
  });
}

function showSettings() {
  $("buttonId").value = settings.buttonId || "";
  $("title").value = settings.title || "";
  $("useLook").checked = settings.useLook !== "off";
  $("holdRelease").checked = settings.press === "hold";
  $("timerPress").value = settings.timerPress || "toggle";
  $("voiceAction").value = settings.voiceAction || "toggle";
  $("bgColor").value = settings.bgColor || "#1a1a1a";
  $("bgImage").value = settings.bgImage || "";
  $("indicatorType").value = settings.indicatorType || "value";
  $("value").value = settings.value || "";
  $("chartSteps").value = settings.chartSteps || "10";
  $("textColor").value = settings.textColor || "#ffffff";
  $("dialType").value = settings.dialType || "indicator";
  $("dialValue").value = settings.value || "0";
  $("min").value = settings.min || "";
  $("max").value = settings.max || "";
  $("step").value = settings.step || "1";
  $("locale").value = globalSettings.locale || "";
  if (isSwitch() && tab !== "on" && tab !== "off") tab = "off";
  if (!isSwitch() && !isDial() && tab !== "keyup" && tab !== "longpress") tab = "keydown";
  markTabs();
  fillInstances();
  showKind();
  fillActions();
  loadArgs();
}

function connectElgatoStreamDeckSocket(inPort, inUUID, inRegisterEvent, inInfo, inActionInfo) {
  uuid = inUUID;
  try { action = JSON.parse(inActionInfo).action; } catch (e) { action = ""; }
  try { settings = JSON.parse(inActionInfo).payload.settings || {}; } catch (e) { settings = {}; }
  websocket = new WebSocket("ws://127.0.0.1:" + inPort);
  websocket.onopen = function () {
    send({ event: inRegisterEvent, uuid: inUUID });
    send({ event: "getSettings", context: uuid });
    send({ event: "getGlobalSettings", context: uuid });
    showKind();
    showSettings();
  };
  websocket.onmessage = function (evt) {
    const msg = JSON.parse(evt.data);
    if (msg.event === "didReceiveSettings") { settings = msg.payload.settings || {}; showSettings(); }
    if (msg.event === "didReceiveGlobalSettings") { globalSettings = msg.payload.settings || { instances: [] }; showSettings(); }
    if (msg.event === "sendToPropertyInspector") {
      const next = msg.payload.actions || [];
      const fromShow = (msg.payload.show && msg.payload.show.recipes) || [];
      actions = next.length ? next : fromShow;
      if (msg.payload.show) show = msg.payload.show;
      if (msg.payload.settings) settings = msg.payload.settings;
      if (msg.payload.global) globalSettings = msg.payload.global;
      if (msg.payload.online !== undefined) online = msg.payload.online;
      listError = msg.payload.error || "";
      showSettings();
    }
  };
}

["title", "bgColor", "bgImage", "instance", "indicatorType", "value", "chartSteps", "textColor", "dialType", "dialValue", "min", "max", "step", "useLook", "holdRelease", "timer", "timerPress", "voiceAction", "mode", "tag"].forEach(function (id) {
  document.addEventListener("change", function (e) { if (e.target && e.target.id === id) { readForm(); save(); showKind(); } });
});
$("recipeSearch").oninput = function () { fillActions(); };
$("dialInteraction").onchange = function () { tab = $("dialInteraction").value; fillActions(); loadArgs(); };
$("action").onchange = function () { readForm(); save(); };
$("copyId").onclick = function () { $("buttonId").select(); document.execCommand("copy"); };
$("resetId").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "resetId" } }); };
$("test").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "test", slot: slot() } }); };
$("clearAction").onclick = function () { $("action").value = ""; readForm(); save(); fillActions(); };
$("addArg").onclick = function () { extraArgs.push({ name: "", value: "" }); drawArgs(); };
$("reconnect").onclick = $("reconnectGlobal").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "reconnect" } }); };
$("globalOpen").onclick = function () { showPane("global"); };
$("backKey").onclick = function () { showPane("key"); };
$("importOpen").onclick = function () { $("exportBox").value = ""; showPane("io"); };
$("exportBtn").onclick = function () {
  $("exportBox").value = JSON.stringify({ instances: globalSettings.instances || [], locale: globalSettings.locale || "" }, null, 2);
  showPane("io");
};
$("pressTabs").onclick = $("switchTabs").onclick = function (e) {
  const b = e.target.closest("button");
  if (!b) return;
  tab = b.getAttribute("data-slot");
  markTabs();
  fillActions();
  loadArgs();
};
$("saveInst").onclick = function () {
  const inst = { id: editingId || ("i" + Date.now()), name: $("instName").value || "Cuetra", host: $("instHost").value || "127.0.0.1", port: Number($("instPort").value) || 8059 };
  const list = (globalSettings.instances || []).filter(function (i) { return i.id !== inst.id; });
  list.push(inst);
  globalSettings.instances = list;
  editingId = "";
  send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
  fillInstances();
};
$("saveGlobal").onclick = function () {
  globalSettings.locale = $("locale").value;
  send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
};
$("importBtn").onclick = function () {
  try {
    const data = JSON.parse($("exportBox").value);
    globalSettings.instances = data.instances || [];
    globalSettings.locale = data.locale || "";
    send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
    showPane("key");
    showSettings();
  } catch (e) { $("exportBox").value = "That JSON could not be read."; }
};
