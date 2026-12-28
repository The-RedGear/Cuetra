using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Rewards;

/// <summary>
/// Polls and predictions run by hand: what is running now (whoever started it), the buttons that
/// change it, and the ones saved to use again in Rewards/polls.json. Every change goes through the
/// Twitch steps, always with the id that was on screen, so it can never land on a different one.
/// </summary>
public sealed class PollService : IDisposable
{
    static readonly TimeSpan OpenEvery = TimeSpan.FromSeconds(5);
    static readonly TimeSpan ClosingEvery = TimeSpan.FromSeconds(2);
    static readonly TimeSpan QuietEvery = TimeSpan.FromSeconds(12);
    static readonly TimeSpan AfterProblem = TimeSpan.FromSeconds(30);
    /// <summary>Votes can arrive many times a second. One read covers all that came in this long.</summary>
    static readonly TimeSpan EventPause = TimeSpan.FromMilliseconds(400);

    sealed class Side
    {
        public TwitchPoll? Latest;
        public string? Problem;
    }

    sealed class FileShape
    {
        public List<PollPlan> Saved { get; set; } = new();
    }

    readonly string _path;
    readonly TwitchControl _steps;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    readonly SemaphoreSlim _reading = new(1, 1);
    readonly Side _poll = new(), _prediction = new();
    readonly List<PollPlan> _saved;
    readonly bool _fileDamaged;
    DateTimeOffset _lastRead = DateTimeOffset.MinValue;
    int _eventWaiting;
    volatile bool _watching;

    public PollService(string folder, TwitchControl steps, EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        _path = Path.Combine(folder, "polls.json");
        _steps = steps;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        try
        {
            _saved = AtomicFile.ReadJson<FileShape>(_path)?.Saved ?? new();
            if (_saved.Any(p => p?.Title is null || p.Options is null || p.Options.Contains(null!))) throw new System.Text.Json.JsonException("one of them has no question or no choices");
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _saved = new();
            _fileDamaged = true;
            _activity.Error("polls", $"Could not read your saved polls and predictions (Rewards/polls.json): {ex.Message}. Cuetra leaves the file as it is. Fix or delete it, then restart Cuetra.");
        }
        _subscription = bus.Subscribe("polls", OnEventAsync);
        Twitch.Changed += OnAccountChanged;
    }

    public TwitchPollsControl Twitch { get; } = new();
    /// <summary>Something to show changed. Can come from any thread.</summary>
    public event Action? Changed;

    public bool Connected => Twitch.Api is not null;

    /// <summary>The running one, or the last that ran, as of the last read.</summary>
    public TwitchPoll? Latest(PollKind kind) { lock (_gate) return Of(kind).Latest; }

    /// <summary>Why the last read failed, in words for the streamer. Null when it worked.</summary>
    public string? ReadProblem(PollKind kind) { lock (_gate) return Of(kind).Problem; }

    Side Of(PollKind kind) => kind == PollKind.Poll ? _poll : _prediction;

    // ------------------------------------------------------------------ reading

    /// <summary>On while the page is on screen: Twitch's events then bring a fresh read.</summary>
    public bool Watching { get => _watching; set => _watching = value; }

    /// <summary>True when what is shown is old enough to read again. The page asks every second while it is on screen.</summary>
    public bool IsDue
    {
        get
        {
            if (!Connected || _reading.CurrentCount == 0) return false;
            var now = _time.GetUtcNow();
            lock (_gate)
            {
                var running = new[] { _poll.Latest, _prediction.Latest }.Where(p => p is { IsRunning: true }).ToList();
                var wait = _poll.Problem is not null || _prediction.Problem is not null ? AfterProblem
                    : running.Any(p => p!.IsOpen && p.ClosesAt <= now) ? ClosingEvery
                    : running.Any(p => p!.IsOpen) ? OpenEvery : QuietEvery;
                return now - _lastRead >= wait;
            }
        }
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await _reading.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var kind in new[] { PollKind.Poll, PollKind.Prediction })
            {
                TwitchPoll? latest = null;
                string? problem = null;
                var api = Twitch.Api;
                if (api is not null)
                {
                    try { latest = await api.LatestPollAsync(kind, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { problem = InWords(ex); }
                }
                bool news;
                lock (_gate)
                {
                    var side = Of(kind);
                    news = problem is not null && problem != side.Problem;
                    side.Problem = problem;
                    // A failed read keeps what was on screen: a short network drop must not hide a running poll.
                    if (problem is null) side.Latest = latest;
                }
                if (news) _activity.Error("polls", $"Could not read your Twitch {(kind == PollKind.Poll ? "polls" : "predictions")}: {problem}");
            }
        }
        finally
        {
            lock (_gate) _lastRead = _time.GetUtcNow();
            _reading.Release();
        }
        Raise();
    }

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (!_watching || ev.Simulated || ev.Source != "twitch") return Task.CompletedTask;
        if (ev.Type.StartsWith("polls.", StringComparison.Ordinal) || ev.Type.StartsWith("predictions.", StringComparison.Ordinal)) _ = RefreshSoonAsync();
        return Task.CompletedTask;
    }

    async Task RefreshSoonAsync()
    {
        if (Interlocked.Exchange(ref _eventWaiting, 1) == 1) return;
        await Task.Delay(EventPause).ConfigureAwait(false);
        Interlocked.Exchange(ref _eventWaiting, 0);
        await RefreshAsync().ConfigureAwait(false);
    }

    void OnAccountChanged()
    {
        if (!Connected)
            lock (_gate) { _poll.Latest = _prediction.Latest = null; _poll.Problem = _prediction.Problem = null; }
        if (_watching && Connected) _ = RefreshAsync();
        else Raise();
    }

    // ------------------------------------------------------------------ changing. Each returns what went wrong, or null.

    public Task<string?> StartAsync(PollPlan plan, CancellationToken ct = default)
    {
        var poll = plan.Kind == PollKind.Poll;
        if (plan.Problem() is { } wrong) return Task.FromResult<string?>(wrong);
        var args = new Dictionary<string, string>
        {
            ["title"] = plan.Title.Trim(),
            [poll ? "choices" : "outcomes"] = string.Join("\n", plan.Options.Select(o => o.Trim())),
            ["seconds"] = plan.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (poll && plan.ExtraVoteCost is { } cost) args["points"] = cost.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return RunAsync(poll ? "twitch.poll-create" : "twitch.prediction-create", args, $"start the {Word(plan.Kind)} \"{plan.Title.Trim()}\"", $"Started the {Word(plan.Kind)} \"{plan.Title.Trim()}\".", ct);
    }

    /// <summary>Ends a poll early. Viewers see the result, or with showResult off it goes away without one.</summary>
    public Task<string?> EndPollAsync(TwitchPoll poll, bool showResult, CancellationToken ct = default) =>
        RunAsync("twitch.poll-end", new() { ["id"] = poll.Id, ["show"] = showResult ? "show" : "hide" },
            $"{(showResult ? "end" : "cancel")} the poll \"{poll.Title}\"", $"{(showResult ? "Ended" : "Canceled")} the poll \"{poll.Title}\".", ct);

    /// <summary>Closes betting now.</summary>
    public Task<string?> LockAsync(TwitchPoll prediction, CancellationToken ct = default) =>
        RunAsync("twitch.prediction-lock", new() { ["id"] = prediction.Id }, $"lock the prediction \"{prediction.Title}\"", $"Locked the prediction \"{prediction.Title}\".", ct);

    /// <summary>Pays the winners. Twitch has no way back from this.</summary>
    public Task<string?> ResolveAsync(TwitchPoll prediction, TwitchPollOption winner, CancellationToken ct = default) =>
        RunAsync("twitch.prediction-resolve", new() { ["id"] = prediction.Id, ["winner"] = winner.Id },
            $"pick \"{winner.Title}\" as the winner of \"{prediction.Title}\"", $"\"{winner.Title}\" won the prediction \"{prediction.Title}\". Twitch pays out the points.", ct);

    /// <summary>Gives everyone their points back.</summary>
    public Task<string?> CancelPredictionAsync(TwitchPoll prediction, CancellationToken ct = default) =>
        RunAsync("twitch.prediction-cancel", new() { ["id"] = prediction.Id },
            $"cancel the prediction \"{prediction.Title}\"", $"Canceled the prediction \"{prediction.Title}\". Twitch gives the points back.", ct);

    async Task<string?> RunAsync(string step, Dictionary<string, string> args, string action, string done, CancellationToken ct)
    {
        string? problem = null;
        if (!Connected || _steps.Execute is not { } execute)
            problem = "Twitch is not connected. Sign in as the streamer on Connections > Twitch.";
        else
        {
            try { await execute(step, args, ct).ConfigureAwait(false); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { problem = InWords(ex); }
        }
        if (problem is null) _activity.Info("polls", done);
        else _activity.Error("polls", $"Could not {action}: {problem}");
        // Also after a refusal: it often means the screen was behind, like a poll that just ended by itself.
        if (Connected) await RefreshAsync(ct).ConfigureAwait(false);
        return problem;
    }

    static string InWords(Exception ex) => ex switch
    {
        StepException => ex.Message,
        HttpRequestException or OperationCanceledException => $"Cuetra could not reach Twitch ({ex.Message}). Check your internet connection and try again.",
        System.Text.Json.JsonException => "Twitch sent an answer Cuetra could not read. Try again in a moment.",
        _ => ex.Message,
    };

    static string Word(PollKind kind) => kind == PollKind.Poll ? "poll" : "prediction";

    // ------------------------------------------------------------------ saved ones

    public IReadOnlyList<PollPlan> Saved(PollKind kind) { lock (_gate) return _saved.Where(p => p.Kind == kind).Select(p => p.Copy()).ToList(); }

    /// <summary>Saves it to use again. One with the same question is replaced. Returns what went wrong, or null.</summary>
    public string? Save(PollPlan plan)
    {
        if (plan.Problem() is { } wrong) return wrong;
        var copy = plan.Copy();
        copy.Title = copy.Title.Trim();
        return Change(list =>
        {
            var at = IndexOf(list, copy.Kind, copy.Title);
            if (at >= 0) list[at] = copy; else list.Add(copy);
        }, $"save the {Word(plan.Kind)} \"{copy.Title}\"");
    }

    public string? DeleteSaved(PollPlan plan) => Change(list =>
    {
        var at = IndexOf(list, plan.Kind, plan.Title);
        if (at >= 0) list.RemoveAt(at);
    }, $"delete the saved {Word(plan.Kind)} \"{plan.Title}\"");

    static int IndexOf(List<PollPlan> list, PollKind kind, string title) =>
        list.FindIndex(p => p.Kind == kind && string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase));

    string? Change(Action<List<PollPlan>> change, string action)
    {
        string? problem = null;
        if (_fileDamaged) problem = "Rewards/polls.json could not be read when Cuetra started, and saving would overwrite it. Fix or delete that file, then restart Cuetra.";
        else
            lock (_gate)
            {
                var next = _saved.ToList();
                change(next);
                try
                {
                    AtomicFile.WriteJson(_path, new FileShape { Saved = next });
                    _saved.Clear();
                    _saved.AddRange(next);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = $"Windows would not write Rewards/polls.json: {ex.Message}"; }
            }
        if (problem is not null) _activity.Error("polls", $"Could not {action}: {problem}");
        Raise();
        return problem;
    }

    void Raise() => Changed?.Invoke();

    public void Dispose()
    {
        _subscription.Dispose();
        Twitch.Changed -= OnAccountChanged;
    }
}
