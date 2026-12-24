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

    public UserDataPaths(string root) => Root = Path.GetFullPath(root);

    /// <summary>
    /// Resolution order: explicit path, CUETRA_USERDATA env var, a UserData folder beside the
    /// executable (portable install), then %LocalAppData%\Cuetra\UserData.
    /// </summary>
    public static UserDataPaths Resolve(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) return new UserDataPaths(explicitPath);
        var env = Environment.GetEnvironmentVariable("CUETRA_USERDATA");
        if (!string.IsNullOrWhiteSpace(env)) return new UserDataPaths(env);
        var portable = Path.Combine(AppContext.BaseDirectory, "UserData");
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
        Ensure(Services, "Services: settings for services like First Words. Edit them on their pages in the app.");
        Ensure(Icons, "Icons: icons you imported, one .svg file each. Add them in Edit recipe > Import icon. The file name is the icon's name.");
        return this;
    }

    static void Ensure(string dir, string readme)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "_README.txt");
        if (!File.Exists(path)) File.WriteAllText(path, readme + Environment.NewLine);
    }
}
