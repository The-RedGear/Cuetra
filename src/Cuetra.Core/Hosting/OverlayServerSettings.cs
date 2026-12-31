using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Connections/overlay-server.json: whether other PCs on your network can load Cuetra's browser
/// sources, for OBS on a second PC. Off unless you turn it on.
/// </summary>
public sealed class OverlayServerSettings
{
    public const string FileName = "overlay-server.json";
    public bool OtherPcs { get; set; }

    /// <summary>Reads the file and applies it to the browser source server. A broken file means off, with an Activity entry.</summary>
    public static void Apply(string connections, AlertOverlay overlay, ActivityLog activity)
    {
        var path = Path.Combine(connections, FileName);
        OverlayServerSettings? s = null;
        try { s = AtomicFile.ReadJson<OverlayServerSettings>(path); }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            activity.Warn("overlay", $"Connections/{FileName} could not be read ({e.Message}). Browser sources work on this PC only until you turn Other PCs on again in the Canvas page menu, Your own pages.");
        }
        if (s?.OtherPcs != true) return;
        if (overlay.SetOtherPcs(true) is { } problem) activity.Error("overlay", problem + " Browser sources work on this PC only.");
        else activity.Info("overlay", $"Other PCs on your network can load browser sources at {overlay.Url}");
    }

    /// <summary>Turns Other PCs on or off, saves it, and says what happened.</summary>
    public static string Set(string connections, AlertOverlay overlay, ActivityLog activity, bool on, INetworkGate? gate = null)
    {
        if (overlay.SetOtherPcs(on) is { } problem)
        {
            activity.Error("overlay", problem);
            return problem + " Check that no other app uses it, then try again.";
        }
        Directory.CreateDirectory(connections);
        AtomicFile.WriteJson(Path.Combine(connections, FileName), new OverlayServerSettings { OtherPcs = on });
        var said = on
            ? overlay.NetworkAddress() is { } ip
                ? $"Other PCs on your network can load browser sources now, at {overlay.Url}. Copy the links again: they use {ip} instead of 127.0.0.1."
                    + (gate?.Check(overlay.Port) is { Blocked: true } check ? " " + check.Said : "")
                : "Other PCs are let in, but Cuetra found no network on this PC. Links still say 127.0.0.1 until it is connected."
            : "Browser sources work on this PC only again. Links say 127.0.0.1.";
        activity.Info("overlay", said);
        return said;
    }
}
