using Cuetra.Core.Voice;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Text to speech through the Voice page's queue: Speak, Stop, Control speech, Get voices and Get speech queue.</summary>
internal sealed class SpeechStep(StepInfo info, SpeechQueue? queue, VoiceStore? voices, Storage.UserDataPaths? paths = null) : IStepHandler
{
    public const int MaxLength = SpeechQueue.MaxLength;
    public static readonly string[] Controls = ["pause", "resume", "toggle pause", "pause after this", "skip", "clear waiting", "remove", "replay", "replay last", "set volume"];
    public static readonly string[] WaitFor = ["this message is said", "the queue is empty"];
    public static readonly string[] SoundWhen = ["in the speech queue", "right now"];
    public static readonly string[] Priorities = ["wait in line", "go next", "interrupt now"];
    public static readonly string[] ViewerActions = ["set", "clear", "get"];
    public static readonly string[] SwapActions = ["start", "end"];
    public const string StreamOutput = SpeechFrom.StreamOutput, PreviewOutput = SpeechFrom.PreviewOutput;

    public static readonly StepInfo[] Definitions =
    [
        new("tts.speak", "Sound", "Speak text", "Read text aloud in the speech queue on the Voice page, like a viewer's message or %user% just followed. Messages wait their turn, so two never talk over each other. [Voice name] tags in the text switch voices and [sound] tags play your sounds. Links are read as \"link\". Sets %speechId%, and %speechSkipped% to true when it was not queued.", [
            new("text", "Text", ArgKind.LongText, true, $"Up to {MaxLength} characters. [Plankton] Hi! switches to your Plankton voice."),
            new("voice", "Voice", ArgKind.Voice, false, "One of your voices, or any service's voice for just this line. Empty uses your default voice. Takes a %variable% with a voice's name."),
            new("rate", "Speed change", ArgKind.Number, Default: "0", Help: "Added to the voice's own speed. 0 keeps it.") { Min = -10, Max = 10 },
            new("pitch", "Pitch change", ArgKind.Number, Default: "0", Help: "Added to the voice's own pitch. Some online voices have no pitch.") { Min = -10, Max = 10 },
            new("volume", "Volume (%)", ArgKind.Number, Default: "100", Help: "Of the voice's own volume.") { Min = 0, Max = 100 },
            new("playOn", "Plays on", ArgKind.AudioDevice, Default: StreamOutput, Help: "Your stream output from Voice > Output, your preview output (headphones), or a device."),
            new("priority", "When", ArgKind.Choice, Default: Priorities[0], Choices: Priorities),
            new("who", "Read as viewer", ArgKind.Text, Help: "Uses their viewer voice when no voice is picked, and shows in the queue. Empty uses %user% for the queue only."),
            new("filter", "Use the spam filter", ArgKind.Bool, Default: "true", Help: "Rules set to Voice or Both check this text."),
            new("maxWaiting", "Skip when this many wait", ArgKind.Number, Help: "Not queued when the queue already has this many waiting. Empty always queues.") { Min = 1, SliderTo = 20 },
            new("wait", "Wait until said", ArgKind.Bool, Default: "false")]),
        new("tts.read-chat", "Sound", "Read chat message", "Read a viewer's chat message aloud in their own voice: the voice they picked or you gave them on Voice > Viewers, else their role's voice, else your default. Put it on a Chat message trigger. [Voice] tags switch voices and [sound] tags play sounds. Sets %speechId%, and %speechSkipped% to true when it was not read.", [
            new("text", "Message", ArgKind.LongText, Default: "%message%", Help: "Empty reads %message%."),
            new("nameFirst", "Say their name first", ArgKind.Bool, Default: "false", Help: "Reads \"Mia says\" before the message."),
            new("skipCommands", "Skip commands", ArgKind.Bool, Default: "true", Help: "Messages that start with ! are not read."),
            new("maxLength", "Read at most (characters)", ArgKind.Number, Help: "Longer messages are cut. Empty reads up to " + MaxLength + ".") { Min = 10, Max = MaxLength, SliderTo = 300 },
            new("voice", "Voice", ArgKind.Voice, Help: "Empty uses their own voice. Pick one to read everyone in it."),
            new("playOn", "Plays on", ArgKind.AudioDevice, Default: StreamOutput),
            new("priority", "When", ArgKind.Choice, Default: Priorities[0], Choices: Priorities),
            new("filter", "Use the spam filter", ArgKind.Bool, Default: "true"),
            new("maxWaiting", "Skip when this many wait", ArgKind.Number, Help: "Busy chat: not read when the queue already has this many waiting.") { Min = 1, SliderTo = 20 },
            new("wait", "Wait until said", ArgKind.Bool, Default: "false")]),
        new("tts.viewer-voice", "Sound", "Viewer voice", "Give a viewer their own voice for everything of theirs read aloud, take it away, or look it up. For a !voice command: Set, with %input0% as the voice; a name that does not exist sets %viewerVoiceOk% to false and %viewerVoiceProblem%, so the recipe can tell them. Sets %viewerVoice% and %viewerVoiceBefore%.", [
            new("action", "Do", ArgKind.Choice, true, Default: ViewerActions[0], Choices: ViewerActions),
            new("viewer", "Viewer", ArgKind.Text, Help: "Their name in chat. Empty is whoever ran it (%userName%)."),
            new("voice", "Voice", ArgKind.Voice, Help: "One of your voices, or random for any voice that is on. Takes %input0%.") { ShownWhen = "action=set" }]),
        new("tts.voice-for", "Sound", "Voice for a while", "Everyone, or one viewer, talks in another voice for a while, then goes back. Great for a channel point reward. Random voice picks one of yours. Sets %swapVoice% and %swapUntil%, and fires Voice for a while started and ended.", [
            new("action", "Do", ArgKind.Choice, true, Default: SwapActions[0], Choices: SwapActions),
            new("who", "Who", ArgKind.Text, Help: "Empty is everyone. %userName% is whoever redeemed it."),
            new("voice", "Voice", ArgKind.Voice, Help: "Any of your voices, or a service voice.") { ShownWhen = "action=start" },
            new("for", "For how long", ArgKind.Text, Default: "5m", Help: "Like 30s, 5m or 1h.") { ShownWhen = "action=start" }]),
        new("tts.save", "Sound", "Save speech to file", "Make speech into a .wav file without playing it, for a sound alert, a video or a Play sound step. [Voice] tags, [sound] tags and the spam filter work as they do when read aloud. Sets %speechFile% (the full path) and %speechSeconds%.", [
            new("text", "Text", ArgKind.LongText, true, $"Up to {MaxLength} characters."),
            new("voice", "Voice", ArgKind.Voice, Help: "Empty uses your default voice. Random voice picks one of yours."),
            new("path", "Save as", ArgKind.Text, true, "A full path like C:\\Stream\\alert.wav, or a name like alert.wav for UserData\\Files. It is replaced if it is there.", "speech.wav"),
            new("rate", "Speed change", ArgKind.Number, Default: "0") { Min = -10, Max = 10 },
            new("pitch", "Pitch change", ArgKind.Number, Default: "0") { Min = -10, Max = 10 },
            new("volume", "Volume (%)", ArgKind.Number, Default: "100") { Min = 0, Max = 100 },
            new("filter", "Use the spam filter", ArgKind.Bool, Default: "true")]),
        new("tts.sound", "Sound", "Play voice sound", "Play one of your sounds from Voice > Sounds: in the speech queue after what is waiting, or right now over whatever is being read. A sound with a few files picks one each time. Fires Sound played. Sets %soundFile% (right now) or %speechId% (in the queue).", [
            new("sound", "Sound", ArgKind.Sound, true, "One of your sounds. Takes a %variable% with its name."),
            new("when", "When", ArgKind.Choice, Default: SoundWhen[0], Choices: SoundWhen),
            new("playOn", "Plays on", ArgKind.AudioDevice, Default: StreamOutput, Help: "A sound with its own device on Voice > Sounds always plays there."),
            new("wait", "Wait until it ends", ArgKind.Bool, Default: "false")]),
        new("tts.wait", "Sound", "Wait for speech", "Hold the recipe until a message has been said, or until nothing is left to say, then carry on. Sets %speechStatus% (done, skipped, failed or cleared) and %speechTimedOut%.", [
            new("until", "Wait until", ArgKind.Choice, true, Default: WaitFor[0], Choices: WaitFor),
            new("message", "Message", ArgKind.Text, Default: "%speechId%", Help: "%speechId% is the last one this recipe spoke.") { ShownWhen = "until=this message is said" },
            new("timeout", "Give up after (seconds)", ArgKind.Number, Default: "60", Help: "Then the recipe carries on with %speechTimedOut% true.") { Min = 1, Max = 600, SliderTo = 120 }]),
        new("tts.stop", "Sound", "Stop speaking", "Stop what is being read aloud and drop everything waiting in the speech queue.", []),
        new("tts.control", "Sound", "Control speech", "Everything the Queue page does: pause, resume, pause once the current message ends, skip it, drop what is waiting, take one message out, play one again, or change the speech volume. Sets %speechPaused%, and %speechId% after a replay.", [
            new("action", "Do", ArgKind.Choice, true, Default: "pause", Choices: Controls),
            new("message", "Message", ArgKind.Text, Default: "%speechId%", Help: "%speechId% is the last one this recipe spoke.") { ShownWhen = "action=remove|replay" },
            new("level", "Speech volume (%)", ArgKind.Number, Default: "100", Help: "The volume on Voice > Output, on top of each voice's own.") { ShownWhen = "action=set volume", Min = 0, Max = 100 }]),
        new("tts.voices", "Sound", "Get voices", "Sets %voices% to your voices from Voice > Voices, %windowsVoices% to the voices installed in Windows (comma separated) and %voiceCount%.", []),
        new("tts.queue", "Sound", "Get speech queue", "Sets %speechWaiting% (how many wait), %speechSpeaking% (true or false), %speechPaused%, %speechNow% (the text being said) and %speechVoice%.", []),
    ];

    /// <summary>For CPH.TtsSpeak.</summary>
    internal SpeechQueue? Queue => queue;

    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step) => Kind switch
    {
        "tts.speak" or "tts.save" => BuiltInSteps.Need(step, "text"),
        "tts.sound" => BuiltInSteps.Need(step, "sound"),
        "tts.control" or "tts.viewer-voice" or "tts.voice-for" => BuiltInSteps.Need(step, "action"),
        _ => [],
    };

    /// <summary>What actually gets read: links as "link", spaces tidied.</summary>
    internal static string Readable(string text) => SpeechQueue.Readable(text);

    SpeechQueue Need(string title) => queue ?? throw new StepException($"{title}: speech is not available here.");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        switch (Kind)
        {
            case "tts.stop":
                if (ctx.Simulated) ctx.Activity.Info("voice", "[simulated] would stop speaking and drop what is waiting", ctx.RunId, simulated: true);
                else Need("Stop speaking").StopAll();
                return StepOutcome.Continue;
            case "tts.control":
            {
                var action = (ctx.RequireArg(step, "action") ?? "").Trim().ToLowerInvariant();
                if (!Controls.Contains(action)) throw new StepException($"Control speech: pick one of {string.Join(", ", Controls)}, not \"{action}\".");
                if (ctx.Simulated) { ctx.Activity.Info("voice", $"[simulated] would {action} the speech queue", ctx.RunId, simulated: true); return StepOutcome.Continue; }
                var q = Need("Control speech");
                string MessageId() => ctx.OptionalArg(step, "message")?.Trim() is { Length: > 0 } id ? id
                    : Var(ctx, "speechId") ?? throw new StepException($"Control speech: say which message to {action}. %speechId% is the one a Speak text step made.");
                try
                {
                    switch (action)
                    {
                        case "pause": q.Pause(); break;
                        case "resume": q.Resume(); break;
                        case "toggle pause": if (q.IsPaused) q.Resume(); else q.Pause(); break;
                        case "pause after this": if (!q.PausesAfterCurrent) q.PauseAfterCurrent(); break;
                        case "skip": q.Skip(); break;
                        case "remove":
                        {
                            var id = MessageId();
                            if (!q.Remove(id)) ctx.Activity.Info("voice", $"Control speech in {ctx.Recipe.Name}: message {id} was not waiting, so there was nothing to take out.", ctx.RunId);
                            break;
                        }
                        case "replay": ctx.Vars["speechId"] = q.Replay(MessageId()).Id; break;
                        case "replay last":
                        {
                            var last = q.Messages.FirstOrDefault(m => m.CanReplay)
                                ?? throw new StepException("Control speech: nothing has been said yet that can be played again.");
                            ctx.Vars["speechId"] = q.Replay(last.Id).Id;
                            break;
                        }
                        case "set volume":
                        {
                            var raw = ctx.OptionalArg(step, "level")?.Trim() ?? "";
                            if (!int.TryParse(raw, out var level) || level < 0 || level > 100) throw new StepException($"Control speech: Speech volume goes from 0 to 100, not \"{raw}\".");
                            q.Volume = level;
                            break;
                        }
                        default: ctx.Vars["speechCleared"] = q.ClearWaiting(); break;
                    }
                }
                catch (InvalidOperationException ex) { throw new StepException($"Control speech: {ex.Message}"); }
                ctx.Vars["speechPaused"] = q.IsPaused;
                return StepOutcome.Continue;
            }
            case "tts.voices":
            {
                var mine = voices?.All.Select(v => v.Name).ToList() ?? new();
                var windows = Need("Get voices").Engine(VoiceAlias.WindowsEngineId)?.Voices().Select(v => v.Name).ToList() ?? new();
                ctx.Vars["voices"] = string.Join(", ", mine);
                ctx.Vars["windowsVoices"] = string.Join(", ", windows);
                ctx.Vars["voiceCount"] = mine.Count;
                return StepOutcome.Continue;
            }
            case "tts.viewer-voice":
                return ViewerVoice(step, ctx);
            case "tts.voice-for":
                return VoiceFor(step, ctx);
            case "tts.read-chat":
                return await ReadChatAsync(step, ctx).ConfigureAwait(false);
            case "tts.save":
                return await SaveAsync(step, ctx).ConfigureAwait(false);
            case "tts.wait":
                return await WaitAsync(step, ctx).ConfigureAwait(false);
            case "tts.sound":
                return await PlaySoundAsync(step, ctx).ConfigureAwait(false);
            case "tts.queue":
            {
                var q = Need("Get speech queue");
                var now = q.Current;
                ctx.Vars["speechWaiting"] = q.Waiting;
                ctx.Vars["speechSpeaking"] = now is not null;
                ctx.Vars["speechPaused"] = q.IsPaused;
                ctx.Vars["speechNow"] = now?.Text ?? "";
                ctx.Vars["speechVoice"] = q.CurrentPart?.Voice.Name ?? "";
                return StepOutcome.Continue;
            }
        }

        var said = Readable(ctx.RequireArg(step, "text"));
        if (said.Length == 0) throw new StepException("Speak text: there is nothing to say. Check the text and the variables it uses.");
        if (said.Length > MaxLength) throw new StepException($"Speak text: {said.Length} characters is too long to read aloud; the most is {MaxLength}.");
        // Only a name typed in Read as viewer brings in their viewer voice, so alerts stay in your voice.
        var asViewer = ctx.OptionalArg(step, "who")?.Trim() is { Length: > 0 } typed ? typed.TrimStart('@') : null;
        return await SpeakAsync(step, ctx, "Speak text", said, asViewer, asViewer, null, SpeechFrom.Recipe).ConfigureAwait(false);
    }

    async Task<StepOutcome> SaveAsync(Step step, RunContext ctx)
    {
        const string title = "Save speech to file";
        var text = Readable(ctx.RequireArg(step, "text"));
        if (text.Length == 0) throw new StepException($"{title}: there is nothing to say. Check the text and the variables it uses.");
        var full = FilePaths.Resolve(ctx, step, paths, title, writing: true);
        if (!full.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) full += ".wav";
        int Number(string key, int def, int min, int max, string what)
        {
            var raw = ctx.OptionalArg(step, key);
            if (string.IsNullOrWhiteSpace(raw)) return def;
            return int.TryParse(raw.Trim(), out var n) && n >= min && n <= max ? n : throw new StepException($"{title}: {what} goes from {min} to {max}, not \"{raw}\".");
        }
        var rate = Number("rate", 0, -10, 10, "speed");
        var pitch = Number("pitch", 0, -10, 10, "pitch");
        var volume = Number("volume", 100, 0, 100, "volume");
        var filterRaw = ctx.OptionalArg(step, "filter")?.Trim();
        var filter = string.IsNullOrEmpty(filterRaw) || (bool.TryParse(filterRaw, out var f) ? f : throw new StepException($"{title}: Use the spam filter should be true or false, not \"{filterRaw}\"."));
        var voice = ctx.OptionalArg(step, "voice")?.Trim();
        ctx.Vars["speechFile"] = full;
        if (ctx.Simulated)
        {
            ctx.Activity.Info("voice", $"[simulated] would save \"{(text.Length > 60 ? text[..60] + "..." : text)}\" to {FilePaths.Shown(full, paths)}", ctx.RunId, simulated: true);
            ctx.Vars["speechSeconds"] = 0;
            return StepOutcome.Continue;
        }
        SpeechAudio audio;
        try
        {
            audio = await Need(title).RenderAsync(new SpeechAsk(text, string.IsNullOrEmpty(voice) ? null : voice, Var(ctx, "user"), Var(ctx, "platform"),
                $"{title} in {ctx.Recipe.Name}", rate, volume, pitch, UseFilter: filter, From: SpeechFrom.Recipe), ctx.CancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            Storage.AtomicFile.WriteAllBytes(full, audio.ToWav());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StepException($"{title}: could not write {FilePaths.Shown(full, paths)}: {ex.Message}");
        }
        ctx.Vars["speechSeconds"] = Math.Round(audio.Duration.TotalSeconds, 1);
        ctx.Activity.Info("voice", $"Saved speech to {FilePaths.Shown(full, paths)} ({audio.Duration.TotalSeconds:0.0} s).", ctx.RunId);
        return StepOutcome.Continue;
    }

    async Task<StepOutcome> PlaySoundAsync(Step step, RunContext ctx)
    {
        const string title = "Play voice sound";
        var name = ctx.RequireArg(step, "sound").Trim().Trim('[', ']');
        var store = voices ?? throw new StepException($"{title}: sounds are not available here.");
        var sound = store.FindSound(name);
        if (sound is null)
        {
            var names = store.Sounds.Select(s => s.Name).ToList();
            throw new StepException(names.Count == 0 ? $"{title}: there is no sound called {name}. Add sounds on Voice > Sounds."
                : $"{title}: there is no sound called {name}. Your sounds: {string.Join(", ", names)}.");
        }
        if (!sound.Enabled) throw new StepException($"{title}: the sound {sound.Name} is turned off on Voice > Sounds.");
        var when = ctx.OptionalArg(step, "when")?.Trim().ToLowerInvariant() is { Length: > 0 } w ? w : SoundWhen[0];
        if (!SoundWhen.Contains(when)) throw new StepException($"{title}: When should be one of {string.Join(", ", SoundWhen)}, not \"{when}\".");
        var waitRaw = ctx.OptionalArg(step, "wait")?.Trim();
        var wait = !string.IsNullOrEmpty(waitRaw) && (bool.TryParse(waitRaw, out var b) ? b : throw new StepException($"{title}: Wait until it ends should be true or false, not \"{waitRaw}\"."));
        var playOn = ctx.OptionalArg(step, "playOn")?.Trim();
        var device = string.IsNullOrEmpty(playOn) || playOn.Equals(StreamOutput, StringComparison.OrdinalIgnoreCase) ? null
            : playOn.Equals(PreviewOutput, StringComparison.OrdinalIgnoreCase) ? SpeechFrom.PreviewDevice : playOn;
        if (ctx.Simulated) { ctx.Activity.Info("voice", $"[simulated] would play [{sound.Name}] {when}", ctx.RunId, simulated: true); return StepOutcome.Continue; }
        var q = Need(title);
        var who = Var(ctx, "user") ?? Var(ctx, "userName");
        if (when == SoundWhen[1])
        {
            var play = q.PlaySoundNowAsync(sound, device, who is not null, who, ctx.CancellationToken);
            if (!wait)
            {
                var recipe = ctx.Recipe.Name;
                _ = play.ContinueWith(t => ctx.Activity.Warn("voice", $"{title} in {recipe}: {(t.Exception?.InnerException ?? t.Exception)?.Message}"), TaskContinuationOptions.OnlyOnFaulted);
                return StepOutcome.Continue;
            }
            try { ctx.Vars["soundFile"] = await play.ConfigureAwait(false); }
            catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
            return StepOutcome.Continue;
        }
        SpeechMessage message;
        try { message = q.Speak(new SpeechAsk("[" + sound.Name + "]", null, who, Var(ctx, "platform"), $"{title} in {ctx.Recipe.Name}", Device: device, UseFilter: false, From: SpeechFrom.Recipe)); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ctx.Vars["speechId"] = message.Id;
        if (wait) await message.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        return StepOutcome.Continue;
    }

    async Task<StepOutcome> WaitAsync(Step step, RunContext ctx)
    {
        const string title = "Wait for speech";
        var until = (ctx.OptionalArg(step, "until")?.Trim().ToLowerInvariant() is { Length: > 0 } u ? u : WaitFor[0]);
        if (!WaitFor.Contains(until)) throw new StepException($"{title}: Wait until should be one of {string.Join(", ", WaitFor)}, not \"{until}\".");
        var timeoutRaw = ctx.OptionalArg(step, "timeout")?.Trim();
        var timeout = string.IsNullOrEmpty(timeoutRaw) ? 60
            : int.TryParse(timeoutRaw, out var t) && t >= 1 && t <= 600 ? t : throw new StepException($"{title}: Give up after goes from 1 to 600 seconds, not \"{timeoutRaw}\".");
        ctx.Vars["speechTimedOut"] = false;
        if (ctx.Simulated) { ctx.Vars["speechStatus"] = "done"; return StepOutcome.Continue; }
        var q = Need(title);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        try
        {
            if (until == WaitFor[0])
            {
                var id = ctx.OptionalArg(step, "message")?.Trim() is { Length: > 0 } m ? m
                    : Var(ctx, "speechId") ?? throw new StepException($"{title}: say which message. %speechId% is the one a Speak text step made, and there is none here.");
                var message = q.Find(id) ?? throw new StepException($"{title}: message {id} is not in the speech queue or its history.");
                try { await message.Spoken.WaitAsync(limit.Token).ConfigureAwait(false); }
                catch (InvalidOperationException) { }   // failed: the status says so
                ctx.Vars["speechStatus"] = message.Status.ToString().ToLowerInvariant();
            }
            else
            {
                // The queue has no single task for "empty", so look each time it changes, and now and then.
                var empty = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Check() { if (q.Current is null && q.Waiting == 0) empty.TrySetResult(); }
                q.Changed += Check;
                try
                {
                    Check();
                    while (!empty.Task.IsCompleted)
                    {
                        await Task.WhenAny(empty.Task, Task.Delay(250, limit.Token)).ConfigureAwait(false);
                        Check();
                    }
                }
                finally { q.Changed -= Check; }
                ctx.Vars["speechStatus"] = "done";
            }
        }
        catch (OperationCanceledException) when (!ctx.CancellationToken.IsCancellationRequested)
        {
            ctx.Vars["speechTimedOut"] = true;
            ctx.Vars["speechStatus"] = "timed out";
            ctx.Activity.Info("voice", $"{title} in {ctx.Recipe.Name}: gave up after {timeout} s and carried on.", ctx.RunId);
        }
        return StepOutcome.Continue;
    }

    static string? Var(RunContext ctx, string key) => ctx.Vars.TryGetValue(key, out var v) && v is not null && v.ToString() is { Length: > 0 } s ? s : null;

    async Task<StepOutcome> ReadChatAsync(Step step, RunContext ctx)
    {
        const string title = "Read chat message";
        var raw = ctx.OptionalArg(step, "text") is { Length: > 0 } t ? t : Var(ctx, "message") ?? "";
        ctx.Vars["speechSkipped"] = true;
        if (raw.Trim().Length == 0) { ctx.Activity.Info("voice", $"{title} in {ctx.Recipe.Name}: there is no message to read (no %message%). Put the recipe on a Chat message trigger.", ctx.RunId); return StepOutcome.Continue; }
        bool On(string key, bool def) => ctx.OptionalArg(step, key) is { Length: > 0 } v ? bool.TryParse(v.Trim(), out var b) ? b : throw new StepException($"{title}: {key} should be true or false, not \"{v}\".") : def;
        if (On("skipCommands", true) && raw.TrimStart().StartsWith('!')) return StepOutcome.Continue;
        var text = Readable(raw);
        if (ctx.OptionalArg(step, "maxLength")?.Trim() is { Length: > 0 } capRaw)
        {
            if (!int.TryParse(capRaw, out var cap) || cap < 10 || cap > MaxLength) throw new StepException($"{title}: Read at most goes from 10 to {MaxLength}, not \"{capRaw}\".");
            text = Cut(text, cap);
        }
        else text = Cut(text, MaxLength);
        if (text.Length == 0) return StepOutcome.Continue;
        var name = Var(ctx, "user") ?? Var(ctx, "userName");
        if (On("nameFirst", false) && name is not null) text = $"{name} says {text}";
        var roles = new List<string>();
        foreach (var (key, role) in new[] { ("isBroadcaster", Events.Roles.Broadcaster), ("isMod", Events.Roles.Moderator), ("isVip", Events.Roles.Vip), ("isSub", Events.Roles.Subscriber) })
            if (bool.TryParse(Var(ctx, key), out var has) && has) roles.Add(role);
        return await SpeakAsync(step, ctx, title, text, Var(ctx, "userName") ?? name ?? "", name, roles, SpeechFrom.Chat).ConfigureAwait(false);
    }

    /// <summary>Cuts at the last whole word that fits, so nothing is read half a word.</summary>
    static string Cut(string text, int most)
    {
        if (text.Length <= most) return text;
        var cut = text[..most];
        if (!char.IsWhiteSpace(text[most]) && cut.LastIndexOf(' ') is var space && space > most / 2) cut = cut[..space];
        return cut.TrimEnd();
    }

    StepOutcome ViewerVoice(Step step, RunContext ctx)
    {
        const string title = "Viewer voice";
        var action = (ctx.RequireArg(step, "action") ?? "").Trim().ToLowerInvariant();
        if (!ViewerActions.Contains(action)) throw new StepException($"{title}: Do should be one of {string.Join(", ", ViewerActions)}, not \"{action}\".");
        var viewer = (ctx.OptionalArg(step, "viewer")?.Trim() is { Length: > 0 } v ? v : Var(ctx, "userName") ?? Var(ctx, "user"))?.TrimStart('@')
            ?? throw new StepException($"{title}: say which viewer. There is no %userName% here.");
        var store = voices ?? throw new StepException($"{title}: voices are not available here.");
        var before = store.ViewerVoiceFor(viewer)?.Name ?? "";
        ctx.Vars["viewerVoiceBefore"] = before;
        if (action == "get") { ctx.Vars["viewerVoice"] = before; ctx.Vars["viewerHasVoice"] = before.Length > 0; return StepOutcome.Continue; }
        var wanted = action == "set" ? ctx.OptionalArg(step, "voice")?.Trim().Trim('[', ']') : null;
        if (action == "set" && string.IsNullOrEmpty(wanted)) throw new StepException($"{title}: pick the voice to give {viewer}, or random.");
        if (ctx.Simulated)
        {
            ctx.Activity.Info("voice", $"[simulated] {viewer} would {(wanted is null ? "lose their own voice" : "talk as " + wanted)}", ctx.RunId, simulated: true);
            ctx.Vars["viewerVoice"] = wanted ?? "";
            return StepOutcome.Continue;
        }
        ctx.Vars["viewerVoiceOk"] = true;
        ctx.Vars["viewerVoiceProblem"] = "";
        try { ctx.Vars["viewerVoice"] = Need(title).SetViewerVoice(viewer, wanted, $"recipe {ctx.Recipe.Name}")?.Name ?? ""; }
        catch (InvalidOperationException ex)
        {
            // A voice typed by a viewer (%input0%) that does not exist is their typo, not a broken recipe:
            // the recipe carries on and can tell them. A voice you typed in the step stops it.
            var fromChat = step.Args.TryGetValue("voice", out var rawVoice) && rawVoice?.Contains('%') == true;
            if (!fromChat) throw new StepException($"{title}: {ex.Message}");
            ctx.Vars["viewerVoiceOk"] = false;
            ctx.Vars["viewerVoiceProblem"] = ex.Message;
            ctx.Vars["viewerVoice"] = before;
            ctx.Activity.Info("voice", $"{title} in {ctx.Recipe.Name}: {viewer} asked for {wanted}. {ex.Message}", ctx.RunId);
        }
        return StepOutcome.Continue;
    }

    StepOutcome VoiceFor(Step step, RunContext ctx)
    {
        const string title = "Voice for a while";
        var action = (ctx.RequireArg(step, "action") ?? "").Trim().ToLowerInvariant();
        if (!SwapActions.Contains(action)) throw new StepException($"{title}: Do should be start or end, not \"{action}\".");
        var who = ctx.OptionalArg(step, "who")?.Trim().TrimStart('@') is { Length: > 0 } w ? w : null;
        if (action == "end")
        {
            if (!ctx.Simulated) Need(title).EndVoiceForAWhile(who);
            return StepOutcome.Continue;
        }
        var voice = ctx.OptionalArg(step, "voice")?.Trim();
        if (string.IsNullOrEmpty(voice)) throw new StepException($"{title}: pick the voice to use.");
        var forRaw = ctx.OptionalArg(step, "for")?.Trim() is { Length: > 0 } f ? f : "5m";
        if (Timers.TimerSnapshot.ParseDuration(forRaw) is not { } seconds || seconds < 1 || seconds > 86400)
            throw new StepException($"{title}: For how long should be like 30s, 5m or 1h (up to 24h), not \"{forRaw}\".");
        if (ctx.Simulated) { ctx.Activity.Info("voice", $"[simulated] {who ?? "everyone"} would talk as {voice} for {forRaw}", ctx.RunId, simulated: true); return StepOutcome.Continue; }
        try
        {
            var swap = Need(title).UseVoiceForAWhile(who, voice, TimeSpan.FromSeconds(seconds));
            ctx.Vars["swapVoice"] = swap.Voice.Name;
            ctx.Vars["swapUntil"] = swap.Until.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture);
        }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }

    /// <summary>The shared tail of Speak text and Read chat message: settings, the waiting limit, then the queue.</summary>
    async Task<StepOutcome> SpeakAsync(Step step, RunContext ctx, string title, string text, string? login, string? who, IReadOnlyList<string>? roles, string from)
    {
        bool Flag(string key, bool def) => ctx.OptionalArg(step, key) is { Length: > 0 } raw
            ? bool.TryParse(raw.Trim(), out var b) ? b : throw new StepException($"{title}: {key} should be true or false, not \"{raw}\".")
            : def;
        int Number(string key, int def, int min, int max, string what)
        {
            var raw = ctx.OptionalArg(step, key);
            if (string.IsNullOrWhiteSpace(raw)) return def;
            return int.TryParse(raw.Trim(), out var n) && n >= min && n <= max ? n : throw new StepException($"{title}: {what} goes from {min} to {max}, not \"{raw}\".");
        }
        var rate = Number("rate", 0, -10, 10, "speed");
        var pitch = Number("pitch", 0, -10, 10, "pitch");
        var volume = Number("volume", 100, 0, 100, "volume");
        var voice = ctx.OptionalArg(step, "voice")?.Trim();
        var wait = Flag("wait", false);
        var filter = Flag("filter", true);
        var priority = (ctx.OptionalArg(step, "priority")?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "wait in line" or "normal" => SpeechPriority.Normal,
            "go next" or "next" => SpeechPriority.Next,
            "interrupt now" or "interrupt" or "now" => SpeechPriority.Now,
            var other => throw new StepException($"{title}: When should be one of {string.Join(", ", Priorities)}, not \"{other}\"."),
        };
        var playOn = ctx.OptionalArg(step, "playOn")?.Trim();
        var device = string.IsNullOrEmpty(playOn) || playOn.Equals(StreamOutput, StringComparison.OrdinalIgnoreCase) ? null
            : playOn.Equals(PreviewOutput, StringComparison.OrdinalIgnoreCase) ? SpeechFrom.PreviewDevice : playOn;
        var maxRaw = ctx.OptionalArg(step, "maxWaiting")?.Trim();
        int? maxWaiting = string.IsNullOrEmpty(maxRaw) ? null
            : int.TryParse(maxRaw, out var mw) && mw >= 1 ? mw : throw new StepException($"{title}: Skip when this many wait needs a whole number from 1, not \"{maxRaw}\".");
        string? Var(string key) => SpeechStep.Var(ctx, key);
        who ??= Var("user") ?? Var("userName");
        ctx.Vars["spokenText"] = text;
        ctx.Vars["speechSkipped"] = false;
        if (ctx.Simulated) return StepOutcome.Continue;
        var queueNow = Need(title);
        if (maxWaiting is { } most && queueNow.Waiting >= most)
        {
            ctx.Vars["speechSkipped"] = true;
            ctx.Activity.Info("voice", $"{title} in {ctx.Recipe.Name}: not queued, {queueNow.Waiting} already waiting (the step skips at {most}).", ctx.RunId);
            return StepOutcome.Continue;
        }
        if (device is not null && device != SpeechFrom.PreviewDevice && queueNow.Output is { } output && output.Devices() is { Count: > 0 } devices
            && !devices.Contains(device, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"{title}: there is no sound device called {device}. Pick one in Plays on, or plug it in.");
        SpeechMessage message;
        try
        {
            message = queueNow.Speak(new SpeechAsk(text, string.IsNullOrEmpty(voice) ? null : voice,
                who, Var("platform"), $"{title} in {ctx.Recipe.Name}", rate, volume, pitch, device, priority, filter, from, login, roles));
        }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ctx.Vars["speechId"] = message.Id;
        if (!wait) return StepOutcome.Continue;
        try { await message.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }
}
