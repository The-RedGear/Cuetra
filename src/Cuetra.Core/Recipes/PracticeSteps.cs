using Cuetra.Core.Chat;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Recipes;

/// <summary>What a step does in a run set off from simulated chat.</summary>
public enum PracticeRule
{
    /// <summary>Its effect is on this PC (an overlay, a sound, a voice, a scene), so it really happens.</summary>
    ForReal,
    /// <summary>It only reads, thinks or steers the recipe: nothing to report. Runs as a simulation.</summary>
    Quiet,
    /// <summary>It reaches a platform or changes saved data. Runs as a simulation and chat says what it would have done.</summary>
    Note,
    /// <summary>It cannot be simulated safely (your own code), or Cuetra does not know it. Left out, and chat says so.</summary>
    LeftOut,
}

/// <summary>
/// The one place that decides what a run set off from simulated chat may do. Every step of every such run
/// passes here on its way from the runtime, whatever button, recipe or event it came from. A kind that is
/// not listed is left out, so a new step is safe until someone decides otherwise.
/// </summary>
public static class PracticeSteps
{
    /// <summary>Shown and heard here. Starting and ending the stream is not in this list on purpose.</summary>
    static readonly HashSet<string> Here = new(StringComparer.OrdinalIgnoreCase)
    {
        "overlay.alert", "overlay.send", "credits.roll", "notify.show", "chat.header.show", "chat.header.done", "chat.header.clear",
        "sound.play", "sound.stop", "sound.keyword", SoundStep.OldFolder, SoundStep.OldVoiceSound,
        "tts.speak", "tts.read-chat", "tts.stop", "tts.control", "tts.wait",
        // A face or a moving mouth for a moment, like an alert
        "pngtuber.expression", "pngtuber.reset", "pngtuber.next", "pngtuber.talk", "pngtuber.part-show", "pngtuber.move-play", "pngtuber.move-stop", "pngtuber.blink",
        "pngtuber.filter-add",
        // What a canvas shows on stream; nothing is saved
        "canvas.show", "canvas.place", "canvas.text", "canvas.play", "canvas.stop", "canvas.reset",
    };

    static readonly HashSet<string> Silent = new(StringComparer.OrdinalIgnoreCase)
    {
        // Flow and text
        "if", "switch", "case", "group", "while", "repeat", "foreach", "loop.break", "loop.continue", "run", "stop", "wait", "comment", "log",
        "set", "input.get", "variable.append", "variable.default", "variable.increment", "signal.wait", "cooldown.if", "chat.wait",
        "random.daily", "random.integer", "random.pick", "event.fire",
        // The line it would send shows in chat as a simulated one
        "chat.send",
        // Simulated votes are kept apart from real ones, and show on overlays
        "vote.open", "vote.close", "vote.show",
        // Reading what is here
        "global.get", "goals.get", "points.get", "points.check", "points.currency", "points.multiplier", "points.top", "score.get", "score.top",
        "group.if", "group.list", "list.show", "quote.get", "quote.count", "credits.get", "subathon.get", "watchtime.get", "watchtime.if",
        "viewer.stats", "viewer.top", "tts.queue", "tts.voices", "file.read", "file.exists", "rewards.get", "pngtuber.get",
        "pronouns.get", "window.get", "live.get", "summary.get", "vts.get-model",
        // A practice run never opens the microphone: it hears practice words
        "stt.listen", "stt.stop", "stt.captions",
        "command.if", "command.list", "command.group.if", "recipe.if", "recipe.group.if", "queue.if", "queue.count", "state.if",
    };

    /// <summary>Your own code can open a web page or a file by itself, past anything Cuetra can simulate.</summary>
    static readonly string[] Code = ["code.csharp", "code.csharp-method", "code.javascript", "code.python"];

    /// <summary>What a skipped step did not touch, by the start of its kind. A kind that matches none is left out.</summary>
    static readonly (string Start, string Said)[] Safe =
    [
        ("twitch.", "Nothing was sent to Twitch."),
        ("youtube.", "Nothing was sent to YouTube."),
        ("kick.", "Nothing was sent to Kick."),
        ("discord.", "Nothing was sent to Discord."),
        ("lumia.", "Your lights did not change."),
        ("vts.", "Your VTube Studio model did not change."),
        ("ifttt.", "Nothing was sent to IFTTT."),
        ("ai.", "Your AI was not asked."),
        ("web.", "Nothing was sent to the web."),
        ("websocket", "Nothing was sent."),
        ("udp.", "Nothing was sent."),
        ("midi.", "Nothing was sent."),
        ("streamdeck.", "Your Stream Deck did not change."),
        ("keys.", "No keys were pressed."),
        ("code.program", "The program was not started."),
        ("points.", "Your real points did not change."),
        ("goals.", "Your real goals did not change."),
        ("score.", "Your real scores did not change."),
        ("global.", "Your real variables did not change."),
        ("viewer.profile-image", "No platform was asked."),
        ("viewer.", "Your real variables did not change."),
        ("group.", "Your real groups did not change."),
        ("watchtime.", "Real watch time did not change."),
        ("subathon.", "Your real subathon did not change."),
        ("timer.", "Your real timers did not change."),
        ("rewards.", "Your real rewards did not change."),
        ("giveaway.", "Your real giveaway did not change."),
        ("list.", "Your real lists did not change."),
        ("quote.", "Your real quotes did not change."),
        ("credits.", "Your real credits did not change."),
        ("pngtuber.", "Your PNG Tuber's settings did not change."),
        ("widget.", "No widget was turned on or off."),
        ("file.", "No file was written."),
        ("tts.save", "No file was written."),
        ("tts.viewer-voice", "Nobody's voice changed."),
        ("tts.voice-for", "Nobody's voice changed."),
        ("file-tail.", Unchanged), ("file-watcher.", Unchanged), ("process-watcher.", Unchanged), ("voice-control.", Unchanged),
        ("command.", Unchanged), ("recipe.", Unchanged), ("trigger.", Unchanged), ("step.", Unchanged), ("state.", Unchanged),
        ("queue.", Unchanged), ("cooldown.", Unchanged), ("signal.", Unchanged),
        ("obs.stream", OffAir), ("meld.stream", OffAir), ("slobs.stream", OffAir), ("obs.raw", OffAir),
        ("obs.record", OffRecord), ("meld.record", OffRecord), ("slobs.record", OffRecord),
    ];
    const string Unchanged = "Nothing in Cuetra changed.", OffAir = "Simulated chat never starts or stops a stream.", OffRecord = "Simulated chat never starts or stops recording.";

    static readonly string[] Apps = ["obs.", "meld.", "slobs."];

    /// <summary>Is this a step for OBS, Meld or Streamlabs Desktop?</summary>
    public static bool IsApp(string kind) => Apps.Any(a => kind.StartsWith(a, StringComparison.OrdinalIgnoreCase));

    public static PracticeRule For(Step step)
    {
        var kind = step.Kind;
        if (Here.Contains(kind)) return PracticeRule.ForReal;
        if (Silent.Contains(kind) || kind.StartsWith("math.", StringComparison.OrdinalIgnoreCase) || kind.StartsWith("text.", StringComparison.OrdinalIgnoreCase)) return PracticeRule.Quiet;
        if (Code.Contains(kind, StringComparer.OrdinalIgnoreCase)) return PracticeRule.LeftOut;
        if (IsApp(kind)) return HoldsBack(step) ? PracticeRule.Note : PracticeRule.ForReal;
        return Safe.Any(s => Starts(kind, s.Start)) ? PracticeRule.Note : PracticeRule.LeftOut;
    }

    static bool Starts(string kind, string start) => kind.StartsWith(start, StringComparison.OrdinalIgnoreCase);

    /// <summary>Would it put you live, take you off air, or start or stop recording?</summary>
    static bool HoldsBack(Step step) => Streams(step) || step.Kind.EndsWith(".record", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Would it put you live or take you off air? A raw OBS request can do that in more ways than one (an
    /// output, a hotkey, a plugin), so only the ones that plainly cannot are let through.
    /// </summary>
    static bool Streams(Step step)
    {
        if (step.Kind.EndsWith(".stream", StringComparison.OrdinalIgnoreCase)) return true;
        if (!step.Kind.Equals("obs.raw", StringComparison.OrdinalIgnoreCase)) return false;
        var request = step.Arg("request")?.Trim() ?? "";
        if (request.StartsWith("Get", StringComparison.OrdinalIgnoreCase)) return false;
        return request.Contains('%') || new[] { "Stream", "Output", "Hotkey", "Vendor" }.Any(w => request.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Settings that can hold a key, an address with a key in it, or pages of text. Never repeated in chat.</summary>
    static readonly string[] Unsaid = ["url", "headers", "body", "code", "data", "webhook", "token", "key", "password", "arguments"];

    /// <summary>One line for chat: what the step would have done, and what did not happen.</summary>
    internal static string Describe(Step step, RunContext ctx)
    {
        var info = Catalog.Step(step.Kind);
        var said = new List<string>();
        var code = Code.Contains(step.Kind, StringComparer.OrdinalIgnoreCase);
        foreach (var spec in code ? [] : info?.Args ?? [])
        {
            if (said.Count == 3) break;
            if (spec.Kind is ArgKind.Bool || Unsaid.Contains(spec.Name, StringComparer.OrdinalIgnoreCase)) continue;
            var value = Template.Render(step.Arg(spec.Name) ?? spec.Default ?? "", ctx.Lookup, out _).ReplaceLineEndings(" ").Trim();
            if (value.Length == 0) continue;
            said.Add($"{spec.Label}: {(value.Length > 60 ? value[..60] + "..." : value)}");
        }
        var what = info?.Title ?? step.Kind;
        if (said.Count > 0) what += $" ({string.Join(", ", said)})";
        var why = code ? "Your own code does not run from simulated chat, because it could reach outside Cuetra."
            : Safe.FirstOrDefault(s => Starts(step.Kind, s.Start)).Said ?? "It does not run from simulated chat.";
        return $"{ctx.Recipe.Name} would do this for real: {what}. {why}";
    }

    /// <summary>A delete, timeout or ban in the recipe takes the simulated lines it is about out of chat, like the real one would.</summary>
    internal static void Moderate(Step step, RunContext ctx)
    {
        var dot = step.Kind.IndexOf('.');
        if (dot < 0 || step.Kind[..dot].ToLowerInvariant() is not ("twitch" or "youtube" or "kick")) return;
        string Arg(string name, string fallback) => Template.Render(step.Arg(name) ?? fallback, ctx.Lookup, out _).Trim();
        switch (step.Kind[(dot + 1)..].ToLowerInvariant())
        {
            case "delete-message": ctx.Chat.RemoveSimulatedMessage(Arg("message", "%msgId%")); break;
            case "timeout" or "ban": ctx.Chat.RemoveSimulatedFrom(Arg("user", "%userName%")); break;
            case "clear-chat": ctx.Chat.RemoveSimulated(); break;
        }
    }
}

/// <summary>
/// Marks everything that happens inside a run set off from simulated chat. It follows the run through every
/// service it calls, so an event any of them raises meanwhile is marked too, and so are the runs that sets off.
/// </summary>
public sealed class PracticeScope : IDisposable
{
    /// <summary>The most notes one run puts in chat, so a loop cannot fill it.</summary>
    const int MostNotes = 12;
    static readonly AsyncLocal<PracticeScope?> Now = new();

    readonly HashSet<string> _notes = new();
    volatile bool _open = true;

    PracticeScope(CancellationToken token) => Token = token;

    /// <summary>The scope this code runs in, or null. A scope that has ended counts as none: a timer or connection first used inside one keeps its context for good.</summary>
    public static PracticeScope? Current => Now.Value is { _open: true } scope ? scope : null;

    /// <summary>Cancelled when Simulate chat is turned off.</summary>
    public CancellationToken Token { get; }

    /// <summary>Starts a scope for the calling async method and everything it calls.</summary>
    public static PracticeScope Enter(CancellationToken token = default) => Now.Value = new PracticeScope(token);

    /// <summary>For real work that may have been started from inside a scope, like the next run on a queue.</summary>
    public static void Leave() => Now.Value = null;

    public void Dispose() => _open = false;

    /// <summary>False for a note this run already gave, or once it has given enough.</summary>
    internal bool IsNew(string note)
    {
        lock (_notes) return _notes.Count < MostNotes && _notes.Add(note);
    }
}
