using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Obs;

namespace Cuetra.Presentation;

/// <summary>
/// One OBS connection on Connections > OBS Studio. The protocol lives in Cuetra.Obs (ObsSession);
/// this shows what it reports on the page and in Live. See docs/obs.md.
/// </summary>
internal sealed class ObsLink(ShowHost host, ConnectionProfile profile, string? password, bool quiet) : AppLink(host, profile, password, quiet)
{
    protected override string LogSource => "obs";
    public override string ItemsLabel => "Sources in this scene";
    protected override string StepPrefix => "obs";

    protected override string Describe(Exception ex) => ObsSession.Describe(ex, Profile.Host, Profile.Port, Profile.IsThisPc);

    ObsSession? _session;
    volatile bool _live;

    public override bool HasMixer => true;

    /// <summary>Live's meters on or off. OBS also sends levels while a recipe watches them (Audio level).</summary>
    public override Task WatchMeters(bool on)
    {
        _live = on;
        return ApplyMeters();
    }

    bool MetersWanted => _live || Host.AudioLevels.Wanted;

    Task ApplyMeters()
    {
        var on = MetersWanted;
        if (!on) Meters.Clear();
        return _session?.WatchMeters(on) ?? Task.CompletedTask;
    }

    void AudioLevelsWanted() => _ = ApplyMeters();

    protected override async Task SessionAsync(CancellationToken stop)
    {
        var session = new ObsSession(new UriBuilder("ws", Profile.Host, Profile.Port).Uri, Secret, Profile.Id, Profile.Name, Profile.Host, new Listener(this));
        await session.WatchMeters(MetersWanted);
        _session = session;
        Host.AudioLevels.WantedChanged += AudioLevelsWanted;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetworkChanged;
        try { await session.RunAsync(stop); }
        finally
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetworkChanged;
            Host.AudioLevels.WantedChanged -= AudioLevelsWanted;
            if (ReferenceEquals(_session, session)) _session = null;
        }
    }

    /// <summary>What the last check of Cuetra's browser sources in this OBS found, or null before one ran.</summary>
    public ObsLinkCheck? LinkCheck { get => _linkCheck; private set => Set(ref _linkCheck, value); }
    ObsLinkCheck? _linkCheck;
    int _linkRound;

    /// <summary>
    /// Fixes Cuetra's browser sources in this OBS: when it connects, and a few seconds after this PC's network
    /// changes, so a new address or a move between one PC and two never leaves OBS with a dead link.
    /// </summary>
    internal async Task KeepLinksAsync(TimeSpan wait)
    {
        var round = Interlocked.Increment(ref _linkRound);
        try { await Task.Delay(wait); } catch (OperationCanceledException) { return; }
        if (round != _linkRound || Execute is not { } execute || Quiet) return;
        LinkCheck = await ObsBrowserSources.KeepAsync(Host, Profile.Host, Profile.Name, ObsBrowserSources.FromRaw(execute), CancellationToken.None);
    }

    void NetworkChanged(object? sender, EventArgs e) => _ = KeepLinksAsync(TimeSpan.FromSeconds(5));

    static AudioSource ToSource(ObsAudioInput i) => new(i.Name, i.Muted, i.VolumeDb, i.Monitor switch
    {
        "OBS_MONITORING_TYPE_MONITOR_ONLY" => AudioMonitor.MonitorOnly,
        "OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT" => AudioMonitor.MonitorAndOutput,
        "OBS_MONITORING_TYPE_NONE" => AudioMonitor.Off,
        _ => null,
    }, i.Active);

    public override async Task<IReadOnlyList<string>> ListTransitionsAsync()
    {
        if (Execute is null) return [];
        var args = new Dictionary<string, string> { ["request"] = "GetSceneTransitionList", ["data"] = "" };
        await Execute("obs.raw", args, CancellationToken.None);
        if (!args.TryGetValue("var:obsResponse", out var json) || string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("transitions", out var list) || list.ValueKind != JsonValueKind.Array) return [];
        return list.EnumerateArray().Select(t => t.TryGetProperty("transitionName", out var n) ? n.GetString() ?? "" : "").Where(n => n.Length > 0).ToList();
    }

    public override async Task<IReadOnlyList<string>?> ListSceneSourcesAsync(string scene)
    {
        if (Execute is null || string.IsNullOrWhiteSpace(scene) || scene.Contains('%')) return null;
        // OBS asks for a group's sources with its own request.
        return await Ask("GetSceneItemList") ?? await Ask("GetGroupSceneItemList");

        async Task<IReadOnlyList<string>?> Ask(string request)
        {
            try
            {
                var args = new Dictionary<string, string> { ["request"] = request, ["data"] = JsonSerializer.Serialize(new { sceneName = scene.Trim() }) };
                await Execute("obs.raw", args, CancellationToken.None);
                if (!args.TryGetValue("var:obsResponse", out var json) || string.IsNullOrWhiteSpace(json)) return null;
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("sceneItems", out var items) || items.ValueKind != JsonValueKind.Array) return null;
                return items.EnumerateArray()
                    .Select(i => i.TryGetProperty("sourceName", out var n) ? n.GetString() ?? "" : "")
                    .Where(n => n.Length > 0)
                    .ToList();
            }
            catch (Exception) { return null; }
        }
    }

    public override async Task<IReadOnlyList<string>> ListFiltersAsync(string source)
    {
        if (Execute is null || string.IsNullOrWhiteSpace(source) || source.Contains('%')) return [];
        try
        {
            var args = new Dictionary<string, string>
            {
                ["request"] = "GetSourceFilterList",
                ["data"] = JsonSerializer.Serialize(new { sourceName = source.Trim() }),
            };
            await Execute("obs.raw", args, CancellationToken.None);
            if (!args.TryGetValue("var:obsResponse", out var json) || string.IsNullOrWhiteSpace(json)) return [];
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("filters", out var filters) || filters.ValueKind != JsonValueKind.Array) return [];
            return filters.EnumerateArray()
                .Select(f => f.TryGetProperty("filterName", out var n) ? n.GetString() ?? "" : "")
                .Where(n => n.Length > 0)
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    sealed class Listener(ObsLink link) : ObsListener
    {
        public override void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string studio, string websocket)
        {
            link.Execute = execute;
            link.Version = studio.Length > 0 ? $"OBS {studio}, WebSocket {websocket}" : $"WebSocket {websocket}";
            link.Connected(studio.Length > 0 ? $"{link.Address}, OBS {studio}" : link.Address);
            _ = link.KeepLinksAsync(TimeSpan.FromSeconds(1.5));
        }
        public override void Ended() => link.Execute = null;
        public override void Scene(string name) => link.Scene = name;
        public override void Items(IReadOnlyList<string> sources) => link.Items = sources;
        public override void Scenes(IReadOnlyList<string> scenes) => link.Scenes = scenes;
        public override void NestedScenes(IReadOnlyDictionary<string, IReadOnlyList<string>> children, bool known)
        {
            link.NestedScenes = children;
            link.NestingKnown = known;
            link.NestingReported = true;
        }
        public override void Audio(IReadOnlyList<ObsAudioInput> inputs) => link.Audio = inputs.Select(ToSource).ToList();
        public override void AudioInput(ObsAudioInput input) => link.ChangeAudio(ToSource(input));
        public override void Meters(string input, float left, float right)
        {
            link.Meters.Set(input, left, right);
            link.Host.AudioLevels.Feed(link.Name, input, left, right);
        }
        public override void Inputs(IReadOnlyList<string> inputs) => link.Inputs = inputs;
        public override void Streaming(bool on) => link.Streaming = on ? "Live" : "Off";
        public override void Recording(bool on) => link.Recording = on ? "Recording" : "Off";
        public override void Running(bool stream, TimeSpan time)
        {
            if (stream) link.StreamingSince = DateTime.UtcNow - time;
            else link.RecordingSince = DateTime.UtcNow - time;
        }
        public override Task Emit(string type, Dictionary<string, object?> data) => link.Emit("obs", type, data);
        public override void Log(string text) => link.Log(text);
        public override void LogError(string text) => link.LogError(text);
    }
}
