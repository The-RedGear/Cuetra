namespace Cuetra.Core.Recipes.Steps;

/// <summary>A step kind. Validate runs when recipes load, so mistakes show up before go-live.</summary>
public interface IStepHandler
{
    string Kind { get; }

    /// <summary>One plain sentence for the step gallery, for example "Reply in chat".</summary>
    string Summary { get; }

    IEnumerable<string> Validate(Step step);

    Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx);
}

public sealed class StepRegistry
{
    readonly Dictionary<string, IStepHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);

    public static StepRegistry CreateDefault(ObsControl? obs = null, ObsControl? meld = null, ObsControl? streamlabs = null, SoundControl? sound = null, Voice.SpeechQueue? speech = null, TwitchControl? twitch = null, PlatformControl? youtube = null, PlatformControl? kick = null, Ai.AiReplies? ai = null, Viewers.ViewerGroups? groups = null, Tools.ShowTools? tools = null, Tools.ShowKit? kit = null, Events.EventBus? bus = null, SubathonControl? subathon = null, Viewers.WatchTimeService? watch = null, Tools.DiscordWebhooks? discord = null, KeyboardControl? keys = null, NotifyControl? notify = null, Storage.UserDataPaths? paths = null, Hosting.ShowSwitches? switches = null, Rewards.RewardService? rewards = null, Tools.QuoteBook? quotes = null, Tools.CreditsService? credits = null, AlertOverlay? overlay = null, Voice.VoiceStore? voices = null, Tools.FileWatchService? files = null, Tools.ProcessWatchService? processes = null, Viewers.ViewerHistory? history = null, Tools.CustomWebSockets? sockets = null, Tools.MidiService? midi = null, Tools.VoiceControl? voiceControl = null, Viewers.TwitchSubCounter? subCounter = null, Goals.GoalService? goals = null, Chat.ChatHeader? header = null, PngTuber.PngTuberAvatars? pngTuber = null, Overlays.CanvasStore? canvases = null, Modes.StreamModeService? modes = null)
    {
        var r = new StepRegistry();
        foreach (var h in BuiltInSteps.All()) r.Register(h);
        foreach (var info in ObsStep.MeldDefinitions) r.Register(new ObsStep(info, meld));
        foreach (var info in ObsStep.Definitions) r.Register(new ObsStep(info, info.Kind.StartsWith("slobs.") ? streamlabs : obs));
        r.Register(new AudioLevelStep(null));
        r.Register(new AudioLevelStep(null, Hosting.AudioLevels.GetStep));
        r.Register(new ActiveWindowStep(null));
        r.Register(new LiveStatsStep(null));
        r.Register(new StreamSummaryStep(null));
        r.Register(new PronounsStep(null));
        foreach (var info in LightsAndAppsStep.Definitions) r.Register(new LightsAndAppsStep(null, info.Kind));
        foreach (var info in VTubeStudioStep.Definitions) r.Register(new VTubeStudioStep(null, info.Kind));
        r.Register(new SpeechToTextStep(null, Voice.SpeechToText.ListenStep));
        r.Register(new SpeechToTextStep(null, Voice.SpeechToText.StopStep));
        r.Register(new SpeechToTextStep(null, Voice.SpeechToText.CaptionsStep));   // ShowHost registers it again with the live levels
        foreach (var info in SoundStep.Definitions) r.Register(new SoundStep(info, sound, speech, voices));
        var play = (SoundStep)r.Find("sound.play")!;
        r.Register(new OldSoundStep(SoundStep.OldFolder, play));
        r.Register(new OldSoundStep(SoundStep.OldVoiceSound, play));
        foreach (var info in SpeechStep.Definitions) r.Register(new SpeechStep(info, speech, voices, paths));
        foreach (var h in UtilitySteps.All) r.Register(h);
        foreach (var info in TwitchStep.Definitions) r.Register(new TwitchStep(info, twitch));
        foreach (var info in TwitchGuestStarSteps.Definitions) r.Register(new TwitchStep(info, twitch));
        foreach (var info in TwitchPowerUpSteps.Definitions) r.Register(new TwitchStep(info, twitch));
        foreach (var h in AdSteps.All(twitch)) r.Register(h);
        foreach (var info in SubCounterStep.Definitions) r.Register(new SubCounterStep(info, subCounter));
        foreach (var info in PlatformSteps.YouTube) r.Register(new TwitchStep(info, youtube));
        foreach (var info in YouTubeSteps.Definitions) r.Register(new TwitchStep(info, youtube));
        foreach (var info in PlatformSteps.Kick) r.Register(new TwitchStep(info, kick));
        foreach (var info in KickStep.Definitions) r.Register(new KickStep(info, kick));
        r.Register(new Scripting.PythonStep());
        var csharp = new Scripting.CSharpStep();
        r.Register(csharp);
        r.Register(new Scripting.CSharpMethodStep(csharp));
        r.Register(new Scripting.JavaScriptStep());
        r.Register(new Scripting.ProgramStep());
        r.Register(new AiReplyStep(ai, speech, history, watch, groups));
        foreach (var h in AiSteps.All(ai)) r.Register(h);
        r.Register(new AiCommandStep(ai, history, watch, groups));
        foreach (var h in GroupSteps.All(groups)) r.Register(h);
        foreach (var h in ToolSteps.All(tools)) r.Register(h);
        foreach (var h in KitSteps.All(kit, tools, sound, bus, speech)) r.Register(h);
        foreach (var h in SubathonSteps.All(subathon)) r.Register(h);
        foreach (var h in GoalSteps.All(goals)) r.Register(h);
        foreach (var h in ChatHeaderSteps.All(header)) r.Register(h);
        foreach (var h in WatchTimeSteps.All(watch)) r.Register(h);
        foreach (var h in ViewerStatsSteps.All(history, watch, groups)) r.Register(h);
        r.Register(new ProfileImageStep(twitch, youtube, kick));
        foreach (var h in PointsSteps.All(groups, watch)) r.Register(h);
        r.Register(new CustomEventStep(bus));
        r.Register(new WebSocketBroadcastStep());
        r.Register(new DiscordStep(discord));
        r.Register(new KeyboardStep(keys));
        r.Register(new NotifyStep(notify));
        r.Register(new FetchStep());
        r.Register(new FileReadStep(paths));
        r.Register(new FileWriteStep(paths));
        r.Register(new FileExistsStep(paths));
        foreach (var h in SwitchSteps.All(switches)) r.Register(h);
        foreach (var info in CoreStep.Definitions) r.Register(new CoreStep(info, switches));
        foreach (var info in QuoteStep.Definitions) r.Register(new QuoteStep(info, quotes));
        foreach (var info in CreditsStep.Definitions) r.Register(new CreditsStep(info, credits, overlay));
        foreach (var info in PngTuberSteps.Definitions) r.Register(new PngTuberSteps(info, pngTuber, voices));
        foreach (var info in CanvasSteps.Definitions) r.Register(new CanvasSteps(info, canvases));
        foreach (var h in RewardSteps.All(rewards, modes)) r.Register(h);
        foreach (var info in WatcherStep.Definitions) r.Register(new WatcherStep(info, files));
        r.Register(new ProcessWatcherStep(processes));
        foreach (var info in CustomWebSocketSteps.Definitions) r.Register(new CustomWebSocketSteps(info, sockets));
        foreach (var info in MidiSteps.Definitions) r.Register(new MidiSteps(info, midi));
        foreach (var info in StreamDeckSteps.Definitions) r.Register(new StreamDeckSteps(info));
        foreach (var info in VoiceControlSteps.Definitions) r.Register(new VoiceControlSteps(info, voiceControl));
        return r;
    }

    public void Register(IStepHandler handler) => _handlers[handler.Kind] = handler;

    public IStepHandler? Find(string kind) => _handlers.TryGetValue(kind, out var h) ? h : null;

    public IReadOnlyCollection<IStepHandler> All => _handlers.Values.OrderBy(h => h.Kind).ToArray();

    /// <summary>The one kind that is a typo away (two letters off, one in a short name). Null when none is, or when two are equally close.</summary>
    public string? ClosestKind(string kind)
    {
        var typed = kind.Trim().ToLowerInvariant();
        var near = _handlers.Values.Where(h => h is not OldSoundStep)
            .Select(h => (h.Kind, Off: Typos(typed, h.Kind.ToLowerInvariant())))
            .Where(x => x.Off <= (x.Kind.Length <= 5 ? 1 : 2))
            .OrderBy(x => x.Off).Take(2).ToList();
        return near.Count == 0 || (near.Count == 2 && near[0].Off == near[1].Off) ? null : near[0].Kind;
    }

    /// <summary>How many letters to add, drop, change or swap with their neighbor to turn one word into the other.</summary>
    static int Typos(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>Walks a step tree and returns human-readable problems. Empty means valid.</summary>
    public IReadOnlyList<string> Validate(IEnumerable<Step> steps, string path = "steps")
    {
        var problems = new List<string>();
        var i = 0;
        foreach (var step in steps)
        {
            var here = $"{path}[{i++}]";
            if (string.IsNullOrWhiteSpace(step.Kind))
            {
                problems.Add($"{here}: step has no kind.");
                continue;
            }
            var h = Find(step.Kind);
            if (h is null)
            {
                problems.Add($"{here}: unknown step kind '{step.Kind}'.{(ClosestKind(step.Kind) is { } close ? $" Did you mean '{close}'?" : "")}");
                continue;
            }
            problems.AddRange(h.Validate(step).Select(p => $"{here} ({step.Kind}): {p}"));
            if (step.Then is { } t) problems.AddRange(Validate(t, here + ".then"));
            if (step.Else is { } e) problems.AddRange(Validate(e, here + ".else"));
            if (step.Steps is { } s) problems.AddRange(Validate(s, here + ".steps"));
        }
        return problems;
    }
}
