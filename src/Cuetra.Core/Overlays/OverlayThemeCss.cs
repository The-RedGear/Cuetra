using System.Globalization;
using System.Text;

namespace Cuetra.Core.Overlays;

/// <summary>
/// A theme as CSS for one overlay page. It only adds to the page's own style, so taking it away
/// gives the original look back. Anything set in the overlay's address (size, color, font, align)
/// still wins. Sticks to CSS that OBS's older browsers know (Chromium 103).
/// </summary>
public static class OverlayThemeCss
{
    /// <summary>
    /// The CSS for an overlay id from <see cref="OverlayTheme.Overlays"/>. Any other name (your own
    /// page) gets only the --cuetra-... values to use, and no rules.
    /// </summary>
    public static string For(string overlay, OverlayTheme theme)
    {
        var t = theme.Safe();
        var css = new StringBuilder();
        css.Append(OverlayFonts.FaceCss(t.Font));
        css.Append(Values(t));
        var plate = overlay switch
        {
            "chat" => ".bg .l",
            "alerts" => "main:not(:empty)",
            "timer" => "#t span:not(:empty)",
            "leaderboard" => "#box",
            "goal" => "#g",
            "captions" => "#c.box span.t",
            "credits" => "#roll",
            _ => null,
        };
        if (plate is null) return css.ToString();
        css.Append(Page(overlay)).Append(Plate(plate, overlay == "chat", t.Style)).Append(Extra(overlay, t.Style));
        return css.ToString();
    }

    static string Values(OverlayTheme t)
    {
        var solid = t.Solid / 100.0;
        var (r, g, b) = OverlayColors.Rgb(t.Box);
        // Text without a box behind it gets an outline in the box color all the way round.
        var shade = t.Box;
        var outline = string.Join(",", new[] { "-.08em 0", ".08em 0", "0 -.08em", "0 .08em", "-.057em -.057em", ".057em -.057em", "-.057em .057em", ".057em .057em" }
            .Select(o => $"{o} 0 {shade}")) + $",0 0 .16em {shade},0 0 .16em {shade},0 .08em .4em {shade}";
        var values = new (string Name, string Value)[]
        {
            ("text", t.Text),
            ("box", OverlayColors.Rgba(t.Box, solid)),
            ("box-rgb", $"{r} {g} {b}"),
            ("box-solid", solid.ToString("0.##", CultureInfo.InvariantCulture)),
            ("accent", t.Accent),
            ("accent2", t.Accent2),
            ("accent-text", OverlayColors.Readable(t.Accent, t.Box, solid, OverlayColors.TextRatio)),
            ("accent2-text", OverlayColors.Readable(t.Accent2, t.Box, solid, OverlayColors.TextRatio)),
            ("on-accent", OverlayColors.On(t.Accent)),
            ("on-accent2", OverlayColors.On(t.Accent2)),
            ("muted", OverlayColors.Readable(OverlayColors.Mix(t.Text, t.Box, 0.3), t.Box, solid, OverlayColors.TextRatio)),
            ("line", OverlayColors.Rgba(t.Text, 0.14)),
            ("glow", OverlayColors.Rgba(t.Accent, 0.55)),
            ("glow-soft", OverlayColors.Rgba(t.Accent, 0.16)),
            ("corners", t.Corners + "px"),
            ("font", $"'{t.Font}', system-ui, sans-serif"),
            ("outline", outline),
        };
        return ":root{" + string.Concat(values.Select(v => $"--cuetra-{v.Name}:{v.Value};")) + "}\n";
    }

    /// <summary>Type, spacing and layout, the same in every theme.</summary>
    static string Page(string overlay) => overlay switch
    {
        "chat" => """
            #list{font-family:var(--font,var(--cuetra-font));font-weight:600;color:var(--cuetra-text);gap:.36em}
            .l{padding:.34em .8em;border-radius:var(--cuetra-corners);text-shadow:var(--cuetra-outline)}
            .bg .l{text-shadow:none}
            .n{font-weight:700}
            .ev{font-weight:700}
            #list:not(.bg) .ev{border-radius:0}
            .bg .ev{border-left:0}
            .ev .said{font-weight:600;opacity:1}

            """,
        "alerts" => """
            body{font-family:var(--cuetra-font);font-weight:700;color:var(--cuetra-text);text-shadow:none;margin:0;padding:.6em}
            main:not(:empty){display:block;width:-moz-fit-content;width:fit-content;max-width:100%;box-sizing:border-box;margin:0 auto;padding:.5em 1.1em;line-height:1.25;text-wrap:balance;border-radius:var(--cuetra-corners);animation:cuetra-in .45s cubic-bezier(.2,.9,.3,1.15) both}
            @keyframes cuetra-in{from{opacity:0;transform:translateY(-.5em) scale(.96)}}

            """,
        "timer" => """
            #t{display:grid;justify-content:var(--align,left);padding:.14em;font-family:var(--font,var(--cuetra-font));color:var(--color,var(--cuetra-text));text-shadow:none;line-height:1.15}
            #t.paused{opacity:1}
            #t.paused span:not(:empty){color:var(--color,var(--cuetra-muted))}
            #t span:not(:empty){padding:.12em .42em;border-radius:var(--cuetra-corners)}
            #t i{display:inline-block;width:1ch;text-align:center;font-style:normal}

            """,
        "leaderboard" => """
            body{display:grid;padding:10px}
            #box{justify-self:var(--align,left);box-sizing:border-box;min-width:min(100%,13em);max-width:100%;padding:.7em .9em .75em;font-family:var(--font,var(--cuetra-font));color:var(--color,var(--cuetra-text));text-shadow:none;border-radius:var(--cuetra-corners);overflow:hidden}
            h1{opacity:1;color:var(--cuetra-accent-text);margin:0 0 .7em}
            li{gap:.55em;margin:.32em 0;text-align:left}
            li .n{opacity:1;color:var(--cuetra-muted);min-width:1.3em}
            li:first-child .n{color:var(--cuetra-accent2-text)}
            li .u{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
            li .v{opacity:1;padding-left:.8em;color:var(--cuetra-accent-text)}

            """,
        "goal" => """
            #g{padding:.5em .8em .65em;text-shadow:none}

            """,
        "captions" => """
            #c{display:grid;justify-items:var(--align,center);font-family:var(--font,var(--cuetra-font));color:var(--color,var(--cuetra-text));text-shadow:var(--cuetra-outline)}
            #c.box{text-shadow:none}
            #c.box span.t{box-sizing:border-box;max-width:min(100%,34em);padding:.42em .8em;text-wrap:balance;border-radius:var(--cuetra-corners)}
            #w{margin:0 0 .35em}
            #c.box #w:not(:empty){padding:.24em .75em;background:var(--cuetra-box);border-radius:var(--cuetra-corners)}

            """,
        "credits" => """
            #roll{width:-moz-fit-content;width:fit-content;min-width:min(88%,15em);max-width:92%;box-sizing:border-box;margin:0 auto;padding:2.2em 2.6em 2.6em;font-family:var(--font,var(--cuetra-font));color:var(--color,var(--cuetra-text));text-shadow:none;border-radius:var(--cuetra-corners)}
            h1{line-height:1.2}
            h2{opacity:1;color:var(--cuetra-accent-text)}
            p small{opacity:1;font-weight:600;color:var(--cuetra-muted)}

            """,
        _ => "",
    };

    /// <summary>The box behind the text, drawn the theme's way. Chat lines get a lighter version of it.</summary>
    static string Plate(string plate, bool line, string style) => (style, line) switch
    {
        ("broadcast", true) => $"{plate}{{background:linear-gradient(var(--cuetra-accent),var(--cuetra-accent)) left/.26em 100% no-repeat,var(--cuetra-box);padding-left:.95em}}\n",
        ("broadcast", _) => $"{plate}{{background:linear-gradient(var(--cuetra-accent),var(--cuetra-accent)) left/.24em 100% no-repeat,var(--cuetra-box);box-shadow:0 5px 18px rgba(0,0,0,.4)}}\n",
        ("neon", true) => $"{plate}{{background:var(--cuetra-box);border:1.5px solid var(--cuetra-accent);box-shadow:0 0 .5em var(--cuetra-glow)}}\n",
        ("neon", _) => $"{plate}{{background:var(--cuetra-box);border:2px solid var(--cuetra-accent);box-shadow:0 0 14px var(--cuetra-glow),0 0 3px var(--cuetra-glow),inset 0 0 14px var(--cuetra-glow-soft)}}\n",
        ("cozy", true) => $"{plate}{{background:var(--cuetra-box);border-bottom-left-radius:4px;box-shadow:0 .12em 0 var(--cuetra-accent2)}}\n",
        ("cozy", _) => $"{plate}{{background:var(--cuetra-box);box-shadow:0 5px 0 var(--cuetra-accent),0 10px 18px rgba(0,0,0,.28)}}\n",
        ("brass", true) => $"{plate}{{background:var(--cuetra-box);border:1.5px solid var(--cuetra-accent)}}\n",
        // Two lines of brass with the box between them, and a rivet in each corner.
        ("brass", _) => $"{plate}{{background:{Rivets()}var(--cuetra-box);border:3px solid var(--cuetra-accent);box-shadow:inset 0 0 0 3px var(--cuetra-box),inset 0 0 0 4px var(--cuetra-accent),0 4px 14px rgba(0,0,0,.45)}}\n",
        (_, true) => $"{plate}{{background:var(--cuetra-box);box-shadow:inset 0 0 0 1px var(--cuetra-line)}}\n",
        _ => $"{plate}{{background:linear-gradient(90deg,var(--cuetra-accent),var(--cuetra-accent2)) top/100% 4px no-repeat,var(--cuetra-box);box-shadow:inset 0 0 0 1px var(--cuetra-line),0 6px 22px rgba(0,0,0,.35)}}\n",
    };

    static string Rivets() => string.Concat(new[] { "9px 9px", "calc(100% - 9px) 9px", "9px calc(100% - 9px)", "calc(100% - 9px) calc(100% - 9px)" }
        .Select(at => $"radial-gradient(circle at {at},var(--cuetra-accent) 0 2.6px,transparent 3.2px),"));

    /// <summary>What only this theme does to this overlay.</summary>
    static string Extra(string overlay, string style) => (overlay, style) switch
    {
        ("chat", "midnight") => ".bg .ev{background:linear-gradient(var(--ev),var(--ev)) left/.24em 100% no-repeat,var(--cuetra-box);padding-left:.95em}\n",
        ("chat", "broadcast") => ".bg .ev{background:linear-gradient(var(--cuetra-accent2),var(--cuetra-accent2)) left/.5em 100% no-repeat,var(--cuetra-box);padding-left:1.2em}.n{text-transform:uppercase;letter-spacing:.02em}\n",
        ("chat", "neon") => ".bg .ev{border-color:var(--cuetra-accent2);box-shadow:0 0 .6em var(--cuetra-accent2)}\n",
        ("chat", "cozy") => ".bg .ev{box-shadow:0 .12em 0 var(--cuetra-accent)}\n",
        ("chat", "brass") => ".bg .ev{background:linear-gradient(var(--cuetra-accent2),var(--cuetra-accent2)) left/.3em 100% no-repeat,var(--cuetra-box);padding-left:1em}#list{font-weight:600;letter-spacing:.01em}\n",
        ("alerts", "broadcast") => "main:not(:empty){text-transform:uppercase;letter-spacing:.01em;padding-left:1.3em;animation-name:cuetra-slide}@keyframes cuetra-slide{from{clip-path:inset(0 100% 0 0);transform:translateX(-1em)}to{clip-path:inset(-1em)}}\n",
        ("alerts", "neon") => "main:not(:empty){animation:cuetra-flicker .5s linear both}@keyframes cuetra-flicker{0%{opacity:0}20%{opacity:1}35%{opacity:.2}50%{opacity:1}65%{opacity:.5}100%{opacity:1}}\n",
        ("alerts", "cozy") => "main:not(:empty){animation:cuetra-pop .5s cubic-bezier(.2,1.6,.4,1) both}@keyframes cuetra-pop{from{opacity:0;transform:scale(.7)}}\n",
        ("alerts", "brass") => "main:not(:empty){padding:.6em 1.2em}\n",
        ("timer", "midnight") => "#t span:not(:empty){padding-top:.18em}\n",
        ("timer", "broadcast") => "#t span:not(:empty){padding-left:.62em}\n",
        ("timer", "neon") => "#t span:not(:empty){margin:.08em}\n",
        ("timer", "brass") => "#t span:not(:empty){padding:.16em .5em}\n",
        // The title as a solid bar across the top.
        ("leaderboard", "broadcast") => "h1{margin:-.98em -1.29em .75em;padding:.45em 1.29em;background:var(--cuetra-accent);color:var(--cuetra-on-accent);font-size:.8em;letter-spacing:.05em}#box{padding-left:1.03em}li:first-child .n,li .v{color:var(--cuetra-accent2-text)}\n",
        ("leaderboard", "neon") => "h1{color:var(--cuetra-accent2-text)}\n",
        ("leaderboard", "cozy") => "h1{text-transform:none;letter-spacing:0;font-size:.86em}li+li{border-top:2px dotted var(--cuetra-line);padding-top:.3em}\n",
        ("leaderboard", "brass") => "h1{text-align:center;padding-bottom:.6em;border-bottom:1.5px solid var(--cuetra-accent)}#box{padding:.8em 1.1em .85em}\n",
        ("captions", "midnight") => "#c.box span.t{padding-top:.5em}\n",
        ("captions", "broadcast") => "#c.box span.t{padding-left:1em}#c.box #w:not(:empty){margin-bottom:0;text-transform:uppercase;letter-spacing:.05em}\n",
        ("captions", "cozy") => "#c{padding-bottom:26px}\n",
        ("captions", "brass") => "#c.box span.t{padding:.5em 1em}\n",
        ("credits", "broadcast") => "h1{text-transform:uppercase}h2{color:var(--cuetra-on-accent);background:var(--cuetra-accent);display:table;margin-left:auto;margin-right:auto;padding:.12em .7em}\n",
        ("credits", "neon") => "h2{color:var(--cuetra-accent2-text)}\n",
        ("credits", "cozy") => "h2{text-transform:none;letter-spacing:0;font-size:calc(var(--size,34px)*.95)}\n",
        _ => "",
    };
}

/// <summary>The fonts that come with Cuetra for overlays, so themes look right with no internet and nothing to install.</summary>
public static class OverlayFonts
{
    /// <summary>Family name to file name. License: Overlays/Fonts/OFL.txt.</summary>
    static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Barlow Condensed"] = "barlow-condensed", ["Chakra Petch"] = "chakra-petch", ["Nunito"] = "nunito", ["Oswald"] = "oswald", ["Poppins"] = "poppins",
    };

    public static IReadOnlyList<string> Names { get; } = Files.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    // Letters these fonts do not have (Japanese, Cyrillic in some) come from the next font in line.
    const string Latin = "U+0-FF,U+131,U+152-153,U+2BC,U+2C6,U+2DA,U+2DC,U+2000-206F,U+20AC,U+2122,U+2212";
    const string LatinExt = "U+100-130,U+132-151,U+154-2AF,U+1E00-1EFF,U+20A0-20AB,U+20AD-20C0,U+2113";

    /// <summary>The @font-face rules for a font that comes with Cuetra, or nothing for one installed on this PC.</summary>
    public static string FaceCss(string family)
    {
        if (!Files.TryGetValue(family, out var file)) return "";
        var css = new StringBuilder();
        foreach (var (weight, covers) in new[] { (600, "400 600"), (700, "700 900") })
            foreach (var (set, range) in new[] { ("latin", Latin), ("latin-ext", LatinExt) })
                css.Append($"@font-face{{font-family:'{family}';font-weight:{covers};font-display:swap;src:url('/fonts/{file}-{set}-{weight}.woff2') format('woff2');unicode-range:{range}}}\n");
        return css.ToString();
    }

    /// <summary>A font file by its name, or null when there is none like it.</summary>
    public static byte[]? Read(string name)
    {
        if (!name.EndsWith(".woff2", StringComparison.Ordinal)) return null;
        using var s = typeof(OverlayFonts).Assembly.GetManifestResourceStream("Cuetra.Core.Overlays.Fonts." + name);
        if (s is null) return null;
        var bytes = new MemoryStream();
        s.CopyTo(bytes);
        return bytes.ToArray();
    }
}
