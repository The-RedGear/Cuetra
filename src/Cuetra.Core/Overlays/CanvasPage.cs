namespace Cuetra.Core.Overlays;

/// <summary>
/// The browser source for a canvas, at /canvas/{id}. It asks /canvas/{id}.json twice a second and
/// redraws only what changed, so videos and your own pages keep playing while you edit. With ?edit=1
/// it is the editor's stage: it never asks, and the editor hands it every change with cuetraCanvas.apply.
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
            s.left = l.x + 'px'; s.top = l.y + 'px'; s.width = l.w + 'px'; s.height = l.h + 'px';
            s.transform = 'rotate(' + l.rot + 'deg) scale(' + (l.fx ? -1 : 1) + ',' + (l.fy ? -1 : 1) + ')';
            s.opacity = l.op;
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
          }

          window.cuetraCanvas = { apply: d => apply(typeof d === 'string' ? JSON.parse(d) : d) };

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
