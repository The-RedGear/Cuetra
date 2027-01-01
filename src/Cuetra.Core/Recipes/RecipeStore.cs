using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

public sealed record RecipeProblem(string File, string Message);

public sealed record RecipeLoadReport(IReadOnlyList<Recipe> Recipes, IReadOnlyList<QueueDefinition> Queues, IReadOnlyList<RecipeProblem> Problems, IReadOnlyList<RecipeGroup>? Groups = null);

/// <summary>
/// Reads and writes UserData/Recipes: one file per group (see GroupFiles). A recipe with problems
/// is not loaded, and every problem is reported with its file and id. Nothing is skipped silently.
/// </summary>
public sealed partial class RecipeStore
{
    public const string QueuesFile = "_queues.json";
    public const string GroupsFile = "_groups.json";
    readonly string _dir;
    readonly string? _deletedDir;
    readonly StepRegistry _steps;
    readonly ActivityLog _activity;

    /// <param name="deletedDirectory">Where Delete moves recipe files. Null deletes them for real.</param>
    public RecipeStore(string recipesDirectory, StepRegistry steps, ActivityLog activity, string? deletedDirectory = null)
    {
        _dir = recipesDirectory;
        _deletedDir = deletedDirectory;
        _steps = steps;
        _activity = activity;
        Directory.CreateDirectory(_dir);
    }

    public string Folder => _dir;

    /// <summary>Code steps as .cs and .py files under UserData/Scripts. Null: code lives only in the recipe.</summary>
    public ScriptFiles? Scripts { get; init; }

    public RecipeLoadReport LoadAll()
    {
        var recipes = new List<Recipe>();
        var problems = new List<RecipeProblem>();
        var edited = new List<(Recipe Recipe, IReadOnlyList<string> Files)>();
        var unfiled = new List<Recipe>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Take(Recipe? recipe, string file, string label, string? group, bool isGroupFile, string fallbackId)
        {
            if (recipe is null) { problems.Add(new RecipeProblem(label, "Empty.")); return; }
            recipe.SourceFile = file;
            if (isGroupFile) recipe.Group = group;
            if (string.IsNullOrWhiteSpace(recipe.Id)) recipe.Id = fallbackId;
            if (string.IsNullOrWhiteSpace(recipe.Name)) recipe.Name = recipe.Id;
            Upgrade(recipe);

            var issues = Validate(recipe);
            if (seen.TryGetValue(recipe.Id, out var other)) issues.Add($"Id '{recipe.Id}' is already used by {other}.");
            if (issues.Count > 0)
            {
                problems.AddRange(issues.Select(i => new RecipeProblem(label, i)));
                return;
            }
            seen[recipe.Id] = label;
            recipes.Add(recipe);
            if (Scripts?.Read(recipe) is { Count: > 0 } files) edited.Add((recipe, files));
            else if (Scripts?.Missing(recipe) == true) unfiled.Add(recipe);
        }

        foreach (var file in GroupFiles.RecipeFiles(_dir))
        {
            var name = Path.GetFileName(file);
            GroupFiles.FileContent content;
            try { content = GroupFiles.Read(file); }
            catch (JsonException ex)
            {
                problems.Add(new RecipeProblem(name, $"Not valid JSON (line {ex.LineNumber + 1}): {ex.Message}"));
                continue;
            }

            if (content.Recipes is { } list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    var id = list[i]?["id"]?.ToString();
                    var label = $"{name} > {(string.IsNullOrWhiteSpace(id) ? $"recipe {i + 1}" : id)}";
                    try { Take(list[i]?.Deserialize<Recipe>(Json.Pretty), file, label, content.Group, true, $"{Path.GetFileNameWithoutExtension(file)}-{i + 1}"); }
                    catch (JsonException ex) { problems.Add(new RecipeProblem(label, $"Not a valid recipe: {ex.Message}")); }
                }
            }
            else
            {
                try { Take(content.Root.Deserialize<Recipe>(Json.Pretty), file, name, null, false, Path.GetFileNameWithoutExtension(file)); }
                catch (JsonException ex) { problems.Add(new RecipeProblem(name, $"Not a valid recipe: {ex.Message}")); }
            }
        }

        // Code changed in VS Code (or any editor): the recipe takes it and is saved with it.
        foreach (var (recipe, files) in edited)
        {
            try
            {
                Save(recipe);
                _activity.Info("recipes", $"{recipe.Name}: took your edit to {string.Join(", ", files.Select(f => "Scripts/" + f))}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _activity.Error("recipes", $"{recipe.Name}: your edit to {string.Join(", ", files)} runs, but could not be saved into the recipe: {ex.Message}");
            }
        }

        // Code steps from before Scripts existed (or whose file was deleted) get their file now.
        var filed = 0;
        foreach (var recipe in unfiled)
        {
            try { Save(recipe); filed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _activity.Error("recipes", $"{recipe.Name}: could not save its code as a file under Scripts: {ex.Message}");
            }
        }
        if (filed > 0) _activity.Info("recipes", $"Saved the code of {filed} recipe(s) as .cs and .py files under Scripts, so you can open them in VS Code.");

        var queues = LoadQueues(problems);
        var groups = LoadGroups(problems, recipes);
        foreach (var p in problems) _activity.Error("recipes", $"{p.File}: {p.Message}");
        _activity.Info("recipes", $"Loaded {recipes.Count} recipe(s){(problems.Count > 0 ? $", {problems.Select(p => p.File).Distinct().Count()} with problems" : "")}.");
        return new RecipeLoadReport(recipes, queues, problems, groups);
    }

    /// <summary>
    /// Moves recipe files from the first version of Cuetra (see FirstVersionRecipe) that this version
    /// cannot load into <paramref name="folder"/>, a folder in Backups, unchanged. Everything else stays where it is, and
    /// LoadAll reports its problems. Returns how many were moved.
    /// </summary>
    public int SetAsideFirstVersionRecipes(string folder)
    {
        var moved = 0;
        foreach (var file in GroupFiles.RecipeFiles(_dir).ToList())
        {
            var name = Path.GetFileName(file);
            try
            {
                var content = GroupFiles.Read(file);
                if (content.IsGroupFile || !FirstVersionRecipe.Is(content.Root) || Loads(content.Root)) continue;
                Directory.CreateDirectory(folder);
                var stamp = $"{DateTime.Now:yyyy-MM-dd_HHmmss}_";
                var kept = Path.Combine(folder, stamp + name);
                for (var n = 2; File.Exists(kept); n++) kept = Path.Combine(folder, $"{stamp}{n}_{name}");
                File.Move(file, kept);
                moved++;
                _activity.Info("recipes", $"{name} was moved to Backups/{Path.GetFileName(folder)}: it is from the first version of Cuetra and cannot run in this one. Nothing was deleted. The file is {kept}");
            }
            catch (JsonException) { }     // LoadAll reports it
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _activity.Error("recipes", $"{name} is still in Recipes. Cuetra could not check it or move it to {folder}: {ex.Message}");
            }
        }
        return moved;
    }

    bool Loads(JsonObject root)
    {
        try
        {
            if (root.Deserialize<Recipe>(Json.Pretty) is not { } recipe) return false;
            Upgrade(recipe);
            return Validate(recipe).Count == 0;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// Folds old one-recipe files into their group's file. The original goes to Backups/Converted first.
    /// Files with problems are left where they are, so nothing is lost. Returns how many were moved.
    /// </summary>
    public int MoveSingleFilesIntoGroups()
    {
        var moved = 0;
        foreach (var file in GroupFiles.RecipeFiles(_dir).ToList())
        {
            Recipe? recipe;
            try
            {
                var c = GroupFiles.Read(file);
                if (c.IsGroupFile) continue;
                recipe = c.Root.Deserialize<Recipe>(Json.Pretty);
            }
            catch (JsonException) { continue; }     // LoadAll reports it
            if (recipe is null) continue;
            if (string.IsNullOrWhiteSpace(recipe.Id)) recipe.Id = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(recipe.Name)) recipe.Name = recipe.Id;
            if (Validate(recipe).Count > 0) continue;
            if (IdsInGroupFiles().Contains(recipe.Id)) continue;   // already in a group file: LoadAll reports the clash

            if (_deletedDir is not null)
            {
                var converted = Path.Combine(Path.GetDirectoryName(_deletedDir)!, "Converted");
                Directory.CreateDirectory(converted);
                File.Copy(file, Path.Combine(converted, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{Path.GetFileName(file)}"), overwrite: true);
            }
            recipe.SourceFile = file;
            Save(recipe);
            moved++;
        }
        if (moved > 0) _activity.Info("recipes", $"Moved {moved} recipe file(s) into one file per group. The originals are in Backups/Converted.");
        return moved;
    }

    HashSet<string> IdsInGroupFiles()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in GroupFiles.RecipeFiles(_dir))
        {
            try
            {
                if (GroupFiles.Read(file).Recipes is { } list)
                    foreach (var r in list) if (r?["id"]?.ToString() is { } id) ids.Add(id);
            }
            catch (JsonException) { }
        }
        return ids;
    }

    /// <summary>Steps saved under an old kind open as the step that took over, with their settings.</summary>
    public static bool Upgrade(Recipe recipe)
    {
        var changed = Steps.SoundStep.UpgradeAll(recipe.Steps) | Steps.WaitStep.UpgradeAll(recipe.Steps) | Steps.RewardSteps.UpgradeAll(recipe.Steps);
        foreach (var state in recipe.States ?? new())
            changed |= Steps.SoundStep.UpgradeAll(state.Steps) | Steps.WaitStep.UpgradeAll(state.Steps) | Steps.RewardSteps.UpgradeAll(state.Steps);
        return changed;
    }

    public List<string> Validate(Recipe recipe)
    {
        var issues = new List<string>();
        if (!IdPattern().IsMatch(recipe.Id)) issues.Add($"Id '{recipe.Id}' may only use letters, digits, '-' and '_'.");
        for (var i = 0; i < recipe.Triggers.Count; i++)
        {
            var t = recipe.Triggers[i];
            if (t.SharesCommand) { }   // the command it shares has the words
            else if (t.Kind == TriggerKind.Command && string.IsNullOrWhiteSpace(t.Command)) issues.Add($"triggers[{i}]: command trigger needs 'command', for example \"!hello\".");
            else if (t.Kind == TriggerKind.Command && CommandMatching.Validate(t) is { } issue) issues.Add($"triggers[{i}]: {issue}");
            foreach (var problem in TriggerBlocks.Problems(t)) issues.Add($"triggers[{i}]: {problem}");
            if (t.Kind == TriggerKind.Timer && string.IsNullOrWhiteSpace(t.Timer)) issues.Add($"triggers[{i}]: timer trigger needs 'timer', the timer id (or \"*\" for any).");
            if (t.Kind == TriggerKind.Event && Catalog.NeedsAt(t.Type) && Timers.TimerSnapshot.ParseDuration(t.At ?? "") is null or 0)
                issues.Add($"triggers[{i}]: {Catalog.TriggerFor(t)?.Title ?? t.Type} needs 'at', a time like 1:00:00 or 30m.");
            if (t.Kind == TriggerKind.Event && string.Equals(t.Type, Hotkey.Type, StringComparison.OrdinalIgnoreCase) && Hotkey.Parse(t.Gesture) is null)
                issues.Add($"triggers[{i}]: Key Press needs a gesture. {Hotkey.Hint}");

            if (t.Kind == TriggerKind.Event && string.IsNullOrWhiteSpace(t.Type)) issues.Add($"triggers[{i}]: event trigger needs 'type', for example \"raid\".");
        }
        if (RecipeStates.HasStates(recipe))
        {
            RecipeStates.Normalize(recipe);
            issues.AddRange(RecipeStates.Problems(recipe));
            foreach (var state in recipe.States!) issues.AddRange(_steps.Validate(state.Steps).Select(i => $"{state.Name}: {i}"));
        }
        else
        {
            // No steps is fine: a new recipe starts empty, and running it says so in Activity.
            issues.AddRange(_steps.Validate(recipe.Steps));
        }
        // A recipe with no triggers is allowed: it runs from the Test button or from another recipe.
        return issues;
    }

    /// <summary>
    /// Writes the recipe into its group's file (moving it there if its group changed). The new file is
    /// written before the old entry is removed, so a failure never loses the recipe.
    /// </summary>
    public void Save(Recipe recipe)
    {
        var issues = Validate(recipe);
        if (issues.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, issues));
        Scripts?.Write(recipe);
        var target = recipe.SourceFile is { } current && File.Exists(current) && GroupFiles.Read(current) is { IsGroupFile: true } c
                     && string.Equals(c.Group ?? "", recipe.Group?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)
            ? current
            : GroupFiles.PathForGroup(_dir, recipe.Group);
        GroupFiles.Upsert(target, recipe.Group, recipe);
        if (recipe.SourceFile is { } old && !string.Equals(Path.GetFullPath(old), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            GroupFiles.Remove(old, recipe.Id);
        recipe.SourceFile = target;
    }

    /// <summary>A new, disabled recipe with no steps, saved to disk. The id comes from the name.</summary>
    public Recipe Create(string name, string? group = null, IEnumerable<string>? takenIds = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Give the recipe a name.");
        var recipe = new Recipe
        {
            Id = UniqueId(Slug(name), takenIds),
            Name = name.Trim(),
            Enabled = false,
            Group = string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
        };
        Save(recipe);
        _activity.Info("recipes", $"Created recipe {recipe.Name} ({Path.GetFileName(recipe.SourceFile)}). It starts turned off.");
        return recipe;
    }

    /// <summary>Copies a recipe to a new file. The copy starts turned off so it never fires twice by surprise.</summary>
    public Recipe Duplicate(Recipe source, IEnumerable<string>? takenIds = null)
    {
        var copy = JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(source, Json.Pretty), Json.Pretty)!;
        copy.Id = UniqueId(source.Id + "-copy", takenIds);
        copy.Name = source.Name + " (copy)";
        copy.Enabled = false;
        copy.SourceFile = null;
        Save(copy);
        _activity.Info("recipes", $"Duplicated {source.Name} as {copy.Name}. The copy starts turned off.");
        return copy;
    }

    /// <summary>Takes a recipe out of its file. With a deleted folder set, a copy is kept there (and can be put back).</summary>
    public string? Delete(Recipe recipe)
    {
        var path = recipe.SourceFile ?? throw new FileNotFoundException($"{recipe.Name} is not saved in the Recipes folder.");
        if (!File.Exists(path)) throw new FileNotFoundException($"{Path.GetFileName(path)} is not in the Recipes folder any more.");
        string? keptAt = null;
        if (_deletedDir is not null)
        {
            keptAt = Path.Combine(_deletedDir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{recipe.Id}.json");
            AtomicFile.WriteJson(keptAt, recipe);
        }
        GroupFiles.Remove(path, recipe.Id);
        _activity.Info("recipes", keptAt is null ? $"Deleted {recipe.Name}." : $"Deleted {recipe.Name}. A copy is in Backups/Deleted in case you want it back.");
        return keptAt;
    }

    /// <summary>Saves the order of the recipes in a group, as listed in the app.</summary>
    public void Reorder(string? group, IReadOnlyList<string> ids)
    {
        var path = GroupFiles.PathForGroup(_dir, group);
        if (GroupFiles.Reorder(path, ids)) _activity.Info("recipes", $"Reordered {(string.IsNullOrWhiteSpace(group) ? "recipes without a group" : group)}.");
    }

    public void SaveGroups(IEnumerable<RecipeGroup> groups) =>
        AtomicFile.WriteJson(Path.Combine(_dir, GroupsFile), groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)).ToList());

    public static bool IsId(string id) => IdPattern().IsMatch(id);

    public static string Slug(string name)
    {
        var chars = name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '-').ToArray();
        var slug = Regex.Replace(new string(chars), "-+", "-").Trim('-');
        return slug.Length == 0 ? "recipe" : slug;
    }

    string UniqueId(string wanted, IEnumerable<string>? takenIds)
    {
        var taken = new HashSet<string>(takenIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var onDisk = GroupFiles.ReadIds(_dir);
        bool Free(string id) => !taken.Contains(id) && !onDisk.Contains(id);
        if (Free(wanted)) return wanted;
        for (var n = 2; ; n++) if (Free($"{wanted}-{n}")) return $"{wanted}-{n}";
    }

    List<RecipeGroup> LoadGroups(List<RecipeProblem> problems, IEnumerable<Recipe> recipes)
    {
        List<RecipeGroup> groups;
        try { groups = AtomicFile.ReadJson<List<RecipeGroup>>(Path.Combine(_dir, GroupsFile)) ?? new(); }
        catch (JsonException ex)
        {
            problems.Add(new RecipeProblem(GroupsFile, $"Not valid JSON: {ex.Message}"));
            groups = new();
        }
        groups = groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)).GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        // A group named in a recipe but not in _groups.json still shows up, and so does a folder.
        foreach (var name in recipes.Select(r => r.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!groups.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
                groups.Add(new RecipeGroup { Name = name! });
        foreach (var g in groups)
        {
            g.Folders = (g.Folders ?? new()).Where(f => !string.IsNullOrWhiteSpace(f.Name))
                .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToList();
            foreach (var folder in recipes.Where(r => string.Equals(r.Group, g.Name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Folder))
                         .Select(r => r.Folder!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!g.Folders.Any(f => string.Equals(f.Name, folder, StringComparison.OrdinalIgnoreCase)))
                    g.Folders.Add(new RecipeFolder { Name = folder });
            if (g.Folders.Count == 0) g.Folders = null;
        }
        return groups;
    }

    public void SaveQueues(IEnumerable<QueueDefinition> queues) =>
        AtomicFile.WriteJson(Path.Combine(_dir, QueuesFile), queues.ToList());

    List<QueueDefinition> LoadQueues(List<RecipeProblem> problems)
    {
        var path = Path.Combine(_dir, QueuesFile);
        try
        {
            var queues = AtomicFile.ReadJson<List<QueueDefinition>>(path) ?? new List<QueueDefinition>();
            foreach (var q in queues)
            {
                if (q.MaxRunning is < 1)
                {
                    problems.Add(new RecipeProblem(QueuesFile, $"Queue '{q.Name}': maxRunning must be 1 or more, not {q.MaxRunning}. Using {QueueDefinition.DefaultMaxRunning}."));
                    q.MaxRunning = null;
                }
                if (q.MaxWaiting is < 0)
                {
                    problems.Add(new RecipeProblem(QueuesFile, $"Queue '{q.Name}': maxWaiting must be 0 or more, not {q.MaxWaiting}. Using {QueueDefinition.DefaultMaxWaiting}."));
                    q.MaxWaiting = null;
                }
            }
            return queues;
        }
        catch (JsonException ex)
        {
            problems.Add(new RecipeProblem(QueuesFile, $"Not valid JSON: {ex.Message}"));
            return new List<QueueDefinition>();
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex IdPattern();
}
