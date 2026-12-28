// Runs before an added overlay's own code. It hears live chat and events from Cuetra and passes them on
// the way the page expects them. OBS can be on Chromium 103, so no newer syntax here.
(function () {
  'use strict';
  if (window.__cuetraPageOn) return;
  window.__cuetraPageOn = true;
  var page = window.__cuetraPage || {}, kind = page.kind, fields = page.fields || {};
  var Native = window.WebSocket, home = 'ws://' + location.host + '/~cuetra/';
  var preview = !!window.__cuetraPreviewPage;

  // ---- Options the page reads from its own address. What OBS has in the address wins, and a reload starts from that again.
  (function () {
    var o = page.options || {}, keys = Object.keys(o), was = history.state && typeof history.state.cuetra === 'string' ? history.state.cuetra : location.search;
    if (!keys.length && was === location.search) return;
    var q = new URLSearchParams(was);
    keys.forEach(function (k) { if (!q.has(k)) q.set(k, o[k]); });
    var all = q.toString();
    try { history.replaceState({ cuetra: was }, '', location.origin + location.pathname + (all ? '?' + all : '') + location.hash); } catch (x) { console.error(x); }
  })();

  // ---- Streamer.bot: a page's connection to it is answered by Cuetra. 4455 is OBS, which added pages may not control.
  function Socket(url, protocols) {
    var u = null;
    try { u = new URL(url, location.href); } catch (x) { }
    if (u && u.protocol === 'ws:' && u.port !== '4455') return new Native(home + 'sb?' + (preview ? 'preview=1&' : '') + 'to=' + encodeURIComponent(u.href));
    return protocols === undefined ? new Native(url) : new Native(url, protocols);
  }
  Socket.prototype = Native.prototype;
  Socket.CONNECTING = 0; Socket.OPEN = 1; Socket.CLOSING = 2; Socket.CLOSED = 3;
  window.WebSocket = Socket;

  // ---- Cuetra's own names
  var on = {}, any = [], live = {};
  function call(list, args) { (list || []).forEach(function (f) { try { f.apply(null, args); } catch (x) { console.error(x); } }); }
  window.Cuetra = {
    on: function (name, fn) { (on[name] = on[name] || []).push(fn); },
    onAny: function (fn) { any.push(fn); },
    live: function (name, fn) {
      if (page.names && page.names.indexOf(name) < 0) console.warn('Cuetra.live has no "' + name + '". It has: ' + page.names.join(', ') + '.');
      (live[name] = live[name] || []).push(fn);
    }
  };

  // ---- Widgets
  var loaded = false, waiting = [], queue = [], busy = null;
  function fire(target, name, detail) { target.dispatchEvent(new CustomEvent(name, { detail: detail, bubbles: true })); }
  function whenLoaded(f) { if (loaded) f(); else waiting.push(f); }

  // widgetDuration: seconds one event has the widget to itself, or until it calls SE_API.resumeQueue().
  function next() {
    clearTimeout(busy); busy = null;
    if (!queue.length) return;
    var e = queue.shift(), seconds = Number(fields.widgetDuration) || 0;
    if (seconds > 0) busy = setTimeout(next, seconds * 1000);
    fire(window, 'onEventReceived', e);
    if (!busy && queue.length) next();
  }
  function element(e) {
    if (!/-latest$/.test(e.listener)) { fire(window, 'onEventReceived', e); return; }
    queue.push(e);
    if (!busy) next();
  }

  var keep = 'cuetra-store:';
  if (kind === 'StreamElements') window.SE_API = {
    store: {
      set: function (key, value) {
        try { localStorage.setItem(keep + key, JSON.stringify(value)); } catch (x) { console.error(x); }
        fire(window, 'onEventReceived', { listener: 'kvstore:update', event: { data: { key: 'customWidget.' + key, value: value } } });
        return Promise.resolve();
      },
      get: function (key) { var v = null; try { v = JSON.parse(localStorage.getItem(keep + key)); } catch (x) { } return Promise.resolve(v); }
    },
    counters: { get: function (key) { return Promise.resolve({ counter: key, value: 0 }); } },
    sanitize: function (o) { return Promise.resolve({ skip: false, result: { message: (o && o.message) || '' } }); },
    cheerFilter: function (text) { return Promise.resolve(text); },
    getOverlayStatus: function () { return Promise.resolve({ isEditorMode: preview, muted: false }); },
    setField: function (key, value) { fields[key] = value; },
    resumeQueue: function () { next(); }
  };

  // ---- Streamlabs chat box
  function esc(s) { return String(s === undefined || s === null ? '' : s).replace(/[&<>"']/g, function (c) { return '&#' + c.charCodeAt(0) + ';'; }); }
  function fill(html, values) { return html.replace(/\{(\w+)\}/g, function (all, k) { return Object.prototype.hasOwnProperty.call(values, k) ? values[k] : all; }); }
  function chatLog() {
    var log = document.getElementById('log');
    if (!log) { log = document.createElement('div'); log.id = 'log'; log.className = 'sl__chat__layout'; document.body.appendChild(log); }
    return log;
  }
  function chatLine(d) {
    var tpl = document.getElementById('chatlist_item');
    if (!tpl) return;
    var log = chatLog(), box = document.createElement('div');
    box.innerHTML = fill(tpl.innerHTML, { from: esc(d.name), messageId: esc(d.messageId), color: /^#[0-9a-f]{3,8}$/i.test(d.color) ? d.color : '#c8b6ff', message: d.html });
    var badges = box.querySelector('.badges');
    if (badges) (d.cuetraBadges || []).forEach(function (b) {
      var i = document.createElement('img'); i.className = 'badge ' + (b.name || '') + '-icon'; i.src = b.url; i.alt = b.title || b.name || ''; badges.appendChild(i);
    });
    while (box.firstElementChild) {
      var line = box.firstElementChild;
      line.__cuetra = { id: d.messageId, user: d.userId };
      log.appendChild(line);
    }
    while (log.children.length > 100) log.removeChild(log.firstElementChild);
  }
  function chatGone(match) {
    var log = document.getElementById('log');
    if (log) Array.prototype.forEach.call(log.children, function (l) { if (l.__cuetra && match(l.__cuetra)) l.classList.add('deleted'); });
  }

  // ---- Streamlabs alert box: one alert at a time
  var alerts = [], showing = false;
  function words(d) {
    switch (d.type) {
      case 'follow': return fields.follow;
      case 'subscription': return d.gifted ? fields.gift : d.sub_type === 'resub' ? fields.resub : fields.sub;
      case 'subMysteryGift': return fields.bomb;
      case 'bits': return fields.bits;
      case 'raid': return fields.raid;
      case 'donation': case 'superchat': return fields.tip;
      default: return '';
    }
  }
  function alertNext() {
    if (showing || !alerts.length) return;
    var d = alerts.shift(), text = words(d), box = document.getElementById('alert-box');
    if (!text || !box) { alertNext(); return; }
    showing = true;
    function mark(k, v) { return '<span data-token="' + k + '" style="color:' + esc(fields.highlight_color) + '"><span>' + esc(v) + '</span></span>'; }
    var amount = d.formattedAmount || d.amount || '';
    var message = fill(esc(text), { name: mark('name', d.name), gifter: mark('gifter', d.gifter || d.name), months: mark('months', d.months || 1), amount: mark('amount', amount), count: mark('count', d.raiders || d.amount || '') });
    var src = fields.image || '', img = !src ? '' : /\.(webm|mp4|mov)$/i.test(src) ? '<video src="' + esc(src) + '" autoplay muted loop playsinline></video>' : '<img src="' + esc(src) + '">';
    box.innerHTML = page.alert.replace(/\{img\}|\{messageTemplate\}|\{userMessage\}/g, function (t) { return t === '{img}' ? img : t === '{messageTemplate}' ? message : esc(d.message); });
    box.classList.remove('hidden');
    if (page.alertJs) { var s = document.createElement('script'); s.textContent = '(function(){\n' + page.alertJs + '\n})();'; document.body.appendChild(s); s.remove(); }
    if (fields.sound) { var a = new Audio(fields.sound); a.volume = Math.max(0, Math.min(100, Number(fields.volume))) / 100; a.play().catch(function (x) { console.warn('The alert sound did not play: ' + x.message); }); }
    fire(document, 'onEventReceived', d);
    setTimeout(function () {
      box.classList.add('hidden'); box.innerHTML = '';
      setTimeout(function () { showing = false; alertNext(); }, 400);
    }, Math.max(1, Number(fields.seconds) || 6) * 1000);
  }

  function labs(d) {
    if (kind === 'StreamlabsAlerts') { if (words(d)) { alerts.push(d); alertNext(); } return; }
    if (kind === 'StreamlabsChat') {
      if (d.type === 'chatmessage') chatLine(d);
      else if (d.type === 'clear') chatGone(function () { return true; });
      else if (d.type === 'delete') chatGone(function (l) { return d.ids.length ? d.ids.indexOf(l.id) >= 0 : l.user === d.userId; });
    }
    fire(document, 'onEventReceived', d);
  }

  function start() {
    loaded = true;
    if (kind === 'StreamElements')
      fire(window, 'onWidgetLoad', {
        session: { data: page.session }, recents: [], currency: { code: 'USD', name: 'U.S. Dollar', symbol: '$' },
        channel: { username: page.channel, apiToken: '', id: '', providerId: '', avatar: '' }, fieldData: fields, overlay: { isEditorMode: preview, muted: false }
      });
    else if (kind && kind.indexOf('Streamlabs') === 0) fire(document, 'onLoad', { fieldData: fields });
    waiting.splice(0).forEach(function (f) { f(); });
  }
  if (document.readyState === 'complete') setTimeout(start, 0); else window.addEventListener('load', function () { setTimeout(start, 0); });

  // ---- The line to Cuetra
  function hear(m) {
    switch (m.t) {
      case 'hello': if (page.rev && m.rev !== page.rev) location.reload(); break;   // saved while Cuetra was closed
      case 'reload': location.reload(); break;
      case 'overlay': call(on[m.event], [m.data, m]); call(any, [m.event, m.data, m]); break;
      case 'live': call(live[m.name], [m.data]); break;
      case 'se': whenLoaded(function () { element(m.data); if (m.session) fire(window, 'onSessionUpdate', { session: m.session }); }); break;
      case 'button': whenLoaded(function () { fire(window, 'onEventReceived', { listener: 'widget-button', event: { field: m.field, value: m.value } }); }); break;
      case 'sl': whenLoaded(function () { labs(m.data); }); break;
    }
  }
  function open() {
    var ws = new Native(home + 'live' + (preview ? '?preview=1' : ''));
    ws.onmessage = function (e) { var m; try { m = JSON.parse(e.data); } catch (x) { return; } hear(m); };
    ws.onclose = function () { setTimeout(open, 1000); };
  }
  open();
})();
