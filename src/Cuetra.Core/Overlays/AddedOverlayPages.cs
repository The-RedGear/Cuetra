using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Overlays;

/// <summary>Turns an added overlay's files into the page OBS opens: Cuetra's script first, the settings filled in, the rest exactly as made.</summary>
static partial class AddedOverlayPages
{
    static readonly Lazy<byte[]> PageScript = new(() => Resource("cuetra-page.js")), JQuery = new(() => Resource("jquery-3.7.1.min.js")), Labs = new(() => Resource("streamlabs.css"));

    static byte[] Resource(string name)
    {
        using var s = typeof(AddedOverlayPages).Assembly.GetManifestResourceStream("Cuetra.Core.Overlays.Pages." + name) ?? throw new InvalidOperationException($"{name} is missing from this build.");
        var bytes = new MemoryStream();
        s.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static (string Type, byte[] Body)? BuiltIn(string name) => name switch
    {
        "page.js" => ("text/javascript; charset=utf-8", PageScript.Value),
        "jquery.js" => ("text/javascript; charset=utf-8", JQuery.Value),
        "streamlabs.css" => ("text/css; charset=utf-8", Labs.Value),
        _ => null,
    };

    public sealed record Parts(string Html, string? Css, string? Js, IReadOnlyDictionary<string, string> Values, JsonObject Config, string ThemeCss, string? Base, string Address);

    [GeneratedRegex("""(<(?:script|link|img|video|audio|source|iframe)\b[^>]*?\b(?:src|href)\s*=\s*["'])(?:http:)?//(?!127\.|localhost|\[)""", RegexOptions.IgnoreCase)] private static partial Regex OldAddresses();
    [GeneratedRegex("""(url\(\s*["']?|@import\s+["'])(?:http:)?//(?!127\.|localhost|\[)""", RegexOptions.IgnoreCase)] private static partial Regex OldCssAddresses();
    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Head();
    [GeneratedRegex(@"<html\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Html();
    [GeneratedRegex(@"^\s*<!doctype[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Doctype();

    /// <summary>//cdn... means https on the sites these come from. Here it would mean http, which added pages may not load.</summary>
    public static string Https(string code) => OldCssAddresses().Replace(OldAddresses().Replace(code, "$1https://"), "$1https://");

    public static string Build(OverlayConnection c, Parts p)
    {
        var widget = c.Kind.IsWidget();
        string Filled(string? code) => code is null ? "" : widget ? OverlayFields.Fill(code, p.Values) : code;
        var html = Https(Filled(p.Html));
        var css = Https(Filled(p.Css));
        var js = Filled(p.Js);

        var first = new StringBuilder();
        if (p.Base is { } site) first.Append("<base href=\"").Append(System.Net.WebUtility.HtmlEncode(site)).Append("\">");
        if (c.Kind == OverlayPageKind.StreamlabsAlerts)
        {
            // Streamlabs puts the design into its own box, once for every alert.
            p.Config["alert"] = html;
            p.Config["alertJs"] = js;
            html = "<div class=\"widget-AlertBox\"><div id=\"wrap\"><div id=\"alert-box\" class=\"hidden\"></div></div></div>";
            js = "";
        }
        // The default encoder writes < as \u003C, so nothing in here can close the script.
        first.Append("<script>window.__cuetraPage=").Append(p.Config.ToJsonString()).Append(";</script><script src=\"").Append(p.Address).Append("/~cuetra/page.js\"></script>");
        if (widget) first.Append("<script src=\"").Append(p.Address).Append("/~cuetra/jquery.js\"></script>");
        if (c.Kind is OverlayPageKind.StreamlabsChat or OverlayPageKind.StreamlabsAlerts) first.Append("<link rel=\"stylesheet\" href=\"").Append(p.Address).Append("/~cuetra/streamlabs.css\">");

        var last = new StringBuilder();
        if (css.Length > 0) last.Append("<style>\n").Append(css.Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase)).Append("\n</style>");
        if (p.ThemeCss.Length > 0) last.Append("<style>").Append(p.ThemeCss).Append("</style>");
        var script = js.Length == 0 ? "" : "<script>\n" + js.Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase) + "\n</script>";

        if (c.IsFragment || c.Kind == OverlayPageKind.StreamlabsAlerts)
            return $"<!doctype html><html><head><meta charset=\"utf-8\">{first}{last}</head><body>\n{html}\n{script}</body></html>";

        html = Head().IsMatch(html) ? Head().Replace(html, m => m.Value + first, 1)
            : Html().IsMatch(html) ? Html().Replace(html, m => m.Value + first, 1)
            : Doctype().IsMatch(html) ? Doctype().Replace(html, m => m.Value + first, 1) : first + html;
        html = Before(html, "</head>", last.ToString());
        return Before(html, "</body>", script);
    }

    static string Before(string html, string tag, string add)
    {
        if (add.Length == 0) return html;
        var at = html.LastIndexOf(tag, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html + add : html.Insert(at, add);
    }

    /// <summary>The theme's font and text color, for a page that asked for them. Nothing else of the design is touched.</summary>
    public static string ThemeCss(OverlayTheme? theme)
    {
        if (theme?.Safe() is not { } t) return "";
        return OverlayFonts.FaceCss(t.Font) + $"body, body *:not(i):not([class*=icon]) {{ font-family: '{t.Font}', system-ui, sans-serif !important; }}\nbody {{ color: {t.Text} !important; }}\n";
    }

    /// <summary>Google fonts picked in the settings, which StreamElements and Streamlabs load by themselves.</summary>
    public static string FontLinks(IEnumerable<string> families) => string.Concat(families.Where(f => f.Length > 0).Distinct()
        .Select(f => $"@import url('https://fonts.googleapis.com/css2?family={Uri.EscapeDataString(f).Replace("%20", "+")}&display=swap');\n"));

    /// <summary>What Streamlabs styles from its own settings for an alert box.</summary>
    public static string AlertCss(IReadOnlyDictionary<string, string> v)
    {
        static string Safe(string s) => new(s.Where(ch => ch is not ('<' or '>' or '{' or '}' or ';' or '\'' or '"' or '\\')).ToArray());
        string V(string k) => Safe(v.GetValueOrDefault(k, ""));
        return $"#alert-message {{ font: 800 {V("font_size")}/1.3 '{V("font")}', sans-serif; color: {V("text_color")}; text-align: center; }}\n#alert-user-message {{ font: 400 calc({V("font_size")} * .5)/1.4 '{V("font")}', sans-serif; color: {V("text_color")}; text-align: center; }}\n#alert-image-wrap {{ text-align: center; }}\n";
    }
}
