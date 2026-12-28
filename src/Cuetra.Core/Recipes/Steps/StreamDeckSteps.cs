using System.Globalization;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Streamer.bot's Stream Deck plugin sub-actions: Set Title, Set Background, Set State, Toggle State,
/// Set Value, Show OK and Show Alert. Each names a Button ID from the plugin. Several buttons that
/// share an ID all change. Simulated runs send nothing.
/// </summary>
internal sealed class StreamDeckSteps(StepInfo info) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new("streamdeck.set-title", "Stream Deck", "Set Title", "Sets the title of a Stream Deck button or dial. The Button ID is on the key in the Stream Deck software. Several keys with the same ID all change.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work."),
            new("title", "Title", ArgKind.Text, true, "The new title. %variables% work."),
            new("state", "State", ArgKind.Number, Default: "0", Help: "Which state of an Action Switch. 0 is Off, 1 is On.")]),
        new("streamdeck.set-background", "Stream Deck", "Set Background", "Sets the background image, color, or both, of a Stream Deck button or dial. Image can be a full path, a URL, a data URI or SVG. Color sits behind the image.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work."),
            new("image", "Image", ArgKind.Text, false, "A full path, a URL, a data URI or SVG. Leave empty to change only the color."),
            new("color", "Color", ArgKind.Text, false, "Like #333333. With an image, the image sits on this color."),
            new("state", "State", ArgKind.Number, Default: "0", Help: "Which state of an Action Switch. 0 is Off, 1 is On.")]),
        new("streamdeck.set-state", "Stream Deck", "Set State", "Sets an Action Switch (or another multi-state key) to state 0 or 1.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work."),
            new("state", "State", ArgKind.Number, Default: "0", Help: "0 or 1.")]),
        new("streamdeck.toggle-state", "Stream Deck", "Toggle State", "Flips an Action Switch between Off (0) and On (1).", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work.")]),
        new("streamdeck.set-value", "Stream Deck", "Set Value", "Sets a Status Indicator or Control Dial. +=1, -=1, *=2 and /=2 change a number. An empty value resets a sparkline.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work."),
            new("value", "Value", ArgKind.Text, false, "A number, text, +=1, -=1, *=2, /=2, or empty to reset a sparkline.")]),
        new("streamdeck.show-ok", "Stream Deck", "Show OK", "Shows a short OK mark on a Stream Deck button or dial.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work.")]),
        new("streamdeck.show-alert", "Stream Deck", "Show Alert", "Shows a short alert mark on a Stream Deck button or dial.", [
            new("buttonId", "Button ID", ArgKind.Text, true, "The ID on the Stream Deck key. %variables% work.")]),
    ];

    /// <summary>Set by ShowHost once the server exists.</summary>
    internal StreamDeckApi? Server { get; set; }

    public string Kind => info.Kind;
    public string Summary => info.Title;

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg("buttonId"))) yield return "say which Button ID, from the Stream Deck key.";
        if (Kind == "streamdeck.set-title" && string.IsNullOrWhiteSpace(step.Arg("title"))) yield return "say the new title.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var server = Server ?? throw new StepException($"{info.Title}: the Stream Deck server is not available here.");
        var buttonId = ctx.RequireArg(step, "buttonId").Trim();
        if (buttonId.Length == 0) throw new StepException($"{info.Title}: say which Button ID, from the Stream Deck key.");
        if (!server.IsRunning) throw new StepException($"{info.Title}: the Stream Deck server is off. Turn it on in Connections > Stream Deck.");
        if (server.Clients.Count == 0) throw new StepException($"{info.Title}: no Stream Deck plugin is connected. Open the Stream Deck software and check the Cuetra instance.");

        var command = new JsonObject { ["buttonId"] = buttonId };
        switch (Kind)
        {
            case "streamdeck.set-title":
                command["event"] = "setTitle";
                command["title"] = ctx.RequireArg(step, "title");
                command["state"] = State(ctx, step);
                break;
            case "streamdeck.set-background":
                command["event"] = "setBackground";
                command["color"] = ctx.OptionalArg(step, "color") ?? "";
                command["state"] = State(ctx, step);
                try { command["image"] = await StreamDeckApi.ResolveImageAsync(ctx.OptionalArg(step, "image")).ConfigureAwait(false); }
                catch (Exception ex) when (ex is ArgumentException or HttpRequestException or IOException or TaskCanceledException)
                { throw new StepException($"{info.Title}: {ex.Message}"); }
                if ((command["image"] is null || command["image"]!.ToString().Length == 0) && string.IsNullOrWhiteSpace(command["color"]?.ToString()))
                    throw new StepException($"{info.Title}: set an image, a color, or both.");
                break;
            case "streamdeck.set-state":
                command["event"] = "setState";
                command["state"] = State(ctx, step);
                break;
            case "streamdeck.toggle-state":
                command["event"] = "toggleState";
                break;
            case "streamdeck.set-value":
                command["event"] = "setValue";
                command["value"] = ctx.OptionalArg(step, "value") ?? "";
                break;
            case "streamdeck.show-ok":
                command["event"] = "showOk";
                break;
            default:
                command["event"] = "showAlert";
                break;
        }

        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would send {info.Title} to Stream Deck button {buttonId} (simulated: nothing sent).");
            return StepOutcome.Continue;
        }
        var sent = await server.SendAsync(command).ConfigureAwait(false);
        if (sent == 0) throw new StepException($"{info.Title}: the Stream Deck plugin did not get the change. Check that it is still connected.");
        ctx.Activity.Info("streamdeck", $"{info.Title} sent to Stream Deck button {buttonId}.", ctx.RunId);
        return StepOutcome.Continue;
    }

    static int State(RunContext ctx, Step step)
    {
        var text = (ctx.OptionalArg(step, "state") ?? "0").Trim();
        if (text.Length == 0) return 0;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0)
            throw new StepException($"State is \"{text}\". Use 0 or 1.");
        return n;
    }
}
