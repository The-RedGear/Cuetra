namespace Cuetra.Core.Recipes.Steps;

public sealed class ObsControl
{
    public volatile Func<string, Dictionary<string,string>, CancellationToken, Task>? Execute;
}

internal sealed class ObsStep(StepInfo info, ObsControl? control) : IStepHandler
{
    /// <summary>Every app step can name which connection runs it. Empty means the default connection.</summary>
    internal static readonly ArgSpec Connection = new("connection", "Connection", ArgKind.Text, false,
        Help: "The connection's name from its Connections page. Leave empty to use the default connection.");
    static StepInfo[] WithConnection(params StepInfo[] steps) => steps.Select(s => s with { Args = [.. s.Args, Connection] }).ToArray();
    public static readonly StepInfo[] MeldDefinitions = WithConnection(
        new("meld.record", "Meld Studio", "Toggle recording", "Start or stop recording in Meld Studio.", []),
        new("meld.stream", "Meld Studio", "Toggle streaming", "Go live or end your stream in Meld Studio.", []),
        new("meld.scene", "Meld Studio", "Switch scene", "Show a scene in Meld Studio, by its exact name.", [Name("scene")]),
        new("meld.layer", "Meld Studio", "Layer visibility", "Show or hide a layer in a Meld Studio scene.", [Name("scene"), Name("layer"), Action("show","hide","toggle")]),
        new("meld.mute", "Meld Studio", "Mute audio track", "Change an audio track's mute state in Meld Studio.", [Name("track"), Action("mute","unmute","toggle")]),
        new("meld.get-scene", "Meld Studio", "Get current scene", "Sets %currentScene% to the scene Meld Studio is showing.", []),
        new("meld.status", "Meld Studio", "Get status", "Sets %meldStudio.isConnected%, %meldStudio.isRecording% and %meldStudio.isStreaming%. If Meld is not connected, the step says so and stops.", []),
        new("meld.clip", "Meld Studio", "Record clip", "Saves a clip in Meld Studio. Leave Seconds empty for the longest clip Meld can save.", [new("seconds", "Seconds", ArgKind.Number, false, "0 to 90. Empty, or 0, saves the longest clip Meld can.")]),
        new("meld.screenshot", "Meld Studio", "Take screenshot", "Takes a screenshot in Meld Studio.", []),
        new("meld.screenshot-vertical", "Meld Studio", "Take vertical screenshot", "Takes a vertical screenshot in Meld Studio.", []),
        new("meld.effect", "Meld Studio", "Effect on or off", "Turn an effect on a layer on or off.", [Name("scene"), Name("layer"), Name("effect"), Action("enable","disable","toggle")]),
        new("meld.browser-url", "Meld Studio", "Set browser layer URL", "Point a browser layer at another web address.", [Name("scene"), Name("layer"), Named("url", "URL", "The full address, starting with http:// or https://.")]),
        new("meld.media", "Meld Studio", "Set media layer source", "Point a media layer at another file.", [Name("scene"), Name("layer"), Named("source", "File", "A file path, or a file:// address.")]),
        new("meld.layer-mute", "Meld Studio", "Mute layer audio", "Mute, unmute or toggle the audio of one layer, even when a mixer track has the same name.", [Name("scene"), Name("layer"), Action("mute","unmute","toggle")])
    );
    static ArgSpec Name(string key) => new(key, char.ToUpperInvariant(key[0]) + key[1..], ArgKind.Text, true);
    static ArgSpec Named(string key, string label, string help, bool required = true) => new(key, label, ArgKind.Text, required, help);
    static readonly ArgSpec SceneOrGroup = Named("scene", "Scene or group", "A scene's name, or a group's name to work inside the group.");
    // OBS keeps filters on sources and on scenes. Filter on picks which, so the list shows only that kind.
    static readonly ArgSpec FilterOn = new("on", "Filter on", ArgKind.Choice, false, "A source's filters, or a whole scene's.", "source", ["source", "scene"]) { Segmented = true };
    static readonly ArgSpec FilterSource = new("source", "Source", ArgKind.Text) { ShownWhen = "on=source" };
    static readonly ArgSpec FilterScene = new("scene", "Scene", ArgKind.Text) { ShownWhen = "on=scene" };
    internal static bool PicksFilterOn(string kind) => kind is "obs.filter" or "obs.random-filter" or "obs.filters-off";
    static ArgSpec Action(params string[] choices) => new("action", "Action", ArgKind.Choice, true, Choices: choices);
    public static readonly StepInfo[] Definitions = WithConnection(
        new("slobs.mute", "Streamlabs Desktop", "Mute audio source", "Mute a named source in the current scene.", [Name("input")]),
        new("slobs.unmute", "Streamlabs Desktop", "Unmute audio source", "Unmute a named source in the current scene.", [Name("input")]),
        new("slobs.scene", "Streamlabs Desktop", "Switch scene", "Make a scene active in Streamlabs Desktop, by its exact name.", [Name("scene")]),
        new("slobs.source", "Streamlabs Desktop", "Source visibility", "Show or hide a source in a Streamlabs Desktop scene.", [Name("scene"), Name("source"), Action("show","hide","toggle")]),
        new("slobs.record", "Streamlabs Desktop", "Control recording", "Start or stop recording in Streamlabs Desktop.", [Action("start","stop","toggle")]),
        new("slobs.stream", "Streamlabs Desktop", "Control streaming", "This can put you live or end your stream in Streamlabs Desktop.", [Action("start","stop","toggle")]),
        new("slobs.get-scene", "Streamlabs Desktop", "Get current scene", "Sets %sdScene% to the scene that is live in Streamlabs Desktop.", []),
        new("slobs.filter", "Streamlabs Desktop", "Control source filter", "Turn a filter on a source on or off.", [Name("scene"), Name("source"), Name("filter"), Action("enable","disable","toggle")]),
        new("slobs.scene-filter", "Streamlabs Desktop", "Control scene filter", "Turn a filter on a scene on or off.", [Name("scene"), Name("filter"), Action("enable","disable","toggle")]),
        new("slobs.random-filter", "Streamlabs Desktop", "Control a random filter", "Turn on, off or toggle one filter picked at random on a source, or on the scene when Source is empty. Sets %sdFilter%.", [Name("scene"), Named("source", "Source", "Empty: pick a filter on the scene itself.", required: false), Action("enable","disable","toggle")]),
        new("slobs.filters-off", "Streamlabs Desktop", "Hide source's filters", "Turn off every filter on a source.", [Name("scene"), Name("source")]),
        new("slobs.hide-group", "Streamlabs Desktop", "Hide group's sources", "Hide every source inside a group in a scene.", [Name("scene"), Name("group")]),
        new("slobs.random-source", "Streamlabs Desktop", "Show a random group source", "Show one source picked at random in a group and hide the rest. Sets %sdSource%.", [Name("scene"), Name("group")]),
        new("slobs.flip", "Streamlabs Desktop", "Flip source", "Mirror a source sideways, upside down, or both. Running it again flips it back.", [Name("scene"), Name("source"), Action("horizontal","vertical","both")]),
        new("slobs.rotate", "Streamlabs Desktop", "Rotate source", "Turn a source to an angle, or by an amount from where it is now.", [Name("scene"), Name("source"), new("degrees", "Degrees", ArgKind.Number, true, "-360 to 360. 90 is a quarter turn clockwise. Minus turns the other way."), new("additive", "Add to the current angle", ArgKind.Bool, Default: "false", Help: "On: turn by this many degrees from where it is now. Off: face this angle, 0 is upright.")]),
        new("slobs.browser-url", "Streamlabs Desktop", "Set browser source URL", "Point a Browser source at another web address.", [Name("scene"), Name("source"), Named("url", "URL", "The full address, starting with http:// or https://.")]),
        new("slobs.text", "Streamlabs Desktop", "Set text", "Changes what a Text (GDI+) source shows, like %scoreTop% or a timer's %timerDisplay%.", [Name("scene"), Name("source"), new("text", "Text", ArgKind.LongText, Help: "Empty clears the source.")]),
        new("obs.scene", "OBS Studio", "Switch scene", "Change the program scene.", [Name("scene")]),
        new("obs.source", "OBS Studio", "Source visibility", "Show or hide a source in a scene.", [Name("scene"), Name("source"), Action("show","hide","toggle")]),
        new("obs.mute", "OBS Studio", "Mute input", "Change an audio input's mute state.", [Name("input"), Action("mute","unmute","toggle")]),
        new("obs.filter", "OBS Studio", "Control filter", "Turn a filter on a source or a scene on or off.", [FilterOn, FilterSource, FilterScene, Name("filter"), Action("enable","disable","toggle")]),
        new("obs.text", "OBS Studio", "Set text", "Changes what a Text (GDI+) or Text (FreeType 2) source shows, like %scoreTop% or a timer's %timerDisplay%.", [Name("source"), new("text", "Text", ArgKind.LongText, Help: "Empty clears the source.")]),
        new("obs.record", "OBS Studio", "Control recording", "Start or stop recording.", [Action("start","stop","toggle")]),
        new("obs.stream", "OBS Studio", "Control streaming", "This can put you live or end your stream.", [Action("start","stop","toggle")]),
        // Transitions and Studio Mode
        new("obs.transition", "OBS Studio", "Set transition", "Picks the transition OBS uses for the next scene switch, like Fade or a Stinger, and how long it takes.",
            [Named("transition", "Transition", "Its name in OBS."), new("duration", "Length (ms)", ArgKind.Number, false, "Empty keeps the length set in OBS. Stingers keep their own.") { Min = 50, Max = 20000 }]),
        new("obs.studio-mode", "OBS Studio", "Studio Mode", "Turns Studio Mode on or off. Sets %obsStudioMode%.", [Action("on","off","toggle")]),
        new("obs.preview-scene", "OBS Studio", "Set preview scene", "In Studio Mode, puts a scene in the preview without going live with it. Transition now sends it live.", [Name("scene")]),
        new("obs.transition-now", "OBS Studio", "Transition now", "In Studio Mode, sends the preview scene live with the current transition, like the Transition button.", []),
        // Recording, replay buffer and screenshots
        new("obs.replay", "OBS Studio", "Replay buffer", "Start, stop or save the replay buffer. Save keeps the last moments as a file.", [Action("start","stop","toggle","save")]),
        new("obs.chapter", "OBS Studio", "Add recording chapter", "Mark a chapter in the recording (OBS 30.2 or newer, Hybrid MP4).", [Named("chapter", "Chapter name", "Optional. OBS numbers it when empty.", required: false)]),
        new("obs.screenshot", "OBS Studio", "Take screenshot", "Save a picture of a scene or source. Sets %obsScreenshot%.",
            [Named("file", "File", "Full path on the PC OBS runs on, like C:\\Clips\\%eventId%.png. The folder must exist. Ends in .png or .jpg."), Named("source", "Scene or source", "Empty takes the scene that is live.", required: false)]),
        // Reading OBS
        new("obs.get-scene", "OBS Studio", "Get current scene", "Sets %obsScene% to the scene that is live and %obsPreviewScene% in Studio Mode.", []),
        new("obs.status", "OBS Studio", "Get status", "Sets %obsStreaming%, %obsRecording%, %obsRecordingPaused% (true or false), %obsStreamTime% and %obsRecordTime%.", []),
        new("obs.item-properties", "OBS Studio", "Get source position", "Sets %obsVisible%, %obsX%, %obsY%, %obsRotation%, %obsScaleX%, %obsScaleY%, %obsWidth% and %obsHeight% for a source in a scene.", [SceneOrGroup, Name("source")]),
        new("obs.raw", "OBS Studio", "Send raw request", "Send any OBS WebSocket request. Sets %obsResponse% to OBS's answer as JSON.",
            [Named("request", "Request type", "Like GetVersion or SetCurrentSceneTransition. See OBS WebSocket's protocol list."), new("data", "Request data", ArgKind.LongText, false, "JSON, like {\"transitionName\": \"Fade\"}. Empty sends none.")]),
        // Sources
        new("obs.hide-all", "OBS Studio", "Hide every source", "Hide every source in a scene or group.", [SceneOrGroup]),
        new("obs.random-source", "OBS Studio", "Show a random source", "Show one source picked at random in a scene or group and hide the rest. Sets %obsSource%.", [SceneOrGroup]),
        new("obs.flip", "OBS Studio", "Flip source", "Mirror a source sideways or upside down. Running it again flips it back.", [SceneOrGroup, Name("source"), Action("horizontal","vertical")]),
        new("obs.rotate", "OBS Studio", "Rotate source", "Turn a source to an angle.", [SceneOrGroup, Name("source"), new("degrees", "Degrees", ArgKind.Number, true, "0 to 360. 90 is a quarter turn clockwise.")]),
        new("obs.browser-url", "OBS Studio", "Set browser source URL", "Point a Browser source at another web address.", [Name("source"), Named("url", "URL", "The full address, starting with http:// or https://.")]),
        new("obs.image", "OBS Studio", "Set image file", "Change the picture an Image source shows.", [Name("source"), Named("file", "File", "Full path on the PC OBS runs on.")]),
        new("obs.color", "OBS Studio", "Set color source color", "Change the color of a Color source.", [Name("source"), Named("color", "Color", "Like #FF6A3D, or #80FF6A3D with see-through first.")]),
        new("obs.media-file", "OBS Studio", "Set media file", "Change the video or sound file a Media source plays.", [Name("source"), Named("file", "File", "Full path on the PC OBS runs on.")]),
        new("obs.media", "OBS Studio", "Control media", "Play, pause, stop or restart a Media source, or go to the next or previous item in a playlist.", [Name("source"), Action("play","pause","stop","restart","next","previous")]),
        new("obs.volume", "OBS Studio", "Set input volume", "Set an audio input's volume, like OBS's mixer.", [Name("input"), new("volume", "Volume (dB)", ArgKind.Number, true, "-100 to 26. 0 is full volume, -100 is silent.")]),
        new("obs.monitor", "OBS Studio", "Audio monitoring", "Choose who hears an audio input: only your stream (off), only you (monitor only), or both.", [Name("input"), Action("off", "monitor only", "monitor and output")]),
        new("obs.audio-track", "OBS Studio", "Audio track on or off", "Choose whether a source's sound goes to one of OBS's six audio tracks.", [Name("input"), new("track", "Track", ArgKind.Choice, true, null, "1", ["1","2","3","4","5","6"]), Action("on","off")]),
        // Filters
        new("obs.random-filter", "OBS Studio", "Control a random filter", "Turn on, off or toggle one filter picked at random on a source or scene. Sets %obsFilter%.", [FilterOn, FilterSource, FilterScene, Action("enable","disable","toggle")]),
        new("obs.filters-off", "OBS Studio", "Turn off every filter", "Turn off every filter on a source or scene.", [FilterOn, FilterSource, FilterScene])
    );
    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step)
    {
        var need = info.Args.Where(a => a.Required).Select(a => a.Name).ToList();
        if (PicksFilterOn(Kind)) need.Add(OnScene(step.Arg("on")) ? "scene" : "source");
        return BuiltInSteps.Need(step, need.ToArray());
    }

    static bool OnScene(string? on) => string.Equals(on?.Trim(), "scene", StringComparison.OrdinalIgnoreCase);
    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var args = new Dictionary<string, string>();
        foreach (var spec in info.Args)
            if (spec.Required) args[spec.Name] = ctx.RequireArg(step, spec.Name);
            else if (ctx.OptionalArg(step, spec.Name) is { Length: > 0 } value) args[spec.Name] = value.Trim();
        foreach (var spec in info.Args)
            if (spec.Choices is {} choices && args.ContainsKey(spec.Name) && !choices.Contains(args[spec.Name]))
                throw new StepException($"{Kind}: choose {string.Join(", ", choices)}.");
        if (PicksFilterOn(Kind))
        {
            // OBS takes a scene's name where it takes a source's, so the picked one is sent as the source.
            var scene = OnScene(args.GetValueOrDefault("on"));
            if (args.GetValueOrDefault(scene ? "scene" : "source") is not { Length: > 0 } name)
                throw new StepException($"{info.Title}: pick the {(scene ? "scene" : "source")} whose filters to change.");
            args.Remove("on");
            args.Remove("scene");
            args["source"] = name;
        }
        if (ctx.Simulated)
        {
            // A step that stays simulated sends no command. Say what would have happened.
            var detail = string.Join(", ", args.Where(a => a.Key != "connection").Select(a => $"{a.Key} {a.Value}"));
            var app = Kind.StartsWith("meld.", StringComparison.Ordinal) ? "meld" : Kind.StartsWith("slobs.", StringComparison.Ordinal) ? "slobs" : "obs";
            ctx.Activity.Info(app, detail.Length == 0 ? $"[simulated] would {info.Title}" : $"[simulated] would {info.Title}: {detail}", ctx.RunId, simulated: true);
            return StepOutcome.Continue;
        }
        var execute = control?.Execute ?? throw new StepException(Kind.StartsWith("meld.", StringComparison.Ordinal) ? "Connect Meld Studio before running this step." : Kind.StartsWith("slobs.") ? "Connect Streamlabs Desktop before running this step." : "Connect OBS Studio before running this step.");
        await execute(Kind, args, ctx.CancellationToken);
        // Steps that read from the app hand their answers back in args as "var:name".
        foreach (var (key, value) in args.Where(a => a.Key.StartsWith("var:", StringComparison.Ordinal)).ToList()) ctx.Vars[key[4..]] = value;
        return StepOutcome.Continue;
    }
}
