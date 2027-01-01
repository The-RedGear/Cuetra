using Cuetra.Core.Events;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes;

public sealed class CommandOptions
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Deny { get; set; }
    public List<string> Users { get; set; } = new();
    public List<string> Groups { get; set; } = new();
    public bool PersistCounter { get; set; }
    public bool PersistUserCounter { get; set; }
    /// <summary>Labels like Spammy, the same tags rewards use. A stream mode can turn off every command with a tag.</summary>
    public List<string> Tags { get; set; } = new();

    public bool Allows(Actor? actor, ViewerGroups? groups)
    {
        if (actor?.HasRole(Roles.Broadcaster) == true) return true;
        var listed = Users.Count + Groups.Count == 0 || actor != null &&
            (Users.Any(u => string.Equals(u.TrimStart('@'), actor.Login, StringComparison.OrdinalIgnoreCase)) ||
             Groups.Any(g => groups?.IsIn(actor, g) == true));
        return listed != Deny;
    }
}

public sealed class CommandCounters(string? directory = null)
{
    readonly object gate = new();
    readonly Dictionary<string, Dictionary<string,long>> cache = new();

    /// <summary>Sets one count by hand (the Commands page's Used pill). The next use counts on from it.</summary>
    public void Set(string key, string viewer, long value, bool persist)
    {
        lock (gate)
        {
            var path = PathOf(key);
            if (!cache.TryGetValue(key, out var values))
                values = persist && path != null && File.Exists(path) ? AtomicFile.ReadJson<Dictionary<string, long>>(path) ?? new() : new();
            values[viewer] = Math.Max(0, value);
            if (path != null && persist) AtomicFile.WriteJson(path, values);
            cache[key] = values;
        }
    }

    string? PathOf(string key) => directory == null ? null
        : Path.Combine(directory, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))) + ".json");

    public long Update(string key, string? viewer, bool persist, bool preview = false)
    {
        lock (gate)
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
            var path = directory == null ? null : Path.Combine(directory, hash + ".json");
            if (!cache.TryGetValue(key, out var values))
                values = persist && path != null && File.Exists(path) ? AtomicFile.ReadJson<Dictionary<string,long>>(path) ?? new() : new();
            var next = viewer == null ? 0 : values.GetValueOrDefault(viewer) + 1;
            if (preview) return next;
            if (viewer == null) values = new();
            else values[viewer] = next;
            if (path != null)
            {
                if (persist) AtomicFile.WriteJson(path, values);
                else if (File.Exists(path)) File.Delete(path);
            }
            cache[key] = values;
            return next;
        }
    }
}
