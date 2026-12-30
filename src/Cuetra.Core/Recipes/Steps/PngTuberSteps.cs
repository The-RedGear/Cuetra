using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>The PNG Tuber from a recipe: expressions, talking, every setting on the page, pictures and voice looks.</summary>
internal sealed class PngTuberSteps(StepInfo info, PngTuberService? tuber, Voice.VoiceStore? voices = null) : IStepHandler
{
    const string Outputs = "Sets %pngExpression% (its name), %pngExpressionId%, %pngExpressionBefore%, %pngTalking% (true or false) and %pngTalkingFrom%. Any recipe can also read %pngExpressions%, %pngInObs% and more, see Variables.";

    /// <summary>What Change PNG Tuber setting can change.</summary>
    public static readonly string[] Settings = ["mic", "talk at", "stay open", "size", "x", "y", "move by", "hop", "hop height", "voices move the mouth", "sounds move the mouth", "sound expression"];
    public static readonly string[] ExpressionSettings = ["name", "hotkey", "go back after"];

    public static readonly StepInfo[] Definitions =
    [
        new("pngtuber.expression", "PNG Tuber", "Set PNG Tuber expression", "Switches your PNG Tuber to one of its expressions, like Happy, on every browser source. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, "Its name from the PNG Tuber page, like Happy. Variables work, like %rewardInput%.", "Happy"),
            new("seconds", "Go back after", ArgKind.Text, false, "Seconds, then back to the first expression. Empty uses the expression's own setting; 0 stays.", "")]),
        new("pngtuber.reset", "PNG Tuber", "Reset PNG Tuber expression", "Back to the first expression on the PNG Tuber page. " + Outputs, []),
        new("pngtuber.talk", "PNG Tuber", "Make PNG Tuber talk", "Opens your PNG Tuber's mouth for a while, without the mic. Handy for an alert or a bit. " + Outputs, [
            new("milliseconds", "For", ArgKind.Text, false, "Milliseconds, like 1500. Variables work.", "1500")]),
        new("pngtuber.next", "PNG Tuber", "Next PNG Tuber expression", "Steps through your expressions in page order, and round again. " + Outputs, [
            new("direction", "Which way", ArgKind.Choice, Default: "next", Choices: new[] { "next", "previous" })]),
        new("pngtuber.setting", "PNG Tuber", "Change PNG Tuber setting", "Changes any setting from the PNG Tuber page and saves it, like the mic, Talk at, size or place. " + Outputs, [
            new("setting", "Setting", ArgKind.Choice, true, "Talk at is dB (like -34), Stay open is ms, size is percent, x and y are canvas pixels, move by is x,y (like 20,-10). Switches take on, off or toggle. Sound expression takes an expression's name, empty for none.", "talk at", Settings),
            new("value", "Value", ArgKind.Text, false, "Variables work, like %rewardInput%. Start with + or - to change a number by that much, like +5. Talk at is always below 0, so -40 sets it; +5 or +-5 changes it.", "")]),
        new("pngtuber.expression-setting", "PNG Tuber", "Change PNG Tuber expression", "Renames an expression, gives it a hotkey (like Ctrl+Shift+1, empty for none) or sets its Go back after in seconds. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, "Its name, like Happy.", "Happy"),
            new("setting", "Setting", ArgKind.Choice, true, null, "hotkey", ExpressionSettings),
            new("value", "Value", ArgKind.Text, false, "Variables work.", "")]),
        new("pngtuber.add-expression", "PNG Tuber", "Add PNG Tuber expression", "Makes a new expression with this name. Give it pictures on the PNG Tuber page or with Set PNG Tuber picture. " + Outputs, [
            new("name", "Name", ArgKind.Text, true, null, "Surprised")]),
        new("pngtuber.remove-expression", "PNG Tuber", "Delete PNG Tuber expression", "Deletes an expression and its pictures. The first expression can not be deleted. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, null, "")]),
        new("pngtuber.picture", "PNG Tuber", "Set PNG Tuber picture", "Copies a picture in as an expression's Quiet or Talking picture, or takes it away when File is empty. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, false, "Empty for the first expression.", ""),
            new("when", "Picture", ArgKind.Choice, Default: "quiet", Choices: new[] { "quiet", "talking" }),
            new("file", "File", ArgKind.Text, false, "A PNG, GIF, WebP or JPEG on this PC, like C:\\Avatars\\happy.png. Variables work.", "")]),
        new("pngtuber.voice-look", "PNG Tuber", "Set PNG Tuber look for a voice", "While this voice talks, the PNG Tuber shows this expression, then goes back. Empty expression: no look of its own. " + Outputs, [
            new("voice", "Voice", ArgKind.Voice, true, "One of your voices. Takes a %variable% with a voice's name."),
            new("expression", "Expression", ArgKind.Text, false, "Like Robot. Empty for none.", "")]),
        new("pngtuber.get", "PNG Tuber", "Get PNG Tuber", "Reads your PNG Tuber. " + Outputs + " Also %pngExpressionCount%, and %pngExpressionList%, every expression's name, one a line. %pngTalkingFrom% is mic, voice, sound or test.", []),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var t = tuber ?? throw new StepException($"{info.Title}: the PNG Tuber is not available here.");
        var before = t.Avatar.FindExpression(t.Expression)?.Name ?? "";
        switch (Kind)
        {
            case "pngtuber.expression":
            {
                var name = ctx.OptionalArg(step, "expression")?.Trim() ?? "";
                if (name.Length == 0) throw new StepException("Set PNG Tuber expression: say which expression, like Happy. Check the variables it uses.");
                var found = t.Avatar.FindExpression(name)
                    ?? throw new StepException($"Set PNG Tuber expression: there is no expression called \"{name}\". The PNG Tuber page has {string.Join(", ", t.Avatar.Expressions.Select(e => e.Name))}.");
                int? seconds = null;
                var text = ctx.OptionalArg(step, "seconds")?.Trim() ?? "";
                if (text.Length > 0)
                {
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) || s < 0)
                        throw new StepException($"Set PNG Tuber expression: Go back after \"{text}\" is not a whole number of seconds.");
                    seconds = s;
                }
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would switch the PNG Tuber to {found.Name} (simulated: nothing changed).");
                else t.SetExpression(found.Id, seconds, "recipe " + ctx.Recipe.Name);
                Set(ctx, t, before, ctx.Simulated ? found.Name : null);
                break;
            }
            case "pngtuber.reset":
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would switch the PNG Tuber back to {t.Avatar.Default().Name} (simulated).");
                else t.ResetExpression("recipe " + ctx.Recipe.Name);
                Set(ctx, t, before, ctx.Simulated ? t.Avatar.Default().Name : null);
                break;
            case "pngtuber.talk":
            {
                var text = ctx.OptionalArg(step, "milliseconds")?.Trim() ?? "";
                var ms = 1500;
                if (text.Length > 0 && (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms) || ms <= 0))
                    throw new StepException($"Make PNG Tuber talk: \"{text}\" is not a number of milliseconds, like 1500.");
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would open the PNG Tuber's mouth for {ms} ms (simulated).");
                else t.TalkFor(ms);
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.next":
            {
                var list = t.Avatar.Expressions;
                var at = list.FindIndex(e => e.Id == t.PickedExpression);
                var step1 = string.Equals(ctx.OptionalArg(step, "direction")?.Trim(), "previous", StringComparison.OrdinalIgnoreCase) ? -1 : 1;
                var to = list[((Math.Max(at, 0) + step1) % list.Count + list.Count) % list.Count];
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would switch the PNG Tuber to {to.Name} (simulated).");
                else t.SetExpression(to.Id, by: "recipe " + ctx.Recipe.Name);
                Set(ctx, t, before, ctx.Simulated ? to.Name : null);
                break;
            }
            case "pngtuber.setting":
                ChangeSetting(t, step, ctx);
                Set(ctx, t, before, null);
                break;
            case "pngtuber.expression-setting":
            {
                var e = Find(t, ctx.OptionalArg(step, "expression"));
                var setting = (ctx.OptionalArg(step, "setting") ?? "").Trim().ToLowerInvariant();
                var value = (ctx.OptionalArg(step, "value") ?? "").Trim();
                if (ctx.Simulated) { ToolSteps.Say(ctx, $"Would set {e.Name}'s {setting} to \"{value}\" (simulated)."); Set(ctx, t, before, null); break; }
                switch (setting)
                {
                    case "name":
                        if (value.Length == 0) throw new StepException($"{info.Title}: a name can not be empty.");
                        if (t.Avatar.FindExpression(value) is { } taken && taken != e) throw new StepException($"{info.Title}: there is already an expression called {value}.");
                        e.Name = value;
                        t.Save();
                        break;
                    case "hotkey":
                        if (t.SetHotkey(e, value) is { } problem) throw new StepException($"{info.Title}: {problem}");
                        break;
                    case "go back after":
                        e.BackAfterSeconds = Whole(value, "Go back after", 0, 86400);
                        t.Save();
                        break;
                    default: throw new StepException($"{info.Title}: pick a setting: {string.Join(", ", ExpressionSettings)}.");
                }
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.add-expression":
            {
                var name = (ctx.OptionalArg(step, "name") ?? "").Trim();
                if (name.Length == 0) throw new StepException($"{info.Title}: give it a name.");
                if (t.Avatar.FindExpression(name) is not null) throw new StepException($"{info.Title}: there is already an expression called {name}.");
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would add the expression {name} (simulated).");
                else if (t.AddExpression(name) is null) throw new StepException($"{info.Title}: there are already {PngTuberService.MostExpressions} expressions. Delete one first.");
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.remove-expression":
            {
                var e = Find(t, ctx.OptionalArg(step, "expression"));
                if (e == t.Avatar.Default()) throw new StepException($"{info.Title}: {e.Name} is the first expression, and the avatar always keeps it.");
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would delete the expression {e.Name} and its pictures (simulated).");
                else t.RemoveExpression(e.Id);
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.picture":
            {
                var name = ctx.OptionalArg(step, "expression")?.Trim() ?? "";
                var e = name.Length == 0 ? t.Avatar.Default() : Find(t, name);
                var when = string.Equals(ctx.OptionalArg(step, "when")?.Trim(), "talking", StringComparison.OrdinalIgnoreCase) ? PngTuberService.Talking : PngTuberService.Quiet;
                var file = (ctx.OptionalArg(step, "file") ?? "").Trim().Trim('"');
                if (ctx.Simulated) { ToolSteps.Say(ctx, file.Length == 0 ? $"Would take away {e.Name}'s {when} picture (simulated)." : $"Would use {file} as {e.Name}'s {when} picture (simulated)."); Set(ctx, t, before, null); break; }
                if (file.Length == 0) t.RemovePicture(e.Id, when);
                else
                {
                    var said = t.AddPicture(e.Id, when, file);
                    if (!said.StartsWith("Added", StringComparison.Ordinal)) throw new StepException($"{info.Title}: {said}");
                }
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.voice-look":
            {
                var voiceName = (ctx.OptionalArg(step, "voice") ?? "").Trim();
                var store = voices ?? throw new StepException($"{info.Title}: voices are not available here.");
                var voice = store.All.FirstOrDefault(v => string.Equals(v.Name, voiceName, StringComparison.OrdinalIgnoreCase) || string.Equals(v.Id, voiceName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new StepException($"{info.Title}: there is no voice called \"{voiceName}\" on Voice > Voices.");
                var name = ctx.OptionalArg(step, "expression")?.Trim() ?? "";
                var e = name.Length == 0 ? null : Find(t, name);
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would give {voice.Name} {(e is null ? "no look of its own" : "the look " + e.Name)} (simulated).");
                else t.SetLook(voice.Id, e?.Id ?? "");
                Set(ctx, t, before, null);
                break;
            }
            case "pngtuber.get":
                Set(ctx, t, before, null);
                ctx.Vars["pngExpressionCount"] = t.Avatar.Expressions.Count;
                ctx.Vars["pngExpressionList"] = string.Join("\n", t.Avatar.Expressions.Select(e => e.Name));
                break;
        }
        return Task.FromResult(StepOutcome.Continue);
    }

    PngExpression Find(PngTuberService t, string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new StepException($"{info.Title}: say which expression, like Happy. Check the variables it uses.");
        return t.Avatar.FindExpression(n)
            ?? throw new StepException($"{info.Title}: there is no expression called \"{n}\". The PNG Tuber page has {string.Join(", ", t.Avatar.Expressions.Select(e => e.Name))}.");
    }

    int Whole(string text, string what, int min, int max)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) || v < min || v > max)
            throw new StepException($"{info.Title}: {what} \"{text}\" is not a whole number from {min} to {max}.");
        return v;
    }

    /// <summary>A number, or a change to one when it starts with + or -, like +5. Kept between min and max.</summary>
    double Number(string text, double now, string what, double min, double max)
    {
        var relative = text.StartsWith('+') || (text.StartsWith('-') && what != "Talk at");
        if (!double.TryParse(relative ? text[1..] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            throw new StepException($"{info.Title}: {what} \"{text}\" is not a number.");
        if (relative) v = text[0] == '+' ? now + v : now - v;
        return Math.Clamp(v, min, max);
    }

    bool Switch(string text, bool now, string what) => text.Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "yes" or "1" => true,
        "off" or "false" or "no" or "0" => false,
        "toggle" or "" => !now,
        _ => throw new StepException($"{info.Title}: {what} takes on, off or toggle, not \"{text}\"."),
    };

    void ChangeSetting(PngTuberService t, Step step, RunContext ctx)
    {
        var setting = (ctx.OptionalArg(step, "setting") ?? "").Trim().ToLowerInvariant();
        var value = (ctx.OptionalArg(step, "value") ?? "").Trim();
        if (!Settings.Contains(setting)) throw new StepException($"{info.Title}: pick a setting: {string.Join(", ", Settings)}.");
        if (ctx.Simulated) { ToolSteps.Say(ctx, $"Would set the PNG Tuber's {setting} to \"{value}\" (simulated: nothing saved)."); return; }
        var a = t.Avatar;
        var part = a.Main();
        switch (setting)
        {
            case "mic": a.Voice.Mic = value.Equals("Windows default", StringComparison.OrdinalIgnoreCase) ? "" : value; break;
            case "talk at": a.Voice.TalkAtDb = Math.Round(Number(value, a.Voice.TalkAtDb, "Talk at", -60, 0)); break;
            case "stay open": a.Voice.StayOpenMs = (int)Number(value, a.Voice.StayOpenMs, "Stay open", 0, 1000); break;
            case "size": part.Scale = Math.Round(Number(value, part.Scale * 100, "Size", 5, 1000) / 100, 3); break;
            case "x": part.X = Number(value, part.X, "x", 0, a.Width); break;
            case "y": part.Y = Number(value, part.Y, "y", 0, a.Height); break;
            case "move by":
            {
                var bits = value.Split(',', StringSplitOptions.TrimEntries);
                if (bits.Length != 2 || !double.TryParse(bits[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var dx) || !double.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var dy))
                    throw new StepException($"{info.Title}: move by takes x,y, like 20,-10, not \"{value}\".");
                part.X = Math.Clamp(part.X + dx, 0, a.Width);
                part.Y = Math.Clamp(part.Y + dy, 0, a.Height);
                break;
            }
            case "hop": a.Motion.TalkHop = Switch(value, a.Motion.TalkHop, "Hop"); break;
            case "hop height": a.Motion.HopPixels = (int)Number(value, a.Motion.HopPixels, "Hop height", 0, 200); break;
            case "voices move the mouth": a.Voice.Voices = Switch(value, a.Voice.Voices, "Voices move the mouth"); break;
            case "sounds move the mouth": a.Voice.Sounds = Switch(value, a.Voice.Sounds, "Sounds move the mouth"); break;
            case "sound expression": a.Voice.SoundExpression = value.Length == 0 ? "" : Find(t, value).Id; break;
        }
        t.Save();
        t.CheckMic();
    }

    static void Set(RunContext ctx, PngTuberService t, string before, string? simulatedNow)
    {
        var now = simulatedNow is not null ? t.Avatar.FindExpression(simulatedNow) : t.Avatar.FindExpression(t.Expression);
        ctx.Vars["pngExpression"] = now?.Name ?? "";
        ctx.Vars["pngExpressionId"] = now?.Id ?? "";
        ctx.Vars["pngExpressionBefore"] = before;
        ctx.Vars["pngTalking"] = t.IsTalking;
        ctx.Vars["pngTalkingFrom"] = t.TalkingFrom;
    }
}
