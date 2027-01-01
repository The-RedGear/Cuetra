using Cuetra.Core.Events;
using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Hosting;

/// <summary>One slash command for the Chat window's list: what you type, and what it does.</summary>
public sealed record SlashCommand(string Name, string Usage, string Help, bool IsRecipe = false);

/// <summary>What a typed line did: whether it was a slash command, and what to show.</summary>
/// <summary>Quiet: a success that needs no notice above the message box, like running a recipe (Activity shows it).</summary>
public sealed record SlashResult(bool Handled, bool Ok, string Message, bool Quiet = false);

/// <summary>
/// Where a slash command came from. A simulated viewer can carry a real person's name, so a typed command
/// about someone who is in chat as a simulated viewer is only tried out. A button on a line knows which it is on.
/// </summary>
public enum SlashFrom { Typed, RealLine, SimulatedLine }

/// <summary>
/// Slash commands for the Chat window, like /title or /timeout. Each runs the same steps recipes
/// use, on every chosen platform that has the step and is connected: /title changes Twitch, YouTube
/// and Kick at once. Quick-action recipes for the chat bar are slash commands too, by their label.
/// A line that does not start with / is not a command, and // sends a plain line starting with /.
/// </summary>
public sealed class ChatSlash(ShowHost host)
{
    /// <summary>OnSomeone: its first word is the viewer or channel it acts on.</summary>
    sealed record Built(string Name, string Usage, string Help, int MinArgs, Func<string[], string, Dictionary<string, List<Step>>> Steps, bool OnSomeone = false);

    static Step S(string kind, params (string K, string V)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    static Dictionary<string, List<Step>> On(params (string Platform, Step Step)[] steps) =>
        steps.GroupBy(x => x.Platform).ToDictionary(g => g.Key, g => g.Select(x => x.Step).ToList(), StringComparer.OrdinalIgnoreCase);

    static string Seconds(string[] a, int i, string fallback) => a.Length > i && int.TryParse(a[i].TrimEnd('s'), out var n) ? n.ToString() : fallback;
    static string Rest(string[] a, int from) => string.Join(' ', a.Skip(from));

    static readonly Built[] Commands =
    [
        new("title", "/title <new title>", "Change the stream title on every chosen platform", 1, (_, all) => On(("twitch", S("twitch.title", ("title", all))), ("youtube", S("youtube.title", ("title", all))), ("kick", S("kick.title", ("title", all))))),
        new("game", "/game <category>", "Change the game or category on Twitch and Kick", 1, (_, all) => On(("twitch", S("twitch.category", ("category", all))), ("kick", S("kick.category", ("category", all))))),
        new("timeout", "/timeout <viewer> [seconds] [reason]", "Time out a viewer (10 minutes unless you say)", 1, (a, _) =>
        {
            var secs = Seconds(a, 1, "600");
            var reason = Rest(a, a.Length > 1 && int.TryParse(a[1].TrimEnd('s'), out int _) ? 2 : 1);
            var minutes = Math.Clamp((int.Parse(secs) + 59) / 60, 1, 10080).ToString();
            return On(("twitch", S("twitch.timeout", ("user", a[0]), ("seconds", secs), ("reason", reason))), ("youtube", S("youtube.timeout", ("user", a[0]), ("seconds", secs))), ("kick", S("kick.timeout", ("user", a[0]), ("minutes", minutes), ("reason", reason))));
        }, OnSomeone: true),
        new("ban", "/ban <viewer> [reason]", "Ban a viewer", 1, (a, _) => On(("twitch", S("twitch.ban", ("user", a[0]), ("reason", Rest(a, 1)))), ("youtube", S("youtube.ban", ("user", a[0]))), ("kick", S("kick.ban", ("user", a[0]), ("reason", Rest(a, 1))))), OnSomeone: true),
        new("unban", "/unban <viewer>", "Lift a ban or a timeout", 1, (a, _) => On(("twitch", S("twitch.unban", ("user", a[0]))), ("kick", S("kick.unban", ("user", a[0])))), OnSomeone: true),
        new("shoutout", "/shoutout <channel>", "Twitch's shoutout card for another channel", 1, (a, _) => On(("twitch", S("twitch.shoutout", ("channel", a[0])))), OnSomeone: true),
        new("raid", "/raid <channel>", "Raid another channel", 1, (a, _) => On(("twitch", S("twitch.raid", ("channel", a[0])))), OnSomeone: true),
        new("unraid", "/unraid", "Cancel a raid that has not gone yet", 0, (_, _) => On(("twitch", S("twitch.raid-cancel")))),
        new("announce", "/announce <message>", "A highlighted announcement in Twitch chat", 1, (_, all) => On(("twitch", S("twitch.announce", ("message", all))))),
        new("marker", "/marker [description]", "Mark this moment in your Twitch VOD", 0, (_, all) => On(("twitch", S("twitch.marker", ("description", all))))),
        new("clip", "/clip", "Clip the last moments on Twitch", 0, (_, _) => On(("twitch", S("twitch.clip")))),
        new("ad", "/ad [30-180]", "Run an ad break on Twitch", 0, (a, _) => On(("twitch", S("twitch.ad", ("length", Seconds(a, 0, "60")))))),
        new("vip", "/vip <viewer>", "Make a viewer a VIP", 1, (a, _) => On(("twitch", S("twitch.vip", ("user", a[0]), ("action", "add")))), OnSomeone: true),
        new("unvip", "/unvip <viewer>", "Take VIP away", 1, (a, _) => On(("twitch", S("twitch.vip", ("user", a[0]), ("action", "remove")))), OnSomeone: true),
        new("mod", "/mod <viewer>", "Make a viewer a moderator", 1, (a, _) => On(("twitch", S("twitch.mod", ("user", a[0]), ("action", "add")))), OnSomeone: true),
        new("unmod", "/unmod <viewer>", "Stop a viewer being a moderator", 1, (a, _) => On(("twitch", S("twitch.mod", ("user", a[0]), ("action", "remove")))), OnSomeone: true),
        new("clear", "/clear", "Empty the Chat window and clear Twitch chat for everyone. Saved chat logs stay", 0, (_, _) => On(("twitch", S("twitch.clear-chat")))),
        new("slow", "/slow [seconds]", "Slow mode on (30 seconds unless you say)", 0, (a, _) => On(("twitch", S("twitch.chat-mode", ("mode", "slow"), ("state", "on"), ("value", Seconds(a, 0, "30")))))),
        new("slowoff", "/slowoff", "Slow mode off", 0, (_, _) => On(("twitch", S("twitch.chat-mode", ("mode", "slow"), ("state", "off"))))),
        new("emoteonly", "/emoteonly", "Emote-only chat on", 0, (_, _) => On(("twitch", S("twitch.chat-mode", ("mode", "emote-only"), ("state", "on"))))),
        new("emoteonlyoff", "/emoteonlyoff", "Emote-only chat off", 0, (_, _) => On(("twitch", S("twitch.chat-mode", ("mode", "emote-only"), ("state", "off"))))),
        new("subscribers", "/subscribers", "Subscribers-only chat on", 0, (_, _) => On(("twitch", S("twitch.chat-mode", ("mode", "subscribers-only"), ("state", "on"))))),
        new("subscribersoff", "/subscribersoff", "Subscribers-only chat off", 0, (_, _) => On(("twitch", S("twitch.chat-mode", ("mode", "subscribers-only"), ("state", "off"))))),
    ];

    /// <summary>Every command for the list that opens when you type /, built-in ones first.</summary>
    public IReadOnlyList<SlashCommand> List() =>
        Commands.Select(c => new SlashCommand(c.Name, c.Usage, c.Help))
            .Append(new SlashCommand("run", "/run <recipe>", "Run one of your recipes"))
            .Concat(QuickActions.For(host.Runtime, QuickActions.Global).Select(q => new SlashCommand(Slug(q.Label), "/" + Slug(q.Label), $"{q.Label} (your recipe)", IsRecipe: true)))
            .ToList();

    /// <summary>The commands whose name starts with what was typed after the /.</summary>
    public IReadOnlyList<SlashCommand> Matching(string typed)
    {
        var word = typed.TrimStart('/').Split(' ')[0];
        return List().Where(c => c.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>A label as a command name: lower case, letters and digits only. "BRB scene" is brbscene.</summary>
    public static string Slug(string label) => new(label.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// Runs a typed line when it is a slash command. Platforms are the chats chosen in the Chat
    /// window, like twitch and youtube. Lines that are not commands come back unhandled.
    /// </summary>
    public async Task<SlashResult> RunAsync(string line, IReadOnlyCollection<string> platforms) => await RunAsync(line, platforms, null, SlashFrom.Typed).ConfigureAwait(false);

    /// <summary>For a button or menu on a chat line, which knows whether that line is simulated.</summary>
    public Task<SlashResult> RunAsync(string line, IReadOnlyCollection<string> platforms, SlashFrom from) => RunAsync(line, platforms, null, from);

    /// <summary>
    /// With <paramref name="simulateAs"/> (Simulate as a viewer is on), /run and your quick actions
    /// run as a simulation set off by that fake viewer. Every other line comes back unhandled, so it
    /// is posted as that viewer's simulated chat line.
    /// </summary>
    public Task<SlashResult> RunAsync(string line, IReadOnlyCollection<string> platforms, Actor? simulateAs) => RunAsync(line, platforms, simulateAs, SlashFrom.Typed);

    async Task<SlashResult> RunAsync(string line, IReadOnlyCollection<string> platforms, Actor? simulateAs, SlashFrom from)
    {
        line = line.Trim();
        if (!line.StartsWith('/') || line.StartsWith("//")) return new(false, true, "");
        var parts = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return new(true, false, "Type a command after the /, like /title.");
        var name = parts[0].ToLowerInvariant();
        var args = parts.Skip(1).Select(p => p.TrimStart('@')).ToArray();
        var all = string.Join(' ', parts.Skip(1));

        if (name == "run")
        {
            if (all.Length == 0) return new(true, false, "Say which recipe, like /run Hydrate.");
            var recipe = host.Runtime.Find(all) ?? host.Runtime.Recipes.FirstOrDefault(r => r.Name.Equals(all, StringComparison.OrdinalIgnoreCase));
            if (recipe is null) return new(true, false, $"There is no recipe called {all}.");
            var ran = simulateAs is null
                ? await host.Runtime.RunAsync(recipe.Id).ConfigureAwait(false)
                : await host.Runtime.RunAsync(recipe.Id, null, new ShowEvent { Simulated = true, Source = QuickActions.Source, Type = "slash.run", Actor = simulateAs }, simulated: true).ConfigureAwait(false);
            return new(true, ran.Success, ran.Success ? $"Ran {recipe.Name}." : $"{recipe.Name} failed: {ran.Error}", Quiet: ran.Success);
        }
        if (QuickActions.For(host.Runtime, QuickActions.Global).FirstOrDefault(q => Slug(q.Label) == name) is { } quick)
        {
            var ran = await QuickActions.RunAsync(host.Runtime, quick, simulateAs: simulateAs).ConfigureAwait(false);
            return new(true, ran.Success, ran.Success ? $"Ran {quick.Label}." : $"{quick.Label} failed: {ran.Error}", Quiet: ran.Success);
        }
        if (simulateAs is not null) return new(false, true, "");
        var cmd = Commands.FirstOrDefault(c => c.Name == name);
        if (cmd is null) return new(true, false, $"/{name} is not a command. Type / to see them all, or // to send a line that starts with /.");
        if (args.Length < cmd.MinArgs) return new(true, false, $"Use it like this: {cmd.Usage}");
        if (cmd.OnSomeone && (from == SlashFrom.SimulatedLine || (from == SlashFrom.Typed && IsSimulatedInChat(args[0])))) return TriedOut(name, args[0], from);
        if (name == "clear") return await ClearAsync(cmd, args, all, platforms).ConfigureAwait(false);
        return await RunBuiltAsync(cmd, name, args, all, platforms).ConfigureAwait(false);
    }

    /// <summary>Whether a simulated line in the Chat window is from this name, on any platform.</summary>
    bool IsSimulatedInChat(string who) => host.Chat.Lines.Any(l => l.Simulated && (l.Message?.Author ?? l.Event?.Actor) is { } a
        && (a.Login.Equals(who, StringComparison.OrdinalIgnoreCase) || a.DisplayName.Equals(who, StringComparison.OrdinalIgnoreCase)));

    SlashResult TriedOut(string name, string who, SlashFrom from)
    {
        var what = $"Nothing was sent: {who} is a simulated viewer here, so /{name} was only tried out.";
        host.Activity.Info("chat", $"[simulated] /{name} {who}. {what}", simulated: true);
        if (from == SlashFrom.Typed)
            what += host.FakeChat.Running ? " To do it to the real one, turn Simulate chat off first, or right-click one of their real messages."
                : " To do it to the real one, right-click one of their real messages, or turn Simulate chat on and off again to clear the simulated lines.";
        return new(true, true, what);
    }

    /// <summary>
    /// /clear empties the Chat window and the OBS dock and clears Twitch chat. Saved chat logs stay.
    /// The history is wiped even when the Twitch part cannot happen, and Activity says why it did not.
    /// While Simulate chat is on it stays in Cuetra: real viewers' messages on Twitch are not part of the try-out.
    /// </summary>
    async Task<SlashResult> ClearAsync(Built cmd, string[] args, string all, IReadOnlyCollection<string> platforms)
    {
        if (host.FakeChat.Running)
        {
            // You are clearing made-up chat. Taken away first, so it leaves the chat overlay too, which keeps real lines on /clear.
            host.Chat.RemoveSimulated();
            host.Chat.ClearHistory();
            const string what = "Cleared the Chat window. Nothing was sent to Twitch, because Simulate chat is on: turn it off first to clear Twitch chat.";
            host.Activity.Info("chat", "[simulated] /clear. " + what, simulated: true);
            return new(true, true, what);
        }
        host.Chat.ClearHistory();
        var twitch = await RunBuiltAsync(cmd, "clear", args, all, platforms).ConfigureAwait(false);
        if (twitch.Ok) return new(true, true, "Cleared the Chat window and Twitch chat. Saved chat logs are kept.");
        host.Activity.Warn("chat", $"/clear emptied the Chat window, but Twitch chat was not cleared. {twitch.Message}");
        return new(true, false, $"Chat window cleared, but Twitch chat was not. {twitch.Message}");
    }

    async Task<SlashResult> RunBuiltAsync(Built cmd, string name, string[] args, string all, IReadOnlyCollection<string> platforms)
    {
        var byPlatform = cmd.Steps(args, all);
        var chosen = byPlatform.Where(kv => platforms.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        if (chosen.Count == 0)
            return new(true, false, $"/{name} works on {Names(byPlatform.Keys)}. Pick {(byPlatform.Count == 1 ? "it" : "one of them")} under Send to.");
        var ready = chosen.Where(kv => Control(kv.Key)?.Execute is not null).ToList();
        var notReady = chosen.Where(kv => Control(kv.Key)?.Execute is null).Select(kv => kv.Key).ToList();
        if (ready.Count == 0) return new(true, false, $"/{name} needs {Names(notReady)} signed in. Sign in under Connections first.");

        var result = await host.Runtime.RunStepsAsync($"/{name} from the Chat window", ready.SelectMany(kv => kv.Value).ToList(), null, simulated: false).ConfigureAwait(false);
        if (!result.Success) return new(true, false, $"/{name}: {result.Error}");
        var done = $"/{name} done on {Names(ready.Select(kv => kv.Key))}.";
        return new(true, true, notReady.Count > 0 ? $"{done} Not on {Names(notReady)}: not signed in." : done);
    }

    /// <summary>Removes one chat message on the platform it came from, from the Chat window.</summary>
    public async Task<SlashResult> DeleteAsync(ChatMessage message)
    {
        if (message.Simulated) return new(true, false, "That is a simulated message, so there is nothing to delete on a platform.");
        var platform = message.Platform.ToLowerInvariant();
        if (platform is not ("twitch" or "youtube" or "kick")) return new(true, false, "Only Twitch, YouTube and Kick messages can be deleted.");
        if (Control(platform)?.Execute is null) return new(true, false, $"Deleting needs {Names([platform])} signed in. Sign in under Connections first.");
        var step = S($"{platform}.delete-message", ("message", message.Id));
        var result = await host.Runtime.RunStepsAsync("Delete from the Chat window", [step], null, simulated: false).ConfigureAwait(false);
        return result.Success ? new(true, true, $"Deleted {message.Author.DisplayName}'s message.") : new(true, false, $"Could not delete it: {result.Error}");
    }

    /// <summary>
    /// Pins one Twitch chat message, anyone's, from the Chat window: for some seconds (30 to 1800) or, with
    /// null, until the stream ends. It replaces whatever was pinned.
    /// </summary>
    public async Task<SlashResult> PinAsync(ChatMessage message, int? seconds)
    {
        if (message.Simulated) return new(true, false, "That is a simulated message, so there is nothing to pin on Twitch.");
        if (!string.Equals(message.Platform, "twitch", StringComparison.OrdinalIgnoreCase)) return new(true, false, "Only Twitch messages can be pinned.");
        if (string.IsNullOrEmpty(message.Id)) return new(true, false, "Twitch did not give this message an id, so it cannot be pinned.");
        if (host.Twitch.Execute is null) return new(true, false, "Pinning needs Twitch signed in. Sign in under Connections first.");
        var step = seconds is { } s ? S("twitch.pin", ("message", message.Id), ("seconds", s.ToString(System.Globalization.CultureInfo.InvariantCulture))) : S("twitch.pin", ("message", message.Id));
        var result = await host.Runtime.RunStepsAsync("Pin from the Chat window", [step], null, simulated: false).ConfigureAwait(false);
        return result.Success ? new(true, true, $"Pinned {message.Author.DisplayName}'s message" + (seconds is { } t ? $" for {(t >= 60 ? $"{t / 60} minutes" : $"{t} seconds")}." : " until the stream ends."))
            : new(true, false, $"Could not pin it: {result.Error}");
    }

    PlatformControl? Control(string platform) => platform.ToLowerInvariant() switch
    {
        "twitch" => host.Twitch,
        "youtube" => host.YouTube,
        "kick" => host.Kick,
        _ => null,
    };

    static string Names(IEnumerable<string> platforms)
    {
        var list = platforms.Select(p => p.ToLowerInvariant() switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => p }).ToList();
        return list.Count <= 1 ? string.Join("", list) : string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1];
    }
}
