using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Obs;
using Cuetra.Core.Storage;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>Connections > Streamlabs Desktop: on this PC through its pipe, or on any PC through Remote Control.</summary>
public sealed class StreamlabsSettings(ShowHost host, string pipe = "slobs") : ConnectionsPage(host, "slobs.json", host.Streamlabs, "Streamlabs Desktop")
{
    public override string Subtitle => "Switch scenes, show and hide sources, mute audio and start or stop recording and streaming from recipes, and react when they change in Streamlabs Desktop. On this PC or another one.";
    protected override string LogSource => "slobs";
    public override int DefaultPort => 59650;
    public override string? SecretLabel => "Token";
    public override string SecretHint => "Only for Remote Control: Streamlabs Desktop > Settings > Remote Control, click the QR code area and copy the API token. Leave empty for Streamlabs on this PC.";
    public override string HostHint => "127.0.0.1 with no token connects straight to Streamlabs on this PC. For another PC, enter its address and the Remote Control token.";
    public override string EmptyText => "No Streamlabs Desktop connection yet. Add one to control Streamlabs from recipes and react to what happens in it.";
    public override string HelpText =>
        "On this PC: keep the address 127.0.0.1 and leave the token empty. Nothing to set up in Streamlabs. " +
        "On another PC: in Streamlabs Desktop open Settings > Remote Control, turn it on, allow remote connections, and copy the port (usually 59650) and API token here. Allow the port in that PC's firewall.";

    protected override AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet) => new StreamlabsLink(Host, profile, secret, quiet, pipe);

    /// <summary>Before named connections: slobs.json was true or false, for Streamlabs on this PC.</summary>
    protected override (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old) =>
        old.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (new ConnectionProfile { Name = "Streamlabs Desktop", Port = DefaultPort, AutoConnect = old.ValueKind == JsonValueKind.True }, null)
            : null;
}

/// <summary>
/// One Streamlabs Desktop connection on Connections > Streamlabs Desktop. The protocol lives in
/// Cuetra.Obs (StreamlabsSession), so the headless runner uses the same code; this keeps the page and Live current.
/// </summary>
internal sealed class StreamlabsLink(ShowHost host, ConnectionProfile profile, string? token, bool quiet, string pipe) : AppLink(host, profile, token, quiet)
{
    protected override string LogSource => "slobs";
    public override string ItemsLabel => "Sources in this scene";
    protected override string StepPrefix => "slobs";
    /// <summary>Streamlabs has mute and unmute, not toggle, and sends no event when audio changes, so the list is updated here.</summary>
    public override async Task ToggleMuteAsync(AudioSource source)
    {
        await RunAsync(source.Muted ? "slobs.unmute" : "slobs.mute", new() { ["input"] = source.Name });
        Audio = Audio.Select(a => a.Name == source.Name ? a with { Muted = !source.Muted } : a).ToList();
    }
    public override string Address => StreamlabsSession.AddressOf(Profile, Secret);
    protected override string Describe(Exception ex) => StreamlabsSession.Describe(ex, Profile, Secret);
    protected override Task SessionAsync(CancellationToken ct) => new StreamlabsSession(Profile, Secret, new LinkListener(this, "slobs"), pipe).RunAsync(ct);
}
