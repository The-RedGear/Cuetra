using System.Collections.ObjectModel;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Overlays > Widgets (Themes tab): how the overlays Cuetra serves to OBS look. Picking a card or moving a slider
/// only changes the preview. Overlays on stream change with Use on all overlays, with a choice for one
/// overlay, or when changes to a theme they wear are saved.
/// </summary>
public sealed class OverlayThemesPage : PageViewModel, IPageMenu, IRowMenus, ISavesEdits
{
    readonly OverlayThemes _themes;
    readonly IShellServices _ui;
    readonly AppSession _host;
    string _url => _host.Host.Overlay.Url.TrimEnd('/') + "/";
    /// <summary>Changes that are not saved, by the id of the theme they started from. Kept while you look at other themes.</summary>
    readonly Dictionary<string, OverlayTheme> _edits = new();
    ThemeCard _selected = null!;
    ThemePreviewChoice _show;
    string? _message, _note;
    bool _filling;

    public OverlayThemesPage(AppSession s, IShellServices ui)
    {
        _themes = s.Host.OverlayThemes;
        _ui = ui;
        _host = s;
        Folder = s.Host.Paths.Overlays;
        _show = Shows[0];
        Colors =
        [
            new(this, "Text", t => t.Text, (t, c) => t.Text = c),
            new(this, "Box", t => t.Box, (t, c) => t.Box = c),
            new(this, "Accent", t => t.Accent, (t, c) => t.Accent = c),
            new(this, "Second accent", t => t.Accent2, (t, c) => t.Accent2 = c),
        ];
        Fonts = OverlayFonts.Names.Concat(ui.InstalledFonts().Except(OverlayFonts.Names, StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)).ToList();
        UseEverywhere = new RelayCommand(() => Try(DoUseEverywhere));
        Save = new RelayCommand(() => Try(() => { if (_selected.IsMine) SaveSelected(); else SaveAsMine(); }));
        SaveAsNew = new RelayCommand(() => Try(() => SaveAsMine()));
        Undo = new RelayCommand(() => { _edits.Remove(_selected.Id); Fill(); });
        Rename = new RelayCommand(() => Try(() => DoRename(_selected)));
        Delete = new RelayCommand(() => Try(() => DoDelete(_selected)));
        Rebuild(_themes.Everywhere);
        _themes.Changed += () => ui.Post(() => Rebuild(_selected.Id));
        if (_themes.Broken) Message = $"Overlays/{OverlayThemes.FileName} could not be read, so overlays use their original look and changes here are not saved. Activity says what is wrong. Fix or delete the file, then open Cuetra again.";
    }

    public override string Title => "Overlay themes";
    public override string? Subtitle => "One look for chat, alerts, timers and every other overlay in OBS.";

    // ------------------------------------------------------------------ themes

    public ObservableCollection<ThemeCard> Cards { get; } = new();

    /// <summary>The theme in the preview. Picking one changes nothing on stream.</summary>
    public ThemeCard Selected
    {
        get => _selected;
        // The list clears its choice while it is filled again.
        set { if (value is not null && !_filling && Set(ref _selected, value)) { Message = null; Fill(); } }
    }

    void Rebuild(string select)
    {
        _filling = true;
        Cards.Clear();
        Cards.Add(new ThemeCard(OverlayThemes.Original, "Original look", null, InUse(OverlayThemes.Original)));
        foreach (var t in _themes.All) Cards.Add(new ThemeCard(t.Id, t.Name, t, InUse(t.Id)));
        foreach (var gone in _edits.Keys.Where(id => Cards.All(c => c.Id != id)).ToList()) _edits.Remove(gone);
        _selected = Cards.FirstOrDefault(c => c.Id == select) ?? Cards.First(c => c.Id == _themes.Everywhere || c.IsOriginal);
        var choices = new List<ThemeChoice> { new(null, "Same as all") };
        choices.AddRange(Cards.Select(c => new ThemeChoice(c.Id, c.Name)));
        Overlays.Clear();
        foreach (var o in OverlayTheme.Overlays) Overlays.Add(new OverlayThemeRow(this, o, choices, _themes.OwnChoice(o.Id)));
        _filling = false;
        Raise(nameof(Selected));
        Raise(nameof(NowText));
        Fill();
    }

    string? InUse(string id)
    {
        var own = OverlayTheme.Overlays.Where(o => _themes.OwnChoice(o.Id) == id).Select(o => o.Title).ToList();
        if (_themes.Everywhere == id) return own.Count == 0 && OverlayTheme.Overlays.Any(o => _themes.OwnChoice(o.Id) is not null) ? "On the others" : "On all overlays";
        return own.Count == 0 ? null : "On " + string.Join(", ", own).ToLowerInvariant();
    }

    /// <summary>What overlays wear now, whatever is in the preview.</summary>
    public string NowText => $"In OBS now: {_themes.NameOf(_themes.Everywhere)}{(OverlayTheme.Overlays.Count(o => _themes.OwnChoice(o.Id) is not null) is var n and > 0 ? $", and {n} overlay{(n == 1 ? "" : "s")} with a choice of {(n == 1 ? "its" : "their")} own" : "")}.";

    // ------------------------------------------------------------------ adjusting

    /// <summary>The theme in the preview with its changes, or null for the original look.</summary>
    OverlayTheme? Draft => _selected.Theme is not { } saved ? null : _edits.GetValueOrDefault(_selected.Id) ?? saved;

    public IReadOnlyList<ThemeColor> Colors { get; }
    /// <summary>Fonts that come with Cuetra, then the ones on this PC.</summary>
    public IReadOnlyList<string> Fonts { get; }

    public bool CanAdjust => !_selected.IsOriginal;
    public bool IsEdited => _edits.ContainsKey(_selected.Id);
    public bool IsMine => _selected.IsMine;
    public string SaveText => _selected.IsMine ? "Save changes" : "Save as my theme";
    public bool CanSave => CanAdjust && (IsEdited || !_selected.IsMine);
    public string UseText => _selected.IsOriginal ? "Use the original look" : "Use on all overlays";
    public bool CanUse => IsEdited || _themes.Everywhere != _selected.Id;

    public string? Font { get => Draft?.Font; set { if (value is not null) Adjust(t => t.Font = value); } }
    public double Corners { get => Draft?.Corners ?? 0; set => Adjust(t => t.Corners = (int)Math.Round(value)); }
    public double Solid { get => Draft?.Solid ?? 0; set => Adjust(t => t.Solid = (int)Math.Round(value)); }
    public string CornersText => $"{Corners:0} px";
    public string SolidText => $"{Solid:0}%";

    internal string ColorOf(Func<OverlayTheme, string> read) => Draft is { } t ? read(t) : "";

    internal void Adjust(Action<OverlayTheme> change)
    {
        if (_filling || Draft is not { } now || _selected.Theme is not { } saved) return;
        var next = now.Copy();
        change(next);
        next = next.Normalized();
        if (next.SameLook(now)) return;
        if (next.SameLook(saved)) _edits.Remove(_selected.Id); else _edits[_selected.Id] = next;
        Fill();
    }

    void Fill()
    {
        _filling = true;
        var draft = Draft;
        _themes.Preview = draft;
        foreach (var c in Colors) c.Refresh();
        foreach (var n in new[] { nameof(Font), nameof(Corners), nameof(Solid), nameof(CornersText), nameof(SolidText), nameof(CanAdjust), nameof(IsEdited), nameof(IsMine),
                     nameof(SaveText), nameof(CanSave), nameof(UseText), nameof(CanUse), nameof(HasUnsavedEdits) }) Raise(n);
        Note = Readability(draft);
        _filling = false;
    }

    /// <summary>What Cuetra changes so text always reads, or null when the theme reads as it is.</summary>
    static string? Readability(OverlayTheme? theme)
    {
        if (theme is null) return null;
        var safe = theme.Safe();
        var text = safe.Text != theme.Text ? $"the text is drawn in {safe.Text}" : null;
        var box = safe.Solid != theme.Solid ? $"the box is drawn {safe.Solid}% solid" : null;
        return (text, box) == (null, null) ? null : $"To stay readable over any video, {string.Join(" and ", new[] { text, box }.OfType<string>())}.";
    }

    public string? Note { get => _note; private set => Set(ref _note, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }

    // ------------------------------------------------------------------ saving and using

    public RelayCommand UseEverywhere { get; }
    public RelayCommand Save { get; }
    public RelayCommand SaveAsNew { get; }
    public RelayCommand Undo { get; }
    public RelayCommand Rename { get; }
    public RelayCommand Delete { get; }

    void Try(Action action)
    {
        Message = null;
        try { action(); }
        catch (ArgumentException e) { Message = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Overlays/{OverlayThemes.FileName} could not be saved: {e.Message}"; }
    }

    void DoUseEverywhere()
    {
        // OBS shows what the preview shows, so changes are saved first.
        if (IsEdited && _selected.IsMine) SaveSelected();
        else if (IsEdited && !SaveAsMine()) return;
        _themes.UseEverywhere(_selected.Id);
        Message = _selected.IsOriginal ? "Overlays have their original look again." : $"Overlays in OBS now use {_selected.Name}. Nothing to change in OBS.";
    }

    void SaveSelected()
    {
        if (!_edits.TryGetValue(_selected.Id, out var look)) return;
        _themes.Update(_selected.Id, look);
        _edits.Remove(_selected.Id);
        Fill();
    }

    /// <summary>Asks for a name and saves the preview as a new theme. False when it was cancelled.</summary>
    bool SaveAsMine()
    {
        if (Draft is not { } look) return false;
        var ask = new PromptDialog("Save as my theme", "Name", FreeName(_selected), "Save", n => _themes.NameProblem(n));
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return false;
        var from = _selected.Id;
        var mine = _themes.SaveNew(ask.Text, look);
        _edits.Remove(from);
        Rebuild(mine.Id);
        Message = $"Saved {mine.Name}.";
        return true;
    }

    string FreeName(ThemeCard from)
    {
        var name = from.IsMine ? from.Name : "My " + from.Name;
        var free = name;
        for (var n = 2; _themes.NameProblem(free) is not null && n < 100; n++) free = $"{name} {n}";
        return free;
    }

    void DoRename(ThemeCard card)
    {
        if (!card.IsMine) return;
        var ask = new PromptDialog("Rename theme", "Name", card.Name, "Rename", n => _themes.NameProblem(n, card.Id));
        _ui.ShowDialog(ask);
        if (ask.Accepted) Try(() => _themes.Rename(card.Id, ask.Text));
    }

    void DoDelete(ThemeCard card)
    {
        if (!card.IsMine) return;
        var ask = new ConfirmDialog($"Delete {card.Name}?", card.InUse is null ? "The theme is deleted for good."
            : _themes.Everywhere == card.Id ? "Overlays wear this theme now. They go back to their original look."
            : "An overlay wears this theme now. It goes back to the theme on all overlays.", "Delete");
        _ui.ShowDialog(ask);
        if (ask.Accepted) Try(() => _themes.Delete(card.Id));
    }

    public bool HasUnsavedEdits => _edits.Count > 0;

    /// <summary>Save, or Save and quit: changes to your themes are saved, changes to a built-in one become a new theme of yours.</summary>
    public void SaveEdits() => Try(() =>
    {
        var select = _selected.Id;
        foreach (var (id, look) in _edits.ToList())
        {
            if (Cards.FirstOrDefault(c => c.Id == id) is not { } card) continue;
            if (card.IsMine) _themes.Update(id, look);
            else if (_themes.SaveNew(FreeName(card), look) is var mine && id == select) select = mine.Id;
            _edits.Remove(id);
        }
        Rebuild(select);
    });

    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var menu = new List<MenuEntry>();
        if (CanUse) menu.Add(MenuEntry.Do(UseText, () => UseEverywhere.Execute(null), Glyphs.Overlay));
        if (CanAdjust) menu.Add(MenuEntry.Do("Save as a new theme...", () => SaveAsNew.Execute(null)));
        if (IsEdited) menu.Add(MenuEntry.Do("Undo changes", () => Undo.Execute(null)));
        menu.Add(MenuEntry.Sub("Copy OBS address", Glyphs.Copy, Overlays.Select(o => MenuEntry.Do(o.Title, () => o.Copy.Execute(null))).ToArray()));
        return menu;
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not ThemeCard card) return null;
        var menu = new List<MenuEntry> { MenuEntry.Do(card.IsOriginal ? "Use the original look" : "Use on all overlays", () => { Selected = card; UseEverywhere.Execute(null); }, Glyphs.Overlay) };
        menu.Add(MenuEntry.Sub("Use on one overlay", null, OverlayTheme.Overlays.Select(o =>
            MenuEntry.Check(o.Title, _themes.OwnChoice(o.Id) == card.Id, () => Try(() => _themes.UseOn(o.Id, _themes.OwnChoice(o.Id) == card.Id ? null : card.Id)))).ToArray()));
        if (card.IsOriginal) return menu;
        menu.Add(MenuEntry.Separator);
        menu.Add(MenuEntry.Do("Save as a new theme...", () => { Selected = card; SaveAsNew.Execute(null); }));
        if (!card.IsMine) return menu;
        menu.Add(MenuEntry.Do("Rename...", () => DoRename(card)));
        menu.Add(MenuEntry.Do("Delete...", () => DoDelete(card)));
        return menu;
    }

    // ------------------------------------------------------------------ one overlay

    public ObservableCollection<OverlayThemeRow> Overlays { get; } = new();

    /// <summary>The theme pick for one of Cuetra's own overlays, like chat, for its widget card.</summary>
    public OverlayThemeRow? RowFor(string? overlay) => Overlays.FirstOrDefault(r => r.Id == overlay);

    /// <summary>Shown inside Overlays > Widgets, under its Themes tab: no page title of its own there.</summary>
    public bool Embedded { get; set; }

    internal void UseOn(ThemedOverlay overlay, ThemeChoice choice)
    {
        if (_filling || _themes.OwnChoice(overlay.Id) == choice.Id) return;
        // After the box closes: the rows are made again when the choice is saved.
        _ui.Post(() => Try(() => _themes.UseOn(overlay.Id, choice.Id)));
    }

    internal string AddressOf(ThemedOverlay overlay) => _url + overlay.Path + overlay.Id switch { "timer" => "?id=your-timer", "goal" => "?id=your-goal", _ => "" };

    internal void Copy(ThemedOverlay overlay)
    {
        _ui.CopyText(AddressOf(overlay));
        Message = $"{overlay.Title} address copied. In OBS add a Browser source and paste it as the URL.{(overlay.Id == "timer" ? " Put your timer's name after id=." : "")}";
    }

    // ------------------------------------------------------------------ preview

    public IReadOnlyList<ThemePreviewChoice> Shows { get; } = [new("all", "All overlays"), .. OverlayTheme.Overlays.Select(o => new ThemePreviewChoice(o.Id, o.Title))];
    public ThemePreviewChoice Show { get => _show; set { if (value is not null && Set(ref _show, value)) Raise(nameof(PreviewAddress)); } }

    /// <summary>UserData/Overlays, which names the preview's browser profile.</summary>
    public string Folder { get; }

    /// <summary>The preview page. It follows the theme by itself, so this changes only with Show.</summary>
    public string PreviewAddress => $"{_url}theme-preview?show={_show.Id}";
}

/// <summary>What the preview shows: every overlay, or one.</summary>
public sealed record ThemePreviewChoice(string Id, string Name) { public override string ToString() => Name; }

/// <summary>A theme an overlay can have. A null id follows the theme on all overlays.</summary>
public sealed record ThemeChoice(string? Id, string Name) { public override string ToString() => Name; }

/// <summary>A theme on the page, drawn in its own colors.</summary>
public sealed class ThemeCard(string id, string name, OverlayTheme? theme, string? inUse)
{
    readonly OverlayTheme? _safe = theme?.Safe();

    public string Id { get; } = id;
    public string Name { get; } = name;
    public OverlayTheme? Theme { get; } = theme;
    public bool IsOriginal => Theme is null;
    public bool IsMine => Theme is { BuiltIn: false };
    /// <summary>Where it is used, like "On all overlays", or null.</summary>
    public string? InUse { get; } = inUse;
    public bool IsInUse => InUse is not null;
    public string Detail => InUse ?? (IsOriginal ? "No theme" : IsMine ? "Your theme" : "Built in");

    public string Text => _safe?.Text ?? "#FFFFFF";
    public string Box => _safe?.Box ?? "#3A3D45";
    public string Accent => _safe?.Accent ?? "#3A3D45";
    public string Accent2 => _safe?.Accent2 ?? "#3A3D45";
    public string DetailColor => _safe is { } t ? OverlayColors.Readable(OverlayColors.Mix(t.Text, t.Box, 0.3), t.Box, 1, OverlayColors.TextRatio) : "#D5D7DD";
    public double Corners => Math.Min(_safe?.Corners ?? 4, 14);

    public override string ToString() => $"{Name}, {Detail}";
}

/// <summary>One color of the theme: its code, or hue, saturation and brightness sliders.</summary>
public sealed class ThemeColor(OverlayThemesPage page, string title, Func<OverlayTheme, string> read, Action<OverlayTheme, string> write) : ObservableObject
{
    string _hex = "";
    double _hue, _saturation, _brightness;
    bool _open, _sliding;

    public string Title { get; } = title;

    /// <summary>As typed. Overlays change once it is a whole color.</summary>
    public string Hex
    {
        get => _hex;
        set
        {
            var typed = value ?? "";
            // A double-click selects only the digits, so a pasted "#14B8A6" lands after the old #.
            if (typed.StartsWith("##", StringComparison.Ordinal)) typed = "#" + typed.TrimStart('#');
            if (!Set(ref _hex, typed))
            {
                if (typed != value) Raise();
                return;
            }
            Raise(nameof(Problem));
            if (OverlayColors.Normalize(_hex) is { } color) page.Adjust(t => write(t, color));
        }
    }

    /// <summary>The color in use, for the swatch.</summary>
    public string Color => page.ColorOf(read);
    public string? Problem => _hex.Length == 0 || OverlayColors.Normalize(_hex) is not null ? null : "Use a color code like #8B7CFF.";

    public bool IsOpen
    {
        get => _open;
        set
        {
            if (!Set(ref _open, value) || !value) return;
            foreach (var other in page.Colors) if (other != this) other.IsOpen = false;
        }
    }

    public double Hue { get => _hue; set { if (Set(ref _hue, Math.Clamp(value, 0, 360))) Slide(); } }
    public double Saturation { get => _saturation; set { if (Set(ref _saturation, Math.Clamp(value, 0, 100))) Slide(); } }
    public double Brightness { get => _brightness; set { if (Set(ref _brightness, Math.Clamp(value, 0, 100))) Slide(); } }
    public string HueColor => IconColorDialog.HsvToHex(_hue, 100, 100);

    void Slide()
    {
        _sliding = true;
        Hex = IconColorDialog.HsvToHex(_hue, _saturation, _brightness);
        _sliding = false;
        Raise(nameof(HueColor));
    }

    /// <summary>The theme changed, here or by picking another one.</summary>
    internal void Refresh()
    {
        var color = Color;
        // A code still being typed stays as it is.
        if (OverlayColors.Normalize(_hex) != OverlayColors.Normalize(color)) { _hex = color; Raise(nameof(Hex)); Raise(nameof(Problem)); }
        Raise(nameof(Color));
        if (_sliding || color.Length == 0) return;
        (_hue, _saturation, _brightness) = IconColorDialog.HexToHsv(color, _hue);
        foreach (var n in new[] { nameof(Hue), nameof(Saturation), nameof(Brightness), nameof(HueColor) }) Raise(n);
    }
}

/// <summary>One overlay: its address, and a theme of its own if you want one.</summary>
public sealed class OverlayThemeRow
{
    readonly OverlayThemesPage _page;
    readonly ThemedOverlay _overlay;
    ThemeChoice _choice;

    public OverlayThemeRow(OverlayThemesPage page, ThemedOverlay overlay, IReadOnlyList<ThemeChoice> choices, string? own)
    {
        (_page, _overlay, Choices) = (page, overlay, choices);
        _choice = choices.FirstOrDefault(c => c.Id == own) ?? choices[0];
        Copy = new RelayCommand(() => page.Copy(overlay));
    }

    public string Id => _overlay.Id;
    public string Title => _overlay.Title;
    public string Address => _page.AddressOf(_overlay);
    public IReadOnlyList<ThemeChoice> Choices { get; }
    public ThemeChoice Choice { get => _choice; set { if (value is not null && value != _choice) { _choice = value; _page.UseOn(_overlay, value); } } }
    public RelayCommand Copy { get; }
}
