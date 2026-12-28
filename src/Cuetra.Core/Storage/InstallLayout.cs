namespace Cuetra.Core.Storage;

/// <summary>
/// Where Cuetra is installed. A release keeps Cuetra.exe at the top of its folder and every program
/// file in "app", so AppContext.BaseDirectory is the app folder and not the one a streamer sees. A
/// copy built from source, and releases up to 0.1.0-alpha.2, have everything in one folder.
/// </summary>
public static class InstallLayout
{
    public const string ProgramFolder = "app";
    public const string Executable = "Cuetra.exe";

    /// <summary>The folder a streamer sees: the one with Cuetra.exe in it.</summary>
    public static string Root => RootOf(AppContext.BaseDirectory);

    public static string RootOf(string programFolder)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFolder));
        return string.Equals(Path.GetFileName(folder), ProgramFolder, StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(folder) is { } parent && File.Exists(Path.Combine(parent, Executable))
            ? parent
            : folder;
    }
}
