using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Timers;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>One glanceable status chip in the Chat window: a hype train, a timer, a poll and so on.</summary>
public sealed class ChatToast : ObservableObject
{
    string _line;

    public ChatToast(string id, string glyph, string line, RelayCommand dismiss)
    {
        Id = id;
        Glyph = glyph;
        _line = line;
        Dismiss = dismiss;
    }

    public string Id { get; }
    public string Glyph { get; }
    public string Line { get => _line; set => Set(ref _line, value); }
    public RelayCommand Dismiss { get; }
}

/// <summary>
/// The live status the Chat window already has, turned into short toasts: Twitch's hype train,
/// running timers and subathons, open polls, predictions and chat votes, ads, channel goals and
/// a charity campaign. Nothing here invents a feed: each toast reads a timer, a vote, or an
/// event Cuetra already received. A toast stays while that thing is live, can be dismissed,
/// and a short flash (timer finished, poll ended) hides by itself.
/// </summary>
public sealed class ChatToastBoard
{
    public const int MaxVisible = 8;
    public static readonly TimeSpan FlashFor = TimeSpan.FromSeconds(6);

    readonly ShowHost _host;
    readonly HashSet<string> _dismissed = new(StringComparer.OrdinalIgnoreCase);
    readonly List<FlashNote> _flashes = new();
    readonly Dictionary<string, ConnectionState> _chat = new(StringComparer.OrdinalIgnoreCase);

    HypeTrainState _simHype = new(false, 0, 0, 0, null);
    PollSnap? _poll;
    PredSnap? _prediction;
    AdSnap? _ad;
    GoalSnap? _goal;
    CharitySnap? _charity;

    public ChatToastBoard(ShowHost host) => _host = host;

    /// <summary>A platform chat connected, dropped or started reconnecting.</summary>
    public void SeeChat(ConnectionStatus status)
    {
        var was = _chat.GetValueOrDefault(status.Platform);
        _chat[status.Platform] = status.State;
        var name = NameOf(status.Platform);
        if (status.State is ConnectionState.Failed or ConnectionState.AuthFailed or ConnectionState.Disconnected
            && was is ConnectionState.Connected or ConnectionState.ReadOnly or ConnectionState.Reconnecting)
            Flash("chat:" + status.Platform, Glyphs.Warning, $"{name} chat disconnected. Cuetra will try again.");
        else if (status.State == ConnectionState.Reconnecting && was is ConnectionState.Connected or ConnectionState.ReadOnly)
            Flash("chat:" + status.Platform, Glyphs.Warning, $"{name} chat is reconnecting.");
        else if (status.State is ConnectionState.Connected or ConnectionState.ReadOnly)
            _flashes.RemoveAll(f => f.Id == "chat:" + status.Platform);
    }

    /// <summary>An event the bus already delivered: hype train, poll, prediction, ad, goal, charity, timer or vote.</summary>
    public void See(ShowEvent ev)
    {
        if (ev.Source.Equals("twitch", StringComparison.OrdinalIgnoreCase))
        {
            if (ev.Type.StartsWith("hype-train.", StringComparison.Ordinal)) SeeHype(ev);
            else if (ev.Type.StartsWith("polls.", StringComparison.Ordinal)) SeePoll(ev);
            else if (ev.Type.StartsWith("predictions.", StringComparison.Ordinal)) SeePrediction(ev);
            else if (ev.Type is "ads.ad-run" or "ads.upcoming-ad") SeeAd(ev);
            else if (ev.Type.StartsWith("channel-goal.", StringComparison.Ordinal)) SeeGoal(ev);
            else if (ev.Type.StartsWith("charity.", StringComparison.Ordinal)) SeeCharity(ev);
        }
        else if (ev.Source.Equals("cuetra", StringComparison.OrdinalIgnoreCase))
        {
            if (ev.Type == TimerService.FinishedType)
            {
                var name = Text(ev, "timerName");
                if (name.Length == 0) name = Text(ev, "timerId");
                if (name.Length > 0) Flash("timer-done:" + Text(ev, "timerId"), Glyphs.Timer, $"{name} finished");
            }
            else if (ev.Type == ShowKit.VoteEnded)
            {
                var name = Text(ev, "voteName");
                var results = Text(ev, "voteResults");
                Flash("vote-done:" + name, Glyphs.Star, results.Length > 0 ? $"Vote {name} ended: {results}" : $"Vote {name} ended");
            }
        }
    }

    /// <summary>Hides one toast until that live thing ends or starts again.</summary>
    public void Dismiss(string id)
    {
        _dismissed.Add(id);
        _flashes.RemoveAll(f => f.Id == id);
    }

    /// <summary>The toasts to draw now, newest status first. Caps the list so chat stays readable.</summary>
    public IReadOnlyList<(string Id, string Glyph, string Line)> Snapshot(DateTimeOffset now)
    {
        _flashes.RemoveAll(f => f.HideAt <= now);
        foreach (var id in _dismissed.ToList())
            if (!StillLive(id, now)) _dismissed.Remove(id);

        var list = new List<(string Id, string Glyph, string Line)>();
        void Add(string id, string glyph, string line)
        {
            if (_dismissed.Contains(id) || line.Length == 0) return;
            list.Add((id, glyph, line));
        }

        foreach (var f in _flashes)
            Add(f.Id, f.Glyph, f.Line);

        if (_ad is { } ad)
        {
            if (ad.Running && ad.EndsAt is { } ends && ends > now)
                Add("ad", Glyphs.Live, $"Ad break  {TimerSnapshot.Format(ends - now)} left");
            else if (!ad.Running && ad.StartsAt is { } at && at > now)
                Add("ad", Glyphs.Live, $"Ad in {TimerSnapshot.Format(at - now)}");
            else if (!ad.Running && ad.Minutes > 0)
                Add("ad", Glyphs.Live, ad.Minutes == 1 ? "Ad in 1 minute" : $"Ad in {ad.Minutes} minutes");
        }

        var hype = LiveHype();
        if (hype.Active)
        {
            var left = hype.ExpiresAt is { } exp && exp > now ? "  " + TimerSnapshot.Format(exp - now) : "";
            Add("hype", "\uE945", $"Hype train  Level {hype.Level}  {hype.Percent}%{left}");
        }

        if (_poll is { Open: true } poll)
            Add("poll", Glyphs.Star, PollLine(poll));
        if (_prediction is { Open: true } pred)
            Add("prediction", Glyphs.Star, PredLine(pred));

        foreach (var vote in _host.Kit.OpenVotes())
            Add("vote:" + vote.Name, Glyphs.Star, VoteLine(vote, now));

        if (_goal is { Open: true } goal)
            Add("goal", Glyphs.Star, GoalLine(goal));
        if (_charity is { Open: true } charity)
            Add("charity", Glyphs.Coin, CharityLine(charity));

        var timers = _host.Timers.All()
            .Where(t => t.State is TimerState.Running or TimerState.Paused)
            .Where(t => t.Mode != TimerMode.HypeTrain)
            .Where(t => t.Mode != TimerMode.Schedule)
            .OrderBy(t => t.Mode == TimerMode.Subathon ? 0 : 1)
            .ThenBy(t => t.Remaining ?? TimeSpan.MaxValue)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var room = Math.Max(0, MaxVisible - list.Count);
        var shown = 0;
        foreach (var t in timers)
        {
            if (shown >= room)
                break;
            Add("timer:" + t.Id, TimerGlyph(t.Mode), TimerLine(t));
            shown++;
        }
        var hidden = timers.Count - shown;
        if (hidden > 0)
            Add("timers-more", Glyphs.Timer, hidden == 1 ? "1 more timer" : $"{hidden} more timers");

        if (list.Count > MaxVisible)
            list.RemoveRange(MaxVisible, list.Count - MaxVisible);
        return list;
    }

    bool StillLive(string id, DateTimeOffset now)
    {
        if (id == "hype") return LiveHype().Active;
        if (id == "poll") return _poll is { Open: true };
        if (id == "prediction") return _prediction is { Open: true };
        if (id == "ad") return _ad is { } a && ((a.Running && a.EndsAt > now) || (!a.Running && (a.StartsAt > now || a.Minutes > 0)));
        if (id == "goal") return _goal is { Open: true };
        if (id == "charity") return _charity is { Open: true };
        if (id.StartsWith("vote:", StringComparison.Ordinal))
            return _host.Kit.OpenVotes().Any(v => "vote:" + v.Name == id);
        if (id.StartsWith("timer:", StringComparison.Ordinal))
            return _host.Timers.Get(id[6..]) is { State: TimerState.Running or TimerState.Paused };
        if (id == "timers-more") return true;
        return _flashes.Any(f => f.Id == id);
    }

    HypeTrainState LiveHype()
    {
        var live = _host.Subathon.Hype;
        return live.Active ? live : _simHype;
    }

    void SeeHype(ShowEvent ev)
    {
        var ended = ev.Type == "hype-train.end";
        var level = Num(ev, "level");
        var percent = Num(ev, "percent");
        var total = Num(ev, "total");
        DateTimeOffset? expires = DateTimeOffset.TryParse(Text(ev, "expiresAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var e) ? e : null;
        if (ev.Simulated)
            _simHype = new HypeTrainState(!ended, level, percent, total, ended ? null : expires);
        if (ended)
        {
            _simHype = new HypeTrainState(false, 0, 0, 0, null);
            Flash("hype-end", "\uE945", level > 0 ? $"Hype train ended at level {level}" : "Hype train ended");
        }
        else if (ev.Type == "hype-train.level-up")
            _dismissed.Remove("hype");
    }

    void SeePoll(ShowEvent ev)
    {
        var title = Text(ev, "poll.Title");
        var choices = Choices(ev, "poll.choices.count", "poll.choice", "title", "votes");
        var open = ev.Type is "polls.poll-created" or "polls.poll-updated";
        _poll = new PollSnap(open, title, choices);
        if (!open)
        {
            var lead = Lead(choices);
            Flash("poll-end", Glyphs.Star, lead.Length > 0 ? $"Poll ended: {lead}" : (title.Length > 0 ? $"Poll ended: {title}" : "Poll ended"));
        }
        else _dismissed.Remove("poll");
    }

    void SeePrediction(ShowEvent ev)
    {
        var title = Text(ev, "prediction.Title");
        var outcomes = Outcomes(ev);
        var locked = ev.Type == "predictions.prediction-locked";
        var open = ev.Type is "predictions.prediction-created" or "predictions.prediction-updated" || locked;
        _prediction = new PredSnap(open, locked, title, outcomes, Text(ev, "prediction.winningOutcomeId"));
        if (ev.Type == "predictions.prediction-canceled")
            Flash("pred-end", Glyphs.Star, title.Length > 0 ? $"Prediction canceled: {title}" : "Prediction canceled");
        else if (ev.Type == "predictions.prediction-completed")
        {
            var winner = Winner(ev, outcomes);
            Flash("pred-end", Glyphs.Star, winner.Length > 0 ? $"Prediction ended: {winner}" : "Prediction ended");
        }
        else if (locked)
            Flash("pred-lock", Glyphs.Star, title.Length > 0 ? $"Prediction locked: {title}" : "Prediction locked");
        else _dismissed.Remove("prediction");
    }

    void SeeAd(ShowEvent ev)
    {
        if (ev.Type == "ads.upcoming-ad")
        {
            DateTimeOffset? at = DateTimeOffset.TryParse(Text(ev, "nextAdAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var n) ? n : null;
            _ad = new AdSnap(false, Num(ev, "minutes"), at, null);
            _dismissed.Remove("ad");
        }
        else
        {
            var seconds = Num(ev, "adLength");
            _ad = new AdSnap(true, 0, null, ev.At.AddSeconds(Math.Max(seconds, 0)));
            _dismissed.Remove("ad");
            if (seconds > 0) Flash("ad-start", Glyphs.Live, seconds >= 60 ? $"Ad break for {seconds / 60} min" : $"Ad break for {seconds}s");
        }
    }

    void SeeGoal(ShowEvent ev)
    {
        var open = !ev.Type.EndsWith(".end", StringComparison.Ordinal);
        _goal = new GoalSnap(open, Text(ev, "goal.description"), Text(ev, "goal.type"), Num(ev, "goal.currentAmount"), Num(ev, "goal.targetAmount"));
        if (!open)
            Flash("goal-end", Glyphs.Star, _goal.Description.Length > 0 ? $"Goal ended: {_goal.Description}" : "Goal ended");
        else _dismissed.Remove("goal");
    }

    void SeeCharity(ShowEvent ev)
    {
        if (ev.Type == "charity.donation")
        {
            var who = ev.Actor?.DisplayName ?? "Someone";
            var amount = Text(ev, "charity.amount");
            Flash("charity-gift:" + ev.Id, Glyphs.Coin, amount.Length > 0 ? $"{who} donated {amount}" : $"{who} donated");
            return;
        }
        var open = ev.Type != "charity.completed";
        _charity = new CharitySnap(open, Text(ev, "charity.name"), Text(ev, "charity.currentAmount"), Text(ev, "charity.targetAmount"));
        if (!open)
            Flash("charity-end", Glyphs.Coin, _charity.Name.Length > 0 ? $"Charity ended: {_charity.Name}" : "Charity campaign ended");
        else _dismissed.Remove("charity");
    }

    void Flash(string id, string glyph, string line)
    {
        _flashes.RemoveAll(f => f.Id == id);
        _flashes.Insert(0, new FlashNote(id, glyph, line, DateTimeOffset.UtcNow + FlashFor));
        _dismissed.Remove(id);
    }

    static string PollLine(PollSnap poll)
    {
        var lead = Lead(poll.Choices);
        var votes = poll.Choices.Sum(c => c.Count);
        var title = poll.Title.Length > 0 ? poll.Title : "Poll";
        if (lead.Length > 0 && votes > 0) return $"Poll  {title}  {lead} ({votes} votes)";
        return votes > 0 ? $"Poll  {title}  {votes} votes" : $"Poll  {title}";
    }

    static string PredLine(PredSnap pred)
    {
        var lead = Lead(pred.Outcomes.Select(o => (o.Title, o.Count)).ToList());
        var title = pred.Title.Length > 0 ? pred.Title : "Prediction";
        var lockBit = pred.Locked ? "  locked" : "";
        return lead.Length > 0 ? $"Prediction  {title}{lockBit}  {lead}" : $"Prediction  {title}{lockBit}";
    }

    static string VoteLine(ChatVote vote, DateTimeOffset now)
    {
        var lead = vote.Options.OrderByDescending(o => o.Votes).FirstOrDefault();
        var left = vote.EndsAt is { } end && end > now ? "  " + TimerSnapshot.Format(end - now) : "";
        var top = lead is { Votes: > 0 } ? $"  {lead.Text} {lead.Votes}" : "";
        return $"Vote  {vote.Name}{top}  {vote.Total} votes{left}";
    }

    static string GoalLine(GoalSnap goal)
    {
        var name = goal.Description.Length > 0 ? goal.Description : (goal.Type.Length > 0 ? goal.Type : "Goal");
        return goal.Target > 0 ? $"Goal  {name}  {goal.Current}/{goal.Target}" : $"Goal  {name}  {goal.Current}";
    }

    static string CharityLine(CharitySnap charity)
    {
        var name = charity.Name.Length > 0 ? charity.Name : "Charity";
        if (charity.Current.Length > 0 && charity.Target.Length > 0) return $"Charity  {name}  {charity.Current}/{charity.Target}";
        if (charity.Current.Length > 0) return $"Charity  {name}  {charity.Current}";
        return $"Charity  {name}";
    }

    static string TimerLine(TimerSnapshot t)
    {
        // The name and time only: the icon already says it is a subathon.
        var paused = t.State == TimerState.Paused ? "  paused" : "";
        return $"{t.Name}  {t.Display}{paused}";
    }

    static string TimerGlyph(TimerMode mode) => mode switch
    {
        TimerMode.Stopwatch => "\uE916",
        TimerMode.Subathon => "\uE823",
        _ => Glyphs.Timer,
    };

    static string Lead(IReadOnlyList<(string Title, int Count)> rows)
    {
        if (rows.Count == 0) return "";
        var top = rows.Max(r => r.Count);
        var leaders = rows.Where(r => r.Count == top).Select(r => r.Title).Where(t => t.Length > 0).ToList();
        if (leaders.Count == 0) return "";
        if (top == 0) return "";
        return leaders.Count == 1 ? $"{leaders[0]} {top}" : "Tie " + string.Join(", ", leaders);
    }

    static string Winner(ShowEvent ev, IReadOnlyList<(string Title, int Count, string Id)> outcomes)
    {
        var id = Text(ev, "prediction.winningOutcomeId");
        var hit = outcomes.FirstOrDefault(o => o.Id == id);
        return hit.Title ?? "";
    }

    static List<(string Title, int Count)> Choices(ShowEvent ev, string countKey, string prefix, string titleKey, string countField)
    {
        var n = Num(ev, countKey);
        var list = new List<(string, int)>();
        for (var i = 0; i < n; i++)
            list.Add((Text(ev, $"{prefix}{i}.{titleKey}"), Num(ev, $"{prefix}{i}.{countField}")));
        return list;
    }

    static List<(string Title, int Count, string Id)> Outcomes(ShowEvent ev)
    {
        var n = Num(ev, "prediction.outcomes.count");
        var list = new List<(string, int, string)>();
        for (var i = 0; i < n; i++)
            list.Add((Text(ev, $"prediction.outcome{i}.title"), Num(ev, $"prediction.outcome{i}.points"), Text(ev, $"prediction.outcome{i}.id")));
        return list;
    }

    static string Text(ShowEvent ev, string key) =>
        ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

    static int Num(ShowEvent ev, string key)
    {
        var t = Text(ev, key);
        return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
    }

    static string NameOf(string platform) => platform.ToLowerInvariant() switch
    {
        "twitch" => "Twitch",
        "youtube" => "YouTube",
        "kick" => "Kick",
        _ => platform,
    };

    sealed record FlashNote(string Id, string Glyph, string Line, DateTimeOffset HideAt);
    sealed record PollSnap(bool Open, string Title, IReadOnlyList<(string Title, int Count)> Choices);
    sealed record PredSnap(bool Open, bool Locked, string Title, IReadOnlyList<(string Title, int Count, string Id)> Outcomes, string WinnerId);
    sealed record AdSnap(bool Running, int Minutes, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);
    sealed record GoalSnap(bool Open, string Description, string Type, int Current, int Target);
    sealed record CharitySnap(bool Open, string Name, string Current, string Target);
}
