using Cuetra.Core.Voice;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Text to speech through the Voice page's queue: Speak, Stop, Control speech, Get voices and Get speech queue.</summary>
internal sealed class SpeechStep(StepInfo info, SpeechQueue? queue, VoiceStore? voices) : IStepHandler
{
    public const int MaxLength = SpeechQueue.MaxLength;
    public static readonly string[] Controls = ["pause", "resume", "pause after this", "skip", "clear waiting"];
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
        new("tts.viewer-voice", "Sound", "Viewer voice", "Give a viewer their own voice for everything of theirs read aloud, take it away, or look it up. For a !voice command: Set, with %input0% as the voice. Sets %viewerVoice% and %viewerVoiceBefore%.", [
            new("action", "Do", ArgKind.Choice, true, Default: ViewerActions[0], Choices: ViewerActions),
            new("viewer", "Viewer", ArgKind.Text, Help: "Their name in chat. Empty is whoever ran it (%userName%)."),
            new("voice", "Voice", ArgKind.Voice, Help: "One of your voices, or random for any voice that is on. Takes %input0%.") { ShownWhen = "action=set" }]),
        new("tts.voice-for", "Sound", "Voice for a while", "Everyone, or one viewer, talks in another voice for a while, then goes back. Great for a channel point reward. Fires Voice for a while started and ended.", [
            new("action", "Do", ArgKind.Choice, true, Default: SwapActions[0], Choices: SwapActions),
            new("who", "Who", ArgKind.Text, Help: "Empty is everyone. %userName% is whoever redeemed it."),
            new("voice", "Voice", ArgKind.Voice, Help: "Any of your voices, or a service voice.") { ShownWhen = "action=start" },
            new("for", "For how long", ArgKind.Text, Default: "5m", Help: "Like 30s, 5m or 1h.") { ShownWhen = "action=start" }]),
        new("tts.stop", "Sound", "Stop speaking", "Stop what is being read aloud and drop everything waiting in the speech queue.", []),
        new("tts.control", "Sound", "Control speech", "Pause or resume the speech queue, pause once the current message ends, skip the current message, or drop what is waiting.", [
            new("action", "Do", ArgKind.Choice, true, Default: "pause", Choices: Controls)]),
        new("tts.voices", "Sound", "Get voices", "Sets %voices% to your voices from Voice > Voices, %windowsVoices% to the voices installed in Windows (comma separated) and %voiceCount%.", []),
        new("tts.queue", "Sound", "Get speech queue", "Sets %speechWaiting% (how many wait), %speechSpeaking% (true or false), %speechPaused%, %speechNow% (the text being said) and %speechVoice%.", []),
    ];

    /// <summary>For CPH.TtsSpeak.</summary>
    internal SpeechQueue? Queue => queue;

    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step) => Kind switch
    {
        "tts.speak" => BuiltInSteps.Need(step, "text"),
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
                switch (action)
                {
                    case "pause": q.Pause(); break;
                    case "resume": q.Resume(); break;
                    case "pause after this": if (!q.PausesAfterCurrent) q.PauseAfterCurrent(); break;
                    case "skip": q.Skip(); break;
                    default: ctx.Vars["speechCleared"] = q.ClearWaiting(); break;
                }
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
        try { ctx.Vars["viewerVoice"] = Need(title).SetViewerVoice(viewer, wanted, $"recipe {ctx.Recipe.Name}")?.Name ?? ""; }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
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
        try { Need(title).UseVoiceForAWhile(who, voice, TimeSpan.FromSeconds(seconds)); }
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
