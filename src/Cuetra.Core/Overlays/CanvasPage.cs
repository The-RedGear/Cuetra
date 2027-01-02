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
        .layer>svg{width:100%;height:100%;display:block;overflow:visible}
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
          const route = location.pathname.split('/')[1];   // canvas or widget
          const id = location.pathname.split('/')[2];
          const made = new Map();
          let rev = null, size = {w: 1920, h: 1080};
          const base = new Map();
          let moves = [], movesKey = '', lanesOf = new Map(), started = performance.now(), running = false, resets = 0;
          let seekMove = null, seekT = 0, ver = -1;
          // Moves a step played: when each started here, and whether it loops this time.
          const plays = new Map();
          // A step's animated change per layer: from where it showed to its new place, and the last pose shown.
          const tweens = new Map(), shown = new Map();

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

          // How far into a move it is now, or null when it is not playing: played by a step, or playing since the page opened.
          function moveTime(m, now) {
            const pl = plays.get(m.id);
            if (pl) return local({len: m.len, loop: pl.loop === null || pl.loop === undefined ? m.loop : pl.loop}, (now - pl.start) / 1000);
            if (m.auto) return local(m, (now - started) / 1000);
            return null;
          }

          // Where every move puts one layer now: in the editor, the move it shows at its playhead; on stream, every move playing.
          function poseOf(l, now) {
            const p = {x: l.x, y: l.y, w: l.w, h: l.h, rot: l.rot, op: l.op, draw: l.draw == null ? 1 : l.draw};
            const tw = tweens.get(l.id);
            if (tw) {
              const f = Math.min(1, (now - tw.start) / 1000 / tw.dur), e = (EASE[tw.ease] || EASE.smooth)(f);
              for (const k of ['x', 'y', 'w', 'h', 'rot', 'op']) p[k] = tw.from[k] + (p[k] - tw.from[k]) * e;
              if (f >= 1) tweens.delete(l.id);
            }
            for (const [m, lane] of lanesOf.get(l.id) || []) {
              if (editing) { if (m.id === seekMove) p[lane.p] = laneValue(lane.k, seekT); continue; }
              const t = moveTime(m, now);
              if (t !== null) p[lane.p] = laneValue(lane.k, t);
            }
            p.w = Math.max(1, p.w); p.h = Math.max(1, p.h); p.op = Math.min(1, Math.max(0, p.op)); p.draw = Math.min(1, Math.max(0, p.draw));
            return p;
          }

          function place(el, l, p) {
            shown.set(l.id, p);
            const s = el.style;
            if (l.kind === 'group') {
              // Drawn at its own size; when a move or step sizes it, what is in it is scaled.
              s.left = (p.x + (p.w - l.w) / 2) + 'px'; s.top = (p.y + (p.h - l.h) / 2) + 'px'; s.width = l.w + 'px'; s.height = l.h + 'px';
              s.transform = 'rotate(' + p.rot + 'deg) scale(' + (p.w / l.w) + ',' + (p.h / l.h) + ')';
            } else {
              // A layer in a folder sits in the folder's box, so its place is from the folder's corner.
              const g = l.group && base.get(l.group), ox = g ? g.x : 0, oy = g ? g.y : 0;
              s.left = (p.x - ox) + 'px'; s.top = (p.y - oy) + 'px'; s.width = p.w + 'px'; s.height = p.h + 'px';
              s.transform = 'rotate(' + p.rot + 'deg) scale(' + (l.fx ? -1 : 1) + ',' + (l.fy ? -1 : 1) + ')';
            }
            s.opacity = p.op;
            if (l.kind === 'path') drawPath(el, l, p);
            mask(el, l, p);
          }

          // ---- paths: the points are shares of the box, so the line is worked out again at the layer's size.
          function pathD(pts, closed, w, h) {
            if (!pts || !pts.length) return '';
            const X = v => (v * w).toFixed(2), Y = v => (v * h).toFixed(2);
            let d = 'M' + X(pts[0][0]) + ' ' + Y(pts[0][1]);
            const seg = (a, b) => ' C' + X(a[4]) + ' ' + Y(a[5]) + ' ' + X(b[2]) + ' ' + Y(b[3]) + ' ' + X(b[0]) + ' ' + Y(b[1]);
            for (let i = 1; i < pts.length; i++) d += seg(pts[i - 1], pts[i]);
            if (closed && pts.length > 2) d += seg(pts[pts.length - 1], pts[0]) + ' Z';
            return d;
          }

          function drawPath(el, l, p) {
            const svg = el.firstChild, path = svg && svg.firstChild;
            if (!path) return;
            const key = Math.round(p.w * 10) + 'x' + Math.round(p.h * 10) + '|' + (l.closed ? 1 : 0) + JSON.stringify(l.pts);
            if (path.dataset.key !== key) {
              path.dataset.key = key;
              svg.setAttribute('viewBox', '0 0 ' + p.w + ' ' + p.h);
              path.setAttribute('d', pathD(l.pts, l.closed, p.w, p.h));
              path.dataset.len = '';
            }
            // Draw on: the line shows from its start up to this share of its length.
            if (p.draw < 1) {
              let len = +path.dataset.len;
              if (!len) { len = path.getTotalLength() || 1; path.dataset.len = len; }
              path.style.strokeDasharray = len + ' ' + len;
              path.style.strokeDashoffset = String(len * (1 - p.draw));
              path.style.fillOpacity = p.draw;
            } else if (path.style.strokeDasharray) {
              path.style.strokeDasharray = path.style.strokeDashoffset = path.style.fillOpacity = '';
            }
          }

          // ---- masks: the layer shows only inside a shape. Shapes are a small SVG picture used as a CSS mask;
          // Layer below and Picture are drawn on a canvas. Each is made again only when what it shows changes.
          const maskKeys = new Map(), maskImgs = new Map(), maskLater = new Map();
          let order = [];

          function setMask(el, url) {
            const s = el.style, v = url ? 'url("' + url + '")' : '';
            if (s.webkitMaskImage === v) return;
            s.webkitMaskImage = v; s.maskImage = v;
            s.webkitMaskSize = s.maskSize = url ? '100% 100%' : '';
            s.webkitMaskRepeat = s.maskRepeat = url ? 'no-repeat' : '';
          }

          function heartPath() { return 'M50 92C20 70 0 50 0 28C0 12 12 0 27 0C38 0 46 6 50 15C54 6 62 0 73 0C88 0 100 12 100 28C100 50 80 70 50 92Z'; }

          function starPoints(x0, y0, w, h) {
            const pts = [];
            for (let i = 0; i < 10; i++) {
              const a = (-90 + i * 36) * Math.PI / 180, r = i % 2 ? 0.382 : 1;
              pts.push([Math.cos(a) * r, Math.sin(a) * r]);
            }
            const ys = pts.map(q => q[1]), top = Math.min(...ys), bottom = Math.max(...ys);
            return pts.map(q => [x0 + (q[0] + 1) / 2 * w, y0 + (q[1] - top) / (bottom - top) * h]);
          }

          function shapeSvg(m, w, h) {
            w = Math.max(1, Math.round(w)); h = Math.max(1, Math.round(h));
            const soft = Math.min(m.soft, Math.min(w, h) / 2), inset = soft / 2;
            const x0 = inset, y0 = inset, iw = Math.max(1, w - 2 * inset), ih = Math.max(1, h - 2 * inset);
            let shape;
            switch (m.k) {
              case 'circle': shape = "<ellipse cx='" + (w / 2) + "' cy='" + (h / 2) + "' rx='" + (iw / 2) + "' ry='" + (ih / 2) + "'/>"; break;
              case 'rounded': shape = "<rect x='" + x0 + "' y='" + y0 + "' width='" + iw + "' height='" + ih + "' rx='" + Math.min(m.round, iw / 2, ih / 2) + "'/>"; break;
              case 'star': shape = "<polygon points='" + starPoints(x0, y0, iw, ih).map(q => q[0].toFixed(1) + ',' + q[1].toFixed(1)).join(' ') + "'/>"; break;
              case 'heart': shape = "<path transform='translate(" + x0 + "," + y0 + ") scale(" + (iw / 100) + "," + (ih / 92) + ")' d='" + heartPath() + "'/>"; break;
              default: return null;
            }
            const blur = soft > 0 ? " filter='url(#f)'" : '';
            const defs = "<filter id='f' x='-50%' y='-50%' width='200%' height='200%'><feGaussianBlur stdDeviation='" + (soft / 3).toFixed(2) + "'/></filter>";
            const body = m.inv
              ? "<mask id='m'><rect width='100%' height='100%' fill='white'/><g fill='black'" + blur + ">" + shape + "</g></mask></defs><rect width='100%' height='100%' fill='black' mask='url(#m)'/>"
              : "</defs><g fill='black'" + blur + ">" + shape + "</g>";
            return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent("<svg xmlns='http://www.w3.org/2000/svg' width='" + w + "' height='" + h + "' viewBox='0 0 " + w + " " + h + "'><defs>" + defs + body + "</svg>");
          }

          function roundRect(x, w, h, r) {
            r = Math.max(0, Math.min(r, w / 2, h / 2));
            x.beginPath();
            x.moveTo(r, 0); x.arcTo(w, 0, w, h, r); x.arcTo(w, h, 0, h, r); x.arcTo(0, h, 0, 0, r); x.arcTo(0, 0, w, 0, r);
            x.closePath();
          }

          // Text the way the page lays it out: its own lines, wrapped to the box, the block in the middle.
          function drawText(x, b, bp) {
            x.font = (b.italic ? 'italic ' : '') + (b.bold ? '700 ' : '400 ') + b.size + "px '" + b.font + "', Poppins, system-ui, sans-serif";
            const lines = [];
            for (const para of String(b.text || '').split('\n')) {
              let line = '';
              for (const word of para.split(/(\s+)/)) {
                const next = line + word;
                if (line && x.measureText(next).width > bp.w) { lines.push(line.trimEnd()); line = word.trimStart(); }
                else line = next;
              }
              lines.push(line);
            }
            const lh = b.size * 1.15, top = (bp.h - lines.length * lh) / 2;
            x.textAlign = b.align;
            const at = b.align === 'left' ? 0 : b.align === 'right' ? bp.w : bp.w / 2;
            // Where the browser puts the baseline in a line: half the spare room above the font's own height.
            const fm = x.measureText('Hg'), asc = fm.fontBoundingBoxAscent, desc = fm.fontBoundingBoxDescent;
            if (asc > 0) { x.textBaseline = 'alphabetic'; lines.forEach((t, i) => x.fillText(t, at, top + lh * i + (lh - asc - desc) / 2 + asc)); }
            else { x.textBaseline = 'middle'; lines.forEach((t, i) => x.fillText(t, at, top + lh * (i + 0.5))); }
          }

          // A picture the way the page shows it: its crop, then fit inside, fill and crop, or stretch.
          function drawPicture(x, img, b, bp) {
            const k = b.crop || [0, 0, 0, 0], kw = 1 - k[0] - k[2], kh = 1 - k[1] - k[3];
            const fw = bp.w / kw, fh = bp.h / kh, fx = -k[0] * fw, fy = -k[1] * fh;
            const iw = img.naturalWidth, ih = img.naturalHeight;
            let dw = fw, dh = fh;
            if (b.fit === 'contain' || b.fit === 'cover') {
              const sc = (b.fit === 'contain' ? Math.min : Math.max)(fw / iw, fh / ih);
              dw = iw * sc; dh = ih * sc;
            }
            x.save(); x.beginPath(); x.rect(0, 0, bp.w, bp.h); x.clip();
            x.drawImage(img, fx + (fw - dw) / 2, fy + (fh - dh) / 2, dw, dh);
            x.restore();
          }

          function maskCanvas(m, p, draw) {
            const sc = Math.min(1, 2048 / Math.max(p.w, p.h, 1));
            const cv = document.createElement('canvas');
            cv.width = Math.max(1, Math.round(p.w * sc)); cv.height = Math.max(1, Math.round(p.h * sc));
            const x = cv.getContext('2d');
            x.scale(sc, sc);
            if (m.soft > 0) x.filter = 'blur(' + (m.soft / 3 * sc).toFixed(2) + 'px)';
            x.fillStyle = '#000';
            draw(x);
            x.filter = 'none';
            if (m.inv) { x.setTransform(1, 0, 0, 1, 0, 0); x.globalCompositeOperation = 'xor'; x.fillRect(0, 0, cv.width, cv.height); }
            try { return cv.toDataURL(); } catch (e) { return null; }
          }

          function rerunMask(id) { maskKeys.delete(id); const m = made.get(id), l = base.get(id); if (m && l) mask(m.el, l, shown.get(id) || poseOf(l, performance.now())); }

          function mask(el, l, p) {
            const m = l.mask;
            if (!m) { if (maskKeys.has(l.id)) { maskKeys.delete(l.id); setMask(el, null); } return; }
            if (m.k === 'picture' || m.k === 'below') {
              let key, draw;
              if (m.k === 'picture') {
                let img = maskImgs.get(m.src);
                if (!img) { img = new Image(); img.onload = () => { for (const [id, b] of base) if (b.mask && b.mask.src === m.src) rerunMask(id); }; img.src = m.src; maskImgs.set(m.src, img); }
                if (!img.complete || !img.naturalWidth) return;
                key = JSON.stringify([m, Math.round(p.w), Math.round(p.h)]);
                draw = x => x.drawImage(img, 0, 0, p.w, p.h);
              } else {
                const under = order[order.indexOf(l.id) - 1], b = under && base.get(under);
                if (!b) { if (maskKeys.has(l.id)) { maskKeys.delete(l.id); setMask(el, null); } return; }
                const bp = shown.get(under) || poseOf(b, performance.now());
                const img = b.kind === 'picture' && b.src && b.src[0] === '/' ? made.get(under)?.el.firstChild : null;
                if (img && !img.complete) { img.addEventListener('load', () => rerunMask(l.id), {once: true}); }
                const ready = img && img.complete && img.naturalWidth > 0;
                const r = v => Math.round(v * 10) / 10;
                key = JSON.stringify([m, r(p.x), r(p.y), r(p.w), r(p.h), r(p.rot), l.fx, l.fy, r(bp.x), r(bp.y), r(bp.w), r(bp.h), r(bp.rot), b.fx, b.fy,
                  b.hidden, b.kind, b.text, b.font, b.size, b.bold, b.italic, b.align, b.shape, b.corner, b.src, b.fit, b.crop, ready]);
                draw = x => {
                  if (b.hidden) return;
                  // From the layer below's own box to this layer's own box.
                  x.translate(p.w / 2, p.h / 2);
                  x.scale(l.fx ? -1 : 1, l.fy ? -1 : 1);
                  x.rotate(-p.rot * Math.PI / 180);
                  x.translate(bp.x + bp.w / 2 - (p.x + p.w / 2), bp.y + bp.h / 2 - (p.y + p.h / 2));
                  x.rotate(bp.rot * Math.PI / 180);
                  x.scale(b.fx ? -1 : 1, b.fy ? -1 : 1);
                  x.translate(-bp.w / 2, -bp.h / 2);
                  if (b.kind === 'text') drawText(x, b, bp);
                  else if (b.kind === 'shape' && b.shape === 'ellipse') { x.beginPath(); x.ellipse(bp.w / 2, bp.h / 2, bp.w / 2, bp.h / 2, 0, 0, Math.PI * 2); x.fill(); }
                  else if (b.kind === 'shape') { roundRect(x, bp.w, bp.h, b.corner); x.fill(); }
                  else if (ready) drawPicture(x, img, b, bp);
                  else x.fillRect(0, 0, bp.w, bp.h);
                };
              }
              if (maskKeys.get(l.id) === key) return;
              // Drawing a canvas mask costs a little: while things move, at most about ten times a second.
              const now = performance.now(), last = maskLater.get(l.id) || 0;
              if (now - last < 100) {
                if (!maskLater.has(l.id + '!')) { maskLater.set(l.id + '!', 1); setTimeout(() => { maskLater.delete(l.id + '!'); rerunMask(l.id); }, 110); }
                return;
              }
              maskLater.set(l.id, now);
              maskKeys.set(l.id, key);
              setMask(el, maskCanvas(m, p, draw));
              return;
            }
            const key = JSON.stringify([m, Math.round(p.w), Math.round(p.h)]);
            if (maskKeys.get(l.id) === key) return;
            maskKeys.set(l.id, key);
            setMask(el, shapeSvg(m, p.w, p.h));
          }
          if (document.fonts) document.fonts.addEventListener('loadingdone', () => { maskKeys.clear(); poseAll(performance.now()); });


          function poseAll(now) { for (const [id, m] of made) { const l = base.get(id); if (l) place(m.el, l, poseOf(l, now)); } }

          // Still moving: a step's animation, a looping move, or a move not at its end yet.
          function busy(now) {
            if (tweens.size) return true;
            return moves.some(m => {
              const pl = plays.get(m.id);
              if (pl) return (pl.loop ?? m.loop) || (now - pl.start) / 1000 < m.len;
              return m.auto && (m.loop || (now - started) / 1000 < m.len);
            });
          }

          function frame() {
            const now = performance.now();
            poseAll(now);
            if (!editing && busy(now)) requestAnimationFrame(frame);
            else running = false;
          }

          function play() { if (!running && !editing) { running = true; requestAnimationFrame(frame); } }

          function takeMoves(list, played, resetCount) {
            moves = list || [];
            if ((resetCount || 0) !== resets) { resets = resetCount || 0; movesKey = ''; plays.clear(); tweens.clear(); }
            const now = performance.now(), keepPlays = new Set();
            for (const p of played || []) {
              keepPlays.add(p.m);
              const was = plays.get(p.m);
              if (!was || was.at !== p.at) plays.set(p.m, {at: p.at, start: now - p.ago * 1000, loop: p.loop});
            }
            for (const k of [...plays.keys()]) if (!keepPlays.has(k)) plays.delete(k);
            lanesOf = new Map();
            for (const m of moves) for (const lane of m.lanes) {
              if (!lane.k || !lane.k.length) continue;
              if (!lanesOf.has(lane.l)) lanesOf.set(lane.l, []);
              lanesOf.get(lane.l).push([m, lane]);
            }
            const key = JSON.stringify(moves.map(m => [m.id, m.len, m.loop, m.lanes]));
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
              case 'path': {
                const ns = 'http://www.w3.org/2000/svg', svg = document.createElementNS(ns, 'svg');
                svg.setAttribute('preserveAspectRatio', 'none');
                svg.appendChild(document.createElementNS(ns, 'path'));
                return svg;
              }
              case 'code': case 'folder': case 'page': case 'widget': {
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
            // A step's animated change starts from wherever the layer shows now.
            if (l.tw && !editing) {
              const was = tweens.get(l.id), from = shown.get(l.id);
              if (from && (!was || was.seq !== l.tw[0]) && el.dataset.tw !== String(l.tw[0])) tweens.set(l.id, {seq: l.tw[0], dur: l.tw[1], ease: l.tw[2], from, start: performance.now()});
              el.dataset.tw = String(l.tw[0]);
            }
            place(el, l, poseOf(l, performance.now()));
            s.mixBlendMode = l.blend;
            s.display = l.hidden ? 'none' : '';
            if (l.kind === 'group') return;
            const c = el.firstChild;
            if (!c) return;
            // Crop: the picture is made bigger than the layer and moved so only the kept part shows.
            const k = l.crop;
            s.overflow = k ? 'hidden' : '';
            if (k) {
              const kw = 1 - k[0] - k[2], kh = 1 - k[1] - k[3];
              c.style.position = 'absolute';
              c.style.width = (100 / kw) + '%'; c.style.height = (100 / kh) + '%';
              c.style.left = (-100 * k[0] / kw) + '%'; c.style.top = (-100 * k[1] / kh) + '%';
            } else if (c.style.position) {
              c.style.position = c.style.width = c.style.height = c.style.left = c.style.top = '';
            }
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
              case 'path': {
                const path = c.firstChild;
                path.setAttribute('fill', l.filled && l.closed ? l.fill : 'none');
                path.setAttribute('stroke', l.borderWidth > 0 ? l.border : 'none');
                path.setAttribute('stroke-width', l.borderWidth);
                path.setAttribute('stroke-linecap', l.ends === 'square' ? 'square' : 'round');
                path.setAttribute('stroke-linejoin', l.ends === 'square' ? 'miter' : 'round');
                break;
              }
              case 'widget': {
                // A widget that is turned off fades out (dimmed in the editor), and its page hears it, for its own slide out.
                c.style.transition = 'opacity ' + (l.fade == null ? 0.4 : l.fade) + 's ease';
                c.style.opacity = l.off ? (editing ? '0.35' : '0') : '';
                const on = !l.off;
                if (c.dataset.on !== String(on)) {
                  c.dataset.on = String(on);
                  const tell = () => { try { c.contentWindow.postMessage({cuetra: 'widget', on}, '*'); } catch (e) {} };
                  tell();
                  c.onload = tell;
                }
                break;
              }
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
            // A Layers widget on its own link fades out while it is turned off.
            if (route === 'widget' && !editing) { stage.style.transition = 'opacity ' + (data.fade == null ? 0.4 : data.fade) + 's ease'; stage.style.opacity = data.on === false ? '0' : ''; }
            takeMoves(data.moves, data.plays, data.resets);
            base.clear();
            for (const l of data.layers) base.set(l.id, l);
            order = data.layers.map(l => l.id);
            const css = [...new Set(data.layers.map(l => l.fontCss).filter(Boolean))].join('\n');
            const fonts = document.getElementById('fonts');
            if (fonts.textContent !== css) fonts.textContent = css;
            const keep = new Set();
            data.layers.forEach(l => {
              keep.add(l.id);
              let m = made.get(l.id);
              if (!m || m.key !== keyOf(l)) {
                if (m) { for (const k of [...m.el.querySelectorAll(':scope > .layer')]) stage.appendChild(k); m.el.remove(); }
                const el = document.createElement('div');
                el.className = 'layer';
                el.dataset.id = l.id;
                if (l.kind !== 'group') el.appendChild(inner(l));
                m = {el, key: keyOf(l)};
                made.set(l.id, m);
              }
            });
            // A folder is a box its layers sit in, so moving, turning, fading or hiding it takes them along.
            data.layers.forEach((l, i) => {
              const m = made.get(l.id), g = l.group && made.get(l.group);
              const parent = g ? g.el : stage;
              m.el.style.zIndex = i + 1;
              if (m.el.parentNode !== parent) parent.appendChild(m.el);
              style(m.el, l);
            });
            for (const [k, m] of made) if (!keep.has(k)) {
              for (const c of [...m.el.querySelectorAll(':scope > .layer')]) if (keep.has(c.dataset.id)) stage.appendChild(c);
              m.el.remove(); made.delete(k); maskKeys.delete(k);
            }
            // A layer masked by the one below it follows that layer's changes too.
            for (const l of data.layers) if (l.mask && l.mask.k === 'below') rerunMask(l.id);
            play();
          }

          function seek(s) {
            seekMove = s && s.m || null;
            seekT = s && +s.t || 0;
            poseAll(performance.now());
          }

          window.cuetraCanvas = {
            apply: d => apply(typeof d === 'string' ? JSON.parse(d) : d),
            seek: s => seek(typeof s === 'string' ? JSON.parse(s) : s)
          };

          // Waits at /live until something changes, so a step shows at once. If that fails, it asks again in a moment.
          async function ask() {
            let wait = 0;
            try {
              const r = await fetch('/' + route + '/' + id + '/live?after=' + ver, {cache: 'no-store'});
              if (r.ok) { const d = await r.json(); ver = d.ver; if (d.rev !== rev) { rev = d.rev; apply(d); } }
              else wait = 1000;
            } catch (e) { wait = 1000; }
            setTimeout(ask, wait);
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
