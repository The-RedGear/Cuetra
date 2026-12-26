using Cuetra.Core.Voice;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Text to speech through the Voice page's queue: Speak, Stop, Control speech, Get voices and Get speech queue.</summary>
internal sealed class SpeechStep(StepInfo info, SpeechQueue? queue, VoiceStore? voices) : IStepHandler
{
    public const int MaxLength = SpeechQueue.MaxLength;
    public static readonly string[] Controls = ["pause", "resume", "pause after this", "skip", "clear waiting"];
    public static readonly string[] Priorities = ["wait in line", "go next", "interrupt now"];
    public const string StreamOutput = SpeechFrom.StreamOutput, PreviewOutput = SpeechFrom.PreviewOutput;

    public static readonly StepInfo[] Definitions =
    [
        new("tts.speak", "Sound", "Speak text", "Read text aloud in the speech queue on the Voice page, like a viewer's message or %user% just followed. Messages wait their turn, so two never talk over each other. [Voice name] tags in the text switch voices. Links are read as \"link\". Sets %speechId%, and %speechSkipped% to true when it was not queued.", [
            new("text", "Text", ArgKind.LongText, true, $"Up to {MaxLength} characters. [Plankton] Hi! switches to your Plankton voice."),
            new("voice", "Voice", ArgKind.Voice, false, "One of your voices, or any service's voice for just this line. Empty uses your default voice. Takes a %variable% with a voice's name."),
            new("rate", "Speed change", ArgKind.Number, Default: "0", Help: "Added to the voice's own speed. 0 keeps it.") { Min = -10, Max = 10 },
            new("pitch", "Pitch change", ArgKind.Number, Default: "0", Help: "Added to the voice's own pitch. Some online voices have no pitch.") { Min = -10, Max = 10 },
            new("volume", "Volume (%)", ArgKind.Number, Default: "100", Help: "Of the voice's own volume.") { Min = 0, Max = 100 },
            new("playOn", "Plays on", ArgKind.AudioDevice, Default: StreamOutput, Help: "Your stream output from Voice > Output, your preview output (headphones), or a device."),
            new("priority", "When", ArgKind.Choice, Default: Priorities[0], Choices: Priorities),
            new("who", "Read as viewer", ArgKind.Text, Help: "Shows in the queue and captions. Empty uses %user%."),
            new("filter", "Use the spam filter", ArgKind.Bool, Default: "true", Help: "Rules set to Voice or Both check this text."),
            new("maxWaiting", "Skip when this many wait", ArgKind.Number, Help: "Not queued when the queue already has this many waiting. Empty always queues.") { Min = 1, SliderTo = 20 },
            new("wait", "Wait until said", ArgKind.Bool, Default: "false")]),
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
        "tts.control" => BuiltInSteps.Need(step, "action"),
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

        var text = Readable(ctx.RequireArg(step, "text"));
        if (text.Length == 0) throw new StepException("Speak text: there is nothing to say. Check the text and the variables it uses.");
        if (text.Length > MaxLength) throw new StepException($"Speak text: {text.Length} characters is too long to read aloud; the most is {MaxLength}.");
        bool Flag(string key, bool def) => ctx.OptionalArg(step, key) is { Length: > 0 } raw
            ? bool.TryParse(raw.Trim(), out var b) ? b : throw new StepException($"Speak text: {key} should be true or false, not \"{raw}\".")
            : def;
        int Number(string key, int def, int min, int max, string what)
        {
            var raw = ctx.OptionalArg(step, key);
            if (string.IsNullOrWhiteSpace(raw)) return def;
            return int.TryParse(raw.Trim(), out var n) && n >= min && n <= max ? n : throw new StepException($"Speak text: {what} goes from {min} to {max}, not \"{raw}\".");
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
            var other => throw new StepException($"Speak text: When should be one of {string.Join(", ", Priorities)}, not \"{other}\"."),
        };
        var playOn = ctx.OptionalArg(step, "playOn")?.Trim();
        var device = string.IsNullOrEmpty(playOn) || playOn.Equals(StreamOutput, StringComparison.OrdinalIgnoreCase) ? null
            : playOn.Equals(PreviewOutput, StringComparison.OrdinalIgnoreCase) ? SpeechFrom.PreviewDevice : playOn;
        var maxRaw = ctx.OptionalArg(step, "maxWaiting")?.Trim();
        int? maxWaiting = string.IsNullOrEmpty(maxRaw) ? null
            : int.TryParse(maxRaw, out var mw) && mw >= 1 ? mw : throw new StepException($"Speak text: Skip when this many wait needs a whole number from 1, not \"{maxRaw}\".");
        string? Var(string key) => ctx.Vars.TryGetValue(key, out var v) && v is not null && v.ToString() is { Length: > 0 } s ? s : null;
        var who = ctx.OptionalArg(step, "who")?.Trim() is { Length: > 0 } named ? named : Var("user") ?? Var("userName");
        ctx.Vars["spokenText"] = text;
        ctx.Vars["speechSkipped"] = false;
        if (ctx.Simulated) return StepOutcome.Continue;
        var queueNow = Need("Speak text");
        if (maxWaiting is { } most && queueNow.Waiting >= most)
        {
            ctx.Vars["speechSkipped"] = true;
            ctx.Activity.Info("voice", $"Speak text in {ctx.Recipe.Name}: not queued, {queueNow.Waiting} already waiting (the step skips at {most}).", ctx.RunId);
            return StepOutcome.Continue;
        }
        if (device is not null && device != SpeechFrom.PreviewDevice && queueNow.Output is { } output && output.Devices() is { Count: > 0 } devices
            && !devices.Contains(device, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Speak text: there is no sound device called {device}. Pick one in Plays on, or plug it in.");
        SpeechMessage message;
        try
        {
            message = queueNow.Speak(new SpeechAsk(text, string.IsNullOrEmpty(voice) ? null : voice,
                who, Var("platform"), $"Speak step in {ctx.Recipe.Name}", rate, volume, pitch, device, priority, filter, SpeechFrom.Recipe));
        }
        catch (InvalidOperationException ex) { throw new StepException($"Speak text: {ex.Message}"); }
        ctx.Vars["speechId"] = message.Id;
        if (!wait) return StepOutcome.Continue;
        try { await message.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"Speak text: {ex.Message}"); }
        return StepOutcome.Continue;
    }
}
