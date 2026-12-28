// Exercise the shipped inspector script with Stream Deck messages and DOM events.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const pluginDir = path.join(__dirname, '../streamdeck/com.cuetra.streamdeck.sdPlugin');
const html = fs.readFileSync(path.join(pluginDir, 'inspector.html'), 'utf8');
class Element {
  constructor(tag = 'div') { this.tag = tag; this.children = []; this.value = ''; this.style = {setProperty(){}}; this.attributes = {}; }
  append(...items) { items.forEach(x => { x.parent = this; this.children.push(x); }); }
  replaceChildren(...items) { this.children = []; this.append(...items); }
  add(item) { this.append(item); }
  setAttribute(k,v) { this.attributes[k] = v; }
  getAttribute(k) { return this.attributes[k]; }
  querySelectorAll(tag) { return this.children.filter(c => c.tag === tag); }
  remove() { this.parent.children = this.parent.children.filter(c => c !== this); }
  matches() { return false; }
  contains(item) { return this === item || this.children.some(c => c.contains(item)); }
  checkValidity() { return true; }
  focus() {}
  click() { this.onclick?.(); }
  reset() {}
}
function inspector(type, initial = {}) {
  const elements = Object.fromEntries([...html.matchAll(/id="([^"]+)"/g)].map(m => [m[1],new Element()]));
  let ws;
  class Socket {
    constructor() { this.readyState = 1; this.sent = []; ws = this; }
    send(text) { this.sent.push(JSON.parse(text)); }
  }
  const ctx = vm.createContext({ document:{getElementById:id => { assert.ok(elements[id],id); return elements[id]; },createElement:tag => new Element(tag)},Option:class extends Element {constructor(text,value){super('option');this.textContent=text;this.value=value;}},WebSocket:Socket,Intl,crypto:{randomUUID:() => 'new-id'},navigator:{},console });
  vm.runInContext(fs.readFileSync(path.join(pluginDir,'inspector.js'),'utf8'),ctx);
  ctx.connectElgatoStreamDeckSocket(1,'key','registerPropertyInspector','{}',JSON.stringify({action:'com.cuetra.streamdeck.' + type,payload:{settings:initial}}));
  ws.onopen();
  const update = payload => ws.onmessage({data:JSON.stringify({event:'sendToPropertyInspector',payload})});
  const run = code => vm.runInContext(code,ctx);
  const change = (id,value) => { elements[id].value = value; elements[id].onchange(); };
  return {elements,ws,update,run,change};
}
const recipes = [{id:'a',name:'Airhorn',group:'Sounds',folder:'Effects',type:'Normal'},{id:'b',name:'Lights',group:'Studio',type:'Switch',display:'On',lookColor:'#ff6b4a'}];
const deck = inspector('action',{action:{id:'a',name:'Airhorn'},'action:keyup':{id:'b',name:'Lights'},args:'legacy=1'});
deck.update({actions:recipes,connections:[{id:'local',connected:true}]});
deck.elements.recipeSearch.value = 'not a match'; deck.elements.recipeSearch.oninput();
deck.change('title','New title');
assert.equal(deck.run('settings.action.id'),'a','search and unrelated edits must preserve assignment');
assert.equal(deck.run('settings["action:keyup"].id'),'b');
deck.elements.title.value = 'Uncommitted typing';
deck.update({actions:recipes,show:{timers:[]}});
assert.equal(deck.elements.title.value,'Uncommitted typing','live updates must not replace typing');
assert.equal(deck.elements.status.textContent,'1 connected');
deck.update({actions:[]});
assert.equal(deck.elements.status.textContent,'1 connected','empty show is still connected');
assert.equal(deck.run('settings.action.id'),'a','unavailable recipe must be retained');
deck.change('interaction','keyup'); deck.elements.test.click();
assert.equal(deck.ws.sent.at(-1).payload.slot,'keyup');
deck.elements.clearRecipe.click();
assert.equal(deck.run('Object.keys(binding()).length'),0);
assert.equal(deck.run('settings.action.id'),'a','clearing release must not clear press');
deck.change('interaction','keydown');
deck.elements.argumentRows.children[0].children[2].click();
assert.equal(deck.run('settings["args:keydown"]'),'','empty override must be saved');
const dial = inspector('control-dial'); dial.update({actions:recipes});
assert.equal(dial.elements.recipeFields.hidden,false);
assert.equal(dial.elements.interaction.children.length,6);
for (const slot of ['dialPress','rotateUp','rotateDown','dialRelease','touchTap','touchHold']) {
  dial.change('interaction',slot); dial.run('setBinding({id:"b",name:"Lights"})');
  dial.elements.test.click(); assert.equal(dial.ws.sent.at(-1).payload.slot,slot);
}
assert.equal(dial.run('settings["action:rotateUp"].id'),'b');
const toggle = inspector('switch',{action:{id:'a',name:'Airhorn'}});
toggle.change('interaction','off'); toggle.run('setBinding({id:"b",name:"Lights"})');
toggle.change('title','Switch title');
assert.equal(toggle.run('settings["action:off"].id'),'b');
assert.equal(toggle.run('binding(settings,"on").id'),'a','legacy on fallback retained');
toggle.elements.clearRecipe.click(); assert.equal(toggle.run('Object.keys(binding()).length'),0);
const globals = {instances:[{id:'local',name:'<img onerror=alert(1)>',host:'127.0.0.1',port:8059}]};
deck.update({global:globals});
assert.equal(deck.elements.instanceList.children[0].children[0].textContent,globals.instances[0].name);
deck.elements.exportBox.value = '{"instances":[{"id":"broken","port":0}]}'; deck.elements.importBtn.click();
assert.equal(deck.run('globalSettings.instances[0].id'),'local','invalid import preserves connections');
deck.elements.exportBox.value = JSON.stringify(globals); deck.elements.importBtn.click();
assert.equal(deck.elements.message.textContent,'Connections imported.');
for (const type of ['timer','voice','mode','tag']) { const control = inspector(type); assert.equal(control.elements.recipeFields.hidden,true); assert.equal(control.elements[type+'Fields'].hidden,false); }
console.log('Inspector regression checks passed: key, switch, six dial slots, live editing, search, arguments and connection import.');
require('./streamdeck-runtime.test.cjs');
