using Cuetra.Core.Storage;

namespace Cuetra.Core.Ai;

/// <summary>What an AI app connected to Cuetra may do. Each tool needs one of these turned on.</summary>
public enum AiPermission
{
    /// <summary>Read recipes, the step and trigger lists, variables and Activity. Change nothing.</summary>
    Read,
    /// <summary>Simulate recipes and check code: nothing reaches chat, OBS or Twitch.</summary>
    Simulate,
    /// <summary>Create recipes and change them, code steps included.</summary>
    Edit,
    /// <summary>Test code: runs C# or Python on this PC. Steps it calls are simulated, the code itself is not.</summary>
    TestCode,
    /// <summary>Run recipes for real, the way a trigger would.</summary>
    Run,
    /// <summary>Send chat messages as you.</summary>
    Chat,
    /// <summary>Set global variables.</summary>
    Variables,
}

/// <summary>
/// Connections > AI assistants, saved in UserData/Connections/ai-assistants.json. Off until the
/// streamer turns it on. The key apps sign in with lives in SecretStore, never in this file.
/// </summary>
public sealed class AiSettings
{
    public const string FileName = "ai-assistants.json";
    public const string KeyName = "ai-assistants-key";
    public const int DefaultPort = 7474;

    public bool Enabled { get; set; }
    public int Port { get; set; } = DefaultPort;
    public bool AllowRead { get; set; } = true;
    public bool AllowSimulate { get; set; } = true;
    public bool AllowEdit { get; set; } = true;
    public bool AllowTestCode { get; set; }
    public bool AllowRun { get; set; }
    public bool AllowChat { get; set; }
    public bool AllowVariables { get; set; }

    public bool Allows(AiPermission p) => p switch
    {
        AiPermission.Read => AllowRead,
        AiPermission.Simulate => AllowSimulate,
        AiPermission.Edit => AllowEdit,
        AiPermission.TestCode => AllowTestCode,
        AiPermission.Run => AllowRun,
        AiPermission.Chat => AllowChat,
        AiPermission.Variables => AllowVariables,
        _ => false,
    };

    /// <summary>The words the AI assistants page uses for each permission, so refusals name the same box.</summary>
    public static string Label(AiPermission p) => p switch
    {
        AiPermission.Read => "Read recipes and Activity",
        AiPermission.Simulate => "Simulate recipes and check code",
        AiPermission.Edit => "Create and edit recipes",
        AiPermission.TestCode => "Test code on this PC",
        AiPermission.Run => "Run recipes for real",
        AiPermission.Chat => "Send chat messages",
        AiPermission.Variables => "Change variables",
        _ => p.ToString(),
    };

    public static AiSettings Load(UserDataPaths paths)
    {
        var path = Path.Combine(paths.Connections, FileName);
        if (!File.Exists(path)) return new AiSettings();
        return AtomicFile.ReadJson<AiSettings>(path) ?? new AiSettings();
    }

    public void Save(UserDataPaths paths)
    {
        Directory.CreateDirectory(paths.Connections);
        AtomicFile.WriteJson(Path.Combine(paths.Connections, FileName), this);
    }

    /// <summary>A new random key: 32 bytes, URL safe, so it pastes cleanly into any app's settings.</summary>
    public static string NewKey() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
