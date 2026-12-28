"use strict";
let websocket, uuid = "", action = "", settings = {}, globalSettings = { instances: [] };
let actions = [], show = {}, connections = [], editingId = "", activeSlot = "keydown";
const $ = id => document.getElementById(id);
const kind = () => action.split(".").pop();
const isDial = () => ["action-dial", "control-dial"].includes(kind());
const isControl = () => ["timer", "voice", "mode", "tag"].includes(kind());
const send = msg => { if (websocket && websocket.readyState === 1) websocket.send(JSON.stringify(msg)); };
const command = (name, extra = {}) => send({ event: "sendToPlugin", action, context: uuid, payload: { command: name, ...extra } });
const save = () => send({ event: "setSettings", context: uuid, payload: settings });
function binding(s = settings, slot = activeSlot) {
  if (Object.prototype.hasOwnProperty.call(s, "action:" + slot)) return s["action:" + slot];
  return ["keydown", "on", "off", "dialPress"].includes(slot) ? s.action || {} : {};
}
function setBinding(recipe) {
  settings["action:" + activeSlot] = recipe;
  if (activeSlot === "keydown" || activeSlot === "dialPress" || (activeSlot === "on" && !settings.action)) settings.action = recipe;
  save(); renderSelection(); renderRecipes();
}
function options(id, rows, current, placeholder) {
  const el = $(id); el.replaceChildren();
  if (placeholder) el.add(new Option(placeholder, ""));
  rows.forEach(r => el.add(new Option(r.label, r.value)));
  if (current && !rows.some(r => r.value === current)) el.add(new Option("Unavailable: " + current, current));
  el.value = current || "";
}
function slots() {
  if (kind() === "switch") return [["on", "Switch on"], ["off", "Switch off"]];
  if (isDial()) return [["dialPress", "Press"], ["rotateUp", "Turn clockwise"], ["rotateDown", "Turn counterclockwise"], ["dialRelease", "Release"], ["touchTap", "Touch tap"], ["touchHold", "Touch hold"]];
  return [["keydown", "Press"], ["longpress", "Long press"], ["keyup", "Release"]];
}
function renderRecipes() {
  const root = $("recipeResults"), query = $("recipeSearch").value.trim().toLowerCase();
  const focusedId = root.contains(document.activeElement) ? document.activeElement.getAttribute("data-recipe") : null;
  root.replaceChildren();
  const unique = [...new Map(actions.map(r => [r.id, r])).values()];
  const rows = unique.filter(r => [r.name, r.group, r.folder, r.type].join(" ").toLowerCase().includes(query));
  rows.sort((a,b) => [a.group,a.folder,a.name].join("/").localeCompare([b.group,b.folder,b.name].join("/")));
  let lastGroup;
  rows.forEach(r => {
    const group = [r.group || "Recipes", r.folder].filter(Boolean).join(" / ");
    if (group !== lastGroup) { const h = document.createElement("div"); h.className = "group"; h.textContent = group; root.append(h); lastGroup = group; }
    const button = document.createElement("button"); button.type = "button"; button.className = "recipe"; button.setAttribute("aria-pressed", String(binding().id === r.id)); button.setAttribute("data-recipe", r.id);
    const dot = document.createElement("span"); dot.className = "swatch"; if (/^#[0-9a-f]{6}$/i.test(r.lookColor || r.color || "")) dot.style.setProperty("--swatch", r.lookColor || r.color);
    const text = document.createElement("span"); text.textContent = r.name;
    const meta = document.createElement("small"); meta.textContent = [r.type || "Normal", r.display, r.enabled === false ? "Disabled" : ""].filter(Boolean).join(" · "); text.append(meta);
    button.append(dot, text); button.onclick = () => setBinding({ id: r.id, name: r.name }); root.append(button);
    if (focusedId === r.id) button.focus();
  });
  if (!rows.length) { const empty = document.createElement("p"); empty.className = "empty"; empty.textContent = query ? "No matching recipes. Your selection is unchanged." : "No recipes available. Check your connection or create a recipe in Cuetra."; root.append(empty); }
}
function renderSelection() {
  const picked = binding(), live = actions.find(r => r.id === picked.id);
  $("selectedName").textContent = live?.name || picked.name || "Choose a recipe";
  $("selectedMeta").textContent = live ? [live.group, live.folder, live.type, live.display].filter(Boolean).join(" / ") : picked.id ? "Recipe unavailable. The saved assignment is preserved." : "Pick one from the list above.";
  $("clearRecipe").disabled = !picked.id; $("test").disabled = !picked.id;
}
function argumentRow(name = "", value = "") {
  const row = document.createElement("div"); row.className = "argrow";
  const key = document.createElement("input"), val = document.createElement("input"), remove = document.createElement("button");
  key.placeholder = "Name"; key.setAttribute("aria-label", "Argument name"); key.value = name;
  val.placeholder = "Value"; val.setAttribute("aria-label", "Argument value"); val.value = value;
  remove.textContent = "×"; remove.className = "quiet"; remove.setAttribute("aria-label", "Remove argument");
  key.onchange = val.onchange = saveArguments; remove.onclick = () => { row.remove(); saveArguments(); };
  row.append(key,val,remove); $("argumentRows").append(row); return key;
}
function saveArguments() {
  const rows = [...$("argumentRows").children].map(r => [...r.querySelectorAll("input")].map(i => i.value));
  if (rows.some(([k]) => k.includes("=") || /[\r\n]/.test(k))) { $("message").textContent = "Argument names cannot contain = or line breaks."; return; }
  const keys = rows.filter(([k]) => k.trim()).map(([k]) => k.trim());
  if (new Set(keys).size !== keys.length) { $("message").textContent = "Each argument needs a unique name."; return; }
  settings["args:" + activeSlot] = rows.filter(([k]) => k.trim()).map(([k,v]) => k.trim() + "=" + v).join("\n"); save(); $("message").textContent = "";
}
function renderArguments() {
  $("argumentRows").replaceChildren();
  const text = Object.prototype.hasOwnProperty.call(settings, "args:" + activeSlot) ? settings["args:" + activeSlot] : settings.args || "";
  String(text).split(/\r?\n/).forEach(line => { const i = line.indexOf("="); if(i > 0) argumentRow(line.slice(0,i),line.slice(i+1)); });
}
function renderStatus() {
  const selected = settings.instance || "any";
  const relevant = connections.filter(i => selected === "any" || selected === "all" || i.id === selected);
  const connected = relevant.filter(i => i.connected).length;
  $("status").textContent = connected ? connected + " connected" : "Disconnected";
}
function renderInstances() {
  options("instance", [{ value:"any",label:"Any connected Cuetra" },{value:"all",label:"All connected instances"},...(globalSettings.instances || []).map(i => ({value:i.id,label:i.name}))],settings.instance || "any");
  const list = $("instanceList"); list.replaceChildren();
  (globalSettings.instances || []).forEach(i => {
    const row = document.createElement("div"); row.className = "connection";
    const title = document.createElement("strong"); title.textContent = i.name;
    const address = document.createElement("small"); address.textContent = i.host + ":" + i.port;
    const bar = document.createElement("div"); bar.className = "toolbar";
    const edit = document.createElement("button"); edit.textContent = "Edit"; edit.className = "quiet";
    edit.onclick = () => { editingId = i.id; $("instName").value = i.name; $("instHost").value = i.host; $("instPort").value = i.port; $("saveInst").textContent = "Save connection"; $("cancelInst").hidden = false; };
    const remove = document.createElement("button"); remove.textContent = "Remove"; remove.className = "quiet";
    remove.onclick = () => { globalSettings.instances = globalSettings.instances.filter(x => x.id !== i.id); command("saveGlobal",{global:globalSettings}); renderInstances(); };
    bar.append(edit,remove); row.append(title,address,bar); list.append(row);
  }); renderStatus();
}
function renderLive() {
  renderRecipes(); renderSelection(); renderStatus();
  if (!$("timer").matches(":focus")) options("timer",(show.timers || []).map(t => ({value:t.id,label:t.name + (t.display ? " · " + t.display : "")})),settings.timer,"Choose a timer");
  if (!$("mode").matches(":focus")) options("mode",(show.modes || []).map(m => ({value:m,label:m})),settings.mode,"Choose a mode");
  if (!$("tag").matches(":focus")) options("tag",(show.tags || []).map(t => ({value:t.name,label:t.name + " · " + t.state})),settings.tag,"Choose a tag");
}
function displayVisibility() {
  $("chartField").hidden = kind() !== "indicator" || settings.indicatorType !== "sparkline";
  $("dialRange").hidden = kind() !== "control-dial" || settings.dialType === "text";
}
function hydrate() {
  const available = slots(); if (!available.some(([s]) => s === activeSlot)) activeSlot = available[0][0];
  options("interaction",available.map(([value,label]) => ({value,label})),activeSlot);
  $("recipeFields").hidden = isControl(); $("cuetraFields").hidden = !isControl();
  ["timer","voice","mode","tag"].forEach(k => $(k + "Fields").hidden = kind() !== k);
  $("pressField").hidden = isDial() || kind() === "switch" || isControl();
  $("displaySettings").hidden = !["indicator","control-dial"].includes(kind()); $("textColorField").hidden = kind() !== "indicator";
  const styles = kind() === "control-dial" ? [["indicator","Value indicator"],["value","Value"],["text","Text"]] : [["value","Value"],["text","Text"],["sparkline","Sparkline chart"]];
  options("displayType",styles.map(([value,label]) => ({value,label})),settings[kind() === "control-dial" ? "dialType" : "indicatorType"] || styles[0][0]);
  const defaults = {press:"press",timerPress:"toggle",voiceAction:"toggle",chartSteps:"10",textColor:"#ffffff",step:"1"};
  ["buttonId","title","bgColor","bgImage","press","timerPress","voiceAction","value","chartSteps","textColor","min","max","step"].forEach(id => { if (document.activeElement !== $(id)) $(id).value = settings[id] ?? defaults[id] ?? ""; });
  $("useLook").checked = settings.useLook !== "off";
  if (document.activeElement !== $("locale")) $("locale").value = globalSettings.locale || "";
  $("autoArgs").textContent = "Automatically sent: sdButtonId" + (kind() === "switch" ? ", state" : kind() === "control-dial" ? ", value, ticks" : kind() === "indicator" ? ", value" : "");
  renderInstances(); renderLive();
  if (!$("argumentRows").contains(document.activeElement)) renderArguments();
  displayVisibility();
}
function connectElgatoStreamDeckSocket(port, id, registerEvent, info, actionInfo) {
  uuid = id; const data = JSON.parse(actionInfo); action = data.action; settings = data.payload.settings || {};
  activeSlot = slots()[0][0]; hydrate(); websocket = new WebSocket("ws://127.0.0.1:" + port);
  websocket.onopen = () => { send({event:registerEvent,uuid}); send({event:"getSettings",context:uuid}); send({event:"getGlobalSettings",context:uuid}); };
  websocket.onclose = () => { $("status").textContent = "Stream Deck disconnected"; };
  websocket.onmessage = event => {
    let msg; try { msg = JSON.parse(event.data); } catch { $("message").textContent = "Cuetra sent an unreadable update."; return; }
    const p = msg.payload || {};
    if (msg.event === "didReceiveSettings") { settings = p.settings || {}; hydrate(); }
    if (msg.event === "didReceiveGlobalSettings") { globalSettings = p.settings || {instances:[]}; renderInstances(); }
    if (msg.event === "sendToPropertyInspector") {
      if (p.actions) actions = p.actions; if (p.show) show = p.show; if (p.connections) connections = p.connections;
      if (p.settings && p.settings.value !== undefined && document.activeElement !== $("value")) { settings.value = p.settings.value; $("value").value = settings.value; }
      if (p.global && JSON.stringify(p.global) !== JSON.stringify(globalSettings)) { globalSettings = p.global; renderInstances(); }
      if (p.testResult) $("testResult").textContent = p.testResult;
      renderLive();
    }
  };
}
["buttonId","title","bgColor","bgImage","press","timer","timerPress","voiceAction","mode","tag","value","chartSteps","textColor","min","max","step"].forEach(id => $(id).onchange = () => {
  if (!$(id).checkValidity()) { $(id).reportValidity(); return; } settings[id] = $(id).value; save();
});
$("instance").onchange = () => { settings.instance = $("instance").value; save(); renderStatus(); };
$("useLook").onchange = () => { settings.useLook = $("useLook").checked ? "on" : "off"; save(); };
$("displayType").onchange = () => { settings[kind() === "control-dial" ? "dialType" : "indicatorType"] = $("displayType").value; save(); displayVisibility(); };
$("interaction").onchange = () => { activeSlot = $("interaction").value; renderSelection(); renderRecipes(); renderArguments(); $("testResult").textContent = ""; };
$("recipeSearch").oninput = renderRecipes; $("clearRecipe").onclick = () => setBinding({});
$("addArgument").onclick = () => argumentRow().focus();
$("test").onclick = () => { $("testResult").textContent = "Sending..."; command("test",{slot:activeSlot}); };
$("copyId").onclick = async () => { try { await navigator.clipboard.writeText($("buttonId").value); $("message").textContent = "Button ID copied."; } catch { $("buttonId").select(); $("message").textContent = "Press Ctrl+C to copy the selected ID."; } };
$("resetId").onclick = () => { settings.buttonId = crypto.randomUUID(); $("buttonId").value = settings.buttonId; save(); };
$("reconnect").onclick = () => { $("status").textContent = "Reconnecting..."; command("reconnect"); };
$("cancelInst").onclick = () => { editingId = ""; $("instanceForm").reset(); $("saveInst").textContent = "Add connection"; $("cancelInst").hidden = true; };
$("instanceForm").onsubmit = e => {
  e.preventDefault();
  const instance = {id:editingId || crypto.randomUUID(),name:$("instName").value.trim(),host:$("instHost").value.trim(),port:Number($("instPort").value)};
  if (!instance.name || !instance.host || !Number.isInteger(instance.port) || instance.port < 1 || instance.port > 65535) { $("message").textContent = "Enter a name, host and port from 1 to 65535."; return; }
  globalSettings.instances = [...(globalSettings.instances || []).filter(i => i.id !== instance.id),instance]; command("saveGlobal",{global:globalSettings}); $("cancelInst").click(); renderInstances();
};
$("locale").onchange = () => { try { new Intl.NumberFormat($("locale").value || undefined); globalSettings.locale = $("locale").value; command("saveGlobal",{global:globalSettings}); } catch { $("message").textContent = "Use a number locale such as en-US."; } };
$("exportBtn").onclick = () => { $("exportBox").value = JSON.stringify(globalSettings,null,2); };
$("importBtn").onclick = () => {
  try {
    const data = JSON.parse($("exportBox").value);
    if (!Array.isArray(data.instances) || data.instances.some(i => !i || typeof i.id !== "string" || !i.id || typeof i.name !== "string" || typeof i.host !== "string" || !i.host.trim() || !Number.isInteger(i.port) || i.port < 1 || i.port > 65535) || new Set(data.instances.map(i => i.id)).size !== data.instances.length) throw Error();
    new Intl.NumberFormat(data.locale || undefined); globalSettings = {instances:data.instances,locale:data.locale || ""}; command("saveGlobal",{global:globalSettings}); renderInstances(); $("locale").value = globalSettings.locale; $("message").textContent = "Connections imported.";
  } catch { $("message").textContent = "Import failed. Check the connection names, hosts, unique IDs and ports. Existing connections were kept."; }
};
