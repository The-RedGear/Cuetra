using Cuetra.Core.Hosting;
using Cuetra.Core.Rewards;

namespace Cuetra.Presentation;

/// <summary>
/// Modes > Tags: tags are plain labels on rewards and commands. This page lists them with what uses them
/// and the stream modes that turn them off, and adds, renames or removes them. A tag holds nothing by itself.
/// </summary>
public sealed class TagsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _newTagText = "";
    string? _note;

    public TagsPage(ShowHost host, IShellServices? ui)
    {
        _host = host;
        _ui = ui;
        NewTag = new RelayCommand(AddTag);
        AddTyped = new RelayCommand(AddTypedTag);
        void Later() { if (_ui is null) Refresh(); else _ui.Post(Refresh); }
        host.Rewards.Changed += Later;
        host.Modes.Changed += Later;
        host.Runtime.RecipesLoaded += Later;
        Refresh();
    }

    public override string Title => "Tags";
    public override string? Subtitle => "Labels you put on rewards and commands in their editors. Tick a tag in a stream mode to turn off everything that has it.";

    public IReadOnlyList<TagRow> Rows { get; private set; } = Array.Empty<TagRow>();
    public bool HasRows => Rows.Count > 0;
    public string NewTagText { get => _newTagText; set => Set(ref _newTagText, value ?? ""); }
    public string? Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => !string.IsNullOrEmpty(_note);
    public RelayCommand NewTag { get; }
    public RelayCommand AddTyped { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New tag...", AddTag, Glyphs.Add),
    };

    internal void Refresh()
    {
        var modes = _host.Modes.Modes;
        Rows = _host.Rewards.TagsInUse().Select(tag =>
        {
            var (rewards, commands) = _host.Rewards.TagUse(tag);
            var offIn = modes.Where(m => m.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name).ToList();
            return new TagRow(this, tag, UseLine(rewards, commands), offIn.Count == 0 ? "" : $"Off in {string.Join(", ", offIn)}");
        }).ToList();
        Raise(nameof(Rows));
        Raise(nameof(HasRows));
    }

    static string UseLine(IReadOnlyList<string> rewards, IReadOnlyList<string> commands)
    {
        var parts = new List<string>();
        if (rewards.Count > 0) parts.Add(Names(rewards, "reward"));
        if (commands.Count > 0) parts.Add(Names(commands, "command"));
        return parts.Count == 0 ? "Not on any reward or command yet." : "On " + string.Join("; ", parts) + ".";
    }

    static string Names(IReadOnlyList<string> names, string what) => names.Count switch
    {
        1 => $"the {what} {names[0]}",
        <= 3 => $"the {what}s {string.Join(", ", names)}",
        _ => $"{names.Count} {what}s, like {string.Join(", ", names.Take(2))}",
    };

    static string? Check(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Give the tag a name." : name.Trim().Length > 40 ? "A tag name can be 40 characters." : null;

    void AddTag()
    {
        if (NewTagText.Trim().Length > 0) { AddTypedTag(); return; }
        if (_ui is null) return;
        var dialog = new PromptDialog("New tag", "Tag name", "", "Add", Check);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        Add(dialog.Text);
    }

    void AddTypedTag()
    {
        if (NewTagText.Trim().Length == 0) { Note = "Type a tag name, then press Enter."; return; }
        if (Add(NewTagText)) NewTagText = "";
    }

    bool Add(string name)
    {
        try { _host.Rewards.AddTag(name); Note = $"Added the tag {name.Trim()}. Put it on rewards and commands in their editors."; }
        catch (RewardException ex) { Note = ex.Message; return false; }
        Refresh();
        return true;
    }

    internal void Rename(TagRow row)
    {
        if (_ui is null) return;
        var dialog = new PromptDialog($"Rename {row.Name}", "Tag name", row.Name, "Rename", Check);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        _ = RenameAsync(row.Name, dialog.Text);
    }

    async Task RenameAsync(string from, string to)
    {
        // Rewards, commands and stream modes that use the tag all follow the new name.
        try { await _host.Rewards.RenameTagAsync(from, to).ConfigureAwait(true); Note = $"Renamed {from} to {to.Trim()} on every reward, command and mode that had it."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void Remove(TagRow row)
    {
        if (_ui is null) return;
        var c = new ConfirmDialog("Remove tag", $"Remove the tag {row.Name}? Rewards and commands that still have it have to be changed first.", "Remove");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        try { _host.Rewards.RemoveTag(row.Name); Note = $"Removed the tag {row.Name}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }
}

/// <summary>One tag on Modes > Tags: what has it, the modes that turn it off, then rename or remove.</summary>
public sealed class TagRow : IHasMenu
{
    internal TagRow(TagsPage page, string name, string use, string offIn)
    {
        Name = name;
        Use = use;
        OffIn = offIn;
        Rename = new RelayCommand(() => page.Rename(this));
        Remove = new RelayCommand(() => page.Remove(this));
    }

    public string Name { get; }
    public string Use { get; }
    public string OffIn { get; }
    public bool HasOffIn => OffIn.Length > 0;
    public RelayCommand Rename { get; }
    public RelayCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Rename...", () => Rename.Execute(null), Glyphs.Edit),
        MenuEntry.Do("Remove", () => Remove.Execute(null), Glyphs.Delete),
    };
}
