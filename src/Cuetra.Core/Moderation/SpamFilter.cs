using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;
using Cuetra.Core.Templating;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Moderation;

/// <summary>What a spam rule looks for.</summary>
public enum SpamKind { Phrases, Links, Caps, Repeat, PixelArt, SwearWords, Emotes }

/// <summary>What a rule does to one kind of viewer: catch them (the strike ladder), only warn them, or leave them alone.</summary>
public enum SpamAudience { Catch, Warn, Allow }

/// <summary>One rung of the strike ladder.</summary>
public enum SpamAction { Delete, Timeout, Ban, TwitchWarning }

/// <summary>Where a rule works: on chat messages, on what is read aloud, or both.</summary>
public enum SpamUse { Chat, Voice, Both }

/// <summary>What happens to speech that breaks a rule.</summary>
public enum SpamVoiceAction { LeaveOut, Bleep, Skip, Replace }

public sealed class SpamStep
{
    public SpamAction Action { get; set; } = SpamAction.Delete;
    /// <summary>Timeout only.</summary>
    public int Seconds { get; set; } = 600;
    /// <summary>Said in chat after the action. Empty: nothing. %user%, %spamRule% and friends work.</summary>
    public string? Say { get; set; }
    /// <summary>Shown to your moderators (timeout, ban, Twitch warning).</summary>
    public string? Reason { get; set; }
}

/// <summary>How one kind of viewer is treated. Names are "Not following", "Followers", or a viewer group.</summary>
public sealed class SpamAudienceEntry
{
    public string Who { get; set; } = "";
    public SpamAudience Action { get; set; } = SpamAudience.Catch;
}

public sealed class SpamRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];
    public string Name { get; set; } = "";
    public SpamKind Kind { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>Phrases and swear words: what to catch. Links: sites that are always fine. A trailing * also catches longer words (fuck* catches fucking).</summary>
    public List<string> Words { get; set; } = new();
    /// <summary>Caps and pixel art: the share of the message, in percent. Repeat and emote walls: how many times.</summary>
    public int Threshold { get; set; }
    /// <summary>Repeat: the window, in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Anyone not listed is caught. A viewer who fits several rows gets the kindest one.</summary>
    public List<SpamAudienceEntry> Audience { get; set; } = new();
    /// <summary>Strike 1, 2, 3 and on. The last step repeats.</summary>
    public List<SpamStep> Ladder { get; set; } = new();
    public int StrikeResetMinutes { get; set; } = 10;
    /// <summary>Said to viewers set to Warn only, after their message is removed.</summary>
    public string? WarnText { get; set; }
    /// <summary>Chat (the default), Voice, or Both.</summary>
    public SpamUse Use { get; set; } = SpamUse.Chat;
    /// <summary>For voice: leave out the words, bleep them, say something else, or skip the whole message. Rules that are not about words always skip.</summary>
    public SpamVoiceAction VoiceAction { get; set; } = SpamVoiceAction.LeaveOut;
    /// <summary>For Bleep: a sound from Voice > Sounds to play instead of the bleep tone. Empty plays the tone.</summary>
    public string? BleepSound { get; set; }
    /// <summary>For Replace: what is said instead. Empty leaves the words out.</summary>
    public string Replacement { get; set; } = "beep";
    /// <summary>
    /// Words and swear words: match with WordMatcher, which knows more disguises (f*ck, lookalike letters) and
    /// names (BigDick_99). Off in every rule saved before it existed, so those catch what they always did.
    /// </summary>
    public bool CloserMatch { get; set; }

    public bool ForChat => Use != SpamUse.Voice;
    public bool ForVoice => Use != SpamUse.Chat;
    /// <summary>Words, phrases, swear words and links can be cut out of speech; the rest can only skip it.</summary>
    public bool CanCutWords => Kind is SpamKind.Phrases or SpamKind.SwearWords or SpamKind.Links;
    public bool IsWordList => Kind is SpamKind.Phrases or SpamKind.SwearWords;
}

public sealed class SpamFilterSettings
{
    public bool Enabled { get; set; } = true;
    public List<SpamRule> Rules { get; set; } = SpamPresets.Defaults();
}

/// <summary>Who a test message is from, on the Spam filter page.</summary>
public sealed record SpamTester(bool Following, IReadOnlyCollection<string> Roles);

/// <summary>What the filter decided about one message.</summary>
public sealed record SpamVerdict(SpamRule Rule, string Match, SpamAudience Action, string? Because);

/// <summary>
/// The spam filter. Every chat message is checked before recipes see it. A caught message never
/// reaches recipes or commands; instead the filter removes it (or times out or bans, by strike),
/// says so in Activity, and raises a spam.caught event recipes can react to.
/// </summary>
public sealed class SpamFilter
{
    public const string AudienceNotFollowing = "Not following";
    public const string AudienceFollowers = "Followers";
    public const string CaughtEvent = "spam.caught";

    readonly EventBus _bus;
    readonly ChatHub _chat;
    readonly ViewerGroups _groups;
    readonly TwitchControl _twitch;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly string _path;
    readonly object _gate = new();
    readonly Dictionary<string, List<DateTimeOffset>> _strikes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<(string Text, DateTimeOffset At)>> _recent = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (bool Following, DateTimeOffset Until)> _follows = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _caught = new(StringComparer.OrdinalIgnoreCase);
    SpamFilterSettings _settings = new();
    bool _warnedFollow;

    public SpamFilter(string servicesDirectory, EventBus bus, ChatHub chat, ViewerGroups groups, TwitchControl twitch, ActivityLog activity, TimeProvider? time = null)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, "spam-filter.json");
        (_bus, _chat, _groups, _twitch, _activity, _time) = (bus, chat, groups, twitch, activity, time ?? TimeProvider.System);
        Reload();
    }

    public event Action? Changed;

    public SpamFilterSettings Settings { get { lock (_gate) return Copy(_settings); } }

    /// <summary>How many messages a rule caught this session.</summary>
    public int Caught(string ruleId) { lock (_gate) return _caught.GetValueOrDefault(ruleId); }

    public void Save(SpamFilterSettings settings)
    {
        var clean = Copy(settings);
        foreach (var r in clean.Rules)
        {
            r.Name = string.IsNullOrWhiteSpace(r.Name) ? SpamPresets.KindName(r.Kind) : r.Name.Trim();
            r.Words = r.Words.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            r.Audience = r.Audience.Where(a => a.Action != SpamAudience.Catch && a.Who.Length > 0).ToList();
            r.Replacement = Voice.SpeechQueue.Readable(r.Replacement ?? "");
            if (r.Ladder.Count == 0) r.Ladder.Add(new SpamStep());
            r.StrikeResetMinutes = Math.Clamp(r.StrikeResetMinutes, 1, 1440);
            foreach (var s in r.Ladder) s.Seconds = Math.Clamp(s.Seconds, 1, 1209600);
        }
        lock (_gate) { _settings = clean; AtomicFile.WriteJson(_path, clean); }
        Raise();
    }

    public void Reload()
    {
        try
        {
            var read = File.Exists(_path) ? AtomicFile.ReadJson<SpamFilterSettings>(_path) : null;
            lock (_gate) _settings = read ?? new SpamFilterSettings();
        }
        catch (JsonException ex) { _activity.Error("spam", $"Services/spam-filter.json could not be read, so the spam filter uses its starter rules: {ex.Message}"); }
        Raise();
    }

    // ------------------------------------------------------------------ checking

    /// <summary>
    /// The speech queue's screen, for rules set to Voice or Both: null when the text is fine,
    /// else the text with the words left out, bleeped or replaced, or a skip naming the rule. Names are the
    /// viewer's: a rule on Closer match takes the whole name out when it has a listed word in it.
    /// </summary>
    public Voice.SpeechScreen? ScreenSpeech(string text, params string?[] names)
    {
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        return s.Enabled ? ScreenSpeech(s.Rules, text, names) : null;
    }

    public static Voice.SpeechScreen? ScreenSpeech(IEnumerable<SpamRule> rules, string text, params string?[] names)
    {
        var pieces = new List<Voice.SpeechPiece> { new(text, false) };
        var changed = false;
        foreach (var rule in rules.Where(r => r.Enabled && r.ForVoice))
        {
            var closer = Closer(rule);
            if (!pieces.Any(p => !p.Bleep && (closer?.Has(p.Text, names) ?? Check(rule, p.Text) is not null))) continue;
            if (rule.VoiceAction == SpamVoiceAction.Skip || !rule.CanCutWords) return new Voice.SpeechScreen(rule.Name, Array.Empty<Voice.SpeechPiece>());
            var next = new List<Voice.SpeechPiece>();
            foreach (var p in pieces)
            {
                if (p.Bleep) { next.Add(p); continue; }
                next.AddRange(closer is null ? Cut(rule, p.Text) : Cut(rule, closer, p.Text, names));
            }
            pieces = next;
            changed = true;
        }
        if (!changed) return null;
        // Neighbouring text pieces join up; empty ones go.
        var tidy = new List<Voice.SpeechPiece>();
        foreach (var p in pieces)
        {
            var t = p.Bleep ? p.Text : System.Text.RegularExpressions.Regex.Replace(p.Text, @"\s+", " ").Trim();
            if (!p.Bleep && t.Length == 0) continue;
            if (!p.Bleep && tidy.Count > 0 && !tidy[^1].Bleep) tidy[^1] = new(tidy[^1].Text + " " + t, false);
            else tidy.Add(p with { Text = t });
        }
        return new Voice.SpeechScreen(null, tidy);
    }

    /// <summary>
    /// A viewer's name as it may be shown on stream while their message is read (speaker.txt, the captions
    /// data): cleaned by the rules for speech that are on Closer match.
    /// </summary>
    public string CleanName(string name, string? login)
    {
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        if (!s.Enabled) return name;
        foreach (var rule in s.Rules.Where(r => r.Enabled && r.ForVoice))
            if (Closer(rule) is { } closer) name = closer.Replace(name, rule.VoiceAction == SpamVoiceAction.Replace ? rule.Replacement : BleepText, name, login);
        return name;
    }

    /// <summary>Would any rule that is on, for chat or voice, act on this text? For old messages Simulate chat may show again. Changes nothing.</summary>
    public bool Catches(string text)
    {
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        return s.Enabled && s.Rules.Any(r => r.Enabled && Check(r, text) is not null);
    }

    /// <summary>A word rule is on for speech. CPH.TtsSpeak asks before it promises to filter.</summary>
    public bool FiltersSpeechWords { get { lock (_gate) return _settings.Enabled && _settings.Rules.Any(r => r.Enabled && r.ForVoice && r.IsWordList && r.Words.Count > 0); } }

    const string BleepText = "****";
    static Voice.SpeechPiece BleepFor(SpamRule rule) => new(BleepText, true, string.IsNullOrWhiteSpace(rule.BleepSound) ? null : rule.BleepSound.Trim());

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<string>, WordMatcher> Matchers = new();
    /// <summary>The rule's closer matcher, kept with its list, or null when it matches the usual way.</summary>
    static WordMatcher? Closer(SpamRule rule) => rule.CloserMatch && rule.IsWordList ? Matchers.GetValue(rule.Words, w => new WordMatcher(w)) : null;

    static IEnumerable<Voice.SpeechPiece> Cut(SpamRule rule, WordMatcher closer, string text, string?[] names)
    {
        if (rule.VoiceAction != SpamVoiceAction.Bleep)
        {
            var said = closer.Replace(text, rule.VoiceAction == SpamVoiceAction.Replace ? rule.Replacement : "", names);
            if (said.Any(char.IsLetterOrDigit)) yield return new(said, false);   // else nothing but punctuation is left
            yield break;
        }
        var at = 0;
        var bleeped = false;
        foreach (var (start, end) in closer.Find(text, names))
        {
            if (text[at..start] is var between && between.Any(char.IsLetterOrDigit)) { yield return new(between, false); bleeped = false; }
            if (!bleeped) yield return BleepFor(rule);
            (at, bleeped) = (end, true);
        }
        if (text[at..].Any(char.IsLetterOrDigit)) yield return new(text[at..], false);
    }

    /// <summary>
    /// Splits text around what breaks a word rule. Words are checked one at a time and in runs of
    /// up to six, so phrases and spaced-out letters (s h i t) are found too.
    /// </summary>
    static IEnumerable<Voice.SpeechPiece> Cut(SpamRule rule, string text)
    {
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bad = new bool[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
            for (var len = 1; len <= 6 && i + len <= tokens.Length; len++)
                if (Check(rule, string.Join(' ', tokens, i, len)) is not null)
                {
                    // The shortest run that breaks it starting here is the part to cut, unless it
                    // still breaks without this word: then the run starts later.
                    if (len > 1 && Check(rule, string.Join(' ', tokens, i + 1, len - 1)) is not null) break;
                    for (var k = i; k < i + len; k++) bad[k] = true;
                    break;
                }
        var sb = new StringBuilder();
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!bad[i]) { sb.Append(tokens[i]).Append(' '); continue; }
            var first = i == 0 || !bad[i - 1];
            if (rule.VoiceAction == SpamVoiceAction.Replace) { if (first) sb.Append(rule.Replacement).Append(' '); continue; }
            if (sb.Length > 0) { yield return new(sb.ToString(), false); sb.Clear(); }
            if (first && rule.VoiceAction == SpamVoiceAction.Bleep) yield return BleepFor(rule);
        }
        if (sb.Length > 0) yield return new(sb.ToString(), false);
    }

    /// <summary>The ChatHub screen: true means the message was caught and must not reach recipes.</summary>
    public async Task<bool> ScreenAsync(ChatMessage message, CancellationToken ct)
    {
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        if (!s.Enabled) return false;
        var who = message.Author;
        if (who.HasRole(Roles.Broadcaster) || who.HasRole(Roles.Moderator) || _chat.BotLogins.Contains(who.Login)) return false;

        var now = _time.GetUtcNow();
        var repeats = RememberText(message, now);
        foreach (var rule in s.Rules.Where(r => r.Enabled && r.ForChat))
        {
            var match = Check(rule, message.Text, repeats);
            if (match is null) continue;
            var (action, because) = await DecideAsync(rule, message, ct).ConfigureAwait(false);
            if (action == SpamAudience.Allow) continue;
            await ActAsync(new SpamVerdict(rule, match, action, because), message, now, ct).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    /// <summary>The Spam filter page's test box: which rule, if any, catches this text from this kind of viewer. Changes nothing.</summary>
    public SpamVerdict? Test(string text, SpamTester from, IEnumerable<SpamRule>? rules = null)
    {
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        var actor = new Actor("twitch", "test", "test", "Test", from.Roles);
        foreach (var rule in (rules ?? s.Rules).Where(r => r.Enabled && r.ForChat))
        {
            var match = Check(rule, text, 1);
            if (match is null) continue;
            var (action, because) = Decide(rule, actor, from.Following);
            if (action == SpamAudience.Allow) continue;
            return new SpamVerdict(rule, match, action, because);
        }
        return null;
    }

    /// <summary>What in <paramref name="text"/> breaks the rule, or null. <paramref name="repeats"/> is how many times this viewer sent it lately, this one included.</summary>
    public static string? Check(SpamRule rule, string text, int repeats = 1)
    {
        switch (rule.Kind)
        {
            case SpamKind.Phrases:
            case SpamKind.SwearWords:
                if (Closer(rule) is { } closer)
                    return closer.Has(text) ? rule.Words.FirstOrDefault(w => new WordMatcher([w]).Has(text)) ?? rule.Name : null;
                return FindWord(text, rule.Words, phrases: rule.Kind == SpamKind.Phrases);
            case SpamKind.Links:
                foreach (Match m in LinkPattern.Matches(text))
                    if (!rule.Words.Any(site => SiteAllows(site, m.Value))) return m.Value;
                return null;
            case SpamKind.Caps:
            {
                var letters = text.Where(char.IsLetter).ToList();
                if (letters.Count < 12) return null;
                var share = letters.Count(char.IsUpper) * 100 / letters.Count;
                return share >= Math.Max(1, rule.Threshold) ? $"{share}% capital letters" : null;
            }
            case SpamKind.PixelArt:
            {
                var visible = text.Count(c => !char.IsWhiteSpace(c));
                var art = text.Count(IsArt);
                if (art < 8 || visible == 0) return null;
                var share = art * 100 / visible;
                return share >= Math.Max(1, rule.Threshold) ? $"{share}% pixel art characters" : null;
            }
            case SpamKind.Repeat:
                return repeats >= Math.Max(2, rule.Threshold) ? $"the same message {repeats} times" : null;
            case SpamKind.Emotes:
            {
                var top = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).GroupBy(w => w).MaxBy(g => g.Count());
                return top is not null && top.Count() >= Math.Max(2, rule.Threshold) ? $"{top.Key} {top.Count()} times" : null;
            }
        }
        return null;
    }

    /// <summary>The kindest row the viewer fits; nobody listed means Catch.</summary>
    public (SpamAudience Action, string? Because) Decide(SpamRule rule, Actor who, bool following)
    {
        var best = (Action: SpamAudience.Catch, Because: (string?)null);
        foreach (var row in rule.Audience)
        {
            var fits = row.Who.Equals(AudienceFollowers, StringComparison.OrdinalIgnoreCase) ? following
                : row.Who.Equals(AudienceNotFollowing, StringComparison.OrdinalIgnoreCase) ? !following
                : _groups.IsIn(who, row.Who);
            if (fits && row.Action > best.Action) best = (row.Action, row.Who);
        }
        return best;
    }

    async Task<(SpamAudience, string?)> DecideAsync(SpamRule rule, ChatMessage message, CancellationToken ct)
    {
        // Groups first: when one already lets them off, there is no need to ask Twitch.
        var groupsOnly = Decide(rule, message.Author, following: false);
        var needsFollow = rule.Audience.Any(a => a.Action > groupsOnly.Action
            && (a.Who.Equals(AudienceFollowers, StringComparison.OrdinalIgnoreCase) || a.Who.Equals(AudienceNotFollowing, StringComparison.OrdinalIgnoreCase)));
        if (!needsFollow) return groupsOnly;
        return Decide(rule, message.Author, await FollowsAsync(message, ct).ConfigureAwait(false));
    }

    async Task<bool> FollowsAsync(ChatMessage message, CancellationToken ct)
    {
        var who = message.Author;
        if (message.Simulated || message.Platform != "twitch") return false;
        var key = who.Platform + "|" + who.UserId;
        var now = _time.GetUtcNow();
        lock (_gate)
            if (_follows.TryGetValue(key, out var known) && known.Until > now) return known.Following;

        string? problem = null;
        var following = false;
        if (_twitch.Execute is not { } run) problem = "Twitch is not signed in";
        else
        {
            try
            {
                var got = await run("twitch.follow-age", new Dictionary<string, string> { ["user"] = who.Login }, ct).ConfigureAwait(false);
                following = got.TryGetValue("followedAt", out var at) && !string.IsNullOrEmpty(at);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { problem = ex.Message; }
        }
        if (problem is not null)
        {
            if (!_warnedFollow) _activity.Warn("spam", $"The spam filter could not check who follows you ({problem}), so it treats viewers as not following. Sign in to Twitch on the Twitch page to fix it.");
            _warnedFollow = true;
            return false;
        }
        // Followers stay known for an hour; someone not following may follow any moment, so ask again sooner.
        lock (_gate) _follows[key] = (following, now + (following ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(5)));
        return following;
    }

    int RememberText(ChatMessage message, DateTimeOffset now)
    {
        var key = (message.Simulated ? "sim|" : "") + message.Platform + "|" + message.Author.UserId;
        var text = Normalize(message.Text);
        SpamFilterSettings s;
        lock (_gate) s = _settings;
        var window = TimeSpan.FromSeconds(Math.Max(1, s.Rules.Where(r => r.Kind == SpamKind.Repeat).Select(r => r.WindowSeconds).DefaultIfEmpty(60).Max()));
        lock (_gate)
        {
            if (!_recent.TryGetValue(key, out var list)) _recent[key] = list = new();
            list.RemoveAll(x => now - x.At > window);
            list.Add((text, now));
            return list.Count(x => x.Text == text);
        }
    }

    // ------------------------------------------------------------------ acting

    async Task ActAsync(SpamVerdict v, ChatMessage message, DateTimeOffset now, CancellationToken ct)
    {
        var who = message.Author;
        var rule = v.Rule;
        int strike = 0;
        SpamStep step;
        if (v.Action == SpamAudience.Warn)
            step = new SpamStep { Action = SpamAction.Delete, Say = rule.WarnText };
        else
        {
            lock (_gate)
            {
                var key = (message.Simulated ? "sim|" : "") + rule.Id + "|" + who.Platform + "|" + who.UserId;
                if (!_strikes.TryGetValue(key, out var list)) _strikes[key] = list = new();
                list.RemoveAll(t => now - t > TimeSpan.FromMinutes(rule.StrikeResetMinutes));
                list.Add(now);
                strike = list.Count;
            }
            var ladder = rule.Ladder.Count > 0 ? rule.Ladder : new List<SpamStep> { new() };
            step = ladder[Math.Min(strike, ladder.Count) - 1];
        }
        lock (_gate) _caught[rule.Id] = _caught.GetValueOrDefault(rule.Id) + 1;

        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["user"] = who.DisplayName, ["userName"] = who.Login, ["message"] = message.Text, ["msgId"] = message.Id,
            ["spamRule"] = rule.Name, ["spamMatch"] = v.Match, ["spamStrike"] = strike, ["spamAction"] = ActionText(step, v.Action),
        };
        var done = ActionText(step, v.Action);
        var strikeText = v.Action == SpamAudience.Warn ? $"warned ({v.Because} are only warned)" : $"strike {strike}";
        var failed = await RunAsync(step, message, ct).ConfigureAwait(false);
        if (failed is null)
            _activity.Info("spam", $"Spam filter: {rule.Name} caught {who.DisplayName} ({v.Match}), {strikeText}: {done}.", data: vars, simulated: message.Simulated);
        else
            _activity.Error("spam", $"Spam filter: {rule.Name} caught {who.DisplayName} ({v.Match}), {strikeText}, but could not {Verb(step.Action)}: {failed}", data: vars, simulated: message.Simulated);

        if (step.Say is { Length: > 0 } say)
        {
            var sent = await _chat.SendAsync(message.Platform, message.Channel, Template.Render(say, vars), null, message.Simulated, ct).ConfigureAwait(false);
            if (!sent.Ok) _activity.Warn("spam", $"Spam filter could not tell {who.DisplayName} why: {sent.Error}", simulated: message.Simulated);
        }
        Raise();

        await _bus.PublishAsync(new ShowEvent
        {
            Id = message.Id + ":spam",
            Source = message.Platform,
            Type = CaughtEvent,
            At = message.At,
            Actor = who,
            Channel = message.Channel,
            Text = message.Text,
            Simulated = message.Simulated,
            Data = vars,
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Null when it worked (or was simulated), else what went wrong.</summary>
    async Task<string?> RunAsync(SpamStep step, ChatMessage message, CancellationToken ct)
    {
        if (message.Simulated) return null;
        if (message.Platform != "twitch") return $"Cuetra cannot moderate {message.Platform} chat yet";
        if (_twitch.Execute is not { } run) return "Twitch is not signed in. Sign in on the Twitch page with a moderator account";
        var reason = string.IsNullOrWhiteSpace(step.Reason) ? "Spam filter" : step.Reason!;
        var (kind, args) = step.Action switch
        {
            SpamAction.Timeout => ("twitch.timeout", new Dictionary<string, string> { ["user"] = message.Author.Login, ["seconds"] = step.Seconds.ToString(CultureInfo.InvariantCulture), ["reason"] = reason }),
            SpamAction.Ban => ("twitch.ban", new Dictionary<string, string> { ["user"] = message.Author.Login, ["reason"] = reason }),
            SpamAction.TwitchWarning => ("twitch.warn", new Dictionary<string, string> { ["user"] = message.Author.Login, ["reason"] = reason }),
            _ => ("twitch.delete-message", new Dictionary<string, string> { ["message"] = message.Id }),
        };
        try
        {
            await run(kind, args, ct).ConfigureAwait(false);
            // A Twitch warning leaves the message up, so it goes too.
            if (step.Action == SpamAction.TwitchWarning)
                await run("twitch.delete-message", new Dictionary<string, string> { ["message"] = message.Id }, ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ex.Message; }
    }

    public static string ActionText(SpamStep step, SpamAudience action = SpamAudience.Catch) => action == SpamAudience.Warn ? "removed the message" : step.Action switch
    {
        SpamAction.Timeout => $"timed out for {Duration(step.Seconds)}",
        SpamAction.Ban => "banned",
        SpamAction.TwitchWarning => "sent a Twitch warning and removed the message",
        _ => "removed the message",
    };

    static string Verb(SpamAction a) => a switch
    {
        SpamAction.Timeout => "time them out", SpamAction.Ban => "ban them", SpamAction.TwitchWarning => "warn them", _ => "remove the message",
    };

    static string Duration(int seconds) => seconds % 3600 == 0 ? $"{seconds / 3600}h" : seconds % 60 == 0 ? $"{seconds / 60}m" : $"{seconds}s";

    // ------------------------------------------------------------------ text tricks

    static readonly Regex LinkPattern = new(
        @"\b(?:https?://\S+|www\.\S+|[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|tv|gg|io|co|ly|me|xyz|ru|info|link|live|app|dev|uk|de|shop|site|online|store|top|club|fun)\b(?:/\S*)?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string Bare(string url)
    {
        var u = url.Trim().ToLowerInvariant().TrimEnd('.', ',', '!', '?', ')');
        foreach (var p in new[] { "https://", "http://" }) if (u.StartsWith(p)) u = u[p.Length..];
        return u.StartsWith("www.") ? u[4..] : u;
    }

    static bool SiteAllows(string site, string link)
    {
        var s = Bare(site).TrimEnd('/');
        var l = Bare(link);
        if (s.Length == 0) return false;
        if (l == s || l.StartsWith(s + "/") || l.StartsWith(s + "?")) return true;
        // A bare site also allows its subdomains: twitch.tv allows clips.twitch.tv.
        var host = l.Split('/', '?')[0];
        return !s.Contains('/') && host.EndsWith("." + s);
    }

    static bool IsArt(char c) => c is >= '\u2800' and <= '\u28FF' or >= '\u2500' and <= '\u259F' or >= '\u25A0' and <= '\u25FF';

    static readonly Dictionary<char, char> Leet = new()
    {
        ['0'] = 'o', ['1'] = 'i', ['3'] = 'e', ['4'] = 'a', ['5'] = 's', ['7'] = 't', ['8'] = 'b', ['@'] = 'a', ['$'] = 's', ['!'] = 'i', ['|'] = 'l', ['+'] = 't',
    };

    /// <summary>Lower case, leetspeak undone (sh1t, $hit), accents dropped, anything else a single space.</summary>
    public static string Normalize(string text)
    {
        var chars = text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray();
        var sb = new StringBuilder(chars.Length);
        for (var i = 0; i < chars.Length; i++)
        {
            var c = char.ToLowerInvariant(chars[i]);
            // Digits always read as letters; a symbol only when a letter or digit follows, so "shit!" ends in t, not i.
            if (Leet.TryGetValue(c, out var l) && (char.IsDigit(c) || i + 1 < chars.Length && char.IsLetterOrDigit(chars[i + 1]))) c = l;
            if (!char.IsLetter(c)) c = ' ';
            if (c == ' ' && (sb.Length == 0 || sb[^1] == ' ')) continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    /// <summary>The message's words, with runs of single letters joined (s h i t is one word).</summary>
    static List<string> Words(string normalized)
    {
        var words = new List<string>();
        var run = new StringBuilder();
        foreach (var w in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.Length == 1) { run.Append(w); continue; }
            if (run.Length > 0) { words.Add(Squeeze(run.ToString())); run.Clear(); }
            words.Add(w);
        }
        if (run.Length > 0) words.Add(Squeeze(run.ToString()));
        return words;
    }

    static string Squeeze(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
        return sb.ToString();
    }

    static string? FindWord(string text, IEnumerable<string> list, bool phrases)
    {
        var words = Words(Normalize(text));
        var joined = " " + string.Join(' ', words) + " ";
        var squeezed = Squeeze(joined);
        foreach (var entry in list)
        {
            var prefix = entry.EndsWith('*');
            var target = Normalize(prefix ? entry[..^1] : entry);
            if (target.Length == 0) continue;
            var end = prefix ? "" : " ";
            if (target.Contains(' ') || phrases)
            {
                if (joined.Contains(" " + target + end) || squeezed.Contains(" " + Squeeze(target) + end)) return entry;
            }
            else if (words.Any(w => Fits(w, target, prefix))) return entry;
        }
        return null;
    }

    /// <summary>The word is the target, or the target stretched out (shiiit). A shorter word never counts, so "as" is not "ass".</summary>
    static bool Fits(string word, string target, bool prefix)
    {
        if (prefix ? word.StartsWith(target) : word == target) return true;
        if (word.Length <= target.Length) return false;
        var (w, t) = (Squeeze(word), Squeeze(target));
        return prefix ? w.StartsWith(t) : w == t;
    }

    static SpamFilterSettings Copy(SpamFilterSettings s) =>
        JsonSerializer.Deserialize<SpamFilterSettings>(JsonSerializer.Serialize(s, Json.Pretty), Json.Pretty)!;

    void Raise() { try { Changed?.Invoke(); } catch { } }
}

/// <summary>The rules a new spam filter starts with, and the presets the page's Add rule menu offers.</summary>
public static class SpamPresets
{
    public static string KindName(SpamKind k) => k switch
    {
        SpamKind.Phrases => "Words and phrases",
        SpamKind.Links => "Links",
        SpamKind.Caps => "All caps",
        SpamKind.Repeat => "Same message again",
        SpamKind.PixelArt => "Pixel art",
        SpamKind.SwearWords => "Swear words",
        SpamKind.Emotes => "Emote walls",
        _ => k.ToString(),
    };

    static SpamStep Delete(string? say = null) => new() { Action = SpamAction.Delete, Say = say };
    static SpamStep Timeout(int seconds, string reason) => new() { Action = SpamAction.Timeout, Seconds = seconds, Reason = reason };
    static SpamStep Ban(string reason) => new() { Action = SpamAction.Ban, Reason = reason };
    static List<SpamAudienceEntry> Let(params (string Who, SpamAudience Action)[] rows) => rows.Select(r => new SpamAudienceEntry { Who = r.Who, Action = r.Action }).ToList();

    public static SpamRule Make(string preset) => preset switch
    {
        "Follower scams" => new SpamRule
        {
            Name = preset, Kind = SpamKind.Phrases,
            Words = { "buy followers", "cheap followers", "cheap viewers", "best viewers", "get viewers", "followers primes and viewers", "primes and viewers", "remove the space", "become famous" },
            Ladder = { Ban("Follower scam bot") },
        },
        "Links" => new SpamRule
        {
            Name = preset, Kind = SpamKind.Links, Words = { "clips.twitch.tv" },
            Audience = Let(("Subscribers", SpamAudience.Allow), ("VIPs", SpamAudience.Allow), (SpamFilter.AudienceFollowers, SpamAudience.Warn)),
            Ladder = { Delete("@%user%, ask a mod before posting links."), Timeout(600, "Links"), Ban("Link spam") },
            WarnText = "@%user%, ask a mod before posting links.",
        },
        "All caps" => new SpamRule
        {
            Name = preset, Kind = SpamKind.Caps, Threshold = 70,
            Audience = Let(("VIPs", SpamAudience.Allow)),
            Ladder = { Delete("@%user%, easy on the caps."), Timeout(60, "All caps") },
        },
        "Same message again" => new SpamRule
        {
            Name = preset, Kind = SpamKind.Repeat, Threshold = 3, WindowSeconds = 60,
            Ladder = { Delete("@%user%, no need to say it again."), Timeout(300, "Repeating messages") },
        },
        "Pixel art" => new SpamRule
        {
            Name = preset, Kind = SpamKind.PixelArt, Threshold = 30,
            Ladder = { Delete(), Timeout(600, "Pixel art spam"), Ban("Pixel art spam") },
        },
        "Swear words: mild" => new SpamRule
        {
            Name = preset, Kind = SpamKind.SwearWords, Enabled = false,
            Words = { "damn", "crap", "piss*", "bloody", "arse", "bollocks", "wtf" },
            Audience = Let(("Subscribers", SpamAudience.Allow), ("VIPs", SpamAudience.Allow), (SpamFilter.AudienceFollowers, SpamAudience.Warn)),
            Ladder = { Delete("@%user%, keep it clean please.") },
            WarnText = "@%user%, keep it clean please.",
        },
        "Swear words: strong" => new SpamRule
        {
            Name = preset, Kind = SpamKind.SwearWords, Enabled = false,
            Words = { "fuck*", "motherfuck*", "shit*", "bitch*", "cunt*", "asshole*", "bastard*", "dick", "dickhead", "twat", "wanker" },
            Audience = Let(("VIPs", SpamAudience.Warn)),
            Ladder = { Delete("@%user%, keep it clean please."), Timeout(600, "Swearing"), Timeout(3600, "Swearing") },
            WarnText = "@%user%, keep it clean please.",
        },
        // Starts empty on purpose: you decide which words go here.
        "Slurs" => new SpamRule
        {
            Name = preset, Kind = SpamKind.SwearWords, Enabled = false,
            Ladder = { Ban("Slur") },
        },
        "Emote walls" => new SpamRule
        {
            Name = preset, Kind = SpamKind.Emotes, Threshold = 10,
            Audience = Let(("Subscribers", SpamAudience.Allow)),
            Ladder = { Delete("@%user%, one or two is plenty."), Timeout(60, "Emote wall") },
        },
        _ => throw new ArgumentException($"There is no spam preset called {preset}."),
    };

    public static readonly IReadOnlyList<string> Names =
        new[] { "Follower scams", "Links", "All caps", "Same message again", "Pixel art", "Swear words: mild", "Swear words: strong", "Slurs", "Emote walls" };

    /// <summary>A new filter: every preset, with only follower scams and pixel art on, so nothing surprising happens on day one.</summary>
    public static List<SpamRule> Defaults() => Names.Select(n =>
    {
        var r = Make(n);
        r.Enabled = n is "Follower scams" or "Pixel art";
        return r;
    }).ToList();
}
