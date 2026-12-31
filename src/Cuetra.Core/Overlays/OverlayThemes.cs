using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Overlays;

/// <summary>
/// Which theme each overlay wears, and the themes you saved, in UserData/Overlays/_themes.json (so
/// they are in every backup). Out of the box every overlay has its original look. Open overlays
/// ask for their look twice a second, so a change shows in OBS without touching the source.
/// </summary>
public sealed class OverlayThemes
{
    public const string FileName = "_themes.json";
    /// <summary>No theme: the overlay exactly as it always looked.</summary>
    public const string Original = "original";
    public const int LongestName = 40;

    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    FileShape _file = new();
    readonly Dictionary<string, (string Rev, string Css)> _made = new();
    OverlayTheme? _preview;

    sealed class FileShape
    {
        /// <summary>The theme on every overlay.</summary>
        public string Theme { get; set; } = Original;
        /// <summary>Overlays with a theme of their own: overlay id to theme id.</summary>
        public Dictionary<string, string> Overlays { get; set; } = new();
        /// <summary>Themes you saved.</summary>
        public List<OverlayTheme> Mine { get; set; } = new();
    }

    public OverlayThemes(string overlaysFolder, ActivityLog activity)
    {
        _path = Path.Combine(overlaysFolder, FileName);
        _activity = activity;
        Load();
    }

    /// <summary>True when _themes.json could not be read. Overlays keep their original look and nothing is saved over the file.</summary>
    public bool Broken { get; private set; }

    public event Action? Changed;

    void Load()
    {
        try { _file = AtomicFile.ReadJson<FileShape>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Broken = true;
            _activity.Error("overlays", $"Overlays/{FileName} could not be read ({ex.Message}). Overlays use their original look, and theme changes are not saved until the file is fixed or deleted and Cuetra is opened again.");
            return;
        }
        _file.Theme ??= Original;
        _file.Overlays ??= new();
        _file.Mine ??= new();
        _file.Mine.RemoveAll(t => t is null || string.IsNullOrWhiteSpace(t.Id) || string.IsNullOrWhiteSpace(t.Name)
            || t.Id == Original || OverlayTheme.BuiltIns.Any(b => b.Id == t.Id));
        foreach (var (where, id) in _file.Overlays.Append(new("every overlay", _file.Theme)))
            if (id != Original && FindHere(id) is null)
                _activity.Warn("overlays", $"Overlays/{FileName} asks for a theme called {id} on {where}, and there is none. The original look is used. Pick a theme on Overlays > Widgets, under Themes.");
    }

    // ------------------------------------------------------------------ themes

    /// <summary>The built-in themes, then yours by name.</summary>
    public IReadOnlyList<OverlayTheme> All
    {
        get { lock (_gate) return OverlayTheme.BuiltIns.Concat(_file.Mine.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)).Select(t => t.Copy()).ToList(); }
    }

    /// <summary>A theme by id, or null for the original look or an id nothing has.</summary>
    public OverlayTheme? Find(string? id) { lock (_gate) return FindHere(id)?.Copy(); }

    OverlayTheme? FindHere(string? id) => OverlayTheme.BuiltIns.FirstOrDefault(t => t.Id == id) ?? _file.Mine.FirstOrDefault(t => t.Id == id);

    /// <summary>What is wrong with a name for a theme of your own, or null when it is fine.</summary>
    public string? NameProblem(string? name, string? exceptId = null)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return "Give the theme a name.";
        if (name.Length > LongestName) return $"Use a name of {LongestName} characters or fewer.";
        if (name.Equals("Original look", StringComparison.OrdinalIgnoreCase) || All.Any(t => t.Id != exceptId && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"There is already a theme called {name}. Pick another name.";
        return null;
    }

    /// <summary>Saves a look as a new theme of yours.</summary>
    public OverlayTheme SaveNew(string name, OverlayTheme look)
    {
        if (NameProblem(name) is { } problem) throw new ArgumentException(problem);
        var t = look.Normalized();
        var mine = new OverlayTheme
        {
            Id = "mine-" + Guid.NewGuid().ToString("n")[..10], Name = name.Trim(), Style = t.Style, Text = t.Text, Box = t.Box,
            Accent = t.Accent, Accent2 = t.Accent2, Solid = t.Solid, Font = t.Font, Corners = t.Corners,
        };
        Change(f => f.Mine.Add(mine));
        _activity.Info("overlays", $"Saved the overlay theme {mine.Name}.");
        return mine.Copy();
    }

    /// <summary>Saves changes to one of your themes. Overlays that wear it change at once.</summary>
    public void Update(string id, OverlayTheme look)
    {
        var t = look.Normalized();
        Change(f =>
        {
            var mine = Own(f, id);
            (mine.Style, mine.Text, mine.Box, mine.Accent, mine.Accent2, mine.Solid, mine.Font, mine.Corners) =
                (t.Style, t.Text, t.Box, t.Accent, t.Accent2, t.Solid, t.Font, t.Corners);
        });
    }

    public void Rename(string id, string name)
    {
        if (NameProblem(name, id) is { } problem) throw new ArgumentException(problem);
        Change(f => Own(f, id).Name = name.Trim());
    }

    /// <summary>Deletes one of your themes. Overlays that wore it go back to the theme on all overlays, or to the original look.</summary>
    public void Delete(string id)
    {
        var name = "";
        Change(f =>
        {
            var mine = Own(f, id);
            name = mine.Name;
            f.Mine.Remove(mine);
            foreach (var where in f.Overlays.Where(o => o.Value == id).Select(o => o.Key).ToList()) f.Overlays.Remove(where);
            if (f.Theme == id) f.Theme = Original;
        });
        _activity.Info("overlays", $"Deleted the overlay theme {name}.");
    }

    static OverlayTheme Own(FileShape f, string id) =>
        f.Mine.FirstOrDefault(t => t.Id == id) ?? throw new ArgumentException("That theme is not one of yours, or was deleted. Pick it again from the list.");

    // ------------------------------------------------------------------ who wears what

    /// <summary>The theme on every overlay that has none of its own: a theme id, or <see cref="Original"/>.</summary>
    public string Everywhere { get { lock (_gate) return _file.Theme; } }

    public void UseEverywhere(string id)
    {
        Change(f => f.Theme = Known(id));
        _activity.Info("overlays", $"Overlays use {NameOf(id)}.");
    }

    /// <summary>The theme only this overlay wears, or null when it follows the rest.</summary>
    public string? OwnChoice(string overlay) { lock (_gate) return _file.Overlays.GetValueOrDefault(overlay); }

    /// <summary>Gives one overlay its own theme, or <see cref="Original"/>. Null: follow the rest again.</summary>
    public void UseOn(string overlay, string? id)
    {
        var o = OverlayTheme.Overlays.FirstOrDefault(x => x.Id == overlay) ?? throw new ArgumentException($"There is no overlay called {overlay}.");
        Change(f => { if (id is null) f.Overlays.Remove(overlay); else f.Overlays[overlay] = Known(id); });
        _activity.Info("overlays", id is null ? $"{o.Title} overlay: same theme as all overlays." : $"{o.Title} overlay: {NameOf(id)}.");
    }

    string Known(string id) => id == Original || FindHere(id) is not null ? id : throw new ArgumentException("That theme is not there any more. Pick another one.");

    public string NameOf(string id) => id == Original ? "the original look" : Find(id)?.Name ?? "the original look";

    /// <summary>The theme an overlay wears now, or null for its original look. A name that is not a built-in overlay follows the rest.</summary>
    public OverlayTheme? For(string overlay) { lock (_gate) return FindHere(_file.Overlays.GetValueOrDefault(overlay) ?? _file.Theme)?.Copy(); }

    void Change(Action<FileShape> change)
    {
        if (Broken) throw new ArgumentException($"Overlays/{FileName} could not be read, so theme changes are not saved. Fix or delete the file, then open Cuetra again.");
        lock (_gate)
        {
            // Saved first: when the disk refuses, overlays keep what the file says.
            var next = JsonSerializer.Deserialize<FileShape>(JsonSerializer.Serialize(_file, Json.Pretty), Json.Pretty)!;
            change(next);
            AtomicFile.WriteJson(_path, next);
            _file = next;
            _made.Clear();
        }
        try { Changed?.Invoke(); } catch { }
    }

    // ------------------------------------------------------------------ what pages get

    /// <summary>What an overlay adds to its page: CSS, and a mark that changes when the CSS does. Both empty for the original look.</summary>
    public (string Rev, string Css) CssFor(string overlay)
    {
        // Any page can ask with any name: only the built-in ones are worth keeping.
        var key = OverlayTheme.Overlays.Any(o => o.Id == overlay) ? overlay : "";
        lock (_gate)
        {
            if (_made.TryGetValue(key, out var made)) return made;
            return _made[key] = Make(key, FindHere(_file.Overlays.GetValueOrDefault(key) ?? _file.Theme));
        }
    }

    /// <summary>What the preview on the Themes page shows, saved or not. Null: the original look. OBS never gets this.</summary>
    public OverlayTheme? Preview { get => Volatile.Read(ref _preview); set => Volatile.Write(ref _preview, value?.Copy()); }

    public (string Rev, string Css) PreviewCssFor(string overlay) => Make(overlay, Preview);

    static (string, string) Make(string overlay, OverlayTheme? theme)
    {
        if (theme is null) return ("", "");
        var css = OverlayThemeCss.For(overlay, theme);
        return (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(css)))[..12], css);
    }
}
