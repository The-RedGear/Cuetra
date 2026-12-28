using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Cuetra.Core.Templating;

/// <summary>
/// Expands %name% placeholders from a variable map. Names may contain letters, digits, '.', '_'
/// and '-'. Write %% for a literal percent sign. Unknown names are left as written (so a typo is
/// visible in chat instead of silently becoming empty) and reported back to the caller.
/// </summary>
public static class Template
{
    public static string Render(string? template, IReadOnlyDictionary<string, object?> vars) =>
        Render(template, vars, out _);

    public static string Render(string? template, IReadOnlyDictionary<string, object?> vars, out IReadOnlyList<string> missing) =>
        Render(template, name => vars.TryGetValue(name, out var v) ? (true, v) : (false, null), out missing);

    /// <summary>Same, with a lookup function so names like global.x can come from somewhere other than a dictionary.</summary>
    public static string Render(string? template, Func<string, (bool Found, object? Value)> lookup, out IReadOnlyList<string> missing) => Render(template, lookup, out missing, json: false);

    /// <summary>Same, for a template that is JSON: a value inside quotes is escaped, so a name or message with a " in it cannot break it.</summary>
    public static string RenderJson(string? template, Func<string, (bool Found, object? Value)> lookup, out IReadOnlyList<string> missing) => Render(template, lookup, out missing, json: true);

    static string Render(string? template, Func<string, (bool Found, object? Value)> lookup, out IReadOnlyList<string> missing, bool json)
    {
        var missingList = new List<string>();
        missing = missingList;
        if (string.IsNullOrEmpty(template) || template.IndexOf('%') < 0) return template ?? "";

        var sb = new StringBuilder(template.Length + 16);
        var i = 0;
        var quoted = false;
        while (i < template.Length)
        {
            var c = template[i];
            if (json && quoted && c == '\\' && i + 1 < template.Length && template[i + 1] != '%') { sb.Append(c).Append(template[i + 1]); i += 2; continue; }
            if (c == '"') quoted = !quoted;
            if (c != '%') { sb.Append(c); i++; continue; }

            if (i + 1 < template.Length && template[i + 1] == '%') { sb.Append('%'); i += 2; continue; }

            var end = i + 1;
            while (end < template.Length && IsNameChar(template[end])) end++;
            if (end < template.Length && template[end] == '%' && end > i + 1)
            {
                var name = template.Substring(i + 1, end - i - 1);
                var (found, value) = lookup(name);
                if (found)
                    sb.Append(json && quoted ? JsonEncodedText.Encode(Format(value), JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString() : Format(value));
                else
                {
                    missingList.Add(name);
                    sb.Append('%').Append(name).Append('%');
                }
                i = end + 1;
            }
            else
            {
                sb.Append('%');
                i++;
            }
        }
        return sb.ToString();
    }

    static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '.' or '_' or '-';

    public static string Format(object? value) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
