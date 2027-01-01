using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;
using Cuetra.Core.Variables;

namespace Cuetra.Core.Mods;

public enum ModState { Off, Starting, On, Stopped, Broken }

/// <summary>One folder in UserData/Mods, and how it is doing.</summary>
public sealed class ModInfo
{
    internal ModInfo(string folder, ModManifest? manifest, string? problem)
    {
        Folder = folder;
        Manifest = manifest;
        Problem = problem;
        State = manifest is null ? ModState.Broken : ModState.Off;
    }

    public string Folder { get; }
    public string FolderName => Path.GetFileName(Folder);

    /// <summary>Null when mod.json could not be read: Problem says why.</summary>
    public ModManifest? Manifest { get; }
    public string Id => Manifest?.Id ?? FolderName.ToLowerInvariant();
    public string Name => Manifest?.Name ?? FolderName;

    public ModState State { get; internal set; }

    /// <summary>Why it is broken or stopped, as a sentence. Null when all is well.</summary>
    public string? Problem { get; internal set; }

    /// <summary>The streamer turned it on.</summary>
    public bool Enabled { get; internal set; }

    /// <summary>What the streamer allowed when they turned it on.</summary>
    public IReadOnlyList<string> Allowed { get; internal set; } = Array.Empty<string>();

    /// <summary>What mod.json asks for now that the streamer has not allowed (after an update, say). The mod stays off until they agree.</summary>
    public IReadOnlyList<string> NewNeeds => Manifest is null ? Array.Empty<string>() : Manifest.Needs.Except(Allowed).ToList();

    internal ModProcess? Process { get; set; }
    internal Channel<ShowEvent>? Events { get; set; }

    /// <summary>Stops the OnTick loop of a mod.json with "tick".</summary>
    internal CancellationTokenSource? Ticks { get; set; }

    /// <summary>When it stopped on its own lately, to give up restarting a mod that keeps stopping.</summary>
    internal List<DateTimeOffset> Stops { get; } = new();

    internal bool RestartPending { get; set; }

    /// <summary>Ends the event queue and the tick loop: the mod is stopping.</summary>
    internal void EndQueues()
    {
        Events?.Writer.TryComplete();
        Events = null;
        Ticks?.Cancel();
        Ticks?.Dispose();
        Ticks = null;
    }
}

/// <summary>
/// Mods: folders in UserData/Mods that add steps, triggers, pages and saved data through mod
/// contract version 1 (docs/mods.md). Each turned-on mod runs in its own Cuetra.CSharpWorker
/// process, so a mod that crashes or hangs is stopped with an Activity entry naming it, and the
/// show goes on. Which mods are on, and what each was allowed, is in Mods/_mods.json.
/// </summary>
public sealed class ModHost : IAsyncDisposable
{
    public const string Area = "Modded";
    public const string SourcePrefix = "mod.";
    public const string SettingsFile = "_mods.json";
    public const string Category = "mods";
    const int MaxDataBytes = 4 * 1024 * 1024;
    const int MaxFiles = 64;
    const int MaxSecretChars = 16 * 1024;

    static readonly Regex DataName = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);

    readonly UserDataPaths _paths;
    readonly ActivityLog _activity;
    readonly EventBus _bus;
    readonly ChatHub _chat;
    readonly PointsLedger _points;
    readonly Func<VariableStore?> _variables;
    readonly Func<IReadOnlyList<(string Platform, string UserId, string Login)>> _present;
    readonly StepRegistry _steps;
    readonly TimeProvider _time;
    readonly Func<string?> _worker;
    readonly SecretStore? _secrets;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    List<ModInfo> _mods = new();
    bool _disposed;

    /// <summary>How long a mod has to start (compiling takes a few seconds the first time).</summary>
    public TimeSpan StartPatience { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a mod has to answer a step, an event, a page or a button.</summary>
    public TimeSpan AnswerPatience { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A turned-on mod that stops (it crashed, or did not answer in time) is started again after these waits:
    /// the first stop waits the first one, and so on. Once it has stopped this many times in RestartWindow,
    /// it stays stopped until the streamer presses Start again, so a broken mod never loops.
    /// </summary>
    public IReadOnlyList<TimeSpan> RestartDelays { get; set; } = new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) };

    public TimeSpan RestartWindow { get; set; } = TimeSpan.FromMinutes(10);

    public ModHost(UserDataPaths paths, ActivityLog activity, EventBus bus, ChatHub chat, PointsLedger points, Func<VariableStore?> variables,
        Func<IReadOnlyList<(string Platform, string UserId, string Login)>> present, StepRegistry steps, TimeProvider? time = null, Func<string?>? worker = null,
        SecretStore? secrets = null)
    {
        _paths = paths;
        _activity = activity;
        _bus = bus;
        _chat = chat;
        _points = points;
        _variables = variables;
        _present = present;
        _steps = steps;
        _time = time ?? TimeProvider.System;
        _worker = worker ?? Recipes.Scripting.CSharpWorker.Find;
        _secrets = secrets;
        _subscription = bus.Subscribe("mods", OnEventAsync);
        Scan();
    }

    public string Folder => _paths.Mods;
    string SettingsPath => Path.Combine(Folder, SettingsFile);

    /// <summary>Every mod folder, in name order, working or not.</summary>
    public IReadOnlyList<ModInfo> Mods { get { lock (_gate) return _mods.ToList(); } }

    public ModInfo? Find(string id) => Mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Runs steps that belong to no recipe, for a mod with the PNG Tuber permission. Set by the host.</summary>
    public Func<string, IReadOnlyList<Step>, bool, Task<RunResult>>? RunSteps { get; set; }

    /// <summary>A PNG Tuber variable's value now, like pngAvatar, for a mod with the PNG Tuber permission. Set by the host.</summary>
    public Func<string, object?>? PngTuberValue { get; set; }

    /// <summary>The show's commands, rewards, recipes and tags, for mods with the "library" need. Set by the host.</summary>
    public Func<ModLibrary>? Library { get; set; }

    /// <summary>Something about a mod changed: turned on or off, started, stopped, broke.</summary>
    public event Action? Changed;

    /// <summary>Done when every turned-on mod has started or failed to. ShowHost sets it off.</summary>
    public Task Started { get; private set; } = Task.CompletedTask;

    void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception ex) { _activity.Warn(Category, $"Could not show a mod change: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ finding mods

    /// <summary>Reads every mod.json, registers the steps and triggers. Runs no mod code.</summary>
    void Scan()
    {
        Directory.CreateDirectory(Folder);
        var settings = LoadSettings();
        var found = new List<ModInfo>();
        foreach (var dir in Directory.GetDirectories(Folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('_') || name.StartsWith('.')) continue;
            ModInfo mod;
            try
            {
                var manifest = ModManifest.Load(dir);
                if (found.FirstOrDefault(m => m.Manifest?.Id == manifest.Id) is { } twin)
                    throw new ModProblem($"the folder {twin.FolderName} already has the id \"{manifest.Id}\". Give one of them another \"id\" in {ModManifest.FileName}.");
                if (manifest.MinCuetra is { } min && Updates.ReleaseVersion.TryParse(Updates.AppVersion.Current, out var current) && current < min)
                    throw new ModProblem($"it needs Cuetra {min} or newer, and this is {current}. Press Check for updates at the top of Cuetra, update, then press Read mods again.");
                if (Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).Length == 0)
                    throw new ModProblem("it has no .cs files. A mod's code goes in .cs files next to mod.json.");
                mod = new ModInfo(dir, manifest, null);
            }
            catch (ModProblem ex)
            {
                mod = new ModInfo(dir, null, ex.Message);
                _activity.Error(Category, $"The mod in Mods/{name} cannot load: {ex.Message}");
            }
            if (settings.Mods.TryGetValue(mod.Id, out var saved))
            {
                mod.Enabled = saved.On;
                mod.Allowed = saved.Allowed ?? new List<string>();
            }
            found.Add(mod);
        }
        lock (_gate) _mods = found;
        foreach (var mod in found.Where(m => m.Manifest is not null))
        {
            var manifest = mod.Manifest!;
            Catalog.SetModEntries(manifest.Id, manifest.StepInfos(), manifest.TriggerInfos());
            foreach (var step in manifest.Steps) _steps.Register(new ModStep(this, manifest.Id, step));
        }
    }

    sealed class SavedMod
    {
        public bool On { get; set; }
        public List<string>? Allowed { get; set; }
    }

    sealed class SavedMods
    {
        public Dictionary<string, SavedMod> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    SavedMods LoadSettings()
    {
        if (!File.Exists(SettingsPath)) return new SavedMods();
        try
        {
            var saved = JsonSerializer.Deserialize<SavedMods>(File.ReadAllText(SettingsPath), Json.Pretty) ?? new SavedMods();
            saved.Mods = new Dictionary<string, SavedMod>(saved.Mods, StringComparer.OrdinalIgnoreCase);
            return saved;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _activity.Error(Category, $"Could not read Mods/{SettingsFile}, so every mod starts turned off: {ex.Message}");
            return new SavedMods();
        }
    }

    void SaveSettings()
    {
        var saved = new SavedMods();
        foreach (var m in Mods) saved.Mods[m.Id] = new SavedMod { On = m.Enabled, Allowed = m.Allowed.ToList() };
        AtomicFile.WriteAllText(SettingsPath, JsonSerializer.Serialize(saved, Json.Pretty));
    }

    // ------------------------------------------------------------------ on and off

    /// <summary>Starts every turned-on mod, side by side. Sets Started.</summary>
    public Task StartEnabledAsync() => Started = Task.WhenAll(Mods.Where(m => m.Enabled && m.Manifest is not null).Select(StartAsync));

    /// <summary>
    /// Turns a mod on or off and remembers it. Turning on allows what mod.json asks for now: the
    /// Mods page shows that list before the switch. Returns a line for the page.
    /// </summary>
    public async Task<string> SetEnabledAsync(string id, bool on)
    {
        var mod = Find(id) ?? throw new ModProblem($"there is no mod called {id} in Mods.");
        if (on && mod.Manifest is null) return $"{mod.Name} cannot be turned on: {mod.Problem}";
        mod.Enabled = on;
        mod.Stops.Clear();
        if (on) mod.Allowed = mod.Manifest!.Needs.ToList();
        SaveSettings();
        if (on)
        {
            await StartAsync(mod).ConfigureAwait(false);
            return mod.State == ModState.On ? $"{mod.Name} is on." : $"{mod.Name} is turned on, but did not start: {mod.Problem}";
        }
        await StopAsync(mod, ModState.Off, null).ConfigureAwait(false);
        _activity.Info(Category, $"Turned off the mod {mod.Name}.");
        return $"{mod.Name} is off.";
    }

    /// <summary>Start again: stops the mod if it runs, then starts it with its code as it is on disk now.</summary>
    public async Task RestartAsync(string id)
    {
        var mod = Find(id) ?? throw new ModProblem($"there is no mod called {id} in Mods.");
        mod.Stops.Clear();
        await StopAsync(mod, ModState.Off, null).ConfigureAwait(false);
        if (mod.Enabled) await StartAsync(mod).ConfigureAwait(false);
    }

    /// <summary>Stops every mod, reads the Mods folder again and starts the turned-on ones. New pages show after Cuetra restarts.</summary>
    public async Task<string> ReloadAsync()
    {
        foreach (var mod in Mods) await StopAsync(mod, ModState.Off, null).ConfigureAwait(false);
        foreach (var mod in Mods.Where(m => m.Manifest is not null)) Catalog.RemoveModEntries(mod.Manifest!.Id);
        Scan();
        Raise();
        await StartEnabledAsync().ConfigureAwait(false);
        var mods = Mods;
        return $"Read {mods.Count} mod{(mods.Count == 1 ? "" : "s")}: {mods.Count(m => m.State == ModState.On)} on, {mods.Count(m => m.State is ModState.Broken or ModState.Stopped)} with a problem.";
    }

    async Task StartAsync(ModInfo mod)
    {
        if (_disposed || mod.Manifest is not { } manifest) return;
        if (mod.NewNeeds.Count > 0)
        {
            await StopAsync(mod, ModState.Off, $"it now asks to {string.Join(", ", mod.NewNeeds.Select(n => ModNeeds.Describe(n).ToLowerInvariant()))}. Turn it on again to allow that.").ConfigureAwait(false);
            _activity.Warn(Category, $"The mod {mod.Name} is off: {mod.Problem}");
            return;
        }
        if (mod.Process is { IsRunning: true }) return;
        mod.State = ModState.Starting;
        mod.Problem = null;
        Raise();
        try
        {
            var worker = _worker() ?? throw new ModStopped("Cuetra's C# runner (Cuetra.CSharpWorker) is missing from Cuetra's folder. Reinstall Cuetra.");
            var files = Directory.GetFiles(mod.Folder, "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count > MaxFiles) throw new ModStopped($"it has {files.Count} .cs files, more than {MaxFiles}.");
            var job = new JsonObject
            {
                ["v"] = ModManifest.ApiVersion,
                ["op"] = "start",
                ["mod"] = manifest.Id,
                ["name"] = manifest.Name,
                ["now"] = Now(),
                ["cache"] = Path.Combine(Recipes.Scripting.CSharpWorker.CacheFolder, "mods"),
                ["files"] = new JsonArray(files.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = Path.GetRelativePath(mod.Folder, f).Replace('\\', '/'),
                    ["code"] = File.ReadAllText(f),
                }).ToArray()),
            };
            var process = await ModProcess.StartAsync(worker, job, (fn, args, scope) => CallAsync(mod, fn, args, scope),
                (level, text) => Log(mod, level, text), StartPatience).ConfigureAwait(false);
            // Cuetra closing, or the mod turned off, while it started (a start on its own after a stop can be late): never leave it running.
            if (_disposed || !mod.Enabled)
            {
                await process.DisposeAsync().ConfigureAwait(false);
                mod.State = ModState.Off;
                Raise();
                return;
            }
            mod.Process = process;
            process.Stopped += reason => _ = Crashed(mod, process, reason);
            var events = Channel.CreateUnbounded<ShowEvent>(new UnboundedChannelOptions { SingleReader = true });
            mod.Events = events;
            _ = PumpEventsAsync(mod, process, events.Reader);
            if (manifest.TickSeconds is { } seconds)
            {
                var ticks = new CancellationTokenSource();
                mod.Ticks = ticks;
                _ = TickAsync(mod, process, seconds, ticks.Token);
            }
            mod.State = ModState.On;
            _activity.Info(Category, $"Started the mod {mod.Name} {manifest.Version}.");
        }
        catch (Exception ex) when (ex is ModStopped or IOException or UnauthorizedAccessException)
        {
            mod.State = ModState.Stopped;
            mod.Problem = ex.Message;
            _activity.Error(Category, $"The mod {mod.Name} did not start: {ex.Message}");
        }
        Raise();
    }

    async Task Crashed(ModInfo mod, ModProcess process, string reason)
    {
        if (mod.Process != process) return;
        mod.Process = null;
        mod.EndQueues();
        mod.State = ModState.Stopped;
        mod.Problem = reason;
        var now = _time.GetUtcNow();
        mod.Stops.RemoveAll(t => now - t > RestartWindow);
        mod.Stops.Add(now);
        var tries = mod.Stops.Count;
        var again = mod.Enabled && !_disposed && tries <= RestartDelays.Count;
        if (again)
            _activity.Error(Category, $"The mod {mod.Name} stopped: {reason} Cuetra starts it again in {Seconds(RestartDelays[tries - 1])}.");
        else
            _activity.Error(Category, $"The mod {mod.Name} stopped: {reason}{(tries > 1 ? $" It stopped {tries} times in {RestartWindow.TotalMinutes:0} minutes, so Cuetra leaves it stopped." : "")} Its steps fail until it runs again. Press Start again on the Mods page.");
        Raise();
        await process.DisposeAsync().ConfigureAwait(false);
        if (!again) return;
        mod.RestartPending = true;
        try { await Task.Delay(RestartDelays[tries - 1], _time).ConfigureAwait(false); }
        finally { mod.RestartPending = false; }
        // Only if nothing else happened meanwhile: turned off, started by hand, or Cuetra closing.
        if (_disposed || !mod.Enabled || mod.Process is not null || mod.State != ModState.Stopped) return;
        await StartAsync(mod).ConfigureAwait(false);
        if (mod.State == ModState.On) _activity.Info(Category, $"The mod {mod.Name} runs again.");
    }

    static string Seconds(TimeSpan t) => Math.Ceiling(t.TotalSeconds) <= 1 ? "1 second" : $"{Math.Ceiling(t.TotalSeconds):0} seconds";

    async Task StopAsync(ModInfo mod, ModState state, string? problem)
    {
        var process = mod.Process;
        mod.Process = null;
        mod.EndQueues();
        mod.State = mod.Manifest is null ? ModState.Broken : state;
        if (mod.Manifest is not null) mod.Problem = problem;
        if (process is not null) await process.DisposeAsync().ConfigureAwait(false);
        Raise();
    }

    void Log(ModInfo mod, string level, string text)
    {
        var line = $"{mod.Name}: {(text.Length > 2000 ? text[..2000] + "..." : text)}";
        switch (level)
        {
            case "error": _activity.Error(Category, line); break;
            case "warn": _activity.Warn(Category, line); break;
            default: _activity.Info(Category, line); break;
        }
    }

    string Now() => _time.GetUtcNow().ToString("o", CultureInfo.InvariantCulture);

    ModProcess Running(ModInfo mod)
    {
        if (mod.Manifest is null) throw new ModProblem($"the mod {mod.Name} cannot load: {mod.Problem}");
        if (!mod.Enabled) throw new ModProblem($"the mod {mod.Name} is turned off. Turn it on on the Mods page.");
        if (mod.Process is not { IsRunning: true } p)
            throw new ModProblem(mod.State == ModState.Starting ? $"the mod {mod.Name} is still starting. Try again in a moment."
                : mod.RestartPending ? $"the mod {mod.Name} stopped, and Cuetra is starting it again. Try again in a moment."
                : $"the mod {mod.Name} is not running{(mod.Problem is null ? "" : ": " + mod.Problem)} Press Start again on the Mods page.");
        return p;
    }

    static string Failure(JsonObject reply)
    {
        var line = reply["line"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : (int?)null;
        var file = (string?)reply["file"];
        var where = file is null ? "" : line is null ? $" ({file})" : $" ({file} line {line})";
        return ((string?)reply["error"] ?? "it failed without saying why.") + where;
    }

    // ------------------------------------------------------------------ steps

    internal async Task<StepOutcome> RunStepAsync(string modId, ModStepDef def, Step step, RunContext ctx)
    {
        var mod = Find(modId) ?? throw new StepException($"The mod {modId} is gone from the Mods folder. Put it back, or take this step out.");
        var title = $"{mod.Name}: {def.Title}";
        ModProcess process;
        try { process = Running(mod); }
        catch (ModProblem ex) { throw new StepException($"{title}: {Sentence(ex.Message)}"); }
        var settings = new JsonObject();
        foreach (var s in def.Settings)
        {
            var value = step.Args.ContainsKey(s.Name) ? ctx.OptionalArg(step, s.Name) : s.Default is { } d ? ctx.Render(d) : null;
            if (s.Required && string.IsNullOrWhiteSpace(value)) throw new StepException($"{title}: fill in {s.Label}.");
            settings[s.Name] = value ?? "";
        }
        var request = new JsonObject
        {
            ["op"] = "step", ["step"] = def.Id, ["settings"] = settings, ["vars"] = ToJson(ctx.Vars),
            ["simulated"] = ctx.Simulated, ["recipe"] = ctx.Recipe.Name, ["now"] = Now(),
        };
        JsonObject reply;
        try { reply = await process.RequestAsync(request, new ModCallScope(ctx, ctx.Simulated), AnswerPatience, ctx.CancellationToken).ConfigureAwait(false); }
        catch (ModStopped ex) { throw new StepException($"{title}: the mod stopped: {ex.Message}"); }
        Apply(reply["vars"] as JsonObject, ctx.Vars);
        if (reply["ok"]?.GetValue<bool>() != true) throw new StepException($"{title}: {Failure(reply)}");
        return reply["stop"]?.GetValue<bool>() == true ? StepOutcome.Stop : StepOutcome.Continue;
    }

    static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // ------------------------------------------------------------------ pages

    /// <summary>Asks the mod for one of its pages. Throws ModProblem with a sentence for the page when it cannot.</summary>
    public async Task<ModPage> PageAsync(string modId, string pageId, CancellationToken ct = default)
    {
        var mod = Find(modId) ?? throw new ModProblem($"the mod {modId} is gone from the Mods folder.");
        var def = mod.Manifest?.Pages.FirstOrDefault(p => p.Id == pageId) ?? throw new ModProblem($"the mod {mod.Name} has no page {pageId}.");
        var process = Running(mod);
        JsonObject reply;
        try { reply = await process.RequestAsync(new JsonObject { ["op"] = "page", ["page"] = pageId, ["now"] = Now() }, new ModCallScope(null, false), AnswerPatience, ct).ConfigureAwait(false); }
        catch (ModStopped ex) { throw new ModProblem($"the mod {mod.Name} stopped: {ex.Message}"); }
        if (reply["ok"]?.GetValue<bool>() != true) throw new ModProblem($"{mod.Name} could not draw {def.Title}: {Failure(reply)}");
        try { return ModPage.Parse(reply["page"] as JsonObject ?? new JsonObject(), def.Title); }
        catch (ModProblem ex)
        {
            _activity.Error(Category, $"The mod {mod.Name} sent a page Cuetra cannot draw ({def.Title}): {ex.Message}");
            throw new ModProblem($"{mod.Name} sent a page Cuetra cannot draw: {ex.Message}");
        }
    }

    /// <summary>A button on a mod page was pressed, with what the page's boxes hold.</summary>
    public async Task<ModActionResult> ActionAsync(string modId, string pageId, string action, string? arg, IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        var mod = Find(modId) ?? throw new ModProblem($"the mod {modId} is gone from the Mods folder.");
        var process = Running(mod);
        var o = new JsonObject();
        foreach (var (k, v) in values) o[k] = v;
        JsonObject reply;
        try
        {
            reply = await process.RequestAsync(new JsonObject { ["op"] = "action", ["page"] = pageId, ["action"] = action, ["arg"] = arg, ["values"] = o, ["now"] = Now() },
                new ModCallScope(null, false), AnswerPatience, ct).ConfigureAwait(false);
        }
        catch (ModStopped ex) { return new ModActionResult($"The mod stopped: {ex.Message}", true); }
        if (reply["ok"]?.GetValue<bool>() != true)
        {
            var why = Failure(reply);
            _activity.Warn(Category, $"{mod.Name}: {action} did not work: {why}");
            return new ModActionResult(why, true);
        }
        return new ModActionResult((string?)reply["message"], false);
    }

    // ------------------------------------------------------------------ events

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        foreach (var mod in Mods)
        {
            if (mod.State != ModState.On || mod.Events is not { } queue || mod.Manifest is not { } m) continue;
            if (ev.Source == m.Source) continue;
            // The PNG Tuber permission hears every PNG Tuber trigger without listing them.
            var tuber = mod.Allowed.Contains(ModNeeds.PngTuber) && ev.Source == "cuetra" && ev.Type.StartsWith("pngtuber.", StringComparison.Ordinal);
            if (!tuber && (!mod.Allowed.Contains(ModNeeds.Events) || !m.Events.Any(e => Matches(e, ev)))) continue;
            queue.Writer.TryWrite(ev);
        }
        return Task.CompletedTask;
    }

    /// <summary>"chat.message", "twitch:raid" or "*".</summary>
    static bool Matches(string pattern, ShowEvent ev)
    {
        if (pattern == "*") return true;
        var colon = pattern.IndexOf(':');
        return colon < 0 ? string.Equals(pattern, ev.Type, StringComparison.OrdinalIgnoreCase)
            : string.Equals(pattern[..colon], ev.Source, StringComparison.OrdinalIgnoreCase) && string.Equals(pattern[(colon + 1)..], ev.Type, StringComparison.OrdinalIgnoreCase);
    }

    async Task PumpEventsAsync(ModInfo mod, ModProcess process, ChannelReader<ShowEvent> reader)
    {
        await foreach (var ev in reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (!process.IsRunning) return;
            var data = new JsonObject();
            foreach (var (k, v) in ev.Data) data[k] = ToJson(v);
            var request = new JsonObject
            {
                ["op"] = "event", ["now"] = Now(),
                ["event"] = new JsonObject
                {
                    ["source"] = ev.Source, ["type"] = ev.Type, ["text"] = ev.Text, ["simulated"] = ev.Simulated,
                    ["platform"] = ev.Actor?.Platform, ["userId"] = ev.Actor?.UserId, ["user"] = ev.Actor?.Login, ["userName"] = ev.Actor?.DisplayName,
                    ["data"] = data,
                },
            };
            try
            {
                var reply = await process.RequestAsync(request, new ModCallScope(null, ev.Simulated), AnswerPatience).ConfigureAwait(false);
                if (reply["ok"]?.GetValue<bool>() != true) _activity.Warn(Category, $"{mod.Name} could not handle {ev.Type}: {Failure(reply)}");
            }
            catch (ModStopped) { return; }
        }
    }

    // ------------------------------------------------------------------ ticks

    /// <summary>
    /// Calls OnTick every few seconds, as mod.json's "tick" asks, so a mod can check on something
    /// outside Cuetra (a music player, a web service) and fire its triggers. A tick waits its turn
    /// like any request. A failing tick is said once in Activity, not every time, until it works again.
    /// </summary>
    async Task TickAsync(ModInfo mod, ModProcess process, int seconds, CancellationToken ct)
    {
        string? failing = null;
        try
        {
            while (process.IsRunning)
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false);
                JsonObject reply;
                try { reply = await process.RequestAsync(new JsonObject { ["op"] = "tick", ["now"] = Now() }, new ModCallScope(null, false), AnswerPatience, ct).ConfigureAwait(false); }
                catch (ModStopped) { return; }
                if (reply["ok"]?.GetValue<bool>() == true)
                {
                    if (failing is not null) _activity.Info(Category, $"{mod.Name}: its regular check works again.");
                    failing = null;
                    continue;
                }
                var why = Failure(reply);
                if (why != failing)
                    _activity.Warn(Category, $"{mod.Name}: its regular check (every {seconds} s) failed: {why} It keeps trying, and Activity says when it works again.");
                failing = why;
            }
        }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------------ what a mod can ask for

    async Task<JsonNode?> CallAsync(ModInfo mod, string fn, JsonObject args, ModCallScope? scope)
    {
        string Text(string key) => args[key] is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : "";
        void Need(string need)
        {
            if (!mod.Allowed.Contains(need))
                throw new ModProblem($"{mod.Name} may not {ModNeeds.Describe(need).ToLowerInvariant()}: add \"{need}\" to \"needs\" in mod.json, then turn the mod on again.");
        }
        var simulated = scope?.Simulated == true;
        var run = scope?.Run;
        void Simulated(string what) => _activity.Info(Category, $"[simulated] {mod.Name} would {what}", run?.RunId, simulated: true);
        ViewerKey Viewer()
        {
            var platform = Text("platform");
            var userId = Text("userId");
            if (platform.Length == 0 || userId.Length == 0) throw new ModProblem("say which viewer: platform and userId.");
            return new ViewerKey(platform, userId);
        }

        switch (fn)
        {
            case "chat.say":
            {
                Need(ModNeeds.Chat);
                var text = Text("text");
                if (text.Trim().Length == 0) return false;
                (string Platform, string Channel)? fake = simulated ? ("twitch", "simulated") : null;
                var target = _chat.DefaultTarget ?? fake ?? throw new ModProblem("Cuetra is not in a chat yet. Sign in to Twitch on the Connections page.");
                var result = await _chat.SendAsync(target.Platform, target.Channel, text, null, simulated, run?.CancellationToken ?? default, run?.RunId).ConfigureAwait(false);
                if (!result.Ok) _activity.Warn(Category, $"{mod.Name} could not send to chat: {result.Error}");
                return result.Ok;
            }
            case "global.get":
                Need(ModNeeds.Variables);
                return Store().GetGlobal(Text("name"))?.Value;
            case "global.set":
            {
                Need(ModNeeds.Variables);
                var name = Text("name");
                if (!VariableStore.IsValidName(name)) throw new ModProblem($"\"{name}\" is not a variable name Cuetra allows.");
                var value = args["value"] is null ? null : Text("value");
                if (simulated) { Simulated($"set global {name} to {value ?? "nothing"} (nothing changed)."); return null; }
                if (value is null) Store().DeleteGlobal(name);
                else Store().SetGlobal(name, value, args["remember"] is JsonValue r && r.TryGetValue<bool>(out var keep) ? keep : true, run?.RunId);
                return null;
            }
            case "viewer.get":
                Need(ModNeeds.Variables);
                return Store().GetViewer(Viewer(), Text("name"))?.Value;
            case "viewer.set":
            {
                Need(ModNeeds.Variables);
                var name = Text("name");
                if (!VariableStore.IsValidName(name)) throw new ModProblem($"\"{name}\" is not a variable name Cuetra allows.");
                var key = Viewer();
                if (simulated) { Simulated($"set {name} for {Text("login")} (nothing changed)."); return null; }
                if (args["value"] is null) Store().DeleteViewer(key, name);
                else Store().SetViewer(key, Text("login") is { Length: > 0 } l ? l : null, name, Text("value"), run?.RunId);
                return null;
            }
            case "points.get":
                Need(ModNeeds.Points);
                return _points.Get(Viewer(), Currency());
            case "points.add":
            {
                Need(ModNeeds.Points);
                var key = Viewer();
                var currency = Currency();
                var amount = args["amount"] is JsonValue a && a.TryGetValue<long>(out var n) ? n : throw new ModProblem("points.add needs a whole number amount.");
                if (simulated) { Simulated($"add {amount} {currency} to {Text("login")} (nothing changed)."); return _points.Get(key, currency) + amount; }
                var reason = Text("reason") is { Length: > 0 } why ? why : $"mod {mod.Name}";
                if (amount < 0)
                {
                    if (!_points.TrySpend(key, currency, -amount, reason, out var left, Text("login"), run?.RunId))
                        throw new ModProblem($"the viewer has only {left} {currency}.");
                    return left;
                }
                return _points.Add(key, currency, amount, reason, Text("login"), run?.RunId);
            }
            case "viewers.present":
                Need(ModNeeds.Viewers);
                return new JsonArray(_present().Select(v => (JsonNode)new JsonObject { ["platform"] = v.Platform, ["userId"] = v.UserId, ["login"] = v.Login }).ToArray());
            case "viewers.find":
            {
                Need(ModNeeds.Viewers);
                var login = Text("login").Trim().TrimStart('@');
                var platform = Text("platform") is { Length: > 0 } p ? p : "twitch";
                if (login.Length == 0) return null;
                var here = _present().FirstOrDefault(v => string.Equals(v.Login, login, StringComparison.OrdinalIgnoreCase) && string.Equals(v.Platform, platform, StringComparison.OrdinalIgnoreCase));
                if (here.Login is not null) return new JsonObject { ["platform"] = here.Platform, ["userId"] = here.UserId, ["login"] = here.Login };
                return _points.FindByLogin(platform, login) is { } known ? new JsonObject { ["platform"] = known.Platform, ["userId"] = known.UserId, ["login"] = login } : null;
            }
            case "trigger":
            {
                var id = Text("id");
                var manifest = mod.Manifest!;
                if (!manifest.Triggers.Any(t => t.Id == id))
                    throw new ModProblem($"{mod.Name} has no trigger \"{id}\". Add it to \"triggers\" in mod.json.");
                var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                if (args["data"] is JsonObject d) foreach (var (k, v) in d) data[k] = FromJson(v);
                Actor? actor = null;
                if (Text("userId") is { Length: > 0 } uid && Text("platform") is { Length: > 0 } plat)
                {
                    var login = Text("login");
                    actor = new Actor(plat, uid, login, login.Length > 0 ? login : uid, Array.Empty<string>());
                }
                // Not awaited: a recipe this trigger starts may use this mod's own steps, which wait their turn.
                _ = _bus.PublishAsync(new ShowEvent { Source = manifest.Source, Type = id, Actor = actor, Data = data, Simulated = simulated });
                return null;
            }
            case "pngtuber.step":
            {
                Need(ModNeeds.PngTuber);
                var kind = Text("step").Trim();
                if (!kind.StartsWith("pngtuber.", StringComparison.Ordinal)) kind = "pngtuber." + kind;
                if (_steps.Find(kind) is null)
                    throw new ModProblem($"there is no PNG Tuber step \"{Text("step")}\". Use one like \"pngtuber.expression\"; docs/recipes.md lists them.");
                var runSteps = RunSteps ?? throw new ModProblem("PNG Tuber steps are not available here.");
                var step = new Step { Kind = kind };
                if (args["settings"] is JsonObject settings)
                    foreach (var (k, v) in settings) step.Args[k] = v is JsonValue sv ? (sv.TryGetValue<string>(out var str) ? str : sv.ToJsonString()) : v?.ToJsonString() ?? "";
                var result = await runSteps(mod.Name, new[] { step }, simulated).ConfigureAwait(false);
                if (!result.Success) throw new ModProblem(result.Error ?? $"{kind} did not work.");
                return true;
            }
            case "pngtuber.get":
            {
                Need(ModNeeds.PngTuber);
                var value = PngTuberValue ?? throw new ModProblem("the PNG Tuber is not available here.");
                var o = new JsonObject();
                foreach (var n in global::Cuetra.Core.PngTuber.PngTuberAvatars.VariableNames.Concat(global::Cuetra.Core.PngTuber.PngTuberService.VariableNames))
                    o[n] = value(n) is { } v ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
                return o;
            }
            case "library.commands":
                Need(ModNeeds.Library);
                return new JsonArray(ReadLibrary().Commands.Select(c => (JsonNode)new JsonObject
                {
                    ["command"] = c.Command, ["recipe"] = c.Recipe, ["tags"] = Names(c.Tags), ["enabled"] = c.Enabled,
                }).ToArray());
            case "library.rewards":
                Need(ModNeeds.Library);
                return new JsonArray(ReadLibrary().Rewards.Select(r => (JsonNode)new JsonObject
                {
                    ["name"] = r.Name, ["tags"] = Names(r.Tags), ["cost"] = r.Cost, ["currency"] = r.Currency, ["enabled"] = r.Enabled,
                }).ToArray());
            case "library.recipes":
                Need(ModNeeds.Library);
                return new JsonArray(ReadLibrary().Recipes.Select(r => (JsonNode)new JsonObject
                {
                    ["name"] = r.Name, ["trigger"] = r.Trigger, ["enabled"] = r.Enabled,
                }).ToArray());
            case "library.tags":
                Need(ModNeeds.Library);
                return Names(ReadLibrary().Tags);
            case "secret.load":
                return Secrets().Load(SecretName(mod, Text("name")));
            case "secret.save":
            {
                var name = SecretName(mod, Text("name"));
                var value = Text("value");
                if (value.Length > MaxSecretChars) throw new ModProblem($"the secret {Text("name")} is over {MaxSecretChars / 1024} KB. Secrets are for sign-ins and keys, not data: use Show.Data.");
                if (simulated) { Simulated($"save the secret {Text("name")} (simulated: nothing saved)."); return null; }
                Secrets().Save(name, value);
                return null;
            }
            case "secret.delete":
            {
                var name = SecretName(mod, Text("name"));
                if (simulated) { Simulated($"forget the secret {Text("name")} (simulated: nothing changed)."); return null; }
                Secrets().Delete(name);
                return null;
            }
            case "data.load":
            {
                var path = DataPath(mod, Text("name"));
                return File.Exists(path) ? await File.ReadAllTextAsync(path).ConfigureAwait(false) : null;
            }
            case "data.save":
            {
                var path = DataPath(mod, Text("name"));
                var text = Text("text");
                if (text.Length > MaxDataBytes) throw new ModProblem($"{Text("name")} is over {MaxDataBytes / 1024 / 1024} MB. Split it into smaller parts.");
                if (simulated) { Simulated($"save {Text("name")} (simulated: nothing saved)."); return null; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllText(path, text);
                return null;
            }
            case "data.list":
            {
                var folder = Path.Combine(_paths.ModData, mod.Id);
                return new JsonArray((Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : Array.Empty<string>())
                    .Select(f => (JsonNode)JsonValue.Create(Path.GetFileNameWithoutExtension(f))!).ToArray());
            }
            default:
                throw new ModProblem($"\"{fn}\" is not something mods can ask Cuetra for. docs/mods.md lists what they can.");
        }

        string Currency()
        {
            var c = Text("currency");
            if (c.Length == 0) c = _points.Currencies.FirstOrDefault()?.Id ?? throw new ModProblem("there are no currencies yet. Add one on Rewards > Currencies.");
            return _points.GetCurrency(c)?.Id ?? throw new ModProblem($"there is no currency \"{c}\". Add it on Rewards > Currencies, or fix the name.");
        }
    }

    ModLibrary ReadLibrary() => (Library ?? throw new ModProblem("your commands, rewards and recipes are not available here."))();

    static JsonArray Names(IEnumerable<string> names) => new(names.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray());

    SecretStore Secrets() => _secrets ?? throw new ModProblem("secrets are not available here.");

    /// <summary>A mod's secret in UserData/Secrets: mod.&lt;mod id&gt;.&lt;name&gt; (neither part can hold a dot), so one mod never reads another's.</summary>
    static string SecretName(ModInfo mod, string name)
    {
        if (!DataName.IsMatch(name)) throw new ModProblem($"\"{name}\" is not a name for a secret. Use letters, digits, - and _, like \"token\".");
        return $"mod.{mod.Id}.{name}";
    }

    VariableStore Store() => _variables() ?? throw new ModProblem("variables are not ready yet.");

    string DataPath(ModInfo mod, string name)
    {
        if (!DataName.IsMatch(name)) throw new ModProblem($"\"{name}\" is not a name for saved data. Use letters, digits, - and _, like \"vouchers\".");
        return Path.Combine(_paths.ModData, mod.Id, name + ".json");
    }

    // ------------------------------------------------------------------ variables as JSON

    internal static JsonObject ToJson(IReadOnlyDictionary<string, object?> vars)
    {
        var o = new JsonObject();
        foreach (var (name, value) in vars) o[name] = ToJson(value);
        return o;
    }

    static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        string t => JsonValue.Create(t),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        double d when double.IsFinite(d) => JsonValue.Create(d),
        decimal m => JsonValue.Create(m),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };

    static object? FromJson(JsonNode? node)
    {
        if (node is not JsonValue v) return node?.ToJsonString();
        var el = v.GetValue<JsonElement>();
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when el.TryGetInt64(out var l) => l,
            JsonValueKind.Number => el.GetDouble(),
            _ => el.GetRawText(),
        };
    }

    static void Apply(JsonObject? changed, Dictionary<string, object?> vars)
    {
        if (changed is null) return;
        foreach (var (name, node) in changed)
        {
            if (node is null) vars.Remove(name);
            else vars[name] = FromJson(node);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _subscription.Dispose();
        foreach (var mod in Mods)
        {
            var process = mod.Process;
            mod.Process = null;
            mod.EndQueues();
            if (process is not null) await process.DisposeAsync().ConfigureAwait(false);
            if (mod.Manifest is not null) Catalog.RemoveModEntries(mod.Manifest.Id);
        }
    }
}

/// <summary>A step a mod adds: mod.&lt;mod id&gt;.&lt;step id&gt;, run by that mod's process.</summary>
internal sealed class ModStep(ModHost host, string modId, ModStepDef def) : IStepHandler
{
    public string Kind => $"mod.{modId}.{def.Id}";
    public string Summary => def.Title;

    public IEnumerable<string> Validate(Step step) => def.Settings
        .Where(s => s.Required && s.Default is null && string.IsNullOrWhiteSpace(step.Arg(s.Name)))
        .Select(s => $"{def.Title}: fill in {s.Label}.");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => host.RunStepAsync(modId, def, step, ctx);
}
