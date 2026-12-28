using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>
/// Rewards: one list of rewards in their groups, each redeemed with Twitch Channel Points, with
/// Cuetra points from chat, or both, and the rewards on Twitch that Cuetra did not make, which
/// recipes can still react to. Modes, Tags, Redemptions and Redeem in chat are the place's other pages.
/// </summary>
public sealed class RewardsPage : PageViewModel, IPageMenu, IEditKeys
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    int _filter;
    string _search = "";
    string _note = "";
    string _newMode = "", _newScene = "", _newTag = "";
    string _command, _listCommand;
    string? _commandError;
    List<RewardRow> _all = new();
    readonly HashSet<string> _folded = new(StringComparer.OrdinalIgnoreCase);
    readonly ListGroups _groups;

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public RewardsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _groups = new ListGroups(Path.Combine(host.Paths.Rewards, "_groups.json"), host.Activity);
        Starters = new StarterPanel(host, Core.Hosting.StarterRecipes.Rewards);
        _ui = ui;
        _command = host.Rewards.Command;
        _listCommand = host.Rewards.ListCommand;
        NewReward = new RelayCommand(() => Edit(null));
        Sync = new AsyncCommand(_ => SyncAsync(), ex => Note = ex.Message);
        DoneAll = new AsyncCommand(_ => DoneAllAsync(), ex => Note = ex.Message);
        ResetCounts = new RelayCommand(() => { host.Rewards.ResetStream(); Note = "Counts start over: per-stream limits count from now."; });
        SaveCommands = new RelayCommand(SaveChatCommands);
        NewCategory = new RelayCommand(() => AddCategory());
        NewFolder = new RelayCommand(AddFolderFromPage);
        NewTag = new RelayCommand(AddTag);
        NewMode = new RelayCommand(AddMode);
        NewScene = new RelayCommand(AddScene);
        AddModeBox = new RelayCommand(AddTypedMode);
        AddSceneBox = new RelayCommand(AddTypedScene);
        AddTagBox = new RelayCommand(AddTypedTag);
        ApplyMode = new RelayCommand(() => _ = SetModeAsync());
        host.Rewards.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Rewards";
    public override string? Subtitle => "Channel Points on Twitch, and Cuetra points from any chat.";

    /// <summary>Makes a recipe with a Reward redeemed trigger set up for one reward. The shell fills it in.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public RelayCommand NewReward { get; }
    public AsyncCommand Sync { get; }
    public AsyncCommand DoneAll { get; }
    public RelayCommand ResetCounts { get; }
    public RelayCommand SaveCommands { get; }
    public RelayCommand NewCategory { get; }
    public RelayCommand NewFolder { get; }
    public RelayCommand NewTag { get; }
    public RelayCommand NewMode { get; }
    public RelayCommand NewScene { get; }
    public RelayCommand AddModeBox { get; }
    public RelayCommand AddSceneBox { get; }
    public RelayCommand AddTagBox { get; }
    public RelayCommand ApplyMode { get; }

    public IReadOnlyList<string> Filters { get; private set; } = Array.Empty<string>();
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) { Raise(nameof(Rewards)); Raise(nameof(Rows)); } } }

    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            Raise(nameof(Rewards));
            Raise(nameof(Rows));
        }
    }

    public IReadOnlyList<RewardRow> Rewards
    {
        get
        {
            IEnumerable<RewardRow> shown = _filter switch
            {
                1 => _all.Where(r => r.Reward.OnTwitch),
                2 => _all.Where(r => r.Reward.WithPoints),
                3 => _all.Where(r => r.Reward.Paused || !r.Reward.Enabled),
                _ => _all,
            };
            var q = _search.Trim();
            if (q.Length == 0) return shown.ToList();
            return shown.Where(r => MatchesSearch(r, q)).ToList();
        }
    }

    static bool MatchesSearch(RewardRow row, string q) =>
        row.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
        || (row.Prompt ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
        || row.Reward.Tags.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The list as shown: each category bar, folders inside it, then its rewards. With no category,
    /// folder or group at all there are no bars. Rewards with none of those come last, under No category.
    /// </summary>
    public IReadOnlyList<object> Rows
    {
        get
        {
            var shown = Rewards;
            var named = _groups.All.Select(g => g.Name)
                .Concat(_all.Select(r => r.Reward.ListCategory))
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (named.Count == 0 && !_all.Any(r => !string.IsNullOrWhiteSpace(r.Reward.Folder))) return shown.Cast<object>().ToList();
            var order = _groups.All.Select(g => g.Name).Where(n => named.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var name in named.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                if (!order.Contains(name, StringComparer.OrdinalIgnoreCase)) order.Add(name);
            var rows = new List<object>();
            foreach (var key in order.Concat(shown.Any(r => r.Reward.ListCategory.Length == 0) || _groups.NoCategoryCollapsed ? new[] { "" } : Array.Empty<string>()))
            {
                var inCategory = shown.Where(r => string.Equals(r.Reward.ListCategory, key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (key.Length > 0 && inCategory.Count == 0 && _groups.Find(key) is null) continue;
                if (key.Length == 0 && inCategory.Count == 0) continue;
                var folded = key.Length == 0 ? _groups.NoCategoryCollapsed : _groups.Find(key)?.Collapsed == true || _folded.Contains(key);
                rows.Add(new RewardGroupRow(this, key, inCategory.Count, inCategory.Count(r => r.Reward.Enabled && !r.Reward.Paused && r.Hold is null), folded));
                if (folded) continue;
                var folders = (_groups.Find(key)?.Folders?.Select(f => f.Name) ?? Enumerable.Empty<string>())
                    .Concat(inCategory.Select(r => r.Reward.Folder?.Trim() ?? "").Where(f => f.Length > 0))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var reward in inCategory.Where(r => string.IsNullOrWhiteSpace(r.Reward.Folder)))
                    rows.Add(reward);
                foreach (var folder in folders)
                {
                    var inside = inCategory.Where(r => string.Equals(r.Reward.Folder?.Trim(), folder, StringComparison.OrdinalIgnoreCase)).ToList();
                    var folderFolded = _folded.Contains(key + "/" + folder);
                    rows.Add(new RewardFolderRow(this, key, folder, inside.Count, folderFolded));
                    if (!folderFolded) rows.AddRange(inside);
                }
            }
            return rows;
        }
    }

    /// <summary>Every group name in use, for the editor's Group list.</summary>
    public IReadOnlyList<string> Groups => _all.Select(r => r.Reward.Group?.Trim() ?? "").Where(g => g.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<string> Categories => _groups.All.Select(g => g.Name)
        .Concat(_all.Select(r => r.Reward.ListCategory).Where(g => g.Length > 0))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<string> Folders => _all.Select(r => r.Reward.Folder?.Trim() ?? "").Where(g => g.Length > 0)
        .Concat(_groups.All.SelectMany(g => g.Folders?.Select(f => f.Name) ?? Enumerable.Empty<string>()))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<RewardTagRow> TagRows { get; private set; } = Array.Empty<RewardTagRow>();
    public bool HasTags => TagRows.Count > 0;
    public IReadOnlyList<RewardNameChip> ModeChips { get; private set; } = Array.Empty<RewardNameChip>();
    public IReadOnlyList<RewardNameChip> SceneChips { get; private set; } = Array.Empty<RewardNameChip>();
    public string NewModeText { get => _newMode; set => Set(ref _newMode, value); }
    public string NewSceneText { get => _newScene; set => Set(ref _newScene, value); }
    public string NewTagText { get => _newTag; set => Set(ref _newTag, value); }
    public string Mode
    {
        get => _host.Rewards.Rules.Mode;
        set { if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value, _host.Rewards.Rules.Mode, StringComparison.Ordinal)) _ = SetModeAsync(value); }
    }
    public IReadOnlyList<string> Modes => _host.Rewards.ModesInUse();
    public string Scene
    {
        get => _host.Rewards.Rules.Scene;
        set { if (value is not null && !string.Equals(value, _host.Rewards.Rules.Scene, StringComparison.Ordinal)) _ = SetSceneAsync(value); }
    }
    public IReadOnlyList<string> Scenes => _host.Rewards.ScenesInUse();
    public bool HasScene => Scene.Length > 0;
    public string GameLine
    {
        get
        {
            var game = _host.Rewards.Rules.Game;
            if (game.Length > 0) return game;
            return TwitchConnected ? "No game set" : "Sign in to Twitch";
        }
    }
    public string HeldLine
    {
        get
        {
            var held = _all.Count(r => r.Hold is not null);
            return held == 0 ? "No rewards held right now" : held == 1 ? "1 reward held right now" : $"{held} rewards held right now";
        }
    }
    public string GameHint
    {
        get
        {
            var game = _host.Rewards.Rules.Game;
            var shown = game.Length > 0 ? game + ", from Twitch" : GameLine;
            return $"Game: {shown}. Modes, scenes, and game decide which rewards can be redeemed.";
        }
    }

    public bool HasNone => _all.Count == 0;
    public bool HasRewards => _all.Count > 0;
    public IReadOnlyList<RedemptionRow> Waiting { get; private set; } = Array.Empty<RedemptionRow>();
    public bool HasWaiting => Waiting.Count > 0;
    public string WaitingTitle => $"Waiting {Waiting.Count}";
    /// <summary>The last 50 redemptions that were done or refunded, newest first.</summary>
    public IReadOnlyList<RedemptionRow> Recent { get; private set; } = Array.Empty<RedemptionRow>();
    public bool HasRecent => Recent.Count > 0;
    public IReadOnlyList<TwitchOwnRow> TwitchOwn { get; private set; } = Array.Empty<TwitchOwnRow>();
    public bool HasTwitchOwn => TwitchOwn.Count > 0;

    public bool TwitchConnected => _host.Rewards.Twitch.Api is not null;
    public string TwitchLine => TwitchConnected
        ? "Twitch connected"
        : "Twitch not connected";

    /// <summary>The last thing a button did, like a sync result.</summary>
    public string Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;

    public string Command { get => _command; set { if (Set(ref _command, value)) Raise(nameof(ChatHelp)); } }
    public string ListCommand { get => _listCommand; set { if (Set(ref _listCommand, value)) Raise(nameof(ChatHelp)); } }
    public string? CommandError { get => _commandError; set { if (Set(ref _commandError, value)) Raise(nameof(HasCommandError)); } }
    public bool HasCommandError => !string.IsNullOrEmpty(_commandError);
    public string ChatHelp =>
        $"Viewers type !{Command.Trim().TrimStart('!')} and a reward's name in any chat Cuetra is connected to, like !{Command.Trim().TrimStart('!')} hydrate. !{ListCommand.Trim().TrimStart('!')} lists the rewards and their prices. Cuetra answers in that chat.";

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Keyed("New reward...", () => Edit(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
        MenuEntry.Do("New category...", () => NewCategory.Execute(null), Glyphs.Category),
        MenuEntry.Do("New folder...", () => NewFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Sync with Twitch", () => Sync.Execute(null), Glyphs.Twitch),
        MenuEntry.Do("Start this stream's counts over", () => ResetCounts.Execute(null), null),
    }.Concat(_ui is null ? Array.Empty<MenuEntry>() : Edits.ListLines(EditsFor("")!, _ui)).ToList();

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;
    internal IShellServices? Ui => _ui;

    /// <summary>
    /// Undo for the reward list. Counts and redemptions are left as they are. A reward that comes
    /// back is added to Twitch again as a new reward, since Twitch deleted the old one.
    /// </summary>
    public EditHistory History => EditHistory.For(_host, "rewards", () => EditHistory.ForItems(
        () => _host.Rewards.Rewards,
        r => r.Id,
        r =>
        {
            if (_host.Rewards.Find(r.Id) is null) r.TwitchId = null;
            var saved = _host.Rewards.Save(r);
            _ = PushQuietlyAsync(saved);
        },
        r => _ = DeleteAsync(r),
        r => { var c = r.Copy(); c.TwitchId = null; return c; }));

    public EditList? EditsFor(string list) => list is "rewards" or "" ? _edits ??= new EditList("reward", "rewards")
    {
        History = History,
        Say = m => Note = m,
        Accepts = new[] { "reward" },
        CopyOf = row => row is RewardRow r ? ("reward", r.Reward) : null,
        PasteAt = (clip, at) =>
        {
            var group = (at as RewardRow)?.Reward.Group;
            var made = new List<Reward>();
            foreach (var r in clip.As<Reward>())
            {
                r.Id = "";
                r.TwitchId = null;
                r.ReplacesTwitchId = null;
                if (at is RewardRow) r.Group = group;
                r.Name = Edits.CopyName(r.Name, n => _host.Rewards.Find(n) is not null);
                if (r.Name.Length > RewardService.TwitchNameLimit) r.Name = r.Name[..RewardService.TwitchNameLimit].TrimEnd();
                try { made.Add(_host.Rewards.Save(r)); }
                catch (RewardException ex) { throw new InvalidOperationException($"Could not paste {r.Name}: {ex.Message}"); }
            }
            foreach (var r in made) _ = PushQuietlyAsync(r);
            return $"Pasted {string.Join(", ", made.Select(r => r.Name))}.";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<RewardRow>().ToList();
            if (doomed.Count == 0) return null;
            var names = string.Join(", ", doomed.Select(r => r.Name));
            var where = doomed.Any(r => r.Reward.TwitchId is not null) ? " It is deleted from Twitch too." : "";
            var c = new ConfirmDialog("Delete reward", $"Delete {names}?{where} Recipes with a Reward redeemed trigger for it stop firing.", "Delete");
            _ui?.ShowDialog(c);
            if (!c.Accepted) return null;
            foreach (var r in doomed) _ = DeleteAsync(r.Reward);
            return $"Deleted {names}.";
        },
        Open = row => { if (row is RewardRow r) Edit(r.Reward); },
        New = () => Edit(null),
    } : null;

    /// <summary>Adds a pasted or restored reward to Twitch, when it has a Channel Points price.</summary>
    async Task PushQuietlyAsync(Reward saved)
    {
        if (!saved.OnTwitch) return;
        if (await _host.Rewards.PushAsync(saved.Id).ConfigureAwait(true) is { } problem) Note = problem;
    }

    void Refresh()
    {
        var service = _host.Rewards;
        var since = service.StreamStarted;
        _groups.ReloadIfChanged();
        _all = service.Rewards.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new RewardRow(this, r, service.CountThisStream(r.Id), service.TwitchProblem(r.Id), service.Price(r.PointsCost ?? 0, r.Currency), _host, service.HoldReason(r))).ToList();
        TagRows = service.TagsInUse().Select(t => new RewardTagRow(this, t, service.TagState(t))).ToList();
        var mode = service.Rules.Mode;
        var scene = service.Rules.Scene;
        ModeChips = service.ModesInUse().Select(m => new RewardNameChip(this, m, mode: true, current: m.Equals(mode, StringComparison.OrdinalIgnoreCase))).ToList();
        SceneChips = service.ScenesInUse().Select(s => new RewardNameChip(this, s, mode: false, current: s.Equals(scene, StringComparison.OrdinalIgnoreCase))).ToList();
        Filters = new[]
        {
            $"All {_all.Count}", $"Twitch {_all.Count(r => r.Reward.OnTwitch)}", $"Cuetra points {_all.Count(r => r.Reward.WithPoints)}",
            $"Paused or off {_all.Count(r => r.Reward.Paused || !r.Reward.Enabled)}",
        };
        var now = DateTimeOffset.UtcNow;
        Waiting = service.Waiting.Select(w => new RedemptionRow(this, w, service.Price(w.Cost, w.Currency), now)).ToList();
        Recent = service.Recent.Where(r => r.Status != RedemptionStatus.Waiting).Take(50)
            .Select(w => new RedemptionRow(this, w, service.Price(w.Cost, w.Currency), now)).ToList();
        TwitchOwn = service.TwitchOwn.Select(t => new TwitchOwnRow(this, t)).ToList();
        foreach (var name in new[] { nameof(Filters), nameof(Rewards), nameof(Rows), nameof(Groups), nameof(Categories), nameof(Folders), nameof(HasNone), nameof(HasRewards), nameof(Waiting), nameof(HasWaiting), nameof(WaitingTitle), nameof(Recent), nameof(HasRecent),
                     nameof(TwitchOwn), nameof(HasTwitchOwn), nameof(TwitchConnected), nameof(TwitchLine), nameof(TagRows), nameof(HasTags), nameof(Mode), nameof(Modes), nameof(ModeChips), nameof(Scene), nameof(Scenes), nameof(SceneChips), nameof(HasScene), nameof(GameLine), nameof(HeldLine), nameof(GameHint) })
            Raise(name);
    }

    internal void Fold(RewardGroupRow group)
    {
        if (group.Key.Length == 0) _groups.NoCategoryCollapsed = !_groups.NoCategoryCollapsed;
        else
        {
            var stored = _groups.Ensure(group.Key);
            stored.Collapsed = !stored.Collapsed;
            if (stored.Collapsed) _folded.Add(group.Key); else _folded.Remove(group.Key);
        }
        try { _groups.Save(); } catch (Exception ex) { Note = ex.Message; }
        Raise(nameof(Rows));
    }

    internal void Fold(RewardFolderRow folder)
    {
        var key = folder.Group + "/" + folder.Name;
        if (!_folded.Remove(key)) _folded.Add(key);
        Raise(nameof(Rows));
    }

    internal void SetTag(RewardTagRow tag)
    {
        var next = tag.State switch { "auto" => "off", "off" => "on", _ => "auto" };
        _ = SetTagAsync(tag.Name, next);
    }

    internal void SetTagState(RewardTagRow tag, string state)
    {
        if (string.Equals(tag.State, state, StringComparison.OrdinalIgnoreCase)) return;
        _ = SetTagAsync(tag.Name, state);
    }

    async Task SetTagAsync(string tag, string state)
    {
        try { await _host.Rewards.SetTagAsync(tag, state).ConfigureAwait(true); Note = $"{tag}: {state}."; }
        catch (RewardException ex) { Note = ex.Message; }
    }

    void AddTag()
    {
        if (NewTagText.Trim().Length > 0) { AddTypedTag(); return; }
        if (_ui is null) return;
        var dialog = new PromptDialog("New tag", "Tag name", "", "Add", t => string.IsNullOrWhiteSpace(t) ? "Give the tag a name." : t.Trim().Length > 40 ? "A tag name can be 40 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        try { _host.Rewards.AddTag(dialog.Text); Note = $"Added the tag {dialog.Text.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddTypedTag()
    {
        var name = NewTagText.Trim();
        if (name.Length == 0) { Note = "Type a tag name, then press Enter."; return; }
        try { _host.Rewards.AddTag(name); Note = $"Added the tag {name}."; NewTagText = ""; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void RenameTag(RewardTagRow tag)
    {
        if (_ui is null) return;
        var dialog = new PromptDialog($"Rename {tag.Name}", "Tag name", tag.Name, "Rename", t => string.IsNullOrWhiteSpace(t) ? "Give the tag a name." : t.Trim().Length > 40 ? "A tag name can be 40 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        _ = RenameTagAsync(tag.Name, dialog.Text);
    }

    async Task RenameTagAsync(string from, string to)
    {
        try { await _host.Rewards.RenameTagAsync(from, to).ConfigureAwait(true); Note = $"Renamed {from} to {to.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void RemoveTag(RewardTagRow tag)
    {
        if (_ui is null) return;
        var c = new ConfirmDialog("Remove tag", $"Remove the tag {tag.Name}? Rewards that still use it have to be changed first.", "Remove");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        try { _host.Rewards.RemoveTag(tag.Name); Note = $"Removed the tag {tag.Name}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    async Task SetModeAsync(string? mode = null)
    {
        try { await _host.Rewards.SetModeAsync(mode ?? Mode).ConfigureAwait(true); }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    async Task SetSceneAsync(string scene)
    {
        try { await _host.Rewards.SetSceneAsync(scene).ConfigureAwait(true); }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddMode()
    {
        if (NewModeText.Trim().Length > 0) { AddTypedMode(); return; }
        if (_ui is null) return;
        var dialog = new PromptDialog("New mode", "Mode name", "", "Add", t => string.IsNullOrWhiteSpace(t) ? "Give the mode a name." : t.Trim().Length > 80 ? "A mode name can be 80 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        try { _host.Rewards.AddMode(dialog.Text); Note = $"Added the mode {dialog.Text.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddTypedMode()
    {
        var name = NewModeText.Trim();
        if (name.Length == 0) { Note = "Type a mode name, then press Enter."; return; }
        try { _host.Rewards.AddMode(name); Note = $"Added the mode {name}."; NewModeText = ""; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void PickMode(RewardNameChip chip) => _ = SetModeAsync(chip.Text);

    internal void RenameMode(RewardNameChip chip)
    {
        if (_ui is null) return;
        var dialog = new PromptDialog($"Rename {chip.Text}", "Mode name", chip.Text, "Rename", t => string.IsNullOrWhiteSpace(t) ? "Give the mode a name." : t.Trim().Length > 80 ? "A mode name can be 80 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        _ = RenameModeAsync(chip.Text, dialog.Text);
    }

    async Task RenameModeAsync(string from, string to)
    {
        try { await _host.Rewards.RenameModeAsync(from, to).ConfigureAwait(true); Note = $"Renamed {from} to {to.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void RemoveMode(RewardNameChip chip) => _ = RemoveModeAsync(chip.Text);

    async Task RemoveModeAsync(string name)
    {
        try { await _host.Rewards.RemoveModeAsync(name).ConfigureAwait(true); Note = $"Removed the mode {name}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddScene()
    {
        if (NewSceneText.Trim().Length > 0) { AddTypedScene(); return; }
        if (_ui is null) return;
        var dialog = new PromptDialog("New scene", "Scene name", "", "Add", t => string.IsNullOrWhiteSpace(t) ? "Give the scene a name." : t.Trim().Length > 80 ? "A scene name can be 80 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        try { _host.Rewards.AddScene(dialog.Text); Note = $"Added the scene {dialog.Text.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddTypedScene()
    {
        var name = NewSceneText.Trim();
        if (name.Length == 0) { Note = "Type a scene name, then press Enter."; return; }
        try { _host.Rewards.AddScene(name); Note = $"Added the scene {name}."; NewSceneText = ""; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void PickScene(RewardNameChip chip) => _ = SetSceneAsync(chip.Current ? "" : chip.Text);

    internal void RenameScene(RewardNameChip chip)
    {
        if (_ui is null) return;
        var dialog = new PromptDialog($"Rename {chip.Text}", "Scene name", chip.Text, "Rename", t => string.IsNullOrWhiteSpace(t) ? "Give the scene a name." : t.Trim().Length > 80 ? "A scene name can be 80 characters." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        _ = RenameSceneAsync(chip.Text, dialog.Text);
    }

    async Task RenameSceneAsync(string from, string to)
    {
        try { await _host.Rewards.RenameSceneAsync(from, to).ConfigureAwait(true); Note = $"Renamed {from} to {to.Trim()}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void RemoveScene(RewardNameChip chip) => _ = RemoveSceneAsync(chip.Text);

    async Task RemoveSceneAsync(string name)
    {
        try { await _host.Rewards.RemoveSceneAsync(name).ConfigureAwait(true); Note = $"Removed the scene {name}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Refresh();
    }

    void AddFolderFromPage()
    {
        if (_ui is null) return;
        var category = "";
        if (Categories.Count == 1) category = Categories[0];
        else if (Categories.Count > 1)
        {
            var pick = new PromptDialog("New folder", "Category", Categories[0], "Next", t => string.IsNullOrWhiteSpace(t) ? "Name the category this folder sits in." : null);
            _ui.ShowDialog(pick);
            if (!pick.Accepted || string.IsNullOrWhiteSpace(pick.Text)) return;
            category = pick.Text.Trim();
        }
        AddFolder(category);
    }

    void AddCategory()
    {
        if (_ui is null) return;
        var dialog = new PromptDialog("New category", "Category name", "", "Add", t => string.IsNullOrWhiteSpace(t) ? "Give the category a name." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        _groups.Ensure(dialog.Text.Trim());
        try { _groups.Save(); Note = $"Added the category {dialog.Text.Trim()}."; }
        catch (Exception ex) { Note = ex.Message; }
        Refresh();
    }

    internal void AddFolder(string category)
    {
        if (_ui is null) return;
        var dialog = new PromptDialog("New folder", "Folder name", "", "Add", t => string.IsNullOrWhiteSpace(t) ? "Give the folder a name." : null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || string.IsNullOrWhiteSpace(dialog.Text)) return;
        if (category.Length == 0) category = "No category";
        _groups.EnsureFolder(category == "No category" ? "" : category, dialog.Text.Trim());
        try { _groups.Save(); Note = $"Added the folder {dialog.Text.Trim()}."; }
        catch (Exception ex) { Note = ex.Message; }
        Refresh();
    }

    /// <summary>Turns on, turns off, pauses or resumes every reward in a group, like the Change reward group step.</summary>
    internal void SetGroup(string group, string change)
    {
        var problems = new List<string>();
        var changed = 0;
        foreach (var r in _host.Rewards.Rewards.Where(r => string.Equals(r.ListCategory, group, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Group?.Trim() ?? "", group, StringComparison.OrdinalIgnoreCase)))
        {
            var copy = r.Copy();
            Switch(copy, change);
            if (copy.Enabled == r.Enabled && copy.Paused == r.Paused) continue;
            try { _ = PushQuietAsync(_host.Rewards.Save(copy)); changed++; }
            catch (RewardException ex) { problems.Add($"{r.Name}: {ex.Message}"); }
        }
        var name = group.Length == 0 ? "No category" : group;
        Note = problems.Count > 0 ? string.Join(" ", problems) : changed == 0 ? $"Nothing in {name} needed that." : $"{name}: {changed} reward{(changed == 1 ? "" : "s")} {Switch(new Reward(), change)}.";
    }

    static string Switch(Reward r, string change)
    {
        switch (change)
        {
            case "turn on": r.Enabled = true; return "turned on";
            case "turn off": r.Enabled = false; return "turned off";
            case "pause": r.Paused = true; return "paused";
            default: r.Paused = false; return "resumed";
        }
    }

    async Task PushQuietAsync(Reward saved)
    {
        if (!saved.OnTwitch && saved.TwitchId is null) return;
        if (await _host.Rewards.PushAsync(saved.Id).ConfigureAwait(true) is { } problem) Note = problem;
    }

    internal void Edit(Reward? reward, string? group = null)
    {
        if (_ui is null) return;
        var dialog = new RewardEditorDialog(_host, reward, _ui, Groups, Categories, Folders) { Group = reward?.Group ?? group ?? "", Category = reward?.Category ?? reward?.Group ?? group ?? "" };
        _ui.ShowDialog(dialog);
        if (dialog.Saved is not { } saved) return;
        _ = PushAsync(saved);
    }

    internal async Task PushAsync(Reward saved)
    {
        if (!saved.OnTwitch && saved.TwitchId is null) { Note = $"Saved {saved.Name}."; return; }
        Note = TwitchConnected ? $"Saved {saved.Name}. Updating Twitch..." : "";
        var problem = await _host.Rewards.PushAsync(saved.Id).ConfigureAwait(true);
        Note = problem ?? $"Saved {saved.Name}, and Twitch is up to date.";
    }

    async Task SyncAsync()
    {
        Note = "Syncing with Twitch...";
        Note = await _host.Rewards.SyncTwitchAsync().ConfigureAwait(true);
    }

    internal void ResetOne(RewardRow row)
    {
        try { _host.Rewards.ResetCounts(row.Reward.Id); Note = $"{row.Name}: its counts start over."; }
        catch (RewardException ex) { Note = ex.Message; }
    }

    async Task DoneAllAsync()
    {
        var problems = 0;
        foreach (var w in _host.Rewards.Waiting)
        {
            try { await _host.Rewards.DoneAsync(w.Id).ConfigureAwait(true); }
            catch (RewardException ex) { problems++; Note = ex.Message; }
        }
        if (problems == 0) Note = "Everything in the queue is done.";
    }

    internal async Task SettleAsync(RedemptionRow row, bool done)
    {
        try { await (done ? _host.Rewards.DoneAsync(row.Redemption.Id) : _host.Rewards.RefundAsync(row.Redemption.Id)).ConfigureAwait(true); }
        catch (RewardException ex) { row.Note = ex.Message; }
    }

    /// <summary>Icon and color for one reward, from its right-click menu. The color goes to Twitch too.</summary>
    internal void EditLook(RewardRow row)
    {
        if (_ui is null) return;
        var dialog = new LookDialog($"Icon and color: {row.Name}", row.Name, row.Reward.Icon, row.Reward.Color, Glyphs.ForIcon("star"), _host.Icons, _host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var r = row.Reward.Copy();
        (r.Icon, r.Color) = dialog.Result;
        try { _ = PushAsync(_host.Rewards.Save(r)); }
        catch (RewardException ex) { Note = ex.Message; }
    }

    internal void Toggle(RewardRow row, bool pause) => Set(row, pause, pause ? !row.Reward.Paused : !row.Reward.Enabled);

    /// <summary>The On and Paused switches on a row.</summary>
    internal void Set(RewardRow row, bool pause, bool value)
    {
        var r = row.Reward.Copy();
        if (pause) { if (r.Paused == value) return; r.Paused = value; }
        else { if (r.Enabled == value) return; r.Enabled = value; }
        try { _ = PushAsync(_host.Rewards.Save(r)); }
        catch (RewardException ex) { Note = ex.Message; }
    }

    internal void Delete(RewardRow row)
    {
        if (_ui is null) return;
        var where = row.Reward.TwitchId is not null ? " It is deleted from Twitch too." : "";
        var c = new ConfirmDialog("Delete reward", $"Delete {row.Name}?{where} Recipes with a Reward redeemed trigger for it stop firing.", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _ = DeleteAsync(row.Reward);
    }

    async Task DeleteAsync(Reward r) => Note = await _host.Rewards.DeleteAsync(r.Id).ConfigureAwait(true) ?? $"Deleted {r.Name}.";

    internal void TakeOver(TwitchOwnRow row)
    {
        try
        {
            var saved = _host.Rewards.TakeOver(row.Info.Id);
            Note = $"Took over {saved.Name}. Delete the old one on Twitch's own page, then press Sync with Twitch.";
            Edit(saved);
        }
        catch (RewardException ex) { Note = ex.Message; }
    }

    internal void NewRecipe(string reward)
    {
        if (Catalog.Triggers.FirstOrDefault(t => t.Type == RewardService.RedeemedType) is { } info)
            NewRecipeFor?.Invoke(info, t => t.Reward = reward);
    }

    void SaveChatCommands()
    {
        try
        {
            _host.Rewards.SetCommands(Command, ListCommand);
            Command = _host.Rewards.Command;
            ListCommand = _host.Rewards.ListCommand;
            CommandError = null;
            Note = $"Saved: viewers redeem with !{Command} and see the list with !{ListCommand}.";
        }
        catch (RewardException ex) { CommandError = ex.Message; }
    }
}

public sealed class RewardRow : ObservableObject, IHasMenu
{
    readonly RewardsPage _page;

    internal RewardRow(RewardsPage page, Reward reward, int count, string? problem, string pointsPrice, ShowHost host, string? hold = null)
    {
        _page = page;
        Reward = reward;
        Count = count;
        Problem = problem;
        Hold = hold;
        PointsText = reward.WithPoints ? pointsPrice : null;
        IconImage = IconImage.Resolve(reward.Icon ?? "star", host.Icons);
        Edit = new RelayCommand(() => _page.Edit(Reward));
        Kept = reward.KeepCount ? host.Rewards.Counts(reward.Id).Count : null;
    }

    /// <summary>The On switch on the row.</summary>
    public bool IsOn { get => Reward.Enabled; set => _page.Set(this, pause: false, value); }
    /// <summary>The Paused switch on the row.</summary>
    public bool IsPaused { get => Reward.Paused; set => _page.Set(this, pause: true, value); }
    public bool IsOff => !Reward.Enabled;

    /// <summary>Cooldown and limits in a few words, like "5 min · 1 each".</summary>
    public string LimitsText
    {
        get
        {
            var parts = new List<string>();
            if (Reward.CooldownSeconds > 0) parts.Add(Duration(Reward.CooldownSeconds));
            if (Reward.MaxPerStream > 0) parts.Add($"{Reward.MaxPerStream} a stream");
            if (Reward.MaxPerViewer > 0) parts.Add($"{Reward.MaxPerViewer} each");
            return parts.Count == 0 ? "None" : string.Join(" · ", parts);
        }
    }
    public string LimitsTip => $"Cooldown: {(Reward.CooldownSeconds > 0 ? Duration(Reward.CooldownSeconds) : "none")}. Max per stream: {(Reward.MaxPerStream > 0 ? Reward.MaxPerStream : "no limit")}. Max per viewer per stream: {(Reward.MaxPerViewer > 0 ? Reward.MaxPerViewer : "no limit")}.";

    static string Duration(int s) => s < 60 ? $"{s} s" : s < 3600 ? $"{s / 60} min{(s % 60 > 0 ? $" {s % 60} s" : "")}" : s < 86400 ? $"{s / 3600} h{(s % 3600 / 60 > 0 ? $" {s % 3600 / 60} min" : "")}" : $"{s / 86400} d";

    /// <summary>The count kept between streams, when the reward keeps one.</summary>
    public long? Kept { get; }
    public string RedeemedText => Kept is { } k ? $"{Count} ({k:N0})" : Count.ToString();
    public string RedeemedTip => Kept is { } k ? $"{Count} this stream, {k:N0} in all (kept between streams)" : $"{Count} this stream";

    public Reward Reward { get; }
    public string Name => Reward.Name;
    public string? Color => Reward.Color;
    public IconImage IconImage { get; }
    public string? TwitchText => Reward.OnTwitch ? $"Twitch {Reward.TwitchCost:N0}" : null;
    public bool HasTwitch => Reward.OnTwitch;
    public string? PointsText { get; }
    public bool HasPoints => PointsText is not null;
    public bool AsksForText => Reward.AsksForText;
    public int Count { get; }
    public string CountText => Count == 0 ? "" : $"{Count} this stream";
    public string? State => !Reward.Enabled ? "Off" : Reward.Paused ? "Paused" : null;
    public bool HasState => State is not null;
    public string? Problem { get; }
    public bool HasProblem => !string.IsNullOrEmpty(Problem);
    public string? Hold { get; }
    public bool HasHold => !string.IsNullOrEmpty(Hold);
    /// <summary>Taken over from Twitch and waiting for the old one to be deleted there: a next step, not an error.</summary>
    public bool WaitingOnTwitch => Reward.ReplacesTwitchId is not null;
    public string? Prompt => Reward.Prompt;
    public bool HasPrompt => !string.IsNullOrEmpty(Reward.Prompt);
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Keyed("Edit...", () => _page.Edit(Reward), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
        MenuEntry.Look(IconImage, Color, () => _page.EditLook(this)),
        MenuEntry.Do("Start its counts over", () => _page.ResetOne(this), null),
        MenuEntry.Do(Reward.Paused ? "Resume" : "Pause", () => _page.Toggle(this, pause: true), null),
        MenuEntry.Do(Reward.Enabled ? "Turn off" : "Turn on", () => _page.Toggle(this, pause: false), null),
        MenuEntry.Do("New recipe for this reward...", () => _page.NewRecipe(Reward.Id), Glyphs.Add),
        MenuEntry.Separator,
    }.Concat(_page.Ui is { } ui ? Edits.Lines(_page.EditsFor("rewards")!, this, ui) : new[] { MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete) }).ToList();
}

    /// <summary>A category bar in the rewards list: click to fold, switches for every reward in it.</summary>
public sealed class RewardGroupRow : IHasMenu
{
    readonly RewardsPage _page;

    internal RewardGroupRow(RewardsPage page, string key, int count, int live, bool folded)
    {
        _page = page;
        Key = key;
        IsFolded = folded;
        CountText = count == 1 ? "1 reward" : $"{count} rewards";
        LiveText = live == count ? "all on" : live == 0 ? "all off or paused" : $"{live} on";
        Toggle = new RelayCommand(() => _page.Fold(this));
    }

    /// <summary>The group name, or empty for No group.</summary>
    public string Key { get; }
    public string Name => Key.Length == 0 ? "No category" : Key;
    public bool IsFolded { get; }
    public string CountText { get; }
    public string LiveText { get; }
    public RelayCommand Toggle { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("New reward in this category...", () => _page.Edit(null, Key), Glyphs.Add),
        MenuEntry.Do("New folder here...", () => _page.AddFolder(Key), Glyphs.Folder),
        MenuEntry.Separator,
        MenuEntry.Do("Turn all on", () => _page.SetGroup(Key, "turn on"), null),
        MenuEntry.Do("Turn all off", () => _page.SetGroup(Key, "turn off"), null),
        MenuEntry.Do("Pause all", () => _page.SetGroup(Key, "pause"), null),
        MenuEntry.Do("Resume all", () => _page.SetGroup(Key, "resume"), null),
    };
}

/// <summary>A folder line inside a reward category.</summary>
public sealed class RewardFolderRow : IHasMenu
{
    readonly RewardsPage _page;

    internal RewardFolderRow(RewardsPage page, string group, string name, int count, bool folded)
    {
        _page = page;
        Group = group;
        Name = name;
        IsFolded = folded;
        CountText = count == 1 ? "1 reward" : $"{count} rewards";
        Toggle = new RelayCommand(() => _page.Fold(this));
    }

    public string Group { get; }
    public string Name { get; }
    public bool IsFolded { get; }
    public string CountText { get; }
    public RelayCommand Toggle { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("New reward in this folder...", () => _page.Edit(null, Group), Glyphs.Add),
    };
}

/// <summary>A mode or scene on Rewards > Modes. Use this mode or scene picks it. Rename and Remove change the name.</summary>
public sealed class RewardNameChip : IHasMenu
{
    readonly RewardsPage _page;
    readonly bool _mode;

    internal RewardNameChip(RewardsPage page, string text, bool mode, bool current)
    {
        _page = page;
        _mode = mode;
        Text = text;
        Current = current;
        Pick = new RelayCommand(() => { if (_mode) _page.PickMode(this); else _page.PickScene(this); });
        Rename = new RelayCommand(() => { if (_mode) _page.RenameMode(this); else _page.RenameScene(this); });
        Remove = new RelayCommand(() => { if (_mode) _page.RemoveMode(this); else _page.RemoveScene(this); });
    }

    public string Text { get; }
    public bool Current { get; }
    public string UseLabel => _mode ? "Use this mode" : "Use this scene";
    public RelayCommand Pick { get; }
    public RelayCommand Rename { get; }
    public RelayCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do(UseLabel, () => Pick.Execute(null), null),
        MenuEntry.Do("Rename...", () => Rename.Execute(null), Glyphs.Edit),
        MenuEntry.Do("Remove", () => Remove.Execute(null), Glyphs.Delete),
    };
}

/// <summary>One tag on Rewards > Tags: Auto, Off or On, then rename or remove.</summary>
public sealed class RewardTagRow : IHasMenu
{
    readonly RewardsPage _page;

    internal RewardTagRow(RewardsPage page, string name, string state)
    {
        _page = page;
        Name = name;
        State = state;
        Toggle = new RelayCommand(() => _page.SetTag(this));
        SetAuto = new RelayCommand(() => _page.SetTagState(this, "auto"));
        SetOff = new RelayCommand(() => _page.SetTagState(this, "off"));
        SetOn = new RelayCommand(() => _page.SetTagState(this, "on"));
        Rename = new RelayCommand(() => _page.RenameTag(this));
        Remove = new RelayCommand(() => _page.RemoveTag(this));
    }

    public string Name { get; }
    public string State { get; }
    public string Label => State switch { "on" => $"{Name} on", "off" => $"{Name} off", _ => Name };
    public bool IsAuto => State == "auto";
    public bool IsOff => State == "off";
    public bool IsOn => State == "on";
    public RelayCommand Toggle { get; }
    public RelayCommand SetAuto { get; }
    public RelayCommand SetOff { get; }
    public RelayCommand SetOn { get; }
    public RelayCommand Rename { get; }
    public RelayCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Rename...", () => Rename.Execute(null), Glyphs.Edit),
        MenuEntry.Do("Remove", () => Remove.Execute(null), Glyphs.Delete),
    };
}

/// <summary>Rewards > Redemptions: the queue waiting to be done or refunded, then what happened lately.</summary>
public sealed class RedemptionsPage : PageViewModel, IPageMenu
{
    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("Mark all done", () => DoneAll.Execute(null), null) };

    public RedemptionsPage(RewardsPage rewards)
    {
        Rewards = rewards;
        rewards.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RewardsPage.Waiting) or nameof(RewardsPage.Recent) or nameof(RewardsPage.Note)) Raise(e.PropertyName);
            if (e.PropertyName == nameof(RewardsPage.Waiting)) { Raise(nameof(HasWaiting)); Raise(nameof(WaitingTitle)); Raise(nameof(HasNothing)); }
            if (e.PropertyName == nameof(RewardsPage.Recent)) { Raise(nameof(HasRecent)); Raise(nameof(HasNothing)); }
        };
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Redemptions";
    public override string? Subtitle => "Mark each one done when it happened, or refund it.";
    public IReadOnlyList<RedemptionRow> Waiting => Rewards.Waiting;
    public bool HasWaiting => Rewards.HasWaiting;
    public string WaitingTitle => Rewards.WaitingTitle;
    public IReadOnlyList<RedemptionRow> Recent => Rewards.Recent;
    public bool HasRecent => Rewards.HasRecent;
    public bool HasNothing => !HasWaiting && !HasRecent;
    public AsyncCommand DoneAll => Rewards.DoneAll;
    public string Note => Rewards.Note;
}

/// <summary>Rewards > Redeem in chat: the commands viewers use to redeem with Cuetra points, and the per-stream counts.</summary>
public sealed class RewardChatPage : PageViewModel, IPageMenu
{
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Save the commands", () => Rewards.SaveCommands.Execute(null), Glyphs.Save),
        MenuEntry.Do("Start this stream's counts over", () => Rewards.ResetCounts.Execute(null), null),
    };

    public RewardChatPage(RewardsPage rewards)
    {
        Rewards = rewards;
    }

    public RewardsPage Rewards { get; }
    public override string Title => "Redeem in chat";
    public override string? Subtitle => "Viewers on any platform redeem with your Cuetra points by typing a command.";
}

public sealed class RedemptionRow : ObservableObject
{
    readonly RewardsPage _page;
    string _note = "";

    internal RedemptionRow(RewardsPage page, Redemption r, string price, DateTimeOffset now)
    {
        _page = page;
        Redemption = r;
        var ago = now - r.At;
        var when = ago.TotalMinutes < 1 ? "now" : ago.TotalHours < 1 ? $"{ago.TotalMinutes:0} min ago" : ago.TotalDays < 1 ? $"{ago.TotalHours:0} h ago" : r.At.LocalDateTime.ToString("d MMM HH:mm");
        var where = r.Source == Redemption.FromTwitch ? "Twitch Channel Points" : $"{Platform(r.Platform)} chat";
        Detail = string.Join(" · ", new[] { r.Input is { Length: > 0 } i ? $"\"{i}\"" : null, where, price, when }.OfType<string>());
        Done = new AsyncCommand(_ => _page.SettleAsync(this, done: true), ex => Note = ex.Message);
        Refund = new AsyncCommand(_ => _page.SettleAsync(this, done: false), ex => Note = ex.Message);
    }

    static string Platform(string p) => p switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => p };

    public Redemption Redemption { get; }
    public string Title => $"{Redemption.Name}: {Redemption.RewardName}";
    public string Detail { get; }
    public bool FromTwitch => Redemption.Source == Redemption.FromTwitch;
    public bool IsWaiting => Redemption.Status == RedemptionStatus.Waiting;
    public bool IsRefunded => Redemption.Status == RedemptionStatus.Refunded;
    public string StatusText => Redemption.Status switch { RedemptionStatus.Done => "Done", RedemptionStatus.Refunded => "Refunded", _ => "Waiting" };
    public AsyncCommand Done { get; }
    public AsyncCommand Refund { get; }
    public string Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;
}

public sealed class TwitchOwnRow : IHasMenu
{
    readonly RewardsPage _page;

    internal TwitchOwnRow(RewardsPage page, TwitchRewardInfo info)
    {
        _page = page;
        Info = info;
        NewRecipe = new RelayCommand(() => _page.NewRecipe(Info.Title));
        TakeOver = new RelayCommand(() => _page.TakeOver(this));
    }

    public TwitchRewardInfo Info { get; }
    public string Name => Info.Title;
    public string Detail => $"Twitch {Info.Cost:N0} · made on Twitch's own page, so Cuetra can react to it but not change it. Take over makes it a Cuetra reward, with Cuetra points too if you like.";
    public RelayCommand NewRecipe { get; }
    public RelayCommand TakeOver { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Take over...", () => _page.TakeOver(this), Glyphs.Edit),
        MenuEntry.Do("New recipe for this reward...", () => _page.NewRecipe(Info.Title), Glyphs.Add),
    };
}

/// <summary>Adds or changes a reward: where it can be redeemed and for how much, its limits, and its look.</summary>
public sealed class RewardEditorDialog : IconColorDialog
{
    readonly ShowHost _host;
    readonly Reward _original;
    readonly bool _isNew;
    string _name, _prompt, _twitchCost, _pointsCost, _cooldown, _maxStream, _maxViewer, _group = "", _category = "", _folder = "";
    string _tags = "", _tagsOff = "", _games = "", _gamesOff = "", _scenes = "", _scenesOff = "", _modes = "", _modesOff = "", _blocks = "";
    bool _enabled, _paused, _onTwitch, _withPoints, _asksForText, _skipQueue, _keepCount, _keepViewerCounts, _showLook;
    int _currency;
    bool _pickerSync;

    public RewardEditorDialog(ShowHost host, Reward? reward, IShellServices ui, IReadOnlyList<string>? groups = null, IReadOnlyList<string>? categories = null, IReadOnlyList<string>? folders = null)
        : base(reward?.Icon ?? "star", reward?.Color, host.Icons, host.Iconify, ui)
    {
        Groups = groups ?? host.Rewards.Rewards.Select(r => r.Group?.Trim() ?? "").Where(g => g.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();
        Categories = categories ?? Groups;
        Folders = folders ?? Array.Empty<string>();
        _host = host;
        _isNew = reward is null;
        _original = reward?.Copy() ?? new Reward();
        var r = _original;
        _name = r.Name;
        _prompt = r.Prompt ?? "";
        _enabled = r.Enabled;
        _paused = r.Paused;
        _group = r.Group ?? "";
        _category = r.Category ?? "";
        _folder = r.Folder ?? "";
        _tags = string.Join(", ", r.Tags);
        _tagsOff = string.Join(", ", r.TagsOff);
        _games = string.Join(", ", r.Games);
        _gamesOff = string.Join(", ", r.GamesOff);
        _scenes = string.Join(", ", r.Scenes);
        _scenesOff = string.Join(", ", r.ScenesOff);
        _modes = string.Join(", ", r.Modes);
        _modesOff = string.Join(", ", r.ModesOff);
        _blocks = string.Join(", ", r.Blocks);
        _keepCount = r.KeepCount;
        _keepViewerCounts = r.KeepViewerCounts;
        _showLook = _isNew;
        _onTwitch = _isNew ? host.Rewards.Twitch.Api is not null : r.OnTwitch;
        _withPoints = _isNew || r.WithPoints;
        _twitchCost = (r.TwitchCost ?? 500).ToString();
        _pointsCost = (r.PointsCost ?? 250).ToString();
        Currencies = host.Points.Currencies.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        CurrencyNames = Currencies.Select(c => c.PluralName.Length > 0 ? c.PluralName : c.Name).ToList();
        _currency = Math.Max(0, Currencies.ToList().FindIndex(c => c.Id.Equals(r.Currency, StringComparison.OrdinalIgnoreCase)));
        _asksForText = r.AsksForText;
        _skipQueue = r.SkipQueue;
        _cooldown = r.CooldownSeconds.ToString();
        _maxStream = r.MaxPerStream.ToString();
        _maxViewer = r.MaxPerViewer.ToString();
        var games = host.Rewards.Rewards.SelectMany(x => x.Games.Concat(x.GamesOff))
            .Concat(new[] { host.Rewards.Rules.Game })
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var others = host.Rewards.Rewards.Select(x => x.Name).Where(n => !string.Equals(n, r.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        TagPicker = MakePicker(host.Rewards.TagsInUse(), r.Tags, false, v => Tags = v);
        TagsOffPicker = MakePicker(host.Rewards.TagsInUse(), r.TagsOff, false, v => TagsOff = v);
        ModePicker = MakePicker(host.Rewards.ModesInUse(), r.Modes, false, v => Modes = v);
        ModesOffPicker = MakePicker(host.Rewards.ModesInUse(), r.ModesOff, false, v => ModesOff = v);
        ScenePicker = MakePicker(host.Rewards.ScenesInUse(), r.Scenes, false, v => Scenes = v);
        ScenesOffPicker = MakePicker(host.Rewards.ScenesInUse(), r.ScenesOff, false, v => ScenesOff = v);
        GamePicker = MakePicker(games, r.Games, true, v => Games = v);
        GamesOffPicker = MakePicker(games, r.GamesOff, true, v => GamesOff = v);
        BlocksPicker = MakePicker(others, r.Blocks, false, v => Blocks = v);
        LoadIcons();
    }

    RewardNamePicker MakePicker(IEnumerable<string> known, IEnumerable<string> picked, bool allowNew, Action<string> set)
    {
        var picker = new RewardNamePicker(known, picked, allowNew);
        picker.Changed += () =>
        {
            if (_pickerSync) return;
            _pickerSync = true;
            set(picker.Joined);
            _pickerSync = false;
        };
        return picker;
    }

    public override string Title => _isNew ? "New reward" : "Edit reward";
    public override string OkText => _isNew ? "Add reward" : "Save";
    public override double Width => 680;

    /// <summary>The reward as saved, once Save worked.</summary>
    public Reward? Saved { get; private set; }

    public string Name { get => _name; set { if (Set(ref _name, value)) { Raise(nameof(ChatExample)); Raise(nameof(NameCount)); Raise(nameof(NameTooLong)); Raise(nameof(PreviewName)); } } }
    public override string PreviewName => _name.Trim().Length == 0 ? "New reward" : _name.Trim();
    /// <summary>A reward on Twitch always shows an icon, so Clear puts the star back.</summary>
    protected override bool AllowNoIcon => false;
    protected override string FallbackIcon => "star";
    public string Prompt { get => _prompt; set { if (Set(ref _prompt, value)) { Raise(nameof(PromptCount)); Raise(nameof(PromptTooLong)); } } }
    /// <summary>Like 22/45: Twitch's limit on a reward name.</summary>
    public string NameCount => $"{_name.Trim().Length}/{RewardService.TwitchNameLimit}";
    public bool NameTooLong => _onTwitch && _name.Trim().Length > RewardService.TwitchNameLimit;
    public string PromptCount => $"{_prompt.Length}/{RewardService.TwitchPromptLimit}";
    public bool PromptTooLong => _onTwitch && _prompt.Length > RewardService.TwitchPromptLimit;
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool Paused { get => _paused; set => Set(ref _paused, value); }
    /// <summary>The group it sits in on the Rewards page. Type a new name to start a group.</summary>
    public string Group { get => _group; set => Set(ref _group, value ?? ""); }
    public IReadOnlyList<string> Groups { get; }
    public string Category { get => _category; set => Set(ref _category, value ?? ""); }
    public IReadOnlyList<string> Categories { get; }
    public string Folder { get => _folder; set => Set(ref _folder, value ?? ""); }
    public IReadOnlyList<string> Folders { get; }
    public string Tags { get => _tags; set => SetRule(ref _tags, value, TagPicker); }
    public string TagsOff { get => _tagsOff; set => SetRule(ref _tagsOff, value, TagsOffPicker); }
    public string Games { get => _games; set => SetRule(ref _games, value, GamePicker); }
    public string GamesOff { get => _gamesOff; set => SetRule(ref _gamesOff, value, GamesOffPicker); }
    public string Scenes { get => _scenes; set => SetRule(ref _scenes, value, ScenePicker); }
    public string ScenesOff { get => _scenesOff; set => SetRule(ref _scenesOff, value, ScenesOffPicker); }
    public string Modes { get => _modes; set => SetRule(ref _modes, value, ModePicker); }
    public string ModesOff { get => _modesOff; set => SetRule(ref _modesOff, value, ModesOffPicker); }
    public string Blocks { get => _blocks; set => SetRule(ref _blocks, value, BlocksPicker); }
    public RewardNamePicker TagPicker { get; }
    public RewardNamePicker TagsOffPicker { get; }
    public RewardNamePicker ModePicker { get; }
    public RewardNamePicker ModesOffPicker { get; }
    public RewardNamePicker ScenePicker { get; }
    public RewardNamePicker ScenesOffPicker { get; }
    public RewardNamePicker GamePicker { get; }
    public RewardNamePicker GamesOffPicker { get; }
    public RewardNamePicker BlocksPicker { get; }

    void SetRule(ref string field, string? value, RewardNamePicker picker)
    {
        if (!Set(ref field, value ?? "")) return;
        if (_pickerSync || picker is null) return;
        _pickerSync = true;
        picker.Replace(Split(field));
        _pickerSync = false;
    }
    public bool KeepCount { get => _keepCount; set => Set(ref _keepCount, value); }
    public bool KeepViewerCounts { get => _keepViewerCounts; set => Set(ref _keepViewerCounts, value); }
    /// <summary>The Icon and color section is open. New rewards start with it open.</summary>
    public bool ShowLook { get => _showLook; set => Set(ref _showLook, value); }
    public RelayCommand ToggleLook => _toggleLook ??= new RelayCommand(() => ShowLook = !ShowLook);
    RelayCommand? _toggleLook;
    public bool OnTwitch { get => _onTwitch; set { if (Set(ref _onTwitch, value)) { Raise(nameof(NameTooLong)); Raise(nameof(PromptTooLong)); } } }
    public bool WithPoints { get => _withPoints; set { if (Set(ref _withPoints, value)) Raise(nameof(ChatExample)); } }
    public string TwitchCost { get => _twitchCost; set => Set(ref _twitchCost, value); }
    public string PointsCost { get => _pointsCost; set => Set(ref _pointsCost, value); }
    public IReadOnlyList<Cuetra.Core.Points.Currency> Currencies { get; }
    public IReadOnlyList<string> CurrencyNames { get; }
    public bool HasCurrencies => Currencies.Count > 0;
    public int CurrencyIndex { get => _currency; set => Set(ref _currency, value); }
    public bool AsksForText { get => _asksForText; set { if (Set(ref _asksForText, value)) Raise(nameof(ChatExample)); } }
    public bool SkipQueue { get => _skipQueue; set => Set(ref _skipQueue, value); }
    public string Cooldown { get => _cooldown; set => Set(ref _cooldown, value); }
    public string MaxPerStream { get => _maxStream; set => Set(ref _maxStream, value); }
    public string MaxPerViewer { get => _maxViewer; set => Set(ref _maxViewer, value); }

    public string TwitchHint => _host.Rewards.Twitch.Api is not null
        ? "Cuetra makes it on your Twitch channel and keeps it up to date. Twitch needs Affiliate or Partner."
        : "Saved now, and added to Twitch when you sign in as the streamer on Connections > Twitch. Twitch needs Affiliate or Partner.";

    public string ChatExample
    {
        get
        {
            var name = _name.Trim().Length > 0 ? _name.Trim() : "name";
            return $"Viewers type !{_host.Rewards.Command} {name}{(_asksForText ? " and their text" : "")} in any chat Cuetra is connected to.";
        }
    }

    protected override bool TryAccept()
    {
        static bool Whole(string text, string what, out int value, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { value = 0; return true; }
            if (int.TryParse(text.Trim(), out value) && value >= 0) return true;
            error = $"{what} has to be a whole number, 0 or more.";
            return false;
        }
        long? Price(bool on, string text, string what, ref string? error)
        {
            if (!on) return null;
            if (long.TryParse(text.Trim().Replace(",", ""), out var n) && n >= 1) return n;
            error ??= $"The {what} price has to be a whole number of at least 1.";
            return null;
        }
        string? error = null;
        var twitch = Price(OnTwitch, TwitchCost, "Twitch Channel Points", ref error);
        var points = Price(WithPoints, PointsCost, "Cuetra points", ref error);
        if (WithPoints && Currencies.Count == 0) error ??= "Make a currency on Rewards > Currencies first, or turn off Cuetra points.";
        if (!Whole(Cooldown, "The cooldown", out var cooldown, out var e1)) error ??= e1;
        if (!Whole(MaxPerStream, "Max per stream", out var maxStream, out var e2)) error ??= e2;
        if (!Whole(MaxPerViewer, "Max per viewer", out var maxViewer, out var e3)) error ??= e3;
        if (NormalizedColor() is not { } color) error ??= "The color has to look like #FF6B4A.";
        else if (error is null)
        {
            var r = _original.Copy();
            r.Name = Name;
            r.Prompt = Prompt;
            r.Enabled = Enabled;
            r.Paused = Paused;
            r.Group = string.IsNullOrWhiteSpace(Group) ? null : Group.Trim();
            r.Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim();
            r.Folder = string.IsNullOrWhiteSpace(Folder) ? null : Folder.Trim();
            r.Tags = TagPicker.Names();
            r.TagsOff = TagsOffPicker.Names();
            r.Games = GamePicker.Names();
            r.GamesOff = GamesOffPicker.Names();
            r.Scenes = ScenePicker.Names();
            r.ScenesOff = ScenesOffPicker.Names();
            r.Modes = ModePicker.Names();
            r.ModesOff = ModesOffPicker.Names();
            r.Blocks = BlocksPicker.Names();
            r.KeepCount = KeepCount;
            r.KeepViewerCounts = KeepViewerCounts;
            r.TwitchCost = twitch;
            r.PointsCost = points;
            r.Currency = WithPoints && Currencies.Count > 0 ? Currencies[Math.Clamp(CurrencyIndex, 0, Currencies.Count - 1)].Id : null;
            r.AsksForText = AsksForText;
            r.SkipQueue = SkipQueue;
            r.CooldownSeconds = cooldown;
            r.MaxPerStream = maxStream;
            r.MaxPerViewer = maxViewer;
            r.Icon = Icon;
            r.Color = color.Length == 0 ? null : color;
            try
            {
                Saved = _host.Rewards.Save(r);
                return true;
            }
            catch (RewardException ex) { error = ex.Message; }
        }
        Error = error;
        return false;
    }

    static List<string> Split(string text) =>
        text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}

/// <summary>Names already created, picked onto one reward rule in the editor.</summary>
public sealed class RewardNamePicker : ObservableObject
{
    readonly List<string> _known;
    readonly List<string> _picked = new();
    readonly bool _allowNew;
    string _typed = "";
    string? _choice;

    public event Action? Changed;

    public RewardNamePicker(IEnumerable<string> known, IEnumerable<string> picked, bool allowNew = false)
    {
        _allowNew = allowNew;
        _known = known.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in picked)
            AddQuiet(name);
        foreach (var name in _picked)
            if (!_known.Contains(name, StringComparer.OrdinalIgnoreCase)) _known.Add(name);
        AddTyped = new RelayCommand(AddTypedName);
    }

    public bool AllowNew => _allowNew;
    public IReadOnlyList<RewardPickItem> Picked => _picked.Select(n => new RewardPickItem(this, n)).ToList();
    public bool HasPicked => _picked.Count > 0;
    public IReadOnlyList<string> Choices => _known.Where(k => !_picked.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
    public bool HasChoices => Choices.Count > 0;
    public string Joined => string.Join(", ", _picked);
    public string Typed { get => _typed; set => Set(ref _typed, value ?? ""); }
    public RelayCommand AddTyped { get; }
    public string? Choice
    {
        get => _choice;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) { _choice = null; Raise(nameof(Choice)); return; }
            Add(value);
            _choice = null;
            Raise(nameof(Choice));
        }
    }

    public List<string> Names() => _picked.ToList();

    public void Replace(IEnumerable<string> names)
    {
        _picked.Clear();
        foreach (var name in names) AddQuiet(name);
        RaiseAll();
    }

    internal void Remove(string name)
    {
        _picked.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        RaiseAll();
        Changed?.Invoke();
    }

    void AddTypedName()
    {
        var name = Typed.Trim();
        if (name.Length == 0) return;
        if (!_allowNew && !_known.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Add(name);
        Typed = "";
    }

    void Add(string name)
    {
        if (!AddQuiet(name)) return;
        RaiseAll();
        Changed?.Invoke();
    }

    bool AddQuiet(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return false;
        var existing = _known.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            if (!_allowNew) return false;
            _known.Add(name);
        }
        else name = existing;
        if (_picked.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase))) return false;
        _picked.Add(name);
        return true;
    }

    void RaiseAll()
    {
        Raise(nameof(Picked));
        Raise(nameof(HasPicked));
        Raise(nameof(Choices));
        Raise(nameof(HasChoices));
        Raise(nameof(Joined));
    }
}

/// <summary>One name already picked in the reward editor. The x takes it off.</summary>
public sealed class RewardPickItem
{
    public RewardPickItem(RewardNamePicker picker, string name)
    {
        Name = name;
        Remove = new RelayCommand(() => picker.Remove(name));
    }

    public string Name { get; }
    public RelayCommand Remove { get; }
}
