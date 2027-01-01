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

            case "chat.reply":
            {
                (string Platform, string Channel)? simulatedTarget = ctx.Simulated ? ("twitch", "simulated") : null;
                var target = ctx.Chat.DefaultTarget ?? simulatedTarget
                    ?? throw new StepException("CPH.TwitchReplyToMessage: Cuetra is not in a chat yet. Sign in to Twitch on the Connections page.");
                var options = new SendOptions(Flag("useBot", true), Flag("fallback", true));
                var replyTo = Text("replyTo").Trim();
                var result = await ctx.Chat.SendAsync(target.Platform, target.Channel, Text("text"), replyTo.Length == 0 ? null : replyTo, ctx.Simulated, ctx.CancellationToken, ctx.RunId, options).ConfigureAwait(false);
                if (!result.Ok) ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.TwitchReplyToMessage did not send: {result.Error}", ctx.RunId, simulated: ctx.Simulated);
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
                _ = ctx.Runtime.RunAsync(recipe.Id, new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase), ctx.Practice ? ctx.Event : null, ctx.Simulated);
                return true;
            }

            case "recipe.list":
                return new JsonArray(ctx.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(r => (JsonNode)new JsonObject
                {
                    ["id"] = r.Id, ["guid"] = ScriptGuid(r.Id).ToString(), ["name"] = r.Name, ["enabled"] = r.Enabled,
                    ["group"] = r.Group ?? "", ["queue"] = r.Queue,
                }).ToArray());

            case "rewards.list":
            {
                var service = (ctx.Runtime.Steps.Find("rewards.get") as Steps.RewardInfoStep)?.Service
                    ?? throw new StepException("CPH.TwitchGetRewards needs the Rewards page, which this run does not have.");
                var list = new JsonArray();
                var listed = new HashSet<string>(StringComparer.Ordinal);
                foreach (var r in service.Rewards.Where(r => r.TwitchId is { Length: > 0 }))
                {
                    listed.Add(r.TwitchId!);
                    list.Add(new JsonObject
                    {
                        ["id"] = r.TwitchId, ["title"] = r.Name, ["group"] = r.Group ?? "", ["prompt"] = r.Prompt ?? "", ["cost"] = r.TwitchCost ?? 0,
                        ["inputRequired"] = r.AsksForText, ["color"] = r.Color ?? "", ["paused"] = r.Paused, ["enabled"] = r.Enabled, ["ours"] = true,
                    });
                }
                foreach (var r in service.TwitchOwn.Where(r => listed.Add(r.Id)))
                    list.Add(new JsonObject
                    {
                        ["id"] = r.Id, ["title"] = r.Title, ["group"] = "", ["prompt"] = r.Prompt ?? "", ["cost"] = r.Cost,
                        ["inputRequired"] = false, ["color"] = r.Color ?? "", ["paused"] = r.Paused, ["enabled"] = r.Enabled, ["ours"] = r.Manageable,
                    });
                return list;
            }

            case "viewer.set":
            case "viewer.get":
            case "viewer.unset":
            {
                var store = ctx.Runtime.Variables ?? throw new StepException("Viewer variables are not available here.");
                var who = Text("method");
                if (who.Length == 0) who = "SetTwitchUserVarById";
                var name = Text("name").Trim();
                if (!Variables.VariableStore.IsValidName(name))
                    throw new StepException($"CPH.{who}: \"{name}\" cannot be a variable name. Use letters, numbers, and _ - . or :");
                var platform = Text("platform") is { Length: > 0 } p ? p : "twitch";
                var id = Text("userId").Trim();
                var login = Text("login").Trim().TrimStart('@').ToLowerInvariant();
                if (id.Length == 0 && login.Length == 0) throw new StepException($"CPH.{who}: the user is empty.");
                if (id.Length == 0)
                {
                    // A login: find the viewer's id from what Cuetra has seen
                    id = store.ViewerVariables.FirstOrDefault(v => v.Platform == platform && string.Equals(v.Login, login, StringComparison.OrdinalIgnoreCase))?.UserId
                        ?? ctx.Runtime.Points.FindByLogin(platform, login)?.UserId ?? "";
                    if (id.Length == 0)
                    {
                        if (fn == "viewer.get") return null;
                        if (fn == "viewer.unset") return false;
                        throw new StepException($"CPH.{who}: Cuetra has not seen {login} in chat yet, so it does not know who that is. Use the ById version with their user id.");
                    }
                }
                var key = new Points.ViewerKey(platform, id);
                if (fn == "viewer.get") return store.GetViewer(key, name)?.Value;
                if (fn == "viewer.unset")
                {
                    if (ctx.Simulated)
                    {
                        ctx.Activity.Info("variable", $"[simulated] would remove {name} for {(login.Length > 0 ? login : "viewer " + id)}", ctx.RunId, simulated: true);
                        return store.GetViewer(key, name) is not null;
                    }
                    return store.DeleteViewer(key, name);
                }
                var value = (string?)args["value"] ?? "";
                if (ctx.Simulated)
                {
                    ctx.Activity.Info("variable", $"[simulated] would set {name} = {Preview(value)} for {(login.Length > 0 ? login : "Twitch viewer " + id)}", ctx.RunId, simulated: true);
                    return null;
                }
                store.SetViewer(key, login.Length > 0 ? login : store.GetViewer(key, name)?.Login, name, value, ctx.RunId);
                return null;
            }

            case "group.members":
            {
                var groups = ctx.Runtime.Groups ?? throw new StepException("Viewer groups are not available here.");
                var name = Text("name").Trim();
                var group = groups.Find(name);
                if (group is null)
                {
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.UsersInGroup found no viewer group \"{name}\". Make it on the Viewer Groups page.", ctx.RunId, simulated: ctx.Simulated);
                    return new JsonArray();
                }
                if (group.Role is "*" or Cuetra.Core.Events.Roles.Subscriber)
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.UsersInGroup cannot list {group.Name}: Cuetra works that group out as viewers chat, so it has no list. Use your own group from the Viewer Groups page.", ctx.RunId, simulated: ctx.Simulated);
                return new JsonArray(groups.MembersOf(group.Name).Select(m => (JsonNode)new JsonObject
                {
                    ["id"] = m.UserId, ["type"] = m.Platform, ["login"] = m.Login, ["name"] = m.Login,
                }).ToArray());
            }

            case "command.counter":
            {
                var what = Text("action");
                var who = what switch { "get" => "CommandGetCounter", "reset" => "CommandResetCounter", _ => "CommandResetAllUserCounters" };
                var command = Text("command").Trim();
                var found = ctx.Runtime.Recipes.SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && IsCommand(t, command)).Select(t => (Recipe: r, Trigger: t))).FirstOrDefault();
                if (found.Trigger is null)
                    throw new StepException($"CPH.{who}: there is no command {command}. Use its Streamer.bot id (for imported commands) or the command as typed in chat, like !hello.");
                if (what == "get") return ctx.Runtime.TimesUsed(found.Recipe.Id, found.Trigger);
                if (ctx.Simulated)
                {
                    ctx.Activity.Info("recipe.code", $"[simulated] would reset {(what == "reset" ? "the use count" : "every viewer's use count")} of {found.Trigger.Command}", ctx.RunId, simulated: true);
                    return null;
                }
                if (what == "reset") ctx.Runtime.SetTimesUsed(found.Recipe.Id, found.Trigger, 0);
                else ctx.Runtime.ResetUserCounts(found.Recipe.Id, found.Trigger);
                return null;
            }

            case "tts.speak":
            {
                var queue = (ctx.Runtime.Steps.Find("tts.speak") as Steps.SpeechStep)?.Queue
                    ?? throw new StepException("CPH.TtsSpeak: speech is not available here.");
                var message = Text("message");
                var filter = Flag("filter", false);
                if (filter && queue.FiltersWords?.Invoke() != true)
                {
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.TtsSpeak was asked to filter bad words, but no word rule in Moderation is on for Voice, so it was not read aloud. Turn one on, or pass false to read it.", ctx.RunId, simulated: ctx.Simulated);
                    return 1;
                }
                if (ctx.Simulated)
                {
                    ctx.Activity.Info("voice", $"[simulated] would say: {Preview(message)}", ctx.RunId, simulated: true);
                    return 0;
                }
                string? Var(string key) => ctx.Vars.TryGetValue(key, out var v) && v?.ToString() is { Length: > 0 } s ? s : null;
                try
                {
                    var alias = Text("voice").Trim();
                    var said = queue.Speak(new Voice.SpeechAsk(message, alias.Length == 0 ? null : alias, Var("user") ?? Var("userName"), Var("platform"), $"CPH.TtsSpeak in {ctx.Recipe.Name}", From: Voice.SpeechFrom.Script));
                    return filter && said.Status == Voice.SpeechStatus.Skipped ? 1 : 0;
                }
                catch (InvalidOperationException ex)
                {
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.TtsSpeak did not speak: {ex.Message}", ctx.RunId);
                    return 1;
                }
            }

            case "discord.webhook":
            {
                var hooks = (ctx.Runtime.Steps.Find("discord.send") as Steps.DiscordStep)?.Hooks
                    ?? throw new StepException("CPH.DiscordPostTextToWebhook: Discord is not available here.");
                var message = Text("content");
                if (ctx.Simulated)
                {
                    ctx.Activity.Info("recipe.code", $"[simulated] would post to a Discord webhook: {Preview(message)}", ctx.RunId, simulated: true);
                    return "";
                }
                try
                {
                    var id = await hooks.SendToAddressAsync(Text("url"), message, (string?)args["username"], (string?)args["avatar"], Flag("tts", false), ctx.CancellationToken).ConfigureAwait(false);
                    ctx.Activity.Info("recipe.code", $"{ctx.Recipe.Name}: posted to a Discord webhook.", ctx.RunId);
                    return id;
                }
                catch (InvalidOperationException ex)
                {
                    ctx.Activity.Warn("recipe.code", $"{ctx.Recipe.Name}: CPH.DiscordPostTextToWebhook did not post: {ex.Message}", ctx.RunId);
                    return null;
                }
            }

            default:
                throw new StepException($"The code asked Cuetra for \"{fn}\", which Cuetra does not know. This is a bug in Cuetra; please report it.");
        }
    }

    /// <summary>
    /// A recipe's id as a Guid, for scripts that expect Streamer.bot's ActionData.Id. A recipe id
    /// that is already a Guid stays as it is; any other gets a fixed one made from it.
    /// </summary>
    internal static Guid ScriptGuid(string recipeId) =>
        Guid.TryParse(recipeId, out var g) ? g : new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("cuetra-recipe:" + recipeId)));

    static bool IsCommand(Trigger t, string command) =>
        string.Equals(t.StreamerBotId, command, StringComparison.OrdinalIgnoreCase)
        || string.Equals(t.Command, command, StringComparison.OrdinalIgnoreCase)
        || t.Aliases?.Any(a => string.Equals(a, command, StringComparison.OrdinalIgnoreCase)) == true;

    static Variables.VariableStore Globals(RunContext ctx) =>
        ctx.Runtime.Variables ?? throw new StepException("Global variables are not available here.");

    static string Name(string name) =>
        Variables.VariableStore.IsValidName(name) ? name
            : throw new StepException($"\"{name}\" cannot be a global variable name. Use letters, numbers, and _ - . or :");

    static string Preview(string? value) => value is null ? "(removed)" : value.Length > 80 ? value[..80] + "..." : value;
}
