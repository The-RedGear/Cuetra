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
            '/goals': () => [{ id: 'preview', name: 'Sub goal', state: 'running', value: 34, target: 50, percent: 68, reached: false, display: '34 / 50 subs', color: '#ff6b4a', colorPicked: false }],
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
    /// The preview: overlays on a checkerboard, the usual sign for see-through, like the one on Workspace.
    /// show is all or one overlay.
    /// </summary>
    public const string Scene = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra theme preview</title>
        <style>
          html, body { margin: 0; height: 100%; overflow: hidden; background: repeating-conic-gradient(#36383e 0 25%, #2a2c31 0 50%) 0 0 / 16px 16px; }
          #scene { position: absolute; left: 50%; top: 50%; width: 1280px; height: 720px; overflow: hidden; transform-origin: 0 0; }
          iframe { position: absolute; border: 0; background: transparent; }
        </style>
        <div id="scene"></div>
        <script>
          const q = new URLSearchParams(location.search), scene = document.getElementById('scene'), show = q.get('show') || 'all';
          function fit() { const s = Math.min(innerWidth / 1280, innerHeight / 720); scene.style.transform = `scale(${s}) translate(-50%,-50%)`; }
          addEventListener('resize', fit); fit();
          // Overlay: address options, then left, top, width, height.
          const all = {
            timer: ['id=preview&size=54', 20, 18, 340, 130],
            alerts: ['', 296, 14, 650, 200],
            leaderboard: ['size=22&align=right', 936, 14, 330, 320],
            chat: ['size=19&max=6', 12, 190, 420, 518],
            goal: ['id=preview&size=26', 446, 270, 480, 130],
            captions: ['size=30', 410, 520, 560, 190],
            credits: ['size=17&speed=26', 950, 344, 310, 376],
          };
          const alone = {
            timer: ['id=preview&size=130&align=center', 0, 250, 1280, 260],
            alerts: ['', 140, 270, 1000, 220],
            leaderboard: ['size=38&align=center', 0, 120, 1280, 520],
            chat: ['max=12', 340, 20, 600, 690],
            goal: ['id=preview&size=54', 190, 260, 900, 220],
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
        </script>
        """;
}
