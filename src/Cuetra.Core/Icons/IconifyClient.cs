using System.Text.RegularExpressions;

namespace Cuetra.Core.Icons;

/// <summary>
/// Fetches an icon's SVG from Iconify, the library behind icones.js.org, by its code ("mdi:cog").
/// Accepts the code, "mdi/cog", or a link copied from icones.js.org.
/// </summary>
public sealed partial class IconifyClient(HttpClient http)
{
    public const string ApiBase = "https://api.iconify.design/";

    /// <summary>Splits an icon code into set and name, or null when it is not one.</summary>
    public static (string Set, string Name)? ParseCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();
        // A link from icones.js.org ends with ?icon=mdi:cog (or has /mdi:cog in it).
        var fromLink = Regex.Match(text, @"icon=([a-z0-9-]+[:/][a-z0-9-]+)", RegexOptions.IgnoreCase);
        if (fromLink.Success) text = fromLink.Groups[1].Value;
        var m = CodePattern().Match(text);
        return m.Success ? (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.ToLowerInvariant()) : null;
    }

    /// <summary>Downloads the icon's SVG. Throws IconException with a plain reason.</summary>
    public async Task<string> FetchSvgAsync(string set, string name, CancellationToken ct = default)
    {
        HttpResponseMessage res;
        try { res = await http.GetAsync($"{ApiBase}{set}/{name}.svg", ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new IconException($"Could not reach icones.js.org ({ex.Message}). Check your internet, or download the .svg and use Browse."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new IconException("icones.js.org took too long to answer. Try again in a moment."); }
        using (res)
        {
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode || !body.TrimStart().StartsWith("<svg", StringComparison.OrdinalIgnoreCase))
                throw new IconException($"There is no icon called {set}:{name}. On icones.js.org, click the icon and copy the name shown under it, like mdi:cog.");
            return body;
        }
    }

    [GeneratedRegex(@"^([a-z0-9]+(?:-[a-z0-9]+)*)[:/]([a-z0-9]+(?:-[a-z0-9]+)*)$", RegexOptions.IgnoreCase)]
    private static partial Regex CodePattern();
}
