using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Rewards;

namespace Cuetra.Presentation;

/// <summary>Activities > Polls, or Activities > Predictions: run one by hand during a stream.</summary>
public sealed class PollsPage : PageViewModel, IPageMenu
{
    readonly PollService _polls;
    readonly IShellServices _ui;
    readonly TimeProvider _time;
    IDisposable? _ticker;

    public PollsPage(ShowHost host, IShellServices ui, PollKind kind)
    {
        _polls = host.Polls;
        _ui = ui;
        _time = host.Time;
        Kind = kind;
        Card = new PollCard(kind, _polls, ui);
        OpenTwitch = new RelayCommand(() => GoToTwitch?.Invoke());
        Refresh = new AsyncCommand(() => _polls.RefreshAsync(), _ => { });
        _polls.Changed += () => _ui.Post(Reload);
        Reload();
    }

    public PollKind Kind { get; }
    public override string Title => Kind == PollKind.Poll ? "Polls" : "Predictions";
    public override string? Subtitle => Kind == PollKind.Poll
        ? "Run a Twitch poll by hand. Ones started on Twitch or by a recipe show here too."
        : "Run a Twitch prediction by hand. Ones started on Twitch or by a recipe show here too.";

    public PollCard Card { get; }
    public string NotConnectedText => Kind == PollKind.Poll
        ? "Sign in as the streamer to start polls. You can already write some and save them for later."
        : "Sign in as the streamer to start predictions. You can already write some and save them for later.";
    public bool NotConnected => !_polls.Connected;

    /// <summary>Set by the shell: opens Connections > Twitch.</summary>
    public Action? GoToTwitch { get; set; }

    /// <summary>Set by the shell: the platform chips. Polls and predictions are Twitch only today.</summary>
    public PlatformChips? Platforms { get; set; }
    public RelayCommand OpenTwitch { get; }
    public AsyncCommand Refresh { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Refresh", () => Refresh.Execute(null), Glyphs.Reload, _polls.Connected),
        MenuEntry.Do("Open Twitch connection", () => OpenTwitch.Execute(null), Glyphs.Twitch),
    };

    public override void OnShown()
    {
        _polls.Watching = true;
        _ticker ??= _ui.Every(TimeSpan.FromSeconds(1), Tick);
        if (_polls.Connected) Refresh.Execute(null);
        Reload();
    }

    public override void OnHidden()
    {
        _polls.Watching = false;
        _ticker?.Dispose();
        _ticker = null;
    }

    void Tick()
    {
        Card.Tick(_time.GetUtcNow());
        if (_polls.IsDue) Refresh.Execute(null);
    }

    void Reload()
    {
        Card.Reload(_time.GetUtcNow());
        Raise(nameof(NotConnected));
    }
}

/// <summary>A time a poll or prediction can stay open.</summary>
public sealed record PollLength(int Seconds)
{
    public string Text => Seconds < 60 ? $"{Seconds} seconds"
        : Seconds % 60 == 0 ? $"{Seconds / 60} minute{(Seconds == 60 ? "" : "s")}"
        : $"{Seconds / 60} min {Seconds % 60} s";
    // The closed box shows the item itself.
    public override string ToString() => Text;
}

/// <summary>
/// One side of the page: the poll, or the prediction. While one runs it shows the live result and the
/// buttons that change it, otherwise the form for a new one. The saved ones are listed below.
/// </summary>
public sealed class PollCard : ObservableObject
{
    static readonly int[] Lengths = { 30, 60, 120, 180, 300, 600, 900, 1800 };
    readonly PollService _polls;
    readonly IShellServices _ui;
    TwitchPoll? _latest;
    string _question = "", _extraVotes = "", _problem = "", _note = "", _timeLeft = "";
    PollLength _length;
    bool _busy;

    internal PollCard(PollKind kind, PollService polls, IShellServices ui)
    {
        Kind = kind;
        _polls = polls;
        _ui = ui;
        LengthChoices = Lengths.Select(s => new PollLength(s)).ToList();
        _length = new PollLength(120);
        FillOptions(Array.Empty<string>());
        Start = Command(_ => StartAsync(Plan(), clear: true), () => CanStart);
        SaveForLater = new RelayCommand(Save);
        End = Command(_ => ActAsync(p => _polls.EndPollAsync(p, showResult: true)));
        Lock = Command(_ => ActAsync(p => _polls.LockAsync(p)), () => CanLock);
        CancelRunning = Command(_ => CancelAsync());
        PickWinner = Command(row => row is PollOptionRow r ? PickAsync(r) : Task.CompletedTask);
        StartSaved = Command(row => row is SavedPollRow r ? StartAsync(r.Plan, clear: false) : Task.CompletedTask, () => CanStart);
        EditSaved = new RelayCommand(row => { if (row is SavedPollRow r) Fill(r); });
        DeleteSaved = new RelayCommand(row => { if (row is SavedPollRow r) Delete(r); });
    }

    public PollKind Kind { get; }
    public bool IsPoll => Kind == PollKind.Poll;
    string Word => IsPoll ? "poll" : "prediction";

    // ------------------------------------------------------------------ what shows

    public bool IsRunning => _latest is { IsRunning: true };
    public bool ShowForm => !IsRunning;
    public string Heading => IsRunning ? (IsPoll ? "Poll" : "Prediction") : $"New {Word}";
    /// <summary>What went wrong last, until something works.</summary>
    public string Problem { get => _problem; private set { if (Set(ref _problem, value)) Raise(nameof(HasProblem)); } }
    public bool HasProblem => _problem.Length > 0;
    public string Note { get => _note; private set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;

    // ------------------------------------------------------------------ the running one

    public string RunningTitle => IsRunning ? _latest!.Title : "";
    public ObservableCollection<PollOptionRow> Rows { get; } = new();
    public string TimeLeft { get => _timeLeft; private set => Set(ref _timeLeft, value); }
    public string State => _latest is null ? "" : _latest.IsLocked ? "Betting closed" : IsPoll ? "Voting open" : "Betting open";
    /// <summary>For the state's color: ok while open, warn while a locked prediction waits for its winner.</summary>
    public string Level => _latest is { IsLocked: true } ? "warn" : "ok";
    public string TotalLine => _latest is null ? "" : IsPoll ? Votes(_latest.Total) : $"{_latest.Total:N0} points from {People(_latest.People)}";
    public bool IsPrediction => !IsPoll;
    public bool CanLock => !IsPoll && _latest is { IsOpen: true };
    public string CancelText => $"Cancel {Word}";
    public string CancelTip => IsPoll ? "Takes the poll away without showing viewers a result" : "Gives everyone their points back";

    /// <summary>How the last one went, above the form.</summary>
    public string LastLine => _latest is null or { IsRunning: true } ? "" : $"Last {Word}: {_latest.Title} " + Outcome(_latest);
    public bool HasLastLine => LastLine.Length > 0;

    static string Outcome(TwitchPoll p)
    {
        if (p.Kind == PollKind.Prediction)
            return p.Status == "canceled" ? "Canceled, points given back."
                : p.Options.FirstOrDefault(o => o.Id == p.WinnerId) is { } w ? $"\"{w.Title}\" won, {p.Total:N0} points from {People(p.People)}." : "";
        if (p.Total == 0) return "Nobody voted.";
        var top = p.Options.Max(o => o.Count);
        var best = p.Options.Where(o => o.Count == top).Select(o => o.Title).ToList();
        return best.Count > 1 ? $"A tie between {string.Join(" and ", best)}, {Votes(p.Total)}." : $"\"{best[0]}\" won, {top:N0} of {Votes(p.Total)}.";
    }

    static string Votes(long n) => $"{n:N0} vote{(n == 1 ? "" : "s")}";
    internal static string People(long n) => n == 1 ? "1 person" : $"{n:N0} people";

    public AsyncCommand End { get; }
    public AsyncCommand Lock { get; }
    public AsyncCommand CancelRunning { get; }
    public AsyncCommand PickWinner { get; }

    // ------------------------------------------------------------------ the form

    public string QuestionLabel => IsPoll ? "Question" : "What will happen?";
    public string QuestionHint => IsPoll ? "What do we play next?" : "Do we beat the boss?";
    public int QuestionMax => PollPlan.MaxTitle(Kind);
    public string Question { get => _question; set => Set(ref _question, value ?? ""); }
    public string OptionsLabel => IsPoll ? "Choices, 2 to 5" : "Outcomes, 2 to 10";
    /// <summary>The boxes for choices. A new one appears when all are in use, up to Twitch's limit.</summary>
    public ObservableCollection<PollOptionBox> Options { get; } = new();
    public string LengthLabel => IsPoll ? "Voting time" : "Betting time";
    public IReadOnlyList<PollLength> LengthChoices { get; private set; }
    public PollLength Length { get => _length; set { if (value is not null) Set(ref _length, value); } }
    /// <summary>Channel Points for an extra vote, as typed. Empty: one vote each.</summary>
    public string ExtraVotes { get => _extraVotes; set => Set(ref _extraVotes, value ?? ""); }
    public string StartText => $"Start {Word}";
    public AsyncCommand Start { get; }
    public RelayCommand SaveForLater { get; }

    bool CanStart => _polls.Connected && !IsRunning;

    PollPlan Plan()
    {
        var typed = ExtraVotes.Trim().Replace(",", "");
        return new PollPlan
        {
            Kind = Kind, Title = Question.Trim(), Seconds = Length.Seconds,
            Options = Options.Select(o => o.Text.Trim()).Where(t => t.Length > 0).ToList(),
            // Anything that is not a number becomes 0, which Problem() explains.
            ExtraVoteCost = !IsPoll || typed.Length == 0 ? null : long.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0,
        };
    }

    void FillOptions(IReadOnlyList<string> texts)
    {
        Options.Clear();
        foreach (var text in texts) AddOption(text);
        while (Options.Count < 2) AddOption("");
        GrowOptions();
    }

    void AddOption(string text) => Options.Add(new PollOptionBox(this, Options.Count + 1, text));

    internal void GrowOptions()
    {
        if (Options.Count < PollPlan.MaxOptions(Kind) && Options.All(o => o.Text.Trim().Length > 0)) AddOption("");
    }

    void Fill(SavedPollRow row)
    {
        var plan = row.Plan;
        Question = plan.Title;
        FillOptions(plan.Options);
        if (LengthChoices.All(c => c.Seconds != plan.Seconds))
        {
            LengthChoices = LengthChoices.Append(new PollLength(plan.Seconds)).OrderBy(c => c.Seconds).ToList();
            Raise(nameof(LengthChoices));
        }
        Length = new PollLength(plan.Seconds);
        ExtraVotes = plan.ExtraVoteCost?.ToString(CultureInfo.InvariantCulture) ?? "";
        (Problem, Note) = ("", "");
    }

    // ------------------------------------------------------------------ saved ones

    public string SavedTitle => $"Saved {Word}s";
    public IReadOnlyList<SavedPollRow> Saved { get; private set; } = Array.Empty<SavedPollRow>();
    public bool HasSaved => Saved.Count > 0;
    public AsyncCommand StartSaved { get; }
    public RelayCommand EditSaved { get; }
    public RelayCommand DeleteSaved { get; }

    void Save()
    {
        var plan = Plan();
        var known = Saved.Any(s => string.Equals(s.Plan.Title, plan.Title, StringComparison.OrdinalIgnoreCase));
        var problem = _polls.Save(plan);
        Problem = problem ?? "";
        Note = problem is not null ? "" : known ? $"Changed the saved {Word} \"{plan.Title}\"." : $"Saved \"{plan.Title}\" to use again.";
    }

    void Delete(SavedPollRow row)
    {
        var ask = new ConfirmDialog($"Delete saved {Word}", $"Delete \"{row.Title}\" from your saved {Word}s? Nothing changes on Twitch.", "Delete");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Problem = _polls.DeleteSaved(row.Plan) ?? "";
        Note = HasProblem ? "" : $"Deleted \"{row.Title}\".";
    }

    // ------------------------------------------------------------------ doing it

    /// <summary>One change at a time: while Twitch answers, every button of this card waits.</summary>
    AsyncCommand Command(Func<object?, Task> run, Func<bool>? can = null) => new(async p =>
    {
        _busy = true;
        NotifyCommands();
        try { await run(p); }
        finally { _busy = false; NotifyCommands(); }
    }, ex => Problem = ex.Message, _ => !_busy && (can?.Invoke() ?? true));

    void NotifyCommands()
    {
        foreach (var c in new[] { Start, StartSaved, End, Lock, CancelRunning, PickWinner }) c?.NotifyCanExecuteChanged();
    }

    async Task StartAsync(PollPlan plan, bool clear)
    {
        (Problem, Note) = ("", "");
        if (await _polls.StartAsync(plan) is { } problem) { Problem = problem; return; }
        if (!clear) return;
        (Question, ExtraVotes) = ("", "");
        FillOptions(Array.Empty<string>());
    }

    /// <summary>The card itself shows that it worked. done is for what it cannot show.</summary>
    async Task ActAsync(Func<TwitchPoll, Task<string?>> act, string done = "")
    {
        if (_latest is not { IsRunning: true } running) return;
        (Problem, Note) = ("", "");
        if (await act(running) is { } problem) Problem = problem; else Note = done;
    }

    Task CancelAsync()
    {
        if (_latest is not { IsRunning: true } running) return Task.CompletedTask;
        if (IsPoll) return ActAsync(p => _polls.EndPollAsync(p, showResult: false), "Canceled. Viewers see no result.");
        var ask = new ConfirmDialog("Cancel prediction",
            $"Cancel \"{running.Title}\"?\n\nNobody wins, and Twitch gives {(running.Total == 0 ? "everyone their points" : $"{running.Total:N0} points")} back{(running.People == 0 ? "" : $" to {People(running.People)}")}. This cannot be undone.", "Cancel prediction", "Keep it running");
        _ui.ShowDialog(ask);
        return ask.Accepted ? ActAsync(_ => _polls.CancelPredictionAsync(running)) : Task.CompletedTask;
    }

    Task PickAsync(PollOptionRow row)
    {
        if (_latest is not { IsRunning: true, Kind: PollKind.Prediction } running || running.Options.FirstOrDefault(o => o.Id == row.Id) is not { } winner) return Task.CompletedTask;
        var pays = winner.People == 0
            ? $"Nobody picked \"{winner.Title}\", so nobody gets points."
            : $"{People(winner.People)} who picked \"{winner.Title}\" share{(winner.People == 1 ? "s" : "")} the {running.Total:N0} points.";
        var ask = new ConfirmDialog($"Winner: {winner.Title}",
            $"Is \"{winner.Title}\" the winner of \"{running.Title}\"?\n\n{pays}{(running.IsOpen ? " Betting is still open and closes now." : "")} Twitch pays out right away, and this cannot be undone.",
            $"{winner.Title} won");
        _ui.ShowDialog(ask);
        return ask.Accepted ? ActAsync(_ => _polls.ResolveAsync(running, winner)) : Task.CompletedTask;
    }

    // ------------------------------------------------------------------ keeping it current

    internal void Reload(DateTimeOffset now)
    {
        var before = _latest;
        _latest = _polls.Latest(Kind);
        if (_polls.ReadProblem(Kind) is { } problem) { (Problem, Note) = (problem, ""); _readProblem = problem; }
        else if (_readProblem is not null) { if (Problem == _readProblem) Problem = ""; _readProblem = null; }
        // A note about the last one is old news once another starts.
        if (IsRunning && before?.Id != _latest!.Id) Note = "";

        var options = IsRunning ? _latest!.Options : Array.Empty<TwitchPollOption>();
        // The same rows stay, so a button keeps the keyboard focus while the numbers move.
        if (!Rows.Select(r => r.Id).SequenceEqual(options.Select(o => o.Id)))
        {
            Rows.Clear();
            foreach (var o in options) Rows.Add(new PollOptionRow(this, o.Id));
        }
        for (var i = 0; i < options.Count; i++) Rows[i].Update(options[i], _latest!.Total);

        var saved = _polls.Saved(Kind);
        if (!saved.Select(SavedPollRow.Describe).SequenceEqual(Saved.Select(s => s.Key)))
        {
            Saved = saved.Select(p => new SavedPollRow(this, p)).ToList();
            Raise(nameof(Saved));
            Raise(nameof(HasSaved));
        }
        foreach (var name in new[] { nameof(IsRunning), nameof(ShowForm), nameof(Heading), nameof(RunningTitle), nameof(State), nameof(Level), nameof(TotalLine), nameof(LastLine), nameof(HasLastLine) })
            Raise(name);
        NotifyCommands();
        Tick(now);
    }

    string? _readProblem;

    internal void Tick(DateTimeOffset now)
    {
        if (_latest is not { IsRunning: true } p) { TimeLeft = ""; return; }
        if (p.IsLocked) { TimeLeft = "Pick the winner"; return; }
        if (p.ClosesAt is not { } closes) { TimeLeft = ""; return; }
        var left = closes - now;
        TimeLeft = left <= TimeSpan.Zero ? "Closing..." : $"{(int)Math.Ceiling(left.TotalSeconds) / 60}:{(int)Math.Ceiling(left.TotalSeconds) % 60:00} left";
    }
}

/// <summary>One choice or outcome of the running one, with its live share.</summary>
public sealed class PollOptionRow : ObservableObject
{
    double _share;
    string _title = "", _detail = "", _percent = "";

    internal PollOptionRow(PollCard card, string id) { Card = card; Id = id; }

    public PollCard Card { get; }
    public string Id { get; }
    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string Percent { get => _percent; private set => Set(ref _percent, value); }
    /// <summary>0 to 1, for the bar.</summary>
    public double Share { get => _share; private set => Set(ref _share, value); }
    public bool CanWin => !Card.IsPoll;

    internal void Update(TwitchPollOption o, long total)
    {
        Title = o.Title;
        Share = total == 0 ? 0 : (double)o.Count / total;
        Percent = $"{Math.Round(Share * 100)}%";
        Detail = Card.IsPoll ? $"{o.Count:N0}" : $"{o.Count:N0} from {o.People:N0}";
    }
}

/// <summary>One box for a choice in the form.</summary>
public sealed class PollOptionBox : ObservableObject
{
    readonly PollCard _card;
    string _text;

    internal PollOptionBox(PollCard card, int number, string text) { _card = card; Number = number; _text = text; }

    public int Number { get; }
    public string Hint => $"{(_card.IsPoll ? "Choice" : "Outcome")} {Number}";
    public int Max => PollPlan.MaxOption;
    public string Text { get => _text; set { if (Set(ref _text, value ?? "")) _card.GrowOptions(); } }
}

public sealed class SavedPollRow : IHasMenu
{
    internal SavedPollRow(PollCard card, PollPlan plan) { Card = card; Plan = plan; }

    public PollCard Card { get; }
    public PollPlan Plan { get; }
    public string Title => Plan.Title;
    public string Detail => string.Join(", ", Plan.Options) + " · " + new PollLength(Plan.Seconds).Text
        + (Plan.ExtraVoteCost is { } cost ? $" · extra votes {cost:N0} points" : "");

    internal string Key => Describe(Plan);
    internal static string Describe(PollPlan p) => string.Join("\n", p.Options.Prepend($"{p.Title}\n{p.Seconds}\n{p.ExtraVoteCost}"));

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Start now", () => Card.StartSaved.Execute(this), Glyphs.Play, Card.StartSaved.CanExecute(this)),
        MenuEntry.Do("Put in the form", () => Card.EditSaved.Execute(this), Glyphs.Edit, Card.ShowForm),
        MenuEntry.Do("Delete", () => Card.DeleteSaved.Execute(this), Glyphs.Delete),
    };
}
