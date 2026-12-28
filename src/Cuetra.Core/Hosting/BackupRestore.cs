using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>
/// A backup is restored by hand: close Cuetra, drag everything in the zip into the folder with
/// Cuetra.exe, choose Replace. This runs as Cuetra starts, before anything reads the show, and finishes
/// what dragging cannot do: it checks every file arrived, puts old backups (no UserData folder at the
/// top) where they belong, and settles recipes that are now in two files. The backup always wins.
/// </summary>
public static class BackupRestore
{
    const string Category = "backup";

    public static void Finish(UserDataPaths paths, ActivityLog activity)
    {
        try
        {
            // A second Cuetra on the same show is about to be refused. It must not move files under the first one.
            if (!IsWaiting(paths) || ShowLocation.IsOpen(paths)) return;
            TakeInDroppedInside(paths, activity);
            FinishDragged(paths, activity);
            TakeInOldBackup(paths, activity);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            activity.Error(Category, $"Cuetra could not finish restoring a backup ({ex.Message}). Close anything that has files in {paths.RestoreFolder} open, then close and open Cuetra to try again.");
        }
    }

    static bool IsWaiting(UserDataPaths paths) =>
        File.Exists(Path.Combine(paths.Root, BackupList.FileName)) || IsDroppedInside(paths) || OldBackupFolders(paths).Count > 0;

    // ------------------------------------------------------------------ a backup dragged into the right place

    static void FinishDragged(UserDataPaths paths, ActivityLog activity)
    {
        var marker = Path.Combine(paths.Root, BackupList.FileName);
        if (!File.Exists(marker)) return;
        BackupList? list = null;
        try { list = AtomicFile.ReadJson<BackupList>(marker); }
        catch (JsonException) { }
        if (list?.Files is not { Count: > 0 })
        {
            File.Delete(marker);
            activity.Warn(Category, $"A backup was put in place, but its list of files ({BackupList.FileName}) could not be read, so Cuetra could not check that everything arrived.");
            return;
        }

        var arrived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notArrived = new List<string>();
        foreach (var (name, hash) in list.Files)
        {
            var path = Path.GetFullPath(Path.Combine(paths.Root, name));
            if (!path.StartsWith(paths.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(path) && Convert.ToHexString(FolderCopy.HashOf(path)).Equals(hash, StringComparison.OrdinalIgnoreCase)) arrived.Add(name);
            else notArrived.Add(name);
        }

        KeepChatForNow(paths, activity);
        SettleRecipes(paths, arrived, activity);
        if (list.Folder.Length > 0) SavedPaths.Change(paths.Root, list.Folder, paths.Root);
        File.Delete(marker);

        var when = $"{list.MadeAt.ToLocalTime():MMMM d, h:mm tt}";
        if (notArrived.Count == 0)
            activity.Info(Category, $"Restored the backup from {when}: all {arrived.Count} files are back. Sign-ins are not in a backup, so the ones you had here were kept. On a new PC, sign in again.");
        else
            activity.Warn(Category, $"Restored the backup from {when}, but {notArrived.Count} of its {list.Files.Count} files are not the ones from the backup: {Some(notArrived)}. Either Replace was not chosen for them, or Cuetra was open and saved over them. Close Cuetra, drag everything in again and choose Replace.");
    }

    /// <summary>
    /// The backup may bring back chat older than the time chat is kept, or an older, shorter time. Either
    /// would delete chat without asking, so a restore goes back to Keep forever and says so.
    /// </summary>
    static void KeepChatForNow(UserDataPaths paths, ActivityLog activity)
    {
        var file = Path.Combine(paths.Services, "chat-history.json");
        ChatHistorySettings? settings;
        try { settings = AtomicFile.ReadJson<ChatHistorySettings>(file); }
        catch (JsonException) { return; }   // unreadable means keep forever, and the chat history says so
        if (settings?.KeepDays is not { } days) return;
        AtomicFile.WriteJson(file, settings with { KeepDays = null });
        activity.Warn(Category, $"Chat history was set to delete chat after {days} days. Cuetra changed it to Keep forever, so restoring this backup deletes no chat. Choose a time again in Chat settings, Chat history.");
    }

    // ------------------------------------------------------------------ a backup dragged into UserData itself

    static string InsideFolder(UserDataPaths paths) => Path.Combine(paths.Root, ShowLocation.FolderName);

    /// <summary>True while a backup waits in UserData/UserData. Only a backup has the list file, so another show is never taken for one.</summary>
    internal static bool IsDroppedInside(UserDataPaths paths) => File.Exists(Path.Combine(InsideFolder(paths), BackupList.FileName));

    static void TakeInDroppedInside(UserDataPaths paths, ActivityLog activity)
    {
        if (!IsDroppedInside(paths)) return;
        var dropped = InsideFolder(paths);
        var before = Backups.Create(paths, "before-restore", automatic: true);
        // The list goes last: if this stops halfway, the next start carries on.
        var files = Directory.EnumerateFiles(dropped, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dropped, f))
            .OrderBy(f => f.Equals(BackupList.FileName, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var file in files) MoveOver(Path.Combine(dropped, file), Path.Combine(paths.Root, file));
        FolderCopy.RemoveEmptyFolders(dropped);
        activity.Info(Category, $"Found a backup inside {paths.Root} and put its files where they belong. What you had before is in {Backups.Describe(paths, before)}.");
    }

    // ------------------------------------------------------------------ an old backup, with Recipes and the rest at the top

    static IReadOnlyList<string> OldBackupFolders(UserDataPaths paths)
    {
        var top = paths.RestoreFolder;
        if (string.Equals(top, paths.Root, StringComparison.OrdinalIgnoreCase)) return [];   // they already landed in the show
        // Cuetra's own _README.txt is in every folder of a backup, so a folder of your own with the same name is left alone.
        bool Ours(string name) => File.Exists(Path.Combine(top, name, "_README.txt"));
        // A backup never had Secrets or Logs. With them it is a whole show that someone keeps there with --userdata.
        return Ours("Secrets") || Ours("Logs") ? [] : Backups.OldFolders.Where(Ours).ToList();
    }

    static void TakeInOldBackup(UserDataPaths paths, ActivityLog activity)
    {
        var top = paths.RestoreFolder;
        var folders = OldBackupFolders(paths);
        if (folders.Count == 0) return;

        var before = Backups.Create(paths, "before-restore", automatic: true);
        var arrived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            var from = Path.Combine(top, folder);
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList())
            {
                var name = Path.GetRelativePath(top, file);
                MoveOver(file, Path.Combine(paths.Root, name));
                arrived.Add(name.Replace('\\', '/'));
            }
            FolderCopy.RemoveEmptyFolders(from);
        }
        UseCodeFromBackup(paths, arrived);
        SettleRecipes(paths, arrived, activity);
        activity.Info(Category, $"Restored an older backup: moved {string.Join(", ", folders)} from {top} into {paths.Root}. Backups from older versions hold only those folders, so everything else (rewards, voices, overlays and so on) stayed as it was. What you had before is in {Backups.Describe(paths, before)}.");
    }

    /// <summary>Old backups have no Scripts folder, and a script file wins over its recipe. Without this, newer code would replace the restored code.</summary>
    static void UseCodeFromBackup(UserDataPaths paths, IReadOnlySet<string> arrived)
    {
        var scripts = new ScriptFiles(paths.Scripts);
        foreach (var file in GroupFiles.RecipeFiles(paths.Recipes).Where(f => arrived.Contains("Recipes/" + Path.GetFileName(f))).ToList())
        {
            try
            {
                var content = GroupFiles.Read(file);
                foreach (var node in content.Recipes?.ToList() ?? [content.Root])
                    if (node?.Deserialize<Recipe>(Json.Pretty) is { Id.Length: > 0 } recipe) scripts.Write(recipe);
            }
            catch (JsonException) { }   // loading the recipes reports it with the file name
        }
    }

    // ------------------------------------------------------------------ recipes in two files

    /// <summary>
    /// Dragging merges folders, so category files made after the backup are still there. A recipe that
    /// changed category since is then in two files. The one from the backup stays; the other goes to
    /// Backups/Deleted. Recipes that are only in the newer files stay and are named.
    /// </summary>
    static void SettleRecipes(UserDataPaths paths, IReadOnlySet<string> arrived, ActivityLog activity)
    {
        var fromBackup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newer = new List<string>();
        foreach (var file in GroupFiles.RecipeFiles(paths.Recipes).ToList())
        {
            if (!arrived.Contains("Recipes/" + Path.GetFileName(file))) { newer.Add(file); continue; }
            foreach (var (id, _, _) in RecipesIn(file)) fromBackup.TryAdd(id, Path.GetFileName(file));
        }
        if (fromBackup.Count == 0) return;

        var twice = new List<string>();
        var extra = new List<string>();
        foreach (var file in newer)
        {
            foreach (var (id, name, node) in RecipesIn(file))
            {
                if (!fromBackup.TryGetValue(id, out var kept)) { extra.Add($"{name} ({Path.GetFileName(file)})"); continue; }
                AtomicFile.WriteAllText(Path.Combine(paths.Backups, "Deleted", $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{id}.json"), node.ToJsonString(Json.Pretty) + Environment.NewLine);
                GroupFiles.Remove(file, id);
                twice.Add($"{name} (kept from {kept}, taken out of {Path.GetFileName(file)})");
            }
        }
        if (twice.Count > 0)
            activity.Warn(Category, $"{twice.Count} recipe(s) were in a file from the backup and in a newer one, so Cuetra kept the one from the backup: {Some(twice)}. The newer ones are in {Path.Combine(paths.Backups, "Deleted")}.");
        if (extra.Count > 0)
            activity.Info(Category, $"{extra.Count} recipe(s) made after the backup are still here: {Some(extra)}. Delete them on the Recipes page if you do not want them.");
    }

    static List<(string Id, string Name, JsonObject Node)> RecipesIn(string file)
    {
        var found = new List<(string, string, JsonObject)>();
        try
        {
            var content = GroupFiles.Read(file);
            // Set aside when the recipes load: it cannot run, so it must not push out one that can.
            if (!content.IsGroupFile && FirstVersionRecipe.Is(content.Root)) return found;
            foreach (var recipe in (content.Recipes?.ToList() ?? [content.Root]).OfType<JsonObject>())
            {
                var id = Text(recipe, "id") ?? (content.IsGroupFile ? null : Text(recipe, "Id") ?? Path.GetFileNameWithoutExtension(file));
                if (id is null || !RecipeStore.IsId(id)) continue;
                if (content.Group is { } group && recipe["group"] is null) recipe["group"] = group;
                found.Add((id, Text(recipe, "name") ?? id, recipe));
            }
        }
        catch (JsonException) { }   // loading the recipes reports it with the file name
        return found;
    }

    static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    static void MoveOver(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        for (var attempt = 0; ; attempt++)
        {
            try { File.Move(from, to, overwrite: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(50); }
        }
    }

    static string Some(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");
}
