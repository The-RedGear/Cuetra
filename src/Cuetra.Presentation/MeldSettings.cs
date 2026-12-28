using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Obs;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Connections > Meld Studio: on this PC, or another PC with remote connections allowed.</summary>
public sealed class MeldSettings(ShowHost host, int port = 13376) : ConnectionsPage(host, "meld.json", host.Meld, "Meld Studio")
{
    public override string Subtitle => "Switch scenes, show and hide layers, mute tracks and toggle recording and streaming from recipes, and react when they change in Meld Studio. On this PC or another one.";
    protected override string LogSource => "meld";
    public override int DefaultPort => port;
    public override string? SecretLabel => null;
    public override string SecretHint => "";
    public override string HostHint => "127.0.0.1 is this PC. For Meld Studio on another PC, enter that PC's local address, like 192.168.1.20.";
    public override string EmptyText => "No Meld Studio connection yet. Add one to control Meld Studio from recipes and react to what happens in it.";
    public override string HelpText =>
        "Meld Studio listens on port 13376 and needs no password. On this PC there is nothing to set up. " +
        "On another PC: in Meld Studio open File > Preferences > Advanced, turn on Allow remote connections, and allow port 13376 in that PC's firewall.";

    protected override AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet) => new MeldLink(Host, profile, quiet);

    /// <summary>Before named connections: meld.json was true or false, for Meld on this PC.</summary>
    protected override (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old) =>
        old.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (new ConnectionProfile { Name = "Meld Studio", Port = DefaultPort, AutoConnect = old.ValueKind == JsonValueKind.True }, null)
            : null;
}

/// <summary>
/// One Meld Studio connection on Connections > Meld Studio. The protocol lives in Cuetra.Obs (MeldSession),
/// so the headless runner uses the same code; this keeps the page and Live current.
/// </summary>
internal sealed class MeldLink(ShowHost host, ConnectionProfile profile, bool quiet) : AppLink(host, profile, null, quiet)
{
    protected override string LogSource => "meld";
    public override string ItemsLabel => "Layers in this scene";
    protected override string StepPrefix => "meld";
    protected override Dictionary<string, string> OutputToggle() => new();
    public override Task ToggleMuteAsync(AudioSource source) =>
        RunAsync("meld.mute", new() { ["track"] = source.Name, ["action"] = "toggle" });
    protected override string Describe(Exception ex) => MeldSession.Describe(ex, Profile);
    protected override Task SessionAsync(CancellationToken ct) => new MeldSession(Profile, new LinkListener(this, "meld")).RunAsync(ct);
}
