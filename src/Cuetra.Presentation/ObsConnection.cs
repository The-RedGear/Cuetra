using Cuetra.Core.Hosting;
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

    protected override Task SessionAsync(CancellationToken stop) =>
        new ObsSession(new UriBuilder("ws", Profile.Host, Profile.Port).Uri, Secret, Profile.Id, Profile.Name, Profile.Host, new Listener(this)).RunAsync(stop);

    sealed class Listener(ObsLink link) : ObsListener
    {
        public override void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string studio, string websocket)
        {
            link.Execute = execute;
            link.Version = studio.Length > 0 ? $"OBS {studio}, WebSocket {websocket}" : $"WebSocket {websocket}";
            link.Connected(studio.Length > 0 ? $"{link.Address}, OBS {studio}" : link.Address);
        }
        public override void Ended() => link.Execute = null;
        public override void Scene(string name) => link.Scene = name;
        public override void Items(IReadOnlyList<string> sources) => link.Items = sources;
        public override void Scenes(IReadOnlyList<string> scenes) => link.Scenes = scenes;
        public override void Audio(IReadOnlyList<(string Name, bool Muted)> inputs) => link.Audio = inputs.Select(i => new AudioSource(i.Name, i.Muted)).ToList();
        public override void Streaming(bool on) => link.Streaming = on ? "Live" : "Off";
        public override void Recording(bool on) => link.Recording = on ? "Recording" : "Off";
        public override Task Emit(string type, Dictionary<string, object?> data) => link.Emit("obs", type, data);
        public override void Log(string text) => link.Log(text);
        public override void LogError(string text) => link.LogError(text);
    }
}
