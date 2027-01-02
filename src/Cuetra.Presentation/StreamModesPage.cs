using Cuetra.Core.Hosting;
using Cuetra.Core.Modes;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Modes: the stream is in one mode at a time. Normal turns nothing off. Each other mode lists the rewards
/// and commands it turns off, picked here. Switching back puts everything back, because a mode never
/// changes a reward or command itself.
/// </summary>
public sealed class StreamModesPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _selected;
    string _newModeText = "";
    string? _note;
    bool _saving;

    public StreamModesPage(ShowHost host, IShellServices? ui)
    {
        _host = host;
        _ui = ui;
        _selected = host.Modes.Current;
        NewMode = new RelayCommand(AddMode);
        AddTyped = new RelayCommand(AddTypedMode);
        void Later() { if (_ui is null) Refresh(); else _ui.Post(Refresh); }
        host.Modes.Changed += Later;
        host.Rewards.Changed += () => { if (!_saving) Later(); };
        host.Runtime.RecipesLoaded += Later;
        Refresh();
    }

    public override string Title => "Modes";
    public override string? Subtitle => "Put your stream in a mode to turn off the rewards, commands and recipes you picked, like for a shared chat or a sponsored stream. Normal turns nothing off.";

    public IReadOnlyList<StreamModeRow> Rows { get; private set; } = Array.Empty<StreamModeRow>();

    /// <summary>The mode being edited. Null while Normal is picked: it has nothing to set.</summary>
    public StreamModeEditor? Editor { get; private set; }
    public bool IsNormalPicked => Editor is null;
    public string Current => _host.Modes.Current;
    public string CurrentLine => _host.Modes.IsNormal
        ? "The stream is in Normal mode. Every reward and command follows its own on and off switch."
        : $"The stream is in {Current} mode. {_host.Modes.Summary(Current)}";

    public string NewModeText { get => _newModeText; set => Set(ref _newModeText, value ?? ""); }
    public string? Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => !string.IsNullOrEmpty(_note);

    public RelayCommand NewMode { get; }
    public RelayCommand AddTyped { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New mode...", AddMode, Glyphs.Add),
    };

    internal void Refresh()
    {
        var modes = _host.Modes;
        var names = modes.Names;
        if (!names.Contains(_selected, StringComparer.OrdinalIgnoreCase)) _selected = modes.Current;
        var current = modes.Current;
        Rows = names.Select(n => new StreamModeRow(this, n,
            n == StreamModeService.Normal ? "Turns nothing off." : modes.Summary(n),
            n.Equals(current, StringComparison.OrdinalIgnoreCase),
            n.Equals(_selected, StringComparison.OrdinalIgnoreCase))).ToList();
        // A change this page saved keeps the editor, so a click never loses its place in a long list.
        if (!_saving || Editor is null || !Editor.Name.Equals(_selected, StringComparison.OrdinalIgnoreCase))
            Editor = modes.Get(_selected) is { } mode ? new StreamModeEditor(this, _host, mode) : null;
        foreach (var name in new[] { nameof(Rows), nameof(Editor), nameof(IsNormalPicked), nameof(Current), nameof(CurrentLine) })
            Raise(name);
    }

    internal void Pick(StreamModeRow row)
    {
        _selected = row.Name;
        Refresh();
    }

    internal async void SwitchTo(StreamModeRow row)
    {
        try
        {
            await _host.Modes.SetCurrentAsync(row.Name).ConfigureAwait(true);
            Note = row.Name == StreamModeService.Normal ? "Back in Normal mode." : $"The stream is in {row.Name} mode.";
        }
        catch (ModeException ex) { Note = ex.Message; }
    }

    internal void Save(StreamMode mode)
    {
        _saving = true;
        try { _host.Modes.Update(mode); }
        catch (ModeException ex) { Note = ex.Message; }
        finally { _saving = false; }
    }

    void AddMode()
    {
        if (NewModeText.Trim().Length > 0) { AddTypedMode(); return; }
        if (_ui is null) return;
        var dialog = new PromptDialog("New mode", "Mode name", "", "Add", CheckName);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        Add(dialog.Text);
    }

    void AddTypedMode()
    {
        var name = NewModeText.Trim();
        if (name.Length == 0) { Note = "Type a mode name, then press Enter."; return; }
        if (Add(name)) NewModeText = "";
    }

    bool Add(string name)
    {
        try
        {
            var mode = _host.Modes.Add(name);
            _selected = mode.Name;
            Note = $"Added the mode {mode.Name}. Pick what it turns off below.";
            Refresh();
            return true;
        }
        catch (ModeException ex) { Note = ex.Message; return false; }
    }

    internal void Rename(StreamModeRow row)
    {
        if (_ui is null || row.IsNormal) return;
        var dialog = new PromptDialog($"Rename {row.Name}", "Mode name", row.Name, "Rename", CheckName);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        try
        {
            _host.Modes.Rename(row.Name, dialog.Text);
            if (_selected.Equals(row.Name, StringComparison.OrdinalIgnoreCase)) _selected = dialog.Text.Trim();
            Note = $"Renamed {row.Name} to {dialog.Text.Trim()}.";
            Refresh();
        }
        catch (ModeException ex) { Note = ex.Message; }
    }

    internal async void Remove(StreamModeRow row)
    {
        if (row.IsNormal) return;
        if (_ui is not null)
        {
            var confirm = new ConfirmDialog("Remove mode", row.IsCurrent
                ? $"Remove the mode {row.Name}? The stream is in it now, so it goes back to Normal mode."
                : $"Remove the mode {row.Name}? The rewards and commands it turns off stay as they are.", "Remove");
            _ui.ShowDialog(confirm);
            if (!confirm.Accepted) return;
        }
        try { await _host.Modes.RemoveAsync(row.Name).ConfigureAwait(true); Note = $"Removed the mode {row.Name}."; }
        catch (ModeException ex) { Note = ex.Message; }
    }

    static string? CheckName(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return "Give the mode a name.";
        if (t.Length > StreamModeService.NameLimit) return $"A mode name can be {StreamModeService.NameLimit} characters.";
        if (t.Equals(StreamModeService.Normal, StringComparison.OrdinalIgnoreCase)) return "Normal is the mode that turns nothing off. Pick another name.";
        return null;
    }
}

/// <summary>One mode in the list on Modes: Normal, or one you made.</summary>
public sealed class StreamModeRow : IHasMenu
{
    readonly StreamModesPage _page;

    internal StreamModeRow(StreamModesPage page, string name, string summary, bool current, bool picked)
    {
        _page = page;
        Name = name;
        Summary = summary;
        IsCurrent = current;
        IsPicked = picked;
        Pick = new RelayCommand(() => _page.Pick(this));
        SwitchTo = new RelayCommand(() => _page.SwitchTo(this), () => !IsCurrent);
        Rename = new RelayCommand(() => _page.Rename(this), () => !IsNormal);
        Remove = new RelayCommand(() => _page.Remove(this), () => !IsNormal);
    }

    public string Name { get; }
    public string Summary { get; }
    public bool IsCurrent { get; }
    public bool IsPicked { get; }
    public bool IsNormal => Name == StreamModeService.Normal;
    public string SwitchLabel => IsCurrent ? "On now" : IsNormal ? "Back to Normal" : "Switch to it";
    public RelayCommand Pick { get; }
    public RelayCommand SwitchTo { get; }
    public RelayCommand Rename { get; }
    public RelayCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => IsNormal
        ? new[] { MenuEntry.Do("Switch to Normal", () => SwitchTo.Execute(null), null, !IsCurrent) }
        : new[]
        {
            MenuEntry.Do($"Switch to {Name}", () => SwitchTo.Execute(null), null, !IsCurrent),
            MenuEntry.Do("Rename...", () => Rename.Execute(null), Glyphs.Edit),
            MenuEntry.Do("Remove", () => Remove.Execute(null), Glyphs.Delete),
        };
}

/// <summary>What one mode turns off. Every change saves straight away.</summary>
public sealed class StreamModeEditor : ObservableObject
{
    readonly StreamModesPage _page;
    readonly StreamMode _mode;
    bool _allRewards, _allCommands;
    string _reply;

    internal StreamModeEditor(StreamModesPage page, ShowHost host, StreamMode mode)
    {
        _page = page;
        _mode = mode;
        _allRewards = mode.AllRewards;
        _allCommands = mode.AllCommands;
        _reply = mode.Reply ?? "";
        bool Has(List<string> list, string key) => list.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));

        // Tags are one list for rewards and commands, so a ticked tag turns off both.
        Tags = host.Rewards.TagsInUse().Select(t => new StreamModeCheck(this, t, t, TagDetail(host, t), Has(mode.Tags, t))).ToList();
        Rewards = host.Rewards.Rewards.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new StreamModeCheck(this, r.Id, r.Name, RewardDetail(r), Has(mode.Rewards, r.Id))).ToList();
        var commands = new List<StreamModeCheck>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            foreach (var t in recipe.Triggers.Where(t => t.Kind == TriggerKind.Command && !t.SharesCommand && !string.IsNullOrWhiteSpace(t.Command)))
            {
                var key = StreamModeService.CommandKey(t);
                if (!seen.Add(key)) continue;
                var detail = t.Name is { Length: > 0 } n && !n.Equals(recipe.Name, StringComparison.OrdinalIgnoreCase) ? $"{n}, runs {recipe.Name}" : $"Runs {recipe.Name}";
                commands.Add(new StreamModeCheck(this, key, t.Command!.Trim(), detail, Has(mode.Commands, key)));
            }
        Commands = commands.OrderBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
        Recipes = host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new StreamModeCheck(this, r.Id, r.Name, r.Group ?? "", Has(mode.Recipes, r.Id))).ToList();
    }

    static string TagDetail(ShowHost host, string tag)
    {
        var (rewards, commands) = host.Rewards.TagUse(tag);
        var parts = new List<string>();
        if (rewards.Count > 0) parts.Add(rewards.Count == 1 ? "1 reward" : $"{rewards.Count} rewards");
        if (commands.Count > 0) parts.Add(commands.Count == 1 ? "1 command" : $"{commands.Count} commands");
        return parts.Count == 0 ? "Not on anything yet" : string.Join(", ", parts);
    }

    static string RewardDetail(Cuetra.Core.Rewards.Reward r) =>
        r.OnTwitch && r.WithPoints ? "Twitch and Cuetra points" : r.OnTwitch ? "Twitch Channel Points" : r.WithPoints ? "Cuetra points" : "";

    public string Name => _mode.Name;
    public IReadOnlyList<StreamModeCheck> Tags { get; }
    public IReadOnlyList<StreamModeCheck> Rewards { get; }
    public IReadOnlyList<StreamModeCheck> Commands { get; }
    /// <summary>Whole recipes it turns off, whatever starts them. Also ticked from a recipe's Used by.</summary>
    public IReadOnlyList<StreamModeCheck> Recipes { get; }
    public bool HasRecipes => Recipes.Count > 0;
    public string RecipesTitle => $"Recipes it turns off ({Recipes.Count(r => r.On)} of {Recipes.Count})";
    public bool HasTags => Tags.Count > 0;
    public bool HasRewards => Rewards.Count > 0;
    public bool HasCommands => Commands.Count > 0;
    public bool ShowRewardList => !_allRewards;
    public bool ShowCommandList => !_allCommands;
    public bool ShowTagList => !(_allRewards && _allCommands);
    public string TagsTitle => $"Tags it turns off ({Tags.Count(t => t.On)} of {Tags.Count})";
    public string RewardsTitle => $"Rewards it turns off ({Rewards.Count(r => r.On)} of {Rewards.Count})";
    public string CommandsTitle => $"Commands it turns off ({Commands.Count(c => c.On)} of {Commands.Count})";

    public bool AllRewards
    {
        get => _allRewards;
        set { if (Set(ref _allRewards, value)) { Raise(nameof(ShowRewardList)); Raise(nameof(ShowTagList)); Save(); } }
    }

    public bool AllCommands
    {
        get => _allCommands;
        set { if (Set(ref _allCommands, value)) { Raise(nameof(ShowCommandList)); Raise(nameof(ShowTagList)); Save(); } }
    }

    /// <summary>Said in chat when a viewer uses a command this mode turns off. Saved when you leave the box.</summary>
    public string Reply
    {
        get => _reply;
        set { if (Set(ref _reply, value ?? "")) Save(); }
    }

    internal void Save()
    {
        var m = _mode.Copy();
        m.AllRewards = _allRewards;
        m.AllCommands = _allCommands;
        m.Tags = Tags.Where(t => t.On).Select(t => t.Key).ToList();
        m.Rewards = Rewards.Where(r => r.On).Select(r => r.Key).ToList();
        m.Commands = Commands.Where(c => c.On).Select(c => c.Key).ToList();
        m.Recipes = Recipes.Where(r => r.On).Select(r => r.Key).ToList();
        m.Reply = _reply.Trim().Length == 0 ? null : _reply.Trim();
        Raise(nameof(RewardsTitle));
        Raise(nameof(CommandsTitle));
        Raise(nameof(RecipesTitle));
        Raise(nameof(TagsTitle));
        _page.Save(m);
    }
}

/// <summary>One thing a mode can turn off: a reward, a command or a tag. Ticked means off in that mode.</summary>
public sealed class StreamModeCheck : ObservableObject
{
    readonly StreamModeEditor _editor;
    bool _on;

    internal StreamModeCheck(StreamModeEditor editor, string key, string label, string detail, bool on)
    {
        _editor = editor;
        Key = key;
        Label = label;
        Detail = detail;
        _on = on;
    }

    public string Key { get; }
    public string Label { get; }
    public string Detail { get; }
    public bool HasDetail => Detail.Length > 0;
    public bool On { get => _on; set { if (Set(ref _on, value)) _editor.Save(); } }
}
