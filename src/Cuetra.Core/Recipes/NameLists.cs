namespace Cuetra.Core.Recipes;

/// <summary>The kinds of things a step's text setting can name, so the step editor offers them in a list.</summary>
public enum NameList
{
    RecipeGroup, CommandGroup, Command, Queue, Global, ViewerVariable, Signal, Cooldown, CustomEvent,
    Giveaway, RequestList, Vote, Scoreboard, CreditsSection, Reward, FileWatcher, FileTail, ProcessWatcher,
    SocketClient, SocketServer, MidiOutput, VoiceCommand, CSharpStep, Voice, HeaderName, RandomRound, DailyRoll, IncomingWebhook, RewardGroup, PngExpression, PngPart, PngMove, PngAvatar, Widget, AudioInput, Scene, WindowProgram, LumiaCommand, LumiaLight, VTubeHotkey, VTubeExpression, VTubeModel,
}

/// <summary>
/// Which text settings name something you made elsewhere (a queue, a command, a giveaway, a signal),
/// so the step editor shows a dropdown of them instead of a blank box. The box still takes a new name
/// or a %variable%. Names that steps make up themselves, like signals and cooldowns, are listed from
/// the other steps that already use them.
/// </summary>
public static class NameLists
{
    /// <summary>The list a step setting picks from, or null when it is free text (a message, a viewer, a number).</summary>
    public static NameList? Of(string stepKind, string arg) => (stepKind, arg) switch
    {
        ("recipe.group.state" or "recipe.group.if", "group") => NameList.RecipeGroup,
        ("command.group.state" or "command.group.if" or "command.list", "group") => NameList.CommandGroup,
        ("command.state" or "command.if", "command") => NameList.Command,
        ("lumia.command", "command") => NameList.LumiaCommand,
        ("lumia.color", "lights") => NameList.LumiaLight,
        ("vts.hotkey", "hotkey") => NameList.VTubeHotkey,
        ("vts.expression", "expression") => NameList.VTubeExpression,
        ("vts.model", "model") => NameList.VTubeModel,
        ("voice-control.command-state", "command") => NameList.VoiceCommand,
        (_, "queue") when stepKind.StartsWith("queue.", StringComparison.Ordinal) => NameList.Queue,
        ("global.set" or "global.add" or "global.get", "name") => NameList.Global,
        ("viewer.set" or "viewer.add", "name") => NameList.ViewerVariable,
        ("signal.send" or "signal.wait", "signal") => NameList.Signal,
        ("cooldown.if" or "cooldown.reset", "name") => NameList.Cooldown,
        ("event.fire", "name") => NameList.CustomEvent,
        (_, "giveaway") when stepKind.StartsWith("giveaway.", StringComparison.Ordinal) => NameList.Giveaway,
        (_, "list") when stepKind.StartsWith("list.", StringComparison.Ordinal) => NameList.RequestList,
        (_, "vote") when stepKind.StartsWith("vote.", StringComparison.Ordinal) => NameList.Vote,
        (_, "board") when stepKind.StartsWith("score.", StringComparison.Ordinal) => NameList.Scoreboard,
        ("credits.add" or "credits.get", "section") => NameList.CreditsSection,
        ("rewards.change" or "rewards.get" or "rewards.reset-counts", "reward") => NameList.Reward,
        ("rewards.group", "group") => NameList.RewardGroup,
        ("file-watcher.state", "watcher") => NameList.FileWatcher,
        ("file-tail.state", "tail") => NameList.FileTail,
        ("process-watcher.state", "program") => NameList.ProcessWatcher,
        ("websocket-client.send" or "websocket-client.state", "client") => NameList.SocketClient,
        ("websocket-server.send" or "websocket-server.state", "server") => NameList.SocketServer,
        (_, "device") when stepKind.StartsWith("midi.", StringComparison.Ordinal) => NameList.MidiOutput,
        ("code.csharp-method", "code") => NameList.CSharpStep,
        ("ai.reply", "speakVoice") => NameList.Voice,
        ("chat.header.show" or "chat.header.done", "name") => NameList.HeaderName,
        ("random.pick", "round") => NameList.RandomRound,
        ("random.daily", "name") => NameList.DailyRoll,
        (_, "expression") when stepKind.StartsWith("pngtuber.", StringComparison.Ordinal) => NameList.PngExpression,
        (_, "part") when stepKind.StartsWith("pngtuber.", StringComparison.Ordinal) => NameList.PngPart,
        (_, "move") when stepKind.StartsWith("pngtuber.", StringComparison.Ordinal) => NameList.PngMove,
        (_, "avatar") when stepKind.StartsWith("pngtuber.", StringComparison.Ordinal) => NameList.PngAvatar,
        ("widget.turn", "widget") => NameList.Widget,
        _ => null,
    };

    /// <summary>
    /// Settings that sound like names but are typed fresh each time, so they rightly stay a text box:
    /// who a step acts on, ids that only exist while live, and values made up as you write the recipe.
    /// </summary>
    public static bool IsFreeText(string stepKind, string arg) => arg switch
    {
        "user" or "viewer" or "who" or "to" or "from" or "by" or "username" or "channel" => true,
        "into" or "saveAs" or "result" or "fallback" or "default" => true,
        "session" or "id" or "message" or "redemption" or "reservation" or "powerUp" or "buttonId" => true,
        "name" when stepKind is "set" or "foreach" or "group" or "timer.create" or "credits.add" or "pngtuber.add-expression" or "viewer.stats" or "viewer.top" or "code.python" or "code.csharp" or "code.javascript" => true,
        "trigger" or "step" or "state" => true,   // numbers in the picked recipe; Switch to and State have their own lists
        _ => false,
    };

    /// <summary>The values steps of this list already use, so names made in steps (signals, cooldowns) show too.</summary>
    public static IReadOnlyList<string> UsedIn(IEnumerable<Recipe> recipes, NameList list)
    {
        var names = new List<string>();
        foreach (var r in recipes)
            foreach (var s in All(RecipeStates.TopSteps(r)))
            {
                foreach (var (arg, value) in s.Args)
                    if (Of(s.Kind, arg) == list && value?.Trim() is { Length: > 0 } v && !v.Contains('%')) names.Add(v);
                // A Run C# step's Name is what Run a C# method picks.
                if (list == NameList.CSharpStep && s.Kind == "code.csharp" && s.Arg("name")?.Trim() is { Length: > 0 } n) names.Add(n);
            }
        return Tidy(names);
    }

    /// <summary>Names without blanks or repeats, sorted.</summary>
    public static IReadOnlyList<string> Tidy(IEnumerable<string?> names) =>
        names.Select(n => n?.Trim() ?? "").Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    static IEnumerable<Step> All(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            yield return s;
            foreach (var kids in new[] { s.Then, s.Else, s.Steps })
                if (kids is not null)
                    foreach (var k in All(kids)) yield return k;
        }
    }
}
