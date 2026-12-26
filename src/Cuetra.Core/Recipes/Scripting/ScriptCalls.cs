using System.Text.Json.Nodes;
using Cuetra.Core.Chat;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>
/// What running code can ask Cuetra for when it needs an answer back or must skip %variable%
/// filling: global variables, Activity lines, chat sent exactly as written, and running recipes.
/// Streamer.bot style scripts reach these through CPH (docs/scripting.md). Simulated runs change
/// nothing outside the run, and say in Activity what they would have done.
/// </summary>
internal static class ScriptCalls
{
    public static async Task<JsonNode?> RunAsync(string fn, JsonObject args, RunContext ctx)
    {
        string Text(string key) => (string?)args[key] ?? "";
        bool Flag(string key, bool fallback) => args[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

        switch (fn)
        {
            case "global.get":
                return Globals(ctx).GetGlobal(Name(Text("name")))?.Value;

            case "global.set":
            {
                var name = Name(Text("name"));
                var value = (string?)args["value"];
                if (ctx.Simulated)
                {
                    ctx.Activity.Info("variable", $"[simulated] would set global.{name} = {Preview(value)}", ctx.RunId, simulated: true);
                    return null;
                }
                if (value is null) Globals(ctx).DeleteGlobal(name);
                else Globals(ctx).SetGlobal(name, value, Flag("persisted", true), ctx.RunId);
                return null;
            }

            case "global.unset":
            {
                var name = Name(Text("name"));
                if (ctx.Simulated) ctx.Activity.Info("variable", $"[simulated] would remove global.{name}", ctx.RunId, simulated: true);
                else Globals(ctx).DeleteGlobal(name);
                return null;
            }

            case "log":
            {
                var line = $"{ctx.Recipe.Name}: {Text("text")}";
                switch (Text("level"))
                {
                    case "warn": ctx.Activity.Warn("recipe.code", line, ctx.RunId, simulated: ctx.Simulated); break;
                    case "error": ctx.Activity.Error("recipe.code", line, ctx.RunId, simulated: ctx.Simulated); break;
                    default: ctx.Activity.Info("recipe.code", line, ctx.RunId, simulated: ctx.Simulated); break;
                }
                return null;
            }

            case "chat.send":
            {
                (string Platform, string Channel)? simulatedTarget = ctx.Simulated ? ("twitch", "simulated") : null;
                var target = ctx.Chat.DefaultTarget ?? simulatedTarget
                    ?? throw new StepException("CPH.SendMessage: Cuetra is not in a chat yet. Sign in to Twitch on the Connections page.");
                var options = new SendOptions(Flag("useBot", true), Flag("fallback", true));
                var result = await ctx.Chat.SendAsync(target.Platform, target.Channel, Text("text"), null, ctx.Simulated, ctx.CancellationToken, ctx.RunId, options).ConfigureAwait(false);
                if (!result.Ok) ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.SendMessage did not send: {result.Error}", ctx.RunId, simulated: ctx.Simulated);
                return result.Ok;
            }

            case "websocket.broadcast":
            {
                var who = Flag("json", true) ? "CPH.WebsocketBroadcastJson" : "CPH.WebsocketBroadcastString";
                var handler = ctx.Runtime.Steps.Find(Steps.WebSocketBroadcastStep.StepKind) as Steps.WebSocketBroadcastStep
                    ?? throw new StepException($"{who}: the WebSocket server is not available here.");
                await handler.SendAsync(ctx, Text("text"), Flag("json", true), who).ConfigureAwait(false);
                return null;
            }

            case "recipe.run":
            {
                var byId = args["id"] is not null;
                var key = byId ? Text("id") : Text("name");
                var recipe = byId
                    ? ctx.Runtime.Find(key)
                    : ctx.Runtime.Recipes.FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase))
                      ?? ctx.Runtime.Find(key);
                if (recipe is null)
                {
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.{(byId ? "RunActionById" : "RunAction")} found no recipe {(byId ? "with id" : "named")} \"{key}\".", ctx.RunId, simulated: ctx.Simulated);
                    return false;
                }
                if (Flag("wait", true))
                {
                    await ctx.Runtime.RunInlineAsync(recipe.Id, ctx).ConfigureAwait(false);
                    return true;
                }
                _ = ctx.Runtime.RunAsync(recipe.Id, new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase), simulated: ctx.Simulated);
                return true;
            }

            default:
                throw new StepException($"The code asked Cuetra for \"{fn}\", which Cuetra does not know. This is a bug in Cuetra; please report it.");
        }
    }

    static Variables.VariableStore Globals(RunContext ctx) =>
        ctx.Runtime.Variables ?? throw new StepException("Global variables are not available here.");

    static string Name(string name) =>
        Variables.VariableStore.IsValidName(name) ? name
            : throw new StepException($"\"{name}\" cannot be a global variable name. Use letters, numbers, and _ - . or :");

    static string Preview(string? value) => value is null ? "(removed)" : value.Length > 80 ? value[..80] + "..." : value;
}
