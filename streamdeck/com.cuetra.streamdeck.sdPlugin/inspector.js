let websocket = null;
let uuid = "";
let action = "";
let settings = {};
let globalSettings = { instances: [], locale: "" };
let actions = [];
let show = { timers: [], modes: [], tags: [], recipes: [] };
let editingId = "";

function send(msg) { if (websocket && websocket.readyState === 1) websocket.send(JSON.stringify(msg)); }
function save() { send({ event: "setSettings", context: uuid, payload: settings }); }
function $(id) { return document.getElementById(id); }

function slot() {
  if (action === "com.cuetra.streamdeck.switch") return $("toggle").value;
  if (action === "com.cuetra.streamdeck.action-dial" || action === "com.cuetra.streamdeck.control-dial") return $("dialInteraction").value;
  return $("interaction").value;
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

function fillActions() {
  const current = settings.action || settings["action:keydown"] || {};
  fillSelect($("action"), current.id, $("recipeSearch").value);
  const s = slot();
  const slotPick = settings["action:" + s] || {};
  fillSelect($("slotAction"), slotPick.id, "");
  fillSelect($("switchAction"), slotPick.id, "");
}

function fillInstances() {
  const sel = $("instance");
  sel.innerHTML = "<option value=\"any\">Any connected Cuetra</option><option value=\"all\">All connected Cuetra instances</option>";
  (globalSettings.instances || []).forEach(function (i) {
    const o = document.createElement("option");
    o.value = i.id; o.textContent = i.name + " (" + i.host + ":" + i.port + ")";
    sel.appendChild(o);
  });
  sel.value = settings.instance || "any";
  const list = $("instanceList");
  list.innerHTML = "";
  (globalSettings.instances || []).forEach(function (i) {
    const row = document.createElement("div");
    row.className = "row";
    row.innerHTML = "<span style=\"flex:1\">" + i.name + " " + i.host + ":" + i.port + "</span>";
    const edit = document.createElement("button"); edit.type = "button"; edit.textContent = "Edit";
    edit.onclick = function () { editingId = i.id; $("instName").value = i.name; $("instHost").value = i.host; $("instPort").value = i.port; };
    const del = document.createElement("button"); del.type = "button"; del.textContent = "Remove";
    del.onclick = function () {
      globalSettings.instances = (globalSettings.instances || []).filter(function (x) { return x.id !== i.id; });
      send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
      fillInstances();
    };
    row.appendChild(edit); row.appendChild(del); list.appendChild(row);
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

function showKind() {
  const isSwitch = action === "com.cuetra.streamdeck.switch";
  const isDial = action === "com.cuetra.streamdeck.action-dial" || action === "com.cuetra.streamdeck.control-dial";
  const isTimer = action === "com.cuetra.streamdeck.timer";
  const isVoice = action === "com.cuetra.streamdeck.voice";
  const isMode = action === "com.cuetra.streamdeck.mode";
  const isTag = action === "com.cuetra.streamdeck.tag";
  const cuetra = isTimer || isVoice || isMode || isTag;
  $("recipeFields").hidden = cuetra;
  $("cuetraFields").hidden = !cuetra;
  $("timerFields").hidden = !isTimer;
  $("voiceFields").hidden = !isVoice;
  $("modeFields").hidden = !isMode;
  $("tagFields").hidden = !isTag;
  $("keyFields").hidden = isSwitch || isDial || cuetra;
  $("switchFields").hidden = !isSwitch;
  $("dialFields").hidden = !isDial;
  $("indicatorFields").hidden = action !== "com.cuetra.streamdeck.indicator";
  $("dialValueFields").hidden = action !== "com.cuetra.streamdeck.control-dial";
  $("press").hidden = cuetra || isDial;
  $("press").previousElementSibling.hidden = cuetra || isDial;
  fillNamed("timer", show.timers, "id", "name", settings.timer);
  fillNamed("mode", (show.modes || []).map(function (m) { return { id: m, name: m }; }), "id", "name", settings.mode);
  fillNamed("tag", (show.tags || []).map(function (t) { return { id: t.name, name: t.name + " (" + t.state + ")" }; }), "id", "name", settings.tag);
  $("autoArgs").textContent = isSwitch ? "Always sent: sdButtonId, state"
    : action === "com.cuetra.streamdeck.indicator" ? "Always sent: sdButtonId, value"
    : action === "com.cuetra.streamdeck.control-dial" ? "Always sent: sdButtonId, value, ticks"
    : "Always sent: sdButtonId";
  const n = actions.length;
  $("status").textContent = n ? (n + " recipes from Cuetra. Pick one from the list.") : "No recipes yet. Open Cuetra, turn Stream Deck on, then press Reconnect.";
}

function loadSlot() {
  const s = slot();
  $("args").value = settings["args:" + s] || settings.args || "";
  fillActions();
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
  settings.press = $("press").value || "press";
  settings.timer = $("timer").value;
  settings.timerPress = $("timerPress").value;
  settings.voiceAction = $("voiceAction").value;
  settings.mode = $("mode").value;
  settings.tag = $("tag").value;
  settings.action = picked($("action").value);
  settings["action:keydown"] = settings.action;
  if (action === "com.cuetra.streamdeck.switch") {
    settings["action:" + $("toggle").value] = $("switchAction").value ? picked($("switchAction").value) : settings.action;
  } else if (action === "com.cuetra.streamdeck.action-dial" || action === "com.cuetra.streamdeck.control-dial") {
    if ($("slotAction").value) settings["action:" + $("dialInteraction").value] = picked($("slotAction").value);
  } else if ($("interaction").value !== "keydown") {
    settings["action:" + $("interaction").value] = picked($("slotAction").value);
  }
  const s = slot();
  settings["args:" + s] = $("args").value;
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

function showSettings() {
  $("buttonId").value = settings.buttonId || "";
  $("title").value = settings.title || "";
  $("useLook").checked = settings.useLook !== "off";
  $("press").value = settings.press || "press";
  $("timerPress").value = settings.timerPress || "toggle";
  $("voiceAction").value = settings.voiceAction || "toggle";
  $("bgColor").value = settings.bgColor || "";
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
  fillInstances();
  showKind();
  loadSlot();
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
      actions = msg.payload.actions || actions;
      if (msg.payload.show) show = msg.payload.show;
      if (msg.payload.settings) settings = msg.payload.settings;
      if (msg.payload.global) globalSettings = msg.payload.global;
      showSettings();
    }
  };
}

["buttonId", "title", "bgColor", "bgImage", "instance", "args", "indicatorType", "value", "chartSteps", "textColor", "dialType", "dialValue", "min", "max", "step", "useLook", "press", "timer", "timerPress", "voiceAction", "mode", "tag"].forEach(function (id) {
  document.addEventListener("change", function (e) { if (e.target && e.target.id === id) { readForm(); save(); } });
});
$("recipeSearch").oninput = function () { fillActions(); };
$("interaction").onchange = $("toggle").onchange = $("dialInteraction").onchange = function () { loadSlot(); };
$("action").onchange = function () { readForm(); save(); };
$("slotAction").onchange = $("switchAction").onchange = function () { readForm(); save(); };
$("copyId").onclick = function () { $("buttonId").select(); document.execCommand("copy"); };
$("resetId").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "resetId" } }); };
$("test").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "test", slot: "keydown" } }); };
$("reconnect").onclick = function () { send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "reconnect" } }); };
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
$("exportBtn").onclick = function () { $("exportBox").value = JSON.stringify({ instances: globalSettings.instances || [], locale: globalSettings.locale || "" }, null, 2); };
$("importBtn").onclick = function () {
  try {
    const data = JSON.parse($("exportBox").value);
    globalSettings.instances = data.instances || [];
    globalSettings.locale = data.locale || "";
    send({ event: "sendToPlugin", action: action, context: uuid, payload: { command: "saveGlobal", global: globalSettings } });
    showSettings();
  } catch (e) { $("exportBox").value = "That JSON could not be read."; }
};
