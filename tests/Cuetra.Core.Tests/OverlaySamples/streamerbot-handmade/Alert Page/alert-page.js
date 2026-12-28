(() => {
  'use strict';
  const cfg = { ...window.WS_DEFAULTS, ...Object.fromEntries(new URLSearchParams(location.search)) };
  const box = document.getElementById('alert'), waiting = {};
  let ws, n = 0;

  const show = text => { box.textContent = text; };
  const ask = (request, more = {}) => new Promise(done => {
    const id = 'q' + (++n);
    waiting[id] = done;
    ws.send(JSON.stringify({ request, id, ...more }));
  });
  const hash = async text => btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text)))));

  async function hello(m) {
    if (m.authentication) {
      const { salt, challenge } = m.authentication;
      const r = await ask('Authenticate', { authentication: await hash(await hash(cfg.password + salt) + challenge) });
      if (r.status !== 'ok') { document.body.dataset.state = 'wrong password'; return; }
    }
    await ask('Subscribe', { events: { General: ['Custom'], Twitch: ['Follow', 'Cheer', 'Raid', 'Sub'] } });
    document.body.dataset.state = 'ready ' + m.info.name;
    const ran = await ask('DoAction', { action: { id: 'b1c0de00-1111-2222-3333-444455556666', name: 'Alerts Ready' }, args: { page: 'AlertPage' } });
    document.body.dataset.ran = ran.status;
    document.body.dataset.said = (await ask('SendMessage', { message: 'alerts are up', platform: 'twitch', bot: true })).status;
  }

  function hear(m) {
    if (m.id && waiting[m.id]) { waiting[m.id](m); delete waiting[m.id]; return; }
    if (m.request === 'Hello') { hello(m); return; }
    const from = m.event && m.event.source, type = m.event && m.event.type, d = m.data || {};
    if (from === 'General' && type === 'Custom') {
      const c = typeof d === 'string' ? JSON.parse(d) : d;
      if (c.context === 'AlertPage' && c.event === 'show') show(c.data.user + ' ' + c.data.alertType);
    }
    if (from !== 'Twitch') return;
    if (type === 'Follow') show((d.user_name || d.user.name) + ' followed');
    if (type === 'Cheer') show((d.message.displayName || d.user.name) + ' cheered ' + (d.bits || d.message.bits));
    if (type === 'Raid') show((d.from_broadcaster_user_name || d.raider.name) + ' raided with ' + d.viewers);
  }

  function open() {
    ws = new WebSocket(`ws://${cfg.host}:${cfg.port}${cfg.endpoint}`);
    ws.onmessage = e => hear(JSON.parse(e.data));
    ws.onclose = () => { document.body.dataset.state = 'closed'; setTimeout(open, 500); };
  }
  open();
})();
