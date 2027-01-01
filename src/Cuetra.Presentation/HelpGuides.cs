namespace Cuetra.Presentation;

/// <summary>
/// The Help page's guides: the few things worth reading once, in a streamer's words. Everything
/// else on the Help page comes from the app itself. Every link here must name a real article (a test checks).
/// </summary>
public static class HelpGuides
{
    public const string StartId = "guide:start";
    public const string RecipesId = "guide:recipes";
    public const string VariablesId = "guide:variables";
    public const string SimulateId = "guide:simulate";
    public const string ShortcutsId = "guide:shortcuts";

    static HelpNumbered Numbered(params string[] steps) => new(steps.Select((s, i) => new HelpStep(i + 1, s)).ToList());
    static HelpArticle Guide(string id, string title, string glyph, string intro, params HelpBlock[] blocks) =>
        new(id, HelpLibrary.Guides, "", title, glyph, intro, blocks);

    public static IReadOnlyList<HelpArticle> All { get; } =
    [
        Guide(StartId, "Start here", Glyphs.Home,
            "Cuetra reacts to your stream. When something happens, like a raid, a recipe runs its steps, like thanking the raider in chat.",
            Numbered(
                "Open Connections and sign in to Twitch, YouTube or Kick.",
                "Open Recipes and press New recipe.",
                "Add a trigger: what starts it, like a chat command or a raid.",
                "Add steps: what it does, like send a message or switch a scene.",
                "Press Simulate to try it without going live.",
                "Press Ctrl+J to open Activity and see what ran."),
            new HelpTable("Read next", [
                new("How recipes work", "Triggers, steps and the order they run in", HelpGuides.RecipesId),
                new("Using variables", "Put the viewer's name and more in a message", HelpGuides.VariablesId),
                new("Try it with Simulate", "Test without going live", HelpGuides.SimulateId),
                new("Twitch", "Signing in as the streamer and as a bot", HelpLibrary.PageId("TwitchViewModel")),
            ])),

        Guide(RecipesId, "How recipes work", Glyphs.Recipes,
            "A recipe has triggers (when) and steps (what). Any of its triggers starts it, and its steps run from top to bottom.",
            new HelpHeading("Triggers"),
            new HelpText("A recipe can have many triggers, like a !discord command and a timer. A trigger can have its own filters, like at least 100 bits, and its own cooldown."),
            new HelpHeading("Steps"),
            new HelpText("Steps run one after another. Delay waits. If / else picks a True result or a False result. Run another recipe reuses one you already made."),
            new HelpHeading("When many things happen at once"),
            new HelpText("Each trigger starts its own run, so two raids run the recipe twice. Put alerts in a queue to play them one after another."),
            new HelpTable("Related", [
                new("Recipes", "The page where you make them", HelpLibrary.PageId("RecipesViewModel")),
                new("Commands", "Chat commands and who may use them", HelpLibrary.PageId("CommandsViewModel")),
                new("Queues", "Runs that wait their turn", HelpLibrary.PageId("QueuesViewModel")),
                new("If / else", "A step that picks one of two paths", "step:if"),
                new("Delay", "A step that waits", "step:wait"),
                new("Run another recipe", "Reuse a recipe from inside another", "step:run"),
            ])),

        Guide(VariablesId, "Using variables", Glyphs.Variables,
            "A variable is a name between percent signs. When a recipe runs, Cuetra swaps it for its value, so Thanks %user% becomes Thanks Ava.",
            new HelpHeading("Three kinds"),
            new HelpTable("", [
                new("Run variables", "Filled in by whatever started the recipe, like %user% and %message%. Gone when the run ends."),
                new("Global variables", "One value every recipe shares, like %global.deaths%. Kept after a restart."),
                new("Viewer variables", "One value for each viewer, like %viewer.hugs%."),
            ]),
            new HelpTipText("Every step setting takes variables. Press the variable button beside a box to pick one instead of typing it."),
            new HelpTable("Good to know", [
                new("%user%", "The viewer who started the recipe", HelpLibrary.VariableId("user")),
                new("%rawInput%", "Everything typed after a command", HelpLibrary.VariableId("rawInput")),
                new("Set run variable", "Make your own for the rest of the run", "step:set"),
                new("Set global variable", "Keep a value between runs", "step:global.set"),
                new("Set viewer variable", "Keep a value for one viewer", "step:viewer.set"),
                new("Variables", "See every value right now", HelpLibrary.PageId("VariablesViewModel")),
            ])),

        Guide(SimulateId, "Try it with Simulate", Glyphs.Simulate,
            "Simulate runs a recipe as if its trigger just happened, with a made-up viewer, so you can test it before you go live.",
            Numbered(
                "Pick a recipe and press Simulate.",
                "Or right-click a trigger and pick Simulate this trigger, or Simulate everything on this trigger to run every recipe that listens for it.",
                "Open Activity with Ctrl+J, or Run History, to see each step and what it did."),
            new HelpText("Chat is not sent while you simulate. Scenes, sounds and the other steps on this PC still run, so you can see them."),
            new HelpTipText("Triggers marked simulate only cannot reach Cuetra live yet. You can still build and test recipes for them."),
            new HelpTable("Related", [
                new("Run History", "Every run, step by step", HelpLibrary.PageId("RunHistoryViewModel")),
            ])),

        Guide(ShortcutsId, "Keyboard shortcuts", Glyphs.Command,
            "These work in the list you clicked last, never while you type in a box.",
            new HelpTable("", [new HelpLine("F1", "Help for the page you are on"), .. Shortcuts.All.Select(s => new HelpLine(s.Keys, s.What))]) { Code = true }),
    ];
}
