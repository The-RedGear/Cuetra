using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cuetra.Core.Icons;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Hosting;

/// <summary>
/// What the Cuetra Stream Deck plugin shows that Streamer.bot's plugin does not:
/// recipe types and their live state, recipe and group looks, timers, speech, modes and tags.
/// </summary>
public static class StreamDeckShow
{
    static readonly ConcurrentDictionary<string, string> IconifySvg = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, byte> IconifyMiss = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, byte> IconTold = new(StringComparer.OrdinalIgnoreCase);

    public static JsonObject Snapshot(ShowHost host)
    {
        var groups = host.LastLoad.Groups ?? Array.Empty<RecipeGroup>();
        var recipes = new JsonArray();
        foreach (var r in host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            recipes.Add(RecipeJson(host, r, groups));

        var timers = new JsonArray();
        foreach (var t in host.Timers.All())
            timers.Add(TimerJson(host, t));

        var tags = new JsonArray();
        foreach (var tag in host.Rewards.TagsInUse())
            tags.Add(new JsonObject { ["name"] = tag, ["state"] = host.Rewards.TaggedPaused(tag) ? "paused" : "on" });

        var modes = new JsonArray();
        foreach (var mode in host.Modes.Names) modes.Add(mode);

        var speech = host.Speech;
        return new JsonObject
        {
            ["recipes"] = recipes,
            ["timers"] = timers,
            ["modes"] = modes,
            ["mode"] = host.Modes.Current,
            ["tags"] = tags,
            ["voice"] = new JsonObject
            {
                ["paused"] = speech.IsPaused,
                ["waiting"] = speech.Waiting,
                ["speaking"] = speech.Current is not null,
                ["text"] = speech.Current?.Text ?? "",
            },
        };
    }

    public static JsonObject RecipeJson(ShowHost host, Recipe r, IReadOnlyList<RecipeGroup> groups)
    {
        var group = groups.FirstOrDefault(g => g.Name.Equals(r.Group ?? "", StringComparison.OrdinalIgnoreCase));
        var folder = group?.Folders?.FirstOrDefault(f => f.Name.Equals(r.Folder ?? "", StringComparison.OrdinalIgnoreCase));
        var lookIcon = First(r.Icon, folder?.Icon, group?.Icon);
        var lookColor = First(r.Color, folder?.Color, group?.Color);
        var onOff = RecipeStates.IsOnOff(r.Type);
        var on = onOff && host.Runtime.StateBook.IndexOf(r) == 0;
        return new JsonObject
        {
            ["enabled"] = r.Enabled,
            ["group"] = r.Group ?? "",
            ["folder"] = r.Folder ?? "",
            ["id"] = r.Id,
            ["name"] = r.Name,
            ["subaction_count"] = RecipeStates.TopSteps(r).Count(),
            ["trigger_count"] = r.Triggers.Count,
            ["type"] = RecipeStates.Title(r.Type),
            ["state"] = StateName(host, r),
            ["display"] = Display(host, r),
            ["on"] = on,
            ["onOff"] = onOff,
            ["lit"] = r.Enabled && (!onOff || on),
            ["icon"] = r.Icon ?? "",
            ["color"] = r.Color ?? "",
            ["groupIcon"] = group?.Icon ?? "",
            ["groupColor"] = group?.Color ?? "",
            ["folderIcon"] = folder?.Icon ?? "",
            ["folderColor"] = folder?.Color ?? "",
            ["lookIcon"] = lookIcon ?? "",
            ["lookColor"] = lookColor ?? "",
            ["iconSvg"] = IconSvg(host, lookIcon),
        };
    }

    public static JsonObject TimerJson(ShowHost host, TimerSnapshot t) => new()
    {
        ["id"] = t.Id,
        ["name"] = t.Name,
        ["mode"] = t.Mode.ToString(),
        ["state"] = t.State.ToString(),
        ["display"] = t.Display,
        ["icon"] = t.Icon ?? "",
        ["color"] = t.Color ?? "",
        ["iconSvg"] = IconSvg(host, t.Icon),
        ["group"] = t.Group ?? "",
        ["lit"] = t.State == TimerState.Running,
        ["onOff"] = true,
    };

    public static string Display(ShowHost host, Recipe r)
    {
        if (!r.Enabled) return "Off";
        if (r.Type == RecipeType.Counter) return RecipeStates.Number(host.Runtime.StateBook.Count(r.Id));
        if (r.Type == RecipeType.Deck) return host.Runtime.StateBook.Saved(r.Id) ?? "Deck";
        if (r.Type == RecipeType.Timeline) return host.Runtime.IsTimelineRunning(r.Id) ? "Running" : "Ready";
        if (r.Type == RecipeType.Hold && host.Runtime.StateBook.IndexOf(r) == 0 && host.Runtime.StateBook.HoldUntil(r.Id) is { } until)
        {
            var left = until - host.Time.GetUtcNow();
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            return TimerSnapshot.Format(left);
        }
        if (r.Type == RecipeType.Stages && host.Runtime.StateBook.HoldUntil(r.Id) is { } moves)
        {
            var name = host.Runtime.StateBook.NameOf(r) ?? RecipeStates.Title(r.Type);
            var left = moves - host.Time.GetUtcNow();
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            return name + " " + TimerSnapshot.Format(left);
        }
        if (RecipeStates.RemembersState(r.Type)) return host.Runtime.StateBook.NameOf(r) ?? RecipeStates.Title(r.Type);
        if (RecipeStates.PicksByValue(r.Type)) return RecipeStates.Title(r.Type);
        return "";
    }

    static string StateName(ShowHost host, Recipe r) =>
        RecipeStates.RemembersState(r.Type) ? host.Runtime.StateBook.NameOf(r) ?? "" : Display(host, r);

    /// <summary>Fetches any icones.js.org codes used as recipe, folder, group or timer icons.</summary>
    public static async Task EnsureIconsAsync(ShowHost host)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in UsedIcons(host))
            if (IconifyClient.ParseCode(name) is { } code)
                codes.Add(code.Set + ":" + code.Name);
        foreach (var code in codes)
        {
            if (IconifySvg.ContainsKey(code) || IconifyMiss.ContainsKey(code)) continue;
            if (IconifyClient.ParseCode(code) is not { } parsed) continue;
            try
            {
                var svg = await host.Iconify.FetchSvgAsync(parsed.Set, parsed.Name).ConfigureAwait(false);
                IconifySvg[code] = PrepareSvg(svg);
            }
            catch (Exception ex) when (ex is IconException or HttpRequestException or IOException or TaskCanceledException)
            {
                IconifyMiss[code] = 1;
                Tell(host, "iconify:" + code, $"Stream Deck could not load icon {code} from icones.js.org ({ex.Message}). Pick the icon again in Cuetra, or import it with Browse.");
            }
        }
    }

    public static void ForgetMissedIcons()
    {
        IconifyMiss.Clear();
        IconTold.Clear();
    }

    public static string? IconSvg(ShowHost host, string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        if (icon.StartsWith(IconLibrary.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            var svg = host.Icons.ReadSvg(icon);
            if (string.IsNullOrWhiteSpace(svg))
            {
                Tell(host, "custom:" + icon, $"Stream Deck could not find icon {icon}. Import it again in Cuetra.");
                return null;
            }
            return PrepareSvg(svg);
        }
        if (IconifyClient.ParseCode(icon) is { } code)
        {
            var key = code.Set + ":" + code.Name;
            return IconifySvg.TryGetValue(key, out var svg) ? svg : null;
        }
        return BuiltIn(icon);
    }

    /// <summary>Makes an SVG drawable on a Stream Deck key: a namespace, a size, and white instead of currentColor.</summary>
    public static string PrepareSvg(string svg)
    {
        var text = svg.Trim();
        if (!text.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)) return text;
        if (!text.Contains("xmlns=", StringComparison.OrdinalIgnoreCase))
            text = text.Insert(4, " xmlns=\"http://www.w3.org/2000/svg\"");
        text = text.Replace("currentColor", "#ffffff", StringComparison.OrdinalIgnoreCase);
        text = SizeAttr(text, "width");
        text = SizeAttr(text, "height");
        return text;
    }

    static string SizeAttr(string svg, string name)
    {
        var pattern = name + "\\s*=\\s*\"[^\"]*\"";
        if (Regex.IsMatch(svg, pattern, RegexOptions.IgnoreCase))
            return Regex.Replace(svg, pattern, name + "=\"72\"", RegexOptions.IgnoreCase);
        return svg.Insert(4, " " + name + "=\"72\"");
    }

    static IEnumerable<string> UsedIcons(ShowHost host)
    {
        foreach (var r in host.Runtime.Recipes)
            if (!string.IsNullOrWhiteSpace(r.Icon)) yield return r.Icon;
        foreach (var g in host.LastLoad.Groups ?? Array.Empty<RecipeGroup>())
        {
            if (!string.IsNullOrWhiteSpace(g.Icon)) yield return g.Icon!;
            foreach (var f in g.Folders ?? new())
                if (!string.IsNullOrWhiteSpace(f.Icon)) yield return f.Icon!;
        }
        foreach (var t in host.Timers.All())
            if (!string.IsNullOrWhiteSpace(t.Icon)) yield return t.Icon!;
    }

    static void Tell(ShowHost host, string key, string message)
    {
        if (IconTold.TryAdd(key, 1)) host.Activity.Error("streamdeck", message);
    }

    static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>A small SVG for a built-in recipe icon name, so the plugin can draw it without Segoe.</summary>
    public static string BuiltIn(string? name)
    {
        var n = (name ?? "bolt").Trim().ToLowerInvariant();
        var body = n switch
        {
            "chat" => "<path d='M8 10h32v18H22l-8 8v-8H8z' fill='none' stroke='#fff' stroke-width='3'/>",
            "wave" => "<path d='M8 28c6-10 10-10 16 0s10 10 16 0' fill='none' stroke='#fff' stroke-width='3'/>",
            "coin" => "<circle cx='24' cy='24' r='12' fill='none' stroke='#fff' stroke-width='3'/><path d='M24 16v16M20 20h8M20 28h8' stroke='#fff' stroke-width='2'/>",
            "shop" => "<path d='M10 18h28l-3 18H13zM16 18V14a8 8 0 0 1 16 0v4' fill='none' stroke='#fff' stroke-width='3'/>",
            "star" => "<path d='M24 8l4.5 10.5L40 20l-8 7 2.5 11L24 32l-10.5 6 2.5-11-8-7 11.5-1.5z' fill='#fff'/>",
            "trophy" => "<path d='M16 10h16v8a8 8 0 0 1-16 0zM18 34h12M24 26v8M12 12h4M32 12h4' fill='none' stroke='#fff' stroke-width='3'/>",
            "heart" => "<path d='M24 38S10 28 10 18a7 7 0 0 1 14-2 7 7 0 0 1 14 2c0 10-14 20-14 20z' fill='#fff'/>",
            "users" => "<circle cx='18' cy='18' r='5' fill='#fff'/><circle cx='30' cy='18' r='5' fill='#fff'/><path d='M8 36c1-7 6-10 10-10s9 3 10 10M22 36c1-6 5-9 9-9s8 3 9 9' fill='none' stroke='#fff' stroke-width='2'/>",
            "user" => "<circle cx='24' cy='16' r='6' fill='#fff'/><path d='M10 38c2-9 8-12 14-12s12 3 14 12' fill='none' stroke='#fff' stroke-width='3'/>",
            "timer" or "clock" => "<circle cx='24' cy='24' r='13' fill='none' stroke='#fff' stroke-width='3'/><path d='M24 16v9l6 4' fill='none' stroke='#fff' stroke-width='3'/>",
            "calendar" => "<rect x='10' y='12' width='28' height='26' rx='3' fill='none' stroke='#fff' stroke-width='3'/><path d='M10 20h28M18 8v8M30 8v8' stroke='#fff' stroke-width='3'/>",
            "bell" => "<path d='M24 8a10 10 0 0 1 10 10v8l3 5H11l3-5v-8A10 10 0 0 1 24 8zM20 36a4 4 0 0 0 8 0' fill='none' stroke='#fff' stroke-width='3'/>",
            "mail" => "<rect x='8' y='14' width='32' height='22' rx='2' fill='none' stroke='#fff' stroke-width='3'/><path d='M8 16l16 12 16-12' fill='none' stroke='#fff' stroke-width='3'/>",
            "music" => "<path d='M18 34V14l18-4v20' fill='none' stroke='#fff' stroke-width='3'/><circle cx='15' cy='34' r='4' fill='#fff'/><circle cx='33' cy='30' r='4' fill='#fff'/>",
            "volume" => "<path d='M10 20h6l8-7v22l-8-7h-6zM30 18a8 8 0 0 1 0 12M34 14a13 13 0 0 1 0 20' fill='none' stroke='#fff' stroke-width='3'/>",
            "camera" => "<rect x='8' y='16' width='32' height='20' rx='3' fill='none' stroke='#fff' stroke-width='3'/><circle cx='24' cy='26' r='6' fill='none' stroke='#fff' stroke-width='3'/><path d='M18 16l3-5h6l3 5' fill='none' stroke='#fff' stroke-width='3'/>",
            "video" => "<rect x='8' y='14' width='22' height='20' rx='2' fill='none' stroke='#fff' stroke-width='3'/><path d='M30 20l10-5v18l-10-5z' fill='#fff'/>",
            "game" => "<rect x='8' y='16' width='32' height='18' rx='8' fill='none' stroke='#fff' stroke-width='3'/><path d='M16 25h8M20 21v8' stroke='#fff' stroke-width='2'/><circle cx='32' cy='23' r='1.6' fill='#fff'/><circle cx='35' cy='27' r='1.6' fill='#fff'/>",
            "shield" => "<path d='M24 8l14 5v10c0 9-6 15-14 18C16 38 10 32 10 23V13z' fill='none' stroke='#fff' stroke-width='3'/>",
            "flag" => "<path d='M14 40V10h18l-4 7 4 7H14' fill='none' stroke='#fff' stroke-width='3'/>",
            "pin" => "<path d='M24 40s-10-12-10-20a10 10 0 0 1 20 0c0 8-10 20-10 20z' fill='none' stroke='#fff' stroke-width='3'/><circle cx='24' cy='20' r='3' fill='#fff'/>",
            "link" => "<path d='M20 28l-4 4a6 6 0 0 1-8-8l6-6a6 6 0 0 1 8 0M28 20l4-4a6 6 0 0 1 8 8l-6 6a6 6 0 0 1-8 0' fill='none' stroke='#fff' stroke-width='3'/>",
            "globe" => "<circle cx='24' cy='24' r='13' fill='none' stroke='#fff' stroke-width='3'/><path d='M11 24h26M24 11c4 4 6 8 6 13s-2 9-6 13c-4-4-6-8-6-13s2-9 6-13z' fill='none' stroke='#fff' stroke-width='2'/>",
            "search" => "<circle cx='21' cy='21' r='9' fill='none' stroke='#fff' stroke-width='3'/><path d='M28 28l10 10' stroke='#fff' stroke-width='3'/>",
            "lock" => "<rect x='12' y='22' width='24' height='16' rx='2' fill='none' stroke='#fff' stroke-width='3'/><path d='M17 22v-5a7 7 0 0 1 14 0v5' fill='none' stroke='#fff' stroke-width='3'/>",
            "home" => "<path d='M8 22L24 8l16 14v16H28V28h-8v10H8z' fill='none' stroke='#fff' stroke-width='3'/>",
            "play" => "<path d='M16 10l22 14-22 14z' fill='#fff'/>",
            "pause" => "<path d='M16 12h6v24h-6zM26 12h6v24h-6z' fill='#fff'/>",
            "stop" => "<rect x='14' y='14' width='20' height='20' fill='#fff'/>",
            "refresh" => "<path d='M34 18a12 12 0 1 0 2 10M34 10v8h-8' fill='none' stroke='#fff' stroke-width='3'/>",
            "code" => "<path d='M18 14L8 24l10 10M30 14l10 10-10 10' fill='none' stroke='#fff' stroke-width='3'/>",
            "settings" => "<circle cx='24' cy='24' r='5' fill='none' stroke='#fff' stroke-width='3'/><path d='M24 8v5M24 35v5M8 24h5M35 24h5M13 13l3.5 3.5M31.5 31.5L35 35M35 13l-3.5 3.5M16.5 31.5L13 35' stroke='#fff' stroke-width='3'/>",
            "folder" => "<path d='M8 16h12l3 4h17v18H8z' fill='none' stroke='#fff' stroke-width='3'/>",
            _ => "<path d='M26 6L12 26h10l-2 16 16-22H26z' fill='#fff'/>",
        };
        return "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 48 48'>" + body + "</svg>";
    }

    public static string SvgData(string svg) =>
        "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
}
