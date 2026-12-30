using System.Globalization;
using System.Text.RegularExpressions;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>VTube Studio steps: hotkeys, expressions, models, moving and tinting the model.</summary>
public sealed class VTubeStudioStep(VTubeStudio? vts, string kind) : IStepHandler
{
    public const string Area = "VTube Studio";
    static readonly string[] States = ["On", "Off"];

    public static readonly StepInfo[] Definitions =
    [
        new("vts.hotkey", Area, "Press VTube Studio hotkey", "Runs one of your model's hotkeys in VTube Studio, like an animation or a toggle.", [
            new("hotkey", "Hotkey", ArgKind.Text, true, "Its name in VTube Studio."),
        ]),
        new("vts.expression", Area, "Set VTube Studio expression", "Turns one of your model's expressions on or off.", [
            new("expression", "Expression", ArgKind.Text, true, "Its name in VTube Studio."),
            new("state", "Turn it", ArgKind.Choice, Default: "On", Choices: States),
            new("fade", "Fade (seconds)", ArgKind.Number, Default: "0.25", Help: "0 to 2.") { Min = 0, Max = 2 },
        ]),
        new("vts.model", Area, "Load VTube Studio model", "Switches VTube Studio to another of your models. VTube Studio allows one switch every 2 seconds.", [
            new("model", "Model", ArgKind.Text, true, "Its name in VTube Studio."),
        ]),
        new("vts.move", Area, "Move VTube Studio model", "Moves, turns or resizes your model. Leave a box empty to keep it as it is.", [
            new("x", "Left and right", ArgKind.Number, Help: "-1 is the left edge, 1 the right edge.") { Min = -1000, Max = 1000 },
            new("y", "Up and down", ArgKind.Number, Help: "-1 is the bottom, 1 the top.") { Min = -1000, Max = 1000 },
            new("rotation", "Turn (degrees)", ArgKind.Number) { Min = -360, Max = 360, Step = 5 },
            new("size", "Size", ArgKind.Number, Help: "-100 to 100.") { Min = -100, Max = 100, Step = 5 },
            new("seconds", "Over (seconds)", ArgKind.Number, Default: "0.5", Help: "0 to 2. 0 jumps right there.") { Min = 0, Max = 2 },
            new("relative", "Add to where it is now", ArgKind.Bool, Default: "false"),
        ]),
        new("vts.tint", Area, "Tint VTube Studio model", "Colors your model, or only the parts whose names contain a word. White puts the colors back.", [
            new("color", "Color", ArgKind.Color, true, "A hex color like #FF4076, or #FF407680 with see-through."),
            new("parts", "Parts", ArgKind.Text, false, "Empty tints the whole model. Or words in art mesh names, split by commas, like hair, eye."),
            new("mix", "Mix with scene lighting", ArgKind.Number, Default: "1", Help: "0 to 1.") { Min = 0, Max = 1 },
        ]),
        new("vts.get-model", Area, "Get VTube Studio model", "Reads the model loaded now. Sets %vtsModel%, %vtsModelLoaded%, %vtsX%, %vtsY%, %vtsRotation% and %vtsSize%.", []),
    ];

    public string Kind => kind;
    public string Summary => Definitions.First(d => d.Kind == kind).Title;
    public IEnumerable<string> Validate(Step step) => kind switch
    {
        "vts.hotkey" => BuiltInSteps.Need(step, "hotkey"),
        "vts.expression" => BuiltInSteps.Need(step, "expression"),
        "vts.model" => BuiltInSteps.Need(step, "model"),
        "vts.tint" => BuiltInSteps.Need(step, "color"),
        _ => [],
    };

    static readonly Regex Hex = new("^#?([0-9a-fA-F]{6})([0-9a-fA-F]{2})?$", RegexOptions.Compiled);

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = Summary;
        var v = vts ?? throw new StepException($"{title}: VTube Studio is not available here.");
        var ct = ctx.CancellationToken;
        Func<Task> send;
        string what;
        switch (kind)
        {
            case "vts.hotkey":
            {
                var hotkey = ctx.RequireArg(step, "hotkey").Trim();
                send = () => v.TriggerHotkeyAsync(hotkey, ct);
                what = $"the hotkey {hotkey}";
                break;
            }
            case "vts.expression":
            {
                var name = ctx.RequireArg(step, "expression").Trim();
                var on = (ctx.OptionalArg(step, "state") ?? "On").Trim().ToLowerInvariant() switch
                {
                    "on" or "" or "true" => true,
                    "off" or "false" => false,
                    var other => throw new StepException($"{title}: Turn it should be On or Off, not \"{other}\"."),
                };
                var fade = Number(step, ctx, "fade", title, 0, 2) ?? 0.25;
                send = async () => await v.ExpressionAsync(await v.ExpressionFileAsync(name, ct).ConfigureAwait(false), on, fade, ct).ConfigureAwait(false);
                what = $"the expression {name} {(on ? "on" : "off")}";
                break;
            }
            case "vts.model":
            {
                var model = ctx.RequireArg(step, "model").Trim();
                send = () => v.LoadModelAsync(model, ct);
                what = $"the model {model}";
                break;
            }
            case "vts.move":
            {
                var x = Number(step, ctx, "x", title, -1000, 1000);
                var y = Number(step, ctx, "y", title, -1000, 1000);
                var rotation = Number(step, ctx, "rotation", title, -360, 360);
                var size = Number(step, ctx, "size", title, -100, 100);
                var seconds = Number(step, ctx, "seconds", title, 0, 2) ?? 0.5;
                var relative = string.Equals(ctx.OptionalArg(step, "relative")?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
                if (x is null && y is null && rotation is null && size is null) throw new StepException($"{title}: fill in at least one of Left and right, Up and down, Turn or Size.");
                send = () => v.MoveAsync(seconds, relative, x, y, rotation, size, ct);
                what = "a model move";
                break;
            }
            case "vts.tint":
            {
                var raw = ctx.RequireArg(step, "color").Trim();
                var m = Hex.Match(raw);
                if (!m.Success) throw new StepException($"{title}: Color should be a hex color like #FF4076, not \"{raw}\".");
                var rgb = Convert.ToInt32(m.Groups[1].Value, 16);
                var alpha = m.Groups[2].Success ? Convert.ToByte(m.Groups[2].Value, 16) : (byte)255;
                var parts = (ctx.OptionalArg(step, "parts") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var mix = Number(step, ctx, "mix", title, 0, 1) ?? 1;
                send = async () =>
                {
                    var matched = await v.TintAsync((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alpha, mix, parts, ct).ConfigureAwait(false);
                    ctx.Vars["vtsTinted"] = matched;
                    if (matched == 0 && parts.Length > 0) ctx.Activity.Warn("recipe", $"{title} in {ctx.Recipe.Name}: no part of the model has {string.Join(" or ", parts)} in its name, so nothing changed color.", ctx.RunId);
                };
                what = $"a {raw} tint";
                break;
            }
            default:
                send = async () =>
                {
                    var model = await v.CurrentModelAsync(ct).ConfigureAwait(false);
                    var at = model["modelPosition"];
                    ctx.Vars["vtsModelLoaded"] = model["modelLoaded"]?.GetValue<bool>() == true;
                    ctx.Vars["vtsModel"] = model["modelName"]?.GetValue<string>() ?? "";
                    ctx.Vars["vtsModelId"] = model["modelID"]?.GetValue<string>() ?? "";
                    ctx.Vars["vtsX"] = at?["positionX"]?.GetValue<double>() ?? 0;
                    ctx.Vars["vtsY"] = at?["positionY"]?.GetValue<double>() ?? 0;
                    ctx.Vars["vtsRotation"] = at?["rotation"]?.GetValue<double>() ?? 0;
                    ctx.Vars["vtsSize"] = at?["size"]?.GetValue<double>() ?? 0;
                };
                what = "";
                break;
        }
        if (ctx.Simulated && kind != "vts.get-model")
        {
            ctx.Activity.Info("recipe", $"{title} in {ctx.Recipe.Name}: a practice run does not send {what} to VTube Studio.", ctx.RunId);
            return StepOutcome.Continue;
        }
        try { await send().ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }

    static double? Number(Step step, RunContext ctx, string name, string title, double min, double max)
    {
        var raw = ctx.OptionalArg(step, name)?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n
            : throw new StepException($"{title}: {name} should be a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}, not \"{raw}\".");
    }
}
