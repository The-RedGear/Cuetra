using System.Text.Json;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// websocket.broadcast: sends a message to every app connected to Cuetra's WebSocket server (after
/// the password, when one is asked): as a General.Custom event to apps subscribed to it, as written to the rest. C# scripts reach it through
/// CPH.WebsocketBroadcastJson and CPH.WebsocketBroadcastString.
/// </summary>
internal sealed class WebSocketBroadcastStep : IStepHandler
{
    public const string StepKind = "websocket.broadcast";

    public static readonly StepInfo Info = new(StepKind, "Overlays", "Send to WebSocket apps",
        "Sends a message to every app connected to Connections > WebSocket server, like a Stream Deck plugin, a bot or your own page. Apps that listen for General.Custom (Streamer.bot pages) get it as that event; other apps get the text as written. Sets %websocketSent% to how many apps got it.",
        [
            new("message", "Message", ArgKind.LongText, true, "Like {\"score\": %score%}. Any text works; with Must be JSON on, it has to be valid JSON, and names and messages between quotes are made safe for it.", "{\"event\": \"hello\"}"),
            new("json", "Must be JSON", ArgKind.Bool, false, "On: the step fails when the message is not valid JSON, so apps that read JSON never get a broken one.", "true"),
        ]);

    /// <summary>Set by ShowHost once the server exists. Null: there is no server here (a test runtime).</summary>
    internal WebSocketApi? Server { get; set; }

    public string Kind => StepKind;
    public string Summary => Info.Title;
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var json = KitSteps.Bool(ctx, step, "json", true);
        var raw = step.Arg("message");
        if (string.IsNullOrWhiteSpace(raw)) throw new StepException($"{step.Kind} needs 'message'.");
        await SendAsync(ctx, json ? ctx.RenderJson(raw) : ctx.Render(raw), json, Info.Title).ConfigureAwait(false);
        return StepOutcome.Continue;
    }

    /// <summary>The shared part, used by the step and by the CPH methods (which pass the text raw, with no %variables% filled in).</summary>
    internal async Task<int> SendAsync(RunContext ctx, string message, bool mustBeJson, string who)
    {
        if (mustBeJson)
        {
            try { using var _ = JsonDocument.Parse(message); }
            catch (JsonException ex) { throw new StepException($"{who}: the message is not valid JSON ({ex.Message}). Check the quotes and the variables it uses."); }
        }
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would send to WebSocket apps (simulated: nothing was sent): {message}");
            Server?.ReportSimulated(message);
            ctx.Vars["websocketSent"] = 0;
            return 0;
        }
        var server = Server ?? throw new StepException($"{who}: the WebSocket server is not available here.");
        // Overlays added with Add your own hear it even when the server is off, or Streamer.bot has its port.
        var sent = await server.BroadcastAsync(message).ConfigureAwait(false);
        if (sent == 0 && !server.IsRunning)
            ctx.Activity.Warn("websocket", $"{ctx.Recipe.Name}: {who} sent nothing, because the WebSocket server is off and no overlay you added is open. Turn it on in Connections > WebSocket server.", ctx.RunId);
        ctx.Vars["websocketSent"] = sent;
        return sent;
    }
}
