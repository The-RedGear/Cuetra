using Cuetra.Core.Overlays;
using Cuetra.Core.Viewers;
using Cuetra.Core.Goals;
using Cuetra.Core.Icons;
using Cuetra.Core.Variables;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Hosting;

/// <summary>
/// The composition root every surface shares (desktop app, headless runner, tests). It owns the
/// services and wires the spine: event in, recipe runtime, effects out, all traced in Activity.
/// Platform adapters live in their own projects and plug in through ChatHub.
/// </summary>
public sealed class ShowHost : IAsyncDisposable
{
    readonly IDisposable _runtimeSubscription;
    readonly IDisposable _historySubscription;

    /// <param name="ownPorts">
    /// Take any free ports instead of the usual ones (18764 for browser sources, 18765 for webhooks). Tests and UI
    /// audits do, so they never hold the ports while the streamer's own Cuetra restarts. Tests (no log files) always do.
    /// </param>
    public ShowHost(UserDataPaths paths, TimeProvider? time = null, bool writeLogFiles = true, Tools.IMidiBackend? midi = null, bool ownPorts = false)
    {
        var usualPorts = writeLogFiles && !ownPorts;
        Paths = paths.EnsureCreated();
        Time = time ?? TimeProvider.System;
        Activity = new ActivityLog(writeLogFiles ? Paths.Logs : null);
        // Waits a few seconds for the port, which the last Cuetra may still hold while it closes.
        Overlay = usualPorts ? new AlertOverlay(AlertOverlay.UsualPort, TimeSpan.FromSeconds(6)) : new AlertOverlay(0);
        if (Overlay.FellBackFrom is { } wanted)
            Activity.Warn("overlay", $"Port {wanted} is in use, so browser sources are on port {Overlay.Port} for now. Cuetra points the ones in OBS at it when OBS connects; links copied elsewhere need the new port. Close whatever uses port {wanted} (another Cuetra?) and restart Cuetra.");
        BackupRestore.Finish(Paths, Activity);   // before anything reads the show
        Bus = new EventBus(Activity);
        Points = new PointsLedger(Paths.Currencies, Activity);   // refuses a second Cuetra on this show, before that one touches chat logs
        ChatLogs = new ChatHistoryStore(Paths.Chat, Path.Combine(Paths.Services, "chat-history.json"), Activity, time);
        Chat = new ChatHub(Bus, Activity, store: ChatLogs);
        ChatLogs.Start(runLoop: time is null);
        Secrets = new SecretStore(Paths.Secrets);
        Replies = new Ai.AiReplies(Paths, Secrets);
        foreach (var (warn, text) in Replies.MoveOldKeys()) { if (warn) Activity.Warn("ai", text); else Activity.Info("ai", text); }
        Discord = new Tools.DiscordWebhooks(Paths, Secrets, Activity);
        Webhooks = new Tools.WebhookInbox(Paths, Secrets, Bus, Activity, time);
        // Tests (no log files) take any free port, so many hosts can run at once.
        WebhookServer = new global::Cuetra.Core.Tools.WebhookServer(Webhooks, Activity, usualPorts ? global::Cuetra.Core.Tools.WebhookServer.DefaultPort : 0);
        Tunnel = new global::Cuetra.Core.Tools.WebhookTunnel(Webhooks, Activity);
        if (writeLogFiles && Webhooks.StartTunnel) Tunnel.Start(WebhookServer.Port);
        Groups = new ViewerGroups(Paths.Groups, Activity);
        Groups.Renamed += (from, to) => RenameUses(NamedThing.ViewerGroup, from, to);
        Tools = new Tools.ShowTools(Paths.Services, Points, Activity);
        Quotes = new Tools.QuoteBook(Paths.Services, Activity);
        Credits = new Tools.CreditsService(Paths.Services, Bus, Activity, time);
        // Listens before the recipes do, so a recipe a sub sets off reads the count with that sub in it.
        SubCounter = new TwitchSubCounter(Paths.Services, Bus, Activity);
        Files = new Tools.FileWatchService(Paths.Services, Bus, Activity);
        Processes = new Tools.ProcessWatchService(Paths.Services, Bus, Activity);
        Sockets = new Tools.CustomWebSockets(Paths.Connections, Bus, Activity);
        Midi = new Tools.MidiService(Paths.Connections, Bus, Activity, midi);
        VoiceControl = new Tools.VoiceControl(Paths.Services, Bus, Activity) { MicSource = () => PngTubers?.Mic };
        CreditsOutputs = new Tools.CreditsOutputs(Credits, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        Look = new ChatLook(Paths.Services, Activity);
        Chat.KeepEvent = ev => ChatEvents.InChat(Look.Settings, ev.Source, ev.Type) || ChatEvents.InFeed(Look.Settings, ev.Source, ev.Type);
        _historySubscription = Bus.Subscribe("chat-history", (ev, _) => { Chat.Note(ev); return Task.CompletedTask; });
        Overlay.Folder = Paths.Overlays;
        OverlayServerSettings.Apply(Paths.Connections, Overlay, Activity);
        Overlay.Themes = OverlayThemes = new Overlays.OverlayThemes(Paths.Overlays, Activity);
        Kit = new Tools.ShowKit(Paths.Services, Activity, Overlay, Bus);
        Rewards = new Rewards.RewardService(Paths.Rewards, Points, Chat, Bus, Activity, time);
        Tools.RefundRedemption = async (id, ct) =>
        {
            try { await Rewards.RefundAsync(id, ct).ConfigureAwait(false); }
            catch (Rewards.RewardException ex) { throw new InvalidOperationException(ex.Message, ex); }
        };
        Rewards.Renamed += (thing, from, to) => RenameUses(thing, from, to);
        // Stream modes: one mode at a time turns rewards and commands off. Moves the old reward modes over once.
        Modes = new Modes.StreamModeService(Path.Combine(Paths.Services, "stream-modes.json"), Activity, Bus, time);
        Modes.MoveOldRewardModes(Rewards);
        Rewards.ModeHold = Modes.RewardOff;
        Rewards.Renamed += (thing, from, to) => { if (thing == NamedThing.RewardTag) Modes.RenameTag(from, to); };
        Modes.Renamed += (from, to) => RenameUses(NamedThing.RewardMode, from, to);
        // Rewards on Twitch follow the mode: paused there while the mode turns them off.
        Modes.Changed += () => _ = ApplyModeHoldsAsync();
        PowerUps = new Rewards.PowerUpService(Paths.Rewards, Bus, Activity);
        Polls = new Rewards.PollService(Paths.Rewards, Twitch, Bus, Activity, time);
        Ads = new global::Cuetra.Core.Ads.AdService(Bus, Activity, Twitch, time, runLoop: time is null);
        AdOutputs = new global::Cuetra.Core.Ads.AdOutputs(Ads, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        WatchTime = new WatchTimeService(Paths.Services, Bus, Chat, Activity, time, runLoop: time is null);
        // Counts before the recipes run, so a recipe a sub sets off reads the goal with that sub in it.
        Goals = new GoalService(Paths.Goals, Bus, Activity, time, runLoop: time is null) { CountSimulated = () => Runtime?.SimulationsAffectStats == true };
        foreach (var source in GoalSources.BuiltIn(Chat, Twitch, YouTube, Kick)) Goals.AddSource(source);
        WatchTime.LiveChanged += Goals.SetLive;
        SubCounter.CountSet += Goals.OnSubCounterSet;
        HeaderGoals.Move(Look, Goals, SubCounter, Paths.Services, Activity);
        ChatOverlay = new ChatOverlay(Chat, Bus, Look, Overlay);   // after the move, which saves the look: nothing is sent to OBS at startup
        GoalOutputs = new GoalOutputs(Goals, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        Header = new ChatHeader(Bus, Look, Chat, Goals, Ads, Polls, () => Variables, time);
        Voices = new Voice.VoiceStore(Paths.Voice, Activity);
        Voices.Renamed += (thing, from, to) => RenameUses(thing, from, to);
        Speech = new Voice.SpeechQueue(Voices, Activity, PublishCuetraAsync, time);
        VoiceServices = new Voice.Services.VoiceServices(Paths.Voice, Secrets, Activity);
        foreach (var service in VoiceServices.All) Speech.AddEngine(service);
        VoiceServices.Failed += (service, error) => Speech.PublishServiceProblem(service.Id, service.Title, error);
        SpeechOutputs = new Voice.SpeechOutputs(Speech, Voices, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        PngTubers = new global::Cuetra.Core.PngTuber.PngTuberAvatars(Paths.PngTuber, Activity, deleted: Path.Combine(Paths.Backups, "Deleted"));
        Speech.Watcher = PngTubers;   // Cuetra's voices and sounds move the avatars' mouths
        PngTubers.Publish = PublishCuetraAsync;
        // An expression's hotkey: the desktop app reserves it with Windows and publishes the press like any Key Press.
        _pngTuberSubscription = Bus.Subscribe("pngtuber", (ev, _) =>
        {
            if (ev.Source == "cuetra" && ev.Type == Recipes.Hotkey.Type && !ev.Simulated && ev.Data.TryGetValue("hotkey", out var key))
                PngTubers.Pressed(key?.ToString());
            return Task.CompletedTask;
        });
        Overlay.PngTubers = PngTubers;
        Canvases = new CanvasStore(Paths.Canvases, Activity, deleted: Path.Combine(Paths.Backups, "Deleted"));
        Overlay.Canvases = Canvases;
        Widgets = new CanvasStore(Paths.Widgets, Activity, deleted: Path.Combine(Paths.Backups, "Deleted"), route: "widget");
        Canvases.Widgets = Widgets;
        Overlay.Widgets = Widgets;
        // A widget's change shows on every canvas with it: a PNG Tuber's avatar, a web page's address.
        Widgets.Changed += _ => Canvases.Live.Bump();
        // Turning a widget on or off fires Widget turned on or off, for recipes that follow it.
        Widgets.Turned += t => _ = Bus.PublishAsync(WidgetTypes.TurnedEvent(t));
        WidgetTypes.MakePngTuberWidget(Widgets, PngTubers.All.Any(a => a.Avatar.AllParts().Any(p => p.Part.Variants.Any(v => !string.IsNullOrEmpty(v.File)))));
        // Viewer history subscribes before the recipes (and before the steps, which read it), so a run's own points and variables come after the line that set it off.
        ViewerHistory = new ViewerHistory(Paths.Root, Bus, Activity, time)
        {
            IncludeSimulated = () => Runtime.SimulationsAffectStats,
            Ignore = login => Chat.BotLogins.Contains(login),
            CountsRecipe = name => _tracking.Recipes.Contains(name),
            CommandOwner = word => _tracking.Commands.GetValueOrDefault(word),
        };
        // After watch time and history, which it reads, and before First Words and the recipes, so a viewer who just qualified is already in the group for them.
        GroupRules = new GroupRules(Groups, ViewerHistory, Points, WatchTime, Bus, Activity, time);
        LeaderboardOutputs = new LeaderboardOutputs(ViewerHistory, Points, WatchTime, Groups, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        Achievements = new AchievementService(Paths.Services, ViewerHistory, Points, WatchTime, Groups, Bus, Activity, time);
        Steps = StepRegistry.CreateDefault(Obs, meld: Meld, streamlabs: Streamlabs, sound: Sound, speech: Speech, twitch: Twitch, youtube: YouTube, kick: Kick, ai: Replies, groups: Groups, tools: Tools, kit: Kit, bus: Bus, subathon: _subathonControl, watch: WatchTime, discord: Discord, keys: Keyboard, notify: Notifications, paths: Paths, switches: new ShowSwitches(this), rewards: Rewards, quotes: Quotes, credits: Credits, overlay: Overlay, voices: Voices, files: Files, processes: Processes, history: ViewerHistory, sockets: Sockets, midi: Midi, voiceControl: VoiceControl, subCounter: SubCounter, goals: Goals, header: Header, pngTuber: PngTubers, canvases: Canvases, modes: Modes);
        Steps.Register(Overlay);
        // Before the recipes load, so recipes that use a mod's steps load too, even while that mod is off.
        Mods = new global::Cuetra.Core.Mods.ModHost(Paths, Activity, Bus, Chat, Points, () => Variables, () => WatchTime.PresentViewers(), Steps, time, secrets: Secrets)
        {
            PngTuberValue = name => PngTubers.Variable(name),
        };
        _voteSubscription = Bus.Subscribe("votes", (ev, _) => { Kit.OnChat(ev); return Task.CompletedTask; });
        Store = new RecipeStore(Paths.Recipes, Steps, Activity, Path.Combine(Paths.Backups, "Deleted")) { Scripts = new ScriptFiles(Paths.Scripts) };
        Timers = new TimerService(Paths.Timers, Bus, Activity, time, runTickLoop: time is null);
        TimerOutputs = new TimerOutputs(Timers, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity, runLoop: time is null);
        Subathon = new Subathon(Paths.Services, Timers, Bus, Activity, Overlay);
        _subathonControl.Engine = Subathon;
        Header.Watch(Timers, () => Subathon.Hype, Twitch, Activity, checkPins: time is null);
        Variables = new VariableStore(Paths.Variables, Activity, time);
        // Text and pictures with %variables% change on stream the moment a global variable does, like a new song's cover.
        Variables.VariableChanged += change =>
        {
            if (change.Viewer is not null) return;
            Canvases.Live.Bump();
            Widgets.Live.Bump();
        };
        FilterPresets = new Voice.AudioFilterPresets(Paths.Voice, Activity);
        Speech.FilterPresets = FilterPresets;
        // Sounds and voices fill in global %variables% in their filter and folder settings when they play.
        Speech.RenderGlobals = text =>
        {
            if (!text.Contains('%')) return text;
            var result = Templating.Template.Render(text, name => Variables.GetGlobal(name) is { } g ? (true, g.Value) : (false, null), out var missing);
            if (missing.Count > 0) Activity.Warn("voice", $"Unknown variable(s) {string.Join(", ", missing.Select(m => $"%{m}%"))} in a sound or voice setting \"{text}\". Set it with a Set variable step, or change the setting.");
            return result;
        };
        Icons = new IconLibrary(Paths.Icons, Activity);
        Header.Icons = Icons;
        FirstWords = new FirstWordsService(Paths.Services, Bus, Chat, Groups, Activity);
        Spam = new Moderation.SpamFilter(Paths.Services, Bus, Chat, Groups, Twitch, Activity, time);
        Speech.Screen = Spam.ScreenSpeech;   // rules set to Voice or Both check everything read aloud
        Speech.CleanName = Spam.CleanName;
        Speech.FiltersWords = () => Spam.FiltersSpeechWords;
        Chat.Screen = Spam.ScreenAsync;
        Runtime = new RecipeRuntime(Activity, Chat, Points, Steps, time, Timers, Variables)
        {
            Groups = Groups, Counters = new CommandCounters(Path.Combine(Paths.Services, "CommandCounters")),
            StateBook = new RecipeStateBook(Path.Combine(Paths.Services, "recipe-states.json")),
            IsLive = () => WatchTime.IsLive,
            StreamStartedAt = () => WatchTime.StreamStartedAt,
            AlertShowing = () => Overlay.IsShowing,
            FilterBook = new TriggerFilterBook(Path.Combine(Paths.Services, "trigger-filters.json")),
            CommandOff = Modes.CommandOff,
            RecipeOff = Modes.RecipeOff,
            CommandOffReply = Modes.TakeReply,
        };
        Runtime.FilterBook.Problem = message => Activity.Warn("recipes", message);
        // Tags are one list for rewards and commands: the reward side asks the recipes for the command side.
        Rewards.CommandTags = () => Runtime.Recipes
            .SelectMany(r => r.Triggers)
            .Where(t => t.Kind == TriggerKind.Command && !t.SharesCommand && t.Options?.Tags is { Count: > 0 })
            .Select(t => ((t.Command ?? t.Name ?? "a command").Trim(), (IReadOnlyList<string>)t.Options!.Tags.ToList()))
            .Concat(Runtime.Recipes.Where(r => r.Tags is { Count: > 0 }).Select(r => (r.Name, (IReadOnlyList<string>)r.Tags!.ToList())))
            .ToList();
        if (Runtime.FilterBook.LoadError is { } filterError)
            Activity.Warn("recipes", $"Could not read which viewers already set off your first time only triggers (Services/trigger-filters.json), so they start over: {filterError}");
        FakeChat = new ChatSimulator(Chat, Look, WatchTime, Bus, Activity,
            new SavedChat(Chat, Paths.Chat, ViewerHistory, WatchTime, Look, Activity, filtered: text => Spam.Catches(text)))
        {
            StopWhatItStarted = () =>
            {
                Runtime.StopPractice();
                Speech.StopPractice();
                Kit.DropPracticeVotes();
                Overlay.HidePracticeAlert();
            },
        };
        if (Runtime.StateBook.LoadError is { } stateError)
            Activity.Warn("recipes", $"Could not read which state your switch and cycle recipes were in (Services/recipe-states.json), so they start over: {stateError}");

        Mods.RunSteps = (name, steps, simulated) => Runtime.RunStepsAsync(name, steps, null, simulated);
        // Mods with the "library" need read the commands, rewards, recipes and the one tag list rewards and commands share.
        Mods.Library = () => global::Cuetra.Core.Mods.ModLibrary.Build(Runtime.Recipes, Rewards.Rewards, Rewards.TagsInUse(),
            id => Points.GetCurrency(id) is { } c ? (c.PluralName.Length > 0 ? c.PluralName : c.Name) : null);
        AudioLevels = new AudioLevels(Runtime, Bus, time);
        AudioLevels.Outputs(Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        Watch = new ShowWatch(Runtime, Bus, () => WatchTime.IsLive, time, runLoop: time is null);
        Watch.Outputs(Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        ListOutputs = new Tools.ListOutputs(Tools, Overlay, Path.Combine(Paths.Overlays, "Text"), Activity);
        Steps.Register(new Recipes.Steps.LiveStatsStep(Watch));
        Summary = new StreamSummary(Paths.Services, Bus, Goals, WatchTime, Watch, Activity, time);
        Summary.Outputs(Overlay, Path.Combine(Paths.Overlays, "Text"));
        Steps.Register(new Recipes.Steps.StreamSummaryStep(Summary));
        Window = new ActiveWindow(Runtime, Bus, time, runLoop: time is null);
        Steps.Register(new Recipes.Steps.ActiveWindowStep(Window));
        Pronouns = new Viewers.Pronouns(time);
        Steps.Register(new Recipes.Steps.PronounsStep(Pronouns));
        LightsAndApps = new Tools.LightsAndApps(Secrets);
        foreach (var info in Recipes.Steps.LightsAndAppsStep.Definitions) Steps.Register(new Recipes.Steps.LightsAndAppsStep(LightsAndApps, info.Kind));
        VTubeStudio = new Tools.VTubeStudio(Paths.Connections, Secrets);
        foreach (var info in Recipes.Steps.VTubeStudioStep.Definitions) Steps.Register(new Recipes.Steps.VTubeStudioStep(VTubeStudio, info.Kind));
        SpeechToText = new Voice.SpeechToText(Bus, Activity, Overlay, Path.Combine(Paths.Overlays, "Text"))
        {
            Setup = new Voice.CaptionsSetup(Paths.Connections, Secrets, () => PngTubers.Mic),
            ObsText = (source, text) => Obs.Execute is { } run ? run("obs.text", new() { ["source"] = source, ["text"] = text }, CancellationToken.None) : Task.CompletedTask,
        };
        Steps.Register(new Recipes.Steps.SpeechToTextStep(SpeechToText, Voice.SpeechToText.ListenStep));
        Steps.Register(new Recipes.Steps.SpeechToTextStep(SpeechToText, Voice.SpeechToText.StopStep));
        Steps.Register(new Recipes.Steps.SpeechToTextStep(SpeechToText, Voice.SpeechToText.CaptionsStep));
        Steps.Register(new Recipes.Steps.AudioLevelStep(AudioLevels));
        Steps.Register(new Recipes.Steps.AudioLevelStep(AudioLevels, AudioLevels.GetStep));
        Widgets.Lookup = name => Canvases.Lookup!(name);
        Canvases.Lookup = name => Variables.GetGlobal(name) is { } g ? (true, g.Value) : Runtime.HostValues?.Invoke(name) is { } v ? (true, v) : (false, null);
        // Data widgets: a goal, timer, live stat, counter, variable or top list in a look of their own, at /widget/{id}.
        DataWidgets = new DataWidgets
        {
            Goals = Goals, Timers = Timers, Lookup = Canvases.Lookup,
            Live = () => Watch.Stats(""), Board = query => LeaderboardOutputs.Payload(query),
        };
        Overlay.DataWidgets = DataWidgets;
        Runtime.HostValues = name => Goals.Variable(name) ?? Voice.VoiceVariables.Get(Voices, name, FilterPresets) ?? PngTubers.Variable(name) ?? AudioLevels.Variable(name) ?? Watch.Variable(name);
        // What trigger rules like Watch time, Points, Followers only and Not during ads read.
        Runtime.WatchSeconds = (a, stream) => WatchTime.Find(a.Platform, a.UserId, a.Login) is { } w ? (stream ? w.StreamSeconds : w.TotalSeconds) : 0;
        Runtime.PointsOf = (a, currency) =>
        {
            var all = Points.Currencies;
            var pick = currency is null ? all.FirstOrDefault()
                : all.FirstOrDefault(c => new[] { c.Id, c.Name, c.PluralName }.Any(n => string.Equals(n, currency, StringComparison.OrdinalIgnoreCase)));
            return pick is null ? 0 : Points.Get(new global::Cuetra.Core.Points.ViewerKey(a.Platform, a.UserId), pick.Id);
        };
        Runtime.Follows = a => ViewerHistory.Find(new global::Cuetra.Core.Points.ViewerKey(a.Platform, a.UserId))?.FollowedAt is not null;
        Runtime.IsSelf = a => WatchTime.OwnLogins.Contains(a.Login);
        Runtime.AdRunning = () => Ads.State().Running;
        Runtime.RunEnded += Tools.RunEnded;
        Subathon.Marks = () => Subathon.MarksIn(Runtime.Recipes);
        Ads.Marks = () => global::Cuetra.Core.Ads.AdService.MarksIn(Runtime.Recipes);
        Goals.Marks = id => GoalService.MarksIn(Runtime.Recipes, id);
        WatchTime.Marks = () => WatchTimeService.MarksIn(Runtime.Recipes);
        Runtime.RecipeMatched += ViewerHistory.OnRecipe;
        // Once: what Cuetra kept from before viewer history existed (saved chat, the points ledger).
        ViewerHistory.FillIn(Chat.Lines.Select(l => l.Event ?? (l.Message is { IsSelf: false } m ? new ShowEvent
        {
            Id = m.Id, Source = m.Platform, Type = EventTypes.ChatMessage, At = m.At, Actor = m.Author,
            Channel = m.Channel, Text = m.Text, Simulated = m.Simulated,
        } : null)).OfType<ShowEvent>().ToList(), Points.LedgerPath);
        Points.Recorded += ViewerHistory.OnPoints;
        Variables.VariableChanged += ViewerHistory.OnVariable;
        ViewerHistory.RemoveEverywhere = RemoveViewers;
        RemoveSimulatedViewers();
        _runtimeSubscription = Bus.Subscribe("recipes", Runtime.HandleEventAsync);

        // Before the starters: a folder with only a first-version leftover counts as empty now, not at the next start.
        SetAsideFirstVersionRecipes();
        if (StarterContent.InstallIfEmpty(Paths, Points, Timers))
            Activity.Info("host", "Installed starter recipes and Cog Coins. Open UserData/Recipes to see how they work.");

        LoadRecipes();
        Goals.StartPublishing();   // after the recipes: a reset missed while Cuetra was closed reaches them
        WatchScripts();
        WireCuetraEvents();
        Dock = new ChatDock(this);
        Activity.Info("host", $"Cuetra ready. UserData: {Paths.Root}. Backups: {Paths.Backups}");
        WebSocket = new WebSocketApi(this);
        Http = new HttpApi(this);
        Udp = new UdpApi(this);
        StreamDeck = new StreamDeckApi(this);
        if (Steps.Find(global::Cuetra.Core.Recipes.Steps.WebSocketBroadcastStep.StepKind) is global::Cuetra.Core.Recipes.Steps.WebSocketBroadcastStep broadcast) broadcast.Server = WebSocket;
        foreach (var step in Steps.All.OfType<global::Cuetra.Core.Recipes.Steps.StreamDeckSteps>()) step.Server = StreamDeck;
        if (writeLogFiles) _ = WebSocket.StartAsync();
        if (writeLogFiles) Http.Start();
        if (writeLogFiles) Udp.Start();
        if (writeLogFiles) StreamDeck.Start();
        _ = Mods.StartEnabledAsync();
        _ = PublishCuetraAsync("cuetra-started", null);
        if (time is null) GroupRules.Start();
        if (time is null) Achievements.Start();
    }

    // ------------------------------------------------------------------ Cuetra's own triggers

    // A recipe that changes a variable on "variable updated" would loop forever. Past this many events
    // for one name in a second, the rest are dropped (once, with a warning).
    const int VariableEventsPerSecond = 20;
    readonly Dictionary<string, (DateTimeOffset Window, int Count)> _variableEvents = new(StringComparer.OrdinalIgnoreCase);
    // A loop on a busy PC can be slower than that, so each variable event also knows how many variable
    // events in a row led to it: a change made by a run that a variable event started is one more. Past
    // the same number in a row the loop is cut, however slowly it goes.
    readonly Dictionary<string, int> _variableChain = new(StringComparer.Ordinal);
    readonly Queue<string> _variableChainOrder = new();
    const int VariableChainsKept = 1000;

    const int GroupUsersNamed = 100;

    void WireCuetraEvents()
    {
        Runtime.CommandCooldown += ev => _ = Bus.PublishAsync(ev);
        Variables.VariableChanged += c =>
        {
            var key = (c.Viewer is null ? "global:" : "viewer:") + c.Name;
            var now = DateTimeOffset.UtcNow;
            var eventId = Guid.NewGuid().ToString("n");
            lock (_variableEvents)
            {
                var chain = Recipes.RecipeRuntime.CurrentCause is { } cause && _variableChain.TryGetValue(cause.Id, out var before) ? before + 1 : 1;
                if (chain == VariableEventsPerSecond + 1)
                    Activity.Warn("variable", $"{c.Name} changed {VariableEventsPerSecond} times in a row from its own variable trigger, probably a recipe reacting to its own change. Cuetra stopped the loop there.");
                if (chain > VariableEventsPerSecond) return;
                _variableChain[eventId] = chain;
                _variableChainOrder.Enqueue(eventId);
                while (_variableChainOrder.Count > VariableChainsKept) _variableChain.Remove(_variableChainOrder.Dequeue());
                var (window, count) = _variableEvents.GetValueOrDefault(key);
                if (now - window > TimeSpan.FromSeconds(1)) (window, count) = (now, 0);
                count++;
                _variableEvents[key] = (window, count);
                if (count == VariableEventsPerSecond + 1)
                    Activity.Warn("variable", $"{c.Name} changed more than {VariableEventsPerSecond} times in a second, probably a recipe reacting to its own change. Its variable triggers are paused for a moment.");
                if (count > VariableEventsPerSecond) return;
            }
            var type = c.Viewer is not null ? "global-variables.user-global-variable-updated"
                : c.Kind switch
                {
                    VariableChangeKind.Created => "global-variables.global-variable-created",
                    VariableChangeKind.Deleted => "global-variables.global-variable-deleted",
                    _ => "global-variables.global-variable-updated",
                };
            var data = new Dictionary<string, object?>
            {
                ["global.name"] = c.Name, ["global.value"] = c.NewValue, ["global.newValue"] = c.NewValue, ["global.oldValue"] = c.OldValue,
                ["global.persisted"] = c.Remembered, ["global.lastWrite"] = now.ToString("o"),
            };
            if (c.Viewer is { } v)
            {
                data["global.userId"] = v.UserId; data["global.userType"] = v.Platform; data["global.userLogin"] = v.Login; data["global.userName"] = v.Login;
            }
            _ = Bus.PublishAsync(new ShowEvent { Id = eventId, Source = "cuetra", Type = type, Data = data });
        };
        Groups.GroupChanged += (what, group, who) =>
        {
            var data = new Dictionary<string, object?> { ["group.id"] = group, ["group.name"] = group };
            if (who.Count > 0) data["group.user.count"] = who.Count;
            // New rules can add thousands at once: the count says how many, and the first ones get variables.
            for (var i = 0; i < Math.Min(who.Count, GroupUsersNamed); i++)
            {
                data[$"group.user{i}.userName"] = data[$"group.user{i}.user"] = who[i].Login;
                data[$"group.user{i}.userType"] = who[i].Platform;
                if (who[i].UserId.Length > 0) data[$"group.user{i}.userId"] = who[i].UserId;
            }
            _ = PublishCuetraAsync("groups." + what, data);
        };
        Quotes.QuoteEvent += (what, quote) => _ = PublishCuetraAsync(what == "added" ? "quotes.quote-added" : "quotes.show-quote", QuoteData(quote));
    }

    static Dictionary<string, object?> QuoteData(Tools.Quote q) => new()
    {
        ["quote"] = q.Text, ["quoteId"] = q.Id, ["quoteUser"] = q.AddedBy, ["quoteGame"] = q.Game,
        ["quoteTime"] = q.AddedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
    };

    internal Task PublishCuetraAsync(string type, Dictionary<string, object?>? data) =>
        Bus.PublishAsync(new ShowEvent { Source = "cuetra", Type = type, Data = data ?? new() });

    public UserDataPaths Paths { get; }
    public ActivityLog Activity { get; }
    public EventBus Bus { get; }
    public ChatHub Chat { get; }
    /// <summary>Saved chat in UserData/Chat: how long it is kept, how much there is, and deleting it.</summary>
    public ChatHistoryStore ChatLogs { get; }
    /// <summary>Badges and emotes for the Chat window, with a switch for each emote extension.</summary>
    public ChatLook Look { get; }
    /// <summary>The Goals page: follower, sub, bits, tip, charity, counter and combined goals. UserData/Goals.</summary>
    public GoalService Goals { get; }
    /// <summary>Goals on browser sources (/goal, the goal event) and in Overlays/Text files for OBS.</summary>
    public GoalOutputs GoalOutputs { get; }
    /// <summary>The Chat window header strip: a goal from the Goals page, and live viewer counts.</summary>
    public ChatHeader Header { get; }
    /// <summary>Chat on a browser source: /chat on the overlay server.</summary>
    public ChatOverlay ChatOverlay { get; }
    /// <summary>Simulate chat: made-up lines from your past streams, for the Chat window, the OBS dock and the chat browser source only.</summary>
    public ChatSimulator FakeChat { get; }

    /// <summary>The chat window as an OBS dock, at /dock on the overlay server with its own key.</summary>
    public ChatDock Dock { get; private set; } = null!;
    public PointsLedger Points { get; }
    public SecretStore Secrets { get; }

    /// <summary>Discord webhooks saved on Connections > Discord, for the Post to Discord step.</summary>
    public Tools.DiscordWebhooks Discord { get; }

    /// <summary>Incoming webhooks: addresses other apps and services call to run recipes. Connections/webhooks.json, keys in SecretStore.</summary>
    public Tools.WebhookInbox Webhooks { get; }

    /// <summary>The local door webhooks come in by, the only thing a tunnel should point at.</summary>
    public Tools.WebhookServer WebhookServer { get; }

    /// <summary>The Cloudflare quick tunnel Cuetra can start for public webhooks.</summary>
    public Tools.WebhookTunnel Tunnel { get; }

    /// <summary>The WebSocket server for Stream Deck and other apps. Off until turned on.</summary>
    public WebSocketApi WebSocket { get; }
    /// <summary>Streamer.bot's HTTP server: DoAction, GetActions, credits and shared folders.</summary>
    public HttpApi Http { get; }
    /// <summary>Streamer.bot's UDP server: DoAction, and UDP message received for anything else.</summary>
    public UdpApi Udp { get; }
    /// <summary>The Stream Deck server the Cuetra Stream Deck plugin connects to. Port 8059, like Streamer.bot.</summary>
    public StreamDeckApi StreamDeck { get; }

    /// <summary>The clock everything uses; a test clock in tests.</summary>
    public TimeProvider Time { get; }
    public ObsControl Meld { get; } = new();
    public ObsControl Obs { get; } = new();
    public SoundControl Sound { get; } = new();
    /// <summary>Speak text. The desktop app sets the Windows voices.</summary>
    /// <summary>The speech queue on the Voice page. The desktop app gives it the Windows voices and audio output.</summary>
    public Voice.SpeechQueue Speech { get; }
    /// <summary>Online voice services (ElevenLabs, Azure, Polly and the rest), keys in SecretStore.</summary>
    public Voice.Services.VoiceServices VoiceServices { get; }
    /// <summary>Your voices and the Output tab.</summary>
    public Voice.VoiceStore Voices { get; }
    /// <summary>Filter presets from Voice > Audio filters.</summary>
    public Voice.AudioFilterPresets FilterPresets { get; }

    /// <summary>
    /// Refresh voices on Voice > Voices: looks for the voices installed in Windows again and reloads
    /// every voice service that is set up, so voices added in VoiceStudio or Windows show without a
    /// restart. Writes what it found to Activity and returns it.
    /// </summary>
    public async Task<string> RefreshVoicesAsync(CancellationToken ct = default)
    {
        foreach (var engine in Speech.Engines) engine.ReloadVoices();
        var found = new List<string>();
        if (Speech.Engine(Voice.VoiceAlias.WindowsEngineId) is { } windows)
        {
            try { found.Add($"{windows.Voices().Count} in Windows"); }
            catch (InvalidOperationException ex) { found.Add($"none in Windows ({ex.Message})"); }
        }
        var failed = new List<string>();
        foreach (var service in VoiceServices.SetUp)
        {
            try { found.Add($"{await VoiceServices.RefreshAsync(service.Id, ct).ConfigureAwait(false)} in {service.Title}"); }
            catch (InvalidOperationException) { failed.Add(service.Title); }   // its reason is already in Activity
        }
        var line = found.Count == 0 ? "No voice services are set up." : "Voices found: " + string.Join(", ", found) + ".";
        if (failed.Count > 0) line += $" {string.Join(" and ", failed)} could not load, see Activity.";
        Activity.Info("voice", line);
        return line;
    }
    /// <summary>Captions page, /voice.json, "speech" events and the OBS text files.</summary>
    public Voice.SpeechOutputs SpeechOutputs { get; }
    /// <summary>The PNG Tuber avatar, the mic and its browser source (edited in its widget on Overlays > Canvas).</summary>
    /// <summary>Every PNG Tuber avatar, each its own folder in UserData/PngTuber.</summary>
    public global::Cuetra.Core.PngTuber.PngTuberAvatars PngTubers { get; }

    /// <summary>Overlays > Canvas: browser sources made of layers, one link each.</summary>
    public CanvasStore Canvases { get; }

    /// <summary>Overlays > Canvas > Widgets: made once, placed on many canvases, at /widget/{id}.</summary>
    public CanvasStore Widgets { get; }

    /// <summary>What data widgets show: goals, timers, live stats, counters, variables and top lists.</summary>
    public DataWidgets DataWidgets { get; }

    /// <summary>The PNG Tuber avatar on show: the page edits it and /pngtuber shows it.</summary>
    public global::Cuetra.Core.PngTuber.PngTuberService PngTuber => PngTubers.Shown;
    /// <summary>Press keys. The desktop app sets how keys are sent.</summary>
    public KeyboardControl Keyboard { get; } = new();
    /// <summary>Show notification. The desktop app sets how they are shown.</summary>
    public NotifyControl Notifications { get; } = new();
    public ObsControl Streamlabs { get; } = new();
    /// <summary>Set by Cuetra.Twitch while the streamer is signed in: runs the Twitch steps.</summary>
    public TwitchControl Twitch { get; } = new();
    /// <summary>Set by Cuetra.YouTube: runs the YouTube steps.</summary>
    public PlatformControl YouTube { get; } = new();
    /// <summary>Set by Cuetra.Kick: runs the Kick steps.</summary>
    public PlatformControl Kick { get; } = new();
    /// <summary>The AI reply step's Claude connection, settings and default personality.</summary>
    public Ai.AiReplies Replies { get; }
    public AlertOverlay Overlay { get; }
    /// <summary>Windows Firewall, to say when it turns OBS on another PC away. Set by the desktop app; null in tests and elsewhere.</summary>
    public INetworkGate? Gate { get; set; }
    /// <summary>Which theme each built-in overlay wears, and the themes you saved.</summary>
    public Overlays.OverlayThemes OverlayThemes { get; }
    public StepRegistry Steps { get; }
    /// <summary>Mods from UserData/Mods: their steps, triggers, pages and saved data (docs/mods.md).</summary>
    public global::Cuetra.Core.Mods.ModHost Mods { get; }
    readonly Recipes.Steps.SubathonControl _subathonControl = new();
    public RecipeStore Store { get; }
    public RecipeRuntime Runtime { get; }
    /// <summary>Live OBS audio levels and the Audio level triggers that watch them.</summary>
    public AudioLevels AudioLevels { get; }
    /// <summary>Chat went quiet, chat is busy, viewer count and scene on for a while.</summary>
    public ShowWatch Watch { get; }
    /// <summary>The window in front on your PC, for Active window changed and Get active window.</summary>
    public ActiveWindow Window { get; }
    /// <summary>Twitch viewers' pronouns from alejo.io, for Get pronouns.</summary>
    public Viewers.Pronouns Pronouns { get; }
    /// <summary>Counts each stream and fires Stream summary when it ends.</summary>
    public StreamSummary Summary { get; }
    public Tools.ListOutputs ListOutputs { get; }
    /// <summary>Lumia Stream lights and IFTTT applets.</summary>
    public Tools.LightsAndApps LightsAndApps { get; }
    /// <summary>VTube Studio's plugin API on this PC.</summary>
    public Tools.VTubeStudio VTubeStudio { get; }
    /// <summary>Listen for speech: speech to text on demand.</summary>
    public Voice.SpeechToText SpeechToText { get; }
    public TimerService Timers { get; }
    public VariableStore Variables { get; }
    public IconLibrary Icons { get; }
    public ViewerGroups Groups { get; }
    /// <summary>Rules that fill your own viewer groups from watch time, messages, balances and more.</summary>
    public GroupRules GroupRules { get; }
    public FirstWordsService FirstWords { get; }
    /// <summary>How long each viewer has been in chat, this stream and all time, with milestones.</summary>
    public WatchTimeService WatchTime { get; }
    /// <summary>Everything each viewer did, for the Leaderboard page (UserData/ViewerHistory).</summary>
    public ViewerHistory ViewerHistory { get; }
    /// <summary>The Leaderboard on stream: /leaderboard, /leaderboard.json, leaderboard events and Overlays/Text/leaderboard.txt.</summary>
    public LeaderboardOutputs LeaderboardOutputs { get; }
    /// <summary>Leaderboard > Achievements: goals from Leaderboard stats that pay a reward and fire Achievement unlocked.</summary>
    public AchievementService Achievements { get; }
    public Moderation.SpamFilter Spam { get; }
    /// <summary>The Rewards page: rewards for Twitch Channel Points and Cuetra points, and the redemption queue.</summary>
    public Rewards.RewardService Rewards { get; }
    /// <summary>Stream modes: the mode the stream is in, and what each mode turns off (Services/stream-modes.json).</summary>
    public Modes.StreamModeService Modes { get; }

    async Task ApplyModeHoldsAsync()
    {
        try { await Rewards.ApplyHoldsAsync().ConfigureAwait(false); }
        catch (Exception ex) { Activity.Error("modes", $"The mode changed, but Cuetra could not update your rewards on Twitch: {ex.Message} They follow the mode again at the next change or Sync."); }
    }

    /// <summary>Custom Power-ups on the Rewards place.</summary>
    public Rewards.PowerUpService PowerUps { get; }

    /// <summary>Twitch polls and predictions run by hand, and the saved ones.</summary>
    public Rewards.PollService Polls { get; }
    /// <summary>Twitch ads: the schedule, the ad running now, and the ad triggers Cuetra works out.</summary>
    public global::Cuetra.Core.Ads.AdService Ads { get; }
    public global::Cuetra.Core.Ads.AdOutputs AdOutputs { get; }
    /// <summary>Cooldowns, held points, giveaways and request lists behind the show tool steps.</summary>
    public Tools.ShowTools Tools { get; }
    /// <summary>The channel's quotes, for the quote steps.</summary>
    public Tools.QuoteBook Quotes { get; }

    /// <summary>End-of-stream credits: who followed, subbed, cheered, raided and chatted. Services/credits.json.</summary>
    public Tools.CreditsService Credits { get; }
    /// <summary>Counts Twitch subs as they come in and remembers the latest one. Services/sub-counter.json.</summary>
    public TwitchSubCounter SubCounter { get; }

    /// <summary>File and folder watchers and file tails on Recipes > Watchers. Services/file-watchers.json.</summary>
    public Tools.FileWatchService Files { get; }
    public Tools.ProcessWatchService Processes { get; }
    /// <summary>Your own WebSocket servers and the WebSocket clients Cuetra connects with.</summary>
    public Tools.CustomWebSockets Sockets { get; }
    /// <summary>MIDI In and Out devices on Controls > MIDI.</summary>
    public Tools.MidiService Midi { get; }
    /// <summary>Spoken commands on Controls > Voice control.</summary>
    public Tools.VoiceControl VoiceControl { get; }

    /// <summary>The credits as text files for OBS Text sources and as live events for your own browser sources.</summary>
    public Tools.CreditsOutputs CreditsOutputs { get; }
    /// <summary>Slash commands for the Chat window, like /title.</summary>
    public ChatSlash Slash => _slash ??= new ChatSlash(this);
    ChatSlash? _slash;
    /// <summary>Picks, votes, scoreboards and Send to overlay behind the building block steps.</summary>
    public Tools.ShowKit Kit { get; }
    /// <summary>Timers on browser sources (/timer, the timer event) and in Overlays/Text files for OBS.</summary>
    public TimerOutputs TimerOutputs { get; }
    /// <summary>The Subathon page: time added by subs, bits and more, and the Hype train timer.</summary>
    public Subathon Subathon { get; }
    readonly IDisposable _voteSubscription;
    readonly IDisposable _pngTuberSubscription;

    /// <summary>Fetches icons from icones.js.org by code. Replaceable for tests.</summary>
    public IconifyClient Iconify { get; set; } = new(SharedHttp);

    static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    public RecipeLoadReport LastLoad { get; private set; } = new(Array.Empty<Recipe>(), Array.Empty<QueueDefinition>(), Array.Empty<RecipeProblem>());

    public event Action<RecipeLoadReport>? RecipesReloaded;

    // ------------------------------------------------------------------ code files edited outside Cuetra

    FileSystemWatcher? _scriptWatcher;
    Timer? _scriptDebounce;

    /// <summary>
    /// Saving a .cs or .py file under Scripts (in VS Code, say) reloads the recipes so the step runs the
    /// new code. Cuetra's own writes are ignored. Editors save in bursts, so it waits for a quiet half second.
    /// </summary>
    void WatchScripts()
    {
        try
        {
            _scriptDebounce = new Timer(_ => { try { ReloadRecipes(); } catch (Exception ex) { Activity.Error("recipes", $"Could not pick up a script edit: {ex.Message}"); } });
            _scriptWatcher = new FileSystemWatcher(Paths.Scripts) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            FileSystemEventHandler changed = (_, e) =>
            {
                if (!(e.FullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || e.FullPath.EndsWith(".py", StringComparison.OrdinalIgnoreCase) || e.FullPath.EndsWith(".js", StringComparison.OrdinalIgnoreCase))) return;
                if (!File.Exists(e.FullPath) || Store.Scripts?.ChangedOutside(e.FullPath) != true) return;
                _scriptDebounce?.Change(ScriptQuietTime, Timeout.InfiniteTimeSpan);
            };
            _scriptWatcher.Changed += changed;
            _scriptWatcher.Created += changed;
            _scriptWatcher.Renamed += (s, e) => changed(s, e);
            _scriptWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
        {
            Activity.Warn("recipes", $"Cuetra cannot watch the Scripts folder ({ex.Message}). Edits made in VS Code are picked up when you press Reload.");
        }
    }

    internal TimeSpan ScriptQuietTime { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Which recipes count on the Leaderboard (Track on leaderboards), and who owns each command word.</summary>
    sealed record Tracking(HashSet<string> Recipes, Dictionary<string, string> Commands)
    {
        public static readonly Tracking None = new(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase));

        public static Tracking From(IEnumerable<Recipe> recipes)
        {
            var list = recipes.ToList();
            var names = new HashSet<string>(list.Where(r => r.TrackOnLeaderboards).Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
            var commands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in list)
                foreach (var t in r.Triggers.Where(t => t.Kind == TriggerKind.Command))
                    foreach (var word in new[] { t.Command }.Concat(t.Aliases ?? new()).OfType<string>().Select(w => w.Trim()).Where(w => w.Length > 0))
                        commands.TryAdd(TriggerMatcher.FirstWord(word), r.Name);
            return new(names, commands);
        }

        public bool SameAs(Tracking other) => Recipes.SetEquals(other.Recipes)
            && Commands.Count == other.Commands.Count && Commands.All(kv => other.Commands.TryGetValue(kv.Key, out var o) && string.Equals(o, kv.Value, StringComparison.OrdinalIgnoreCase));
    }

    Tracking _tracking = Tracking.None;

    public RecipeLoadReport ReloadRecipes()
    {
        SetAsideFirstVersionRecipes();
        return LoadRecipes();
    }

    void SetAsideFirstVersionRecipes() => Store.SetAsideFirstVersionRecipes(Path.Combine(Paths.Backups, "Old recipes"));

    RecipeLoadReport LoadRecipes()
    {
        // Recipe files dropped in the old one-recipe layout are folded into their group's file.
        try { Store.MoveSingleFilesIntoGroups(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Activity.Error("recipes", $"Could not move recipe files into group files: {ex.Message}"); }
        var report = Store.LoadAll();
        MoveOwnPersonalities(report.Recipes);
        Runtime.Load(report.Recipes, report.Queues);
        LastLoad = report;
        var tracking = Tracking.From(report.Recipes);
        if (!tracking.SameAs(_tracking)) { _tracking = tracking; ViewerHistory.TrackingChanged(); }
        try { RecipesReloaded?.Invoke(report); } catch { }
        return report;
    }

    /// <summary>
    /// Adds or changes a saved personality. A rename follows into every AI step that picked the old
    /// name, and those recipes are saved. Returns how many recipes changed.
    /// </summary>
    public int SavePersonality(string? current, string name, string text)
    {
        Replies.SavePersonality(current, name, text);
        name = name.Trim();
        if (current is null || current.Equals(name, StringComparison.Ordinal)) return 0;
        var changed = Ai.PersonalityUse.Rename(Runtime.Recipes, current, name);
        foreach (var r in changed) Store.Save(r);
        if (changed.Count > 0) Activity.Info("ai", $"Renamed the personality {current} to {name}, and in the {changed.Count} recipe(s) that use it.");
        return changed.Count;
    }

    /// <summary>
    /// After something recipes point at by name is renamed (a sound, a voice, a viewer group, a queue...),
    /// changes the name in every recipe that uses it and saves them. Returns how many recipes changed.
    /// </summary>
    public int RenameUses(NamedThing thing, string from, string to)
    {
        if (from.Trim().Equals(to.Trim(), StringComparison.Ordinal)) return 0;
        var changed = NameUse.Rename(Runtime.Recipes, thing, from, to);
        var saved = 0;
        foreach (var r in changed)
        {
            try { Store.Save(r); saved++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Activity.Error("recipes", $"Renamed the {NameUse.Label(thing)} {from.Trim()} to {to.Trim()}, but could not save {r.Name}: {ex.Message} It still says {from.Trim()}.");
            }
        }
        if (saved > 0)
        {
            Activity.Info("recipes", $"Renamed the {NameUse.Label(thing)} {from.Trim()} to {to.Trim()} in {saved} recipe(s) that use it.");
            ReloadRecipes();
        }
        return saved;
    }

    /// <summary>Adds or changes a Discord webhook. A new name is changed in every Post to Discord step too.</summary>
    public int SaveWebhook(string? current, string name, string url)
    {
        Discord.Save(current, name, url);
        name = name.Trim();
        if (current is null || current.Equals(name, StringComparison.Ordinal)) return 0;
        var changed = new List<Recipe>();
        foreach (var r in Runtime.Recipes)
        {
            var hit = false;
            foreach (var s in WebhookSteps(RecipeStates.TopSteps(r)).Where(s => (s.Arg("webhook")?.Trim() ?? "").Equals(current, StringComparison.OrdinalIgnoreCase)))
            {
                s.Args["webhook"] = name;
                hit = true;
            }
            if (hit) changed.Add(r);
        }
        foreach (var r in changed) Store.Save(r);
        if (changed.Count > 0) Activity.Info("discord", $"Renamed the Discord webhook {current} to {name}, and in the {changed.Count} recipe(s) that use it.");
        return changed.Count;
    }

    /// <summary>How many Post to Discord steps use this webhook.</summary>
    public int WebhookUses(string name) =>
        Runtime.Recipes.Sum(r => WebhookSteps(RecipeStates.TopSteps(r)).Count(s => (s.Arg("webhook")?.Trim() ?? "").Equals(name, StringComparison.OrdinalIgnoreCase)));

    static IEnumerable<Step> WebhookSteps(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            if (s.Kind.Equals("discord.send", StringComparison.OrdinalIgnoreCase)) yield return s;
            foreach (var inner in new[] { s.Then, s.Else, s.Steps }.OfType<List<Step>>())
                foreach (var x in WebhookSteps(inner)) yield return x;
        }
    }

    /// <summary>How many AI steps use this personality, counting AI reply steps that leave it on the default.</summary>
    public int PersonalityUses(string name) =>
        Ai.PersonalityUse.Count(Runtime.Recipes, name, name.Equals(Replies.Settings.Default, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// AI reply steps from before saved personalities kept their own personality text. That text
    /// becomes a saved personality named after the recipe, and the step picks it by name.
    /// </summary>
    void MoveOwnPersonalities(IReadOnlyList<Recipe> recipes)
    {
        var settings = Replies.Settings.Copy();
        var (changed, made) = Ai.PersonalityUse.MoveOwn(recipes, settings);
        if (changed.Count == 0) return;
        settings.Personalities.AddRange(made);
        try
        {
            Replies.Save(settings);
            foreach (var r in changed) Store.Save(r);
            var names = string.Join(", ", made.Select(p => p.Name));
            Activity.Info("ai", made.Count > 0
                ? $"Saved the personality written inside {changed.Count} recipe(s) as: {names}. Find it in Connections > AI services. The AI reply step now picks it by name, and works the same."
                : $"{changed.Count} recipe(s) had a personality written inside their AI reply step that matches a saved one. The step now picks it by name, and works the same.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Activity.Error("ai", $"Could not save the personalities written inside AI reply steps ({ex.Message}). The steps keep working for now; Cuetra tries again next time recipes load.");
        }
    }

    /// <summary>
    /// Re-reads everything editable on disk: recipes, queues, timers and currencies. Use it after
    /// editing files in UserData by hand (or after someone else adds recipes) while Cuetra is open.
    /// </summary>
    public string ReloadAll()
    {
        var recipes = ReloadRecipes();
        var timers = Timers.Reload();
        var currencies = Points.ReloadCurrencies();
        Variables.Reload();
        Icons.Reload();
        Groups.Reload();
        GroupRules.Check();
        FirstWords.Reload();
        Spam.Reload();
        Goals.Reload();
        var problems = recipes.Problems.Select(p => p.File).Distinct().Count();
        var summary = $"Reloaded {recipes.Recipes.Count} recipe(s), {Math.Max(timers, 0)} timer(s), {currencies} currenc{(currencies == 1 ? "y" : "ies")}"
                      + (problems > 0 ? $". {problems} recipe file(s) have problems, see Recipes." : ".");
        Activity.Write(problems > 0 || timers < 0 ? ActivityLevel.Warning : ActivityLevel.Info, "host", summary, null, null, false);
        return summary;
    }

    /// <summary>
    /// Feeds a fake chat message through the real pipeline. Recipes run for real, but chat sends
    /// and point changes are marked simulated and do not touch real chat or real balances.
    /// </summary>
    /// <summary>
    /// Fires a simulated event for a trigger to every recipe, the way the real thing would, so you
    /// can see everything that reacts to it together. Returns the runs it started.
    /// </summary>
    public async Task<IReadOnlyList<RunRecord>> SimulateEveryoneAsync(Trigger trigger)
    {
        var ev = Simulation.EventFor(trigger);
        if (ev.Type == EventTypes.ChatMessage && ev.Actor is { } a)
            await Chat.IngestAsync(new ChatMessage(ev.Id, ev.Source, ev.Channel ?? "simulated", a, ev.Text ?? "", ev.At, Simulated: true)).ConfigureAwait(false);
        else
            await Bus.PublishAsync(ev).ConfigureAwait(false);
        await Runtime.DrainAsync().ConfigureAwait(false);
        return Runtime.History.Recent().Where(r => r.EventId == ev.Id || (ev.Type == EventTypes.ChatMessage && r.EventId == ev.Id + ":first")).Reverse().ToList();
    }

    public Task SimulateChatAsync(string login, string text, string platform = "twitch", string channel = "simulated", params string[] roles)
    {
        var actor = SimulatedViewer(login, platform, roles);
        return Chat.IngestAsync(new ChatMessage(Guid.NewGuid().ToString("n"), platform, channel, actor, text, DateTimeOffset.UtcNow, Simulated: true));
    }

    /// <summary>
    /// Takes viewers off the Leaderboard for good: their history and totals, their watch time and their
    /// point balances (set to 0 in the ledger, so the change is written down). Returns a sentence
    /// saying what was removed, which is also written to Activity.
    /// </summary>
    public string RemoveViewers(IReadOnlyCollection<ViewerKey> viewers, string? runId = null)
    {
        if (viewers.Count == 0) return "No viewers to remove.";
        var names = new List<string>();
        var points = 0;
        foreach (var v in viewers)
        {
            var login = ViewerHistory.Find(v)?.Login is { Length: > 0 } l ? l
                : Points.KnownViewers().FirstOrDefault(k => k.Viewer == v).Login is { Length: > 0 } pl ? pl : v.UserId;
            names.Add(login);
            // Points first: zeroing writes a ledger line, which history would otherwise count again.
            foreach (var c in Points.Currencies)
                if (Points.Get(v, c.Id) != 0) { Points.Set(v, c.Id, 0, "removed from the Leaderboard", login, runId); points++; }
            WatchTime.Forget(v.Platform, v.UserId, login);
        }
        ViewerHistory.Forget(viewers);
        var who = names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more";
        var text = $"Removed {who} from the Leaderboard: their history, totals and watch time{(points > 0 ? ", and their points" : "")}.";
        Activity.Info("viewers", text, runId);
        return text;
    }

    /// <summary>
    /// Fake viewers (ids starting sim-) that older versions or test tools left in viewer history, watch
    /// time or points are taken out once at startup. Nothing real is touched.
    /// </summary>
    void RemoveSimulatedViewers()
    {
        var fake = ViewerHistory.SimulatedViewers()
            .Concat(Points.KnownViewers().Select(k => k.Viewer).Where(k => k.UserId.StartsWith(Simulation.IdPrefix, StringComparison.Ordinal) && Points.Currencies.Any(c => Points.Get(k, c.Id) != 0)))
            .Concat(WatchTime.All().Where(w => w.UserId.StartsWith(Simulation.IdPrefix, StringComparison.Ordinal)).Select(w => new ViewerKey(w.Platform, w.UserId)))
            .Distinct().ToList();
        if (fake.Count == 0) return;
        RemoveViewers(fake);
        Activity.Info("viewers", $"Those were simulated viewers from the chat simulator or test runs. Simulated viewers no longer reach the Leaderboard.");
    }

    /// <summary>The fake viewer that Simulate as a viewer chats and clicks quick actions as.</summary>
    public static Actor SimulatedViewer(string login, string platform = "twitch", params string[] roles) =>
        new(platform, "sim-" + login.ToLowerInvariant(), login.ToLowerInvariant(), login, roles);

    public async ValueTask DisposeAsync()
    {
        _runtimeSubscription.Dispose();
        Summary.Dispose();
        VTubeStudio.Dispose();
        Watch.Dispose();
        SpeechToText.StopCaptions();
        Window.Dispose();
        _historySubscription.Dispose();
        await Mods.DisposeAsync().ConfigureAwait(false);
        _scriptWatcher?.Dispose();
        _scriptDebounce?.Dispose();
        PngTubers.Dispose();
        FirstWords.Dispose();
        GroupRules.Dispose();
        Achievements.Dispose();
        Rewards.Dispose();
        PowerUps.Dispose();
        Polls.Dispose();
        AdOutputs.Dispose();
        await Ads.DisposeAsync().ConfigureAwait(false);
        FakeChat.Dispose();
        WatchTime.Dispose();
        LeaderboardOutputs.Dispose();
        ViewerHistory.Dispose();
        CreditsOutputs.Dispose();
        SpeechOutputs.Dispose();
        await Speech.DisposeAsync().ConfigureAwait(false);
        await WebSocket.DisposeAsync().ConfigureAwait(false);
        Http.Dispose();
        Udp.Dispose();
        await StreamDeck.DisposeAsync().ConfigureAwait(false);
        Tunnel.Dispose();
        WebhookServer.Dispose();
        Credits.Dispose();
        Header.Dispose();
        GoalOutputs.Dispose();
        Goals.Dispose();
        SubCounter.Dispose();
        Files.Dispose();
        Processes.Dispose();
        Sockets.Dispose();
        Midi.Dispose();
        VoiceControl.Dispose();
        ChatOverlay.Dispose();
        Dock?.Dispose();
        Overlay.Dispose();
        _voteSubscription.Dispose();
        _pngTuberSubscription.Dispose();
        Subathon.Dispose();
        await TimerOutputs.DisposeAsync().ConfigureAwait(false);
        await Timers.DisposeAsync().ConfigureAwait(false);
        await Runtime.DisposeAsync().ConfigureAwait(false);
        Points.Dispose();
        await ChatLogs.DisposeAsync().ConfigureAwait(false);   // after everything that can still say something in chat
        await Activity.DisposeAsync().ConfigureAwait(false);
    }
}
