using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

public enum SpeechStatus { Waiting, Making, Speaking, Done, Failed, Skipped, Cleared }

/// <summary>What to say, who it is from and where it came from.</summary>
/// <param name="Voice">A voice's name from the Voice page, or part of a Windows voice's name. Empty uses the default voice.</param>
/// <param name="Origin">Where it came from, for the queue: "typed here", "Speak step in Welcome", "!say".</param>
/// <param name="SpeedChange">Added to the voice's own speed.</param>
/// <param name="VolumePercent">Scales the voice's own volume.</param>
/// <param name="PitchChange">Added to the voice's own pitch.</param>
/// <param name="Device">Where it plays: null for the voice's own output (or Output's), "preview" for the preview output, or a device's name.</param>
/// <param name="Priority">Wait in line, go next, or interrupt what is speaking.</param>
/// <param name="UseFilter">False skips the spam filter's Voice rules for this message.</param>
/// <param name="From">What kind of thing asked, for trigger filters: one of SpeechFrom's values.</param>
/// <param name="Login">The viewer's login, for their viewer voice. Who (the display name) is also tried.</param>
/// <param name="Roles">The viewer's roles, for role voices.</param>
public sealed record SpeechAsk(string Text, string? Voice = null, string? Who = null, string? Platform = null, string? Origin = null, int SpeedChange = 0, int VolumePercent = 100,
    int PitchChange = 0, string? Device = null, SpeechPriority Priority = SpeechPriority.Normal, bool UseFilter = true, string? From = null,
    string? Login = null, IReadOnlyList<string>? Roles = null, IReadOnlyList<AudioFilter>? Filters = null, string? Batch = null);

/// <summary>Normal waits its turn; Next goes before everything waiting; Now also stops what is speaking.</summary>
public enum SpeechPriority { Normal, Next, Now }

/// <summary>What asked for a message to be read, for Voice trigger filters.</summary>
public static class SpeechFrom
{
    public const string SpeakPage = "speak page", Recipe = "recipe", Ai = "ai reply", Script = "script", Replay = "replay", Chat = "chat";
    public static readonly string[] All = [SpeakPage, Chat, Recipe, Ai, Script, Replay];
    public const string PreviewDevice = "preview";
    /// <summary>How the step editor names the stream and preview outputs in Plays on.</summary>
    public const string StreamOutput = "Stream output", PreviewOutput = "Preview output";
}

/// <summary>A stretch of text after the spam filter: words to say, or a bleep (a sound's name in Sound plays that instead of the tone).</summary>
public sealed record SpeechPiece(string Text, bool Bleep, string? Sound = null);

/// <summary>What the spam filter made of text about to be read: skip it (naming the rule), or say these pieces.</summary>
public sealed record SpeechScreen(string? SkipRule, IReadOnlyList<SpeechPiece> Pieces);

/// <summary>One voice's stretch of a message.</summary>
public sealed class SpeechPart
{
    internal SpeechPart(VoiceAlias voice, string text, string why, bool bleep = false, VoiceSound? sound = null) { Voice = voice; Text = text; Said = text; Why = why; IsBleep = bleep; Sound = sound; }
    public VoiceAlias Voice { get; internal set; }
    /// <summary>The voice to use when this one cannot speak. Set when the voice is a viewer's or a role's.</summary>
    internal VoiceAlias? Fallback { get; init; }
    /// <summary>A sound effect that plays here: from a [sound] tag, or in place of words the spam filter took out.</summary>
    public VoiceSound? Sound { get; }
    public string Text { get; }
    /// <summary>What the voice is given to say: Text with the rules on Voice > Pronunciation applied.</summary>
    public string Said { get; internal set; }
    /// <summary>A bleep tone in place of words the spam filter took out.</summary>
    public bool IsBleep { get; }
    /// <summary>Filters [filter] tags turned on for this stretch, like [echo]. They run after the voice's own and the message's.</summary>
    public IReadOnlyList<AudioFilter> TagFilters { get; init; } = [];
    /// <summary>Why this voice, like "the [Plankton] tag" or "the default voice".</summary>
    public string Why { get; internal set; }
    public SpeechStatus Status { get; internal set; } = SpeechStatus.Waiting;
    /// <summary>The audio once it has played, for Replay and Save audio.</summary>
    public SpeechAudio? Recording { get; internal set; }
    internal Task<SpeechAudio>? Audio;
    /// <summary>For a sound: the file picked this time, empty for a pause.</summary>
    public string? SoundFile { get; internal set; }
    /// <summary>For a sound: why it could not play its file, so it kept quiet instead.</summary>
    public string? SoundProblem { get; internal set; }
    /// <summary>For a sound: the pitch and speed it played at this time, in semitones.</summary>
    public double SoundPitch { get; internal set; }
    /// <summary>For a sound: the speed it played at this time, in percent.</summary>
    public double SoundSpeed { get; internal set; } = 100;
    public bool IsPause { get; internal set; }
}

/// <summary>A message in the queue or history.</summary>
public sealed class SpeechMessage
{
    internal SpeechMessage(string id, string text, SpeechAsk ask, DateTimeOffset created, IReadOnlyList<SpeechPart> parts)
    {
        Id = id; Text = text; Who = ShownWho = ask.Who; Platform = ask.Platform; Origin = ask.Origin; Created = created; Parts = parts;
        From = ask.From ?? SpeechFrom.Recipe; Device = ask.Device; Filters = ask.Filters; Batch = ask.Batch;
        if (PracticeScope.Current is { } scope) { Practice = true; PracticeRun = scope.Token; }
    }
    /// <summary>Asked for by a run set off from simulated chat. You hear it, but the events it raises are simulated too.</summary>
    public bool Practice { get; private set; }
    /// <summary>Cancelled when Simulate chat is turned off, for what its events set off.</summary>
    internal CancellationToken PracticeRun { get; private set; }
    internal SpeechMessage As(SpeechMessage original)
    {
        if (original.Practice) (Practice, PracticeRun) = (true, original.PracticeRun);
        return this;
    }
    /// <summary>Audio filters from the Speak step, run on every part after the voice's or sound's own.</summary>
    internal IReadOnlyList<AudioFilter>? Filters { get; }
    /// <summary>What asked for it: one of SpeechFrom's values.</summary>
    public string From { get; }
    /// <summary>The one Speak step that queued it, so that step can wait for all of its own messages. Null for others.</summary>
    public string? Batch { get; }
    /// <summary>Where it plays when set: "preview" or a device's name. Null uses the voice's own output.</summary>
    public string? Device { get; }
    public string Id { get; }
    public string Text { get; }
    public string? Who { get; }
    /// <summary>Who, as shown on stream: a name the spam filter would take out is cleaned like the message.</summary>
    public string? ShownWho { get; internal set; }
    public string? Platform { get; }
    public string? Origin { get; }
    public DateTimeOffset Created { get; }
    public IReadOnlyList<SpeechPart> Parts { get; }
    public SpeechStatus Status { get; internal set; } = SpeechStatus.Waiting;
    public string? Error { get; internal set; }
    /// <summary>Set on a replay: the message it plays again.</summary>
    public string? ReplayOf { get; internal set; }
    public bool CanReplay => Parts.Count > 0 && Parts.All(p => p.Recording is not null);
    /// <summary>The voices it uses, like "Plankton + Spongebob".</summary>
    public string Voices => string.Join(" + ", Parts.Select(p => p.Voice.Name).Distinct());
    public bool IsOpen => Status is SpeechStatus.Waiting or SpeechStatus.Making or SpeechStatus.Speaking;
    /// <summary>Completes when it has been said, skipped or cleared. Faults when it failed.</summary>
    public Task Spoken => Done.Task;

    internal readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly CancellationTokenSource Cancel = new();
}

/// <summary>
/// The speech queue: messages play one at a time, in the order they came in. Audio is made ahead,
/// two clips at a time, so the next one is ready when the last ends. Pause stops at once and goes
/// on from the same spot; Pause after this lets the current message finish. Every change raises
/// Changed, and started, finished, queued and failed go out as Cuetra events for triggers.
/// </summary>
public sealed class SpeechQueue : IAsyncDisposable
{
    public const int MaxLength = 1000;
    /// <summary>How many messages the history keeps.</summary>
    public const int HistorySize = 200;
    /// <summary>How many recent messages keep their audio for Replay.</summary>
    public const int RecordingsKept = 50;

    public const string Source = "cuetra";
    public const string QueuedType = "voice.queued";
    public const string StartedType = "voice.started";
    public const string FinishedType = "voice.finished";
    public const string FailedType = "voice.failed";
    public const string SkippedType = "voice.skipped";
    public const string EmptiedType = "voice.emptied";
    public const string PausedType = "voice.paused";
    public const string ResumedType = "voice.resumed";
    public const string ServiceProblemType = "voice.serviceProblem";
    public const string SoundStartedType = "voice.soundStarted";
    public const string SoundFinishedType = "voice.soundFinished";
    public const string SoundFailedType = "voice.soundFailed";
    public const string SoundCancelledType = "voice.soundCancelled";

    static readonly Regex Links = new(@"\b(?:https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    readonly VoiceStore _voices;
    readonly ActivityLog _activity;
    readonly Func<string, Dictionary<string, object?>, Task> _publish;
    readonly TimeProvider _time;
    readonly Dictionary<string, ISpeechEngine> _engines = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    readonly List<SpeechMessage> _all = new();          // oldest first
    readonly SemaphoreSlim _signal = new(0);
    readonly SemaphoreSlim _makers = new(2);
    readonly CancellationTokenSource _stop = new();
    readonly Task _loop;
    TaskCompletionSource _resumed = NewGate(open: true);
    SpeechMessage? _current;
    SpeechPart? _currentPart;
    IPlayback? _playing;
    bool _paused, _pauseAfter;
    // A Play sound that waits holds the next voice until the sound ends. The voice is still made meanwhile.
    int _speechHolds;
    TaskCompletionSource _speechHold = NewGate(open: true);
    // Something was queued since the queue last emptied, for Queue emptied.
    bool _busy;
    // When the current clip started, and how long it has been paused since, for Position.
    DateTimeOffset _clipStart;
    DateTimeOffset? _pauseStart;
    TimeSpan _pausedFor;
    int _next;

    public SpeechQueue(VoiceStore voices, ActivityLog activity, Func<string, Dictionary<string, object?>, Task> publish, TimeProvider? time = null)
    {
        _voices = voices;
        _activity = activity;
        _publish = publish;
        _time = time ?? TimeProvider.System;
        _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised after anything in the queue changes. Not on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Where audio plays. The desktop app sets it; null means speech cannot be heard here.</summary>
    public IAudioOutput? Output { get; set; }

    /// <summary>Sees each voice and sound that plays for the show, like the PNG Tuber. Null: nobody watches.</summary>
    public IPlaybackWatcher? Watcher { get; set; }

    IPlayback Watched(IPlayback playback, SpeechAudio audio, bool sound, string? who) => Watcher?.Watch(playback, audio, sound, who) ?? playback;

    public void AddEngine(ISpeechEngine engine) { lock (_gate) _engines[engine.Id] = engine; }
    public ISpeechEngine? Engine(string id) { lock (_gate) return _engines.GetValueOrDefault(id); }
    public IReadOnlyList<ISpeechEngine> Engines { get { lock (_gate) return _engines.Values.ToList(); } }

    /// <summary>The spam filter's check on what is about to be read. Set by ShowHost.</summary>
    public Func<string, string?[], SpeechScreen?>? Screen { get; set; }
    /// <summary>A viewer's name (and login) as it may be shown on stream. Set by the host to the spam filter.</summary>
    public Func<string, string?, string>? CleanName { get; set; }
    /// <summary>The spam filter has a word rule on for speech.</summary>
    public Func<bool>? FiltersWords { get; set; }

    public bool IsPaused { get { lock (_gate) return _paused; } }
    public bool PausesAfterCurrent { get { lock (_gate) return _pauseAfter; } }
    public SpeechMessage? Current { get { lock (_gate) return _current; } }
    public SpeechPart? CurrentPart { get { lock (_gate) return _currentPart; } }

    /// <summary>Newest first: what is waiting, what is speaking, then history.</summary>
    public IReadOnlyList<SpeechMessage> Messages { get { lock (_gate) return _all.AsEnumerable().Reverse().ToList(); } }
    public int Waiting { get { lock (_gate) return _all.Count(m => m.IsOpen && m != _current); } }

    /// <summary>
    /// Waits until no message from this batch (one Speak step) is waiting or speaking, counting ones
    /// that join while it waits. Other steps' and other voices' messages are not waited for.
    /// </summary>
    public async Task WaitForBatchAsync(string batch, CancellationToken ct = default)
    {
        while (true)
        {
            List<SpeechMessage> open;
            lock (_gate) open = _all.Where(m => m.IsOpen && string.Equals(m.Batch, batch, StringComparison.Ordinal)).ToList();
            if (open.Count == 0) return;
            // A failed or skipped message counts as done here; its own step reports it.
            await Task.WhenAll(open.Select(m => m.Spoken.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)))
                .WaitAsync(ct).ConfigureAwait(false);
        }
    }
    /// <summary>What waits to be said, in the order it will play (not the one speaking now).</summary>
    public IReadOnlyList<SpeechMessage> Queued { get { lock (_gate) return _all.Where(m => m.IsOpen && m != _current).ToList(); } }

    /// <summary>About how long until everything waiting has been said, from the audio made so far.</summary>
    public TimeSpan WaitingFor
    {
        get
        {
            lock (_gate)
                return TimeSpan.FromSeconds(_all.Where(m => m.IsOpen && m != _current).SelectMany(m => m.Parts)
                    .Sum(p => p.Audio is { IsCompletedSuccessfully: true } a ? a.Result.Duration.TotalSeconds : p.Text.Length / 14.0));
        }
    }

    /// <summary>What actually gets read: links as "link", spaces tidied.</summary>
    public static string Readable(string text) => Regex.Replace(Links.Replace(text ?? "", "link"), @"\s+", " ").Trim();

    /// <summary>
    /// Puts a message in the queue and starts making its audio. Throws with what to do when it
    /// cannot be said: nothing to say, too long, or no such voice.
    /// </summary>
    public SpeechMessage Speak(SpeechAsk ask)
    {
        var (text, parts, skippedBy) = Plan(ask);
        SpeechMessage message;
        lock (_gate) message = new SpeechMessage("s" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture), skippedBy is null ? text : "(not read aloud)", ask, _time.GetUtcNow(), skippedBy is null ? parts : Array.Empty<SpeechPart>());
        if (ask is { UseFilter: true, Who: { } who } && CleanName is { } clean) message.ShownWho = clean(who, ask.Login);
        return Enqueue(message, ask, text, skippedBy, parts);
    }

    /// <summary>What a message becomes: its text as said, its parts in their voices and sounds, or the spam rule that stops it.</summary>
    (string Text, List<SpeechPart> Parts, string? SkippedBy) Plan(SpeechAsk ask)
    {
        var text = Readable(ask.Text);
        if (text.Length == 0) throw new InvalidOperationException("There is nothing to say. Check the text and the variables it uses.");
        if (text.Length > MaxLength) throw new InvalidOperationException($"{text.Length} characters is too long to read aloud; the most is {MaxLength}.");
        var (start, why) = Resolve(ask);
        start = Adjust(start, ask);
        // A viewer's or role's voice that cannot speak (uninstalled, its service gone) is read in the default voice instead.
        var spare = why is ViewerVoiceWhy or RoleVoiceWhy && _voices.Default is { } usual && usual.Id != start.Id ? Adjust(usual, ask) : null;
        var chat = _voices.All.Where(v => v.Enabled).Select(v => Adjust(v, ask)).ToList();
        var sounds = _voices.Sounds.Where(x => x.Enabled).ToList();
        text = ReplaceWords(text, sounds);
        // A viewer's message uses filter tags only when Viewer voices allows it, and never with numbers.
        var viewer = ask.Who is { Length: > 0 };
        var filterTags = viewer && !_voices.Settings.ViewerFilterTags ? null : FilterTag.All(FilterPresets);
        var segments = VoiceTags.Split(text, start, why, chat, sounds, filterTags, filterValues: !viewer, note: n => _activity.Warn("voice", n));
        if (segments.Count == 0) throw new InvalidOperationException("There is nothing to say once the voice tags are taken out.");
        var parts = new List<SpeechPart>();
        string? skippedBy = null;
        var screened = false;
        foreach (var s in segments)
        {
            if (s.Sound is { } effect) { parts.Add(new SpeechPart(s.Voice, s.Text, s.Why, sound: effect) { TagFilters = s.Filters }); continue; }
            var fallback = ReferenceEquals(s.Voice, start) ? spare : null;
            var screen = ask.UseFilter ? Screen?.Invoke(s.Text, [ask.Who, ask.Login]) : null;
            if (screen is null) { parts.Add(new SpeechPart(s.Voice, s.Text, s.Why) { Fallback = fallback, TagFilters = s.Filters }); continue; }
            screened = true;
            if (screen.SkipRule is not null) { skippedBy = screen.SkipRule; parts.Add(new SpeechPart(s.Voice, s.Text, s.Why)); break; }
            foreach (var piece in screen.Pieces)
                parts.Add(new SpeechPart(s.Voice, piece.Text, s.Why, piece.Bleep, piece.Bleep && piece.Sound is { } censor ? _voices.FindSound(censor) : null) { Fallback = fallback, TagFilters = s.Filters });
        }
        if (skippedBy is null && parts.Count == 0) skippedBy = NothingLeft;
        var rules = _voices.Pronunciations;
        if (rules.Count > 0)
            foreach (var p in parts.Where(p => p.Sound is null && !p.IsBleep)) p.Said = Pronouncer.Apply(p.Text, p.Voice, rules, _random);
        // What shows in captions and the queue is what is said, never the words taken out.
        if (screened) text = string.Join(" ", parts.Select(p => p.Text));
        return (text, parts, skippedBy);
    }

    const string NothingLeft = "the spam filter";
    static string WhySkipped(string rule) => rule == NothingLeft ? "The spam filter left nothing to say" : $"It broke the {rule} rule in Moderation";

    /// <summary>Words a sound replaces (Voice > Sounds) become its [tag], outside the tags already there.</summary>
    static string ReplaceWords(string text, IReadOnlyList<VoiceSound> sounds)
    {
        var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sounds) foreach (var w in s.CensorWords) if (w.Trim().Length > 0) words.TryAdd(w.Trim(), s.Name);
        if (words.Count == 0) return text;
        var pattern = new Regex(@"(?<!\w)(?:" + string.Join("|", words.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var pieces = Regex.Split(text, @"(\[[^\[\]\r\n]*\])");
        for (var i = 0; i < pieces.Length; i += 2) pieces[i] = pattern.Replace(pieces[i], m => " [" + words[m.Value] + "] ");
        return Readable(string.Concat(pieces));
    }

    SpeechMessage Enqueue(SpeechMessage message, SpeechAsk ask, string text, string? skippedBy, List<SpeechPart> parts)
    {
        if (skippedBy is not null)
        {
            message.Status = SpeechStatus.Skipped;
            message.Error = $"Not read aloud: {char.ToLowerInvariant(WhySkipped(skippedBy)[0])}{WhySkipped(skippedBy)[1..]}.";
            message.Done.TrySetResult();
            lock (_gate) { _all.Add(message); Trim(); }
            _activity.Info("voice", message.Error + (ask.Who is { Length: > 0 } w ? $" From {w}." : ""));
            Raise();
            var data = Data(message);
            data["speechError"] = message.Error;
            data["speechRule"] = skippedBy;
            data["speechText"] = text;
            _ = _publish(SkippedType, data);
            return message;
        }
        // Its audio starts before it joins the queue, so the player never finds a part without it.
        foreach (var part in parts) part.Audio = Observe(MakeAsync(message, part));
        SpeechMessage? interrupted = null;
        lock (_gate)
        {
            _busy = true;
            if (ask.Priority == SpeechPriority.Normal) _all.Add(message);
            else
            {
                // Before everything that waits: right after the history and what is speaking.
                var first = _all.FindIndex(m => m.IsOpen && m != _current);
                if (first < 0) _all.Add(message); else _all.Insert(first, message);
                if (ask.Priority == SpeechPriority.Now) interrupted = _current;
            }
            Trim();
        }
        _signal.Release();
        Raise();
        _ = _publish(QueuedType, Data(message));
        if (interrupted is not null) Skip();
        return message;
    }

    /// <summary>Plays a message again from its recording, without making the audio again.</summary>
    public SpeechMessage Replay(string id)
    {
        SpeechMessage again;
        lock (_gate)
        {
            var old = _all.FirstOrDefault(m => m.Id == id) ?? throw new InvalidOperationException("That message is no longer in the history.");
            if (!old.CanReplay) throw new InvalidOperationException("Its audio is gone: only the last messages that played keep theirs. Speak it again instead.");
            var parts = old.Parts.Select(p => new SpeechPart(p.Voice, p.Text, p.Why, p.IsBleep, p.Sound)
                { Audio = Task.FromResult(p.Recording!), SoundFile = p.SoundFile, SoundProblem = p.SoundProblem, IsPause = p.IsPause, SoundPitch = p.SoundPitch, SoundSpeed = p.SoundSpeed }).ToList();
            again = new SpeechMessage("s" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture), old.Text,
                new SpeechAsk(old.Text, null, old.Who, old.Platform, "replay", From: SpeechFrom.Replay), _time.GetUtcNow(), parts) { ReplayOf = old.Id, ShownWho = old.ShownWho }.As(old);
            _all.Add(again);
            _busy = true;
            Trim();
        }
        _signal.Release();
        Raise();
        return again;
    }

    /// <summary>Saves a played message as one .wav file.</summary>
    public void SaveAudio(string id, string path)
    {
        SpeechMessage m;
        lock (_gate) m = _all.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("That message is no longer in the history.");
        if (!m.CanReplay) throw new InvalidOperationException("Its audio is gone: only messages that played recently keep theirs.");
        AtomicFile.WriteAllBytes(path, SpeechAudio.Join(m.Parts.Select(p => p.Recording!).ToList()).ToWav());
    }

    /// <summary>A message in the queue or its history, by its id (%speechId%).</summary>
    public SpeechMessage? Find(string id) { lock (_gate) return _all.FirstOrDefault(m => m.Id == id.Trim()); }

    /// <summary>
    /// Makes a message's audio without playing it or queuing it, for Save speech to file: voices,
    /// [sound] tags and the spam filter work as they do when it is read aloud, with each voice's volume.
    /// </summary>
    public async Task<SpeechAudio> RenderAsync(SpeechAsk ask, CancellationToken ct = default)
    {
        var (_, parts, skippedBy) = Plan(ask);
        if (skippedBy is not null) throw new InvalidOperationException($"{WhySkipped(skippedBy)}, so it was not made.");
        var clips = new List<SpeechAudio>();
        foreach (var part in parts)
        {
            ct.ThrowIfCancellationRequested();
            if (part.Sound is { } sound) clips.Add(LoadSound(sound, ask.Who is { Length: > 0 }, extra: WithTags(ask.Filters, part)).Audio);
            else if (part.IsBleep) clips.Add(Bleep());
            else
            {
                var engine = Engine(part.Voice.Engine) ?? throw new InvalidOperationException(NoEngine(part.Voice.Engine));
                var audio = await engine.SynthesizeAsync(part.Said, part.Voice, ct).ConfigureAwait(false);
                clips.Add(Voiced(audio, part.Voice, WithTags(ask.Filters, part)).WithVolume(part.Voice.Volume));
            }
        }
        return SpeechAudio.Join(clips);
    }

    /// <summary>
    /// Plays a sound right away, over whatever is being read, outside the queue. Fires Sound played and
    /// Sound finished (or Sound failed). Returns the file it picked, empty for a pause.
    /// </summary>
    public async Task<string> PlaySoundNowAsync(VoiceSound sound, string? device, bool forViewer, string? who, CancellationToken ct = default, bool speechVolume = true)
    {
        if (Output is null) throw new InvalidOperationException("Sounds can only be heard in the desktop app on Windows.");
        var pick = await Task.Run(() => LoadSound(sound, forViewer), ct).ConfigureAwait(false);
        await PlayPickedNowAsync(sound, pick, device, who, ct, speechVolume).ConfigureAwait(false);
        return pick.File ?? "";
    }

    /// <summary>Plays a sound already picked, so a step can set %soundFile% before it starts.</summary>
    internal async Task PlayPickedNowAsync(VoiceSound sound, SoundPick pick, string? device, string? who, CancellationToken ct, bool speechVolume)
    {
        var output = Output ?? throw new InvalidOperationException("Sounds can only be heard in the desktop app on Windows.");
        // The sound can outlast the run that plays it, so its events get a scope of their own.
        using var practice = PracticeScope.Current is { } from ? PracticeScope.Enter(from.Token) : null;
        var settings = _voices.Settings;
        var data = new Dictionary<string, object?>
        {
            ["speechId"] = "", ["speechText"] = "[" + sound.Name + "]", ["speechVoice"] = "", ["speechUser"] = who ?? "", ["speechPlatform"] = "",
            ["speechOrigin"] = "", ["speechWaiting"] = Waiting, ["speechFrom"] = SpeechFrom.Recipe,
            ["soundName"] = sound.Name, ["soundFile"] = pick.File ?? "", ["soundPause"] = pick.Pause, ["soundError"] = pick.Problem ?? "",
            ["soundPitch"] = pick.Pitch, ["soundSpeed"] = pick.Speed,
        };
        // Already in Activity as a warning: it fires Sound failed and plays nothing, like it does in a message.
        if (pick.Problem is not null) { _ = _publish(SoundFailedType, data); return; }
        var where = (sound.Device is { Length: > 0 } own ? own : device) switch
        {
            null or "" => settings.SoundOutput,
            SpeechFrom.PreviewDevice => settings.PreviewDevice,
            var named => named,
        };
        _ = _publish(SoundStartedType, data);
        var playback = Watched(output.Play(pick.Audio, where, speechVolume ? settings.Volume : 100), pick.Audio, sound: true, sound.Id);
        // A recipe sound played right now takes over from the one before, like Play sound always has.
        IPlayback? before;
        lock (_gate) { before = _now; _now = playback; _nowPractice = practice is not null; }
        before?.Stop();
        var cut = false;
        using (playback)
        using (ct.Register(playback.Stop))
        {
            await playback.Finished.ConfigureAwait(false);
        }
        lock (_gate) { if (_now == playback) _now = null; else cut = true; }
        // Cut off: skipped, stopped, or another sound took over.
        _ = _publish(ct.IsCancellationRequested || cut ? SoundCancelledType : SoundFinishedType, data);
    }

    IPlayback? _now;
    bool _nowPractice;

    /// <summary>Simulate chat was turned off: what its quick actions are saying or playing stops, and what they queued goes. The rest stays.</summary>
    public void StopPractice()
    {
        // Emptying the queue raises an event. What that would set off is over before it starts.
        using var practice = PracticeScope.Enter(new CancellationToken(canceled: true));
        List<string> open;
        IPlayback? now = null;
        lock (_gate)
        {
            open = _all.Where(m => m.IsOpen && m.Practice).Select(m => m.Id).ToList();
            if (_nowPractice) (now, _now, _nowPractice) = (_now, null, false);
        }
        now?.Stop();
        foreach (var id in open) Remove(id);
    }

    /// <summary>Keeps the next queued voice from playing until the sound a recipe is waiting on ends.</summary>
    public void HoldSpeechPlayback()
    {
        lock (_gate)
        {
            if (_speechHolds++ == 0) _speechHold = NewGate(open: false);
        }
    }

    /// <summary>Lets a held voice play. The sound it waited for has ended.</summary>
    public void ReleaseSpeechPlayback()
    {
        TaskCompletionSource? open = null;
        lock (_gate)
        {
            if (_speechHolds == 0) return;
            if (--_speechHolds == 0) open = _speechHold;
        }
        open?.TrySetResult();
    }

    async Task WaitForSpeechPlaybackAsync(CancellationToken ct)
    {
        while (true)
        {
            Task gate;
            lock (_gate) gate = _speechHolds == 0 ? Task.CompletedTask : _speechHold.Task;
            await gate.WaitAsync(ct).ConfigureAwait(false);
            lock (_gate) if (_speechHolds == 0) return;
        }
    }

    /// <summary>Stops the sound a recipe is playing right now. Speech and the queue go on.</summary>
    public void StopSoundNow()
    {
        IPlayback? now;
        lock (_gate) { now = _now; _now = null; }
        now?.Stop();
    }

    /// <summary>
    /// Puts one sound in the speech queue on its own, after what is waiting. For the Play sound step:
    /// your sounds and also a file or folder made into a sound for this once.
    /// </summary>
    public SpeechMessage QueueSound(VoiceSound sound, string? who, string? platform, string origin, string? device)
    {
        var ask = new SpeechAsk("[" + sound.Name + "]", null, who, platform, origin, Device: device, UseFilter: false, From: SpeechFrom.Recipe);
        var (voice, why) = Resolve(ask);
        var parts = new List<SpeechPart> { new(voice, "", why, sound: sound) };
        SpeechMessage message;
        lock (_gate) message = new SpeechMessage("s" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture), ask.Text, ask, _time.GetUtcNow(), parts);
        return Enqueue(message, ask, ask.Text, null, parts);
    }

    /// <summary>The speech volume on Voice > Output, 0 to 100, on top of each voice's own.</summary>
    public int Volume
    {
        get => _voices.Settings.Volume;
        set
        {
            var s = _voices.Settings;
            s.Volume = Math.Clamp(value, 0, 100);
            _voices.SaveSettings(s);
            Raise();
        }
    }

    /// <summary>Plays a voice on the preview device, never on stream and never in the queue.</summary>
    public async Task PreviewAsync(VoiceAlias voice, string text, CancellationToken ct = default)
    {
        var output = Output ?? throw new InvalidOperationException("Speech can only be heard in the desktop app on Windows.");
        var engine = Engine(voice.Engine) ?? throw new InvalidOperationException(NoEngine(voice.Engine));
        var said = Pronouncer.Apply(Readable(text), voice, _voices.Pronunciations, _random);
        var audio = Voiced(await engine.SynthesizeAsync(said, voice, ct).ConfigureAwait(false), voice, null, preview: true);
        var settings = _voices.Settings;
        using var playback = output.Play(audio, settings.PreviewDevice, PlayVolume(voice, settings));
        using var reg = ct.Register(playback.Stop);
        await playback.Finished.ConfigureAwait(false);
    }

    /// <summary>
    /// Plays a whole message on the preview output, outside the queue: every voice, [sound] and [filter]
    /// tag, as Speak would. For Preview on the Speak page.
    /// </summary>
    public async Task PreviewMessageAsync(SpeechAsk ask, CancellationToken ct = default)
    {
        var output = Output ?? throw new InvalidOperationException("Speech can only be heard in the desktop app on Windows.");
        var audio = await RenderAsync(ask, ct).ConfigureAwait(false);
        var settings = _voices.Settings;
        using var playback = output.Play(audio, settings.PreviewDevice, settings.Volume);
        using var reg = ct.Register(playback.Stop);
        await playback.Finished.ConfigureAwait(false);
    }

    /// <summary>Plays a sound effect on the preview output only, for Voice > Sounds.</summary>
    public async Task PreviewSoundAsync(VoiceSound sound, CancellationToken ct = default)
    {
        var output = Output ?? throw new InvalidOperationException("Sounds can only be heard in the desktop app on Windows.");
        var pick = await Task.Run(() => LoadSound(sound, forViewer: false, preview: true), ct).ConfigureAwait(false);
        if (pick.Problem is { } problem) throw new InvalidOperationException(problem);
        var settings = _voices.Settings;
        using var playback = output.Play(pick.Audio, settings.PreviewDevice, settings.Volume);
        using var reg = ct.Register(playback.Stop);
        await playback.Finished.ConfigureAwait(false);
    }

    /// <summary>Pauses at once. Resume goes on from the same spot.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            if (_paused) return;
            _paused = true;
            _pauseAfter = false;
            _resumed = NewGate(open: false);
            _playing?.Pause();
            if (_playing is not null) _pauseStart = _time.GetUtcNow();
        }
        Raise();
        _ = _publish(PausedType, QueueData());
    }

    /// <summary>
    /// How far into the current message playback is, and about how long it is in all, for the
    /// player's progress bar. Null while nothing is speaking. Parts whose audio is not made yet count
    /// by their length in characters.
    /// </summary>
    public (TimeSpan Elapsed, TimeSpan Length)? Position
    {
        get
        {
            lock (_gate)
            {
                if (_current is not { } m || _currentPart is not { } now) return null;
                TimeSpan Of(SpeechPart p) => p.Recording?.Duration
                    ?? (p.Audio is { IsCompletedSuccessfully: true } a ? a.Result.Duration : TimeSpan.FromSeconds(p.Text.Length / 14.0));
                var elapsed = TimeSpan.Zero;
                var length = TimeSpan.Zero;
                var before = true;
                foreach (var p in m.Parts)
                {
                    var d = Of(p);
                    length += d;
                    if (p == now)
                    {
                        before = false;
                        if (_playing is not null)
                        {
                            var played = (_pauseStart ?? _time.GetUtcNow()) - _clipStart - _pausedFor;
                            elapsed += played < TimeSpan.Zero ? TimeSpan.Zero : played > d ? d : played;
                        }
                        else elapsed += d;
                    }
                    else if (before) elapsed += d;
                }
                return (elapsed, length);
            }
        }
    }

    public void Resume()
    {
        TaskCompletionSource gate;
        lock (_gate)
        {
            if (!_paused && !_pauseAfter) return;
            _paused = false;
            _pauseAfter = false;
            gate = _resumed;
            _playing?.Resume();
            if (_pauseStart is { } at) { _pausedFor += _time.GetUtcNow() - at; _pauseStart = null; }
        }
        gate.TrySetResult();
        _signal.Release();
        Raise();
        _ = _publish(ResumedType, QueueData());
    }

    /// <summary>Lets the current message finish, then pauses. Pressing it again cancels it.</summary>
    public void PauseAfterCurrent()
    {
        lock (_gate)
        {
            if (_paused) return;
            _pauseAfter = !_pauseAfter;
            if (_pauseAfter && _current is null) { _pauseAfter = false; _paused = true; _resumed = NewGate(open: false); }
        }
        Raise();
    }

    /// <summary>Stops the message that is speaking. The next one plays (unless paused).</summary>
    public bool Skip()
    {
        SpeechMessage? m;
        lock (_gate)
        {
            m = _current;
            if (m is null) return false;
            m.Status = SpeechStatus.Skipped;
        }
        // Cancelled before the sound stops (cancelling stops it), so the player sees a skip: it used to see
        // the sound end on its own, call the message done and go on to its next part.
        m.Cancel.Cancel();
        Raise();
        return true;
    }

    /// <summary>Drops everything waiting. What is speaking now carries on. Returns how many were dropped.</summary>
    public int ClearWaiting()
    {
        List<SpeechMessage> dropped;
        lock (_gate)
        {
            dropped = _all.Where(m => m.IsOpen && m != _current).ToList();
            foreach (var m in dropped) m.Status = SpeechStatus.Cleared;
        }
        foreach (var m in dropped) { m.Cancel.Cancel(); m.Done.TrySetResult(); }
        if (dropped.Count > 0) { Raise(); CheckEmptied(); }
        return dropped.Count;
    }

    /// <summary>Drops one message that is waiting, or skips it when it is speaking. False when it already finished.</summary>
    public bool Remove(string id)
    {
        SpeechMessage? m;
        lock (_gate)
        {
            m = _all.FirstOrDefault(x => x.Id == id);
            if (m is null || !m.IsOpen) return false;
            if (m == _current) m = null;
            else m.Status = SpeechStatus.Cleared;
        }
        if (m is null) return Skip();
        m.Cancel.Cancel();
        m.Done.TrySetResult();
        Raise();
        CheckEmptied();
        return true;
    }

    /// <summary>Moves a waiting message one place earlier (up) or later among what waits. False when it cannot move.</summary>
    public bool Move(string id, bool up)
    {
        lock (_gate)
        {
            var waiting = _all.Where(m => m.IsOpen && m != _current).ToList();
            var i = waiting.FindIndex(m => m.Id == id);
            var j = up ? i - 1 : i + 1;
            if (i < 0 || j < 0 || j >= waiting.Count) return false;
            var (a, b) = (_all.IndexOf(waiting[i]), _all.IndexOf(waiting[j]));
            (_all[a], _all[b]) = (_all[b], _all[a]);
        }
        Raise();
        return true;
    }

    /// <summary>Stops what is speaking and drops everything waiting.</summary>
    public void StopAll()
    {
        ClearWaiting();
        Skip();
    }

    // ------------------------------------------------------------------ inside

    /// <summary>What the step editor lists first: your default voice.</summary>
    public const string DefaultVoiceName = "Default voice";
    /// <summary>In voice lists: a different one of your voices that are on, each time.</summary>
    public const string RandomVoiceName = "Random voice";
    /// <summary>Between a service and one of its voices, like "ElevenLabs · Rachel".</summary>
    public const string ServiceSeparator = " \u00b7 ";

    /// <summary>
    /// Every voice a recipe can name: yours from Voice > Voices, then each service's own voices as
    /// "Service · Voice" (Windows included), for the step editor's voice list.
    /// </summary>
    public IReadOnlyList<string> VoiceNames()
    {
        var names = new List<string> { DefaultVoiceName, RandomVoiceName };
        var mine = _voices.All;
        names.AddRange(VoiceGroups.Names(mine));
        names.AddRange(mine.Select(v => v.Name));
        foreach (var engine in Engines.OrderBy(e => e.Id == VoiceAlias.WindowsEngineId ? 0 : 1).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<EngineVoice> list;
            try { list = engine.Voices(); } catch (InvalidOperationException) { continue; }
            names.AddRange(list.Select(v => engine.Title + ServiceSeparator + v.Name));
        }
        return names;
    }

    const string ViewerVoiceWhy = "their viewer voice", RoleVoiceWhy = "the voice for their role";

    (VoiceAlias Voice, string Why) Resolve(SpeechAsk ask)
    {
        var name = ask.Voice?.Trim();
        if (string.Equals(name, DefaultVoiceName, StringComparison.OrdinalIgnoreCase)) name = null;
        if (string.IsNullOrEmpty(name))
        {
            // Nothing asked: a voice for a while, then the viewer's own, then their role's, then the default.
            // Viewer voices only for what is read as a viewer (Login set), so alerts and replies keep your voice.
            if (SwapFor(ask.Login, ask.Login is null ? null : ask.Who) is { } swap)
                return (swap.Voice, swap.Viewer is null ? "the voice everyone uses for a while" : "the voice this viewer uses for a while");
            if (ask.Login is not null && _voices.ViewerVoiceFor(ask.Login, ask.Who) is { } theirs) return (theirs, ViewerVoiceWhy);
            if (ask.Login is not null && _voices.RoleVoiceFor(ask.Roles) is { } role) return (role, RoleVoiceWhy);
            return Resolve((string?)null);
        }
        return Resolve(name);
    }

    (VoiceAlias Voice, string Why) Resolve(string? asked)
    {
        var name = asked?.Trim();
        if (string.Equals(name, DefaultVoiceName, StringComparison.OrdinalIgnoreCase)) name = null;
        if (string.IsNullOrEmpty(name))
        {
            if (_voices.Default is { } d) return (d, "the default voice");
            return (WindowsVoice(null) ?? throw new InvalidOperationException("There are no voices yet. Add one on Voice > Voices."), "the Windows default voice");
        }
        if (name.Equals(RandomVoice, StringComparison.OrdinalIgnoreCase) || name.Equals(RandomVoiceName, StringComparison.OrdinalIgnoreCase))
            return (PickRandom(), "a random voice");
        if (VoiceGroups.IsRandomFrom(name)) return (PickRandom(name), $"a random voice from {name.Trim()[VoiceGroups.RandomFrom.Length..].Trim()}");
        if (_voices.Find(name) is { } mine) return (mine, "the voice the step or command asked for");
        if (ServiceVoice(name) is { } once) return (once, "the service voice the step asked for");
        if (WindowsVoice(name) is { } win) return (win, "the Windows voice the step asked for");
        var names = _voices.All.Select(v => v.Name).ToList();
        throw new InvalidOperationException(names.Count > 0
            ? $"There is no voice called {name}. Your voices: {string.Join(", ", names)}. Add more on Voice > Voices."
            : $"There is no voice called {name}. Add voices on Voice > Voices.");
    }

    /// <summary>A service's voice used once, without saving it on the Voice page: "ElevenLabs · Rachel".</summary>
    VoiceAlias? ServiceVoice(string name)
    {
        var cut = name.IndexOf(ServiceSeparator, StringComparison.Ordinal);
        if (cut <= 0) return null;
        var (service, voiceName) = (name[..cut].Trim(), name[(cut + ServiceSeparator.Length)..].Trim());
        var engine = Engines.FirstOrDefault(e => string.Equals(e.Title, service, StringComparison.OrdinalIgnoreCase) || string.Equals(e.Id, service, StringComparison.OrdinalIgnoreCase));
        if (engine is null) throw new InvalidOperationException($"{service} is not a voice service in Cuetra. Set one up on Connections > Voice services.");
        IReadOnlyList<EngineVoice> list;
        try { list = engine.Voices(); } catch (InvalidOperationException ex) { throw new InvalidOperationException($"{engine.Title}: {ex.Message}"); }
        var v = list.FirstOrDefault(x => string.Equals(x.Name, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(x => string.Equals(x.Id, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(list.Count == 0
                ? $"{engine.Title} has no voices loaded. Check it on Connections > Voice services."
                : $"{engine.Title} has no voice called {voiceName}.");
        return new VoiceAlias { Id = engine.Id + ":" + v.Id, Name = v.Name, Engine = engine.Id, EngineVoice = v.Id };
    }

    /// <summary>A Windows voice, not saved on the Voice page: the first whose name contains the text, or the first of all.</summary>
    VoiceAlias? WindowsVoice(string? contains)
    {
        var engine = Engine(VoiceAlias.WindowsEngineId);
        if (engine is null) return null;
        IReadOnlyList<EngineVoice> list;
        try { list = engine.Voices(); } catch (InvalidOperationException) { return null; }
        var v = contains is null ? list.FirstOrDefault() : list.FirstOrDefault(x => x.Name.Contains(contains, StringComparison.OrdinalIgnoreCase));
        return v is null ? null : new VoiceAlias { Id = "windows:" + v.Id, Name = v.Name, EngineVoice = v.Id };
    }

    static VoiceAlias Adjust(VoiceAlias v, SpeechAsk ask)
    {
        if (ask.SpeedChange == 0 && ask.VolumePercent == 100 && ask.PitchChange == 0) return v;
        var c = v.Copy();
        c.Speed = Math.Clamp(c.Speed + ask.SpeedChange, -10, 10);
        c.Pitch = Math.Clamp(c.Pitch + ask.PitchChange, -10, 10);
        c.Volume = Math.Clamp(c.Volume * ask.VolumePercent / 100, 0, VoiceAlias.MaxVolume);
        return c;
    }

    string NoEngine(string id) => id == VoiceAlias.WindowsEngineId
        ? "Windows voices can only be used in the desktop app on Windows."
        : $"This voice uses {id}, which is not in Cuetra. Pick another voice on Voice > Voices.";

    async Task<SpeechAudio> MakeAsync(SpeechMessage m, SpeechPart part)
    {
        using var practice = m.Practice ? PracticeScope.Enter(m.PracticeRun) : null;
        var ct = m.Cancel.Token;
        await _makers.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (part.Sound is { } sound)
            {
                var pick = LoadSound(sound, m.Who is { Length: > 0 }, extra: WithTags(m.Filters, part));
                lock (_gate) { part.SoundFile = pick.File; part.SoundProblem = pick.Problem; part.IsPause = pick.Pause; part.SoundPitch = pick.Pitch; part.SoundSpeed = pick.Speed; }
                return pick.Audio;
            }
            if (part.IsBleep) return Bleep();
            lock (_gate) { part.Status = SpeechStatus.Making; if (m.Status == SpeechStatus.Waiting) m.Status = SpeechStatus.Making; }
            Raise();
            SpeechAudio audio;
            try { audio = await SayAsync(part, WithTags(m.Filters, part), ct).ConfigureAwait(false); }
            catch (Exception ex) when (part.Fallback is not null && !ct.IsCancellationRequested)
            {
                UseFallback(m, part, ex.Message);
                audio = await SayAsync(part, WithTags(m.Filters, part), ct).ConfigureAwait(false);
            }
            lock (_gate)
            {
                if (part.Status == SpeechStatus.Making) part.Status = SpeechStatus.Waiting;
                if (m.Status == SpeechStatus.Making && m.Parts.All(p => p.Status != SpeechStatus.Making)) m.Status = SpeechStatus.Waiting;
            }
            Raise();
            return audio;
        }
        finally { _makers.Release(); }
    }

    async Task<SpeechAudio> SayAsync(SpeechPart part, IReadOnlyList<AudioFilter>? extra, CancellationToken ct)
    {
        var engine = Engine(part.Voice.Engine) ?? throw new InvalidOperationException(NoEngine(part.Voice.Engine));
        return Voiced(await engine.SynthesizeAsync(part.Said, part.Voice, ct).ConfigureAwait(false), part.Voice, extra);
    }

    /// <summary>A voice's clip made ready (Ready), then through the voice's filters and a Speak step's on top.</summary>
    SpeechAudio Voiced(SpeechAudio raw, VoiceAlias voice, IReadOnlyList<AudioFilter>? extra, bool preview = false)
    {
        var audio = Ready(raw, voice);
        var chain = (voice.Filters ?? new()).Concat(extra ?? []).ToList();
        return chain.Count == 0 ? audio : Filtered(audio, chain, $"The voice {voice.Name}", preview).Audio;
    }

    /// <summary>The message's filters, then the ones this part's [filter] tags turned on.</summary>
    static IReadOnlyList<AudioFilter>? WithTags(IReadOnlyList<AudioFilter>? message, SpeechPart part) =>
        part.TagFilters.Count == 0 ? message : (message ?? []).Concat(part.TagFilters).ToList();

    /// <summary>The streamer's presets from Voice > Audio filters, for preset filters.</summary>
    public AudioFilterPresets? FilterPresets { get; set; }
    /// <summary>Fills in global %variables% in filter and folder settings of sounds and voices. Set by the host.</summary>
    public Func<string, string>? RenderGlobals { get; set; }

    /// <summary>
    /// Audio through a chain. A chain that cannot run (a missing preset, a value out of range) warns in
    /// Activity, naming what it was for, and the audio plays without filters.
    /// </summary>
    (SpeechAudio Audio, double Pitch, double Speed) Filtered(SpeechAudio audio, IReadOnlyList<AudioFilter> chain, string what, bool preview)
    {
        List<ReadyFilter> ready;
        try { lock (_random) ready = AudioFilterChain.Prepare(chain, RenderGlobals, FilterPresets, _random, what); }
        catch (InvalidOperationException ex)
        {
            if (preview) throw;
            _activity.Warn("voice", ex.Message + " It played without filters.");
            return (audio, 0, 100);
        }
        var (pitch, speed) = AudioFilterChain.PitchAndSpeed(ready);
        return (AudioFilterChain.Run(audio, ready), pitch, speed);
    }

    /// <summary>A viewer's or role's voice that is missing: the default voice reads it, and Activity says why.</summary>
    void UseFallback(SpeechMessage m, SpeechPart part, string reason)
    {
        var missing = part.Voice;
        var said = Pronouncer.Apply(part.Text, part.Fallback!, _voices.Pronunciations, _random);
        lock (_gate) { part.Voice = part.Fallback!; part.Said = said; part.Why = $"the default voice, because {missing.Name} could not be used"; }
        _activity.Warn("voice", $"{missing.Name} could not be used{(m.Who is { Length: > 0 } who ? " for " + who : "")}, so {part.Voice.Name} reads it instead: {reason}");
        if (missing.Engine != VoiceAlias.WindowsEngineId && Engine(missing.Engine) is { } service) PublishServiceProblem(service.Id, service.Title, reason);
    }

    /// <summary>How much silence a voice clip keeps at each end: enough not to clip a breath, short enough that voices hand over quickly.</summary>
    public static readonly TimeSpan EdgeSilence = TimeSpan.FromMilliseconds(40);

    /// <summary>
    /// A voice's clip as it plays: the engine's silence at each end trimmed, then evened out
    /// (Normalize) and boosted for a volume over 100%, with a limiter. Volume under 100% is the player's.
    /// </summary>
    internal static SpeechAudio Ready(SpeechAudio audio, VoiceAlias voice) =>
        AudioLevel.Level(AudioLevel.TrimSilence(audio, EdgeSilence), voice.Volume, voice.Normalize);

    /// <summary>The player's volume for a voice, 0 to 100: a boost over 100% is already in the audio.</summary>
    static int PlayVolume(VoiceAlias voice, VoiceSettings settings) => Math.Clamp(Math.Min(voice.Volume, 100) * settings.Volume / 100, 0, 100);

    static Task<SpeechAudio> Observe(Task<SpeechAudio> t)
    {
        _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return t;
    }

    async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            SpeechMessage? next;
            lock (_gate) next = _paused ? null : _all.FirstOrDefault(m => m.Status is SpeechStatus.Waiting or SpeechStatus.Making);
            if (next is null)
            {
                try { await _signal.WaitAsync(_stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            await PlayAsync(next).ConfigureAwait(false);
        }
    }

    async Task PlayAsync(SpeechMessage m)
    {
        using var practice = m.Practice ? PracticeScope.Enter(m.PracticeRun) : null;
        var pausedNow = false;
        SpeechPart? soundNow = null;
        var ct = m.Cancel.Token;
        try { await WaitForSpeechPlaybackAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_gate) if (m.Status is not (SpeechStatus.Skipped or SpeechStatus.Cleared)) m.Status = SpeechStatus.Skipped;
            m.Done.TrySetResult();
            return;
        }
        lock (_gate) { _current = m; _busy = true; }
        try
        {
            var first = true;
            foreach (var part in m.Parts)
            {
                var audio = await part.Audio!.WaitAsync(ct).ConfigureAwait(false);
                Task gate;
                lock (_gate) gate = _resumed.Task;
                await gate.WaitAsync(ct).ConfigureAwait(false);
                var output = Output ?? throw new InvalidOperationException("Speech can only be heard in the desktop app on Windows.");
                var settings = _voices.Settings;
                // A sound with its own device plays there, then the Sound effects device; the rest go where the message or voice says.
                var device = (part.Sound?.Device is { Length: > 0 } own ? own : m.Device) switch
                {
                    null or "" when part.Sound is not null && settings.SoundDevice is not null => settings.SoundOutput,
                    null or "" => part.Voice.Output ?? settings.OutputDevice,
                    SpeechFrom.PreviewDevice => settings.PreviewDevice,
                    var named => named,
                };
                IPlayback playback;
                lock (_gate)
                {
                    ct.ThrowIfCancellationRequested();
                    playback = Watched(output.Play(audio, device, PlayVolume(part.Voice, settings)), audio, sound: part.Sound is not null, part.Sound?.Id ?? part.Voice.Id);
                    _playing = playback;
                    _currentPart = part;
                    _clipStart = _time.GetUtcNow();
                    _pausedFor = TimeSpan.Zero;
                    _pauseStart = _paused ? _clipStart : null;
                    part.Status = SpeechStatus.Speaking;
                    m.Status = SpeechStatus.Speaking;
                    if (_paused) playback.Pause();
                }
                Raise();
                if (first) { first = false; _ = _publish(StartedType, Data(m)); }
                if (part.Sound is not null)
                {
                    soundNow = part;
                    _ = _publish(part.SoundProblem is null ? SoundStartedType : SoundFailedType, SoundData(m, part));
                }
                using (playback)
                using (ct.Register(playback.Stop))
                    await playback.Finished.ConfigureAwait(false);
                lock (_gate)
                {
                    _playing = null;
                    part.Recording = audio;
                    part.Status = ct.IsCancellationRequested ? SpeechStatus.Skipped : SpeechStatus.Done;
                }
                ct.ThrowIfCancellationRequested();
                if (part.Sound is not null && part.SoundProblem is null) _ = _publish(SoundFinishedType, SoundData(m, part));
                soundNow = null;
            }
            lock (_gate)
            {
                m.Status = SpeechStatus.Done;
                if (_pauseAfter) { _pauseAfter = false; _paused = true; _resumed = NewGate(open: false); pausedNow = true; }
            }
            m.Done.TrySetResult();
            if (pausedNow) _ = _publish(PausedType, QueueData());
            _ = _publish(FinishedType, Data(m));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (_gate) if (m.Status is not (SpeechStatus.Skipped or SpeechStatus.Cleared)) m.Status = SpeechStatus.Skipped;
            m.Done.TrySetResult();
            if (soundNow is { SoundProblem: null }) _ = _publish(SoundCancelledType, SoundData(m, soundNow));
        }
        catch (Exception ex)
        {
            var reason = ex is AggregateException { InnerException: { } inner } ? inner.Message : ex.Message;
            lock (_gate) { m.Status = SpeechStatus.Failed; m.Error = reason; _playing = null; }
            m.Cancel.Cancel();   // stops making the rest of its audio
            _activity.Warn("voice", $"Could not say \"{Short(m.Text)}\": {reason}");
            m.Done.TrySetException(new InvalidOperationException(reason));
            _ = m.Done.Task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            var data = Data(m);
            data["speechError"] = reason;
            _ = _publish(FailedType, data);
            // An online voice that fails is worth its own trigger: a key ran out, credits ran out, the service is down.
            if (m.Parts.FirstOrDefault(p => p.Status != SpeechStatus.Done)?.Voice.Engine is { } engineId && engineId != VoiceAlias.WindowsEngineId && Engine(engineId) is { } engine)
                PublishServiceProblem(engine.Id, engine.Title, reason);
        }
        finally
        {
            lock (_gate)
            {
                _current = null; _currentPart = null;
                // A replay plays the same message again: once it is over it leaves no second copy in the history.
                if (m.ReplayOf is not null && !m.IsOpen) _all.Remove(m);
            }
            Raise();
            CheckEmptied();
        }
    }

    void Trim()
    {
        _all.RemoveAll(m => m.ReplayOf is not null && !m.IsOpen && m != _current);
        // Oldest first; keep the newest. Never drop one that is still waiting or speaking.
        while (_all.Count > HistorySize && _all.FindIndex(m => !m.IsOpen) is var i and >= 0) _all.RemoveAt(i);
        var done = _all.Where(m => !m.IsOpen && m.CanReplay).ToList();
        foreach (var old in done.Take(Math.Max(0, done.Count - RecordingsKept)))
            foreach (var p in old.Parts) p.Recording = null;
    }

    /// <summary>The classic TV bleep: a 1 kHz tone, about half a second, faded in and out so it never clicks.</summary>
    public static SpeechAudio Bleep()
    {
        const int rate = 22050, samples = rate * 45 / 100, fade = rate / 100;
        var pcm = new byte[samples * 2];
        for (var i = 0; i < samples; i++)
        {
            var env = Math.Min(1.0, Math.Min(i, samples - 1 - i) / (double)fade);
            var v = (short)(Math.Sin(2 * Math.PI * 1000 * i / rate) * 9000 * env);
            pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return new SpeechAudio(pcm, rate, 1, 16);
    }

    /// <summary>A sound's events: the message's own data, then which sound, which file, and why it failed.</summary>
    Dictionary<string, object?> SoundData(SpeechMessage m, SpeechPart part)
    {
        var data = Data(m);
        data["soundName"] = part.Sound?.Name ?? "";
        data["soundFile"] = part.SoundFile ?? "";
        data["soundPause"] = part.IsPause;
        data["soundError"] = part.SoundProblem ?? "";
        data["soundPitch"] = part.SoundPitch;
        data["soundSpeed"] = part.SoundSpeed;
        return data;
    }

    Dictionary<string, object?> Data(SpeechMessage m)
    {
        int waiting;
        lock (_gate) waiting = _all.Count(x => x.IsOpen && x != _current && x != m);
        return new()
        {
            ["speechId"] = m.Id, ["speechText"] = m.Text, ["speechVoice"] = m.Voices, ["speechUser"] = m.Who ?? "",
            ["speechPlatform"] = m.Platform ?? "", ["speechOrigin"] = m.Origin ?? "", ["speechWaiting"] = waiting, ["speechFrom"] = m.From,
        };
    }

    // ---- Viewer voices and voices for a while

    public const string ViewerChangedType = "voice.viewerChanged";
    public const string SwapStartedType = "voice.swapStarted";
    public const string SwapEndedType = "voice.swapEnded";
    /// <summary>What Set viewer voice takes for "any of your voices that are on".</summary>
    public const string RandomVoice = "random";

    readonly List<VoiceSwap> _swaps = new();
    Random _random = new();
    /// <summary>Picks voices, sound files and pitch. Tests give it a seed.</summary>
    internal Random Rng { get => _random; set => _random = value; }

    /// <summary>
    /// Gives a viewer their own voice (one of yours by name, or "random"), or takes it away with null.
    /// Fires Viewer voice changed. Returns the voice they now have. Picked: the viewer asked for it in
    /// chat, so it has to be a voice viewers can pick on the Viewer voices page.
    /// </summary>
    public VoiceAlias? SetViewerVoice(string viewer, string? voiceName, string by, bool picked = false)
    {
        VoiceAlias? voice = null;
        if (voiceName?.Trim() is { Length: > 0 } wanted)
        {
            if (wanted.Equals(RandomVoice, StringComparison.OrdinalIgnoreCase) || wanted.Equals(RandomVoiceName, StringComparison.OrdinalIgnoreCase)) voice = PickRandom(picked: picked);
            else if (VoiceGroups.IsRandomFrom(wanted)) voice = PickRandom(wanted, picked);
            else voice = _voices.Find(wanted) is { } found && (!picked || VoiceStore.CanPick(found)) ? found : throw new InvalidOperationException(picked ? NotForViewers(wanted) : NoSuchVoice(wanted));
        }
        var before = _voices.SetViewerVoice(viewer, voice?.Id, _time.GetUtcNow(), picked);
        if (before?.Id == voice?.Id) return voice;
        _activity.Info("voice", voice is null ? $"{viewer.Trim().TrimStart('@')} no longer has their own voice." : $"{viewer.Trim().TrimStart('@')} now talks as {voice.Name}.");
        _ = _publish(ViewerChangedType, new()
        {
            ["viewerVoiceUser"] = viewer.Trim().TrimStart('@'), ["viewerVoice"] = voice?.Name ?? "", ["viewerVoiceBefore"] = before?.Name ?? "", ["viewerVoiceBy"] = by,
        });
        return voice;
    }

    VoiceAlias PickRandom(string? from = null, bool picked = false)
    {
        var all = picked ? _voices.ForViewers : _voices.All;
        if (picked && all.Count == 0) throw new InvalidOperationException("There are no voices to pick yet.");
        var on = from is null ? all.Where(v => v.Enabled).ToList() : VoiceGroups.In(all, from);
        if (on.Count == 0) throw new InvalidOperationException("There are no voices that are on to pick from. Add one on Voice > Voices.");
        lock (_random) return on[_random.Next(on.Count)];
    }

    /// <summary>Said to the viewer in chat, so it never names a voice they cannot have.</summary>
    string NotForViewers(string name)
    {
        var names = _voices.ForViewers.Select(v => v.Name).ToList();
        if (names.Count == 0) return "There are no voices to pick yet.";
        return $"{(_voices.Find(name) is { } found ? $"{found.Name} is not one viewers can pick" : $"There is no voice called {name}")}. Your voices: {string.Join(", ", names)}.";
    }

    string NoSuchVoice(string name)
    {
        var names = _voices.All.Select(v => v.Name).ToList();
        return names.Count > 0 ? $"There is no voice called {name}. Your voices: {string.Join(", ", names)}." : $"There is no voice called {name}. Add voices on Voice > Voices.";
    }

    /// <summary>The voices in use for a while, soonest to end first.</summary>
    public IReadOnlyList<VoiceSwap> Swaps { get { EndDueSwaps(); lock (_gate) return _swaps.OrderBy(s => s.Until).ToList(); } }

    /// <summary>
    /// Everyone (viewer null) or one viewer talks in this voice until the time is up, then goes back.
    /// The voice is one of yours, a service voice like "ElevenLabs · Rachel", or a Windows voice.
    /// A step's or [tag]'s own voice still wins.
    /// </summary>
    public VoiceSwap UseVoiceForAWhile(string? viewer, string voiceName, TimeSpan howLong)
    {
        if (howLong < TimeSpan.FromSeconds(1) || howLong > TimeSpan.FromHours(24)) throw new InvalidOperationException("For how long goes from 1 second to 24 hours.");
        if (string.IsNullOrWhiteSpace(voiceName)) throw new InvalidOperationException("Pick the voice to use.");
        var (voice, _) = Resolve(voiceName.Trim());
        var who = viewer?.Trim().TrimStart('@') is { Length: > 0 } v ? v : null;
        var swap = new VoiceSwap(who, voice, _time.GetUtcNow() + howLong);
        lock (_gate)
        {
            _swaps.RemoveAll(s => string.Equals(s.Viewer, who, StringComparison.OrdinalIgnoreCase));
            _swaps.Add(swap);
        }
        _ = _time.CreateTimer(_ => EndDueSwaps(), null, howLong + TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
        _activity.Info("voice", $"{who ?? "Everyone"} talks as {voice.Name} for {Long(howLong)}.");
        _ = _publish(SwapStartedType, SwapData(swap));
        Raise();
        return swap;
    }

    /// <summary>Ends a voice for a while now: everyone's with null, or one viewer's. False when there was none.</summary>
    public bool EndVoiceForAWhile(string? viewer)
    {
        var who = viewer?.Trim().TrimStart('@') is { Length: > 0 } v ? v : null;
        VoiceSwap? ended;
        lock (_gate)
        {
            ended = _swaps.FirstOrDefault(s => string.Equals(s.Viewer, who, StringComparison.OrdinalIgnoreCase));
            if (ended is not null) _swaps.Remove(ended);
        }
        if (ended is null) return false;
        Ended(ended);
        return true;
    }

    VoiceSwap? SwapFor(string? login, string? name)
    {
        EndDueSwaps();
        lock (_gate)
            return _swaps.FirstOrDefault(s => s.Viewer is not null && (string.Equals(s.Viewer, login, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Viewer, name, StringComparison.OrdinalIgnoreCase)))
                ?? _swaps.FirstOrDefault(s => s.Viewer is null);
    }

    void EndDueSwaps()
    {
        List<VoiceSwap> due;
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            due = _swaps.Where(s => s.Until <= now).ToList();
            foreach (var s in due) _swaps.Remove(s);
        }
        foreach (var s in due) Ended(s);
    }

    void Ended(VoiceSwap s)
    {
        _activity.Info("voice", $"{s.Viewer ?? "Everyone"} no longer talks as {s.Voice.Name}.");
        _ = _publish(SwapEndedType, SwapData(s));
        Raise();
    }

    static Dictionary<string, object?> SwapData(VoiceSwap s) => new()
    {
        ["swapVoice"] = s.Voice.Name, ["swapViewer"] = s.Viewer ?? "", ["swapEveryone"] = s.Viewer is null,
        ["swapUntil"] = s.Until.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
    };

    static string Long(TimeSpan t) => t.TotalHours >= 1 ? $"{t.TotalHours:0.#} h" : t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0.#} min" : $"{t.TotalSeconds:0} s";

    // ---- Sound effects

    /// <summary>Turns compressed sound files (MP3, FLAC, Ogg Opus) into audio. The desktop app sets it.</summary>
    public IAudioDecoder? Decoder { get; set; }
    /// <summary>Shared by folders in sounds and the Play sound step, so one folder keeps one shuffle.</summary>
    public SoundFolders Folders { get; } = new();
    readonly Dictionary<string, (DateTime Written, SpeechAudio Audio)> _soundCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One of the sound's files, picked at random, at the sound's volume. A sound with no file to play warns and plays a short silence.</summary>
    /// <summary>What a sound plays this time: a file picked by weight, or a pause. A problem keeps it quiet for a moment instead.</summary>
    internal readonly record struct SoundPick(SpeechAudio Audio, string? File, string? Problem, bool Pause, double Pitch = 0, double Speed = 100);

    static SpeechAudio Silence(double seconds) => new(new byte[(int)Math.Round(seconds * 22050) * 2], 22050, 1, 16);

    internal SoundPick LoadSound(VoiceSound sound, bool forViewer, bool preview = false, IReadOnlyList<AudioFilter>? extra = null)
    {
        if (!preview && sound.PausesFor(forViewer)) return new(Silence(Math.Clamp(sound.PauseSeconds, 0.1, 60)), "", null, true);
        SoundPick Quiet(string problem)
        {
            if (!preview) _activity.Warn("voice", problem);
            return new(Silence(0.2), null, problem, false);
        }
        var on = sound.Files.Where(f => f.Enabled).ToList();
        if (on.Count == 0)
            return Quiet(sound.Files.Count == 0 ? $"The sound {sound.Name} has no files yet. Add one on Voice > Sounds." : $"The sound {sound.Name} has no files turned on. Turn one on on Voice > Sounds.");
        var found = on.Where(f => f.Folder ? Directory.Exists(f.Path) : File.Exists(f.Path)).ToList();
        if (found.Count == 0)
            return Quiet($"The sound {sound.Name} could not find its file{(on.Count == 1 ? "" : "s")} ({string.Join(", ", on.Select(f => f.Name))}). It was moved or deleted; pick it again on Voice > Sounds.");
        SoundFile chosen;
        lock (_random)
        {
            var roll = _random.Next(found.Sum(f => Math.Clamp(f.Weight, 1, 100)));
            chosen = found.First(f => (roll -= Math.Clamp(f.Weight, 1, 100)) < 0);
        }
        var path = chosen.Path;
        var fileVolume = chosen.Volume;
        if (chosen.Folder)
        {
            // Each sound in the folder can have its own volume and weight; files not listed play at 100% and weight 1.
            var listed = new Dictionary<string, (int Volume, int Weight)>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in chosen.Sounds ?? [])
            {
                var filled = RenderGlobals is null ? item : new FolderSound { File = item.File, Volume = RenderGlobals(item.Volume ?? ""), Weight = RenderGlobals(item.Weight ?? "") };
                try { listed[item.File] = FolderSounds.Read(filled, $"The sound {sound.Name}"); }
                catch (InvalidOperationException ex) { return Quiet(ex.Message); }
            }
            (string? File, string? Problem) picked;
            lock (_random) picked = Folders.Pick(chosen.Path, chosen.Order, chosen.Subfolders, listed.Count == 0 ? null : listed.ToDictionary(k => k.Key, k => k.Value.Weight, StringComparer.OrdinalIgnoreCase), _random);
            var (inside, problem) = picked;
            if (problem is not null) return Quiet($"The sound {sound.Name}: {problem}");
            path = inside!;
            if (listed.TryGetValue(FolderSounds.Relative(chosen.Path, path), out var own))
                fileVolume = Math.Clamp(fileVolume * own.Volume / 100, 0, VoiceAlias.MaxVolume);
        }
        var info = new FileInfo(path);
        if (info.Length > VoiceSound.MaxFileBytes) return Quiet($"{info.Name} for the sound {sound.Name} is over 64 MB. Use a shorter or smaller file.");
        SpeechAudio audio;
        lock (_soundCache)
            if (_soundCache.TryGetValue(path, out var hit) && hit.Written == info.LastWriteTimeUtc) audio = hit.Audio;
            else
            {
                try { audio = AudioFormats.Read(File.ReadAllBytes(path), Decoder, $"The sound {sound.Name} ({info.Name})"); }
                catch (IOException ex) { throw new InvalidOperationException($"Could not read {info.Name} for the sound {sound.Name}: {ex.Message}"); }
                if (_soundCache.Count > 100) _soundCache.Clear();
                _soundCache[path] = (info.LastWriteTimeUtc, audio);
            }
        if (audio.Duration > VoiceSound.MaxLength) return Quiet($"{info.Name} for the sound {sound.Name} is longer than 5 minutes. Use a shorter file.");
        try
        {
            Varispeed.Check(sound.PitchLow, sound.PitchHigh, $"The sound {sound.Name}");
            Varispeed.CheckSpeed(sound.SpeedLow, sound.SpeedHigh, $"The sound {sound.Name}");
        }
        catch (InvalidOperationException ex) { return Quiet(ex.Message); }
        // The sound's filters (with Vary pitch and speed from before filters), then a Speak step's.
        var chain = AudioFilterChain.ForSound(sound).Concat(extra ?? []).ToList();
        double pitch = 0, speed = 100;
        if (chain.Count > 0)
        {
            try { (audio, pitch, speed) = Filtered(audio, chain, $"The sound {sound.Name}", preview); }
            catch (InvalidOperationException ex) { return Quiet(ex.Message); }
        }
        return new(AtVolume(audio, fileVolume, sound.Volume), path, null, false, pitch, speed);
    }

    /// <summary>
    /// A clip at a file's volume and the sound's. Under 100% is scaled down as before. Over 100%
    /// boosts the audio with the limiter, so a quiet clip gets louder without clipping. 100% and
    /// under is left as it is.
    /// </summary>
    internal static SpeechAudio AtVolume(SpeechAudio audio, int fileVolume, int soundVolume)
    {
        if (fileVolume < 100) audio = Scale(audio, fileVolume);
        if (soundVolume < 100) audio = Scale(audio, soundVolume);
        var boost = 100;
        if (fileVolume > 100) boost = boost * fileVolume / 100;
        if (soundVolume > 100) boost = boost * soundVolume / 100;
        return boost > 100 ? AudioLevel.Level(audio, Math.Min(boost, VoiceAlias.MaxVolume), normalize: false) : audio;
    }

    static SpeechAudio Scale(SpeechAudio a, int volume)
    {
        if (volume >= 100 || a.BitsPerSample != 16) return a;
        var pcm = (byte[])a.Pcm.Clone();
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var s = (short)(BitConverter.ToInt16(pcm, i) * volume / 100);
            pcm[i] = (byte)s; pcm[i + 1] = (byte)(s >> 8);
        }
        return a with { Pcm = pcm };
    }

    /// <summary>For Voice service problem: a voice service failed to read a message or to load its voices.</summary>
    public void PublishServiceProblem(string serviceId, string service, string error) =>
        _ = _publish(ServiceProblemType, new() { ["voiceServiceId"] = serviceId, ["voiceService"] = service, ["speechError"] = error });

    /// <summary>Queue emptied fires once each time the last open message ends, however it ends.</summary>
    void CheckEmptied()
    {
        lock (_gate)
        {
            if (!_busy || _current is not null || _all.Any(m => m.IsOpen)) return;
            _busy = false;
        }
        _ = _publish(EmptiedType, QueueData());
    }

    Dictionary<string, object?> QueueData()
    {
        lock (_gate) return new() { ["speechWaiting"] = _all.Count(x => x.IsOpen && x != _current), ["speechPaused"] = _paused };
    }

    static string Short(string text) => text.Length <= 60 ? text : text[..57] + "...";
    static TaskCompletionSource NewGate(bool open)
    {
        var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (open) t.TrySetResult();
        return t;
    }

    void Raise()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { _activity.Error("voice", $"Showing the speech queue failed: {ex.Message}"); }
    }

    public async ValueTask DisposeAsync()
    {
        StopAll();
        _stop.Cancel();
        try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
    }
}
