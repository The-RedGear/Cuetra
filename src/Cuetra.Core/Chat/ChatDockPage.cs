namespace Cuetra.Core.Chat;

/// <summary>
/// The OBS dock page at /dock: the Chat window at dock width. Everything comes from ChatDock's
/// calls; names and messages are always put in as text, never as markup, and pictures only load
/// from http and https addresses.
/// </summary>
public static class ChatDockPage
{
    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Cuetra Chat</title>
<style>
:root { --bg:#161618; --panel:#1E1E22; --raised:#2A2A2F; --input:#111113; --line:#33333A; --line2:#46464D; --menu:#232327;
        --text:#F4F4F6; --muted:#B4B4BC; --faint:#85858F; --accent:#FF6B4A; --sel:#2B2B30; --ok:#4CC38A; --warn:#E0A030; --bad:#FF6B6B;
        --size:14px; --glow:rgba(255,107,74,.45); --glow2:rgba(255,107,74,.75); }
* { box-sizing:border-box; }
html, body { margin:0; height:100%; background:var(--bg); color:var(--text); font:13px/1.4 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif; overflow:hidden; }
button { font:inherit; color:inherit; background:none; border:0; padding:0; cursor:pointer; }
svg.i { width:16px; height:16px; display:block; }
.g { font-family:"Segoe Fluent Icons","Segoe MDL2 Assets"; font-style:normal; line-height:1; }
#app { display:flex; flex-direction:column; height:100%; }
.hidden { display:none !important; }

/* top bar */
.tabs { height:38px; flex:none; display:flex; align-items:center; gap:2px; padding:0 6px; border-bottom:1px solid var(--line); }
.tab { width:34px; height:30px; border-radius:6px; display:grid; place-items:center; color:var(--faint); position:relative; }
.tab:hover { background:var(--sel); color:var(--text); }
.tab.on { color:var(--text); }
.tab.on::after { content:""; position:absolute; bottom:-4px; left:8px; right:8px; height:2px; border-radius:2px; background:var(--accent); }
.tab .n { position:absolute; top:0; right:0; background:var(--accent); color:#fff; font-size:9px; font-weight:700; border-radius:7px; padding:0 4px; }
.tab .logo { width:17px; height:17px; }
.grow { flex:1; }
.live { font-size:11px; color:var(--muted); display:flex; align-items:center; gap:5px; margin-right:4px; white-space:nowrap; }
.live i { width:7px; height:7px; border-radius:50%; background:var(--faint); }
.live.on i { background:var(--ok); }

/* chat */
.view { flex:1; min-height:0; display:flex; flex-direction:column; position:relative; }
.list { flex:1; overflow-y:auto; overflow-x:hidden; padding:4px 0; scrollbar-width:thin; scrollbar-color:#3A3A42 transparent; }
.empty { color:var(--faint); text-align:center; padding:30px 18px; font-size:12.5px; }
.m { padding:4px 10px; font-size:var(--size); line-height:1.45; position:relative; overflow-wrap:anywhere; border-left:3px solid transparent; }
.m:hover { background:var(--sel); }
.alt .m:nth-child(even) { background:#1A1A1D; }
.alt .m:nth-child(even):hover { background:var(--sel); }
.m .time { color:var(--faint); font-size:.85em; margin-right:5px; font-variant-numeric:tabular-nums; }
.logo { width:15px; height:15px; border-radius:4px; display:inline-grid; place-items:center; vertical-align:-2px; margin-right:3px; }
.logo svg { width:10px; height:10px; }
.bd { width:16px; height:16px; vertical-align:-3px; margin-right:3px; border-radius:3px; }
.bdx { display:inline-grid; place-items:center; width:16px; height:16px; border-radius:3px; background:var(--raised); color:var(--muted); font-size:9px; font-weight:700; vertical-align:-3px; margin-right:3px; }
.nm { font-weight:700; }
.colon { color:var(--muted); margin-right:4px; }
.emote { height:1.65em; vertical-align:middle; margin:-.2em 1px; }
.gif { display:block; height:112px; margin:4px 0 2px; }
.gif img, .gif canvas { height:112px; width:auto; max-width:100%; object-fit:contain; border-radius:6px; }
.m.del .gif { opacity:.4; }
.m.dim { opacity:.4; }
.tag { margin-left:6px; font-size:9.5px; font-weight:700; letter-spacing:.06em; }
.m.del .words { color:var(--faint); text-decoration:line-through; }
.m.del .emote { opacity:.4; }
.m.self .nm::before { content:""; }
.m.ev { font-weight:600; }
.m.ev .said { color:var(--muted); font-weight:400; margin-left:6px; }
.k-sub { border-left-color:#9146FF; background:#1C1A24; }
.k-raid { border-left-color:#FF8A3D; background:#221B16; }
.k-money { border-left-color:#E0A030; background:#221E14; }
.k-membership { border-left-color:#2EA44F; background:#15221A; }
.k-reward { border-left-color:#8B5CF6; }
.k-follow { border-left-color:#E0399F; }
.k-other { border-left-color:var(--line2); }
.pill { position:absolute; left:50%; transform:translateX(-50%); background:var(--accent); color:#fff; font-size:12px; font-weight:600; border-radius:14px; padding:4px 12px; box-shadow:0 4px 14px rgba(0,0,0,.4); z-index:3; }
.pill.bottom { bottom:8px; } .pill.top { top:8px; }

/* hover bar: floats over the top right of the line, so the text never moves */
.bar { position:absolute; right:6px; top:-13px; display:flex; gap:1px; background:var(--menu); border:1px solid var(--line2); border-radius:7px; padding:2px; box-shadow:0 3px 10px rgba(0,0,0,.45); z-index:2; }
.m:first-child .bar { top:2px; }
.bb { width:26px; height:24px; border-radius:5px; display:grid; place-items:center; color:var(--muted); }
.bb:hover { background:var(--raised); color:var(--text); }
.bb .g { font-size:13px; }
.bb svg.i { width:14px; height:14px; }

/* menus */
.menu { position:fixed; min-width:190px; max-width:260px; background:var(--menu); border:1px solid var(--line2); border-radius:8px; padding:4px; box-shadow:0 8px 24px rgba(0,0,0,.5); z-index:20; font-size:12.5px; max-height:70vh; overflow-y:auto; }
.mi { display:flex; align-items:center; gap:9px; padding:6px 8px; border-radius:5px; width:100%; text-align:left; }
.mi:hover, .mi.hi { background:var(--sel); }
.mi .ic { width:16px; display:grid; place-items:center; color:var(--muted); flex:none; }
.mi .ic .g { font-size:13px; }
.mi .ck { margin-left:auto; color:var(--accent); }
.mi.bad { color:var(--bad); }
.sep { border-top:1px solid var(--line); margin:4px 2px; }
.mh { color:var(--faint); font-size:11px; font-weight:600; padding:6px 8px 2px; }

/* composer */
.composer { flex:none; border-top:1px solid var(--line); padding:7px 8px; position:relative; }
.note { font-size:12px; padding:0 2px 6px; color:var(--muted); }
.note.bad { color:var(--bad); }
.simbar { display:flex; align-items:center; gap:8px; font-size:12px; color:var(--text); background:rgba(224,160,48,.16); border-radius:7px; padding:4px 4px 4px 9px; margin-bottom:6px; }
.simbar span { flex:1; min-width:0; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.simbar button { padding:3px 9px; border-radius:6px; background:var(--raised); }
.simbar button.on { outline:1px solid var(--accent); }
#simnote span { white-space:normal; }
.m.note { background:rgba(224,160,48,.16); }
.box { display:flex; align-items:flex-end; gap:2px; background:var(--input); border:1px solid var(--line2); border-radius:9px; padding:3px; }
.box:focus-within { border-color:var(--accent); }
/* the box's animation (Chat settings, Message box): glow, lift or pulse; times come from Cuetra */
.box { position:relative; --mf:180ms; --mt:140ms; --ms:360ms; }
.box.m-glow, .box.m-lift { transition:box-shadow var(--mf) ease-out, transform var(--mf) ease-out; }
.box.m-glow:focus-within { box-shadow:0 0 14px -2px var(--glow); }
.box.m-glow.typed { box-shadow:0 0 16px 0 var(--glow2); transition-duration:calc(var(--mt) * .3); }
.box.m-glow.sent { animation:boxflash var(--ms) ease-out; }
.box.m-lift:focus-within { transform:translateY(-2px); box-shadow:0 3px 12px rgba(0,0,0,.35); }
.box.m-lift.sent { animation:boxpress var(--ms) ease-out; }
.box.m-pulse.sent::after { content:""; position:absolute; inset:-1px; border-radius:10px; border:1.5px solid var(--accent); pointer-events:none; animation:boxring var(--ms) ease-out forwards; }
@keyframes boxflash { 0% { box-shadow:0 0 18px 2px var(--glow2); } 100% { box-shadow:0 0 14px -2px var(--glow); } }
@keyframes boxpress { 25% { transform:translateY(-2px) scale(.985); } 100% { transform:translateY(-2px) scale(1); } }
@keyframes boxring { from { inset:-1px; opacity:.8; } to { inset:-8px; opacity:0; } }
@media (prefers-reduced-motion: reduce) { .box.m-glow, .box.m-lift { transition:none; } .box.sent, .box.sent::after { animation:none !important; } }
.ib { width:28px; height:28px; border-radius:6px; display:grid; place-items:center; color:var(--muted); flex:none; }
.ib:hover { background:var(--raised); color:var(--text); }
.fieldwrap { flex:1; min-width:0; position:relative; align-self:center; }
.field { min-height:22px; max-height:110px; overflow-y:auto; outline:none; font-size:var(--size); padding:3px 4px; white-space:pre-wrap; overflow-wrap:anywhere; line-height:1.45; }
.field .emote { height:1.55em; }
.ph { position:absolute; left:4px; top:3px; color:var(--faint); pointer-events:none; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; right:0; font-size:var(--size); }
.plat { display:flex; gap:3px; padding:0 4px; border-left:1px solid var(--line); border-right:1px solid var(--line); align-self:center; height:22px; align-items:center; }
.plat button { opacity:1; }
.plat button.off { opacity:.28; filter:grayscale(1); }
.plat .logo { width:19px; height:19px; margin:0; vertical-align:0; }
.plat .logo svg { width:12px; height:12px; }
.send { width:30px; height:28px; border-radius:7px; background:var(--accent); display:grid; place-items:center; color:#fff; flex:none; }
.send svg.i { width:14px; height:14px; }
.under { display:flex; align-items:center; gap:5px; margin-top:6px; }
.under.none { display:none; }
.qas { display:flex; align-items:center; gap:5px; flex-wrap:wrap; flex:1; min-width:0; }
/* the speech player's buttons, on the right under the box */
.player { display:flex; align-items:center; gap:1px; flex:none; margin-left:auto; position:relative; }
.player .qc { height:22px; min-width:22px; padding:0 7px; border-radius:11px; background:var(--raised); color:var(--text); font-size:11.5px; font-weight:600; margin-left:3px; }
.player .qc:hover, .player .qc.open { background:var(--accent); color:#fff; }
.qlist { position:absolute; right:0; bottom:calc(100% + 6px); width:260px; max-height:240px; overflow:auto; background:var(--panel); border:1px solid var(--line); border-radius:10px; box-shadow:0 8px 24px rgba(0,0,0,.35); padding:6px; z-index:30; }
.qlist .qh { font-size:11px; font-weight:600; color:var(--muted); padding:2px 6px 6px; }
.qlist .qi { display:flex; align-items:center; gap:6px; padding:5px 6px; border-radius:6px; }
.qlist .qi:hover { background:var(--raised); }
.qlist .qt { flex:1; min-width:0; }
.qlist .qt b { display:block; font-size:11.5px; font-weight:600; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
.qlist .qt span { display:block; font-size:12px; color:var(--muted); white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
.qlist .qx { width:22px; height:22px; border-radius:6px; display:grid; place-items:center; color:var(--muted); flex:none; }
.qlist .qx:hover { background:var(--bad, #e5484d); color:#fff; }
.player .now { color:var(--muted); font-size:12px; max-width:120px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; margin-right:4px; }
.player .pb { width:26px; height:26px; border-radius:6px; display:grid; place-items:center; color:var(--muted); }
.player .pb:hover:not(:disabled) { background:var(--raised); color:var(--text); }
.player .pb:disabled { opacity:.35; cursor:default; }
.player .pb .g { font-size:11px; }
.player .pp { width:26px; height:26px; border-radius:13px; background:var(--accent); color:#fff; display:grid; place-items:center; margin:0 2px; }
.player .pp .g { font-size:10px; }
.qa { width:28px; height:28px; border-radius:7px; display:grid; place-items:center; color:#fff; background:var(--raised); }
.qa .g { font-size:14px; } .qa svg.i { width:15px; height:15px; }

/* suggestions and the emote panel */
.pop { position:absolute; left:8px; right:8px; bottom:calc(100% - 4px); background:var(--menu); border:1px solid var(--line2); border-radius:9px; box-shadow:0 8px 24px rgba(0,0,0,.5); z-index:10; }
.sug { padding:4px; max-height:260px; overflow-y:auto; }
.sg { display:flex; align-items:center; gap:9px; padding:5px 7px; border-radius:6px; }
.sg.hi { background:var(--sel); }
.sg img { width:26px; height:26px; object-fit:contain; }
.sg small { margin-left:auto; color:var(--faint); font-size:11px; }
.sg b { font-weight:600; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.sg .logo { margin:0; flex:none; }
.panel { height:300px; display:flex; flex-direction:column; }
.panel .search { margin:8px; }
.grid { flex:1; overflow-y:auto; padding:0 6px 8px; display:grid; grid-template-columns:repeat(auto-fill, minmax(38px, 1fr)); gap:2px; align-content:start; }
.grid button { height:38px; border-radius:6px; display:grid; place-items:center; }
.grid button:hover { background:var(--sel); }
.grid img { max-width:30px; max-height:30px; }
.gh { grid-column:1 / -1; color:var(--faint); font-size:11px; font-weight:600; padding:6px 4px 2px; }

/* settings */
.shead { height:38px; flex:none; display:flex; align-items:center; gap:6px; padding:0 6px; border-bottom:1px solid var(--line); font-weight:600; }
.scroll { flex:1; overflow-y:auto; scrollbar-width:thin; scrollbar-color:#3A3A42 transparent; }
.slist { padding:6px; display:flex; flex-direction:column; gap:2px; }
.si { display:flex; align-items:center; gap:10px; padding:8px; border-radius:7px; text-align:left; width:100%; }
.si:hover { background:var(--sel); }
.si .ico { width:30px; height:30px; border-radius:8px; display:grid; place-items:center; background:var(--raised); color:var(--muted); flex:none; }
.si .ico .g { font-size:15px; }
.si small { display:block; color:var(--faint); font-size:11px; }
.page { padding:10px 12px 16px; display:flex; flex-direction:column; gap:14px; }
.grp { display:flex; flex-direction:column; gap:10px; }
.gt { font-size:11px; font-weight:700; letter-spacing:.06em; color:var(--faint); text-transform:uppercase; }
.lbl { font-weight:600; font-size:12.5px; margin-bottom:5px; }
.hint { color:var(--faint); font-size:11.5px; }
.row { display:flex; align-items:center; gap:10px; }
.row > div { flex:1; min-width:0; }
.sw { width:34px; height:19px; border-radius:10px; background:#45454C; position:relative; flex:none; transition:background .15s; }
.sw::after { content:""; position:absolute; left:2px; top:2px; width:15px; height:15px; border-radius:50%; background:#fff; transition:left .15s; }
.sw.on { background:var(--accent); } .sw.on::after { left:17px; }
input[type=text], select { width:100%; background:var(--input); border:1px solid var(--line2); border-radius:7px; padding:6px 9px; color:var(--text); font:inherit; outline:none; }
input[type=text]:focus, select:focus { border-color:var(--accent); }
select option { background:var(--panel); }
input[type=range] { width:100%; accent-color:var(--accent); }
.btn { border:1px solid var(--line2); border-radius:7px; padding:6px 11px; display:inline-flex; gap:6px; align-items:center; font-size:12.5px; background:var(--raised); white-space:nowrap; }
.btn:hover { border-color:var(--faint); }
.btn.bad { color:var(--bad); }
.btn .g { font-size:12px; }
.squares { display:flex; gap:6px; flex-wrap:wrap; }
.sq { width:32px; height:32px; border-radius:8px; display:grid; place-items:center; color:#fff; background:var(--raised); position:relative; }
.sq .g { font-size:15px; } .sq svg.i { width:16px; height:16px; }
.sq.sel { box-shadow:0 0 0 2px var(--bg), 0 0 0 4px var(--accent); }
.sq.coll::after { content:"\22EE"; position:absolute; right:-3px; bottom:-4px; font-size:11px; color:var(--muted); }
.sq.add { background:transparent; border:1px dashed var(--line2); color:var(--muted); font-size:17px; }
.editor { background:var(--panel); border:1px solid var(--line); border-radius:9px; padding:10px; display:flex; flex-direction:column; gap:10px; }
.swatches { display:flex; gap:5px; flex-wrap:wrap; }
.swatch { width:22px; height:22px; border-radius:6px; }
.swatch.sel { box-shadow:0 0 0 2px var(--bg), 0 0 0 3px var(--text); }
.icons { display:grid; grid-template-columns:repeat(auto-fill, minmax(30px,1fr)); gap:3px; max-height:132px; overflow-y:auto; }
.icons button { height:30px; border-radius:6px; display:grid; place-items:center; color:var(--muted); }
.icons button:hover { background:var(--sel); color:var(--text); }
.icons button.sel { background:var(--sel); color:var(--accent); }
.icons .g { font-size:15px; }
.msg { font-size:12px; color:var(--muted); }
.msg.bad { color:var(--bad); }
.cover { position:absolute; inset:0; background:var(--bg); display:flex; flex-direction:column; align-items:center; justify-content:center; gap:8px; padding:24px; text-align:center; color:var(--muted); z-index:30; }
.cover b { color:var(--text); font-size:14px; }
@media (prefers-reduced-motion: no-preference) {
  .m.fresh { animation:in .22s ease-out; }
  .menu, .pop { animation:pop .14s ease-out; }
}
@keyframes in { from { opacity:0; transform:translateY(4px); } to { opacity:1; transform:none; } }
@keyframes pop { from { opacity:0; transform:translateY(3px); } to { opacity:1; transform:none; } }
</style>
</head>
<body>
<svg width="0" height="0" style="position:absolute">
  <defs>
    <symbol id="tw" viewBox="0 0 2400 2800"><path fill="#fff" d="M500,0L0,500v1800h600v500l500-500h400l900-900V0H500z M2200,1300l-400,400h-400l-350,350v-350H600V200h1600V1300z M1700,550h200v600h-200z M1150,550h200v600h-200z"/></symbol>
    <symbol id="yt" viewBox="0 0 24 24"><path fill="#fff" d="M23.498 6.186a3.016 3.016 0 0 0-2.122-2.136C19.505 3.545 12 3.545 12 3.545s-7.505 0-9.377.505A3.017 3.017 0 0 0 .502 6.186C0 8.07 0 12 0 12s0 3.93.502 5.814a3.016 3.016 0 0 0 2.122 2.136c1.871.505 9.376.505 9.376.505s7.505 0 9.377-.505a3.015 3.015 0 0 0 2.122-2.136C24 15.93 24 12 24 12s0-3.93-.502-5.814zM9.545 15.568V8.432L15.818 12l-6.273 3.568z"/></symbol>
    <symbol id="kk" viewBox="0 0 26 26"><path fill="#53FC18" d="M1 0H9.76711V5.79452H12.589V2.82193H15.5616V0H24.1781V8.61645H21.3561V11.589H18.3836V14.411H21.3561V17.3836H24.1781V26H15.5616V23.1781H12.589V20.2055H9.76711V26H1V0Z"/></symbol>
    <symbol id="chat" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.7" d="M4 5h16v11H9l-5 4z"/></symbol>
    <symbol id="spark" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.7" d="M12 3l2 6 6 2-6 2-2 6-2-6-6-2 6-2z"/></symbol>
    <symbol id="gear" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.7" d="M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z M12 2v3 M12 19v3 M2 12h3 M19 12h3 M5 5l2 2 M17 17l2 2 M5 19l2-2 M17 7l2-2"/></symbol>
    <symbol id="menu" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.8" d="M4 7h16 M4 12h16 M4 17h16"/></symbol>
    <symbol id="smile" viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" fill="none" stroke="currentColor" stroke-width="1.7"/><path fill="none" stroke="currentColor" stroke-width="1.7" d="M8 14s1.5 2 4 2 4-2 4-2 M9 9.5v.5 M15 9.5v.5"/></symbol>
    <symbol id="sendi" viewBox="0 0 24 24"><path fill="currentColor" d="M3 20l18-8L3 4l2 7 9 1-9 1z"/></symbol>
    <symbol id="reply" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.7" d="M10 8L5 12l5 4 M5 12h9a5 5 0 0 1 5 5v1"/></symbol>
    <symbol id="timer" viewBox="0 0 24 24"><circle cx="12" cy="13" r="7" fill="none" stroke="currentColor" stroke-width="1.7"/><path fill="none" stroke="currentColor" stroke-width="1.7" d="M12 9v4l2 2 M10 3h4"/></symbol>
    <symbol id="trash" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.7" d="M5 7h14 M9 7V4h6v3 M7 7l1 13h8l1-13"/></symbol>
    <symbol id="more" viewBox="0 0 24 24"><circle cx="12" cy="6" r="1.6" fill="currentColor"/><circle cx="12" cy="12" r="1.6" fill="currentColor"/><circle cx="12" cy="18" r="1.6" fill="currentColor"/></symbol>
    <symbol id="back" viewBox="0 0 24 24"><path fill="none" stroke="currentColor" stroke-width="1.8" d="M15 5l-7 7 7 7"/></symbol>
  </defs>
</svg>
<div id="app">
  <div id="chatView" class="view">
    <div class="tabs" id="tabs"></div>
    <div class="list" id="list"></div>
    <div class="composer" id="composer">
      <div class="note hidden" id="note"></div>
      <div class="simbar hidden" id="simbar"><span title="It plays here, in Cuetra and on your chat overlay. Nothing is sent or saved.">Simulated chat</span><button data-speed="slow">Slow</button><button data-speed="normal">Normal</button><button data-speed="fast">Fast</button><button id="simStop">Stop</button></div>
      <div class="simbar hidden" id="simnote"><span></span></div>
      <div class="box">
        <button class="ib" id="menuBtn" title="Menu"><svg class="i"><use href="#menu"/></svg></button>
        <div class="fieldwrap">
          <div class="ph" id="ph">Send a message. : for emotes</div>
          <div class="field" id="field" contenteditable="true" spellcheck="true" role="textbox" aria-label="Message"></div>
        </div>
        <div class="plat" id="plat"></div>
        <button class="ib" id="emoteBtn" title="Emotes"><svg class="i"><use href="#smile"/></svg></button>
        <button class="send" id="sendBtn" title="Send (Enter)"><svg class="i"><use href="#sendi"/></svg></button>
      </div>
      <div class="under" id="underRow"><div class="qas" id="under"></div><div class="player" id="player"></div></div>
    </div>
  </div>
  <div id="setView" class="view hidden"></div>
</div>
<div class="cover hidden" id="cover"></div>
<script>
(function () {
'use strict';
const key = new URLSearchParams(location.search).get('key') || '';
const $ = id => document.getElementById(id);
const list = $('list'), field = $('field'), ph = $('ph'), note = $('note');
const S = { state: null, seq: -1, lines: [], tab: 'all', on: {}, history: [], hAt: -1, hDraft: '', emotes: null, recent: [],
            paused: false, unseen: 0, page: null, qPlace: 'chat.quick-message', qSel: null, online: false };

// ---------- talking to Cuetra ----------
async function api(path, body) {
  const r = await fetch('/dock/' + path, {
    method: body === undefined ? 'GET' : 'POST', cache: 'no-store',
    headers: Object.assign({ 'X-Dock-Key': key }, body === undefined ? {} : { 'Content-Type': 'application/json' }),
    body: body === undefined ? undefined : JSON.stringify(body)
  });
  let j = null; try { j = await r.json(); } catch (e) { }
  if (r.status === 401) { cover('This dock link no longer works', (j && j.error) || 'Copy the OBS dock link from Cuetra again.'); throw new Error('key'); }
  if (!r.ok && j && j.error) return { ok: false, error: j.error };
  return j || {};
}
function cover(title, text) {
  const c = $('cover'); c.replaceChildren(el('b', null, title), el('div', null, text)); c.classList.remove('hidden');
}
function uncover() { $('cover').classList.add('hidden'); }
function say(text, bad) {
  if (!text) { note.classList.add('hidden'); return; }
  note.textContent = text; note.className = 'note' + (bad ? ' bad' : '');
  clearTimeout(say.t); say.t = setTimeout(() => note.classList.add('hidden'), bad ? 9000 : 3500);
}
function result(r) { if (r && r.ok === false) say(r.error, true); else if (r && r.notice) say(r.notice); return r; }

// ---------- small builders: text only, never markup ----------
function el(tag, cls, text) { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
function svgUse(id, cls) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('class', cls || 'i');
  const u = document.createElementNS('http://www.w3.org/2000/svg', 'use'); u.setAttribute('href', '#' + id); s.appendChild(u); return s;
}
function safeUrl(u) { return typeof u === 'string' && /^https?:\/\//i.test(u) ? u : null; }
function img(url, cls, alt) { const i = el('img', cls); const u = safeUrl(url); if (u) i.src = u; i.alt = alt || ''; i.draggable = false; return i; }
// A GIF a viewer sent: a box of fixed height, so the list does not jump when it loads. Still shows its first frame.
function gif(p) {
  const box = el('span', 'gif'); box.title = p.text;
  const i = img(p.img, '', p.text);
  if (p.gif === 'still') {
    i.style.visibility = 'hidden';
    i.addEventListener('load', () => { const c = document.createElement('canvas'); c.width = i.naturalWidth; c.height = i.naturalHeight; c.getContext('2d').drawImage(i, 0, 0); c.title = p.text; i.replaceWith(c); }, { once: true });
  }
  i.addEventListener('error', () => box.replaceWith(document.createTextNode('GIF: ' + p.text)), { once: true });
  box.appendChild(i);
  return box;
}
function logo(platform) {
  const p = (platform || '').toLowerCase();
  const s = el('span', 'logo');
  s.style.background = p === 'twitch' ? '#9146FF' : p === 'youtube' ? '#CC0000' : p === 'kick' ? '#0B0B0B' : '#45454C';
  s.title = p === 'twitch' ? 'Twitch' : p === 'youtube' ? 'YouTube' : p === 'kick' ? 'Kick' : platform;
  if (p === 'twitch' || p === 'youtube' || p === 'kick') s.appendChild(svgUse(p === 'twitch' ? 'tw' : p === 'youtube' ? 'yt' : 'kk'));
  return s;
}
function icon(ic, color) {
  if (ic && ic.shapes) {
    const NS = 'http://www.w3.org/2000/svg';
    const s = document.createElementNS(NS, 'svg'); s.setAttribute('class', 'i'); s.setAttribute('viewBox', ic.box.join(' '));
    for (const p of ic.shapes) {
      const path = document.createElementNS(NS, 'path'); path.setAttribute('d', p.d);
      path.setAttribute('fill', p.fill ? 'currentColor' : 'none');
      if (p.evenOdd) path.setAttribute('fill-rule', 'evenodd');
      if (p.stroke) { path.setAttribute('stroke', 'currentColor'); path.setAttribute('stroke-width', p.width || 1); }
      if (p.round) { path.setAttribute('stroke-linecap', 'round'); path.setAttribute('stroke-linejoin', 'round'); }
      if (p.transform) path.setAttribute('transform', p.transform);
      s.appendChild(path);
    }
    if (color) s.style.color = color;
    return s;
  }
  const g = el('i', 'g', (ic && ic.glyph) || '\uE945'); if (color) g.style.color = color; return g;
}
function tint(hex) { return /^#[0-9a-f]{6}$/i.test(hex || '') ? hex + '38' : null; }
function time(at) {
  const mode = S.state ? S.state.look.timeStamps : 'off'; if (mode === 'off') return null;
  const d = new Date(at), p = n => String(n).padStart(2, '0'), h = d.getHours();
  return mode === '12h' ? ((h % 12) || 12) + ':' + p(d.getMinutes()) : p(h) + ':' + p(d.getMinutes());
}

// ---------- state and news ----------
async function loadState() {
  const st = await api('state'); if (!st || !st.look) return;
  S.state = st; S.seq = st.seq; S.lines = st.lines || [];
  document.documentElement.style.setProperty('--size', st.look.textSize + 'px');
  list.classList.toggle('alt', !!st.look.alternateRows);
  const have = st.targets.map(t => t.platform);
  for (const p of have) if (!(p in S.on)) S.on[p] = true;
  if (S.tab !== 'all' && S.tab !== 'events' && !have.includes(S.tab)) S.tab = 'all';
  S.player = st.player;
  $('simbar').classList.toggle('hidden', !st.fakeChat);
  for (const b of document.querySelectorAll('#simbar [data-speed]')) b.classList.toggle('on', b.dataset.speed === st.fakeChatSpeed);
  $('simnote').classList.toggle('hidden', !st.fakeChatNotice); $('simnote').firstChild.textContent = st.fakeChatNotice || '';
  drawMotion(); drawTabs(); drawPlat(); drawUnder(); drawAll();
  if (S.page) drawSettings();
}
let reloadSoon = null;
function stateSoon() { clearTimeout(reloadSoon); reloadSoon = setTimeout(() => loadState().catch(() => { }), 250); }

async function poll() {
  try {
    const f = await api('feed?after=' + S.seq);
    setOnline(true);
    if (f.reload) { await loadState(); }
    else {
      for (const it of f.items) {
        if (it.t === 'line') addLine(it.line);
        else if (it.t === 'gone') gone(it.ids, it.cleared);
        else if (it.t === 'cleared') { S.lines = S.lines.filter(l => l.platform !== it.platform); drawAll(); }
        else if (it.t === 'wipe') { S.lines = []; drawAll(); }
        else if (it.t === 'state') stateSoon();
        else if (it.t === 'player') { S.player = it.player; drawPlayer(); }
      }
      S.seq = f.seq;
    }
  } catch (e) { if (e.message !== 'key') setOnline(false); else return; }
  setTimeout(poll, 300);
}
function setOnline(on) {
  if (S.online === on) return; S.online = on;
  const live = $('live'); if (live) live.classList.toggle('on', on);
  if (on) { uncover(); if (!S.state) loadState(); }
  else cover('Cuetra is not running', 'Open Cuetra and this dock connects again by itself.');
}

// ---------- tabs ----------
function drawTabs() {
  const t = $('tabs'); t.replaceChildren();
  const add = (id, title, content, count) => {
    const b = el('button', 'tab' + (S.tab === id ? ' on' : '')); b.title = title; b.appendChild(content);
    if (count) b.appendChild(el('i', 'n', String(count)));
    b.onclick = () => { S.tab = id; drawTabs(); drawAll(); }; t.appendChild(b);
  };
  add('all', 'All chat', svgUse('chat'));
  if (S.state && S.state.targets.length > 1) for (const p of S.state.targets) add(p.platform, p.platform, logo(p.platform));
  add('events', 'Events', svgUse('spark'));
  t.appendChild(el('span', 'grow'));
  const live = el('span', 'live' + (S.online ? ' on' : '')); live.id = 'live'; live.appendChild(el('i')); live.appendChild(document.createTextNode('Cuetra'));
  live.title = 'Talking to Cuetra'; t.appendChild(live);
  const cog = el('button', 'tab'); cog.title = 'Chat settings'; cog.appendChild(svgUse('gear')); cog.onclick = () => openSettings(null); t.appendChild(cog);
}

// ---------- lines ----------
function goneLook(l) { return !l.deleted || !S.state ? '' : (l.cleared ? S.state.look.clearedLook : S.state.look.deletedLook) || 'cross'; }
function shown(l) { if (goneLook(l) === 'hide') return false; return S.tab === 'all' || (l.kind === 'note' && S.tab !== 'events') ? true : S.tab === 'events' ? l.kind === 'event' : (l.platform || '').toLowerCase() === S.tab; }
function lineEl(l, fresh) {
  const d = el('div', 'm' + (fresh ? ' fresh' : '') + (l.self ? ' self' : '') + (goneLook(l) === 'cross' ? ' del' : goneLook(l) === 'dim' ? ' dim' : '') + (l.kind === 'note' ? ' note' : ''));
  d.dataset.id = l.id;
  const look = S.state.look;
  if (l.kind === 'event') {
    d.classList.add('ev', 'k-' + (l.eventKind || 'other'));
    if (look.platformIcon && l.platform) d.appendChild(logo(l.platform));
    d.appendChild(document.createTextNode(l.parts[0] ? l.parts[0].text : ''));
    for (const p of l.parts.slice(1)) d.appendChild(el('span', 'said', p.text));
  } else {
    const tm = time(l.at); if (tm) d.appendChild(el('span', 'time', tm));
    if (look.platformIcon) d.appendChild(logo(l.platform));
    for (const b of l.badges || []) {
      if (safeUrl(b.url)) { const i = img(b.url, 'bd', b.title); i.title = b.title; d.appendChild(i); }
      else { const x = el('span', 'bdx', (b.title || '?').slice(0, 1).toUpperCase()); x.title = b.title; d.appendChild(x); }
    }
    const nm = el('span', 'nm', l.name); if (l.color) nm.style.color = l.color; d.appendChild(nm);
    d.appendChild(el('span', 'colon', ':'));
    const w = el('span', 'words');
    for (const p of l.parts) { if (p.gif && safeUrl(p.img)) w.appendChild(gif(p)); else if (p.img && safeUrl(p.img)) { const i = img(p.img, 'emote', p.text); i.title = p.text; w.appendChild(i); } else w.appendChild(document.createTextNode(p.text)); }
    d.appendChild(w);
    if (l.tag) { const tg = el('span', 'tag', l.tag.toUpperCase()); tg.style.color = l.tagColor || 'var(--ok)'; d.appendChild(tg); if (l.tagColor) d.style.background = l.tagColor + '1F'; d.style.borderLeftColor = l.tagColor || ''; }
  }
  if (l.kind === 'note') return d;
  d.addEventListener('mouseenter', () => showBar(d, l));
  d.addEventListener('mouseleave', () => { const b = d.querySelector('.bar'); if (b && !b.contains(document.activeElement)) b.remove(); });
  d.addEventListener('contextmenu', e => { e.preventDefault(); openMore(l, e.clientX, e.clientY); });
  return d;
}
function atNewest() {
  return S.state && S.state.look.newestFirst ? list.scrollTop < 30 : list.scrollHeight - list.scrollTop - list.clientHeight < 30;
}
function toNewest() { if (S.state && S.state.look.newestFirst) list.scrollTop = 0; else list.scrollTop = list.scrollHeight; }
function drawAll() {
  if (!S.state) return;
  list.replaceChildren();
  const ls = S.lines.filter(shown);
  if (ls.length === 0) list.appendChild(el('div', 'empty', S.tab === 'events' ? 'Subs, raids and other events show here.' : S.state.targets.length ? 'Chat shows here as it comes in.' : 'Not connected to any chat. Sign in under Connections in Cuetra.'));
  const order = S.state.look.newestFirst ? ls.slice().reverse() : ls;
  for (const l of order) list.appendChild(lineEl(l, false));
  S.unseen = 0; drawPill(); toNewest();
}
function addLine(l) {
  S.lines.push(l); if (S.lines.length > 300) S.lines.shift();
  if (!S.state || !shown(l)) return;
  const empty = list.querySelector('.empty'); if (empty) empty.remove();
  const keep = atNewest();
  const e = lineEl(l, true);
  if (S.state.look.newestFirst) list.insertBefore(e, list.firstChild); else list.appendChild(e);
  while (list.children.length > 300) (S.state.look.newestFirst ? list.lastChild : list.firstChild).remove();
  if (keep) toNewest(); else { S.unseen++; drawPill(); }
}
function gone(ids, cleared) {
  for (const l of S.lines) if (ids.includes(l.id)) { l.deleted = true; l.cleared = !!cleared; }
  const look = goneLook({ deleted: true, cleared: !!cleared });
  for (const id of ids) {
    const e = list.querySelector('[data-id="' + CSS.escape(id) + '"]');
    if (!e) continue;
    if (look === 'hide') e.remove();
    else { e.classList.add(look === 'dim' ? 'dim' : 'del'); e.title = cleared ? 'Chat was cleared by a moderator' : 'Deleted by a moderator'; }
  }
}
function drawPill() {
  let p = $('pill'); if (p) p.remove();
  if (!S.unseen) return;
  p = el('button', 'pill ' + (S.state.look.newestFirst ? 'top' : 'bottom'), S.unseen + ' new message' + (S.unseen === 1 ? '' : 's')); p.id = 'pill';
  p.onclick = () => { S.unseen = 0; drawPill(); toNewest(); };
  $('chatView').appendChild(p);
}
list.addEventListener('scroll', () => { if (S.unseen && atNewest()) { S.unseen = 0; drawPill(); } });

// ---------- quick actions ----------
function slots(where) { return S.state ? S.state.quick[where === 'chat.quick-message' ? 'message' : where === 'chat.quick-global' ? 'global' : where === 'chat.quick-viewer' ? 'viewer' : 'event'] : []; }
function onPlatform(q, p) { return !q.platform || (p || '').toLowerCase() === q.platform.toLowerCase(); }
async function runQuick(q, where, line) {
  const r = await api('quick', { key: q.key, where, line: line ? line.id : '' }); result(r);
}
function quickButton(q, where, line, cls) {
  const b = el('button', cls); b.title = q.label;
  b.appendChild(icon(q.icon, cls === 'qa' ? '#fff' : q.color || null));
  if (cls === 'qa') { if (q.color) b.style.background = q.color; }
  else if (tint(q.color)) b.style.background = tint(q.color);
  b.onclick = e => { e.stopPropagation(); runQuick(q, where, line); };
  return b;
}
function canModerate(l) { return l.kind === 'chat' && !l.self && !l.simulated && S.state.allow.moderation; }
function showBar(d, l) {
  if (d.querySelector('.bar') || !S.state) return;
  const bar = el('div', 'bar');
  const where = l.kind === 'event' ? 'chat.quick-event' : 'chat.quick-message';
  if (S.state.allow.quick) for (const q of slots(where)) if (!q.collapse && onPlatform(q, l.platform)) bar.appendChild(quickButton(q, where, l, 'bb'));
  const sb = (id, title, fn) => { const b = el('button', 'bb'); b.title = title; b.appendChild(svgUse(id)); b.onclick = e => { e.stopPropagation(); fn(e); }; bar.appendChild(b); };
  if (l.kind === 'chat' && !l.self && !l.simulated) sb('reply', 'Reply', () => reply(l));
  if (canModerate(l)) {
    sb('timer', 'Time out for 10 minutes', () => moderate('timeout', l, 600));
    sb('trash', 'Delete message', () => moderate('delete', l));
  }
  sb('more', 'More', e => { const r = e.currentTarget.getBoundingClientRect(); openMore(l, r.right, r.bottom + 2, true); });
  d.appendChild(bar);
}
function reply(l) { setDraft('@' + l.name + ' ' + S.draft.replace(/^@\S+\s/, '')); field.focus(); caretTo(S.draft.length); }
async function moderate(action, l, seconds) { result(await api('mod', { action, line: l.id, seconds: seconds || 0 })); }
function copy(text) {
  const done = () => say('Copied.');
  if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(done, () => legacyCopy(text, done)); else legacyCopy(text, done);
}
function legacyCopy(text, done) { const t = el('textarea'); t.value = text; document.body.appendChild(t); t.select(); try { document.execCommand('copy'); done(); } catch (e) { } t.remove(); }

// ---------- menus ----------
let openMenu = null;
function closeMenu() { if (openMenu) { openMenu.remove(); openMenu = null; } }
document.addEventListener('mousedown', e => { if (openMenu && !openMenu.contains(e.target)) closeMenu(); });
document.addEventListener('keydown', e => { if (e.key === 'Escape') { closeMenu(); closePops(); } });
function menuAt(x, y, items, alignRight) {
  closeMenu();
  const m = el('div', 'menu');
  for (const it of items) {
    if (it === '-') { if (m.lastChild && !m.lastChild.classList.contains('sep')) m.appendChild(el('div', 'sep')); continue; }
    if (it.head) { m.appendChild(el('div', 'mh', it.head)); continue; }
    const b = el('button', 'mi' + (it.bad ? ' bad' : ''));
    const ic = el('span', 'ic'); if (it.icon) ic.appendChild(it.icon); b.appendChild(ic);
    b.appendChild(el('span', null, it.text));
    if (it.check !== undefined) b.appendChild(el('span', 'ck', it.check ? '\u2713' : ''));
    b.onclick = () => { closeMenu(); it.run(); };
    m.appendChild(b);
  }
  while (m.lastChild && m.lastChild.classList.contains('sep')) m.lastChild.remove();
  document.body.appendChild(m);
  const w = m.offsetWidth, h = m.offsetHeight;
  let left = alignRight ? x - w : x, top = y;
  if (top + h > innerHeight - 4) top = Math.max(4, y - h - 30);
  m.style.left = Math.max(4, Math.min(left, innerWidth - w - 4)) + 'px'; m.style.top = Math.max(4, top) + 'px';
  openMenu = m;
}
function openMore(l, x, y, right) {
  const items = [];
  const where = l.kind === 'event' ? 'chat.quick-event' : 'chat.quick-message';
  if (S.state.allow.quick) {
    const qs = slots(where).filter(q => onPlatform(q, l.platform)).sort((a, b) => (b.collapse ? 1 : 0) - (a.collapse ? 1 : 0));
    const vs = l.kind === 'chat' ? slots('chat.quick-viewer').filter(q => onPlatform(q, l.platform)) : [];
    for (const q of qs) items.push({ text: q.label, icon: icon(q.icon, q.color), run: () => runQuick(q, where, l) });
    for (const q of vs) items.push({ text: q.label, icon: icon(q.icon, q.color), run: () => runQuick(q, 'chat.quick-viewer', l) });
    if (qs.length || vs.length) items.push('-');
  }
  if (l.kind === 'chat' && !l.self && !l.simulated) items.push({ text: 'Reply', icon: svgUse('reply'), run: () => reply(l) });
  if (canModerate(l)) {
    items.push({ head: 'Moderate' });
    items.push({ text: 'Time out 1 minute', icon: svgUse('timer'), run: () => moderate('timeout', l, 60) });
    items.push({ text: 'Time out 10 minutes', icon: svgUse('timer'), run: () => moderate('timeout', l, 600) });
    items.push({ text: 'Time out 1 hour', icon: svgUse('timer'), run: () => moderate('timeout', l, 3600) });
    items.push({ text: 'Delete message', icon: svgUse('trash'), run: () => moderate('delete', l) });
    items.push({ text: 'Ban ' + l.name, icon: el('i', 'g', '\uE8F8'), bad: true, run: () => { if (confirm('Ban ' + l.name + ' from your chat?')) moderate('ban', l); } });
    items.push('-');
  }
  const text = l.parts.map(p => p.text).join('');
  items.push({ text: 'Copy message', icon: el('i', 'g', '\uE8C8'), run: () => copy(text) });
  if (l.name) items.push({ text: 'Copy name', icon: el('i', 'g', '\uE8C8'), run: () => copy(l.name) });
  menuAt(x, y, items, right);
}
$('menuBtn').onclick = e => {
  const r = e.currentTarget.getBoundingClientRect(), look = S.state.look, items = [];
  const hidden = S.state.allow.quick ? slots('chat.quick-global').filter(q => q.collapse) : [];
  for (const q of hidden) items.push({ text: q.label, icon: icon(q.icon, q.color), run: () => runQuick(q, 'chat.quick-global', null) });
  if (hidden.length) items.push('-');
  items.push({ text: 'Send as bot', check: look.sendAsBot, run: () => setLook('sendAsBot', !look.sendAsBot) });
  items.push({ text: 'Enter sends to every chat', check: look.enterSendsToAll, run: () => setLook('enterSendsToAll', !look.enterSendsToAll) });
  items.push({ text: 'Simulate chat', check: !!S.state.fakeChat, run: () => fakeChat(!S.state.fakeChat) });
  items.push('-');
  items.push({ text: 'Clear the view', icon: el('i', 'g', '\uE894'), run: () => { S.lines = []; drawAll(); } });
  items.push({ text: 'Chat settings', icon: svgUse('gear'), run: () => openSettings(null) });
  menuAt(r.left, r.top, items, false);
  openMenu.style.top = Math.max(4, r.top - openMenu.offsetHeight - 4) + 'px';
};

// ---------- the message box: emotes show as pictures right in it ----------
S.draft = '';
function textOf(node) {
  let s = '';
  for (const n of node.childNodes) {
    if (n.nodeType === 3) s += n.data;
    else if (n.nodeName === 'IMG') s += n.dataset.code || n.alt || '';
    else if (n.nodeName === 'BR') s += ' ';
    else s += textOf(n);
  }
  return s;
}
function caretOffset() {
  const sel = getSelection(); if (!sel.rangeCount || !field.contains(sel.anchorNode)) return S.draft.length;
  const r = sel.getRangeAt(0).cloneRange(); r.selectNodeContents(field); r.setEnd(sel.anchorNode, sel.anchorOffset);
  const div = document.createElement('div'); div.appendChild(r.cloneContents()); return textOf(div).length;
}
function caretTo(offset) {
  const sel = getSelection(), r = document.createRange();
  let left = offset;
  for (const n of field.childNodes) {
    const len = n.nodeType === 3 ? n.data.length : (n.dataset && n.dataset.code ? n.dataset.code.length : 0);
    if (n.nodeType === 3 && left <= len) { r.setStart(n, left); r.collapse(true); sel.removeAllRanges(); sel.addRange(r); return; }
    if (n.nodeType !== 3 && left < len) { r.setStartAfter(n); r.collapse(true); sel.removeAllRanges(); sel.addRange(r); return; }
    left -= len;
  }
  r.selectNodeContents(field); r.collapse(false); sel.removeAllRanges(); sel.addRange(r);
}
function setDraft(text) { S.draft = text; field.textContent = text; ph.classList.toggle('hidden', text.length > 0); partsSoon(); }
let partsTimer = null, partsFor = '';
function partsSoon() { clearTimeout(partsTimer); partsTimer = setTimeout(fetchParts, 110); }
async function fetchParts() {
  const text = S.draft; partsFor = text;
  if (!text || text.startsWith('/')) return;
  const r = await api('parts', { text, platforms: targets() }).catch(() => null);
  if (!r || r.text !== S.draft || !r.parts) return;
  drawDraft(r.parts);
}
function drawDraft(parts) {
  const focused = document.activeElement === field, caret = focused ? caretOffset() : -1;
  const want = []; let at = 0;
  for (const p of parts) {
    const end = at + p.text.length, typing = focused && caret === end && end === S.draft.length;
    if (p.img && safeUrl(p.img) && !typing) want.push({ code: p.text, img: p.img });
    else if (want.length && want[want.length - 1].text !== undefined) want[want.length - 1].text += p.text;
    else want.push({ text: p.text });
    at = end;
  }
  const have = [];
  for (const n of field.childNodes) {
    if (n.nodeType === 3) { if (have.length && have[have.length - 1].text !== undefined) have[have.length - 1].text += n.data; else have.push({ text: n.data }); }
    else if (n.nodeName === 'IMG') have.push({ code: n.dataset.code, img: n.src });
    else have.push({ other: true });
  }
  const same = want.length === have.length && want.every((w, i) => w.text !== undefined ? have[i].text === w.text : have[i].code === w.code);
  if (same) return;
  field.replaceChildren();
  for (const w of want) {
    if (w.text !== undefined) field.appendChild(document.createTextNode(w.text));
    else { const i = img(w.img, 'emote', w.code); i.dataset.code = w.code; i.title = w.code; field.appendChild(i); }
  }
  if (focused) caretTo(caret);
}
field.addEventListener('input', () => {
  if (S.state && S.state.look.inputMotion === 'glow') boxMoment('typed', S.state.look.inputTiming.typeMs);
  S.draft = textOf(field); S.hAt = -1;
  ph.classList.toggle('hidden', S.draft.length > 0);
  if (!S.draft) field.replaceChildren();
  partsSoon(); suggest();
});
field.addEventListener('blur', () => setTimeout(() => { partsSoon(); }, 0));
field.addEventListener('paste', e => {
  e.preventDefault();
  const t = (e.clipboardData.getData('text/plain') || '').replace(/[\r\n]+/g, ' ');
  document.execCommand('insertText', false, t);
});
field.addEventListener('copy', e => {
  const sel = getSelection(); if (!sel.rangeCount) return;
  const div = document.createElement('div'); div.appendChild(sel.getRangeAt(0).cloneContents());
  e.clipboardData.setData('text/plain', textOf(div)); e.preventDefault();
});
field.addEventListener('cut', e => {
  const sel = getSelection(); if (!sel.rangeCount) return;
  const div = document.createElement('div'); div.appendChild(sel.getRangeAt(0).cloneContents());
  e.clipboardData.setData('text/plain', textOf(div)); e.preventDefault(); document.execCommand('delete');
});
field.addEventListener('keydown', e => {
  if (sug.items.length) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); sug.at = (sug.at + (e.key === 'ArrowDown' ? 1 : -1) + sug.items.length) % sug.items.length; drawSug(); return; }
    if (e.key === 'Tab' || (e.key === 'Enter' && !e.ctrlKey)) { e.preventDefault(); pick(sug.items[sug.at]); return; }
  }
  if (e.key === 'Enter') { e.preventDefault(); send(e.ctrlKey || (S.state && S.state.look.enterSendsToAll)); return; }
  if (e.key === 'ArrowUp' && !e.shiftKey) { if (history(-1)) e.preventDefault(); return; }
  if (e.key === 'ArrowDown' && !e.shiftKey) { if (history(1)) e.preventDefault(); return; }
});

// Up goes back through what you sent, Down comes forward; past the newest, what you were typing comes back.
function history(by) {
  const h = S.history; if (!h.length) return false;
  if (S.hAt < 0) { if (by > 0) return false; S.hDraft = S.draft; S.hAt = h.length; }
  const next = Math.max(0, S.hAt + by);
  let text;
  if (next >= h.length) { S.hAt = -1; text = S.hDraft; } else { S.hAt = next; text = h[next]; }
  setDraft(text); const keep = S.hAt; caretTo(text.length); S.hAt = keep; return true;
}
function remember(text) {
  const h = S.history, i = h.indexOf(text); if (i >= 0) h.splice(i, 1);
  h.push(text); if (h.length > 50) h.shift(); S.hAt = -1;
  try { sessionStorage.setItem('cuetra.dock.history', JSON.stringify(h)); } catch (e) { }
}
try { S.history = JSON.parse(sessionStorage.getItem('cuetra.dock.history') || '[]') || []; } catch (e) { }

function targets() { return S.state ? S.state.targets.filter(t => t.canSend && S.on[t.platform] !== false).map(t => t.platform) : []; }
async function send(all) {
  const text = S.draft.trim(); if (!text) return;
  remember(text);
  const r = await api('send', { text, platforms: targets(), all: !!all, asBot: S.state ? S.state.look.sendAsBot : true });
  if (r.ok) { closePops(); setDraft(''); field.replaceChildren(); ph.classList.remove('hidden'); boxMoment('sent', S.state ? S.state.look.inputTiming.sendMs : 360); }
  result(r);
}
$('sendBtn').onclick = () => send(false);

function drawPlat() {
  const p = $('plat'); p.replaceChildren();
  const ts = S.state.targets;
  p.classList.toggle('hidden', ts.length === 0);
  for (const t of ts) {
    const b = el('button', S.on[t.platform] === false || !t.canSend ? 'off' : '');
    b.title = !t.canSend ? t.platform + ': reading only, sign in under Connections to send' : (S.on[t.platform] === false ? 'Not sending to ' : 'Sending to ') + t.platform + '. Click to change.';
    b.appendChild(logo(t.platform));
    b.onclick = () => { S.on[t.platform] = S.on[t.platform] === false; drawPlat(); };
    p.appendChild(b);
  }
}
function drawUnder() {
  const u = $('under'); u.replaceChildren();
  if (S.state.allow.quick) for (const q of slots('chat.quick-global')) if (!q.collapse) u.appendChild(quickButton(q, 'chat.quick-global', null, 'qa'));
  drawPlayer();
}
// The speech player's buttons: always there unless Chat settings turns them off.
function drawPlayer() {
  const p = $('player'); p.replaceChildren();
  const on = !!(S.state && S.state.look.showPlayer && S.player);
  p.classList.toggle('hidden', !on);
  $('underRow').classList.toggle('none', !on && $('under').children.length === 0);
  if (!on) return;
  const pl = S.player;
  if (pl.speaking) { const n = el('span', 'now', pl.who || 'Speaking'); n.title = pl.text || ''; p.appendChild(n); }
  const btn = (cls, glyph, title, action, enabled) => {
    const b = el('button', cls); b.title = title; b.setAttribute('aria-label', title); b.appendChild(el('i', 'g', glyph)); b.disabled = !enabled;
    b.onclick = () => api('player', { action }).then(result); p.appendChild(b);
  };
  btn('pb', '\uE892', 'Play the last one again', 'back', pl.canBack);
  btn('pp', pl.speaking && !pl.paused ? '\uE769' : '\uE768', pl.paused ? 'Resume' : 'Pause', 'pause', true);
  btn('pb', '\uE893', 'Skip this message', 'skip', pl.canSkip);
  btn('pb', '\uE71A', 'Stop and clear everything', 'stop', pl.canStop);
  // How many voice messages wait, and a list where any of them can be taken out.
  const queue = pl.queue || [];
  if (!queue.length) S.qOpen = false;
  if (pl.waiting > 0) {
    const c = el('button', 'qc' + (S.qOpen ? ' open' : ''), pl.waiting > 99 ? '99+' : String(pl.waiting));
    c.title = pl.waiting + ' waiting to be said'; c.setAttribute('aria-label', c.title);
    c.onclick = () => { S.qOpen = !S.qOpen; drawPlayer(); };
    p.appendChild(c);
  }
  if (S.qOpen && queue.length) {
    const box = el('div', 'qlist'); box.appendChild(el('div', 'qh', 'Up next'));
    for (const q of queue) {
      const row = el('div', 'qi'), t = el('div', 'qt');
      t.appendChild(el('b', null, q.who || 'Voice')); t.appendChild(el('span', null, q.text)); t.title = q.text;
      const x = el('button', 'qx'); x.title = 'Take this one out'; x.setAttribute('aria-label', 'Take out: ' + q.text); x.appendChild(el('i', 'g', '\uE711'));
      x.onclick = () => api('player', { action: 'remove', id: q.id }).then(result);
      row.appendChild(t); row.appendChild(x); box.appendChild(row);
    }
    p.appendChild(box);
  }
}
// The box's animation: its style as a class, its times as variables.
function drawMotion() {
  const b = document.querySelector('.box'), look = S.state.look, t = look.inputTiming;
  b.classList.remove('m-glow', 'm-lift', 'm-pulse');
  if (look.inputMotion !== 'off') b.classList.add('m-' + look.inputMotion);
  b.style.setProperty('--mf', t.focusMs + 'ms'); b.style.setProperty('--mt', t.typeMs + 'ms'); b.style.setProperty('--ms', t.sendMs + 'ms');
}
function boxMoment(cls, ms) {
  const b = document.querySelector('.box'); clearTimeout(b['t' + cls]);
  b.classList.remove(cls); void b.offsetWidth; b.classList.add(cls);
  b['t' + cls] = setTimeout(() => b.classList.remove(cls), ms);
}

// ---------- :name and the emote panel ----------
const sug = { items: [], at: 0, el: null };
async function emotes() { if (!S.emotes) { const r = await api('emotes'); S.emotes = r.emotes || []; S.recent = r.recent || []; setTimeout(() => S.emotes = null, 60000); } return S.emotes; }
function wordAtCaret() {
  const c = caretOffset(), t = S.draft.slice(0, c), m = /(^|\s)(:[^\s:]{2,})$/.exec(t);
  return m ? { start: c - m[2].length, end: c, q: m[2].slice(1).toLowerCase() } : null;
}
// @name: people chatting now first, then everyone else Cuetra knows. Cuetra does the ranking.
function nameAtCaret() {
  const c = caretOffset(), t = S.draft.slice(0, c), m = /(^|\s)(@[^\s@]{1,})$/.exec(t);
  return m ? { start: c - m[2].length, end: c, q: m[2].slice(1), at: true } : null;
}
async function suggest() {
  const n = nameAtCaret();
  if (n) {
    const r = await api('mentions?q=' + encodeURIComponent(n.q)); const now = nameAtCaret();
    if (!now || now.q !== n.q) return;   // typed on while Cuetra answered
    sug.items = (r.people || []).map(p => Object.assign({ person: true }, p)); sug.at = 0; sug.word = n; drawSug(); return;
  }
  const w = wordAtCaret(); if (!w) { closeSug(); return; }
  const all = await emotes(), rec = S.recent.map(r => r.toLowerCase());
  const rank = e => { const c = e.code.toLowerCase(), at = c.indexOf(w.q); return [c === w.q ? 0 : 1, rec.includes(c) ? rec.indexOf(c) : 99, e.channel ? 0 : 1, at === 0 ? 0 : 1, c.length]; };
  const items = all.filter(e => e.code.toLowerCase().includes(w.q)).map(e => [rank(e), e]).sort((a, b) => { for (let i = 0; i < 5; i++) if (a[0][i] !== b[0][i]) return a[0][i] - b[0][i]; return 0; }).slice(0, 8).map(x => x[1]);
  sug.items = items; sug.at = 0; sug.word = w; drawSug();
}
function drawSug() {
  closeSug(true);
  if (!sug.items.length) return;
  const p = el('div', 'pop'), s = el('div', 'sug');
  sug.items.forEach((e, i) => {
    const r = el('div', 'sg' + (i === sug.at ? ' hi' : ''));
    if (e.person) { r.appendChild(logo(e.platform)); const n = el('b', null, e.name); if (/^#[0-9a-f]{6}$/i.test(e.color || '')) n.style.color = e.color; r.appendChild(n); r.appendChild(el('small', null, e.note)); }
    else { r.appendChild(img(e.url, null, e.code)); r.appendChild(el('span', null, e.code)); r.appendChild(el('small', null, e.where)); }
    r.onmousedown = ev => { ev.preventDefault(); pick(e); }; s.appendChild(r);
  });
  p.appendChild(s); $('composer').appendChild(p); sug.el = p;
}
function closeSug(keep) { if (sug.el) { sug.el.remove(); sug.el = null; } if (!keep) sug.items = []; }
function pick(e) {
  if (e.person) {
    const n = sug.word && sug.word.at ? sug.word : nameAtCaret(); if (!n) return;
    const ins = '@' + e.name + ' ';
    setDraft(S.draft.slice(0, n.start) + ins + S.draft.slice(n.end)); field.focus(); caretTo(n.start + ins.length); closeSug(); return;
  }
  const w = sug.word || wordAtCaret(); if (!w) return;
  const text = S.draft.slice(0, w.start) + e.code + ' ' + S.draft.slice(w.end);
  setDraft(text); field.focus(); caretTo(w.start + e.code.length + 1); closeSug();
  api('emote-used', { code: e.code }).catch(() => { }); S.recent = [e.code].concat(S.recent.filter(c => c !== e.code));
}
function insertEmote(code) {
  field.focus();
  const c = S.draft.length ? caretOffset() : 0, before = S.draft.slice(0, c), after = S.draft.slice(c);
  const pad = before && !/\s$/.test(before) ? ' ' : '';
  setDraft(before + pad + code + ' ' + after); caretTo((before + pad + code + ' ').length);
  api('emote-used', { code }).catch(() => { }); S.recent = [code].concat(S.recent.filter(x => x !== code));
}
let panel = null;
function closePops() { closeSug(); if (panel) { panel.remove(); panel = null; } }
$('emoteBtn').onclick = async () => {
  if (panel) { closePops(); return; }
  const all = await emotes();
  panel = el('div', 'pop panel');
  const search = el('input'); search.type = 'text'; search.placeholder = 'Search emotes'; search.className = 'search';
  const grid = el('div', 'grid');
  const draw = () => {
    grid.replaceChildren();
    const q = search.value.trim().toLowerCase();
    const add = (head, es) => {
      if (!es.length) return; grid.appendChild(el('div', 'gh', head));
      for (const e of es) { const b = el('button'); b.title = e.code + ' (' + e.where + ')'; b.appendChild(img(e.url, null, e.code)); b.onclick = () => insertEmote(e.code); grid.appendChild(b); }
    };
    if (q) { add('Results', all.filter(e => e.code.toLowerCase().includes(q)).slice(0, 300)); return; }
    const byCode = new Map(all.map(e => [e.code, e]));
    add('Used lately', S.recent.map(c => byCode.get(c)).filter(Boolean));
    add('This channel', all.filter(e => e.channel).slice(0, 400));
    add('Everywhere', all.filter(e => !e.channel).slice(0, 400));
  };
  search.oninput = draw; draw();
  panel.appendChild(search); panel.appendChild(grid); $('composer').appendChild(panel); search.focus();
};

// Simulate chat: made-up lines from your past streams, here, in Cuetra and on the chat browser source.
function fakeChat(on) { return api('fake-chat', { on }).then(r => { result(r); stateSoon(); }); }
$('simStop').onclick = () => fakeChat(false);
for (const b of document.querySelectorAll('#simbar [data-speed]')) b.onclick = () => api('fake-chat-speed', { speed: b.dataset.speed }).then(r => { result(r); stateSoon(); });

// ---------- settings: one column, a list then a page, with a back arrow ----------
function setLook(name, value) { return api('look', { name, value }).then(r => { result(r); stateSoon(); return r; }); }
function openSettings(page) { S.page = page || 'list'; $('chatView').classList.add('hidden'); $('setView').classList.remove('hidden'); closeMenu(); closePops(); drawSettings(); }
function closeSettings() { S.page = null; $('setView').classList.add('hidden'); $('chatView').classList.remove('hidden'); drawAll(); }
function head(title, back) {
  const h = el('div', 'shead'); const b = el('button', 'ib'); b.title = 'Back'; b.appendChild(svgUse('back')); b.onclick = back;
  h.appendChild(b); h.appendChild(el('span', null, title)); return h;
}
function sw(on, change) { const s = el('button', 'sw' + (on ? ' on' : '')); s.setAttribute('role', 'switch'); s.setAttribute('aria-checked', on); s.onclick = () => change(!on); return s; }
function toggleRow(title, hint, on, change) {
  const r = el('div', 'row'); const t = el('div'); t.appendChild(el('div', 'lbl', title)); if (hint) t.appendChild(el('div', 'hint', hint));
  t.firstChild.style.marginBottom = hint ? '1px' : '0'; r.appendChild(t); r.appendChild(sw(on, change)); return r;
}
function drawSettings() {
  const v = $('setView'); v.replaceChildren();
  if (!S.state) return;
  const look = S.state.look;
  if (S.page === 'list') {
    v.appendChild(head('Chat settings', closeSettings));
    const l = el('div', 'slist');
    const item = (page, glyph, title, sub) => {
      const b = el('button', 'si'); const ic = el('span', 'ico'); ic.appendChild(el('i', 'g', glyph)); b.appendChild(ic);
      const t = el('div'); t.appendChild(document.createTextNode(title)); t.appendChild(el('small', null, sub)); b.appendChild(t);
      b.onclick = () => { S.page = page; drawSettings(); }; l.appendChild(b);
    };
    const q = S.state.quick;
    item('look', '\uE790', 'Look', 'Text size, time stamps, newest at the top');
    item('quick', '\uE945', 'Quick actions', q.message.length + ' on messages, ' + q.global.length + ' on the chat bar');
    item('emotes', '\uE76E', 'Emotes', 'Twitch and Kick, 7TV, BTTV, FFZ');
    item('chat', '\uE8BD', 'What shows', 'Bots, commands, deleted messages');
    item('box', '\uE765', 'Message box', 'Player buttons, animation');
    l.appendChild(el('div', 'hint', 'Highlights and event cards are set in Cuetra under Chat settings, the chat overlay under Overlays.')).style.padding = '10px 8px';
    const s = el('div', 'scroll'); s.appendChild(l); v.appendChild(s);
    return;
  }
  const back = () => { S.page = 'list'; drawSettings(); };
  const sc = el('div', 'scroll'), pg = el('div', 'page'); sc.appendChild(pg);
  if (S.page === 'look') {
    v.appendChild(head('Look', back));
    pg.appendChild(toggleRow('Newest at the top', 'Read chat from the top down', look.newestFirst, x => setLook('newestFirst', x)));
    const size = el('div'); size.appendChild(el('div', 'lbl', 'Text size: ' + look.textSize + ' px'));
    const rg = el('input'); rg.type = 'range'; rg.min = 10; rg.max = 28; rg.value = look.textSize;
    rg.oninput = () => { size.firstChild.textContent = 'Text size: ' + rg.value + ' px'; document.documentElement.style.setProperty('--size', rg.value + 'px'); };
    rg.onchange = () => setLook('textSize', +rg.value); size.appendChild(rg); pg.appendChild(size);
    const ts = el('div'); ts.appendChild(el('div', 'lbl', 'Time stamps'));
    const sel = el('select'); for (const [k, t] of [['off', 'Off'], ['24h', '14:42'], ['12h', '2:42']]) { const o = el('option', null, t); o.value = k; o.selected = look.timeStamps === k; sel.appendChild(o); }
    sel.onchange = () => setLook('timeStamps', sel.value); ts.appendChild(sel); pg.appendChild(ts);
    pg.appendChild(toggleRow('Platform logo', null, look.platformIcon, x => setLook('platformIcon', x)));
    pg.appendChild(toggleRow('Badges', null, look.badges, x => setLook('badges', x)));
    pg.appendChild(toggleRow('Name colors', 'The colors viewers picked', look.ownNameColors, x => setLook('ownNameColors', x)));
    pg.appendChild(toggleRow('Alternate background', 'Every other line a little lighter', look.alternateRows, x => setLook('alternateRows', x)));
  } else if (S.page === 'emotes') {
    v.appendChild(head('Emotes', back));
    pg.appendChild(toggleRow('Twitch and Kick emotes', null, look.nativeEmotes, x => setLook('nativeEmotes', x)));
    pg.appendChild(toggleRow('7TV', null, look.sevenTv, x => setLook('sevenTv', x)));
    pg.appendChild(toggleRow('BTTV', null, look.bttv, x => setLook('bttv', x)));
    pg.appendChild(toggleRow('FFZ', null, look.ffz, x => setLook('ffz', x)));
    pg.appendChild(el('div', 'hint', 'Only emotes your account can use are offered and drawn in your messages.'));
  } else if (S.page === 'chat') {
    v.appendChild(head('What shows', back));
    pg.appendChild(toggleRow('Hide bots', 'Nightbot, StreamElements and the bots in Chat settings', look.hideBots, x => setLook('hideBots', x)));
    pg.appendChild(toggleRow('Hide commands', 'Messages that start with !', look.hideCommands, x => setLook('hideCommands', x)));
    const gonePick = (title, name, now) => {
      const d = el('div', 'row'); d.appendChild(el('div', 'lbl', title));
      const sel = el('select'); for (const [k, t] of [['cross', 'Crossed out'], ['dim', 'Dimmed'], ['hide', 'Hidden']]) { const o = el('option', null, t); o.value = k; o.selected = now === k; sel.appendChild(o); }
      sel.onchange = () => setLook(name, sel.value).then(() => drawAll()); d.appendChild(sel); pg.appendChild(d);
    };
    gonePick('Deleted messages', 'deletedLook', look.deletedLook);
    gonePick('When a mod clears chat', 'clearedLook', look.clearedLook);
  } else if (S.page === 'box') {
    v.appendChild(head('Message box', back));
    pg.appendChild(toggleRow('Player buttons', 'Pause, skip and stop speech from under the box', look.showPlayer, x => setLook('showPlayer', x)));
    const pick = (title, name, now, options) => {
      const d = el('div'); d.appendChild(el('div', 'lbl', title));
      const sel = el('select'); for (const [k, t] of options) { const o = el('option', null, t); o.value = k; o.selected = now === k; sel.appendChild(o); }
      sel.onchange = () => setLook(name, sel.value); d.appendChild(sel); pg.appendChild(d); return sel;
    };
    pick('Animation', 'inputMotion', look.inputMotion, [['off', 'Off'], ['glow', 'Glow'], ['lift', 'Lift'], ['pulse', 'Pulse']]);
    pick('Animation speed', 'inputMotionSpeed', look.inputMotionSpeed, [['slow', 'Slow'], ['normal', 'Normal'], ['fast', 'Fast']]).disabled = look.inputMotion === 'off';
  } else if (S.page === 'quick') {
    v.appendChild(head('Quick actions', back));
    drawQuick(pg);
  }
  v.appendChild(sc);
}

const places = [['chat.quick-message', 'On messages', 'Hover a message to see these'], ['chat.quick-global', 'On the chat bar', 'Under the message box'],
                ['chat.quick-viewer', 'On viewers', 'In a message\u2019s \u22EE menu'], ['chat.quick-event', 'On events', 'Hover a sub, raid or other event']];
const colors = ['#E5484D', '#FF6B4A', '#E0A030', '#2EA44F', '#4CC38A', '#3E9BFF', '#8B5CF6', '#E0399F', '#9146FF', '#5C5D66'];
function drawQuick(pg) {
  if (!S.state.allow.quick) pg.appendChild(el('div', 'msg bad', 'Quick actions from the dock are turned off in Cuetra (Chat settings, OBS dock). You can still set them up here.'));
  for (const [where, title, hint] of places) {
    const g = el('div', 'grp'); const t = el('div'); t.appendChild(el('div', 'lbl', title)); t.appendChild(el('div', 'hint', hint)); g.appendChild(t);
    const sq = el('div', 'squares');
    for (const q of slots(where)) {
      const b = el('button', 'sq' + (S.qSel && S.qSel.key === q.key && S.qPlace === where ? ' sel' : '') + (q.collapse ? ' coll' : ''));
      b.title = q.label + (q.recipeOff ? ' (its recipe is turned off; the button still runs it)' : '');
      b.appendChild(icon(q.icon, '#fff')); if (q.color) b.style.background = q.color;
      b.onclick = () => { S.qPlace = where; S.qSel = { key: q.key }; drawSettings(); }; sq.appendChild(b);
    }
    const add = el('button', 'sq add', '+'); add.title = 'Add a quick action';
    add.onclick = () => { S.qPlace = where; S.qSel = { key: null, draft: { label: '', title: '', color: null, iconId: null, platform: null, collapse: false } }; drawSettings(); };
    sq.appendChild(add); g.appendChild(sq);
    if (S.qSel && S.qPlace === where) g.appendChild(editor(where));
    pg.appendChild(g);
  }
}
function editor(where) {
  const cur = S.qSel.key ? slots(where).find(q => q.key === S.qSel.key) : null;
  if (S.qSel.key && !cur) { S.qSel = null; return el('div'); }
  const d = cur ? { title: cur.title || '', color: cur.color, iconId: cur.iconId, platform: cur.platform, collapse: cur.collapse, recipeId: cur.recipeId } : S.qSel.draft;
  const box = el('div', 'editor');
  const msg = el('div', 'msg');
  const save = async (patch) => {
    Object.assign(d, patch);
    if (!cur) { Object.assign(S.qSel.draft, patch); if (patch.recipeId === undefined) return; }
    const body = { where, op: cur ? 'change' : 'add', key: cur ? cur.key : '', recipeId: d.recipeId || '', title: d.title || '', icon: d.iconId || '', color: d.color || '', platform: d.platform || '', collapse: !!d.collapse };
    const r = await api('quick-edit', body);
    if (r.ok === false) { msg.textContent = r.error; msg.className = 'msg bad'; return; }
    if (!cur) S.qSel = { key: null, pendingTitle: d.title };
    await loadState();
    if (!cur) { const made = slots(where).filter(q => q.recipeId === d.recipeId).pop(); S.qSel = made ? { key: made.key } : null; drawSettings(); }
  };
  // Title
  const tw = el('div'); tw.appendChild(el('div', 'lbl', 'Title'));
  const ti = el('input'); ti.type = 'text'; ti.value = d.title || ''; ti.placeholder = cur ? cur.recipeName : 'Like Read message';
  ti.onchange = () => save({ title: ti.value.trim() }); tw.appendChild(ti); box.appendChild(tw);
  // Recipe: search, then pick
  const rw = el('div'); rw.appendChild(el('div', 'lbl', 'Recipe'));
  const find = el('input'); find.type = 'text'; find.placeholder = 'Search recipes'; find.style.marginBottom = '5px';
  const rs = el('select'); rs.size = 1;
  const fill = () => {
    rs.replaceChildren(); const q = find.value.trim().toLowerCase();
    if (!cur) { const o = el('option', null, 'Pick a recipe'); o.value = ''; rs.appendChild(o); }
    for (const r of S.state.recipes) if (!q || r.name.toLowerCase().includes(q) || r.id === d.recipeId) { const o = el('option', null, r.name + (r.on ? '' : ' (off)')); o.value = r.id; o.selected = r.id === d.recipeId; rs.appendChild(o); }
  };
  find.oninput = fill; fill();
  rs.onchange = async () => {
    if (!rs.value) return;
    if (cur) { const r = await api('quick-edit', { where, op: 'move', key: cur.key, recipeId: rs.value }); if (r.ok === false) { msg.textContent = r.error; msg.className = 'msg bad'; return; } await loadState(); const moved = slots(where).filter(q => q.recipeId === rs.value).pop(); S.qSel = moved ? { key: moved.key } : null; drawSettings(); }
    else save({ recipeId: rs.value });
  };
  rw.appendChild(find); rw.appendChild(rs);
  const nr = el('button', 'btn', 'New recipe'); nr.style.marginTop = '6px'; nr.title = 'Make a new recipe with this button. Add its steps in Cuetra under Recipes.';
  nr.onclick = async () => {
    const r = await api('quick-edit', { where, op: 'new-recipe', title: (ti.value || '').trim(), icon: d.iconId || '', color: d.color || '', platform: d.platform || '', collapse: !!d.collapse });
    if (r.ok === false) { msg.textContent = r.error; msg.className = 'msg bad'; return; }
    say(r.notice); await loadState(); const made = slots(where).filter(q => q.recipeId === r.recipeId).pop(); S.qSel = made ? { key: made.key } : null; drawSettings();
  };
  if (!cur) rw.appendChild(nr);
  if (cur && cur.recipeOff) rw.appendChild(el('div', 'hint', 'This recipe is turned off. The button still runs it when you click.'));
  if (!cur) rw.appendChild(el('div', 'hint', 'Pick the recipe this button runs. The button is saved once it has one.'));
  box.appendChild(rw);
  // Icon
  const iw = el('div'); iw.appendChild(el('div', 'lbl', 'Icon'));
  const ig = el('div', 'icons');
  for (const ic of S.state.icons) {
    const b = el('button', (d.iconId || 'bolt') === ic.id ? 'sel' : ''); b.title = ic.id.replace('custom:', '');
    b.appendChild(ic.glyph ? el('i', 'g', ic.glyph) : el('span', null, b.title.slice(0, 2)));
    b.onclick = () => { save({ iconId: ic.id }); for (const x of ig.children) x.classList.remove('sel'); b.classList.add('sel'); }; ig.appendChild(b);
  }
  iw.appendChild(ig); iw.appendChild(el('div', 'hint', 'Import more icons in Cuetra with Icon and color.')); box.appendChild(iw);
  // Color
  const cw = el('div'); cw.appendChild(el('div', 'lbl', 'Color'));
  const sws = el('div', 'swatches');
  const none = el('button', 'swatch' + (!d.color ? ' sel' : '')); none.style.background = 'var(--raised)'; none.title = 'No color'; none.onclick = () => save({ color: null }).then(redraw); sws.appendChild(none);
  for (const c of colors) { const b = el('button', 'swatch' + ((d.color || '').toUpperCase() === c ? ' sel' : '')); b.style.background = c; b.title = c; b.onclick = () => save({ color: c }).then(redraw); sws.appendChild(b); }
  cw.appendChild(sws); box.appendChild(cw);
  // Platform
  const pw = el('div'); pw.appendChild(el('div', 'lbl', 'Platform'));
  const ps = el('select'); for (const [k, t] of [['', 'All platforms'], ['twitch', 'Twitch'], ['youtube', 'YouTube'], ['kick', 'Kick']]) { const o = el('option', null, t); o.value = k; o.selected = (d.platform || '') === k; ps.appendChild(o); }
  ps.onchange = () => save({ platform: ps.value || null }); pw.appendChild(ps); box.appendChild(pw);
  // Collapse
  box.appendChild(toggleRow('Collapse', where === 'chat.quick-global' ? 'Put it in the \u2630 menu instead of its own button' : 'Put it in the \u22EE menu instead of its own button', !!d.collapse, x => save({ collapse: x }).then(redraw)));
  if (cur) {
    const rm = el('button', 'btn bad'); rm.appendChild(svgUse('trash')); rm.appendChild(document.createTextNode('Remove'));
    rm.onclick = async () => { const r = await api('quick-edit', { where, op: 'remove', key: cur.key }); if (r.ok === false) { msg.textContent = r.error; msg.className = 'msg bad'; return; } S.qSel = null; await loadState(); drawSettings(); };
    const row = el('div', 'row'); row.appendChild(rm); box.appendChild(row);
  }
  box.appendChild(msg);
  return box;
}
function redraw() { if (S.page) drawSettings(); }

// ---------- start ----------
if (!key) cover('This dock needs its link', 'Copy the OBS dock link from Cuetra (Chat settings, OBS dock) and paste it into OBS.');
else { loadState().then(() => setOnline(true)).catch(() => setOnline(false)).finally(() => setTimeout(poll, 300)); }
})();
</script>
</body>
</html>
""";
}
