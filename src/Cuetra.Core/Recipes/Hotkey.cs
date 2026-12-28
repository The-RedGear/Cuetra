using Cuetra.Core.Events;

namespace Cuetra.Core.Recipes;

public sealed record Hotkey(string Modifier, string Key)
{
    public const string Type = "inputs.key-press";
    public const string Hint = "Use Ctrl, Alt or Shift plus A-Z, 0-9 or F1-F11, like Ctrl+Shift+B.";
    public override string ToString() => Modifier + "+" + Key;

    public static Hotkey? Parse(string? text)
    {
        var parts = (text ?? "").ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        var key = parts[^1];
        if (!(key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) &&
            !Enumerable.Range(1, 11).Any(i => key == $"F{i}")) return null;
        var mods = new[] { "Ctrl", "Alt", "Shift" }.Where(m => parts.Contains(m, StringComparer.OrdinalIgnoreCase)).ToArray();
        return mods.Length > 0 && mods.Length == parts.Length - 1 ? new(string.Join("+", mods), key) : null;
    }

    public ShowEvent Pressed() => new()
    {
        Source = "cuetra", Type = Type,
        Data = new Dictionary<string, object?>
        {
            ["key"] = Key, ["modifier"] = Modifier, ["hotkey"] = ToString(),
            ["hasCtrl"] = Modifier.Contains("Ctrl"), ["hasAlt"] = Modifier.Contains("Alt"), ["hasShift"] = Modifier.Contains("Shift")
        }
    };
}
