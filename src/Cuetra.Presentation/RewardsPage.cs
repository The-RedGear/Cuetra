using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;

namespace Cuetra.Presentation;

/// <summary>
/// Viewers > Rewards: one list of rewards, each redeemed with Twitch Channel Points, with Cuetra
/// points from chat, or both; the queue of redemptions waiting to be done or refunded; and the
/// rewards on Twitch that Cuetra did not make, which recipes can still react to.
/// </summary>
public sealed class RewardsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    int _filter;
    string _note = "";
    string _command, _listCommand;
    string? _commandError;
    List<RewardRow> _all = new();

    public RewardsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        _command = host.Rewards.Command;
        _listCommand = host.Rewards.ListCommand;
        NewReward = new RelayCommand(() => Edit(null));
        Sync = new AsyncCommand(_ => SyncAsync(), ex => Note = ex.Message);
        DoneAll = new AsyncCommand(_ => DoneAllAsync(), ex => Note = ex.Message);
        ResetCounts = new RelayCommand(() => { host.Rewards.ResetStream(); Note = "Counts start over: per-stream limits count from now."; });
        SaveCommands = new RelayCommand(SaveChatCommands);
        host.Rewards.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Rewards";
    public override string? Subtitle => "Channel point rewards on Twitch, and the same rewards for viewers anywhere with your Cuetra points.";

    /// <summary>Makes a recipe with a Reward redeemed trigger set up for one reward. The shell fills it in.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public RelayCommand NewReward { get; }
    public AsyncCommand Sync { get; }
    public AsyncCommand DoneAll { get; }
    public RelayCommand ResetCounts { get; }
    public RelayCommand SaveCommands { get; }

    public IReadOnlyList<string> Filters { get; private set; } = Array.Empty<string>();
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) Raise(nameof(Rewards)); } }

    public IReadOnlyList<RewardRow> Rewards => _filter switch
    {
        1 => _all.Where(r => r.Reward.OnTwitch).ToList(),
        2 => _all.Where(r => r.Reward.WithPoints).ToList(),
        3 => _all.Where(r => r.Reward.Paused || !r.Reward.Enabled).ToList(),
        _ => _all,
    };

    public bool HasNone => _all.Count == 0;
    public IReadOnlyList<RedemptionRow> Waiting { get; private set; } = Array.Empty<RedemptionRow>();
    public bool HasWaiting => Waiting.Count > 0;
    public string WaitingTitle => $"Waiting {Waiting.Count}";
    public IReadOnlyList<TwitchOwnRow> TwitchOwn { get; private set; } = Array.Empty<TwitchOwnRow>();
    public bool HasTwitchOwn => TwitchOwn.Count > 0;

    public bool TwitchConnected => _host.Rewards.Twitch.Api is not null;
    public string TwitchLine => TwitchConnected
        ? "Twitch is connected: rewards with a Channel Points price are kept up to date on your channel."
        : "Twitch is not connected. Rewards with a Channel Points price are saved, and added to Twitch when you sign in as the streamer on Connections > Twitch.";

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
        MenuEntry.Do("New reward...", () => Edit(null), Glyphs.Add),
        MenuEntry.Do("Sync with Twitch", () => Sync.Execute(null), Glyphs.Twitch),
        MenuEntry.Do("Start this stream's counts over", () => ResetCounts.Execute(null), null),
    };

    void Refresh()
    {
        var service = _host.Rewards;
        var since = service.StreamStarted;
        _all = service.Rewards.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new RewardRow(this, r, service.CountThisStream(r.Id), service.TwitchProblem(r.Id), service.Price(r.PointsCost ?? 0, r.Currency), _host)).ToList();
        Filters = new[]
        {
            $"All {_all.Count}", $"Twitch {_all.Count(r => r.Reward.OnTwitch)}", $"Cuetra points {_all.Count(r => r.Reward.WithPoints)}",
            $"Paused or off {_all.Count(r => r.Reward.Paused || !r.Reward.Enabled)}",
        };
        var now = DateTimeOffset.UtcNow;
        Waiting = service.Waiting.Select(w => new RedemptionRow(this, w, service.Price(w.Cost, w.Currency), now)).ToList();
        TwitchOwn = service.TwitchOwn.Select(t => new TwitchOwnRow(this, t)).ToList();
        foreach (var name in new[] { nameof(Filters), nameof(Rewards), nameof(HasNone), nameof(Waiting), nameof(HasWaiting), nameof(WaitingTitle),
                     nameof(TwitchOwn), nameof(HasTwitchOwn), nameof(TwitchConnected), nameof(TwitchLine) })
            Raise(name);
    }

    internal void Edit(Reward? reward)
    {
        if (_ui is null) return;
        var dialog = new RewardEditorDialog(_host, reward, _ui);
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

    internal void Toggle(RewardRow row, bool pause)
    {
        var r = row.Reward.Copy();
        if (pause) r.Paused = !r.Paused; else r.Enabled = !r.Enabled;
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

    internal RewardRow(RewardsPage page, Reward reward, int count, string? problem, string pointsPrice, ShowHost host)
    {
        _page = page;
        Reward = reward;
        Count = count;
        Problem = problem;
        PointsText = reward.WithPoints ? pointsPrice : null;
        IconImage = IconImage.Resolve(reward.Icon ?? "star", host.Icons);
        Edit = new RelayCommand(() => _page.Edit(Reward));
    }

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
    /// <summary>Taken over from Twitch and waiting for the old one to be deleted there: a next step, not an error.</summary>
    public bool WaitingOnTwitch => Reward.ReplacesTwitchId is not null;
    public string? Prompt => Reward.Prompt;
    public bool HasPrompt => !string.IsNullOrEmpty(Reward.Prompt);
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(Reward), Glyphs.Edit),
        MenuEntry.Do(Reward.Paused ? "Resume" : "Pause", () => _page.Toggle(this, pause: true), null),
        MenuEntry.Do(Reward.Enabled ? "Turn off" : "Turn on", () => _page.Toggle(this, pause: false), null),
        MenuEntry.Do("New recipe for this reward...", () => _page.NewRecipe(Reward.Id), Glyphs.Add),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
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
    string _name, _prompt, _twitchCost, _pointsCost, _cooldown, _maxStream, _maxViewer;
    bool _enabled, _onTwitch, _withPoints, _asksForText, _skipQueue;
    int _currency;

    public RewardEditorDialog(ShowHost host, Reward? reward, IShellServices ui)
        : base(reward?.Icon ?? "star", reward?.Color, host.Icons, host.Iconify, ui)
    {
        _host = host;
        _isNew = reward is null;
        _original = reward?.Copy() ?? new Reward();
        var r = _original;
        _name = r.Name;
        _prompt = r.Prompt ?? "";
        _enabled = r.Enabled;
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
        LoadIcons();
    }

    public override string Title => _isNew ? "New reward" : "Edit reward";
    public override string OkText => _isNew ? "Add reward" : "Save";
    public override double Width => 600;

    /// <summary>The reward as saved, once Save worked.</summary>
    public Reward? Saved { get; private set; }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(ChatExample)); } }
    public string Prompt { get => _prompt; set => Set(ref _prompt, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool OnTwitch { get => _onTwitch; set => Set(ref _onTwitch, value); }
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
        if (WithPoints && Currencies.Count == 0) error ??= "Make a currency on Viewers > Currencies first, or turn off Cuetra points.";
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
}
