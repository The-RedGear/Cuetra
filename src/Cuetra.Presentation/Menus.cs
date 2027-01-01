using System.Windows.Input;

namespace Cuetra.Presentation;

/// <summary>
/// One line of a right-click menu. Rows that have a menu implement IHasMenu; the desktop app builds
/// the menu fresh every time it opens, so checkmarks and group lists are always current.
/// </summary>
/// <summary>A preset color with a name people can read, like Green, instead of #4CC38A.</summary>
public sealed record NamedColor(string Name, string Hex)
{
    public static readonly IReadOnlyList<NamedColor> Presets =
    [
        new("Orange", "#FF6B4A"), new("Yellow", "#F2C14E"), new("Green", "#4CC38A"), new("Blue", "#3BA7FF"),
        new("Purple", "#9B7BFF"), new("Pink", "#FF5FA2"), new("Teal", "#2EC4C4"), new("Gray", "#A0A0A8"),
    ];
}

public sealed class MenuEntry
{
    public MenuEntry(string header, ICommand? command = null, string? glyph = null, bool? isChecked = null, IReadOnlyList<MenuEntry>? children = null)
    {
        Header = header;
        Command = command;
        Glyph = glyph;
        IsChecked = isChecked;
        Children = children;
    }

    MenuEntry() { Header = ""; IsSeparator = true; }

    public static MenuEntry Separator { get; } = new();

    /// <summary>
    /// A submenu for one area or service. Logo names the service (twitch, obs studio, stream deck): its
    /// brand logo is drawn on its brand color when Cuetra has that logo, and the glyph otherwise.
    /// </summary>
    public static MenuEntry Area(string header, string? glyph, string? logo, params MenuEntry[] children) =>
        new(header, null, glyph, null, children) { Logo = logo };

    public string? Logo { get; private init; }

    /// <summary>A menu line that runs an action.</summary>
    public static MenuEntry Do(string header, Action action, string? glyph = null, bool enabled = true) =>
        new(header, new RelayCommand(action, () => enabled), glyph);

    /// <summary>A line in an Add menu that Ctrl+click (or Ctrl+Enter) stars for Favorites. A starred line shows a star.</summary>
    public static MenuEntry Starrable(string header, Action action, Action star, bool starred, string? glyph = null) =>
        new(header, new RelayCommand(action), glyph) { Star = star, IsStarred = starred };

    /// <summary>What Ctrl+click on the line does: stars or unstars it.</summary>
    public Action? Star { get; private init; }
    public bool IsStarred { get; private init; }

    /// <summary>A menu line with its keyboard shortcut shown on the right, like Copy and Ctrl+C.</summary>
    public static MenuEntry Keyed(string header, Action action, string? glyph, bool enabled, string shortcut) =>
        new(header, new RelayCommand(action, () => enabled), glyph) { Shortcut = shortcut };

    /// <summary>The key that does the same, shown on the right of the line, like "Ctrl+C".</summary>
    public string? Shortcut { get; private init; }

    /// <summary>A menu line with a ? on the right that says what it does when you point at it.</summary>
    public static MenuEntry Explained(string header, Action action, string? glyph, string help) =>
        new(header, new RelayCommand(action), glyph) { Help = help };

    /// <summary>What the line does, shown from the ? on its right.</summary>
    public string? Help { get; private init; }

    /// <summary>A menu line with a checkmark that runs an action when clicked.</summary>
    public static MenuEntry Check(string header, bool isChecked, Action action) =>
        new(header, new RelayCommand(action), null, isChecked);

    /// <summary>A color choice: a dot in the color, its name, and a check on the current one.</summary>
    public static MenuEntry Color(NamedColor color, bool isChecked, Action action) =>
        new(color.Name, new RelayCommand(action), null, isChecked) { Swatch = color.Hex };

    /// <summary>
    /// The one "Icon and color" line every row with a look gets: it shows the row's own icon on its own
    /// color, so people see what it is and what it does before they open it.
    /// </summary>
    public static MenuEntry Look(IconImage? icon, string? color, Action open) =>
        new(LookHeader, new RelayCommand(open), Glyphs.Color) { IsLook = true, LookIcon = icon, LookColor = string.IsNullOrWhiteSpace(color) ? null : color };

    public const string LookHeader = "Icon and color...";
    public const string CopyLookHeader = "Copy icon and color";
    public const string PasteLookHeader = "Paste icon and color";

    /// <summary>
    /// The Icon and color line plus Copy icon and color and Paste icon and color under it. The copy is
    /// kept in <see cref="LookClipboard"/>, so it pastes on anything with a look, on any page or window.
    /// <paramref name="icon"/> is the row's own icon id (null for none), not the one drawn in its place.
    /// </summary>
    public static MenuEntry[] Looks(IconImage? image, string? icon, string? color, Action open, Action<string?, string?> paste) =>
        [Look(image, color, open), CopyLook(icon, color), PasteLook(paste)];

    /// <summary>Copies a look. Off when there is no icon and no color to copy.</summary>
    public static MenuEntry CopyLook(string? icon, string? color) =>
        Do(CopyLookHeader, () => LookClipboard.Copy(icon, color), Glyphs.Copy, !string.IsNullOrWhiteSpace(icon) || !string.IsNullOrWhiteSpace(color));

    /// <summary>Pastes the copied look. Off until something was copied.</summary>
    public static MenuEntry PasteLook(Action<string?, string?> paste) =>
        Do(PasteLookHeader, () => { if (LookClipboard.Copied is { } look) paste(look.Icon, look.Color); }, EditGlyphs.Paste, LookClipboard.HasLook);

    /// <summary>Set on the Icon and color line: drawn as a small tile in the row's color with its icon.</summary>
    public bool IsLook { get; private init; }
    public IconImage? LookIcon { get; private init; }
    public string? LookColor { get; private init; }

    /// <summary>A submenu.</summary>
    public static MenuEntry Sub(string header, string? glyph, params MenuEntry[] children) =>
        new(header, null, glyph, null, children);

    /// <summary>
    /// A search box at the top of a menu. While it has text, the lines below it are replaced by what
    /// Find returns for that text; Enter picks the first one.
    /// </summary>
    public static MenuEntry Search(string placeholder, Func<string, IReadOnlyList<MenuEntry>> find) =>
        new(placeholder) { Find = find };

    /// <summary>Set on a search box line: the matches for what was typed.</summary>
    public Func<string, IReadOnlyList<MenuEntry>>? Find { get; private init; }

    /// <summary>A grey line that cannot be clicked, like "Recent" or "No steps match".</summary>
    public static MenuEntry Label(string text) => new(text, new RelayCommand(() => { }, () => false));

    public string Header { get; }
    /// <summary>"#RRGGBB" for color choices: drawn as a dot instead of an icon.</summary>
    public string? Swatch { get; private init; }

    /// <summary>A quick action line: its own icon (built-in or imported) in its color, as on its button.</summary>
    public static MenuEntry Quick(string header, Action action, IconImage icon, string? color) =>
        new(header, new RelayCommand(action), icon.Glyph) { Image = icon, ImageColor = color };

    /// <summary>A submenu drawn with its own icon in its color, like a mod's logo on its steps and triggers.</summary>
    public static MenuEntry Pictured(string header, IconImage image, string? color, params MenuEntry[] children) =>
        new(header, null, image.Glyph, null, children) { Image = image, ImageColor = color };

    /// <summary>The line's picture when it is an icon rather than a glyph, for imported icons.</summary>
    public IconImage? Image { get; private init; }
    public string? ImageColor { get; private init; }
    public ICommand? Command { get; }
    public string? Glyph { get; }

    /// <summary>Null means no checkmark column for this line.</summary>
    public bool? IsChecked { get; }
    public IReadOnlyList<MenuEntry>? Children { get; }
    public bool IsSeparator { get; }

    public override string ToString() => IsSeparator ? "---" : Header;
}

/// <summary>
/// A page with a right-click menu of its own: what this page can do, shown when you right-click
/// anywhere on it that is not a row or a text box, and under a row's own lines as "This page".
/// </summary>
public interface IPageMenu
{
    IReadOnlyList<MenuEntry> PageMenu();
}

public interface IHasMenu
{
    IReadOnlyList<MenuEntry> BuildMenu();
}

/// <summary>
/// A page that builds menus for its rows. Used for simple rows (records) that do not know their page:
/// the app asks the nearest page that implements this for the right-clicked row's menu.
/// </summary>
/// <summary>A page that has menus for the empty space of its lists, named by a key in the XAML.</summary>
public interface IListMenus
{
    IReadOnlyList<MenuEntry>? ListMenu(string key);
}

public interface IRowMenus
{
    IReadOnlyList<MenuEntry>? MenuFor(object row);
}

/// <summary>A page whose list can select several rows: the menu for right-clicking a selection of more than one. Null falls back to the row's own menu.</summary>
public interface IManyRowMenus
{
    IReadOnlyList<MenuEntry>? MenuForMany(IReadOnlyList<object> rows);
}

/// <summary>Finds a menu line by its path of headers, for tests ("Group", "Alerts").</summary>
public static class MenuExtensions
{
    /// <summary>What a menu's search box shows for this text, for tests.</summary>
    public static IReadOnlyList<MenuEntry> SearchFor(this IReadOnlyList<MenuEntry> menu, string text) =>
        (menu.FirstOrDefault(m => m.Find is not null) ?? throw new InvalidOperationException("This menu has no search box.")).Find!(text);

    public static MenuEntry? Find(this IReadOnlyList<MenuEntry> menu, params string[] path)
    {
        IReadOnlyList<MenuEntry>? level = menu;
        MenuEntry? hit = null;
        foreach (var name in path)
        {
            hit = level?.FirstOrDefault(m => !m.IsSeparator && m.Header == name);
            if (hit is null) return null;
            level = hit.Children;
        }
        return hit;
    }

    public static void Click(this IReadOnlyList<MenuEntry> menu, params string[] path)
    {
        var entry = menu.Find(path) ?? throw new InvalidOperationException($"No menu entry {string.Join(" > ", path)}. Menu: {string.Join(", ", menu)}");
        if (entry.Command is null || !entry.Command.CanExecute(null)) throw new InvalidOperationException($"{entry.Header} is not clickable.");
        entry.Command.Execute(null);
    }
}

/// <summary>
/// The tile before a dialog's title. Logo names a service with a brand logo (Twitch, OBS Studio); Image is
/// an icon of its own, like a mod's, drawn in Color on Tile; otherwise Glyph on a plain tile.
/// </summary>
public sealed record DialogBadge(string? Glyph, string? Logo = null, IconImage? Image = null, string? Color = null, string? Tile = null);

/// <summary>A variable a trigger or step gives the next steps: the %name% and what it holds. Clicking it copies the %name%.</summary>
public sealed record GivenVariable(string Token, string Meaning, RelayCommand Copy)
{
    public bool HasMeaning => Meaning.Length > 0;
}

/// <summary>A small modal window: Edit Recipe, rename, confirm. The app shows it with IShellServices.ShowDialog.</summary>
public abstract class DialogViewModel : ObservableObject
{
    string? _error;

    protected DialogViewModel()
    {
        Ok = new RelayCommand(() => { if (CanOk && TryAccept()) Close(true); }, () => CanOk);
        Cancel = new RelayCommand(() => Close(false));
        Other = new RelayCommand(() => { OtherPicked = true; Close(false); });
    }

    /// <summary>Small controls in the title bar, on the right before the close button. Null shows none.</summary>
    public virtual object? HeaderExtra => null;

    /// <summary>The tile before the title: what this is about (a trigger's area, a step's area, a mod's logo). Null shows none.</summary>
    public virtual DialogBadge? Badge => null;

    /// <summary>A short line under the title, like "Twitch" or "Spotify". Null shows none.</summary>
    public virtual string? Subtitle => null;

    /// <summary>The slide-out list of variables, for windows that take %variables%. Null: no Variables button.</summary>
    public VariablesPanel? Variables { get; set; }

    /// <summary>A third choice, shown on the left of the footer, like Quit without saving. Null hides it.</summary>
    public virtual string? OtherText => null;
    public RelayCommand Other { get; }
    public bool OtherPicked { get; private set; }

    public abstract string Title { get; }
    public virtual string OkText => "Save";
    public virtual string CancelText => "Cancel";
    public virtual double Width => 460;

    /// <summary>The least height the dialog opens at. Its height is fixed when it opens (DialogFrame.Height), so a dialog
    /// whose sections open up asks for room here; they scroll inside once they need more.</summary>
    public virtual double MinHeight => 0;

    /// <summary>A fixed width for the main button, so a label that changes as the dialog goes never resizes it. Null: as wide as its text.</summary>
    public virtual double? OkWidth => null;

    /// <summary>False greys the main button out while there is nothing it can do (Downloading, Checking). Call RefreshOk when it changes.</summary>
    public virtual bool CanOk => true;
    protected void RefreshOk() => Ok.NotifyCanExecuteChanged();

    /// <summary>What this dialog is for, behind a ? beside the title, so the dialog itself stays short.</summary>
    public virtual string? HelpTip => null;

    public RelayCommand Ok { get; }
    public RelayCommand Cancel { get; }
    public bool Accepted { get; private set; }

    /// <summary>Shown in red above the buttons when Save cannot go ahead.</summary>
    public string? Error { get => _error; protected set => Set(ref _error, value); }

    public event Action? CloseRequested;

    /// <summary>Check and apply. Return false (and set Error) to keep the dialog open.</summary>
    protected abstract bool TryAccept();

    void Close(bool accepted)
    {
        Accepted = accepted;
        CloseRequested?.Invoke();
    }
}

public sealed class PromptDialog : DialogViewModel
{
    readonly Func<string, string?> _validate;
    string _text;

    /// <param name="validate">Returns an error message, or null when the text is fine.</param>
    public PromptDialog(string title, string label, string initial, string okText = "Save", Func<string, string?>? validate = null)
    {
        Title = title;
        Label = label;
        _text = initial;
        OkText = okText;
        _validate = validate ?? (t => string.IsNullOrWhiteSpace(t) ? "Type a name first." : null);
    }

    public override string Title { get; }
    public override string OkText { get; }
    public string Label { get; }
    public string Text { get => _text; set => Set(ref _text, value); }

    protected override bool TryAccept()
    {
        Error = _validate(Text.Trim());
        return Error is null;
    }
}

public sealed class ConfirmDialog(string title, string message, string okText, string cancelText = "Cancel") : DialogViewModel
{
    public override string Title { get; } = title;
    public override string OkText { get; } = okText;
    public override string CancelText { get; } = cancelText;
    public string Message { get; } = message;
    protected override bool TryAccept() => true;
}

/// <summary>Closing Cuetra with edits a page has not saved: save and quit, quit anyway, or stay.</summary>
public sealed class UnsavedChangesDialog(IReadOnlyList<string> pages) : DialogViewModel
{
    public override string Title => "Save before you quit?";
    public override string OkText => "Save and quit";
    public override string? OtherText => "Quit without saving";
    public IReadOnlyList<string> Pages { get; } = pages;
    public string Message => (Pages.Count == 1 ? $"{Pages[0]} has" : $"{string.Join(", ", Pages.Take(Pages.Count - 1))} and {Pages[^1]} have")
        + " changes that are not saved. Quit without saving and they are lost.";
    protected override bool TryAccept() => true;
}

/// <summary>Where a dragged row lands, relative to the row under the mouse.</summary>
public enum DropPlace { Before, After, Into }

/// <summary>
/// A page whose lists can be reordered by dragging. The app asks before a drag starts, while the
/// mouse moves (to draw the drop line, or refuse), and once on drop. Rows are the list's items.
/// </summary>
public interface IDragRows
{
    bool CanDrag(object row);

    /// <summary>Where the row would land, or null when it cannot go there. Wanted comes from the mouse position.</summary>
    DropPlace? DropAt(object dragged, object target, DropPlace wanted);

    void Drop(object dragged, object target, DropPlace place);
}
