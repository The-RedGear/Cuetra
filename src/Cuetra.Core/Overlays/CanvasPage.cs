namespace Cuetra.Core.Overlays;

/// <summary>
/// The browser source for a canvas, at /canvas/{id}. It asks /canvas/{id}.json twice a second and
/// redraws only what changed, so videos and your own pages keep playing while you edit. With ?edit=1
/// it is the editor's stage: it never asks, and the editor hands it every change with cuetraCanvas.apply,
/// and the move and moment to show with cuetraCanvas.seek. Moves play when the page opens; the curves
/// here match <see cref="Eases"/>.
/// </summary>
public static class CanvasPage
{
    public const string Html = """
        <!doctype html>
        <html><head><meta charset="utf-8"><title>Cuetra canvas</title>
        <style id="fonts"></style>
        <style>
        html,body{margin:0;padding:0;background:transparent;overflow:hidden;width:100%;height:100%}
        #stage{position:absolute;left:0;top:0;transform-origin:0 0;overflow:hidden}
        .layer{position:absolute;box-sizing:border-box;transform-origin:50% 50%}
        .layer>img,.layer>video{width:100%;height:100%;display:block}
        .layer>iframe{width:100%;height:100%;border:0;display:block;background:transparent}
        .text{width:100%;height:100%;display:flex;align-items:center;white-space:pre-wrap;word-break:break-word;line-height:1.15}
        .shape{width:100%;height:100%;box-sizing:border-box}
        .sound{width:100%;height:100%;box-sizing:border-box;border:3px dashed rgba(255,255,255,.55);border-radius:12px;display:flex;align-items:center;justify-content:center;gap:10px;color:#fff;font:600 22px Poppins,system-ui,sans-serif;background:rgba(0,0,0,.35)}
        .editing iframe{pointer-events:none}
        </style>
        </head><body>
        <div id="stage"></div>
        <script>
        (function(){
          const stage = document.getElementById('stage');
          const editing = new URLSearchParams(location.search).has('edit');
          if (editing) document.body.classList.add('editing');
          const id = location.pathname.split('/')[2];
          const made = new Map();
          let rev = null, size = {w: 1920, h: 1080};
          const base = new Map();
          let moves = [], movesKey = '', lanesOf = new Map(), started = performance.now(), running = false;
          let seekMove = null, seekT = 0;

          const EASE = {
            linear: f => f,
            in: f => f * f * f,
            out: f => 1 - Math.pow(1 - f, 3),
            snap: f => f < 1 ? 0 : 1,
            bounce: f => {
              const n = 7.5625, d = 2.75;
              if (f < 1 / d) return n * f * f;
              if (f < 2 / d) { f -= 1.5 / d; return n * f * f + 0.75; }
              if (f < 2.5 / d) { f -= 2.25 / d; return n * f * f + 0.9375; }
              f -= 2.625 / d; return n * f * f + 0.984375;
            },
            back: f => { const c1 = 1.70158, c3 = c1 + 1; return 1 + c3 * Math.pow(f - 1, 3) + c1 * Math.pow(f - 1, 2); },
            elastic: f => f === 0 || f === 1 ? f : Math.pow(2, -10 * f) * Math.sin((f * 10 - 0.75) * (2 * Math.PI / 3)) + 1,
            smooth: f => f * f * (3 - 2 * f)
          };

          function laneValue(k, t) {
            if (t <= k[0][0]) return k[0][1];
            const last = k[k.length - 1];
            if (t >= last[0]) return last[1];
            let i = 1;
            while (i < k.length && k[i][0] <= t) i++;
            const a = k[i - 1], b = k[i];
            const f = Math.min(1, Math.max(0, (t - a[0]) / Math.max(1e-6, b[0] - a[0])));
            return a[1] + (b[1] - a[1]) * (EASE[b[2]] || EASE.smooth)(f);
          }

          function local(m, t) { return m.loop ? ((t % m.len) + m.len) % m.len : Math.min(Math.max(t, 0), m.len); }

          // Where every move puts one layer now: in the editor, the move it shows at its playhead; on stream, every move.
          function poseOf(l, t) {
            const p = {x: l.x, y: l.y, w: l.w, h: l.h, rot: l.rot, op: l.op};
            for (const [m, lane] of lanesOf.get(l.id) || []) {
              if (editing && m.id !== seekMove) continue;
              p[lane.p] = laneValue(lane.k, editing ? seekT : local(m, t));
            }
            p.w = Math.max(1, p.w); p.h = Math.max(1, p.h); p.op = Math.min(1, Math.max(0, p.op));
            return p;
          }

          function place(el, l, p) {
            const s = el.style;
            s.left = p.x + 'px'; s.top = p.y + 'px'; s.width = p.w + 'px'; s.height = p.h + 'px';
            s.transform = 'rotate(' + p.rot + 'deg) scale(' + (l.fx ? -1 : 1) + ',' + (l.fy ? -1 : 1) + ')';
            s.opacity = p.op;
          }

          function poseAll(t) { for (const [id, m] of made) { const l = base.get(id); if (l) place(m.el, l, poseOf(l, t)); } }

          function frame() {
            const t = (performance.now() - started) / 1000;
            poseAll(t);
            if (!editing && moves.some(m => m.loop || t < m.len)) requestAnimationFrame(frame);
            else running = false;
          }

          function play() { if (!running && !editing) { running = true; requestAnimationFrame(frame); } }

          function takeMoves(list) {
            moves = list || [];
            lanesOf = new Map();
            for (const m of moves) for (const lane of m.lanes) {
              if (!lane.k || !lane.k.length) continue;
              if (!lanesOf.has(lane.l)) lanesOf.set(lane.l, []);
              lanesOf.get(lane.l).push([m, lane]);
            }
            const key = JSON.stringify(moves);
            if (key !== movesKey) { movesKey = key; started = performance.now(); }
          }

          function fit() {
            const s = Math.min(innerWidth / size.w, innerHeight / size.h) || 1;
            stage.style.width = size.w + 'px';
            stage.style.height = size.h + 'px';
            stage.style.transform = 'scale(' + s + ')';
          }
          addEventListener('resize', fit);

          function keyOf(l) { return l.kind + '|' + (l.src || '') + '|' + (l.kind === 'sound' || l.kind === 'video' ? l.loop : ''); }

          function inner(l) {
            switch (l.kind) {
              case 'picture': { const i = document.createElement('img'); if (l.src) i.src = l.src; i.draggable = false; return i; }
              case 'video': {
                const v = document.createElement('video');
                v.autoplay = true; v.playsInline = true; v.loop = l.loop; v.muted = l.muted;
                if (l.src) v.src = l.src;
                return v;
              }
              case 'sound': {
                const box = document.createElement('div');
                if (editing) { box.className = 'sound'; box.textContent = '\u266A ' + (l.name || 'Sound'); }
                const a = document.createElement('audio');
                a.autoplay = true; a.loop = l.loop;
                if (l.src) a.src = l.src;
                box.appendChild(a);
                return box;
              }
              case 'text': { const t = document.createElement('div'); t.className = 'text'; return t; }
              case 'shape': { const s = document.createElement('div'); s.className = 'shape'; return s; }
              case 'code': case 'folder': case 'page': {
                const f = document.createElement('iframe');
                f.setAttribute('allowtransparency', 'true');
                f.allow = 'autoplay';
                if (l.src) f.src = l.src;
                return f;
              }
            }
            return document.createElement('div');
          }

          function style(el, l) {
            const s = el.style;
            place(el, l, poseOf(l, (performance.now() - started) / 1000));
            s.mixBlendMode = l.blend;
            s.display = l.hidden ? 'none' : '';
            const c = el.firstChild;
            if (!c) return;
            switch (l.kind) {
              case 'picture': c.style.objectFit = l.fit; break;
              case 'video': c.style.objectFit = l.fit; c.muted = l.muted; c.volume = l.volume; c.loop = l.loop; break;
              case 'sound': { const a = c.querySelector('audio'); if (a) { a.muted = l.muted; a.volume = l.volume; } break; }
              case 'text':
                if (c.textContent !== l.text) c.textContent = l.text;
                c.style.fontFamily = "'" + l.font + "', Poppins, system-ui, sans-serif";
                c.style.fontSize = l.size + 'px';
                c.style.color = l.color;
                c.style.fontWeight = l.bold ? '700' : '400';
                c.style.fontStyle = l.italic ? 'italic' : 'normal';
                c.style.textAlign = l.align;
                c.style.justifyContent = l.align === 'left' ? 'flex-start' : l.align === 'right' ? 'flex-end' : 'center';
                c.style.textShadow = l.shadow ? '0 3px 12px rgba(0,0,0,.65)' : 'none';
                break;
              case 'shape':
                c.style.background = l.fill;
                c.style.borderRadius = l.shape === 'ellipse' ? '50%' : l.corner + 'px';
                c.style.border = l.borderWidth > 0 ? l.borderWidth + 'px solid ' + l.border : '0';
                break;
            }
          }

          function apply(data) {
            if (!data || !data.layers) return;
            size = {w: data.w, h: data.h};
            fit();
            takeMoves(data.moves);
            base.clear();
            for (const l of data.layers) base.set(l.id, l);
            const css = [...new Set(data.layers.map(l => l.fontCss).filter(Boolean))].join('\n');
            const fonts = document.getElementById('fonts');
            if (fonts.textContent !== css) fonts.textContent = css;
            const keep = new Set();
            data.layers.forEach((l, i) => {
              keep.add(l.id);
              let m = made.get(l.id);
              if (!m || m.key !== keyOf(l)) {
                if (m) m.el.remove();
                const el = document.createElement('div');
                el.className = 'layer';
                el.dataset.id = l.id;
                el.appendChild(inner(l));
                m = {el, key: keyOf(l)};
                made.set(l.id, m);
              }
              m.el.style.zIndex = i + 1;
              if (m.el.parentNode !== stage) stage.appendChild(m.el);
              style(m.el, l);
            });
            for (const [k, m] of made) if (!keep.has(k)) { m.el.remove(); made.delete(k); }
            play();
          }

          function seek(s) {
            seekMove = s && s.m || null;
            seekT = s && +s.t || 0;
            poseAll(0);
          }

          window.cuetraCanvas = {
            apply: d => apply(typeof d === 'string' ? JSON.parse(d) : d),
            seek: s => seek(typeof s === 'string' ? JSON.parse(s) : s)
          };

          async function ask() {
            try {
              const r = await fetch('/canvas/' + id + '.json', {cache: 'no-store'});
              if (r.ok) { const d = await r.json(); if (d.rev !== rev) { rev = d.rev; apply(d); } }
            } catch (e) {}
            setTimeout(ask, 500);
          }
          fit();
          if (!editing) {
            const s = document.createElement('script'); s.src = '/cuetra.js'; document.head.appendChild(s);
            ask();
          }
        })();
        </script>
        </body></html>
        """;
}
