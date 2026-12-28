namespace Cuetra.Core.Overlays;

/// <summary>What the overlay server adds to its pages for themes, and the preview on the Themes page.</summary>
static class OverlayThemePages
{
    /// <summary>
    /// The page with its theme after its own style: the CSS is already there when it opens, and
    /// /theme.js changes it while it is open. With the original look the added style is empty.
    /// </summary>
    public static string Dress(string page, string overlay, (string Rev, string Css) look, bool preview = false)
    {
        const string end = "</style>";
        var at = page.IndexOf(end, StringComparison.Ordinal) + end.Length;
        var from = preview ? " data-from=\"/theme-preview/theme.json\" data-every=\"120\"" : "";
        return page[..at]
            + $"\n<style id=\"cuetra-theme\">{look.Css}</style>\n"
            + (preview ? $"<script>\n{SampleData}\n</script>\n" : "")
            + $"<script src=\"/theme.js\" data-overlay=\"{overlay}\" data-rev=\"{look.Rev}\"{from}></script>"
            + page[at..];
    }

    /// <summary>
    /// Keeps a page's theme current. Your own pages can include it too: with a theme on, --cuetra-text,
    /// --cuetra-box, --cuetra-accent, --cuetra-accent2, --cuetra-font and --cuetra-corners are set.
    /// </summary>
    public const string Script = """
        (function(){
          const me = document.currentScript, overlay = me.dataset.overlay || '', from = me.dataset.from || '/theme.json', every = Number(me.dataset.every) || 500;
          let rev = me.dataset.rev || '', style = document.getElementById('cuetra-theme'), box = null;
          if (!style) { style = document.createElement('style'); style.id = 'cuetra-theme'; me.before(style); }
          const heard = [];
          const light = c => { const [r, g, b] = c.map(v => (v /= 255) <= .03928 ? v / 12.92 : Math.pow((v + .055) / 1.055, 2.4)); return .2126 * r + .7152 * g + .0722 * b; };
          // The lowest contrast on the box, over black and over white video.
          function worst(c) {
            const t = light(c), dark = light(box.rgb.map(v => v * box.solid)), bright = light(box.rgb.map(v => v * box.solid + 255 * (1 - box.solid)));
            return t > dark && t < bright ? 1 : t >= bright ? (t + .05) / (bright + .05) : (dark + .05) / (t + .05);
          }
          function readBox() {
            const v = getComputedStyle(document.documentElement);
            box = { rgb: v.getPropertyValue('--cuetra-box-rgb').trim().split(' ').map(Number), solid: Number(v.getPropertyValue('--cuetra-box-solid')) };
          }
          // red as #ff0000. A word that is no color stays as it is.
          function plain(color) {
            const pen = document.createElement('canvas').getContext('2d');
            pen.fillStyle = '#010203'; pen.fillStyle = color;
            return pen.fillStyle === '#010203' ? color : pen.fillStyle;
          }
          window.CuetraTheme = {
            /** True when this page wears a theme. */
            get on() { return !!rev; },
            /** Runs fn each time the theme changes. */
            onChange(fn) { heard.push(fn); },
            /** A viewer's color, made lighter or darker only when it would not read on the theme's box. */
            readable(color) {
              if (!rev || !color) return color;
              const m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(plain(color));
              if (!m) return color;
              if (!box) readBox();
              const hex = m[1].length === 3 ? [...m[1]].map(x => x + x).join('') : m[1];
              const c = [0, 2, 4].map(i => parseInt(hex.slice(i, i + 2), 16));
              if (worst(c) >= 4.5) return color;
              const to = worst([255, 255, 255]) >= worst([0, 0, 0]) ? 255 : 0;
              for (let k = .05; k < 1; k += .05) {
                const n = c.map(v => Math.round(v + (to - v) * k));
                if (worst(n) >= 4.5) return `rgb(${n.join(',')})`;
              }
              return to ? '#fff' : '#000';
            },
            /** Gives an element the color from the overlay's address, readable in every theme. */
            color(el, value) {
              const set = () => el.style.setProperty('--color', this.readable(value));
              set(); heard.push(set);
            }
          };
          async function poll() {
            try {
              const r = await (await fetch(from + '?for=' + encodeURIComponent(overlay) + '&rev=' + rev, { cache: 'no-store' })).json();
              if (r.rev !== rev && typeof r.css === 'string') {
                rev = r.rev; style.textContent = r.css; box = null;
                for (const fn of heard) try { fn(); } catch (x) { console.error(x); }
              }
            } catch (x) { } finally { setTimeout(poll, every); }
          }
          setTimeout(poll, every);
        })();
        """;

    /// <summary>Runs first on a preview page: the real page, with sample viewers instead of what Cuetra is doing now.</summary>
    const string SampleData = """
        (function(){
          const real = window.fetch.bind(window), now = () => Date.now();
          let deliver = () => { }, id = 0;
          window.__cuetraPreview = { attach(fn) { deliver = (name, data) => fn({ event: name, data }); } };
          const said = (Platform, Name, Color, text) => ({ Kind: 'chat', Platform, Name, Color, Badges: [], Parts: [{ Text: text }] });
          const event = (EventKind, text, more) => ({ Kind: 'event', EventKind, Parts: more ? [{ Text: text }, { Text: more, Said: true }] : [{ Text: text }] });
          const chat = [
            said('twitch', 'PixelFern', '#1E90FF', 'that jump was SO close'),
            said('youtube', 'Marlowe', '#FFD166', 'first time here, loving the vibe already'),
            event('sub', 'NovaPlays subscribed for 7 months', 'Seven months of pure chaos, thank you!'),
            said('twitch', 'quietstorm', '#8A2BE2', 'try the left door'),
            said('kick', 'BeanCounter', '#53FC18', 'left door is a trap, trust me'),
            event('raid', 'Captain_Juniper raided with 84 viewers'),
            said('twitch', 'SableFox', '#B22222', 'hello raiders! grab a seat'),
            said('twitch', 'Odette', '', 'chat, do we trust the door guy'),
          ];
          const line = () => Object.assign({ Id: 'p' + id, At: now() }, chat[id++ % chat.length]);
          const alerts = ['NovaPlays just subscribed!', 'Captain_Juniper is raiding with 84 viewers!', 'Marlowe tipped $10.00'];
          const spoken = { speaking: true, user: 'PixelFern', voice: 'Aria', color: '#1E90FF', text: 'Okay chat, which door are we taking, left or right?' };
          const ends = now() + 5025000, opened = now();
          const answers = {
            '/alert': () => { const at = (now() - opened) % 6000, n = Math.floor((now() - opened) / 6000); return at > 5200 ? null : { message: alerts[n % 3], until: now() + 700 }; },
            '/timers': () => [{ id: 'preview', mode: 'countdown', state: 'running', endsAt: ends, now: now(), display: '1:23:45' }],
            '/voice.json': () => spoken,
            '/credits.json': () => ({ sections: [
              { title: 'New subscribers', entries: [{ name: 'NovaPlays' }, { name: 'quietstorm' }] },
              { title: 'Raiders', amountWord: 'viewers', entries: [{ name: 'Captain_Juniper', amount: 84 }] },
              { title: 'Top chatters', amountWord: 'messages', entries: [{ name: 'PixelFern', amount: 212 }, { name: 'SableFox', amount: 148 }] } ] }),
            '/leaderboard.json': () => ({ statTitle: 'Top chatters', entries: [['PixelFern', '1,204'], ['SableFox', '987'], ['NovaPlays', '845'], ['Marlowe', '610'], ['quietstorm', '442']].map(([user, display], i) => ({ rank: i + 1, user, display })) }),
            // Box, badges and size as set for the real chat overlay.
            '/chat.json': async () => {
              let settings = {};
              try { settings = (await (await real('/chat.json')).json()).settings || {}; } catch (x) { }
              return { settings: Object.assign({}, settings, { fade: 0, max: 12 }), lines: chat.map(line) };
            },
          };
          window.fetch = (url, options) => {
            const answer = answers[String(url).split('?')[0]];
            return answer ? Promise.resolve(answer()).then(a => ({ json: async () => a })) : real(url, options);
          };
          setInterval(() => deliver('chat.line', line()), 2600);
        })();
        """;

    /// <summary>
    /// The preview: overlays over a busy, moving game picture made on the spot, so it needs no files.
    /// show is all or one overlay, back is game, bright or dark.
    /// </summary>
    public const string Scene = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra theme preview</title>
        <style>
          html, body { margin: 0; height: 100%; overflow: hidden; background: #0b0c10; }
          #scene { position: absolute; left: 50%; top: 50%; width: 1280px; height: 720px; overflow: hidden; transform-origin: 0 0; }
          canvas { position: absolute; inset: 0; }
          iframe { position: absolute; border: 0; background: transparent; }
        </style>
        <div id="scene"><canvas id="game" width="1280" height="720"></canvas></div>
        <script>
          const q = new URLSearchParams(location.search), scene = document.getElementById('scene'), show = q.get('show') || 'all', back = q.get('back') || 'game';
          function fit() { const s = Math.min(innerWidth / 1280, innerHeight / 720); scene.style.transform = `scale(${s}) translate(-50%,-50%)`; }
          addEventListener('resize', fit); fit();
          // Overlay: address options, then left, top, width, height.
          const all = {
            timer: ['id=preview&size=54', 20, 18, 340, 130],
            alerts: ['', 296, 14, 650, 200],
            leaderboard: ['size=22&align=right', 936, 14, 330, 320],
            chat: ['size=19&max=6', 12, 190, 420, 518],
            captions: ['size=30', 410, 520, 560, 190],
            credits: ['size=17&speed=26', 950, 344, 310, 376],
          };
          const alone = {
            timer: ['id=preview&size=130&align=center', 0, 250, 1280, 260],
            alerts: ['', 140, 270, 1000, 220],
            leaderboard: ['size=38&align=center', 0, 120, 1280, 520],
            chat: ['max=12', 340, 20, 600, 690],
            captions: ['size=44', 120, 300, 1040, 330],
            credits: ['size=32&speed=60', 240, 0, 800, 720],
          };
          for (const [name, [options, x, y, w, h]] of Object.entries(alone[show] ? { [show]: alone[show] } : all)) {
            const f = document.createElement('iframe');
            f.src = '/theme-preview/' + name + (options ? '?' + options : '');
            f.title = name;
            Object.assign(f.style, { left: x + 'px', top: y + 'px', width: w + 'px', height: h + 'px' });
            scene.appendChild(f);
          }
          const g = document.getElementById('game').getContext('2d');
          const rnd = n => { const v = Math.sin(n * 127.1 + 11.7) * 43758.5453; return v - Math.floor(v); };
          function hills(base, tall, color, seed, move) {
            g.fillStyle = color; g.beginPath(); g.moveTo(0, 720);
            for (let x = 0; x <= 1280; x += 16) { const u = (x + move) / 160; g.lineTo(x, base - tall * (.5 + .3 * Math.sin(u + seed) + .2 * Math.sin(u * 2.7 + seed * 3))); }
            g.lineTo(1280, 720); g.fill();
          }
          function draw(t) {
            const move = t / 60, bright = back === 'bright', dark = back === 'dark';
            const sky = g.createLinearGradient(0, 0, 0, 720);
            const c = bright ? ['#ffffff', '#fdf6e3', '#f5fbff'] : dark ? ['#05060a', '#0b1020', '#101522'] : ['#3a78d8', '#9fd3f5', '#ffe3ad'];
            c.forEach((x, i) => sky.addColorStop(i / 2, x));
            g.fillStyle = sky; g.fillRect(0, 0, 1280, 720);
            if (bright || dark) {
              for (let i = 0; i < 70; i++) {
                g.fillStyle = bright ? `rgba(${200 + rnd(i) * 55},${215 + rnd(i + 9) * 40},255,.55)` : `rgba(${40 + rnd(i) * 40},${50 + rnd(i + 9) * 40},90,.35)`;
                const s = 20 + rnd(i + 3) * 120; g.fillRect((rnd(i + 5) * 1500 + move * (.3 + rnd(i))) % 1500 - 160, rnd(i + 7) * 720, s, s * .6);
              }
              return;
            }
            g.fillStyle = '#fff8d8'; g.beginPath(); g.arc(860, 150, 62, 0, 7); g.fill();
            for (let i = 0; i < 9; i++) {
              const x = (rnd(i) * 1500 + move * (.25 + rnd(i + 2) * .3)) % 1600 - 170, y = 40 + rnd(i + 4) * 190;
              g.fillStyle = 'rgba(255,255,255,.9)';
              for (let k = 0; k < 4; k++) { g.beginPath(); g.arc(x + k * 34, y + (k % 2) * 9, 26 + rnd(i * 5 + k) * 14, 0, 7); g.fill(); }
            }
            hills(430, 150, '#6f8fc4', 1, move * .3); hills(510, 150, '#3f7f6a', 4, move * .6);
            for (let i = 0; i < 34; i++) {
              const x = (i * 52 - move * .9 % 52 + rnd(i) * 20) - 40, y = 545 + rnd(i + 6) * 30, h = 70 + rnd(i + 8) * 90;
              g.fillStyle = ['#1f5a3c', '#2d7a46', '#4fa04f', '#c96f2e'][i % 4];
              g.beginPath(); g.moveTo(x, y); g.lineTo(x + 30, y - h); g.lineTo(x + 60, y); g.fill();
            }
            g.fillStyle = '#7ccf55'; g.fillRect(0, 560, 1280, 30); g.fillStyle = '#8a5a36'; g.fillRect(0, 590, 1280, 130);
            const off = move * 2 % 80;
            for (let r = 0; r < 4; r++) for (let x = -80; x < 1360; x += 80) {
              g.fillStyle = (r + Math.round(x / 80)) % 2 ? '#9d6b42' : '#744a2c'; g.fillRect(x - off + (r % 2) * 40 + 80, 594 + r * 32, 76, 28);
            }
            for (let i = 0; i < 6; i++) {
              const x = 420 + i * 74, y = 470 - Math.abs(Math.sin(t / 420 + i * .5)) * 26;
              g.fillStyle = '#ffd23e'; g.beginPath(); g.ellipse(x, y, 15 * Math.abs(Math.cos(t / 300 + i)) + 3, 17, 0, 0, 7); g.fill();
              g.strokeStyle = '#fff6c2'; g.lineWidth = 3; g.stroke();
            }
            const jump = Math.max(0, Math.sin(t / 420)) * 80;
            g.fillStyle = '#e8453c'; g.fillRect(610, 494 - jump, 44, 40); g.fillStyle = '#ffe0c2'; g.fillRect(614, 466 - jump, 36, 30); g.fillStyle = '#24314f'; g.fillRect(612, 534 - jump, 16, 26); g.fillRect(636, 534 - jump, 16, 26);
          }
          (function frame(t) { draw(t || 0); setTimeout(() => requestAnimationFrame(frame), 40); })(0);
        </script>
        """;
}
