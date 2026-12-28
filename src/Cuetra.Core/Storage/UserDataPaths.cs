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
    public string Backups => Path.Combine(Root, "Backups");
    public string Variables => Path.Combine(Root, "Variables");
    public string Icons => Path.Combine(Root, "Icons");
    public string Groups => Path.Combine(Root, "Groups");
    public string Services => Path.Combine(Root, "Services");
    public string Overlays => Path.Combine(Root, "Overlays");
    /// <summary>The Chat window's history: history.jsonl, the last lines of chat, kept across restarts.</summary>
    public string Chat => Path.Combine(Root, "Chat");
    /// <summary>The Rewards page: rewards.json, the redemption queue, categories, tag rules and Custom Power-ups.</summary>
    public string Rewards => Path.Combine(Root, "Rewards");
    /// <summary>Where the file steps read and write a path that is not a full path.</summary>
    public string Files => Path.Combine(Root, "Files");
    /// <summary>The Voice page: your voices and the Output tab in voices.json.</summary>
    public string Voice => Path.Combine(Root, "Voice");

    public UserDataPaths(string root) => Root = Path.GetFullPath(root);

    /// <summary>
    /// Resolution order: explicit path, CUETRA_USERDATA env var, a UserData folder beside
    /// Cuetra.exe (portable install), then %LocalAppData%\Cuetra\UserData.
    /// </summary>
    public static UserDataPaths Resolve(string? explicitPath = null, string? installFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) return new UserDataPaths(explicitPath);
        var env = Environment.GetEnvironmentVariable("CUETRA_USERDATA");
        if (!string.IsNullOrWhiteSpace(env)) return new UserDataPaths(env);
        var portable = Path.Combine(installFolder ?? InstallLayout.Root, "UserData");
        if (Directory.Exists(portable)) return new UserDataPaths(portable);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new UserDataPaths(Path.Combine(local, "Cuetra", "UserData"));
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
        Ensure(Backups, "Backups: copies Cuetra makes before risky changes.");
        Ensure(Variables, "Variables: values recipes remember. globals.json holds %global.name% values every recipe can read. viewers.json holds %viewer.name% values, one per viewer. Edit them in the Variables window.");
        Ensure(Groups, "Groups: your own viewer groups (like Regulars) in groups.json. Role groups (moderators, VIPs, subscribers) are automatic. Edit them on the Viewer Groups page.");
        Ensure(Services, "Services: settings for services like First Words. Edit them on their pages in the app. chat-look.json holds Chat settings, including the header strip. chat-header.json holds the combined daily goal score.");
        Ensure(Rewards, "Rewards: your rewards in rewards.json (Twitch Channel Points, Cuetra points, or both) and the redemption queue in redemptions.json. Edit them on the Rewards page.");
        Ensure(Voice, "Voice: your voices from the Voice page (name, color, icon, speed, pitch, volume) and the Output tab, in voices.json. Edit them on the Voice page.");
        Ensure(Chat, "Chat: history.jsonl is your chat history (the last 2000 lines of chat and events), so the Chat window and the OBS dock are not empty after a restart. Type /clear in the Chat window to wipe it. Do not edit it by hand.");
        Ensure(Icons, "Icons: icons you imported, one .svg file each. Add them in Edit recipe > Import icon. The file name is the icon's name.");
        var newOverlays = !Directory.Exists(Overlays);
        Ensure(Overlays, "Overlays: your own browser source pages. Every file here is served on this PC at the built-in alert address plus /o/ (test them in Overlays > Workspace), so example.html is .../o/example.html. Add <script src=\"/cuetra.js\"></script> to a page and use Cuetra.on(\"name\", data => ...) to react to Send to overlay steps, votes (\"vote\"), scoreboards (\"score\") and the leaderboard (\"leaderboard\"). Built-in pages: /leaderboard, /chat, /credits, /timer. See docs/overlays.md.");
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

    static void Ensure(string dir, string readme)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "_README.txt");
        if (!File.Exists(path)) File.WriteAllText(path, readme + Environment.NewLine);
    }
}
