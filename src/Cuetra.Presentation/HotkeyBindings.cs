using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

public sealed class HotkeyBindings(Func<int, Hotkey, bool> register, Action<int> release, Action<string> error) : IDisposable
{
    readonly Dictionary<int, Hotkey> active = new();
    int next;
    bool disposed;

    public Hotkey? Lookup(int id) => active.GetValueOrDefault(id);

    /// <param name="more">Shortcuts other parts of Cuetra want, like PNG Tuber expressions, with who wants each.</param>
    public void Refresh(IEnumerable<Recipe> recipes, IEnumerable<(Hotkey Chord, string Owner)>? more = null)
    {
        if (disposed) return;
        var wanted = new Dictionary<Hotkey, string>();
        foreach (var recipe in recipes.Where(r => r.Enabled))
        foreach (var t in recipe.Triggers.Where(t => t.Enabled && t.Kind == TriggerKind.Event &&
                     string.Equals(t.Type, Hotkey.Type, StringComparison.OrdinalIgnoreCase)))
        {
            if (Hotkey.Parse(t.Gesture) is { } chord && (t.Source is null or "" or "*" || t.Source.Equals("cuetra", StringComparison.OrdinalIgnoreCase)))
                wanted.TryAdd(chord, recipe.Id);
            else error($"{recipe.Id}: Edit Key Press and choose Cuetra. {Hotkey.Hint}");
        }
        foreach (var (chord, owner) in more ?? [])
            wanted.TryAdd(chord, owner);
        foreach (var (id, chord) in active.ToArray())
        {
            if (wanted.Remove(chord)) continue;
            active.Remove(id);
            release(id);
        }
        foreach (var (chord, recipe) in wanted)
        {
            if (active.Count >= 0xbfff) { error("Too many hotkeys. Disable some recipes."); break; }
            do next = next % 0xbfff + 1; while (active.ContainsKey(next));
            if (register(next, chord)) active.Add(next, chord);
            else error($"{recipe}: Windows could not reserve {chord}. Close conflicting apps or choose another shortcut.");
        }
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var id in active.Keys) release(id);
        active.Clear();
    }
}
