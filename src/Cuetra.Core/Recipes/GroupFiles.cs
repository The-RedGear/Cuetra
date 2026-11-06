using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Recipes are saved one file per group: UserData/Recipes/points.json holds every recipe in the
/// Points group, with their triggers and steps; ungrouped.json holds the ones without a group.
/// A file with a single recipe object (the old layout) still loads, and is folded into its
/// group's file the next time Cuetra loads.
///
/// Files are edited as JSON trees, so saving one recipe never drops another recipe in the same
/// file, even one that currently has a problem and did not load.
/// </summary>
public static class GroupFiles
{
    public const string UngroupedFile = "ungrouped.json";

    static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>A parsed recipe file. Recipes is null for the old one-recipe layout.</summary>
    public sealed record FileContent(string? Group, JsonArray? Recipes, JsonObject Root)
    {
        public bool IsGroupFile => Recipes is not null;
    }

    public static FileContent Read(string path)
    {
        var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: ReadOptions) as JsonObject
                   ?? throw new JsonException("The file must hold a JSON object.");
        if (node["recipes"] is JsonArray list)
        {
            var group = node["group"] is JsonValue v && v.TryGetValue<string>(out var g) && !string.IsNullOrWhiteSpace(g) ? g.Trim() : null;
            return new FileContent(group, list, node);
        }
        return new FileContent(null, null, node);
    }

    public static string FileNameFor(string? group) =>
        string.IsNullOrWhiteSpace(group) ? UngroupedFile : RecipeStore.Slug(group) + ".json";

    /// <summary>The file that holds a group: an existing file whose "group" matches, or a new free name.</summary>
    public static string PathForGroup(string dir, string? group)
    {
        foreach (var file in RecipeFiles(dir))
        {
            try
            {
                var c = Read(file);
                if (c.IsGroupFile && string.Equals(c.Group ?? "", group?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) return file;
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        var wanted = Path.Combine(dir, FileNameFor(group));
        if (!File.Exists(wanted)) return wanted;
        var stem = Path.GetFileNameWithoutExtension(wanted);
        for (var n = 2; ; n++)
        {
            var p = Path.Combine(dir, $"{stem}-{n}.json");
            if (!File.Exists(p)) return p;
        }
    }

    public static IEnumerable<string> RecipeFiles(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.json").Where(f => !Path.GetFileName(f).StartsWith('_')).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();

    /// <summary>Every recipe id written in the folder, in either layout, loaded or not.</summary>
    public static HashSet<string> ReadIds(string dir)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in RecipeFiles(dir))
        {
            try
            {
                var c = Read(file);
                if (c.Recipes is { } list)
                    foreach (var r in list) { if (Id(r) is { } id) ids.Add(id); }
                else ids.Add(Id(c.Root) ?? Path.GetFileNameWithoutExtension(file));
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return ids;
    }

    /// <summary>Writes one recipe into a group file, replacing the entry with the same id or adding it.</summary>
    public static void Upsert(string path, string? group, Recipe recipe)
    {
        JsonObject root;
        JsonArray list;
        if (File.Exists(path) && Read(path) is { IsGroupFile: true } c)
        {
            root = c.Root;
            list = c.Recipes!;
        }
        else
        {
            list = new JsonArray();
            root = new JsonObject { ["group"] = string.IsNullOrWhiteSpace(group) ? null : group.Trim(), ["recipes"] = list };
        }
        var node = JsonSerializer.SerializeToNode(recipe, Json.Pretty)!;
        var at = IndexOf(list, recipe.Id);
        if (at >= 0) list[at] = node;
        else list.Add(node);
        Write(path, root);
    }

    /// <summary>Takes a recipe out of its file. A group file left empty is deleted; so is an old one-recipe file.</summary>
    public static void Remove(string path, string id)
    {
        if (!File.Exists(path)) return;
        var c = Read(path);
        if (!c.IsGroupFile) { File.Delete(path); return; }
        var at = IndexOf(c.Recipes!, id);
        if (at < 0) return;
        c.Recipes!.RemoveAt(at);
        if (c.Recipes.Count == 0) File.Delete(path);
        else Write(path, c.Root);
    }

    /// <summary>
    /// Puts the recipes in a group file in the given order (the order you see in the app). Entries
    /// not named in the list, such as a recipe that failed to load, keep going after the named ones.
    /// Returns false when the file is not a group file or nothing changed.
    /// </summary>
    public static bool Reorder(string path, IReadOnlyList<string> ids)
    {
        if (!File.Exists(path) || Read(path) is not { IsGroupFile: true } c) return false;
        var list = c.Recipes!;
        var before = list.Select(Id).ToList();
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < ids.Count; i++) rank.TryAdd(ids[i], i);
        var nodes = list.Select((n, i) => (Node: n, Index: i)).ToList();
        var ordered = nodes
            .OrderBy(x => Id(x.Node) is { } id && rank.TryGetValue(id, out var r) ? r : ids.Count + x.Index)
            .Select(x => x.Node)
            .ToList();
        if (ordered.Select(Id).SequenceEqual(before)) return false;
        list.Clear();
        foreach (var n in ordered) list.Add(n);
        Write(path, c.Root);
        return true;
    }

    /// <summary>Writes a whole group file (starter content).</summary>
    public static void WriteGroup(string path, string? group, IEnumerable<Recipe> recipes)
    {
        var list = new JsonArray(recipes.Select(r => JsonSerializer.SerializeToNode(r, Json.Pretty)).ToArray());
        Write(path, new JsonObject { ["group"] = string.IsNullOrWhiteSpace(group) ? null : group, ["recipes"] = list });
    }

    static int IndexOf(JsonArray list, string id)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(Id(list[i]), id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    static string? Id(JsonNode? n) =>
        n is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static void Write(string path, JsonObject root) =>
        AtomicFile.WriteAllText(path, root.ToJsonString(Json.Pretty) + Environment.NewLine);
}
