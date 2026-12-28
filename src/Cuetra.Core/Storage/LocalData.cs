namespace Cuetra.Core.Storage;

/// <summary>
/// %LocalAppData%\Cuetra: update downloads, the overlay preview's browser profile, the list of folders
/// a show was last opened in, and the show itself when Cuetra's own folder cannot hold it.
/// </summary>
public static class LocalData
{
    /// <summary>Points Cuetra at another folder instead, so a release can be tried without touching the real one.</summary>
    public const string Variable = "CUETRA_LOCALDATA";

    public static string Root => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } other
        ? Path.GetFullPath(other)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cuetra");
}
