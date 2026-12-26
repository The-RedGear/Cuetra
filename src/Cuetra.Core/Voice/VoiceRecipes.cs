using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>A recipe you can add with one click, with a line on what it does.</summary>
public sealed record ReadyRecipe(string Id, string Title, string Blurb, string Icon, Func<Recipe> Make);

/// <summary>
/// Ready-made speech recipes for the Voice pages: read chat aloud, !tts, !voice, a mod !skip and a
/// voice swap. Each is an ordinary recipe in the Voice group, so it can be changed like any other.
/// Adding one never overwrites a recipe that is already there.
/// </summary>
public static class VoiceRecipes
{
    public const string Group = "Voice";

    public static IReadOnlyList<ReadyRecipe> All { get; } =
    [
        new("voice-read-chat", "Read chat aloud", "Every chat message, in each viewer's own voice. Commands are skipped, and it holds back when 5 are waiting.", "chat", () => new Recipe
        {
            Id = "voice-read-chat", Name = "Read chat aloud", Group = Group, Icon = "chat", Color = "#B6A3FF", LogSkips = false,
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = "chat.message" } },
            Steps = { S("tts.read-chat", ("maxWaiting", "5")) },
        }),
        new("voice-tts", "!tts message", "Viewers type !tts and a message to have it read aloud in their voice. 30 second cooldown each.", "volume", () => new Recipe
        {
            Id = "voice-tts", Name = "!tts message", Group = Group, Icon = "volume", Color = "#FF7A59",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!tts" } },
            Cooldown = new Cooldown { UserSeconds = 30 },
            Steps =
            {
                If("%rawInput%", "isEmpty",
                    [S("chat.send", ("text", "Type !tts and what to say, like !tts hello chat"), ("reply", "true"))],
                    [S("tts.speak", ("text", "%rawInput%"), ("who", "%userName%"), ("maxWaiting", "5"))]),
            },
        }),
        new("voice-pick", "!voice to pick a voice", "!voice lists your voices, !voice Plankton gives that viewer the Plankton voice. A wrong name tells them the choices.", "users", () => new Recipe
        {
            Id = "voice-pick", Name = "!voice to pick a voice", Group = Group, Icon = "users", Color = "#3FA36B",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!voice" } },
            Cooldown = new Cooldown { UserSeconds = 10 },
            Steps =
            {
                If("%input0%", "isEmpty",
                    [S("tts.voices"), S("chat.send", ("text", "Pick a voice with !voice and its name: %voices%"), ("reply", "true"))],
                    [
                        S("tts.viewer-voice", ("action", "set"), ("voice", "%input0%")),
                        If("%viewerVoiceOk%", "isTrue",
                            [S("chat.send", ("text", "You now talk as %viewerVoice%."), ("reply", "true"))],
                            [S("chat.send", ("text", "%viewerVoiceProblem%"), ("reply", "true"))]),
                    ]),
            },
        }),
        new("voice-skip", "!skip for mods", "Mods type !skip to cut off what is being read aloud.", "stop", () => new Recipe
        {
            Id = "voice-skip", Name = "!skip for mods", Group = Group, Icon = "stop", Color = "#5B8DEF",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!skip", Roles = new() { Roles.Moderator } } },
            Steps = { S("tts.control", ("action", "stop")) },
        }),
        new("voice-swap", "!voiceswap for mods", "Everyone talks in one random voice for 2 minutes, then it goes back.", "refresh", () => new Recipe
        {
            Id = "voice-swap", Name = "!voiceswap for mods", Group = Group, Icon = "refresh", Color = "#E8774A",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!voiceswap", Roles = new() { Roles.Moderator } } },
            Steps =
            {
                S("tts.voice-for", ("action", "start"), ("voice", SpeechQueue.RandomVoiceName), ("for", "2m")),
                S("chat.send", ("text", "Everyone talks as %swapVoice% for 2 minutes!")),
            },
        }),
    ];

    /// <summary>Which of these are already in your recipes, by id.</summary>
    public static HashSet<string> Added(UserDataPaths paths) => GroupFiles.ReadIds(paths.Recipes).Where(id => All.Any(r => r.Id == id)).ToHashSet();

    /// <summary>Adds one to the Voice group. False when a recipe with its id is already there.</summary>
    public static bool Add(UserDataPaths paths, string id)
    {
        var ready = All.FirstOrDefault(r => r.Id == id) ?? throw new InvalidOperationException($"There is no ready-made recipe called {id}.");
        if (GroupFiles.ReadIds(paths.Recipes).Contains(id)) return false;
        GroupFiles.Upsert(GroupFiles.PathForGroup(paths.Recipes, Group), Group, ready.Make());
        return true;
    }

    static Step S(string kind, params (string Key, string Value)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    static Step If(string left, string op, List<Step> then, List<Step> otherwise) => new()
    {
        Kind = "if",
        Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = left, ["op"] = op },
        Then = then,
        Else = otherwise,
    };
}
