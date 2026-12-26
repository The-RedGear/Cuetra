using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Building blocks for things like wheel spins, chat votes and chat games: pick from a list, send to
/// overlay, votes, wait for chat, scoreboards and keyword sounds. The state lives in ShowKit.
/// </summary>
static class KitSteps
{
    public static IEnumerable<IStepHandler> All(ShowKit? kit, ShowTools? tools, SoundControl? sound, EventBus? bus, Voice.SpeechQueue? speech = null) => new IStepHandler[]
    {
        new PickStep(kit), new DailyRollStep(kit), new OverlaySendStep(kit),
        new VoteOpenStep(kit), new VoteCloseStep(kit), new VoteShowStep(kit),
        new ChatWaitStep(bus),
        new ScoreAddStep(kit), new ScoreGetStep(kit), new ScoreTopStep(kit), new ScoreResetStep(kit),
        new KeywordSoundStep(tools, sound, speech),
    };

    internal static ShowKit Need(ShowKit? kit, string title) =>
        kit ?? throw new StepException($"{title}: this is not available here.");

    internal static string Number(decimal n) => n.ToString("0.##########", CultureInfo.InvariantCulture);

    internal static decimal Decimal(RunContext ctx, Step step, string key, decimal fallback, string title)
    {
        var raw = ctx.OptionalArg(step, key)?.Trim();
        if (string.IsNullOrEmpty(raw)) return fallback;
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
            ? n : throw new StepException($"{title}: \"{raw}\" is not a number.");
    }

    internal static bool Bool(RunContext ctx, Step step, string key, bool fallback)
    {
        var raw = ctx.OptionalArg(step, key)?.Trim();
        return string.IsNullOrEmpty(raw) ? fallback : bool.TryParse(raw, out var b) ? b : raw is "1" or "yes" or "on";
    }

    /// <summary>Options or entries: one per line, or separated by commas.</summary>
    internal static List<string> Items(string text) =>
        (text.Contains('\n') ? text.Split('\n') : text.Split(',')).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
}

// ---------------------------------------------------------------------- pick

/// <summary>random.pick: one entry from a list, weighted, optionally with no repeats until all came up.</summary>
sealed class PickStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "random.pick";
    public string Summary => "Pick one entry from a list";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "items");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Pick from list";
        var k = KitSteps.Need(kit, title);
        var entries = ShowKit.ParseEntries(ctx.RequireArg(step, "items"));
        var noRepeat = KitSteps.Bool(ctx, step, "noRepeat", false);
        var round = ToolSteps.Name(ctx, step, "round", ctx.Recipe.Id);
        var r = k.Pick(entries, noRepeat ? round : null, ctx.Simulated);
        ctx.Vars["picked"] = r.Text;
        ctx.Vars["pickedPosition"] = r.Position;
        ctx.Vars["pickedCount"] = r.Count;
        ctx.Vars["pickedWeight"] = KitSteps.Number(r.Weight);
        ctx.Vars["pickedLeft"] = r.LeftInRound;
        ctx.Vars["pickedList"] = string.Join(", ", entries.Select(e => e.Text));
        ToolSteps.Say(ctx, $"Picked {r.Text} ({r.Position} of {r.Count}{(noRepeat ? $", {r.LeftInRound} left this round" : "")}).");
        await Task.CompletedTask.ConfigureAwait(false);
        return StepOutcome.Continue;
    }
}

// ---------------------------------------------------------------------- daily roll

/// <summary>random.daily: rolls once a day per viewer (or for everyone) and gives the same answer until midnight.</summary>
sealed class DailyRollStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "random.daily";
    public string Summary => "Roll once a day";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Daily roll";
        var k = KitSteps.Need(kit, title);
        var items = ctx.OptionalArg(step, "items") ?? "";
        var name = ToolSteps.Name(ctx, step, "name", ctx.Recipe.Id);
        var everyone = (ctx.OptionalArg(step, "per")?.Trim() ?? "").Equals("everyone", StringComparison.OrdinalIgnoreCase);
        string who;
        if (everyone) who = "*";
        else if (ctx.Viewer is { } v) who = v.Key.Platform + ":" + v.Key.UserId;
        else throw new StepException($"{title}: this run has no viewer to roll for. Trigger it from chat or a command, or set Who to Everyone.");

        Func<string> roll;
        if (items.Trim().Length > 0)
        {
            var entries = ShowKit.ParseEntries(items);
            roll = () => k.Pick(entries, null, ctx.Simulated).Text;
        }
        else
        {
            var min = KitSteps.Decimal(ctx, step, "min", 1, title);
            var max = KitSteps.Decimal(ctx, step, "max", 100, title);
            if (min != decimal.Truncate(min) || max != decimal.Truncate(max) || min > max)
                throw new StepException($"{title}: use whole numbers with the lowest no higher than the highest.");
            roll = () => Random.Shared.NextInt64((long)min, (long)max + 1).ToString(CultureInfo.InvariantCulture);
        }

        var local = ctx.Now.ToLocalTime();
        var (value, isNew) = k.Daily(name, who, DateOnly.FromDateTime(local.DateTime), roll, ctx.Simulated);
        var midnight = new DateTimeOffset(local.Date.AddDays(1), local.Offset);
        ctx.Vars["daily"] = value;
        ctx.Vars["dailyNew"] = isNew;
        ctx.Vars["dailyResetsIn"] = ToolSteps.Duration(midnight - local);
        ToolSteps.Say(ctx, isNew ? $"Rolled {value} for today." : $"Already rolled today: {value}.");
        return ToolSteps.Branch(isNew, step, ctx);
    }
}

// ---------------------------------------------------------------------- overlay

/// <summary>overlay.send: an event and its data to every browser source page that uses /cuetra.js.</summary>
sealed class OverlaySendStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "overlay.send";
    public string Summary => "Send an event to your own browser sources";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "event");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Send to overlay";
        var k = KitSteps.Need(kit, title);
        var name = ctx.RequireArg(step, "event").Trim();
        var data = Data(ctx.OptionalArg(step, "data") ?? "");
        var sent = k.SendOverlay(name, data, ctx.Simulated);
        ctx.Vars["overlaySent"] = sent;
        ctx.Vars["overlayListening"] = k.OverlayListening;
        var preview = JsonSerializer.Serialize(data);
        ctx.Activity.Info("overlay", $"{(ctx.Simulated ? "[simulated] would send" : "Sent")} {name} to overlays: {(preview.Length > 200 ? preview[..200] + "..." : preview)}"
            + (ctx.Simulated || k.OverlayListening ? "" : ". No page is listening right now."), ctx.RunId, simulated: ctx.Simulated);
        return Task.FromResult(StepOutcome.Continue);
    }

    /// <summary>JSON stays JSON. "key: value" lines become an object. Anything else is {"text": ...}.</summary>
    internal static object? Data(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return new Dictionary<string, object?>();
        if (t[0] is '{' or '[')
        {
            try { return JsonSerializer.Deserialize<JsonElement>(t); }
            catch (JsonException ex) { throw new StepException($"Send to overlay: the data looks like JSON but is not valid: {ex.Message}"); }
        }
        var lines = t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.All(l => l.IndexOfAny(new[] { ':', '=' }) > 0))
        {
            var obj = new Dictionary<string, object?>();
            foreach (var l in lines)
            {
                var at = l.IndexOfAny(new[] { ':', '=' });
                var value = l[(at + 1)..].Trim();
                obj[l[..at].Trim()] = Value(value);
            }
            return obj;
        }
        return new Dictionary<string, object?> { ["text"] = t };
    }

    /// <summary>Numbers and true/false keep their type, so a page can do math on them. "007" stays text.</summary>
    static object Value(string value)
    {
        var leadingZero = value.Length > 1 && value[0] == '0' && value[1] != '.';
        if (!leadingZero && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return n;
        return bool.TryParse(value, out var b) ? b : value;
    }
}

// ---------------------------------------------------------------------- votes

sealed class VoteOpenStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "vote.open";
    public string Summary => "Open a chat vote";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "options");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Open vote";
        var k = KitSteps.Need(kit, title);
        var name = ToolSteps.Name(ctx, step, "vote", "vote");
        var options = KitSteps.Items(ctx.RequireArg(step, "options"));
        var seconds = ToolSteps.Seconds(ctx, step, "seconds", title);
        var vote = k.OpenVote(name, options, KitSteps.Bool(ctx, step, "allowChange", false), seconds, ctx.Simulated);
        ctx.Vars["voteName"] = vote.Name;
        ctx.Vars["voteOptions"] = string.Join(", ", vote.Options.Select((o, i) => $"{i + 1}. {o.Text}"));
        ctx.Vars["voteSeconds"] = seconds;
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class VoteCloseStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "vote.close";
    public string Summary => "Close a chat vote and get the winner";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Close vote";
        var k = KitSteps.Need(kit, title);
        var name = ToolSteps.Name(ctx, step, "vote", "vote");
        var result = await k.CloseVoteAsync(name, ctx.Simulated).ConfigureAwait(false);
        if (result is null)
        {
            // Already closed (by its timer, say): report what it ended with.
            var had = k.Vote(name, ctx.Simulated) ?? throw new StepException($"{title}: there is no vote called {name}. Open it first with Open vote.");
            result = ShowKit.Result(had);
        }
        VoteShowStep.Set(ctx, result);
        return await ToolSteps.Branch(result.Winner.Length > 0, step, ctx).ConfigureAwait(false);
    }
}

sealed class VoteShowStep(ShowKit? kit) : IStepHandler
{
    public string Kind => "vote.show";
    public string Summary => "Get a chat vote's counts so far";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var k = KitSteps.Need(kit, "Show vote");
        var name = ToolSteps.Name(ctx, step, "vote", "vote");
        var vote = k.Vote(name, ctx.Simulated) ?? throw new StepException($"Show vote: there is no vote called {name}. Open it first with Open vote.");
        Set(ctx, ShowKit.Result(vote));
        ctx.Vars["voteOpen"] = vote.Open;
        return Task.FromResult(StepOutcome.Continue);
    }

    internal static void Set(RunContext ctx, VoteResult r)
    {
        ctx.Vars["voteName"] = r.Name;
        ctx.Vars["voteWinner"] = r.Winner;
        ctx.Vars["voteWinnerVotes"] = r.WinnerVotes;
        ctx.Vars["voteTotal"] = r.Total;
        ctx.Vars["voteTie"] = r.Tie;
        ctx.Vars["voteTied"] = string.Join(", ", r.Tied);
        ctx.Vars["voteResults"] = r.Results;
    }
}

// ---------------------------------------------------------------------- wait for chat

/// <summary>chat.wait: pauses the recipe until a matching chat message arrives, or the time runs out.</summary>
sealed class ChatWaitStep(EventBus? bus) : IStepHandler
{
    public string Kind => "chat.wait";
    public string Summary => "Wait for a chat message";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Wait for chat";
        if (bus is null) throw new StepException($"{title}: chat is not available here.");
        var seconds = ToolSteps.Seconds(ctx, step, "seconds", title);
        if (seconds == 0) seconds = 30;
        if (seconds > 3600) throw new StepException($"{title}: wait at most 3600 seconds (an hour).");
        var match = ctx.OptionalArg(step, "match")?.Trim() ?? "";
        var how = ctx.OptionalArg(step, "how")?.Trim().ToLowerInvariant() ?? "contains";
        var from = ctx.OptionalArg(step, "from")?.Trim().TrimStart('@') ?? "";
        var got = new TaskCompletionSource<ShowEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sub = bus.Subscribe("chat.wait:" + ctx.RunId, (ev, _) =>
        {
            if (ev.Type == EventTypes.ChatMessage && ev.Simulated == ctx.Simulated && Fits(ev, match, how, from)) got.TrySetResult(ev);
            return Task.CompletedTask;
        });
        ToolSteps.Say(ctx, $"Waiting up to {seconds}s for {(match.Length == 0 ? "a chat message" : $"\"{match}\"")}{(from.Length > 0 ? " from " + from : "")}.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        ShowEvent? hit = null;
        try { hit = await got.Task.WaitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ctx.CancellationToken.IsCancellationRequested) { }
        ctx.Vars["waitTimedOut"] = hit is null;
        ctx.Vars["waitMessage"] = hit?.Text ?? "";
        ctx.Vars["waitUser"] = hit?.Actor?.DisplayName ?? "";
        ctx.Vars["waitUserName"] = hit?.Actor?.Login ?? "";
        ctx.Vars["waitUserId"] = hit?.Actor?.UserId ?? "";
        ToolSteps.Say(ctx, hit is null ? "Nobody answered in time." : $"{hit.Actor?.DisplayName} said: {hit.Text}");
        return await ToolSteps.Branch(hit is not null, step, ctx).ConfigureAwait(false);
    }

    static bool Fits(ShowEvent ev, string match, string how, string from)
    {
        if (from.Length > 0 && !string.Equals(ev.Actor?.Login, from, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ev.Actor?.DisplayName, from, StringComparison.OrdinalIgnoreCase)) return false;
        var text = (ev.Text ?? "").Trim();
        if (match.Length == 0) return text.Length > 0;
        return how switch
        {
            "whole message" or "exact" => string.Equals(text, match, StringComparison.OrdinalIgnoreCase),
            "starts with" => text.StartsWith(match, StringComparison.OrdinalIgnoreCase),
            _ => text.Contains(match, StringComparison.OrdinalIgnoreCase),
        };
    }
}

// ---------------------------------------------------------------------- scores

abstract class ScoreStepBase(ShowKit? kit) : IStepHandler
{
    public abstract string Kind { get; }
    public abstract string Summary { get; }
    public virtual IEnumerable<string> Validate(Step step) => Array.Empty<string>();
    public abstract Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx);
    protected ShowKit Kit(string title) => KitSteps.Need(kit, title);
    protected static string Board(RunContext ctx, Step step) => ToolSteps.Name(ctx, step, "board", "score");

    /// <summary>A name or team typed in, or else the viewer who started the run.</summary>
    protected static (string Key, string Name) Who(RunContext ctx, Step step, string title)
    {
        var typed = ctx.OptionalArg(step, "who")?.Trim().TrimStart('@');
        if (!string.IsNullOrEmpty(typed)) return (typed.ToLowerInvariant(), typed);
        var v = ToolSteps.Viewer(ctx, title);
        return (v.Platform + ":" + v.UserId, v.Name);
    }

    protected static string Top(IReadOnlyList<ScoreEntry> board, int count) =>
        string.Join(", ", board.Take(count).Select((e, i) => $"{i + 1}. {e.Name} {KitSteps.Number(e.Score)}"));
}

sealed class ScoreAddStep(ShowKit? kit) : ScoreStepBase(kit)
{
    public override string Kind => "score.add";
    public override string Summary => "Add to a score";
    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Add to score";
        var board = Board(ctx, step);
        var (key, name) = Who(ctx, step, title);
        var amount = KitSteps.Decimal(ctx, step, "amount", 1, title);
        var set = KitSteps.Bool(ctx, step, "set", false);
        var (score, rank, count) = Kit(title).ChangeScore(board, key, name, amount, set, ctx.Simulated);
        ctx.Vars["score"] = KitSteps.Number(score);
        ctx.Vars["scoreRank"] = rank;
        ctx.Vars["scoreName"] = name;
        ctx.Vars["scoreCount"] = count;
        ToolSteps.Say(ctx, $"{name} is at {KitSteps.Number(score)} on {board} (#{rank} of {count}).");
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class ScoreGetStep(ShowKit? kit) : ScoreStepBase(kit)
{
    public override string Kind => "score.get";
    public override string Summary => "Get a score";
    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Get score";
        var board = Kit(title).Board(Board(ctx, step), ctx.Simulated);
        var (key, name) = Who(ctx, step, title);
        var at = board.ToList().FindIndex(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));
        ctx.Vars["score"] = at < 0 ? "0" : KitSteps.Number(board[at].Score);
        ctx.Vars["scoreRank"] = at + 1;
        ctx.Vars["scoreName"] = at < 0 ? name : board[at].Name;
        ctx.Vars["scoreCount"] = board.Count;
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class ScoreTopStep(ShowKit? kit) : ScoreStepBase(kit)
{
    public override string Kind => "score.top";
    public override string Summary => "Get the top of a scoreboard";
    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Top scores";
        var name = Board(ctx, step);
        var board = Kit(title).Board(name, ctx.Simulated);
        var count = (int)Math.Clamp(KitSteps.Decimal(ctx, step, "count", 5, title), 1, 50);
        ctx.Vars["scoreTop"] = Top(board, count);
        ctx.Vars["scoreLeader"] = board.Count > 0 ? board[0].Name : "";
        ctx.Vars["scoreLeaderScore"] = board.Count > 0 ? KitSteps.Number(board[0].Score) : "0";
        ctx.Vars["scoreCount"] = board.Count;
        return Task.FromResult(StepOutcome.Continue);
    }
}

sealed class ScoreResetStep(ShowKit? kit) : ScoreStepBase(kit)
{
    public override string Kind => "score.reset";
    public override string Summary => "Empty a scoreboard";
    public override Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Reset scores";
        var name = Board(ctx, step);
        var had = Kit(title).ResetScores(name, ctx.Simulated);
        ctx.Vars["scoreCleared"] = had;
        ToolSteps.Say(ctx, $"Emptied the {name} scoreboard ({had} {(had == 1 ? "entry" : "entries")}).");
        return Task.FromResult(StepOutcome.Continue);
    }
}

// ---------------------------------------------------------------------- keyword sounds

/// <summary>
/// sound.keyword: a list of "keyword = C:\Sounds\file.mp3" lines. The first keyword found in the
/// message (as a whole word or phrase) plays, if its cooldown is ready and the viewer can pay.
/// </summary>
sealed class KeywordSoundStep(ShowTools? tools, SoundControl? sound, Voice.SpeechQueue? speech = null) : IStepHandler
{
    public string Kind => "sound.keyword";
    public string Summary => "Play a sound for a keyword in chat";

    public IEnumerable<string> Validate(Step step)
    {
        var raw = step.Arg("keywords") ?? "";
        if (raw.Trim().Length == 0) { yield return "Keyword sounds: add at least one line like bruh = C:\\Sounds\\bruh.mp3."; yield break; }
        foreach (var problem in Parse(raw).Problems) yield return problem;
        foreach (var problem in SoundStep.ValidateVary(step, "Keyword sounds")) yield return problem;
    }

    internal static (List<(string Word, string Path)> Entries, List<string> Problems) Parse(string raw)
    {
        var entries = new List<(string, string)>();
        var problems = new List<string>();
        foreach (var line in raw.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
        {
            var at = line.IndexOf('=');
            if (at <= 0) { problems.Add($"Keyword sounds: \"{line}\" needs a keyword, an equals sign and a sound file, like bruh = C:\\Sounds\\bruh.mp3."); continue; }
            var word = line[..at].Trim();
            var path = line[(at + 1)..].Trim().Trim('"');
            if (!SoundStep.IsKeywordSoundFile(path))
                problems.Add($"Keyword sounds: the sound for \"{word}\" must be a fixed local file like C:\\Sounds\\bruh.mp3 (WAV, MP3, OGG, WMA or M4A).");
            else entries.Add((word, path));
        }
        return (entries, problems);
    }

    /// <summary>
    /// Plays the keyword's file through Cuetra's own audio, where speech plays, at its pitch and speed.
    /// Returns " at +2 pitch" (or empty) for Activity. Does not wait for it to end.
    /// </summary>
    async Task<string> PlayPitchedAsync(Voice.VoiceSound file, RunContext ctx, string title)
    {
        if (ctx.Simulated)
        {
            var range = Voice.Varispeed.Label(file.PitchLow, file.PitchHigh);
            return range == "off" ? "" : $" at {range} pitch";
        }
        var q = speech?.Output is not null ? speech : throw new StepException($"{title}: sounds play in Cuetra Desktop on Windows.");
        Voice.SpeechQueue.SoundPick pick;
        try { pick = await Task.Run(() => q.LoadSound(file, false), ctx.CancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        if (pick.Problem is { } problem) throw new StepException($"{title}: {problem}");
        ctx.Vars["soundPitch"] = pick.Pitch;
        ctx.Vars["soundSpeed"] = pick.Speed;
        var recipe = ctx.Recipe.Name;
        _ = q.PlayPickedNowAsync(file, pick, null, null, CancellationToken.None, speechVolume: false)
            .ContinueWith(t => ctx.Activity.Warn("sound", $"{title} in {recipe}: {(t.Exception?.InnerException ?? t.Exception)?.Message}"), TaskContinuationOptions.OnlyOnFaulted);
        return Voice.Varispeed.Describe(pick.Pitch, file.SeparateSpeed ? pick.Speed : null) is { } how ? " at " + how : "";
    }

    static bool HasWord(string text, string word)
    {
        for (var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            var end = i + word.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
        }
        return false;
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Keyword sounds";
        var t = ToolSteps.Need(tools, title);
        var (entries, problems) = Parse(step.Arg("keywords") ?? "");
        if (problems.Count > 0) throw new StepException(problems[0]);
        var text = ctx.OptionalArg(step, "text") ?? ctx.Vars.GetValueOrDefault("message")?.ToString() ?? "";
        var hit = entries.FirstOrDefault(e => HasWord(text, e.Word));
        ctx.Vars["keyword"] = hit.Word ?? "";
        ctx.Vars["keywordSound"] = hit.Path ?? "";
        ctx.Vars["keywordLeft"] = "";
        // Pitch and speed: checked before any cooldown or cost, so a bad setting never takes points.
        Voice.VoiceSound? pitched = null;
        if (hit.Word is not null)
        {
            var file = new Voice.VoiceSound { Name = Path.GetFileNameWithoutExtension(hit.Path), Files = [hit.Path] };
            if (SoundStep.ApplyVary(ctx, step, file, title)) pitched = file;
        }
        string? played = null;
        string? why = null;
        if (hit.Word is null) why = "no keyword";
        else
        {
            var seconds = ToolSteps.Seconds(ctx, step, "cooldown", title);
            var perViewer = KitSteps.Bool(ctx, step, "perViewer", false);
            var key = (ctx.Simulated ? "sim|" : "") + "kw|" + ctx.Recipe.Id + "|" + hit.Word.ToLowerInvariant() + (perViewer && ctx.Viewer is { } v ? "|" + v.Key.Platform + ":" + v.Key.UserId : "");
            var left = t.Left(key, ctx.Now);
            var currency = ctx.OptionalArg(step, "currency")?.Trim() ?? "";
            var cost = (long)KitSteps.Decimal(ctx, step, "cost", 0, title);
            if (left > TimeSpan.Zero) { why = "on cooldown"; ctx.Vars["keywordLeft"] = ToolSteps.Duration(left); }
            else if (cost > 0)
            {
                if (currency.Length == 0) throw new StepException($"{title}: pick the currency the cost is paid in.");
                var (vk, login) = ctx.Viewer ?? throw new StepException($"{title}: a cost needs a viewer. Trigger it from chat.");
                long balance;
                var paid = ctx.StatsFrozen ? (balance = ctx.Points.Get(vk, currency)) >= cost
                    : ctx.Points.TrySpend(vk, currency, cost, ToolSteps.Reason(ctx) + $" (keyword {hit.Word})", out balance, login, ctx.RunId);
                ctx.Vars["balance"] = balance;
                if (!paid) why = "cannot afford";
            }
            if (why is null)
            {
                t.TryUse(key, TimeSpan.FromSeconds(seconds), ctx.Now);
                var volume = (int)Math.Clamp(KitSteps.Decimal(ctx, step, "volume", 100, title), 0, 100);
                if (pitched is not null)
                {
                    pitched.Volume = volume;
                    played = await PlayPitchedAsync(pitched, ctx, title).ConfigureAwait(false);
                }
                else if (!ctx.Simulated)
                {
                    var play = sound?.Execute ?? throw new StepException("Run sound steps in Cuetra Desktop.");
                    await play(hit.Path, volume, false, ctx.CancellationToken).ConfigureAwait(false);
                }
            }
        }
        ctx.Vars["keywordPlayed"] = why is null;
        ctx.Vars["keywordWhy"] = why ?? "";
        ToolSteps.Say(ctx, why is null ? $"Played {Path.GetFileName(hit.Path)}{played} for \"{hit.Word}\"." : hit.Word is null ? "No keyword in the message." : $"\"{hit.Word}\": {why}.");
        return await ToolSteps.Branch(why is null, step, ctx).ConfigureAwait(false);
    }
}
