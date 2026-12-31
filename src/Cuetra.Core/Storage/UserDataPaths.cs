using Cuetra.Core.Chat;

namespace Cuetra.Core.Storage;

/// <summary>
/// The UserData folder is the only place show content lives. Every folder gets a _README.txt
/// that explains what it is for, so the folder is readable without the app.
/// </summary>
public sealed class UserDataPaths
{
    public string Root { get; }
    public string Recipes => Path.Combine(Root, "Recipes");
    public string Scripts => Path.Combine(Root, "Scripts");
    public string Currencies => Path.Combine(Root, "Currencies");
    public string Timers => Path.Combine(Root, "Timers");
    public string Connections => Path.Combine(Root, "Connections");
    public string Logs => Path.Combine(Root, "Logs");
    public string Secrets => Path.Combine(Root, "Secrets");
    /// <summary>Beside UserData in a copy installed from a release, otherwise inside it (see ShowLocation).</summary>
    public string Backups { get; }
    /// <summary>Where everything in a backup zip is dragged: the folder that holds UserData, or the show folder itself when it has another name.</summary>
    public string RestoreFolder => Path.GetFileName(Root).Equals(ShowLocation.FolderName, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(Root) ?? Root : Root;
    public string Variables => Path.Combine(Root, "Variables");
    public string Icons => Path.Combine(Root, "Icons");
    public string Groups => Path.Combine(Root, "Groups");
    public string Services => Path.Combine(Root, "Services");
    public string Overlays => Path.Combine(Root, "Overlays");
    /// <summary>Overlays > Canvas: a folder per canvas, with canvas.json and its media.</summary>
    public string Canvases => Path.Combine(Root, "Canvases");
    /// <summary>Overlays > Canvas > Widgets: made once, placed on many canvases. Same files as a canvas.</summary>
    public string Widgets => Path.Combine(Root, "Widgets");
    /// <summary>Saved chat, by platform, month and day (see ChatLogFiles).</summary>
    public string Chat => Path.Combine(Root, "Chat");
    /// <summary>The Rewards page: rewards.json, the redemption queue, categories, tag rules and Custom Power-ups.</summary>
    public string Rewards => Path.Combine(Root, "Rewards");
    /// <summary>The Goals page: goals.json, progress.json and history.jsonl.</summary>
    public string Goals => Path.Combine(Root, "Goals");
    /// <summary>Where the file steps read and write a path that is not a full path.</summary>
    public string Files => Path.Combine(Root, "Files");
    /// <summary>The Voice page: your voices and the Output tab in voices.json.</summary>
    public string Voice => Path.Combine(Root, "Voice");
    /// <summary>Live: how scenes and audio inputs are grouped, with their icons and colors, one file per stream-app connection.</summary>
    public string Live => Path.Combine(Root, "Live");
    /// <summary>PNG Tuber: one folder per avatar, with its avatar.json and pictures.</summary>
    public string PngTuber => Path.Combine(Root, "PngTuber");
    /// <summary>Mods: one folder per mod, with its mod.json and .cs files (docs/mods.md).</summary>
    public string Mods => Path.Combine(Root, "Mods");
    /// <summary>What each mod saves, one folder per mod, kept apart so replacing a mod's folder keeps its data.</summary>
    public string ModData => Path.Combine(Root, "ModData");

    /// <param name="backups">Where backups go. Null keeps them inside the show folder.</param>
    public UserDataPaths(string root, string? backups = null)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Backups = backups is null ? Path.Combine(Root, "Backups") : Path.GetFullPath(backups);
    }

    public UserDataPaths EnsureCreated()
    {
        Ensure(Root, "Cuetra UserData. Everything your show needs lives in the folders here. Back this folder up to back up your show.");
        Ensure(Recipes, "Recipes: one .json file per group, holding its recipes with their triggers and steps. Build recipes in the app; if you edit a file, press Reload. Files starting with _ are settings (like _queues.json).");
        Ensure(Scripts, "Scripts: every Run C# and Run Python step as a .cs or .py file, one folder per recipe. Open them in VS Code or any editor: when you save, Cuetra picks up the change. The recipe keeps a copy too, so exports and backups still have the code.");
        Ensure(Currencies, "Currencies: currencies.json lists your currencies. ledger.jsonl is the full history of every point change. Do not hand-edit the ledger; use the app or a recipe to adjust balances.");
        Ensure(Timers, "Timers: timers.json lists your countdowns and stopwatches. Edit them on the Timers page.");
        Ensure(Connections, "Connections: platform settings like which Twitch channel to join. No passwords or tokens are stored here.");
        Ensure(Logs, "Logs: one Activity file per day. Useful for support. Safe to delete old files.");
        Ensure(Secrets, "Secrets: sign-in tokens, encrypted for your Windows account. Never share this folder. Delete a file here to sign out of that account.");
        Ensure(Backups, $"Backups: zips of your whole show. Manual holds the ones Save makes, Auto the ones Cuetra makes before an update, an import or a restore. Deleted, Converted and Old recipes hold recipe files taken out of your show. To put a backup back, read {RestoreHelpName}.");
        var help = Path.Combine(Backups, RestoreHelpName);
        if (!File.Exists(help) || File.ReadAllText(help) != RestoreHelp) AtomicFile.WriteAllText(help, RestoreHelp);
        Ensure(Variables, "Variables: values recipes remember. globals.json holds %global.name% values every recipe can read. viewers.json holds %viewer.name% values, one per viewer. Edit them in the Variables window.");
        Ensure(Groups, "Groups: your own viewer groups (like Regulars) in groups.json. Role groups (moderators, VIPs, subscribers) are automatic. Edit them on the Viewer Groups page.");
        Ensure(Services, "Services: settings for services like First Words. Edit them on their pages in the app. chat-look.json holds Chat settings, including the header strip.");
        Ensure(Rewards, "Rewards: your rewards in rewards.json (Twitch Channel Points, Cuetra points, or both) and the redemption queue in redemptions.json. polls.json holds your saved polls and predictions. Edit them on the Rewards pages.");
        Ensure(Goals, "Goals: goals.json lists your goals. progress.json is how far each one is. history.jsonl has every finished day, week, stream or run of a goal, one per line. Change goals on the Goals page.");
        Ensure(Voice, "Voice: your voices from the Voice page (name, color, icon, speed, pitch, volume) and the Output tab, in voices.json. Edit them on the Voice page.");
        Ensure(Live, "Live: how scenes and audio inputs are grouped on the Live page, with the icon and color you picked, one file per stream-app connection. A look stays when a scene or input leaves the app, so it comes back the same. Edit them on Live.");
        Ensure(Mods, "Mods: add-ons that give Cuetra new steps, triggers and pages. One folder per mod, with a mod.json and its .cs files. A new mod starts turned off: turn it on on the Mods page, under Modded, after reading what it may do. Each mod's saved data is in ModData, so replacing a mod's folder keeps it. See docs/mods.md.");
        Ensure(Chat, "Chat: your saved chat, one folder per platform and month, one .txt per day that you can open in any text editor. The .jsonl beside it is the copy Cuetra reads: do not edit it. Choose how long chat is kept, or delete it, in Chat settings > Chat history.",
            replaces: "Chat: history.jsonl is your chat history (the last 2000 lines of chat and events), so the Chat window and the OBS dock are not empty after a restart. Type /clear in the Chat window to wipe it. Do not edit it by hand.");
        Ensure(Icons, "Icons: icons you imported, one .svg file each. Add them in Edit recipe > Import icon. The file name is the icon's name.");
        var newOverlays = !Directory.Exists(Overlays);
        Ensure(Overlays, "Overlays: your own browser source pages. Every file here is served on this PC at the built-in alert address plus /o/ (they show on Overlays > Canvas, under Your own pages), so example.html is .../o/example.html. Add <script src=\"/cuetra.js\"></script> to a page and use Cuetra.on(\"name\", data => ...) to react to Send to overlay steps, votes (\"vote\"), scoreboards (\"score\") and the leaderboard (\"leaderboard\"). Built-in pages: /leaderboard, /chat, /credits, /timer, /goal. See docs/overlays.md.");
        var example = Path.Combine(Overlays, "example.html");
        if (newOverlays && !File.Exists(example)) AtomicFile.WriteAllText(example, ExamplePage);
        return this;
    }

    /// <summary>A starting point for your own page: shows every event it gets. Written once, never overwritten.</summary>
    public const string ExamplePage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra example overlay</title>
        <style>
          body { margin: 0; font: 600 28px system-ui, sans-serif; color: white; text-shadow: 0 2px 6px black; }
          #last { position: absolute; left: 24px; bottom: 24px; }
        </style>
        <div id="last">Waiting for Cuetra...</div>
        <script src="/cuetra.js"></script>
        <script>
          // Every Send to overlay step, vote and scoreboard change arrives here.
          Cuetra.onAny((name, data) => {
            document.getElementById('last').textContent = name + ': ' + JSON.stringify(data);
          });
          // React to one event by name, for example a step that sends "wheel" with picked: %picked%
          Cuetra.on('wheel', data => console.log('The wheel should land on', data.picked));
        </script>
        """;

    public const string RestoreHelpName = "HOW TO RESTORE.txt";

    /// <summary>Names the real folder, so it is written again when the show has moved.</summary>
    string RestoreHelp => $"""
        How to put a backup back

        1. CLOSE CUETRA FIRST. An open Cuetra can save your current show over the restored files.
        2. Open a backup zip. Manual holds the ones Save makes. Auto holds the ones Cuetra makes before
           an update, an import or a restore.
        3. Drag everything in the zip into this folder:
           {RestoreFolder}
        4. When Windows asks, choose "Replace the files in the destination".
        5. Open Cuetra. Activity says what came back.

        Good to know
        - Sign-ins are not in a backup, so a zip is safe to keep anywhere. Restoring keeps the sign-ins you
          have now. On a new PC, sign in again.
        - A backup does have chat, viewers and notes in it. Think about that before you share one.
        - A backup holds your newest chat logs, up to {ChatLogFiles.Size(ChatLogFiles.BackupLimit)}. Restoring adds them to the ones you have:
          no chat log is removed or replaced. If you want to keep older ones safe too, copy the Chat folder.
        - Things you made after the backup stay. If a recipe ends up in two files, Cuetra keeps the one from
          the backup and moves the other to Deleted, in this Backups folder.
        - Backups from Cuetra 0.1.0-alpha.3 and older have folders like Recipes and Timers at the top. Drag
          those into the same folder, all of them together. Cuetra puts them in the right place when it opens.
        - Logs are not in a backup.

        """.ReplaceLineEndings();

    /// <param name="replaces">What an older Cuetra wrote here, when that is no longer true. Your own text is never replaced.</param>
    static void Ensure(string dir, string readme, string? replaces = null)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "_README.txt");
        if (!File.Exists(path) || (replaces is not null && File.ReadAllText(path).Trim() == replaces)) File.WriteAllText(path, readme + Environment.NewLine);
    }
}
