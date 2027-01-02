// Cuetra's JavaScript runner, script contract version 1, for Node.js 18 or later.
//
// Cuetra starts this with "node -e <this file>" for every Run JavaScript step. It talks to Cuetra in
// JSON lines, exactly like the Python runner: the first line in is the job (code, variables, simulated,
// recipe name); every line out is one message. The recipe's code runs with these ready to use:
//
//   args     the run's variables, like an object. Changing it changes the recipe's variables.
//   cuetra   log(text), say(text), step(kind, {settings}), stop(), get(name), set(name, value),
//            simulated, recipe, version.
//   StopRecipe, StepFailed   the errors cuetra.stop() and a failed step throw.
//
// The code runs inside an async function, so await works (for fetch, for example). console.log goes
// to Activity, console.error and console.warn as warnings. Steps run one at a time and wait for their answer.
"use strict";
const fs = require("fs");
const vm = require("vm");

function send(message) {
  const text = JSON.stringify(message) + "\n";
  const bytes = Buffer.from(text, "utf8");
  let at = 0;
  while (at < bytes.length) at += fs.writeSync(1, bytes, at, bytes.length - at);
}

// Reads one line from Cuetra, waiting for it. Node has no blocking readline, so read the pipe directly.
let pending = Buffer.alloc(0);
function readLine() {
  const chunk = Buffer.alloc(65536);
  for (;;) {
    const nl = pending.indexOf(10);
    if (nl >= 0) {
      const line = pending.subarray(0, nl).toString("utf8");
      pending = pending.subarray(nl + 1);
      return line;
    }
    let n;
    try { n = fs.readSync(0, chunk, 0, chunk.length, null); }
    catch (e) { if (e.code === "EAGAIN") continue; if (e.code === "EOF") return null; throw e; }
    if (n === 0) return pending.length ? (() => { const l = pending.toString("utf8"); pending = Buffer.alloc(0); return l; })() : null;
    pending = Buffer.concat([pending, chunk.subarray(0, n)]);
  }
}

class StopRecipe extends Error { constructor() { super("the recipe was stopped"); this.name = "StopRecipe"; } }
class StepFailed extends Error { constructor(message) { super(message); this.name = "StepFailed"; } }
class ExitCalled extends Error { constructor(code) { super("The code called process.exit(" + code + ")."); this.name = "ExitCalled"; this.exitCode = code; } }

function plain(value) {
  if (value === null || value === undefined) return null;
  if (typeof value === "string" || typeof value === "boolean") return value;
  if (typeof value === "number") return Number.isFinite(value) ? value : String(value);
  if (typeof value === "bigint") return value.toString();
  if (typeof value === "object") { try { return JSON.stringify(value); } catch { return String(value); } }
  return String(value);
}

function main() {
  const job = JSON.parse(readLine() || "{}");
  const values = Object.assign(Object.create(null), job.vars || {});
  let changed = Object.create(null);
  const take = () => { const c = changed; changed = Object.create(null); return c; };
  // Names are matched without regard to capitals, like everywhere else in Cuetra.
  const key = (name) => Object.keys(values).find(k => k.toLowerCase() === String(name).toLowerCase()) ?? String(name);
  const args = new Proxy(values, {
    get: (t, name) => typeof name === "string" ? t[key(name)] : undefined,
    set: (t, name, value) => { const k = key(name); t[k] = plain(value); changed[k] = t[k]; return true; },
    deleteProperty: (t, name) => { const k = key(name); delete t[k]; changed[k] = null; return true; },
    has: (t, name) => typeof name === "string" && key(name) in t,
  });
  let next = 0;
  const cuetra = Object.freeze({
    version: 1,
    simulated: !!job.simulated,
    recipe: job.recipe || "",
    get: (name, fallback) => { const v = args[name]; return v === undefined ? fallback : v; },
    set: (name, value) => { args[name] = value; },
    log: (text) => send({ op: "log", text: String(text) }),
    say: (text) => cuetra.step("chat.send", { text: String(text) }),
    stop: () => { throw new StopRecipe(); },
    step: (kind, settings) => {
      next += 1;
      const out = {};
      for (const [k, v] of Object.entries(settings || {})) if (v !== null && v !== undefined) out[k] = typeof v === "boolean" ? String(v) : String(v);
      send({ op: "step", id: next, kind: String(kind), args: out, vars: take() });
      const line = readLine();
      const reply = line ? JSON.parse(line) : {};
      for (const [k, v] of Object.entries(reply.vars || {})) { if (v === null) delete values[key(k)]; else values[key(k)] = v; }
      if (!reply.ok) throw new StepFailed(reply.error || "the step failed");
      if (reply.stop) throw new StopRecipe();
    },
  });

  const print = (stream) => (...parts) => {
    const text = parts.map(p => typeof p === "string" ? p : (() => { try { return JSON.stringify(p); } catch { return String(p); } })()).join(" ");
    for (const line of text.split("\n")) send({ op: "print", stream, text: line });
  };
  console.log = console.info = console.debug = print("out");
  console.warn = console.error = print("err");
  process.exit = (code) => { throw new ExitCalled(code ?? 0); };

  const lineOf = (error) => {
    const m = /<recipe>:(\d+)/.exec(String(error && error.stack || ""));
    return m ? Number(m[1]) : null;
  };

  let fn;
  try {
    // The wrapper sits on line 1 before the code, so line numbers match what the streamer wrote.
    const script = new vm.Script("(async (args, cuetra, StopRecipe, StepFailed) => {" + (job.code || "") + "\n})", { filename: "<recipe>" });
    fn = script.runInThisContext();
  } catch (e) {
    send({ op: "error", line: lineOf(e), message: "SyntaxError: " + e.message });
    return;
  }
  send({ op: "start" });   // compiled: Stop after counts from here
  fn(args, cuetra, StopRecipe, StepFailed).then(
    () => send({ op: "done", vars: take(), stop: false }),
    (e) => {
      if (e instanceof StopRecipe) send({ op: "done", vars: take(), stop: true });
      else if (e instanceof ExitCalled && (e.exitCode === 0 || e.exitCode === undefined)) send({ op: "done", vars: take(), stop: false });
      else send({ op: "error", line: e instanceof ExitCalled ? null : lineOf(e), message: e instanceof ExitCalled ? e.message : (e && e.name ? e.name + ": " + e.message : String(e)) });
    });
}

main();
