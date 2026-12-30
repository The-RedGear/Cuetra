namespace Cuetra.Core.PngTuber;

/// <summary>
/// The PNG Tuber browser source: /pngtuber. It reads the avatar from /pngtuber.json and asks
/// /pngtuber/live, which answers the moment talking starts or stops, so the mouth moves with no lag
/// from polling. The canvas is fitted into whatever size the browser source is.
/// </summary>
public static class PngTuberSource
{
    public const string Html = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra PNG Tuber</title>
        <style>
          html, body { margin: 0; height: 100%; background: transparent; overflow: hidden; }
          #canvas { position: absolute; left: 0; top: 0; transform-origin: 0 0; }
          #av { position: absolute; inset: 0; }
          #av.hop { animation: hop .24s ease-out; }
          @keyframes hop { 40% { transform: translateY(calc(-1px * var(--hop, 12))); } }
          .part { position: absolute; left: 0; top: 0; }
          .part > img { position: absolute; left: 0; top: 0; visibility: hidden; }
          .part > img.on { visibility: visible; }
          .part.off { display: none; }
          #help { position: absolute; inset: 0; display: none; place-items: center; padding: 20px; text-align: center;
                  font: 600 20px system-ui, sans-serif; color: #fff; text-shadow: 0 2px 6px #000; }
        </style>
        <div id="canvas"><div id="av"></div></div>
        <div id="help">Add your pictures on the PNG Tuber page in Cuetra.</div>
        <script>
          const canvas = document.getElementById('canvas'), av = document.getElementById('av'), help = document.getElementById('help');
          let avatar = null, rev = null, v = -1, talking = false, expression = null, hidden = [];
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
            el.part = p;
            el.style.transform = `translate(${p.x}px, ${p.y}px) rotate(${p.rotation || 0}deg) scale(${p.scale || 1})`;
            // The picture's middle sits at pictureX, pictureY from the turning point, flipped there.
            const place = `translate(${p.pictureX || 0}px, ${p.pictureY || 0}px) scale(${p.flipX ? -1 : 1}, ${p.flipY ? -1 : 1}) translate(-50%, -50%)`;
            for (const pic of p.group ? [] : p.variants || []) {
              const img = new Image();
              img.alt = '';
              img.style.transform = place;
              img.dataset.when = pic.when;
              img.dataset.expression = pic.expression || 'default';
              if (pic.width) { img.width = pic.width; img.height = pic.height; }
              img.src = pic.url;
              el.appendChild(img);
            }
            into.appendChild(el);
            for (const c of p.parts || []) addPart(c, el);
          }
          // The expression's Talking picture while talking, else its Quiet one, else the first expression's,
          // unless the part hides in expressions with no pictures of its own, or shows only in some.
          function show() {
            const first = (avatar && avatar.first) || 'default';
            const now = expression || first;
            for (const el of av.querySelectorAll('.part')) {
              const p = el.part || {};
              const only = p.onlyIn || [];
              el.classList.toggle('off', hidden.includes(p.id) || (only.length > 0 && !only.includes(now)));
              const pics = [...el.children].filter(c => c.tagName === 'IMG');
              const of = e => (talking && pics.find(i => i.dataset.expression === e && i.dataset.when === 'talking')) || pics.find(i => i.dataset.expression === e && i.dataset.when === 'quiet');
              const pick = of(now) || (p.missing === 'hide' ? null : of(first) || pics[0]);
              for (const i of pics) i.classList.toggle('on', i === pick);
            }
          }
          async function load() {
            const a = await (await fetch('/pngtuber.json', { cache: 'no-store' })).json();
            avatar = a;
            rev = a.rev;
            av.replaceChildren();
            (a.parts || []).forEach(p => addPart(p, av));
            av.style.setProperty('--hop', (a.motion && a.motion.hopPixels) || 12);
            help.style.display = (a.parts || []).some(p => (p.variants || []).length) ? 'none' : 'grid';
            fit();
            show();
          }
          function hop() {
            if (!avatar || !avatar.motion || !avatar.motion.talkHop) return;
            av.classList.remove('hop');
            void av.offsetWidth;
            av.classList.add('hop');
          }
          // Cuetra answers when talking starts or stops, or after 10 seconds with nothing new.
          async function live() {
            try {
              const r = await (await fetch('/pngtuber/live?after=' + v, { cache: 'no-store' })).json();
              if (r.rev !== rev) await load();
              const shown = (r.hidden || []).join('|');
              const changedLook = r.expression !== expression || shown !== hidden.join('|');
              expression = r.expression;
              hidden = r.hidden || [];
              if (r.talking !== talking) { talking = r.talking; show(); if (talking) hop(); }
              else if (changedLook) show();
              v = r.v;
              setTimeout(live, 0);
            } catch (x) { setTimeout(live, 1000); }   // Cuetra is closed or restarting
          }
          addEventListener('resize', fit);
          live();
        </script>
        """;
}
