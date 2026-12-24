using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>What a Commands, Timers or Queues row is listed as: its group, icon and color, and for Timers a folder in the group.</summary>
public sealed record ListLook(string? Group, string? Icon, string? Color, string? Folder = null)
{
    public static ListLook Of(string? group, string? icon, string? color, string? folder = null) =>
        new(string.IsNullOrWhiteSpace(group) ? null : group.Trim(), string.IsNullOrWhiteSpace(icon) ? null : icon, string.IsNullOrWhiteSpace(color) ? null : color,
            string.IsNullOrWhiteSpace(folder) ? null : folder.Trim());
}

/// <summary>
/// Groups, icons and colors for the Commands, Timers and Queues lists, the same way Recipes does
/// them: a Group submenu (with New group and No group), the color presets, and the Icon and color
/// dialog. Rows are sorted by group, and the list shows a header above each group.
/// </summary>
public static class ListLooks
{
    public const int MaxGroupName = 60;

    /// <summary>Rows in group order: no group first, then groups A to Z, keeping each group's own order.</summary>
    public static IEnumerable<T> Sorted<T>(IEnumerable<T> rows, Func<T, string?> group) =>
        rows.Select((r, i) => (r, i)).OrderBy(x => group(x.r) ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(x => x.i).Select(x => x.r);

    public static string? CheckGroupName(string name) =>
        name.Length == 0 ? "Type a group name first."
        : name.Length > MaxGroupName ? $"Keep it to {MaxGroupName} characters."
        : name.Any(char.IsControl) ? "A group name cannot have line breaks or tabs." : null;

    /// <summary>
    /// The menu entries for one row. <paramref name="save"/> stores the new look and throws with a
    /// readable message when it cannot; the message is then shown on the page and in Activity.
    /// </summary>
    public static IEnumerable<MenuEntry> Entries(string name, ListLook look, IEnumerable<string?> groupsInUse, string defaultGlyph,
        AppSession s, IShellServices ui, Action<ListLook> save, Action<string> problem, IEnumerable<string?>? foldersInGroup = null)
    {
        void Try(ListLook next)
        {
            try { save(next); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                s.Host.Activity.Error("ui", $"Could not change how {name} is listed: {ex.Message}");
                problem(ex.Message);
            }
        }

        var groups = groupsInUse.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();
        // Moving to another group leaves the folder behind: folders belong to one group.
        ListLook To(string? g) => string.Equals(g, look.Group, StringComparison.OrdinalIgnoreCase) ? look with { Group = g } : look with { Group = g, Folder = null };
        var groupMenu = groups.Select(g => MenuEntry.Check(g, string.Equals(look.Group, g, StringComparison.OrdinalIgnoreCase), () => Try(To(g))))
            .Append(MenuEntry.Separator)
            .Append(MenuEntry.Do("New group...", () =>
            {
                var prompt = new PromptDialog($"Group for {name}", "Group name", look.Group ?? "", "Move", t => CheckGroupName(t));
                ui.ShowDialog(prompt);
                if (prompt.Accepted) Try(To(prompt.Text.Trim()));
            }, Glyphs.Add))
            .Append(MenuEntry.Check("No group", look.Group is null, () => Try(To(null))))
            .ToArray();

        void Picker()
        {
            var dialog = new LookDialog($"Icon and color: {name}", name, look.Icon, look.Color, defaultGlyph, s.Host.Icons, s.Host.Iconify, ui);
            ui.ShowDialog(dialog);
            if (dialog.Accepted) Try(look with { Icon = dialog.Result.Icon, Color = dialog.Result.Color });
        }

        yield return MenuEntry.Separator;
        yield return MenuEntry.Sub("Group", Glyphs.Category, groupMenu);
        if (foldersInGroup is not null)
        {
            var folders = foldersInGroup.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var folderMenu = folders.Select(f => MenuEntry.Check(f, string.Equals(look.Folder, f, StringComparison.OrdinalIgnoreCase), () => Try(look with { Folder = f })))
                .Append(MenuEntry.Separator)
                .Append(MenuEntry.Do("New folder...", () =>
                {
                    var prompt = new PromptDialog($"Folder for {name}", look.Group is null ? "Folder name" : $"Folder name in {look.Group}", look.Folder ?? "", "Move", t => CheckGroupName(t)?.Replace("group", "folder"));
                    ui.ShowDialog(prompt);
                    if (prompt.Accepted) Try(look with { Folder = prompt.Text.Trim() });
                }, Glyphs.Add))
                .Append(MenuEntry.Check("No folder", look.Folder is null, () => Try(look with { Folder = null })))
                .ToArray();
            yield return MenuEntry.Sub("Folder", Glyphs.Folder, folderMenu);
        }
        yield return RecipesViewModel.ColorMenu(look.Color, c => Try(look with { Color = c }), Picker);
        yield return MenuEntry.Do("Icon and color...", Picker, Glyphs.Color);
    }

    /// <summary>The icon a row shows: its own, or the page's default glyph.</summary>
    public static IconImage Image(string? icon, string defaultGlyph, AppSession s) =>
        string.IsNullOrEmpty(icon) ? new IconImage("", defaultGlyph, null) : IconImage.Resolve(icon, s.Host.Icons);
}
