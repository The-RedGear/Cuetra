// Drive the shipped plugin through fake Elgato and Cuetra WebSockets.
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
(async () => {
  const sockets = [], timers = [];
  class Socket {
    constructor(url) { this.url = url; this.readyState = 1; this.sent = []; sockets.push(this); }
    send(text) {
      const m = JSON.parse(text); this.sent.push(m);
      if (m.request) queueMicrotask(() => this.onmessage({data:JSON.stringify({id:m.id,status:'ok',actions:[],recipes:[]})}));
    }
    close() { this.readyState = 3; this.onclose?.(); }
    emit(m) { this.onmessage({data:JSON.stringify(m)}); }
  }
  const context = vm.createContext({WebSocket:Socket,console,crypto:require('node:crypto').webcrypto,setTimeout:fn => {timers.push(fn);return timers.length;},clearTimeout(){},connectElgatoStreamDeckSocket(){}});
  vm.runInContext(fs.readFileSync(path.join(__dirname,'../streamdeck/com.cuetra.streamdeck.sdPlugin/plugin.js'),'utf8'),context);
  context.connectElgatoStreamDeckSocket(1,'plugin','registerPlugin','{}');
  const sd = sockets[0]; sd.onopen();
  sd.emit({event:'didReceiveGlobalSettings',payload:{settings:{instances:[{id:'local',name:'Local',host:'127.0.0.1',port:8059}]}}});
  const server = sockets[1]; server.onopen(); await new Promise(setImmediate);
  const action = 'com.cuetra.streamdeck.action';
  const settings = {useLook:'off',buttonId:'test-key',action:{id:'a'},'action:keyup':{},args:'legacy=1','args:keydown':''};
  sd.emit({event:'willAppear',context:'key',action,payload:{settings}});
  sd.emit({event:'keyDown',context:'key',action,payload:{settings}});
  let requests = server.sent.filter(m => m.request === 'DoAction');
  assert.equal(requests.length,1); assert.equal(requests[0].action.id,'a');
  assert.equal(requests[0].args.legacy,undefined,'empty arguments must override legacy fallback');
  sd.emit({event:'keyUp',context:'key',action,payload:{settings}});
  assert.equal(server.sent.filter(m => m.request === 'DoAction').length,1,'explicitly cleared release must not run');
  const switchAction = 'com.cuetra.streamdeck.switch';
  const switchSettings = {useLook:'off',buttonId:'switch',action:{id:'a'},'action:off':{}};
  sd.emit({event:'willAppear',context:'switch',action:switchAction,payload:{settings:switchSettings}});
  sd.emit({event:'keyUp',context:'switch',action:switchAction,payload:{settings:switchSettings,state:0}});
  assert.equal(server.sent.filter(m => m.request === 'DoAction').length,1,'cleared switch off must not fall back');
  const dialAction = 'com.cuetra.streamdeck.action-dial';
  sd.emit({event:'willAppear',context:'dial',action:dialAction,payload:{settings:{useLook:'off',buttonId:'dial','action:rotateUp':{id:'volume'},'args:rotateUp':'amount=5'}}});
  sd.emit({event:'sendToPlugin',context:'dial',action:dialAction,payload:{command:'test',slot:'rotateUp'}});
  await new Promise(setImmediate);
  requests = server.sent.filter(m => m.request === 'DoAction');
  assert.equal(requests.at(-1).action.id,'volume'); assert.equal(requests.at(-1).args.amount,'5');
  assert.ok(sd.sent.some(m => m.payload?.testResult === 'Cuetra accepted the interaction.'));
  server.close();
  sd.emit({event:'sendToPlugin',context:'dial',action:dialAction,payload:{command:'test',slot:'rotateUp'}});
  await new Promise(setImmediate);
  assert.ok(sd.sent.some(m => m.payload?.testResult === 'Test failed: not connected'));
  assert.ok(sd.sent.some(m => m.payload?.connections?.some(i => i.connected === false)));
  sd.emit({event:'sendToPlugin',context:'dial',action:dialAction,payload:{command:'saveGlobal',global:{instances:[]}}});
  const before = sockets.length; timers.forEach(fn => fn());
  assert.equal(sockets.length,before,'removed connections must not reconnect');
  console.log('Plugin runtime regression checks passed: cleared bindings, empty arguments, selected interaction tests, errors and connection removal.');
})().catch(error => {console.error(error);process.exitCode=1;});
