using System.Globalization;
using Cuetra.Core.Overlays;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Canvases from a recipe: show, hide, move and retext layers, play and stop moves, and put a canvas back as
/// it is saved. Changes show on the browser source at once and last until Cuetra restarts or a Reset canvas
/// step; the saved canvas is never changed.
/// </summary>
internal sealed class CanvasSteps(StepInfo info, CanvasStore? canvases) : IStepHandler
{
    static readonly ArgSpec CanvasBox = new("canvas", "Canvas", ArgKind.Text, true, "Its name from Overlays > Canvas, like Gameplay. Variables work.", "");
    static readonly ArgSpec LayerBox = new("layer", "Layer", ArgKind.Text, true, "Its name in the canvas's layer list, like Latest follower. Variables work.", "");
    const string Sets = "Sets %canvas% and %canvasLayer%.";

    public static readonly StepInfo[] Definitions =
    [
        new("canvas.show", "Overlays", "Show or hide canvas layer", "Shows or hides one layer of a canvas on stream, at once. " + Sets + " Also %canvasLayerShown% (true or false).",
            [CanvasBox, LayerBox, new("do", "Do", ArgKind.Choice, Default: "toggle", Choices: new[] { "show", "hide", "toggle" })]),
        new("canvas.place", "Overlays", "Move canvas layer", "Moves, sizes, turns or fades one layer of a canvas on stream, at once or eased over a time. Empty boxes stay as they are. A number sets it, and -600 is off the left edge. Start with + to change it by that much, like +200 or +-200. " + Sets + " Also %canvasLayerX%, %canvasLayerY%, %canvasLayerWidth%, %canvasLayerHeight%, %canvasLayerTurn% and %canvasLayerOpacity%.",
            [CanvasBox, LayerBox,
             new("x", "X", ArgKind.Text, false, "Canvas pixels from the left.", ""),
             new("y", "Y", ArgKind.Text, false, "Canvas pixels from the top.", ""),
             new("width", "Width", ArgKind.Text, false, null, ""),
             new("height", "Height", ArgKind.Text, false, null, ""),
             new("turn", "Turn", ArgKind.Text, false, "Degrees, clockwise.", ""),
             new("opacity", "Opacity", ArgKind.Text, false, "0 is see-through, 100 is solid.", ""),
             new("seconds", "Over", ArgKind.Text, false, "Seconds to get there, like 0.5. Empty or 0 is at once.", "0"),
             new("ease", "Ease", ArgKind.Choice, false, null, Eases.Smooth, Eases.All.ToArray())]),
        new("canvas.text", "Overlays", "Set canvas text", "Changes what a text layer of a canvas says on stream, like the newest follower's name. " + Sets,
            [CanvasBox, LayerBox, new("text", "Text", ArgKind.LongText, false, "Variables work, like New follower: %user%.", "")]),
        new("canvas.play", "Overlays", "Play canvas move", "Plays one of a canvas's moves from its start on stream, like an alert sliding in. Sets %canvas% and %canvasMove%.",
            [CanvasBox, new("move", "Move", ArgKind.Text, true, "Its name from the canvas's timeline, like Intro. Variables work.", ""),
             new("loop", "Play", ArgKind.Choice, Default: "as set", Choices: new[] { "as set", "once", "loop" }, Help: "As set uses the move's own Loop switch.")]),
        new("canvas.stop", "Overlays", "Stop canvas move", "Stops a canvas's move on stream; its layers go back to where they are without it. Sets %canvas% and %canvasMove%.",
            [CanvasBox, new("move", "Move", ArgKind.Text, false, "Its name. Empty stops every move on the canvas.", "")]),
        new("canvas.reset", "Overlays", "Reset canvas", "Puts a canvas back as you made it: every change from steps is undone and its opening moves start again. Sets %canvas%.",
            [CanvasBox]),
        new("widget.turn", "Overlays", "Turn widget on or off", "Turns a widget from Overlays > Widgets on or off, like the switch on its card: it fades out or in on its own link and on every canvas that shows it, and its page hears it. It stays that way after a restart. Sets %widget% and %widgetOn% (true or false).",
            [new("widget", "Widget", ArgKind.Text, true, "Its name from Overlays > Widgets, like Wheel. Variables work.", ""),
             new("do", "Do", ArgKind.Choice, Default: "toggle", Choices: new[] { "on", "off", "toggle" })]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var store = canvases ?? throw new StepException($"{info.Title}: canvases are not available here.");
        if (Kind == "widget.turn") return Turn(store, step, ctx);
        var name = (ctx.OptionalArg(step, "canvas") ?? "").Trim();
        if (name.Length == 0) throw new StepException($"{info.Title}: pick a canvas. Yours are {store.Names()}.");
        var canvas = store.FindByName(name);
        // A widget from the Widgets library works too, and changes it on every canvas that shows it.
        if (canvas is null && store.Widgets?.FindByName(name) is { } widget) { store = store.Widgets; canvas = widget; }
        if (canvas is null)
            throw new StepException($"{info.Title}: there is no canvas called \"{name}\". Yours are {store.Names()}{(store.Widgets is { } w && w.All.Count > 0 ? $", and widgets {w.Names()}" : "")}.");
        ctx.Vars["canvas"] = canvas.Name;
        var live = store.Live;
        switch (Kind)
        {
            case "canvas.show":
            {
                var layer = Layer(canvas, step, ctx);
                var now = live.Layer(canvas.Id, layer.Id)?.Hidden ?? layer.Hidden;
                var hide = (ctx.OptionalArg(step, "do") ?? "toggle").Trim().ToLowerInvariant() switch
                {
                    "show" => false,
                    "hide" => true,
                    "toggle" or "" => !now,
                    var other => throw new StepException($"{info.Title}: Do is show, hide or toggle, not \"{other}\"."),
                };
                live.Change(canvas.Id, layer.Id, l => { l.Hidden = hide; l.Seconds = 0; });
                ctx.Vars["canvasLayerShown"] = hide ? "false" : "true";
                Report(ctx, $"{(hide ? "Hid" : "Showed")} {layer.Name} on the {Noun(canvas)} {canvas.Name}.");
                break;
            }
            case "canvas.place":
            {
                var layer = Layer(canvas, step, ctx);
                var shown = layer.Copy();
                live.Layer(canvas.Id, layer.Id)?.ApplyTo(shown);
                double? x = Number(step, ctx, "x", "X", shown.X), y = Number(step, ctx, "y", "Y", shown.Y);
                double? w = Number(step, ctx, "width", "Width", shown.W), h = Number(step, ctx, "height", "Height", shown.H);
                double? turn = Number(step, ctx, "turn", "Turn", shown.Rotation), op = Number(step, ctx, "opacity", "Opacity", shown.Opacity * 100);
                var seconds = Number(step, ctx, "seconds", "Over", 0) ?? 0;
                if (seconds < 0 || seconds > 600) throw new StepException($"{info.Title}: Over is seconds from 0 to 600, not {seconds.ToString(CultureInfo.InvariantCulture)}.");
                var ease = (ctx.OptionalArg(step, "ease") ?? "").Trim().ToLowerInvariant();
                if (ease.Length == 0) ease = Eases.Smooth;
                if (!Eases.All.Contains(ease)) throw new StepException($"{info.Title}: Ease is one of {string.Join(", ", Eases.All)}, not \"{ease}\".");
                live.Change(canvas.Id, layer.Id, l =>
                {
                    if (x is { } vx) l.X = vx;
                    if (y is { } vy) l.Y = vy;
                    if (w is { } vw) l.W = Math.Max(1, vw);
                    if (h is { } vh) l.H = Math.Max(1, vh);
                    if (turn is { } vt) l.Rotation = vt;
                    if (op is { } vo) l.Opacity = Math.Clamp(vo / 100, 0, 1);
                    l.Seconds = seconds;
                    l.Ease = ease;
                });
                var now = layer.Copy();
                live.Layer(canvas.Id, layer.Id)!.ApplyTo(now);
                string F(double v) => Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
                ctx.Vars["canvasLayerX"] = F(now.X); ctx.Vars["canvasLayerY"] = F(now.Y);
                ctx.Vars["canvasLayerWidth"] = F(now.W); ctx.Vars["canvasLayerHeight"] = F(now.H);
                ctx.Vars["canvasLayerTurn"] = F(now.Rotation); ctx.Vars["canvasLayerOpacity"] = F(now.Opacity * 100);
                Report(ctx, $"Moved {layer.Name} on the {Noun(canvas)} {canvas.Name} to {F(now.X)}, {F(now.Y)}{(seconds > 0 ? $" over {F(seconds)} s" : "")}.");
                break;
            }
            case "canvas.text":
            {
                var layer = Layer(canvas, step, ctx);
                if (layer.Kind != CanvasKinds.Text) throw new StepException($"{info.Title}: {layer.Name} on {canvas.Name} is a {CanvasKinds.Title(layer.Kind).ToLowerInvariant()} layer, not text.");
                var text = ctx.OptionalArg(step, "text") ?? "";
                live.Change(canvas.Id, layer.Id, l => { l.Text = text; l.Seconds = 0; });
                Report(ctx, $"{layer.Name} on the {Noun(canvas)} {canvas.Name} now says \"{Short(text)}\".");
                break;
            }
            case "canvas.play":
            {
                var move = Move(canvas, step, ctx, required: true)!;
                bool? loop = (ctx.OptionalArg(step, "loop") ?? "as set").Trim().ToLowerInvariant() switch
                {
                    "as set" or "" => null,
                    "once" => false,
                    "loop" => true,
                    var other => throw new StepException($"{info.Title}: Play is as set, once or loop, not \"{other}\"."),
                };
                live.Play(canvas.Id, move.Id, loop);
                ctx.Vars["canvasMove"] = move.Name;
                Report(ctx, $"Playing the move {move.Name} on the {Noun(canvas)} {canvas.Name}.");
                break;
            }
            case "canvas.stop":
            {
                var move = Move(canvas, step, ctx, required: false);
                live.Stop(canvas.Id, move?.Id, canvas.Moves.Select(m => m.Id));
                ctx.Vars["canvasMove"] = move?.Name ?? "";
                Report(ctx, move is null ? $"Stopped every move on the {Noun(canvas)} {canvas.Name}." : $"Stopped the move {move.Name} on the {Noun(canvas)} {canvas.Name}.");
                break;
            }
            case "canvas.reset":
                live.Reset(canvas.Id);
                Report(ctx, $"Put the {Noun(canvas)} {canvas.Name} back as it is saved.");
                break;
            default:
                throw new StepException($"{info.Title}: Cuetra does not know this canvas step ({Kind}).");
        }
        return Task.FromResult(StepOutcome.Continue);
    }

    /// <summary>Turns a widget on, off or the other way, everywhere it shows.</summary>
    Task<StepOutcome> Turn(CanvasStore store, Step step, RunContext ctx)
    {
        var widgets = store.Widgets ?? throw new StepException($"{info.Title}: widgets are not available here.");
        var name = (ctx.OptionalArg(step, "widget") ?? "").Trim();
        var names = widgets.All.Count == 0 ? "none yet: make one on Overlays > Widgets" : widgets.Names();
        if (name.Length == 0) throw new StepException($"{info.Title}: pick a widget. Yours are {names}.");
        var widget = widgets.FindByName(name) ?? throw new StepException($"{info.Title}: there is no widget called \"{name}\". Yours are {names}.");
        bool? want = (ctx.OptionalArg(step, "do") ?? "toggle").Trim().ToLowerInvariant() switch
        {
            "on" or "show" => true,
            "off" or "hide" => false,
            "toggle" or "" => null,
            var other => throw new StepException($"{info.Title}: Do is on, off or toggle, not \"{other}\"."),
        };
        // A run set off by a widget turning counts on from that turn, so recipes that turn each other stop after a few.
        var chain = ctx.Event is { Type: WidgetTypes.TurnedType } ev && ev.Data.GetValueOrDefault(WidgetTypes.ChainKey) is { } c
            && int.TryParse(c.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n + 1 : 0;
        if (chain >= WidgetTypes.MaxChain)
            throw new StepException($"{info.Title}: {widget.Name} was not turned, because {WidgetTypes.MaxChain} widget turns already set each other off in a row. Check for a recipe on Widget turned on or off that turns the widget it listens to.");
        var on = ctx.Simulated ? want ?? widget.Off : widgets.SetOn(widget.Id, want, $"from the recipe {ctx.Recipe.Name}", "recipe", chain) ?? false;
        ctx.Vars["widget"] = widget.Name;
        ctx.Vars["widgetOn"] = on ? "true" : "false";
        Report(ctx, $"{(ctx.Simulated ? "Would turn" : "Turned")} the widget {widget.Name} {(on ? "on" : "off")}.");
        return Task.FromResult(StepOutcome.Continue);
    }

    CanvasLayer Layer(CanvasFile canvas, Step step, RunContext ctx)
    {
        var name = (ctx.OptionalArg(step, "layer") ?? "").Trim();
        if (name.Length == 0) throw new StepException($"{info.Title}: pick a layer of {canvas.Name}. It has {LayerNames(canvas)}.");
        var layer = canvas.Layers.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? canvas.Layers.FirstOrDefault(l => l.Id == name)
            ?? throw new StepException($"{info.Title}: the {Noun(canvas)} {canvas.Name} has no layer called \"{name}\". It has {LayerNames(canvas)}.");
        ctx.Vars["canvasLayer"] = layer.Name;
        return layer;
    }

    CanvasMove? Move(CanvasFile canvas, Step step, RunContext ctx, bool required)
    {
        var name = (ctx.OptionalArg(step, "move") ?? "").Trim();
        var names = canvas.Moves.Count == 0 ? "no moves yet: make one on its timeline" : string.Join(", ", canvas.Moves.Select(m => m.Name));
        if (name.Length == 0)
            return required ? throw new StepException($"{info.Title}: pick a move of {canvas.Name}. It has {names}.") : null;
        return canvas.Moves.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new StepException($"{info.Title}: the {Noun(canvas)} {canvas.Name} has no move called \"{name}\". It has {names}.");
    }

    static string Noun(CanvasFile c) => c.Type is null ? "canvas" : "widget";

    static string LayerNames(CanvasFile canvas) =>
        canvas.Layers.Count == 0 ? "no layers yet" : string.Join(", ", canvas.Layers.AsEnumerable().Reverse().Select(l => l.Name));

    /// <summary>A number box: empty stays (null), a number sets it (-600 is off the left edge), +n changes it by n (+-50 takes 50 away).</summary>
    double? Number(Step step, RunContext ctx, string arg, string label, double current)
    {
        var raw = (ctx.OptionalArg(step, arg) ?? "").Trim();
        if (raw.Length == 0) return null;
        var by = raw[0] == '+';
        if (!double.TryParse(by ? raw[1..] : raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
            throw new StepException($"{info.Title}: {label} is a number, like 200 or +20, not \"{raw}\".");
        return by ? current + v : v;
    }

    static string Short(string text) => text.Length <= 60 ? text : text[..57] + "...";

    void Report(RunContext ctx, string message) => ctx.Activity.Info("overlay", message, ctx.RunId, simulated: ctx.Simulated);
}
