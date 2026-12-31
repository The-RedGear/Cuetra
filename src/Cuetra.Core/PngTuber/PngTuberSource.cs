namespace Cuetra.Core.PngTuber;

/// <summary>
/// The PNG Tuber browser source: /pngtuber. It reads the avatar from /pngtuber.json and asks
/// /pngtuber/live, which answers the moment talking starts or stops, so the mouth moves with no lag
/// from polling. The canvas is fitted into whatever size the browser source is. Motion, moves, springy
/// parts, blinking and filter fades run in one animation loop that does the same sums as <see cref="PngAnimate"/>
/// and <see cref="PngFilters"/>. It shows the avatar on show and cuts or fades when another comes on show; /pngtuber?avatar=Name
/// pins one avatar, so two browser sources can show two avatars at once.
/// </summary>
public static class PngTuberSource
{
    public const string Html = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra PNG Tuber</title>
        <style>
          html, body { margin: 0; height: 100%; background: transparent; overflow: hidden; }
          #canvas { position: absolute; left: 0; top: 0; transform-origin: 0 0; transition: opacity 0s; }
          #show { position: absolute; inset: 0; transform-origin: 50% 50%; }
          #av { position: absolute; inset: 0; transform-origin: 50% 100%; }
          .part { position: absolute; left: 0; top: 0; }
          /* Turn and flip around the part's own point, not the picture's middle: flipped around the middle, a picture
             already moved back by half its size jumped a whole picture width to the right, off the canvas. */
          .part > img { position: absolute; left: 0; top: 0; visibility: hidden; transform-origin: 0 0; }
          .part > img.on { visibility: visible; }
          .part.off { display: none; }
          #help { position: absolute; inset: 0; display: none; place-items: center; padding: 20px; text-align: center;
                  font: 600 20px system-ui, sans-serif; color: #fff; text-shadow: 0 2px 6px #000; }
        </style>
        <div id="canvas"><div id="show"><div id="av"></div></div></div>
        <div id="help">Add your pictures in Cuetra: Overlays > Canvases > Widgets > PNG Tuber.</div>
        <script>
          const canvas = document.getElementById('canvas'), av = document.getElementById('av'), help = document.getElementById('help');
          const showEl = document.getElementById('show');
          let avatar = null, rev = null, v = -1, talking = false, expression = null, hidden = [];
          let blinking = false, nextBlink = 0, blinkSeq = null, move = null, moveSeq = null, moveLoop = false, moveStart = 0;
          let talkStart = -1e9, talkStop = -1e9, last = 0, els = [];
          // Filters: what each target (the whole avatar is '', a part is its id) shows, and its fade.
          let fx = {}, filtersSeen = null;
          const NEUTRAL = { shift: 0, saturation: 100, brightness: 100, contrast: 100, grayscale: 0, sepia: 0, invert: 0, blur: 0, glow: 0, outline: 0, shadow: 0, seethrough: 0 };
          function rgba(c) {
            c = (c || '#FFFFFF').replace('#', '');
            const h = i => parseInt(c.substr(i, 2), 16) / 255;
            return c.length === 8 ? [h(2), h(4), h(6), h(0)] : [h(0), h(2), h(4), 1];
          }
          const col = c => { const [r, g, b, a] = rgba(c); return `rgba(${Math.round(r * 255)},${Math.round(g * 255)},${Math.round(b * 255)},${Math.round(a * 100) / 100})`; };
          const hex2 = v => Math.round(Math.min(Math.max(v, 0), 1) * 255).toString(16).padStart(2, '0');
          // The same kinds in the same order slide; otherwise the old ones fade out while the new ones fade in.
          function blend(from, to, f) {
            if (f >= 1) return to;
            if (f <= 0) return from;
            const L = (x, y) => x + (y - x) * f;
            if (from.length === to.length && from.every((x, i) => x.kind === to[i].kind))
              return from.map((a, i) => {
                const b = to[i], ca = rgba(a.color), cb = rgba(b.color);
                const c = ca.map((v, j) => L(v, cb[j]));
                return { kind: b.kind, amount: L(a.amount, b.amount), softness: L(a.softness, b.softness), color: b.color ? '#' + hex2(c[3]) + hex2(c[0]) + hex2(c[1]) + hex2(c[2]) : '' };
              });
            const toward = (x, by) => ({ ...x, amount: x.amount + ((NEUTRAL[x.kind] || 0) - x.amount) * by });
            return from.map(x => toward(x, f)).concat(to.map(x => toward(x, 1 - f)));
          }
          function css(list) {
            const n = v => Math.round(v * 100) / 100, out = [];
            for (const x of list || []) {
              const a = x.amount;
              if (x.kind === 'shift') out.push(`hue-rotate(${n(a)}deg)`);
              else if (x.kind === 'saturation') out.push(`saturate(${n(a)}%)`);
              else if (['brightness', 'contrast', 'grayscale', 'sepia', 'invert'].includes(x.kind)) out.push(`${x.kind}(${n(a)}%)`);
              else if (x.kind === 'blur') out.push(`blur(${n(a)}px)`);
              else if (x.kind === 'glow') out.push(`drop-shadow(0 0 ${n(a)}px ${col(x.color)})`);
              else if (x.kind === 'outline') for (const [dx, dy] of [[a, 0], [-a, 0], [0, a], [0, -a]]) out.push(`drop-shadow(${n(dx)}px ${n(dy)}px 0 ${col(x.color)})`);
              else if (x.kind === 'shadow') out.push(`drop-shadow(${n(a)}px ${n(a)}px ${n(x.softness)}px ${col(x.color)})`);
              else if (x.kind === 'seethrough') out.push(`opacity(${n(100 - a)}%)`);
            }
            return out.length ? out.join(' ') : 'none';
          }
          // The whole avatar is filtered as one; a group covers the parts in it; a part with pictures, its own pictures.
          function targets(key) {
            if (key === '') return [av];
            const el = els.find(e => e.cuePart.id === key);
            if (!el) return [];
            return el.cuePart.group ? [el] : [...el.children].filter(c => c.tagName === 'IMG');
          }
          function paint(key, list) { const c = css(list); for (const t of targets(key)) t.style.filter = c === 'none' ? '' : c; }
          function setFilters(lists) {
            const now = performance.now(), fade = Math.max(0, (avatar && avatar.fade) || 0), next = {};
            for (const l of lists) next[l.part] = l.filters || [];
            for (const key of new Set([...Object.keys(fx), ...Object.keys(next)])) {
              const g = fx[key] || { cur: [] }, to = next[key] || [];
              fx[key] = { from: g.cur, to, cur: fade ? g.cur : to, start: now };
              if (!fade) paint(key, to);
            }
          }
          function fadeFilters(ms) {
            const fade = Math.max(0, (avatar && avatar.fade) || 0);
            for (const key in fx) {
              const g = fx[key];
              if (g.cur === g.to) continue;
              const f = fade ? (ms - g.start) / fade : 1;
              g.cur = f >= 1 ? g.to : blend(g.from, g.to, f * f * (3 - 2 * f));
              paint(key, g.cur);
            }
          }
          // ?avatar=Name pins one avatar; without it the page follows the avatar on show.
          const pinned = new URLSearchParams(location.search).get('avatar') || '';
          let shownAvatar = '';
          const ask = () => pinned ? '&avatar=' + encodeURIComponent(pinned) : '';
          function fit() {
            if (!avatar) return;
            const s = Math.min(innerWidth / avatar.width, innerHeight / avatar.height);
            canvas.style.width = avatar.width + 'px';
            canvas.style.height = avatar.height + 'px';
            canvas.style.transform = `translate(${(innerWidth - avatar.width * s) / 2}px, ${(innerHeight - avatar.height * s) / 2}px) scale(${s})`;
          }
          function addPart(p, into) {
            const el = document.createElement('div');
            el.className = 'part';
            el.dataset.id = p.id;
            el.cuePart = p;   // not .part: browsers own that name (the CSS part list) and turn anything put there into text
            el.spring = { x: 0, y: 0, vx: 0, vy: 0, px: null, py: null };
            els.push(el);
            pose(el, null);
            // The picture's middle sits at pictureX, pictureY from the turning point, flipped there.
            const place = `translate(${p.pictureX || 0}px, ${p.pictureY || 0}px) scale(${p.flipX ? -1 : 1}, ${p.flipY ? -1 : 1}) translate(-50%, -50%)`;
            for (const pic of p.group ? [] : p.variants || []) {
              const img = new Image();
              img.alt = '';
              img.style.transform = place;
              img.dataset.when = pic.when;
              img.dataset.expression = pic.expression || 'default';
              if (pic.width) { img.width = pic.width; img.height = pic.height; }
              img.src = pic.url + (avatar && avatar.avatar ? '&avatar=' + encodeURIComponent(avatar.avatar) : '');
              el.appendChild(img);
            }
            into.appendChild(el);
            for (const c of p.parts || []) addPart(c, el);
          }
          // A part's place plus its pose (motion, move, spring): the same order as Cuetra's stage.
          function pose(el, q) {
            const p = el.cuePart;
            q = q || { dx: 0, dy: 0, turn: 0, sx: 1, sy: 1 };
            const s = p.scale || 1;
            el.style.transform = `translate(${p.x + q.dx}px, ${p.y + q.dy}px) rotate(${(p.rotation || 0) + q.turn}deg) scale(${s * q.sx}, ${s * q.sy})`;
          }
          const add = (a, b) => ({ dx: a.dx + b.dx, dy: a.dy + b.dy, turn: a.turn + b.turn, sx: a.sx * b.sx, sy: a.sy * b.sy });
          const none = () => ({ dx: 0, dy: 0, turn: 0, sx: 1, sy: 1 });
          // A wave from -1 to 1 shaped by Play: below 50 it snaps to the ends, above 50 it lingers near rest.
          const wave = (x, play) => { const p = Math.pow(2.5, (Math.min(Math.max(play, 0), 100) - 50) / 50); return Math.sign(x) * Math.pow(Math.abs(x), p); };
          const smooth = f => { f = Math.min(Math.max(f, 0), 1); return f * f * (3 - 2 * f); };
          // How much of a talking motion shows, easing in over its Start time and out over its End time.
          function level(tune, sinceStart, sinceStop) {
            const up = s => tune.inMs <= 0 ? 1 : smooth(s * 1000 / tune.inMs);
            if (talking) return up(sinceStart);
            const reached = sinceStart >= sinceStop ? up(sinceStart - sinceStop) : 0;
            return tune.outMs <= 0 ? 0 : reached * (1 - smooth(sinceStop * 1000 / tune.outMs));
          }
          function motion(m, t, sinceStart, sinceStop) {
            const q = none();
            if (!m) return q;
            const strength = Math.min(Math.max(m.strength, 0), 200) / 100, speed = Math.min(Math.max(m.speed || 1, .25), 3);
            // Several motions at once add up, like "squash, tilt", each with its own settings.
            const kinds = x => (x || '').split(',').map(k => k.trim().toLowerCase()).filter(k => k && k !== 'none');
            const tuneOf = k => (m.tunes || []).find(u => u.kind === k) || { strength: 100, speed: 1, inMs: 150, play: 50, outMs: 200 };
            for (const k of kinds(m.idle)) {
              const u = tuneOf(k), s = strength * Math.min(Math.max(u.strength, 0), 300) / 100;
              const w = 2 * Math.PI * t * speed * Math.min(Math.max(u.speed || 1, .25), 3), W = x => wave(Math.sin(x), u.play);
              if (k === 'breathe') { const f = (1 + W(w / 3.2)) / 2; q.sx *= 1 + .012 * s * f; q.sy *= 1 + .035 * s * f; }
              if (k === 'float') q.dy += -14 * s * W(w / 3);
              if (k === 'sway') q.turn += 5 * s * W(w / 3.4);
            }
            for (const k of kinds(m.talk)) {
              const u = tuneOf(k), s = strength * Math.min(Math.max(u.strength, 0), 300) / 100, sp = speed * Math.min(Math.max(u.speed || 1, .25), 3);
              const w = 2 * Math.PI * t * sp, W = x => wave(Math.sin(x), u.play), a = level(u, sinceStart, sinceStop);
              if (k === 'bounce') q.dy += -18 * s * a * Math.abs(W(w * 2.2));
              if (k === 'shake') q.dx += 5 * s * a * W(w * 11);
              if (k === 'squash') { const n = s * a * Math.abs(W(w * 2.2)); q.sx *= 1 + .05 * n; q.sy *= 1 - .07 * n; }
              if (k === 'tilt') q.turn += 6 * s * a * W(w * 1.6);
              if (k === 'hop' && talking && sinceStart >= 0 && sinceStart < .26 / sp) q.dy += -30 * s * Math.sin(Math.PI * sinceStart * sp / .26);
            }
            return q;
          }
          function ease(e, f) {
            f = Math.min(Math.max(f, 0), 1);
            if (e === 'linear') return f;
            if (e === 'snap') return f < 1 ? 0 : 1;
            if (e === 'bounce') {
              const n = 7.5625, d = 2.75;
              if (f < 1 / d) return n * f * f;
              if (f < 2 / d) { f -= 1.5 / d; return n * f * f + .75; }
              if (f < 2.5 / d) { f -= 2.25 / d; return n * f * f + .9375; }
              f -= 2.625 / d; return n * f * f + .984375;
            }
            return f * f * (3 - 2 * f);
          }
          function key(id, t) {
            const lane = move && (move.lanes || []).find(l => l.part === id);
            if (!lane || !lane.keys.length) return none();
            const ks = lane.keys, of = k => ({ dx: k.x, dy: k.y, turn: k.turn, sx: k.size / 100, sy: k.size / 100 });
            if (t <= ks[0].t) return of(ks[0]);
            if (t >= ks[ks.length - 1].t) return of(ks[ks.length - 1]);
            const i = ks.findIndex(k => k.t > t), a = ks[i - 1], b = ks[i], e = ease(b.ease, (t - a.t) / Math.max(1e-6, b.t - a.t));
            const L = (x, y) => x + (y - x) * e, size = L(a.size, b.size) / 100;
            return { dx: L(a.x, b.x), dy: L(a.y, b.y), turn: L(a.turn, b.turn), sx: size, sy: size };
          }
          // Lags behind when what it moves with is carried, then wobbles back.
          function spring(el, p, dt, x, y) {
            const g = el.spring;
            if (g.px === null) { g.px = x; g.py = y; }
            const cx = x - g.px, cy = y - g.py, d = Math.min(dt, .05), k = 120, damp = 2 * Math.sqrt(k) * (1 - Math.min(Math.max(p.wobble, 0), 100) / 100 * .85);
            g.px = x; g.py = y;
            if (d <= 0) return { dx: g.x * .4, dy: g.y * .4, turn: Math.min(Math.max(g.x * .35, -25), 25), sx: 1, sy: 1 };
            g.x = Math.min(Math.max(g.x - cx, -60), 60); g.y = Math.min(Math.max(g.y - cy, -60), 60);
            g.vx += (-k * g.x - damp * g.vx) * d; g.vy += (-k * g.y - damp * g.vy) * d;
            g.x += g.vx * d; g.y += g.vy * d;
            return { dx: g.x * .4, dy: g.y * .4, turn: Math.min(Math.max(g.x * .35, -25), 25), sx: 1, sy: 1 };
          }
          function frame(ms) {
            requestAnimationFrame(frame);
            if (!avatar) return;
            // The avatar's frame rate: skip screen frames until the next one is due. 0 draws every screen frame.
            if (avatar.fps > 0 && last && ms / 1000 - last < 1 / avatar.fps - .004) return;
            fadeFilters(ms);
            const now = ms / 1000, dt = last ? now - last : 0;
            last = now;
            const b = avatar.blink || {};
            if (b.on && hasBlink && !blinking && now >= nextBlink) {
              if (nextBlink) { blinking = true; show(); setTimeout(() => { blinking = false; show(); }, b.shut || 120); }
              nextBlink = now + (b.every || 4) * (.6 + Math.random() * .8);
            }
            let mt = 0;
            if (move) {
              mt = now - moveStart;
              if (moveLoop) mt %= move.length;
              else if (mt > move.length) move = null;
            }
            const walk = (list, world) => {
              for (const el of list) {
                const p = el.cuePart;
                let q = add(motion(p.motion, now, now - talkStart, now - talkStop), move ? key(p.id, mt) : none());
                if (p.springy) {
                  const pt = world.transformPoint(new DOMPoint(p.x + q.dx, p.y + q.dy));
                  q = add(q, spring(el, p, dt, pt.x, pt.y));
                }
                pose(el, q);
                const s = p.scale || 1;
                const mine = world.translate(p.x + q.dx, p.y + q.dy).rotate((p.rotation || 0) + q.turn).scale(s * q.sx, s * q.sy);
                walk([...el.children].filter(c => c.classList.contains('part')), mine);
              }
            };
            walk([...av.children], new DOMMatrix());
          }
          let hasBlink = false;
          // The expression's Blink picture while blinking, else its Talking picture while talking, else its Neutral one, else the first expression's,
          // unless the part hides in expressions with no pictures of its own, or shows only in some.
          function show() {
            const first = (avatar && avatar.first) || 'default';
            const now = expression || first;
            for (const el of av.querySelectorAll('.part')) {
              const p = el.cuePart || {};
              const only = p.onlyIn || [];
              el.classList.toggle('off', hidden.includes(p.id) || (only.length > 0 && !only.includes(now)));
              const pics = [...el.children].filter(c => c.tagName === 'IMG');
              const one = (e, w) => pics.find(i => i.dataset.expression === e && i.dataset.when === w);
              const of = e => (blinking && one(e, 'blink')) || (talking && one(e, 'talking')) || one(e, 'quiet');
              const pick = of(now) || (p.missing === 'hide' ? null : of(first) || pics[0]);
              for (const i of pics) i.classList.toggle('on', i === pick);
            }
          }
          async function load() {
            const r = await fetch('/pngtuber.json' + (pinned ? '?avatar=' + encodeURIComponent(pinned) : ''), { cache: 'no-store' });
            const a = await r.json();
            if (a.missing !== undefined) {
              avatar = null; av.replaceChildren();
              help.textContent = 'Cuetra has no avatar called ' + a.missing + '. Check the name after avatar= in this address.';
              help.style.display = 'grid';
              return;
            }
            help.textContent = 'Add your pictures in Cuetra: Overlays > Canvases > Widgets > PNG Tuber.';
            avatar = a;
            shownAvatar = a.avatar || '';
            rev = a.rev;
            av.replaceChildren();
            els = [];
            (a.parts || []).forEach(p => addPart(p, av));
            hasBlink = !!av.querySelector('img[data-when="blink"]');
            if (move) move = (a.moves || []).find(m => m.id === move.id) || null;
            help.style.display = a.hasPictures ? 'none' : 'grid';
            if (trying) tryAnim = a.show || tryAnim; else showOnStream(a.visible !== false, null);
            av.style.filter = '';
            for (const key in fx) paint(key, fx[key].cur);
            fit();
            show();
          }
          // Shown or hidden on stream. Pieces (fade, grow, slide, spin, squish, blur, flip) each say how the avatar
          // looks while hidden; they all play together between that and how it looks on show. Hide plays the show
          // pieces backwards unless it has its own. No pieces cuts. The first answer just sets it.
          // The feels' curves, the same as the app's. Each piece runs on its own clock (its own time and wait), so the
          // frames are worked out here and handed to the browser, which plays them smoothly between.
          const CURVES = { snappy: [.15, .9, .25, 1], bouncy: [.34, 1.56, .64, 1], smooth: [.45, 0, .25, 1] };
          function feelAt(feel, t) {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            if (feel === 'even') return t;
            const [x1, y1, x2, y2] = CURVES[feel] || CURVES.smooth;
            const c = (a, b, u) => 3 * a * u * (1 - u) * (1 - u) + 3 * b * u * u * (1 - u) + u * u * u;
            let lo = 0, hi = 1, u = t;
            for (let i = 0; i < 30; i++) { u = (lo + hi) / 2; if (c(x1, x2, u) < t) lo = u; else hi = u; }
            return c(y1, y2, u);
          }
          // How one piece looks while hidden: [tx, ty, rot, rx, ry, sx, sy, blur, op].
          function hiddenOf(p) {
            const n = Number(p.amount) || 0, h = [0, 0, 0, 0, 0, 1, 1, 0, 1];
            if (p.kind === 'fade') h[8] = n / 100;
            else if (p.kind === 'grow') h[5] = h[6] = n / 100;
            else if (p.kind === 'slide') { if (p.from === 'left') h[0] = -n; else if (p.from === 'right') h[0] = n; else if (p.from === 'top') h[1] = -n; else h[1] = n; }
            else if (p.kind === 'spin') h[2] = p.from === 'counterclockwise' ? -n : n;
            else if (p.kind === 'squish') { if (p.from === 'wide') h[6] = 1 - n / 100; else h[5] = 1 - n / 100; }
            else if (p.kind === 'blur') h[7] = n;
            else if (p.kind === 'flip') { if (p.from === 'over') h[3] = n; else h[4] = n; }
            return h;
          }
          // The pieces that play, with how long each waits and takes.
          function playing(anim, on) {
            const own = !on && anim.hide;
            const hideMs = anim.hideMs == null ? anim.ms : anim.hideMs;
            return (own ? anim.hide : (anim.pieces || []).filter(p => (p.when || 'both') !== (on ? 'hide' : 'show')))
              .map(p => ({ h: hiddenOf(p), wait: Math.max(0, p.delay || 0),
                len: Math.max(0, on ? (p.ms || anim.ms || 0) : own ? (p.ms || hideMs || 0) : (p.hideMs || hideMs || 0)) }));
          }
          // Where the avatar is ms into a show or hide: each piece's share, added up.
          function poseAt(list, anim, on, ms) {
            const own = !on && anim.hide;
            let tx = 0, ty = 0, rot = 0, rx = 0, ry = 0, sx = 1, sy = 1, blur = 0, op = 1;
            for (const p of list) {
              const t = p.len <= 0 ? 1 : Math.min(1, Math.max(0, (ms - p.wait) / p.len));
              const f = on ? feelAt(anim.feel, t) : own ? 1 - feelAt(anim.feel, t) : feelAt(anim.feel, 1 - t);
              const L = (a, b) => a + (b - a) * f, h = p.h;
              tx += L(h[0], 0); ty += L(h[1], 0); rot += L(h[2], 0); rx += L(h[3], 0); ry += L(h[4], 0); blur += Math.max(0, L(h[7], 0));
              sx *= L(h[5], 1); sy *= L(h[6], 1); op *= Math.min(1, Math.max(0, L(h[8], 1)));
            }
            return [tx, ty, rot, rx, ry, sx, sy, Math.max(0, blur), Math.min(1, Math.max(0, op))];
          }
          // The same list of functions on show and hidden, so the browser can blend them. A 3D turn and a blur cost
          // a lot on every frame in OBS, so they are only there when a Flip or a Blur piece needs them.
          const look = (use, tx, ty, rot, rx, ry, sx, sy, blur, op) => {
            const o = {
              transform: `translate(${tx}%, ${ty}%)` + (use.flip ? ' perspective(1200px)' : '') + ` rotate(${rot}deg)`
                + (use.flip ? ` rotateX(${rx}deg) rotateY(${ry}deg)` : '') + ` scale(${sx}, ${sy})`,
              opacity: op,
            };
            if (use.blur) o.filter = `blur(${blur}px)`;
            return o;
          };
          // At rest nothing is applied, so the avatar draws as plainly as it can.
          const RESTING = { transform: '', filter: '', opacity: '', willChange: '' };
          let onStream = null;
          function showOnStream(on, anim) {
            if (onStream === on) return;
            const first = onStream === null;
            onStream = on;
            playShow(on, first ? null : anim);
          }
          // Each show or hide gets a number. Only the latest may finish: a late end from an older one changes nothing.
          // The resting look is set on the element first and the animation only plays over it, never holding
          // its last frame (fill), so nothing stale can sit under a later animation and hide the avatar.
          let showTurn = 0;
          function playShow(on, anim) {
            const turn = ++showTurn;
            showEl.getAnimations().forEach(x => x.cancel());
            help.style.visibility = on ? '' : 'hidden';
            const list = anim ? playing(anim, on) : [];
            const ms = list.reduce((m, p) => p.len > 0 ? Math.max(m, p.wait + p.len) : m, 0);
            const rest = () => {
              if (turn !== showTurn) return;
              showEl.getAnimations().forEach(x => x.cancel());   // one held back past its end must not cover the resting look
              Object.assign(showEl.style, RESTING);
              // Hidden rests see-through. Not visibility: each picture that is on sets its own visibility, which would show through.
              if (!on) showEl.style.opacity = 0;
            };
            if (!list.length || !(ms > 0)) { rest(); return; }
            const use = { blur: list.some(p => p.h[7] !== 0), flip: list.some(p => p.h[3] !== 0 || p.h[4] !== 0) };
            // A frame for every 16 ms or so; the browser blends between them on its own.
            const steps = Math.min(300, Math.max(2, Math.ceil(ms / 16)));
            const frames = [];
            for (let i = 0; i <= steps; i++) frames.push(look(use, ...poseAt(list, anim, on, ms * i / steps)));
            // While hiding it rests in its hidden look, so it stays out of sight even if the end never comes.
            Object.assign(showEl.style, on ? RESTING : frames[steps]);
            showEl.style.willChange = use.blur ? 'transform, opacity, filter' : 'transform, opacity';
            const x = showEl.animate(frames, { duration: ms, easing: 'linear' });
            x.onfinish = rest;
            // A hidden browser source may hold back the end: settle anyway, a little after it should have ended.
            setTimeout(rest, ms + 100);
          }
          // ?try=1, from Try it in the PNG Tuber widget: shows and hides over and over with the avatar's animation, as it changes.
          const trying = new URLSearchParams(location.search).get('try') === '1';
          let tryAnim = null;
          if (trying) (async function loop() {
            let on = false;
            for (;;) {
              if (tryAnim) playShow(on = !on, tryAnim);
              const longest = tryAnim ? playing(tryAnim, on).reduce((m, p) => Math.max(m, p.wait + p.len), 0) : 0;
              await new Promise(done => setTimeout(done, Math.max(400, longest) + 900));
            }
          })();
          const wait = ms => new Promise(done => setTimeout(done, ms));
          // Another avatar came on show: cut to it, or fade out, swap and fade in.
          async function switchTo(r) {
            const ms = r.switch === 'fade' && avatar ? Math.max(0, r.switchMs || 0) : 0;
            if (ms > 0) { canvas.style.transition = `opacity ${ms / 2}ms`; canvas.style.opacity = '0'; await wait(ms / 2); }
            move = null; moveSeq = null; blinkSeq = null;
            fx = {}; filtersSeen = null;   // the new avatar's filters come with the next answer, not faded from the old one's
            await load();
            if (ms > 0) { canvas.style.opacity = '1'; await wait(ms / 2); canvas.style.transition = 'opacity 0s'; }
          }
          // Cuetra answers when talking starts or stops, or after 10 seconds with nothing new.
          async function live() {
            try {
              const r = await (await fetch('/pngtuber/live?after=' + v + '&seen=' + encodeURIComponent(shownAvatar) + ask(), { cache: 'no-store' })).json();
              if (r.missing !== undefined) { avatar = null; await load(); setTimeout(live, 0); return; }
              if (r.avatar && r.avatar !== shownAvatar) await switchTo(r);
              else if (r.rev !== rev) await load();
              if (trying) tryAnim = r.show || tryAnim; else showOnStream(r.visible !== false, r.show);
              const shown = (r.hidden || []).join('|');
              const changedLook = r.expression !== expression || shown !== hidden.join('|');
              expression = r.expression;
              hidden = r.hidden || [];
              if (r.talking !== talking) { talking = r.talking; show(); if (talking) talkStart = performance.now() / 1000; else talkStop = performance.now() / 1000; }
              else if (changedLook) show();
              // A move started, stopped, or the same one again; a step asked for a blink.
              if (r.moveSeq !== moveSeq || !r.move) {
                const first = moveSeq === null;
                moveSeq = r.moveSeq;
                move = r.move ? (avatar.moves || []).find(m => m.id === r.move) || null : null;
                moveLoop = r.moveLoop;
                moveStart = performance.now() / 1000;
                if (first && move && !moveLoop) move = null;   // opened after a one-off move started
              }
              if (blinkSeq !== null && r.blink !== blinkSeq && hasBlink) { blinking = true; show(); setTimeout(() => { blinking = false; show(); }, (avatar.blink || {}).shut || 120); }
              blinkSeq = r.blink;
              const seen = JSON.stringify(r.filters || []);
              if (seen !== filtersSeen) { filtersSeen = seen; setFilters(r.filters || []); }
              v = r.v;
              setTimeout(live, 0);
            } catch (x) { setTimeout(live, 1000); }   // Cuetra is closed or restarting
          }
          addEventListener('resize', fit);
          requestAnimationFrame(frame);
          live();
        </script>
        """;
}
