using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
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
public sealed record SpeechAsk(string Text, string? Voice = null, string? Who = null, string? Platform = null, string? Origin = null, int SpeedChange = 0, int VolumePercent = 100,
    int PitchChange = 0, string? Device = null, SpeechPriority Priority = SpeechPriority.Normal, bool UseFilter = true, string? From = null);

/// <summary>Normal waits its turn; Next goes before everything waiting; Now also stops what is speaking.</summary>
public enum SpeechPriority { Normal, Next, Now }

/// <summary>What asked for a message to be read, for Voice trigger filters.</summary>
public static class SpeechFrom
{
    public const string SpeakPage = "speak page", Recipe = "recipe", Ai = "ai reply", Script = "script", Replay = "replay";
    public static readonly string[] All = [SpeakPage, Recipe, Ai, Script, Replay];
    public const string PreviewDevice = "preview";
    /// <summary>How the step editor names the stream and preview outputs in Plays on.</summary>
    public const string StreamOutput = "Stream output", PreviewOutput = "Preview output";
}

/// <summary>A stretch of text after the spam filter: words to say, or a bleep.</summary>
public sealed record SpeechPiece(string Text, bool Bleep);

/// <summary>What the spam filter made of text about to be read: skip it (naming the rule), or say these pieces.</summary>
public sealed record SpeechScreen(string? SkipRule, IReadOnlyList<SpeechPiece> Pieces);

/// <summary>One voice's stretch of a message.</summary>
public sealed class SpeechPart
{
    internal SpeechPart(VoiceAlias voice, string text, string why, bool bleep = false) { Voice = voice; Text = text; Why = why; IsBleep = bleep; }
    public VoiceAlias Voice { get; }
    public string Text { get; }
    /// <summary>A bleep tone in place of words the spam filter took out.</summary>
    public bool IsBleep { get; }
    /// <summary>Why this voice, like "the [Plankton] tag" or "the default voice".</summary>
    public string Why { get; }
    public SpeechStatus Status { get; internal set; } = SpeechStatus.Waiting;
    /// <summary>The audio once it has played, for Replay and Save audio.</summary>
    public SpeechAudio? Recording { get; internal set; }
    internal Task<SpeechAudio>? Audio;
}

/// <summary>A message in the queue or history.</summary>
public sealed class SpeechMessage
{
    internal SpeechMessage(string id, string text, SpeechAsk ask, DateTimeOffset created, IReadOnlyList<SpeechPart> parts)
    {
        Id = id; Text = text; Who = ask.Who; Platform = ask.Platform; Origin = ask.Origin; Created = created; Parts = parts;
        From = ask.From ?? SpeechFrom.Recipe; Device = ask.Device;
    }
    /// <summary>What asked for it: one of SpeechFrom's values.</summary>
    public string From { get; }
    /// <summary>Where it plays when set: "preview" or a device's name. Null uses the voice's own output.</summary>
    public string? Device { get; }
    public string Id { get; }
    public string Text { get; }
    public string? Who { get; }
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

    public void AddEngine(ISpeechEngine engine) { lock (_gate) _engines[engine.Id] = engine; }
    public ISpeechEngine? Engine(string id) { lock (_gate) return _engines.GetValueOrDefault(id); }
    public IReadOnlyList<ISpeechEngine> Engines { get { lock (_gate) return _engines.Values.ToList(); } }

    /// <summary>The spam filter's check on what is about to be read. Set by ShowHost.</summary>
    public Func<string, SpeechScreen?>? Screen { get; set; }

    public bool IsPaused { get { lock (_gate) return _paused; } }
    public bool PausesAfterCurrent { get { lock (_gate) return _pauseAfter; } }
    public SpeechMessage? Current { get { lock (_gate) return _current; } }
    public SpeechPart? CurrentPart { get { lock (_gate) return _currentPart; } }

    /// <summary>Newest first: what is waiting, what is speaking, then history.</summary>
    public IReadOnlyList<SpeechMessage> Messages { get { lock (_gate) return _all.AsEnumerable().Reverse().ToList(); } }
    public int Waiting { get { lock (_gate) return _all.Count(m => m.IsOpen && m != _current); } }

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
        var text = Readable(ask.Text);
        if (text.Length == 0) throw new InvalidOperationException("There is nothing to say. Check the text and the variables it uses.");
        if (text.Length > MaxLength) throw new InvalidOperationException($"{text.Length} characters is too long to read aloud; the most is {MaxLength}.");
        var (start, why) = Resolve(ask.Voice);
        start = Adjust(start, ask);
        var chat = _voices.All.Where(v => v.Enabled).Select(v => Adjust(v, ask)).ToList();
        var segments = VoiceTags.Split(text, start, why, chat);
        if (segments.Count == 0) throw new InvalidOperationException("There is nothing to say once the voice tags are taken out.");
        var parts = new List<SpeechPart>();
        string? skippedBy = null;
        var screened = false;
        foreach (var s in segments)
        {
            var screen = ask.UseFilter ? Screen?.Invoke(s.Text) : null;
            if (screen is null) { parts.Add(new SpeechPart(s.Voice, s.Text, s.Why)); continue; }
            screened = true;
            if (screen.SkipRule is not null) { skippedBy = screen.SkipRule; parts.Add(new SpeechPart(s.Voice, s.Text, s.Why)); break; }
            foreach (var piece in screen.Pieces) parts.Add(new SpeechPart(s.Voice, piece.Text, s.Why, piece.Bleep));
        }
        if (skippedBy is null && parts.Count == 0) skippedBy = "the spam filter";
        // What shows in captions and the queue is what is said, never the words taken out.
        if (screened) text = string.Join(" ", parts.Select(p => p.Text));
        SpeechMessage message;
        lock (_gate) message = new SpeechMessage("s" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture), skippedBy is null ? text : "(not read aloud)", ask, _time.GetUtcNow(), skippedBy is null ? parts : Array.Empty<SpeechPart>());
        if (skippedBy is not null)
        {
            message.Status = SpeechStatus.Skipped;
            message.Error = $"Not read aloud: it broke the {skippedBy} rule on the Spam filter page.";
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
            var parts = old.Parts.Select(p => new SpeechPart(p.Voice, p.Text, p.Why) { Audio = Task.FromResult(p.Recording!) }).ToList();
            again = new SpeechMessage("s" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture), old.Text,
                new SpeechAsk(old.Text, null, old.Who, old.Platform, "replay", From: SpeechFrom.Replay), _time.GetUtcNow(), parts) { ReplayOf = old.Id };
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
        var clips = m.Parts.Select(p => p.Recording!).ToList();
        var first = clips[0];
        if (clips.Any(c => c.SampleRate != first.SampleRate || c.Channels != first.Channels || c.BitsPerSample != first.BitsPerSample))
            throw new InvalidOperationException("Its parts use different audio formats, so they cannot go in one file yet.");
        var all = new SpeechAudio(clips.SelectMany(c => c.Pcm).ToArray(), first.SampleRate, first.Channels, first.BitsPerSample);
        AtomicFile.WriteAllBytes(path, all.ToWav());
    }

    /// <summary>Plays a voice on the preview device, never on stream and never in the queue.</summary>
    public async Task PreviewAsync(VoiceAlias voice, string text, CancellationToken ct = default)
    {
        var output = Output ?? throw new InvalidOperationException("Speech can only be heard in the desktop app on Windows.");
        var engine = Engine(voice.Engine) ?? throw new InvalidOperationException(NoEngine(voice.Engine));
        var audio = await engine.SynthesizeAsync(Readable(text), voice, ct).ConfigureAwait(false);
        var settings = _voices.Settings;
        using var playback = output.Play(audio, settings.PreviewDevice, Math.Clamp(voice.Volume * settings.Volume / 100, 0, 100));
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
            _playing?.Stop();
        }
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
    /// <summary>Between a service and one of its voices, like "ElevenLabs · Rachel".</summary>
    public const string ServiceSeparator = " \u00b7 ";

    /// <summary>
    /// Every voice a recipe can name: yours from Voice > Voices, then each service's own voices as
    /// "Service · Voice" (Windows included), for the step editor's voice list.
    /// </summary>
    public IReadOnlyList<string> VoiceNames()
    {
        var names = new List<string> { DefaultVoiceName };
        names.AddRange(_voices.All.Select(v => v.Name));
        foreach (var engine in Engines.OrderBy(e => e.Id == VoiceAlias.WindowsEngineId ? 0 : 1).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<EngineVoice> list;
            try { list = engine.Voices(); } catch (InvalidOperationException) { continue; }
            names.AddRange(list.Select(v => engine.Title + ServiceSeparator + v.Name));
        }
        return names;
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
        if (engine is null) throw new InvalidOperationException($"{service} is not a voice service in Cuetra. Set one up on Voice > Services.");
        IReadOnlyList<EngineVoice> list;
        try { list = engine.Voices(); } catch (InvalidOperationException ex) { throw new InvalidOperationException($"{engine.Title}: {ex.Message}"); }
        var v = list.FirstOrDefault(x => string.Equals(x.Name, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(x => string.Equals(x.Id, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(list.Count == 0
                ? $"{engine.Title} has no voices loaded. Check it on Voice > Services."
                : $"{engine.Title} has no voice called {voiceName}.");
        return new VoiceAlias { Id = engine.Id + ":" + v.Id, Name = v.Name, Engine = engine.Id, EngineVoice = v.Id, Color = "#5A5A63", Icon = "chat" };
    }

    /// <summary>A Windows voice, not saved on the Voice page: the first whose name contains the text, or the first of all.</summary>
    VoiceAlias? WindowsVoice(string? contains)
    {
        var engine = Engine(VoiceAlias.WindowsEngineId);
        if (engine is null) return null;
        IReadOnlyList<EngineVoice> list;
        try { list = engine.Voices(); } catch (InvalidOperationException) { return null; }
        var v = contains is null ? list.FirstOrDefault() : list.FirstOrDefault(x => x.Name.Contains(contains, StringComparison.OrdinalIgnoreCase));
        return v is null ? null : new VoiceAlias { Id = "windows:" + v.Id, Name = v.Name, EngineVoice = v.Id, Color = "#5A5A63", Icon = "chat" };
    }

    static VoiceAlias Adjust(VoiceAlias v, SpeechAsk ask)
    {
        if (ask.SpeedChange == 0 && ask.VolumePercent == 100 && ask.PitchChange == 0) return v;
        var c = v.Copy();
        c.Speed = Math.Clamp(c.Speed + ask.SpeedChange, -10, 10);
        c.Pitch = Math.Clamp(c.Pitch + ask.PitchChange, -10, 10);
        c.Volume = Math.Clamp(c.Volume * ask.VolumePercent / 100, 0, 100);
        return c;
    }

    string NoEngine(string id) => id == VoiceAlias.WindowsEngineId
        ? "Windows voices can only be used in the desktop app on Windows."
        : $"This voice uses {id}, which is not in Cuetra. Pick another voice on Voice > Voices.";

    async Task<SpeechAudio> MakeAsync(SpeechMessage m, SpeechPart part)
    {
        var ct = m.Cancel.Token;
        await _makers.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (part.IsBleep) return Bleep();
            var engine = Engine(part.Voice.Engine) ?? throw new InvalidOperationException(NoEngine(part.Voice.Engine));
            lock (_gate) { part.Status = SpeechStatus.Making; if (m.Status == SpeechStatus.Waiting) m.Status = SpeechStatus.Making; }
            Raise();
            var audio = await engine.SynthesizeAsync(part.Text, part.Voice, ct).ConfigureAwait(false);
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
        var pausedNow = false;
        lock (_gate) { _current = m; _busy = true; }
        var ct = m.Cancel.Token;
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
                var device = m.Device switch
                {
                    null or "" => part.Voice.Output ?? settings.OutputDevice,
                    SpeechFrom.PreviewDevice => settings.PreviewDevice,
                    var named => named,
                };
                IPlayback playback;
                lock (_gate)
                {
                    ct.ThrowIfCancellationRequested();
                    playback = output.Play(audio, device, Math.Clamp(part.Voice.Volume * settings.Volume / 100, 0, 100));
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
            lock (_gate) { _current = null; _currentPart = null; }
            Raise();
            CheckEmptied();
        }
    }

    void Trim()
    {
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
