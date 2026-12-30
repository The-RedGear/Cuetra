using System.Globalization;
using System.Text.RegularExpressions;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Lumia Stream and IFTTT steps.</summary>
public sealed class LightsAndAppsStep(LightsAndApps? apps, string kind) : IStepHandler
{
    public static readonly string[] CommandTypes = ["Chat command", "Chatbot command", "Alert"];

    public static readonly StepInfo[] Definitions =
    [
        new("lumia.command", "Lumia Stream", "Send Lumia command", "Runs a command in Lumia Stream, like a light scene you made under Shortcuts, or one of its alerts.", [
            new("command", "Command", ArgKind.Text, true, "Its name in Lumia, like blue."),
            new("type", "Kind", ArgKind.Choice, Default: CommandTypes[0], Choices: CommandTypes),
        ]),
        new("lumia.color", "Lumia Stream", "Set light color", "Changes your Lumia Stream lights to a color.", [
            new("color", "Color", ArgKind.Color, true, "A hex color like #FF4076, or %variable%."),
            new("brightness", "Brightness", ArgKind.Number, Help: "0 to 100. Empty keeps the brightness Lumia uses.") { Min = 0, Max = 100 },
            new("transition", "Fade (ms)", ArgKind.Number, Default: "0", Help: "How long the change takes.") { Min = 0, Max = 60000 },
            new("duration", "For (ms)", ArgKind.Number, Default: "0", Help: "Go back to your default lights after this long. 0 keeps the color.") { Min = 0, Max = 3600000 },
            new("lights", "Lights", ArgKind.Text, false, "Empty changes every light. Or names from Lumia, split by commas."),
        ]),
        new("lumia.default", "Lumia Stream", "Lights back to default", "Sets your Lumia Stream lights back to the default state you picked in Lumia.", []),
        new("ifttt.send", "IFTTT", "Send IFTTT event", "Starts an IFTTT applet made with Webhooks, Receive a web request. Text, Value 2 and Value 3 arrive as Value1, Value2 and Value3.", [
            new("event", "Event name", ArgKind.Text, true, "The event name in your applet, like stream_live."),
            new("text", "Text", ArgKind.Text, false),
            new("value2", "Value 2", ArgKind.Text, false),
            new("value3", "Value 3", ArgKind.Text, false),
        ]),
        new("ifttt.send-json", "IFTTT", "Send IFTTT event with fields", "Starts an IFTTT applet made with Webhooks, Receive a web request with a JSON payload, with your own fields.", [
            new("event", "Event name", ArgKind.Text, true, "The event name in your applet."),
            new("fields", "Fields", ArgKind.LongText, true, "One per line, like game=%game%."),
        ]),
    ];

    public string Kind => kind;
    public string Summary => Definitions.First(d => d.Kind == kind).Title;
    public IEnumerable<string> Validate(Step step) => kind switch
    {
        "lumia.command" => BuiltInSteps.Need(step, "command"),
        "lumia.color" => BuiltInSteps.Need(step, "color"),
        "ifttt.send" => BuiltInSteps.Need(step, "event"),
        "ifttt.send-json" => BuiltInSteps.Need(step, "event").Concat(BuiltInSteps.Need(step, "fields")),
        _ => [],
    };

    static readonly Regex Hex = new("^#?([0-9a-fA-F]{6})$", RegexOptions.Compiled);

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = Summary;
        var a = apps ?? throw new StepException($"{title}: Lumia Stream and IFTTT are not available here.");
        Func<Task> send;
        string what;
        switch (kind)
        {
            case "lumia.command":
            {
                var command = ctx.RequireArg(step, "command").Trim();
                var type = (ctx.OptionalArg(step, "type") ?? CommandTypes[0]).Trim().ToLowerInvariant() switch
                {
                    "chat command" or "chat-command" or "" => "chat-command",
                    "chatbot command" or "chatbot-command" => "chatbot-command",
                    "alert" => "alert",
                    var other => throw new StepException($"{title}: Kind should be Chat command, Chatbot command or Alert, not \"{other}\"."),
                };
                send = () => a.LumiaCommandAsync(type, command, ctx.CancellationToken);
                what = $"Lumia {type.Replace('-', ' ')} {command}";
                break;
            }
            case "lumia.color":
            {
                var raw = ctx.RequireArg(step, "color").Trim();
                var hex = Hex.Match(raw) is { Success: true } m ? "#" + m.Groups[1].Value.ToUpperInvariant()
                    : throw new StepException($"{title}: Color should be a hex color like #FF4076, not \"{raw}\".");
                var brightness = Number(step, ctx, "brightness", title, 0, 100, null);
                var transition = Number(step, ctx, "transition", title, 0, 60000, 0) ?? 0;
                var duration = Number(step, ctx, "duration", title, 0, 3600000, 0) ?? 0;
                var names = ctx.OptionalArg(step, "lights")?.Trim() ?? "";
                send = async () => await a.LumiaColorAsync(hex, brightness, transition, duration, await a.FindLightsAsync(names, ctx.CancellationToken).ConfigureAwait(false), ctx.CancellationToken).ConfigureAwait(false);
                what = names.Length == 0 ? $"Lumia lights to {hex}" : $"{names} to {hex}";
                break;
            }
            case "lumia.default":
                send = () => a.LumiaDefaultAsync(ctx.CancellationToken);
                what = "Lumia lights to default";
                break;
            case "ifttt.send":
            {
                var ev = ctx.RequireArg(step, "event").Trim();
                string? v1 = ctx.OptionalArg(step, "text"), v2 = ctx.OptionalArg(step, "value2"), v3 = ctx.OptionalArg(step, "value3");
                send = () => a.IftttSendAsync(ev, v1, v2, v3, ctx.CancellationToken);
                what = $"IFTTT event {ev}";
                break;
            }
            default:
            {
                var ev = ctx.RequireArg(step, "event").Trim();
                var fields = new Dictionary<string, string>();
                foreach (var line in ctx.RequireArg(step, "fields").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = line.IndexOf('=');
                    if (eq <= 0) throw new StepException($"{title}: each field is a name, =, then the value, like game=%game%. \"{line}\" has no name.");
                    fields[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
                send = () => a.IftttSendJsonAsync(ev, fields, ctx.CancellationToken);
                what = $"IFTTT event {ev} with {fields.Count} field{(fields.Count == 1 ? "" : "s")}";
                break;
            }
        }
        if (ctx.Simulated)
        {
            ctx.Activity.Info("recipe", $"{title} in {ctx.Recipe.Name}: a practice run does not send {what}.", ctx.RunId);
            return StepOutcome.Continue;
        }
        try { await send().ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }

    static int? Number(Step step, RunContext ctx, string name, string title, int min, int max, int? fallback)
    {
        var raw = ctx.OptionalArg(step, name)?.Trim();
        if (string.IsNullOrEmpty(raw)) return fallback;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n
            : throw new StepException($"{title}: {name} should be a whole number from {min} to {max}, not \"{raw}\".");
    }
}
