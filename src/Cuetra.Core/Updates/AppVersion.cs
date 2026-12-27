using System.Reflection;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Updates;

/// <summary>
/// Cuetra's version, as the window title and Settings show it. It comes from &lt;Version&gt; in
/// Directory.Build.props, which tools\release.ps1 sets and tags as vMAJOR.MINOR.PATCH, so the
/// title, the GitHub release and the update check always agree.
/// </summary>
public static class AppVersion
{
    public static string Current { get; } = Of(typeof(AppVersion).Assembly);

    /// <summary>MAJOR.MINOR.PATCH of an assembly, like 1.10.0.</summary>
    public static string Of(Assembly assembly) =>
        assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "0.0.0";

    /// <summary>The main window's title: "Cuetra (v1.10.0)", like Streamer.bot shows its version.</summary>
    public static string WindowTitle(string version) => $"Cuetra (v{version})";
}

/// <summary>A release version: vMAJOR.MINOR.PATCH. Previews (v1.2.0-beta.1) are not offered as updates.</summary>
public readonly record struct ReleaseVersion(int Major, int Minor, int Patch) : IComparable<ReleaseVersion>
{
    static readonly Regex Pattern = new(@"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})$", RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        var m = Pattern.Match((text ?? "").Trim());
        if (!m.Success) return false;
        version = new ReleaseVersion(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        return true;
    }

    public int CompareTo(ReleaseVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
