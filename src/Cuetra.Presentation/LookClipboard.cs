namespace Cuetra.Presentation;

/// <summary>
/// The icon and color you copied, from a right-click menu or the Icon and color window. One for the
/// whole app, so a look copied on Recipes pastes on a reward, a sound, a quick action button or a
/// step, in any window. Kept until Cuetra closes. It is not the Windows clipboard.
/// </summary>
public static class LookClipboard
{
    static readonly object Gate = new();
    static (string? Icon, string? Color)? _copied;

    /// <summary>The copied look. Icon or Color is null when the copied one had none.</summary>
    public static (string? Icon, string? Color)? Copied { get { lock (Gate) return _copied; } }

    public static bool HasLook => Copied is not null;

    public static void Copy(string? icon, string? color)
    {
        lock (Gate) _copied = (Blank(icon), Blank(color));
    }

    /// <summary>Forgets the copied look. For tests.</summary>
    internal static void Forget()
    {
        lock (Gate) _copied = null;
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
