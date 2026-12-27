using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Small core steps: read a global, clear temporary globals, read a chat word, comments, local
/// signals between recipes, UDP messages, the command list, group states and step switches.
/// </summary>
internal sealed class CoreStep(StepInfo info, ShowSwitches? switches) : IStepHandler
{
    const string IntoHelp = "The run variable to fill, without percent signs.";

    public static readonly StepInfo[] Definitions =
    [
        new("global.get", "Variables", "Get global variable", "Copies %global.name% into a run variable, with a fallback when it is not set. Sets %globalFound%.", [
            new("name", "Global", ArgKind.Text, true, "Its name without percent signs or global., like deaths."),
            new("into", "Into", ArgKind.Text, true, IntoHelp, "value"),
            new("default", "When it is not set", ArgKind.Text, false, "Used when the global does not exist. Empty leaves it empty.")]),
        new("global.clear-temp", "Variables", "Clear temporary globals", "Deletes every global set without Remember after restart, like counters for this stream only. Remembered ones stay. Sets %globalsCleared%.", []),
        new("viewer.clear-temp", "Variables", "Clear temporary viewer variables", "Deletes every viewer variable set with Remember after restart off, for every viewer, like counts for this stream only. Remembered ones stay. Sets %viewerVariablesCleared%.", []),
        new("input.get", "Variables", "Get chat word", "Copies one word of a chat command into a run variable: 0 is the first word after the command. Sets %inputFound%.", [
            new("index", "Word number", ArgKind.Number, true, "0 is the first word after the command, 1 the second.", "0") { Min = 0, Max = 100 },
            new("into", "Into", ArgKind.Text, true, IntoHelp, "word"),
            new("default", "When it is missing", ArgKind.Text, false, "Used when the viewer typed fewer words.")]),
        new("comment", "Flow", "Comment", "A note for you in the recipe. It does nothing when the recipe runs.", [
            new("text", "Comment", ArgKind.LongText, false),
            new("color", "Color", ArgKind.Text, false, "A color for this comment, like #4CC38A. Empty uses the comment color from Settings > Recipes.")]),
        new("signal.send", "Flow", "Send signal", "Wakes every recipe waiting for this signal with Wait for signal. Sets %signalWoke% to how many woke.", [
            new("signal", "Signal", ArgKind.Text, true, "Any name, like intro-done."),
            new("data", "Text to pass along", ArgKind.LongText, false, "Waiting recipes get it as %signalData%.")]),
        new("signal.wait", "Flow", "Wait for signal", "Waits until another recipe sends the signal, or the time runs out. Sets %signalReceived% (true or false) and %signalData%.", [
            new("signal", "Signal", ArgKind.Text, true, "The same name Send signal uses."),
            new("timeout", "Give up after (seconds)", ArgKind.Number, true, "1 to 600.", "30") { Min = 1, Max = 600 },
            new("stop", "Stop the recipe if it does not come", ArgKind.Bool, Default: "false")]),
        new("udp.send", "Flow", "Send UDP message", "Sends a short text message over the network, to lighting, another PC or a tool that listens for UDP. 255.255.255.255 reaches every device on your network.", [
            new("host", "Address", ArgKind.Text, true, "An IP address like 192.168.1.20, a name like localhost, or 255.255.255.255 for every device.", "255.255.255.255"),
            new("port", "Port", ArgKind.Number, true, "1 to 65535.") { Min = 1, Max = 65535 },
            new("message", "Message", ArgKind.LongText, true, "Sent as UTF-8 text, up to 8000 bytes.")]),
        new("command.list", "Recipes", "List commands", "Sets %commands% to the chat commands that are on, comma separated, and %commandCount%. Fill in a group to list only that group.", [
            new("group", "Group", ArgKind.Text, false, "A group from the Commands page. Empty lists every command."),
            new("include", "Include", ArgKind.Choice, Default: "on", Choices: ["on", "all"], Help: "on lists commands viewers can use now; all lists the ones turned off too.")]),
        new("command.group.if", "Recipes", "If command group is on", "Runs one set of steps when any command in the group is on, another when all are off. Sets %commandEnabled% and %commandCount%.", [
            new("group", "Group", ArgKind.Text, true, "The group name from the Commands page.")], StepChildren.ThenElse),
        new("recipe.group.if", "Recipes", "If recipe group is on", "Runs one set of steps when any recipe in the group is on, another when all are off. Sets %recipeEnabled% and %recipeCount%.", [
            new("group", "Group", ArgKind.Text, true, "The group name from the Recipes page.")], StepChildren.ThenElse),
        new("step.state", "Recipes", "Turn a step on or off", "Turns one step of a recipe on or off, saved like the switch in the recipe editor. Steps count from 1 at the top; 2.1 is the first step inside step 2. Sets %stepEnabled%.", [
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("step", "Step number", ArgKind.Text, true, "Like 3, or 2.1 for the first step inside step 2."),
            new("turn", "Turn", ArgKind.Choice, Default: "off", Choices: ["on", "off", "toggle"])]),
        new("step.weight", "Recipes", "Set step weight", "Changes how often a step is picked in a Random recipe, saved. A weight of 3 is picked three times as often as 1.", [
            new("recipe", "Recipe", ArgKind.Recipe, true),
            new("step", "Step number", ArgKind.Text, true, "Counting from 1 at the top."),
            new("weight", "Weight", ArgKind.Number, true, "1 to 1000.", "1") { Min = 1, Max = 1000 }]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) =>
        BuiltInSteps.Need(step, info.Args.Where(a => a.Required).Select(a => a.Name).ToArray());

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = info.Title;
        switch (Kind)
        {
            case "comment":
                return StepOutcome.Continue;
            case "global.get":
            {
                var store = ctx.Runtime.Variables ?? throw new StepException($"{title}: variables are not available here.");
                var name = ctx.RequireArg(step, "name").Trim();
                if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase)) name = name[7..];
                name = name.Trim('%');
                var found = store.GetGlobal(name);
                ctx.Vars[Into(step, ctx, title)] = found?.Value ?? ctx.OptionalArg(step, "default") ?? "";
                ctx.Vars["globalFound"] = found is not null;
                return StepOutcome.Continue;
            }
            case "global.clear-temp":
            {
                var store = ctx.Runtime.Variables ?? throw new StepException($"{title}: variables are not available here.");
                var temporary = store.Globals.Where(g => !g.Remembered).ToList();
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would delete {temporary.Count} temporary global(s) (simulated: nothing changed).");
                else foreach (var g in temporary) store.DeleteGlobal(g.Name);
                ctx.Vars["globalsCleared"] = temporary.Count;
                return StepOutcome.Continue;
            }
            case "viewer.clear-temp":
            {
                var store = ctx.Runtime.Variables ?? throw new StepException($"{title}: variables are not available here.");
                var temporary = store.ViewerVariables.Where(v => !v.Remembered).ToList();
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would delete {temporary.Count} temporary viewer variable(s) (simulated: nothing changed).");
                else foreach (var v in temporary) store.DeleteViewer(v.Viewer, v.Name);
                ctx.Vars["viewerVariablesCleared"] = temporary.Count;
                return StepOutcome.Continue;
            }
            case "input.get":
            {
                var index = Number(ctx.RequireArg(step, "index"), 0, 100, title, "the word number");
                var found = ctx.Vars.TryGetValue($"input{index}", out var word) && word is not null && word.ToString() is { Length: > 0 };
                ctx.Vars[Into(step, ctx, title)] = found ? word!.ToString() : ctx.OptionalArg(step, "default") ?? "";
                ctx.Vars["inputFound"] = found;
                return StepOutcome.Continue;
            }
            case "signal.send":
            {
                var signal = ctx.RequireArg(step, "signal").Trim();
                var woke = ctx.Simulated ? ctx.Runtime.Signals.Waiting(signal) : ctx.Runtime.Signals.Send(signal, ctx.OptionalArg(step, "data") ?? "");
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would send {signal} to {woke} waiting run(s) (simulated: nothing changed).");
                ctx.Vars["signalWoke"] = woke;
                return StepOutcome.Continue;
            }
            case "signal.wait":
            {
                var signal = ctx.RequireArg(step, "signal").Trim();
                var seconds = Number(ctx.RequireArg(step, "timeout"), 1, 600, title, "the time to wait");
                var data = await ctx.Runtime.Signals.WaitAsync(signal, TimeSpan.FromSeconds(seconds), ctx.CancellationToken).ConfigureAwait(false);
                ctx.Vars["signalReceived"] = data is not null;
                ctx.Vars["signalData"] = data ?? "";
                if (data is null)
                {
                    ToolSteps.Say(ctx, $"{title}: {signal} did not come within {seconds} seconds.");
                    if (bool.TryParse(ctx.OptionalArg(step, "stop"), out var stop) && stop) return StepOutcome.Stop;
                }
                return StepOutcome.Continue;
            }
            case "udp.send":
            {
                var host = ctx.RequireArg(step, "host").Trim();
                var port = Number(ctx.RequireArg(step, "port"), 1, 65535, title, "the port");
                var bytes = Encoding.UTF8.GetBytes(ctx.RequireArg(step, "message"));
                if (bytes.Length > 8000) throw new StepException($"{title}: the message is {bytes.Length} bytes; the most is 8000.");
                if (ctx.Simulated) { ToolSteps.Say(ctx, $"Would send {bytes.Length} bytes to {host}:{port} (simulated: nothing sent)."); return StepOutcome.Continue; }
                IPAddress address;
                if (!IPAddress.TryParse(host, out address!))
                {
                    try { address = (await Dns.GetHostAddressesAsync(host, ctx.CancellationToken).ConfigureAwait(false)).First(a => a.AddressFamily == AddressFamily.InterNetwork); }
                    catch (Exception ex) when (ex is SocketException or InvalidOperationException) { throw new StepException($"{title}: could not find the address {host}. Check the name or use an IP address."); }
                }
                using var udp = new UdpClient(address.AddressFamily) { EnableBroadcast = true };
                try { await udp.SendAsync(bytes, new IPEndPoint(address, port), ctx.CancellationToken).ConfigureAwait(false); }
                catch (SocketException ex) { throw new StepException($"{title}: Windows could not send to {host}:{port} ({ex.Message})."); }
                return StepOutcome.Continue;
            }
            case "command.list":
            {
                var group = ctx.OptionalArg(step, "group")?.Trim();
                var all = (ctx.OptionalArg(step, "include") ?? "on").Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
                var commands = ctx.Runtime.Recipes
                    .SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && !string.IsNullOrWhiteSpace(t.Command)).Select(t => (Recipe: r, Trigger: t)))
                    .Where(x => string.IsNullOrEmpty(group) || ShowSwitches.CommandGroup(group)(x.Trigger))
                    .Where(x => all || (x.Recipe.Enabled && x.Trigger.Enabled))
                    .Select(x => x.Trigger.Command!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
                if (!string.IsNullOrEmpty(group) && commands.Count == 0 && !ctx.Runtime.Recipes.Any(r => r.Triggers.Any(ShowSwitches.CommandGroup(group))))
                    throw new StepException($"{title}: no commands are in the group \"{group}\".");
                ctx.Vars["commands"] = string.Join(", ", commands);
                ctx.Vars["commandCount"] = commands.Count;
                return StepOutcome.Continue;
            }
            case "command.group.if":
            {
                var group = ctx.RequireArg(step, "group").Trim();
                var found = ctx.Runtime.Recipes.SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && ShowSwitches.CommandGroup(group)(t)).Select(t => t.Enabled && r.Enabled)).ToList();
                if (found.Count == 0) throw new StepException($"{title}: no commands are in the group \"{group}\".");
                ctx.Vars["commandEnabled"] = found.Any(x => x);
                ctx.Vars["commandCount"] = found.Count;
                return await ToolSteps.Branch(found.Any(x => x), step, ctx).ConfigureAwait(false);
            }
            case "recipe.group.if":
            {
                var group = ctx.RequireArg(step, "group").Trim();
                var found = ctx.Runtime.Recipes.Where(r => string.Equals((r.Group ?? "").Trim(), group, StringComparison.OrdinalIgnoreCase)).ToList();
                if (found.Count == 0) throw new StepException($"{title}: no recipes are in the group \"{group}\".");
                ctx.Vars["recipeEnabled"] = found.Any(r => r.Enabled);
                ctx.Vars["recipeCount"] = found.Count;
                return await ToolSteps.Branch(found.Any(r => r.Enabled), step, ctx).ConfigureAwait(false);
            }
            case "step.state":
            case "step.weight":
            {
                var s = switches ?? throw new StepException($"{title}: recipes cannot be changed here.");
                var recipe = s.FindRecipe(ctx.RequireArg(step, "recipe"), title);
                var where = ctx.RequireArg(step, "step").Trim();
                if (Kind == "step.state")
                {
                    var on = s.SetStep(recipe, where, ShowSwitches.Wanted(ctx.OptionalArg(step, "turn") ?? "off", title), ctx.Simulated, title);
                    ctx.Vars["stepEnabled"] = on;
                    ToolSteps.Say(ctx, $"{(ctx.Simulated ? "Would turn" : "Turned")} step {where} of {recipe.Name} {(on ? "on" : "off")}{(ctx.Simulated ? " (simulated: nothing changed)" : "")}.");
                }
                else
                {
                    var weight = Number(ctx.RequireArg(step, "weight"), 1, 1000, title, "the weight");
                    s.SetStepWeight(recipe, where, weight, ctx.Simulated, title);
                    if (!recipe.Random) ToolSteps.Say(ctx, $"{title}: {recipe.Name} is not a Random recipe, so the weight only counts once it is.");
                }
                return StepOutcome.Continue;
            }
        }
        throw new StepException($"Unknown step {Kind}.");
    }

    static string Into(Step step, RunContext ctx, string title)
    {
        var into = ctx.RequireArg(step, "into").Trim().Trim('%');
        if (!Variables.VariableStore.IsValidName(into)) throw new StepException($"{title}: \"{into}\" cannot be a variable name. Use letters, digits and _ - . :");
        return into;
    }

    static int Number(string text, int min, int max, string title, string what) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n : throw new StepException($"{title}: {what} must be a whole number from {min} to {max}, not \"{text}\".");
}
