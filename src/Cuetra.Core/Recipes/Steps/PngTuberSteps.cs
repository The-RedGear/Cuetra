using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// The PNG Tuber from a recipe: avatars, expressions, talking, every setting on the page, pictures and
/// voice looks. Every step has an Avatar box: empty changes the avatar on show, a name changes that one,
/// for a browser source pinned to it.
/// </summary>
internal sealed class PngTuberSteps(StepInfo info, PngTuberAvatars? tubers, Voice.VoiceStore? voices = null) : IStepHandler
{
    /// <summary>The Avatar box every PNG Tuber step has, last.</summary>
    static readonly ArgSpec AvatarBox = new("avatar", "Avatar", ArgKind.Text, false, "Empty for the avatar on show. Or an avatar's name, like Me, cozy, for a browser source pinned to it. Variables work.", "");

    const string Outputs = "Sets %pngExpression% (its name), %pngExpressionId%, %pngExpressionBefore%, %pngTalking% (true or false) and %pngTalkingFrom%. Any recipe can also read %pngExpressions%, %pngInObs% and more, see Variables.";

    /// <summary>What Change PNG Tuber setting can change.</summary>
    public static readonly string[] Settings = ["mic", "talk at", "stay open", "size", "x", "y", "move by", "hop", "hop height", "voices move the mouth", "sounds move the mouth", "sound expression", "canvas size", "mode", "blink", "blink every", "blink shut"];
    public static readonly string[] ExpressionSettings = ["name", "hotkey", "go back after"];
    public const string AnyFilter = "any";
    public static readonly string[] FilterNames = PngFilters.Kinds.Select(k => k.Name).ToArray();

    static readonly StepInfo[] Steps =
    [
        new("pngtuber.expression", "PNG Tuber", "Set PNG Tuber expression", "Switches your PNG Tuber to one of its expressions, like Happy, on every browser source. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, "Its name from the PNG Tuber widget, like Happy. Variables work, like %rewardInput%.", "Happy"),
            new("seconds", "Go back after", ArgKind.Text, false, "Seconds, then back to the first expression. Empty uses the expression's own setting; 0 stays.", "")]),
        new("pngtuber.reset", "PNG Tuber", "Reset PNG Tuber expression", "Back to the first expression in the PNG Tuber widget. " + Outputs, []),
        new("pngtuber.talk", "PNG Tuber", "Make PNG Tuber talk", "Opens your PNG Tuber's mouth for a while, without the mic. Handy for an alert or a bit. " + Outputs, [
            new("milliseconds", "For", ArgKind.Text, false, "Milliseconds, like 1500. Variables work.", "1500")]),
        new("pngtuber.next", "PNG Tuber", "Next PNG Tuber expression", "Steps through your expressions in page order, and round again. " + Outputs, [
            new("direction", "Which way", ArgKind.Choice, Default: "next", Choices: new[] { "next", "previous" })]),
        new("pngtuber.setting", "PNG Tuber", "Change PNG Tuber setting", "Changes any setting from the PNG Tuber widget and saves it, like the mic, Talk at, size or place. " + Outputs, [
            new("setting", "Setting", ArgKind.Choice, true, "Talk at is dB (like -34), Stay open is ms, size is percent, x and y are canvas pixels, move by is x,y (like 20,-10). Switches take on, off or toggle. Sound expression takes an expression's name, empty for none. Canvas size is width x height, like 1920x1080. Mode is simple or parts. Blink is a switch, blink every is seconds, blink shut is ms.", "talk at", Settings),
            new("value", "Value", ArgKind.Text, false, "Variables work, like %rewardInput%. Start with + or - to change a number by that much, like +5. Talk at is always below 0, so -40 sets it; +5 or +-5 changes it.", "")]),
        new("pngtuber.expression-setting", "PNG Tuber", "Change PNG Tuber expression", "Renames an expression, gives it a hotkey (like Ctrl+Shift+1, empty for none) or sets its Go back after in seconds. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, "Its name, like Happy.", "Happy"),
            new("setting", "Setting", ArgKind.Choice, true, null, "hotkey", ExpressionSettings),
            new("value", "Value", ArgKind.Text, false, "Variables work.", "")]),
        new("pngtuber.add-expression", "PNG Tuber", "Add PNG Tuber expression", "Makes a new expression with this name. Give it pictures in the PNG Tuber widget or with Set PNG Tuber picture. " + Outputs, [
            new("name", "Name", ArgKind.Text, true, null, "Surprised")]),
        new("pngtuber.remove-expression", "PNG Tuber", "Delete PNG Tuber expression", "Deletes an expression and its pictures. The first expression can not be deleted. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, true, null, "")]),
        new("pngtuber.picture", "PNG Tuber", "Set PNG Tuber picture", "Copies a picture in as an expression's Neutral, Talking or Blink picture, or takes it away when File is empty. " + Outputs, [
            new("expression", "Expression", ArgKind.Text, false, "Empty for the first expression.", ""),
            new("when", "Picture", ArgKind.Choice, Default: "neutral", Choices: new[] { "neutral", "talking", "blink" }, Help: "Quiet works too, from older recipes."),
            new("file", "File", ArgKind.Text, false, "A PNG, GIF, WebP or JPEG on this PC, like C:\\Avatars\\happy.png. Variables work.", "")]),
        new("pngtuber.voice-look", "PNG Tuber", "Set PNG Tuber look for a voice", "While this voice talks, the PNG Tuber shows this expression, then goes back. Empty expression: no look of its own. " + Outputs, [
            new("voice", "Voice", ArgKind.Voice, true, "One of your voices. Takes a %variable% with a voice's name."),
            new("expression", "Expression", ArgKind.Text, false, "Like Robot. Empty for none.", "")]),
        new("pngtuber.part-show", "PNG Tuber", "Show or hide PNG Tuber part", "Shows or hides one part of a parts avatar on every browser source, like a hat or a waving hand, until Cuetra restarts. Sets %pngPart% and %pngPartShown% (true or false).", [
            new("part", "Part", ArgKind.Text, true, "Its name from the PNG Tuber widget, like Hat. Variables work.", "Hat"),
            new("show", "Do", ArgKind.Choice, Default: "toggle", Choices: new[] { "show", "hide", "toggle" })]),
        new("pngtuber.part-picture", "PNG Tuber", "Set PNG Tuber part picture", "Copies a picture in as one part's Neutral, Talking or Blink picture for an expression, or takes it out of the slot when File is empty. Sets %pngPart%.", [
            new("part", "Part", ArgKind.Text, true, "Like Mouth.", "Mouth"),
            new("expression", "Expression", ArgKind.Text, false, "Empty for the first expression.", ""),
            new("when", "Picture", ArgKind.Choice, Default: "neutral", Choices: new[] { "neutral", "talking", "blink" }, Help: "Quiet works too, from older recipes."),
            new("file", "File", ArgKind.Text, false, "A PNG, GIF, WebP or JPEG on this PC. Variables work.", "")]),
        new("pngtuber.part-place", "PNG Tuber", "Move PNG Tuber part", "Moves, sizes or turns one part and saves. Empty boxes stay as they are. Start with + or - to change by that much, like +20. Sets %pngPart%, %pngPartX%, %pngPartY%, %pngPartSize% and %pngPartTurn%.", [
            new("part", "Part", ArgKind.Text, true, "Like Hat.", "Hat"),
            new("x", "X", ArgKind.Text, false, "Canvas pixels for a top part, or from its group's turning point.", ""),
            new("y", "Y", ArgKind.Text, false, null, ""),
            new("size", "Size", ArgKind.Text, false, "Percent, 100 is the picture's own size.", ""),
            new("turn", "Turn", ArgKind.Text, false, "Degrees, clockwise.", "")]),
        new("pngtuber.move-play", "PNG Tuber", "Play PNG Tuber move", "Plays one of your moves, like Wave, on every browser source. Sets %pngMove%.", [
            new("move", "Move", ArgKind.Text, true, "Its name from the PNG Tuber widget, like Wave. Variables work.", "Wave"),
            new("loop", "Play", ArgKind.Choice, Default: "as set", Choices: new[] { "as set", "once", "loop" }, Help: "As set uses the move's own Loop switch.")]),
        new("pngtuber.move-stop", "PNG Tuber", "Stop PNG Tuber move", "Stops the move playing now, if any. Sets %pngMove% to the one it stopped.", []),
        new("pngtuber.motion", "PNG Tuber", "Set PNG Tuber motion", "Changes how a part moves while idle or while talking, and saves. Empty boxes stay as they are. Sets %pngIdleMotion% and %pngTalkMotion%.", [
            new("part", "Part", ArgKind.Text, false, "Like Hair. Empty: the whole avatar in Simple, the top part in Parts.", ""),
            new("idle", "While idle", ArgKind.Text, false, "none, breathe, float or sway. Several with commas, like float, sway. Variables work.", ""),
            new("talk", "While talking", ArgKind.Text, false, "none, bounce, shake, squash, tilt or hop. Several with commas, like squash, tilt.", ""),
            new("strength", "Strength", ArgKind.Text, false, "Percent, 0 to 200. Start with + or - to change it.", ""),
            new("speed", "Speed", ArgKind.Text, false, "1 is normal, 0.25 to 3.", "")]),
        new("pngtuber.motion-tune", "PNG Tuber", "Adjust PNG Tuber motion", "Changes one motion's own settings, like how strong Squash is or how gently Tilt starts, and saves. Empty boxes stay as they are. Sets %pngMotionStrength%, %pngMotionSpeed%, %pngMotionStart%, %pngMotionPlay% and %pngMotionEnd%.", [
            new("part", "Part", ArgKind.Text, false, "Like Hair. Empty: the whole avatar in Simple, the top part in Parts.", ""),
            new("motion", "Motion", ArgKind.Choice, true, "Breathe, float, sway, bounce, shake, squash, tilt or hop.", "squash", ["breathe", "float", "sway", "bounce", "shake", "squash", "tilt", "hop"]),
            new("strength", "Strength", ArgKind.Text, false, "Percent of the part's strength, 0 to 300. Start with + or - to change it.", ""),
            new("speed", "Speed", ArgKind.Text, false, "Times the part's speed, 0.25 to 3.", ""),
            new("start", "Start", ArgKind.Text, false, "How long a talking motion eases in, in ms, 0 to 2000. 0 starts at once.", ""),
            new("play", "Play", ArgKind.Text, false, "0 is sharp, 50 is even, 100 is gentle.", ""),
            new("end", "End", ArgKind.Text, false, "How long a talking motion settles when you stop, in ms, 0 to 2000.", "")]),
        new("pngtuber.visible", "PNG Tuber", "Show or hide PNG Tuber", "Shows or hides an avatar on stream with its show and hide animation from the page, and it stays that way after a restart. Sets %pngAvatarShown%.", [
            new("do", "Do", ArgKind.Choice, Default: "toggle", Choices: new[] { "show", "hide", "toggle" }),
            new("with", "With", ArgKind.Text, false, "As set uses the avatar's animation. Or pieces for this time only, like slide below, spin 180, fade, 500 ms, bouncy. A piece can say show only, hide only, in 300ms, out 600ms or after 100ms; hide 800 ms gives hide its own time. Pop, fade and cut work too. Variables work.", "as set")]),
        new("pngtuber.show-animation", "PNG Tuber", "Set PNG Tuber show animation", "Saves how an avatar shows and hides: pieces that play together, like slide below, spin 180, fade, 500 ms, bouncy. Sets %pngShowAnimation%.", [
            new("show", "Show with", ArgKind.Text, true, "Pieces: fade, grow, slide (below, top, left, right), spin (clockwise, counterclockwise), squish (tall, wide), blur, flip (across, over), each with a number. A time like 500 ms and a feel (even, smooth, snappy, bouncy) can go in too, and hide 800 ms gives hide its own time. A piece can say show only, hide only, in 300ms (its own show time), out 600ms (its own hide time) or after 100ms (a wait). Cut for none. Variables work.", "slide below, fade"),
            new("hide", "Hide with", ArgKind.Text, false, "Empty plays the show pieces backwards. Or its own pieces, like spin 360, grow 0. Variables work.", "")]),
        new("pngtuber.blink", "PNG Tuber", "Blink PNG Tuber", "Blinks now, or turns blinking on or off and saves. Only parts with a Blink picture blink. Sets %pngBlink%.", [
            new("do", "Do", ArgKind.Choice, Default: "blink now", Choices: new[] { "blink now", "on", "off", "toggle" })]),
        new("pngtuber.filter-add", "PNG Tuber", "Add PNG Tuber filter", "Puts a filter on your PNG Tuber on every browser source, like a red glow for a big donation. It comes off after For, or stays until a Remove PNG Tuber filters step takes it off. It is not saved, so it is gone after a restart. Sets %pngFilters%.", [
            new("part", "On", ArgKind.Text, false, "A part's name, like Body. Empty for the whole avatar. Variables work.", ""),
            new("expression", "In", ArgKind.Text, false, "An expression's name, like Angry: the filter only shows in it. Empty for every expression.", ""),
            new("kind", "Filter", ArgKind.Choice, true, null, "Glow", FilterNames),
            new("amount", "Amount", ArgKind.Text, false, "Color shift is degrees (-180 to 180), saturation, brightness and contrast are percent (100 is as is), black and white, sepia, invert and see-through are percent, blur, glow, outline and shadow are pixels. Empty uses a starting amount.", ""),
            new("color", "Color", ArgKind.Color, Help: "For glow, outline and shadow, like #FF3B30. Empty uses white for glow, black for the others."),
            new("seconds", "For", ArgKind.Text, false, "Seconds, like 3. Empty or 0: until a Remove PNG Tuber filters step takes it off.", "3")]),
        new("pngtuber.filter-remove", "PNG Tuber", "Remove PNG Tuber filters", "Takes filters off your PNG Tuber: the ones steps added, or the saved ones too. Empty boxes match any. Sets %pngFilters%.", [
            new("part", "On", ArgKind.Text, false, "A part's name, or whole avatar. Empty: any.", ""),
            new("expression", "In", ArgKind.Text, false, "An expression's name, or every expression. Empty: any.", ""),
            new("kind", "Filter", ArgKind.Choice, false, null, AnyFilter, [AnyFilter, .. FilterNames]),
            new("which", "Which", ArgKind.Choice, Default: "added by steps", Choices: new[] { "added by steps", "saved too" }, Help: "Saved too also takes them off the PNG Tuber page and saves.")]),
        new("pngtuber.filter-amount", "PNG Tuber", "Set PNG Tuber filter amount", "Changes how strong a filter is, like saturation from chat hype: the ones steps added and the saved ones, which are saved. Sets %pngFilters%.", [
            new("part", "On", ArgKind.Text, false, "A part's name. Empty for the whole avatar.", ""),
            new("expression", "In", ArgKind.Text, false, "An expression's name, or every expression. Empty: any.", ""),
            new("kind", "Filter", ArgKind.Choice, true, null, "Saturation", FilterNames),
            new("amount", "Amount", ArgKind.Text, true, "Variables work. A plain number sets it; start with + to change it by that much, like +10 or +-10.", "")]),
        new("pngtuber.get", "PNG Tuber", "Get PNG Tuber", "Reads your PNG Tuber. " + Outputs + " Also %pngExpressionCount%, and %pngExpressionList%, every expression's name, one a line. %pngTalkingFrom% is mic, voice, sound or test.", []),
    ];

    public static readonly StepInfo[] Definitions =
    [
        new("pngtuber.avatar", "PNG Tuber", "Switch PNG Tuber avatar", "Puts another of your avatars on show, on stream too: the browser source cuts or fades to it, as that avatar is set. Sets %pngAvatar% and %pngAvatarBefore%.", [
            new("to", "Switch to", ArgKind.Choice, Default: "name", Choices: new[] { "name", "next", "previous" }, Help: "Next and previous go in the order of the row in the PNG Tuber widget, and round again."),
            new("avatar", "Avatar", ArgKind.Text, false, "Its name from the PNG Tuber widget, like Me, cozy. Only for Switch to name. Variables work, like %rewardInput%.", "")]),
        .. Steps.Select(d => d with { Args = [.. d.Args, AvatarBox] }),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;
    public IEnumerable<string> Validate(Step step) => [];

    /// <summary>The avatar the Avatar box names, or the one on show when it is empty.</summary>
    PngTuberService Avatar(PngTuberAvatars all, Step step, RunContext ctx)
    {
        var name = (ctx.OptionalArg(step, "avatar") ?? "").Trim();
        return all.Find(name) ?? throw new StepException($"{info.Title}: there is no avatar called \"{name}\". Your avatars are {all.Names()}. Leave Avatar empty for the one on show.");
    }

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var all = tubers ?? throw new StepException($"{info.Title}: the PNG Tuber is not available here.");
        if (Kind == "pngtuber.avatar") { SwitchAvatar(all, step, ctx); return Task.FromResult(StepOutcome.Continue); }
        var t = Avatar(all, step, ctx);
        ctx.Vars["pngAvatar"] = t.Avatar.Name;
        var before = t.Avatar.FindExpression(t.Expression)?.Name ?? "";
        switch (Kind)
        {
            case "pngtuber.expression":
            {
                var name = ctx.OptionalArg(step, "expression")?.Trim() ?? "";
                if (name.Length == 0) throw new StepException("Set PNG Tuber expression: say which expression, like Happy. Check the variables it uses.");
                var found = t.Avatar.FindExpression(name)
                    ?? throw new StepException($"Set PNG Tuber expression: there is no expression called \"{name}\". Your avatar has {string.Join(", ", t.Avatar.Expressions.Select(e => e.Name))}.");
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
                var when = When(ctx.OptionalArg(step, "when"));
                var file = (ctx.OptionalArg(step, "file") ?? "").Trim().Trim('"');
                if (ctx.Simulated) { ToolSteps.Say(ctx, file.Length == 0 ? $"Would take away {e.Name}'s {Word(when)} picture (simulated)." : $"Would use {file} as {e.Name}'s {Word(when)} picture (simulated)."); Set(ctx, t, before, null); break; }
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
            case "pngtuber.part-show":
            {
                var part = Part(t, ctx.OptionalArg(step, "part"));
                var how = (ctx.OptionalArg(step, "show") ?? "toggle").Trim().ToLowerInvariant();
                bool? show = how switch { "show" => true, "hide" => false, "toggle" or "" => null, _ => throw new StepException($"{info.Title}: Do takes show, hide or toggle, not \"{how}\".") };
                var now = !t.IsHidden(part);
                var after = show ?? !now;
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would {(after ? "show" : "hide")} {part.Name} (simulated).");
                else t.SetPartShown(part, show, "recipe " + ctx.Recipe.Name);
                ctx.Vars["pngPart"] = part.Name;
                ctx.Vars["pngPartShown"] = ctx.Simulated ? after : !t.IsHidden(part);
                break;
            }
            case "pngtuber.part-picture":
            {
                var part = Part(t, ctx.OptionalArg(step, "part"));
                if (part.IsGroup) throw new StepException($"{info.Title}: {part.Name} is a group, so it has no pictures. Name one of its parts.");
                var name = ctx.OptionalArg(step, "expression")?.Trim() ?? "";
                var e = name.Length == 0 ? t.Avatar.Default() : Find(t, name);
                var when = When(ctx.OptionalArg(step, "when"));
                var file = (ctx.OptionalArg(step, "file") ?? "").Trim().Trim('"');
                ctx.Vars["pngPart"] = part.Name;
                if (ctx.Simulated) { ToolSteps.Say(ctx, file.Length == 0 ? $"Would take {part.Name}'s {Word(when)} picture for {e.Name} out (simulated)." : $"Would use {file} as {part.Name}'s {Word(when)} picture for {e.Name} (simulated)."); break; }
                if (file.Length == 0) t.RemovePicture(part, e.Id, when);
                else
                {
                    var said = t.AddPicture(part, e.Id, when, file);
                    if (!said.StartsWith("Added", StringComparison.Ordinal)) throw new StepException($"{info.Title}: {said}");
                }
                break;
            }
            case "pngtuber.part-place":
            {
                var part = Part(t, ctx.OptionalArg(step, "part"));
                string Box(string n) => (ctx.OptionalArg(step, n) ?? "").Trim();
                var (x, y, size, turn) = (Box("x"), Box("y"), Box("size"), Box("turn"));
                var nx = x.Length == 0 ? part.X : Number(x, part.X, "X", -100000, 100000);
                var ny = y.Length == 0 ? part.Y : Number(y, part.Y, "Y", -100000, 100000);
                var ns = size.Length == 0 ? part.Scale : Math.Round(Number(size, part.Scale * 100, "Size", 1, 10000) / 100, 4);
                var nt = turn.Length == 0 ? part.Rotation : Number(turn, part.Rotation, "Turn", -36000, 36000);
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would move {part.Name} to {nx:0.#},{ny:0.#} at {ns * 100:0}% turned {nt:0.#} degrees (simulated).");
                else { (part.X, part.Y, part.Scale, part.Rotation) = (nx, ny, ns, nt); t.Save(); }
                var c = CultureInfo.InvariantCulture;
                ctx.Vars["pngPart"] = part.Name;
                ctx.Vars["pngPartX"] = nx.ToString("0.#", c);
                ctx.Vars["pngPartY"] = ny.ToString("0.#", c);
                ctx.Vars["pngPartSize"] = (ns * 100).ToString("0", c);
                ctx.Vars["pngPartTurn"] = nt.ToString("0.#", c);
                break;
            }
            case "pngtuber.move-play":
            {
                var name = (ctx.OptionalArg(step, "move") ?? "").Trim();
                if (name.Length == 0) throw new StepException($"{info.Title}: say which move, like Wave. Check the variables it uses.");
                var m = t.Avatar.FindMove(name) ?? throw new StepException(t.Avatar.Moves.Count == 0
                    ? $"{info.Title}: there is no move called \"{name}\". Make moves in your PNG Tuber widget on Overlays > Canvases, under the stage."
                    : $"{info.Title}: there is no move called \"{name}\". The PNG Tuber has {string.Join(", ", t.Avatar.Moves.Select(x => x.Name))}.");
                var how = (ctx.OptionalArg(step, "loop") ?? "as set").Trim().ToLowerInvariant();
                bool? loop = how switch { "once" => false, "loop" => true, "as set" or "" => null, _ => throw new StepException($"{info.Title}: Play takes as set, once or loop, not \"{how}\".") };
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would play {m.Name} (simulated).");
                else t.PlayMove(m.Id, loop, "recipe " + ctx.Recipe.Name);
                ctx.Vars["pngMove"] = m.Name;
                break;
            }
            case "pngtuber.move-stop":
                ctx.Vars["pngMove"] = t.PlayingMove?.Name ?? "";
                if (ctx.Simulated) ToolSteps.Say(ctx, "Would stop the move (simulated).");
                else t.StopMove("recipe " + ctx.Recipe.Name);
                break;
            case "pngtuber.motion":
            {
                var name = (ctx.OptionalArg(step, "part") ?? "").Trim();
                var part = name.Length == 0 ? t.Avatar.Main() : Part(t, name);
                string Box(string n) => (ctx.OptionalArg(step, n) ?? "").Trim().ToLowerInvariant();
                var (idle, talk, strength, speed) = (Box("idle"), Box("talk"), Box("strength"), Box("speed"));
                string Check(string box, string[] kinds, string label)
                {
                    if (box.Length == 0) return "";
                    var bad = PngPartMotion.Kinds(box).FirstOrDefault(k => !kinds.Contains(k));
                    if (bad is not null) throw new StepException($"{info.Title}: {label} takes {string.Join(", ", kinds)}, not \"{bad}\".");
                    return PngPartMotion.Join(PngPartMotion.Kinds(box), kinds);
                }
                (idle, talk) = (Check(idle, PngAnimate.IdleKinds, "While idle"), Check(talk, PngAnimate.TalkKinds, "While talking"));
                var m = part.Motion;
                var ni = idle.Length > 0 ? idle : m.Idle;
                var nt = talk.Length > 0 ? talk : m.Talk;
                var ns = strength.Length > 0 ? (int)Math.Round(Number(strength, m.Strength, "Strength", 0, 200)) : m.Strength;
                var np = speed.Length > 0 ? Math.Round(Number(speed, m.Speed, "Speed", 0.25, 3), 2) : m.Speed;
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would set {part.Name} to {ni} while idle and {nt} while talking, {ns}% at {np:0.##}x (simulated).");
                else { (m.Idle, m.Talk, m.Strength, m.Speed) = (ni, nt, ns, np); t.Save(); }
                ctx.Vars["pngIdleMotion"] = ni;
                ctx.Vars["pngTalkMotion"] = nt;
                break;
            }
            case "pngtuber.visible":
            {
                var how = (ctx.OptionalArg(step, "do") ?? "toggle").Trim().ToLowerInvariant();
                var now = all.IsVisible(t);
                bool want = how switch
                {
                    "show" => true,
                    "hide" => false,
                    "toggle" => !now,
                    _ => throw new StepException($"{info.Title}: Do takes show, hide or toggle, not \"{how}\"."),
                };
                var with = (ctx.OptionalArg(step, "with") ?? "as set").Trim();
                PngShowAnimation? once = null;
                if (with.Length > 0 && !with.Equals("as set", StringComparison.OrdinalIgnoreCase))
                {
                    var (parsed, problem) = PngShowAnimation.Parse(with, all.ShowAnimationOf(t));
                    once = parsed ?? throw new StepException($"{info.Title}: With: {problem}");
                    // Pieces said for showing: hiding plays them backwards.
                }
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would {(want ? "show" : "hide")} {t.Avatar.Name} on stream{(once is null ? "" : " with " + once.Text())} (simulated).");
                else all.SetVisible(t, want, "recipe", once);
                ctx.Vars["pngAvatarShown"] = want;
                break;
            }
            case "pngtuber.show-animation":
            {
                var (show, problem) = PngShowAnimation.Parse(ctx.OptionalArg(step, "show"), all.ShowAnimationOf(t));
                if (show is null) throw new StepException($"{info.Title}: Show with: {problem}");
                var hideText = (ctx.OptionalArg(step, "hide") ?? "").Trim();
                if (hideText.Length > 0)
                {
                    var (hide, hideProblem) = PngShowAnimation.Parse(hideText, show);
                    if (hide is null) throw new StepException($"{info.Title}: Hide with: {hideProblem}");
                    show.HideBackwards = false;
                    show.HidePieces = hide.Pieces;
                }
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would set how {t.Avatar.Name} shows to {show.Text()} (simulated).");
                else all.SetShowAnimation(t, show);
                ctx.Vars["pngShowAnimation"] = show.Text();
                break;
            }
            case "pngtuber.motion-tune":
            {
                var name = (ctx.OptionalArg(step, "part") ?? "").Trim();
                var part = name.Length == 0 ? t.Avatar.Main() : Part(t, name);
                var kind = (ctx.OptionalArg(step, "motion") ?? "").Trim().ToLowerInvariant();
                if (!PngAnimate.IdleKinds.Contains(kind) && !PngAnimate.TalkKinds.Contains(kind) || kind == "none")
                    throw new StepException($"{info.Title}: Motion takes breathe, float, sway, bounce, shake, squash, tilt or hop, not \"{kind}\".");
                string Box(string n) => (ctx.OptionalArg(step, n) ?? "").Trim();
                var now = part.Motion.Tune(kind);
                double Pick(string box, double was, string label, double low, double high) => Box(box) is { Length: > 0 } v ? Number(v, was, label, low, high) : was;
                var strength = (int)Math.Round(Pick("strength", now.Strength, "Strength", 0, PngMotionTune.MostStrength));
                var speed = Math.Round(Pick("speed", now.Speed, "Speed", 0.25, 3), 2);
                var start = (int)Math.Round(Pick("start", now.InMs, "Start", 0, PngMotionTune.MostEaseMs));
                var play = (int)Math.Round(Pick("play", now.Play, "Play", 0, 100));
                var end = (int)Math.Round(Pick("end", now.OutMs, "End", 0, PngMotionTune.MostEaseMs));
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would set {part.Name}'s {kind} to {strength}% at {speed:0.##}x, start {start} ms, play {play}, end {end} ms (simulated).");
                else
                {
                    var tune = part.Motion.TuneToChange(kind);
                    (tune.Strength, tune.Speed, tune.InMs, tune.Play, tune.OutMs) = (strength, speed, start, play, end);
                    t.Save();
                }
                ctx.Vars["pngMotionStrength"] = strength;
                ctx.Vars["pngMotionSpeed"] = speed;
                ctx.Vars["pngMotionStart"] = start;
                ctx.Vars["pngMotionPlay"] = play;
                ctx.Vars["pngMotionEnd"] = end;
                break;
            }
            case "pngtuber.blink":
            {
                var how = (ctx.OptionalArg(step, "do") ?? "blink now").Trim().ToLowerInvariant();
                var b = t.Avatar.Blink;
                if (how is "blink now" or "")
                {
                    if (!ctx.Simulated) t.BlinkNow();
                    else ToolSteps.Say(ctx, "Would blink (simulated).");
                    if (!t.Avatar.AllParts().Any(x => x.Part.Variants.Any(v => v.When == PngTuberService.Blink)))
                        ToolSteps.Say(ctx, "No part has a Blink picture yet, so nothing blinks. Add one in the PNG Tuber widget.");
                }
                else
                {
                    var on = Switch(how, b.On, "Do");
                    if (ctx.Simulated) ToolSteps.Say(ctx, $"Would turn blinking {(on ? "on" : "off")} (simulated).");
                    else { b.On = on; t.Save(); }
                }
                ctx.Vars["pngBlink"] = b.On;
                break;
            }
            case "pngtuber.filter-add":
            case "pngtuber.filter-remove":
            case "pngtuber.filter-amount":
                Filters(t, step, ctx);
                break;
            case "pngtuber.get":
                Set(ctx, t, before, null);
                ctx.Vars["pngExpressionCount"] = t.Avatar.Expressions.Count;
                ctx.Vars["pngExpressionList"] = string.Join("\n", t.Avatar.Expressions.Select(e => e.Name));
                ctx.Vars["pngPartCount"] = t.Avatar.AllParts().Count();
                ctx.Vars["pngPartList"] = string.Join("\n", t.Avatar.AllParts().Select(x => x.Part.Name));
                ctx.Vars["pngHiddenParts"] = string.Join(", ", t.HiddenParts().Select(x => x.Name));
                break;
        }
        return Task.FromResult(StepOutcome.Continue);
    }

    void Filters(PngTuberService t, Step step, RunContext ctx)
    {
        string Box(string name) => (ctx.OptionalArg(step, name) ?? "").Trim();
        var remove = Kind == "pngtuber.filter-remove";
        // Remove matches any when a box is empty; the others mean the whole avatar and every expression.
        string? On(string text)
        {
            if (text.Length == 0) return remove ? null : "";
            if (text.ToLowerInvariant() is "whole" or "whole avatar" or "avatar") return "";
            if (!t.Avatar.IsParts) throw new StepException($"{info.Title}: your PNG Tuber is in Simple, so filters go on the whole avatar. Leave On empty, or switch to Parts in the PNG Tuber widget.");
            return Part(t, text).Id;
        }
        string? In(string text)
        {
            if (text.Length == 0) return remove || Kind == "pngtuber.filter-amount" ? null : "";
            if (text.ToLowerInvariant() is "every" or "every expression" or "all") return "";
            return Find(t, text).Id;
        }
        var part = On(Box("part"));
        var expression = In(Box("expression"));
        var kindText = Box("kind");
        PngFilterKind? kind = remove && (kindText.Length == 0 || kindText.Equals(AnyFilter, StringComparison.OrdinalIgnoreCase)) ? null
            : PngFilters.Kind(kindText) ?? throw new StepException($"{info.Title}: Filter takes {string.Join(", ", FilterNames)}, not \"{kindText}\".");
        string Where() => (part is null ? "" : part.Length == 0 ? " on the whole avatar" : " on " + t.Avatar.FindPart(part)!.Name)
            + (expression is { Length: > 0 } ? " in " + t.Avatar.FindExpression(expression)!.Name : "");
        switch (Kind)
        {
            case "pngtuber.filter-add":
            {
                var k = kind!;
                var amountText = Box("amount");
                var amount = amountText.Length == 0 ? k.Start : Amount(amountText, k.Start, k);
                var colorText = Box("color");
                var color = colorText.Length == 0 ? k.StartColor : PngFilters.Color(colorText) ?? throw new StepException($"{info.Title}: Color takes a color like #FF3B30, not \"{colorText}\".");
                var secondsText = Box("seconds");
                var seconds = secondsText.Length == 0 ? 0 : Number(secondsText, 0, "For", 0, 86400);
                var f = new PngFilter { Kind = k.Id, Amount = amount, Color = k.HasColor ? color : "" };
                var how = seconds > 0 ? $" for {seconds.ToString("0.##", CultureInfo.InvariantCulture)} s" : " until a step takes it off";
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would add {PngFilters.Describe(f)}{Where()}{how} (simulated).");
                else t.AddFilter(part!, expression!, f, seconds, "recipe " + ctx.Recipe.Name);
                break;
            }
            case "pngtuber.filter-remove":
            {
                var saved = string.Equals(Box("which"), "saved too", StringComparison.OrdinalIgnoreCase);
                if (ctx.Simulated) { ToolSteps.Say(ctx, $"Would take off {(kind?.Name ?? "every")} filter{Where()} (simulated)."); break; }
                var n = t.RemoveFilters(part, expression, kind?.Id, saved);
                if (n == 0) ToolSteps.Say(ctx, $"No {(kind is null ? "filter" : kind.Name + " filter")}{Where()} was on{(saved ? "" : " from a step")}, so nothing came off.");
                break;
            }
            case "pngtuber.filter-amount":
            {
                var k = kind!;
                var now = t.AddedFilters().Where(x => x.Part == part && x.Filter.Kind == k.Id).Select(x => x.Filter.Amount)
                    .Concat(t.Avatar.Filters.Where(l => string.Equals(l.Part, part, StringComparison.OrdinalIgnoreCase)).SelectMany(l => l.Filters).Where(x => PngFilters.Kind(x.Kind) == k).Select(x => x.Amount))
                    .DefaultIfEmpty(k.Neutral).First();
                var amount = Amount(Box("amount"), now, k);
                if (ctx.Simulated) { ToolSteps.Say(ctx, $"Would set {k.Name}{Where()} to {PngFilters.AmountText(new PngFilter { Kind = k.Id, Amount = amount })} (simulated)."); break; }
                if (t.SetFilterAmount(part!, expression, k.Id, amount) == 0)
                    throw new StepException($"{info.Title}: there is no {k.Name} filter{Where()}. Add one in the PNG Tuber widget or with Add PNG Tuber filter first.");
                break;
            }
        }
        ctx.Vars["pngFilters"] = t.Variable("pngFilters");
    }

    /// <summary>A filter amount: a plain number sets it, +10 or +-10 changes it. Kept in the kind's range.</summary>
    double Amount(string text, double now, PngFilterKind k)
    {
        var t = text.Trim().TrimEnd('%', '°').Replace("px", "").Trim();
        var relative = t.StartsWith('+');
        if (!double.TryParse(relative ? t[1..] : t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            throw new StepException($"{info.Title}: Amount \"{text}\" is not a number.");
        return Math.Clamp(relative ? now + v : v, k.Min, k.Max);
    }

    void SwitchAvatar(PngTuberAvatars all, Step step, RunContext ctx)
    {
        var to = (ctx.OptionalArg(step, "to") ?? "name").Trim().ToLowerInvariant();
        var before = all.Shown;
        PngTuberService target;
        switch (to)
        {
            case "next": target = all.Next(1); break;
            case "previous": target = all.Next(-1); break;
            case "name" or "":
            {
                var name = (ctx.OptionalArg(step, "avatar") ?? "").Trim();
                if (name.Length == 0) throw new StepException($"{info.Title}: say which avatar, like Me, cozy. Check the variables it uses. Your avatars are {all.Names()}.");
                target = all.Find(name) ?? throw new StepException($"{info.Title}: there is no avatar called \"{name}\". Your avatars are {all.Names()}.");
                break;
            }
            default: throw new StepException($"{info.Title}: Switch to takes name, next or previous, not \"{to}\".");
        }
        if (ctx.Simulated) ToolSteps.Say(ctx, target == before ? $"{target.Avatar.Name} is already on show (simulated)." : $"Would switch the PNG Tuber to {target.Avatar.Name} (simulated: nothing changed).");
        else if (!all.Switch(target, "recipe " + ctx.Recipe.Name)) ToolSteps.Say(ctx, $"{target.Avatar.Name} was already on show.");
        ctx.Vars["pngAvatar"] = target.Avatar.Name;
        ctx.Vars["pngAvatarBefore"] = before.Avatar.Name;
    }

    static string Word(string when) => when == PngTuberService.Talking ? "Talking" : when == PngTuberService.Blink ? "Blink" : "Neutral";

    /// <summary>neutral (or quiet, from older recipes), talking or blink.</summary>
    string When(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "talking" => PngTuberService.Talking,
        "blink" => PngTuberService.Blink,
        "neutral" or "quiet" or "" => PngTuberService.Quiet,
        var x => throw new StepException($"{info.Title}: Picture takes neutral, talking or blink, not \"{x}\"."),
    };

    PngExpression Find(PngTuberService t, string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new StepException($"{info.Title}: say which expression, like Happy. Check the variables it uses.");
        return t.Avatar.FindExpression(n)
            ?? throw new StepException($"{info.Title}: there is no expression called \"{n}\". Your avatar has {string.Join(", ", t.Avatar.Expressions.Select(e => e.Name))}.");
    }

    PngPart Part(PngTuberService t, string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new StepException($"{info.Title}: say which part, like Hat. Check the variables it uses.");
        return t.Avatar.FindPart(n)
            ?? throw new StepException($"{info.Title}: there is no part called \"{n}\". The PNG Tuber has {string.Join(", ", t.Avatar.AllParts().Select(x => x.Part.Name))}.");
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
            // Hop is the top part's talk motion now; hop height is its strength (30 pixels at 100%).
            case "hop":
                var talks = PngPartMotion.Kinds(part.Motion.Talk).Where(k => k != "hop").ToList();
                if (Switch(value, PngPartMotion.Has(part.Motion.Talk, "hop"), "Hop")) talks.Add("hop");
                part.Motion.Talk = PngPartMotion.Join(talks, PngAnimate.TalkKinds);
                break;
            case "hop height": part.Motion.Strength = (int)Math.Round(Number(value, part.Motion.Strength * 0.3, "Hop height", 0, 60) / 0.3); break;
            case "blink": a.Blink.On = Switch(value, a.Blink.On, "Blink"); break;
            case "blink every": a.Blink.EverySeconds = Math.Round(Number(value, a.Blink.EverySeconds, "Blink every", 0.5, 60), 1); break;
            case "blink shut": a.Blink.ShutMs = (int)Number(value, a.Blink.ShutMs, "Blink shut", 30, 1000); break;
            case "voices move the mouth": a.Voice.Voices = Switch(value, a.Voice.Voices, "Voices move the mouth"); break;
            case "sounds move the mouth": a.Voice.Sounds = Switch(value, a.Voice.Sounds, "Sounds move the mouth"); break;
            case "sound expression": a.Voice.SoundExpression = value.Length == 0 ? "" : Find(t, value).Id; break;
            case "canvas size":
            {
                var bits = value.ToLowerInvariant().Replace(" ", "").Split('x', ',');
                if (bits.Length != 2 || !int.TryParse(bits[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) || !int.TryParse(bits[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                    throw new StepException($"{info.Title}: canvas size takes width x height, like 1920x1080, not \"{value}\".");
                if (t.SetCanvas(w, h) is { } problem) throw new StepException($"{info.Title}: {problem}");
                return;
            }
            case "mode":
            {
                var m = value.Trim().ToLowerInvariant();
                if (m is not ("simple" or "parts")) throw new StepException($"{info.Title}: mode takes simple or parts, not \"{value}\".");
                t.SetMode(m == "parts");
                return;
            }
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
