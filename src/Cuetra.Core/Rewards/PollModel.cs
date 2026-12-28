namespace Cuetra.Core.Rewards;

public enum PollKind { Poll, Prediction }

/// <summary>One choice of a poll, or one outcome of a prediction. Count is votes or Channel Points; People is only known for predictions.</summary>
public sealed record TwitchPollOption(string Id, string Title, long Count, long People);

/// <summary>A poll or prediction as Twitch has it now, whoever started it. Status is Twitch's own word in lower case.</summary>
public sealed record TwitchPoll(
    PollKind Kind, string Id, string Title, string Status, IReadOnlyList<TwitchPollOption> Options, DateTimeOffset? ClosesAt, string WinnerId)
{
    /// <summary>Viewers can still vote or bet.</summary>
    public bool IsOpen => Status == "active";
    /// <summary>A prediction that takes no more bets and waits for its winner.</summary>
    public bool IsLocked => Kind == PollKind.Prediction && Status == "locked";
    public bool IsRunning => IsOpen || IsLocked;
    public long Total => Options.Sum(o => o.Count);
    public long People => Options.Sum(o => o.People);
}

/// <summary>What the Polls and predictions page reads from Twitch. Everything it does goes through the Twitch steps.</summary>
public interface ITwitchPolls
{
    /// <summary>The running one, or the last one that ran. Null when the channel never had one.</summary>
    Task<TwitchPoll?> LatestPollAsync(PollKind kind, CancellationToken ct);
}

/// <summary>Set by Cuetra.Twitch while the streamer is signed in.</summary>
public sealed class TwitchPollsControl
{
    volatile ITwitchPolls? _api;

    public ITwitchPolls? Api
    {
        get => _api;
        set { _api = value; Changed?.Invoke(); }
    }

    /// <summary>The streamer signed in, out, or as someone else.</summary>
    public event Action? Changed;
}

/// <summary>The words and settings of a poll or prediction: what the form holds and what is saved to use again.</summary>
public sealed class PollPlan
{
    public PollKind Kind { get; set; }
    public string Title { get; set; } = "";
    /// <summary>Choices of a poll, outcomes of a prediction.</summary>
    public List<string> Options { get; set; } = new();
    /// <summary>How long viewers can vote or bet.</summary>
    public int Seconds { get; set; } = 120;
    /// <summary>What an extra vote costs in Channel Points. Null: one vote each. Polls only.</summary>
    public long? ExtraVoteCost { get; set; }

    public PollPlan Copy() => new() { Kind = Kind, Title = Title, Options = Options.ToList(), Seconds = Seconds, ExtraVoteCost = ExtraVoteCost };

    // Twitch's limits.
    public static int MaxTitle(PollKind kind) => kind == PollKind.Poll ? 60 : 45;
    public static int MaxOptions(PollKind kind) => kind == PollKind.Poll ? 5 : 10;
    public static int MinSeconds(PollKind kind) => kind == PollKind.Poll ? 15 : 30;
    public const int MaxOption = 25;
    public const int MaxSeconds = 1800;

    /// <summary>What still has to change before Twitch would take it, or null when it is ready.</summary>
    public string? Problem()
    {
        var poll = Kind == PollKind.Poll;
        var what = poll ? "choice" : "outcome";
        if (Title.Trim().Length == 0) return poll ? "Type the question first." : "Type what viewers predict first.";
        if (Title.Trim().Length > MaxTitle(Kind)) return $"The question can be {MaxTitle(Kind)} characters at most.";
        if (Options.Count < 2) return $"Give at least 2 {what}s.";
        if (Options.Count > MaxOptions(Kind)) return $"A {(poll ? "poll" : "prediction")} has {MaxOptions(Kind)} {what}s at most.";
        if (Options.FirstOrDefault(o => o.Trim().Length is 0 or > MaxOption) is { } wrong) return $"Each {what} is 1 to {MaxOption} characters: \"{wrong}\" is not.";
        if (Options.Select(o => o.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < Options.Count) return $"Two {what}s have the same name. Change one of them.";
        if (Seconds < MinSeconds(Kind) || Seconds > MaxSeconds) return $"The time can be {MinSeconds(Kind)} seconds to 30 minutes.";
        if (poll && ExtraVoteCost is < 1 or > 1000000) return "Extra votes cost 1 to 1,000,000 Channel Points. Leave it empty for one vote each.";
        return null;
    }
}
