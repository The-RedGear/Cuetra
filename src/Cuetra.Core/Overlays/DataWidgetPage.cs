namespace Cuetra.Core.Overlays;

/// <summary>
/// A data widget's browser source, /widget/{id}: a goal, timer, live stat, counter, variable or top list in
/// its look (bar, ring, number, pill, blocks, ticker or list). It reads /widget/{id}/data.json a few times a
/// second and uses the overlay theme's font and colors unless the widget picks its own.
/// </summary>
public static class DataWidgetPage
{
    public const string Html = """
<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>Cuetra data widget</title>
<style id="theme"></style>
<style>
html,body{margin:0;height:100%;overflow:hidden;background:transparent}
body{font-family:var(--cuetra-font,Poppins),'Segoe UI',sans-serif;color:var(--w-text);display:flex;align-items:center;justify-content:center;
  --w-fill:var(--cuetra-accent,#FF6B4A);--w-text:var(--cuetra-text,#FFFFFF);--w-r:var(--cuetra-corners,12px)}
body.square{--w-r:0px}
#w{position:relative;width:100%;padding:0 4%;box-sizing:border-box;font-weight:700;line-height:1.15;text-shadow:0 2px 6px #0007}
.num{text-align:center;white-space:nowrap}
.row{display:flex;justify-content:space-between;gap:12px;margin:0 0 .3em;white-space:nowrap}
.row span:first-child{opacity:.85}
.track{height:.9em;border-radius:var(--w-r);background:#ffffff26;overflow:hidden;position:relative}
.fill{position:absolute;inset:0 auto 0 0;background:var(--w-fill);border-radius:var(--w-r);transition:width .6s cubic-bezier(.2,.8,.2,1)}
body.instant .fill,body.instant circle{transition:none!important}
.ring{display:flex;align-items:center;justify-content:center}
.ring svg{width:min(90vh,90vw);height:min(90vh,90vw)}
.ring circle{fill:none;stroke-width:10;transition:stroke-dashoffset .6s cubic-bezier(.2,.8,.2,1)}
.ring .in{position:absolute;text-align:center}
.pill{display:flex;justify-content:center}.pill span{background:var(--w-fill);border-radius:max(var(--w-r),.01px);padding:.25em .9em;white-space:nowrap}
body:not(.square) .pill span{border-radius:999px}
.blocks{display:flex;align-items:center;gap:.5em;justify-content:center}.blocks i{display:inline-block;width:.55em;height:1em;margin:0 .08em;border-radius:calc(var(--w-r) / 4);background:#ffffff26}.blocks i.on{background:var(--w-fill)}
.ticker{overflow:hidden;white-space:nowrap}.ticker span{display:inline-block;padding-left:100%;animation:run 14s linear infinite}
@keyframes run{to{transform:translateX(-100%)}}
.list{display:flex;flex-direction:column;gap:.35em}.list div{background:color-mix(in srgb,var(--cuetra-box,#000) 80%,transparent);border-radius:var(--w-r);padding:.3em .7em;display:flex;gap:.6em;font-weight:600}
.list b{color:var(--w-fill);min-width:1.4em}
.list .title{background:none;padding:0 .2em;opacity:.85}
.pop{animation:pop .45s cubic-bezier(.2,1.6,.4,1)}
@keyframes pop{0%{transform:scale(1)}40%{transform:scale(1.18)}100%{transform:scale(1)}}
.shine::after{content:"";position:absolute;inset:-20% 0;background:linear-gradient(100deg,transparent 30%,#fff8 50%,transparent 70%);transform:translateX(-120%);animation:shine 1.2s ease-out 2;pointer-events:none}
@keyframes shine{to{transform:translateX(120%)}}
#note{position:fixed;left:8px;right:8px;bottom:6px;font:600 13px 'Segoe UI',sans-serif;color:#fff;background:#000b;border-radius:6px;padding:4px 8px;display:none;text-shadow:none}
canvas{position:fixed;inset:0;pointer-events:none}
</style></head>
<body><div id="w"></div><div id="note"></div><canvas id="fx"></canvas>
<script>
(() => {
  const id = location.pathname.split('/')[2];
  const preview = new URLSearchParams(location.search).get('preview') === '1';
  const w = document.getElementById('w'), note = document.getElementById('note');
  let last = null, shown = null, wasDone = null, themeRev = '';
  const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

  // The first number in the words counts up to the new one, like 61 to 62 in "62 / 100 subs".
  const firstNumber = s => { const m = /-?\d[\d,]*(\.\d+)?/.exec(s || ''); return m ? { at: m.index, text: m[0], n: parseFloat(m[0].replace(/,/g, '')) } : null; };
  function countTo(from, to, apply) {
    const a = firstNumber(from), b = firstNumber(to);
    if (!a || !b || a.n === b.n || to.length > 200) { apply(to); return; }
    const t0 = performance.now(), dec = (b.text.split('.')[1] || '').length;
    const step = now => {
      const k = Math.min(1, (now - t0) / 600), e = 1 - Math.pow(1 - k, 3);
      const n = (a.n + (b.n - a.n) * e).toLocaleString('en-US', { minimumFractionDigits: dec, maximumFractionDigits: dec });
      apply(to.slice(0, b.at) + n + to.slice(b.at + b.text.length));
      if (k < 1) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  }

  function draw(d) {
    const pct = d.percent ?? 0;
    const words = `<span class="t">${esc(d.text)}</span>`;
    switch (d.look) {
      case 'bar': return `<div class="row"><span>${esc(d.label)}</span>${words}</div><div class="track"><div class="fill" style="width:${pct}%"></div></div>`;
      case 'ring': {
        const r = 44, c = 2 * Math.PI * r;
        return `<div class="ring"><svg viewBox="0 0 100 100"><circle cx="50" cy="50" r="${r}" stroke="#ffffff26"/><circle cx="50" cy="50" r="${r}" stroke="var(--w-fill)" stroke-linecap="round" stroke-dasharray="${c}" stroke-dashoffset="${c * (1 - pct / 100)}" transform="rotate(-90 50 50)"/></svg><div class="in">${words}</div></div>`;
      }
      case 'pill': return `<div class="pill"><span>${words}</span></div>`;
      case 'blocks': { const on = Math.round(pct / 10); return `<div class="blocks"><span>${Array.from({ length: 10 }, (_, i) => `<i class="${i < on ? 'on' : ''}"></i>`).join('')}</span>${words}</div>`; }
      case 'ticker': {
        const line = d.items && d.items.length ? d.items.map(i => esc(i.text)).join('   ·   ') : esc(d.text);
        return `<div class="ticker"><span>${line}</span></div>`;
      }
      case 'list': return `<div class="list">${d.label ? `<div class="title">${esc(d.label)}</div>` : ''}${(d.items || []).map(i => `<div><b>${i.rank}</b><span>${esc(i.text.replace(/^\d+\.\s*/, ''))}</span></div>`).join('')}</div>`;
      default: return `<div class="num">${words}</div>`;
    }
  }

  function show(d) {
    document.body.style.transition = 'opacity ' + (d.fade == null ? 0.4 : d.fade) + 's ease';
    document.body.style.opacity = d.on === false ? '0' : '';
    document.body.classList.toggle('square', !!d.square);
    document.body.classList.toggle('instant', d.change === 'none');
    document.body.style.setProperty('--w-fill', d.fill || 'var(--cuetra-accent,#FF6B4A)');
    document.body.style.setProperty('--w-text', d.textColor || 'var(--cuetra-text,#FFFFFF)');
    w.style.fontSize = d.size + 'px';
    note.style.display = preview && d.note ? 'block' : 'none';
    note.textContent = d.note || '';
    const shape = JSON.stringify([d.look, d.label, d.items, d.max == null]);
    const changed = last && last.text !== d.text;
    if (!last || shape !== shown || d.look === 'ticker' || d.look === 'list') {
      w.innerHTML = draw(d);
      shown = shape;
    } else {
      // Same shape: only the words and the fill move, so bars and rings slide to the new value.
      const fill = w.querySelector('.fill'); if (fill) fill.style.width = (d.percent ?? 0) + '%';
      const ring = w.querySelectorAll('circle')[1];
      if (ring) { const c = 2 * Math.PI * 44; ring.setAttribute('stroke-dashoffset', c * (1 - (d.percent ?? 0) / 100)); }
      const blocks = w.querySelectorAll('.blocks i'); blocks.forEach((b, i) => b.classList.toggle('on', i < Math.round((d.percent ?? 0) / 10)));
      const t = w.querySelector('.t');
      if (t && changed) {
        if (d.change === 'count') countTo(last.text, d.text, s => t.textContent = s);
        else t.textContent = d.text;
        if (d.change === 'pop') { w.classList.remove('pop'); void w.offsetWidth; w.classList.add('pop'); }
      }
    }
    if (wasDone === false && d.done) celebrate(d.doneFx);
    wasDone = !!d.done;
    last = d;
  }

  function celebrate(fx) {
    if (fx === 'shine') { w.classList.remove('shine'); void w.offsetWidth; w.classList.add('shine'); setTimeout(() => w.classList.remove('shine'), 2600); }
    if (fx !== 'confetti') return;
    const cv = document.getElementById('fx'), g = cv.getContext('2d');
    cv.width = innerWidth; cv.height = innerHeight;
    const colors = [getComputedStyle(document.body).getPropertyValue('--w-fill').trim() || '#FF6B4A', '#FFC95C', '#6AA9FF', '#59D18C', '#FFFFFF'];
    const bits = Array.from({ length: 140 }, () => ({ x: Math.random() * cv.width, y: -20 - Math.random() * cv.height * .4, vx: (Math.random() - .5) * 3, vy: 2 + Math.random() * 3, r: Math.random() * 6, c: colors[Math.floor(Math.random() * colors.length)] }));
    const t0 = performance.now();
    const frame = now => {
      g.clearRect(0, 0, cv.width, cv.height);
      bits.forEach(b => { b.x += b.vx; b.y += b.vy; b.vy += .05; b.r += .1; g.save(); g.translate(b.x, b.y); g.rotate(b.r); g.fillStyle = b.c; g.fillRect(-4, -2, 8, 4); g.restore(); });
      if (now - t0 < 3000) requestAnimationFrame(frame); else g.clearRect(0, 0, cv.width, cv.height);
    };
    requestAnimationFrame(frame);
  }

  const theme = () => fetch('/theme.json?for=goal&rev=' + encodeURIComponent(themeRev), { cache: 'no-store' }).then(r => r.json())
    .then(t => { if (t.css != null) document.getElementById('theme').textContent = t.css; themeRev = t.rev || ''; }).catch(() => {});
  const read = () => fetch(`/widget/${id}/data.json${preview ? '?preview=1' : ''}`, { cache: 'no-store' })
    .then(r => r.ok ? r.json() : null).then(d => { if (d) show(d); }).catch(() => {});
  theme(); read();
  setInterval(read, 300);
  setInterval(theme, 3000);
})();
</script>
</body></html>
""";
}
