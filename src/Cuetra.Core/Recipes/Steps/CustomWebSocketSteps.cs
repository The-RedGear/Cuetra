using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Send to and switch the WebSocket clients and servers on Connections > Custom WebSockets.</summary>
internal sealed class CustomWebSocketSteps(StepInfo info, CustomWebSockets? sockets) : IStepHandler
{
    const string Where = "Connections > Custom WebSockets";

    public static readonly StepInfo[] Definitions =
    [
        new("websocket-client.send", "Network", "Send to WebSocket client", "Sends a message through one of your WebSocket clients to the app it is connected to.", [
            new("client", "Client", ArgKind.Text, true, $"Its name on {Where}."),
            new("message", "Message", ArgKind.LongText, true, "Text or JSON. Takes %variables%.")]),
        new("websocket-client.state", "Network", "Set WebSocket client state", "Connects or disconnects one of your WebSocket clients. Sets %wsClientOn%. The change lasts after a restart.", [
            new("client", "Client", ArgKind.Text, true, $"Its name on {Where}."),
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: ["on", "off", "toggle"])]),
        new("websocket-server.send", "Network", "Send to WebSocket server", "Sends a message to the apps and pages connected to one of your WebSocket servers. Sets %wsSentCount%.", [
            new("server", "Server", ArgKind.Text, true, $"Its name on {Where}."),
            new("session", "Session", ArgKind.Text, false, "Leave empty for everyone, or use %wsSessionId% to answer one."),
            new("message", "Message", ArgKind.LongText, true, "Text or JSON. Takes %variables%.")]),
        new("websocket-server.state", "Network", "Set WebSocket server state", "Starts or stops one of your WebSocket servers. Sets %wsServerOn%. The change lasts after a restart.", [
            new("server", "Server", ArgKind.Text, true, $"Its name on {Where}."),
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: ["on", "off", "toggle"])]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    bool IsClient => Kind.StartsWith("websocket-client.", StringComparison.Ordinal);
    string Key => IsClient ? "client" : "server";
    string What => IsClient ? "WebSocket client" : "WebSocket server";

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg(Key))) yield return $"say which {What}, by its name on {Where}.";
        if (Kind.EndsWith(".send", StringComparison.Ordinal) && string.IsNullOrEmpty(step.Arg("message"))) yield return "type the message to send.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var s = sockets ?? throw new StepException($"{info.Title}: WebSocket clients and servers are not available here.");
        var name = (ctx.OptionalArg(step, Key) ?? "").Trim();
        var found = (IsClient ? s.Clients.Select(c => c.Name) : s.Servers.Select(x => x.Name))
            .FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new StepException($"{info.Title}: there is no {What} called {name}. Check its name on {Where}.");
        if (Kind.EndsWith(".send", StringComparison.Ordinal))
        {
            var message = ctx.OptionalArg(step, "message") ?? "";
            if (ctx.Simulated)
            {
                ToolSteps.Say(ctx, $"Would send to the {What} {found}: {message} (simulated: nothing sent).");
                if (!IsClient) ctx.Vars["wsSentCount"] = 0;
                return StepOutcome.Continue;
            }
            try
            {
                if (IsClient) await s.SendToClientAsync(found, message, ctx.CancellationToken).ConfigureAwait(false);
                else ctx.Vars["wsSentCount"] = await s.SendToServerAsync(found, ctx.OptionalArg(step, "session"), message, ctx.CancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            return StepOutcome.Continue;
        }
        var turn = (ctx.OptionalArg(step, "turn") ?? "on").Trim().ToLowerInvariant();
        bool? on = turn switch
        {
            "on" => true, "off" => false, "toggle" => null,
            _ => throw new StepException($"{info.Title}: Turn is \"{turn}\". Use on, off or toggle."),
        };
        var running = IsClient ? s.Clients.First(c => c.Name == found).Enabled && s.ClientStatus(found) != "Off" : s.ServerRunning(found);
        var now = on ?? !running;
        if (ctx.Simulated) ToolSteps.Say(ctx, $"Would turn the {What} {found} {(now ? "on" : "off")} (simulated: nothing changed).");
        else
        {
            if (IsClient) { if (now) s.Connect(found); else s.Disconnect(found); }
            else if (now) { if (!s.StartServer(found)) throw new StepException($"{info.Title}: the WebSocket server {found} could not start. {s.ServerStatus(found)}"); }
            else s.StopServer(found);
            ctx.Runtime.Activity.Info("websocket", $"{ctx.Recipe.Name} turned the {What} {found} {(now ? "on" : "off")}.");
        }
        ctx.Vars[IsClient ? "wsClientOn" : "wsServerOn"] = now;
        return StepOutcome.Continue;
    }
}
