using System.Text.Json;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

public sealed record RecipeProblem(string File, string Message);

public sealed record RecipeLoadReport(IReadOnlyList<Recipe> Recipes, IReadOnlyList<QueueDefinition> Queues, IReadOnlyList<RecipeProblem> Problems, IReadOnlyList<RecipeGroup>? Groups = null);

/// <summary>
/// Reads and writes UserData/Recipes. One file per recipe, named by id. A recipe with problems is
/// not loaded, and every problem is reported with its file name. Nothing is skipped silently.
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

    public RecipeLoadReport LoadAll()
    {
        var recipes = new List<Recipe>();
        var problems = new List<RecipeProblem>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(_dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('_')) continue;

            Recipe? recipe;
            try
            {
                recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(file), Json.Pretty);
            }
            catch (JsonException ex)
            {
                problems.Add(new RecipeProblem(name, $"Not valid JSON (line {ex.LineNumber + 1}): {ex.Message}"));
                continue;
            }
            if (recipe is null) { problems.Add(new RecipeProblem(name, "File is empty.")); continue; }

            recipe.SourceFile = file;
            if (string.IsNullOrWhiteSpace(recipe.Id)) recipe.Id = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(recipe.Name)) recipe.Name = recipe.Id;

            var issues = Validate(recipe);
            if (seen.TryGetValue(recipe.Id, out var other)) issues.Add($"Id '{recipe.Id}' is already used by {other}.");

            if (issues.Count > 0)
            {
                problems.AddRange(issues.Select(i => new RecipeProblem(name, i)));
                continue;
            }
            seen[recipe.Id] = name;
            recipes.Add(recipe);
        }

        var queues = LoadQueues(problems);
        var groups = LoadGroups(problems, recipes);
        foreach (var p in problems) _activity.Error("recipes", $"{p.File}: {p.Message}");
        _activity.Info("recipes", $"Loaded {recipes.Count} recipe(s){(problems.Count > 0 ? $", {problems.Select(p => p.File).Distinct().Count()} file(s) have problems" : "")}.");
        return new RecipeLoadReport(recipes, queues, problems, groups);
    }

    public List<string> Validate(Recipe recipe)
    {
        var issues = new List<string>();
        if (!IdPattern().IsMatch(recipe.Id)) issues.Add($"Id '{recipe.Id}' may only use letters, digits, '-' and '_'.");
        for (var i = 0; i < recipe.Triggers.Count; i++)
        {
            var t = recipe.Triggers[i];
            if (t.Kind == TriggerKind.Command && string.IsNullOrWhiteSpace(t.Command)) issues.Add($"triggers[{i}]: command trigger needs 'command', for example \"!hello\".");
            if (t.Kind == TriggerKind.Command && t.Command is { } c && c.Any(char.IsWhiteSpace)) issues.Add($"triggers[{i}]: command \"{c}\" cannot contain spaces.");
            if (t.Kind == TriggerKind.Timer && string.IsNullOrWhiteSpace(t.Timer)) issues.Add($"triggers[{i}]: timer trigger needs 'timer', the timer id (or \"*\" for any).");
            if (t.Kind == TriggerKind.Event && string.IsNullOrWhiteSpace(t.Type)) issues.Add($"triggers[{i}]: event trigger needs 'type', for example \"raid\".");
        }
        if (recipe.Steps.Count == 0) issues.Add("Has no steps.");
        issues.AddRange(_steps.Validate(recipe.Steps));
        // A recipe with no triggers is allowed: it runs from the Test button or from another recipe.
        return issues;
    }

    public void Save(Recipe recipe)
    {
        var issues = Validate(recipe);
        if (issues.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, issues));
        var path = recipe.SourceFile ?? Path.Combine(_dir, recipe.Id + ".json");
        AtomicFile.WriteJson(path, recipe);
        recipe.SourceFile = path;
    }

    /// <summary>A new, disabled recipe with one log step, saved to disk. The id comes from the name.</summary>
    public Recipe Create(string name, string? group = null, IEnumerable<string>? takenIds = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Give the recipe a name.");
        var recipe = new Recipe
        {
            Id = UniqueId(Slug(name), takenIds),
            Name = name.Trim(),
            Enabled = false,
            Group = string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
            Icon = "bolt",
            Steps = { new Step { Kind = "log", Args = { ["message"] = $"{name.Trim()} ran for %user%." } } },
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

    /// <summary>Removes a recipe file. With a deleted folder set, the file is moved there (and can be put back).</summary>
    public string? Delete(Recipe recipe)
    {
        var path = recipe.SourceFile ?? Path.Combine(_dir, recipe.Id + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException($"{Path.GetFileName(path)} is not in the Recipes folder any more.");
        string? movedTo = null;
        if (_deletedDir is not null)
        {
            Directory.CreateDirectory(_deletedDir);
            movedTo = Path.Combine(_deletedDir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{Path.GetFileName(path)}");
            File.Move(path, movedTo);
        }
        else File.Delete(path);
        _activity.Info("recipes", movedTo is null ? $"Deleted {recipe.Name}." : $"Deleted {recipe.Name}. The file was moved to Backups/Deleted in case you want it back.");
        return movedTo;
    }

    public void SaveGroups(IEnumerable<RecipeGroup> groups) =>
        AtomicFile.WriteJson(Path.Combine(_dir, GroupsFile), groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)).ToList());

    public static string Slug(string name)
    {
        var chars = name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '-').ToArray();
        var slug = Regex.Replace(new string(chars), "-+", "-").Trim('-');
        return slug.Length == 0 ? "recipe" : slug;
    }

    string UniqueId(string wanted, IEnumerable<string>? takenIds)
    {
        var taken = new HashSet<string>(takenIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        bool Free(string id) => !taken.Contains(id) && !File.Exists(Path.Combine(_dir, id + ".json"));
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
        // A group named in a recipe but not in _groups.json still shows up.
        foreach (var name in recipes.Select(r => r.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!groups.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
                groups.Add(new RecipeGroup { Name = name! });
        return groups;
    }

    public void SaveQueues(IEnumerable<QueueDefinition> queues) =>
        AtomicFile.WriteJson(Path.Combine(_dir, QueuesFile), queues.ToList());

    List<QueueDefinition> LoadQueues(List<RecipeProblem> problems)
    {
        var path = Path.Combine(_dir, QueuesFile);
        try
        {
            return AtomicFile.ReadJson<List<QueueDefinition>>(path) ?? new List<QueueDefinition>();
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
