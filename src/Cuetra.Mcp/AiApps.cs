using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Mcp;

/// <summary>An AI app Cuetra can set up in one click.</summary>
public enum AiAppKind { ClaudeCode, ClaudeDesktop, Cursor, VsCode }

public sealed class AiAppException(string message) : Exception(message);

/// <summary>Where to look on this PC. Tests point these at a temp folder and a fake command runner.</summary>
public sealed record AiAppPlaces(string Home, string AppData, string LocalAppData, Func<string, string?> FindOnPath)
{
    public static AiAppPlaces ThisPc() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        FindOnSystemPath);

    /// <summary>The first claude.exe, claude.cmd or claude on PATH, like a terminal would run.</summary>
    static string? FindOnSystemPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in new[] { ".exe", ".cmd", ".bat", "" })
            {
                string candidate;
                try { candidate = Path.Combine(dir.Trim('"'), name + ext); } catch (ArgumentException) { continue; }
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }
}

/// <summary>
/// Finds Claude Code, Cursor and VS Code on this PC and adds Cuetra's MCP server to them, so the
/// streamer presses Connect instead of copying a command or JSON. Claude Code is set up through its
/// own command (claude mcp add); Cursor and VS Code through their mcp.json, keeping everything else
/// in the file. A file Cuetra can't safely rewrite (comments, broken JSON) is left alone with a message.
/// </summary>
public sealed class AiApps(AiAppPlaces places, Func<string, IReadOnlyList<string>, CancellationToken, Task<(int Exit, string Output)>>? run = null)
{
    public const string Name = "cuetra";

    readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<(int Exit, string Output)>> _run = run ?? RunAsync;

    public static string Label(AiAppKind app) => app switch { AiAppKind.ClaudeCode => "Claude Code", AiAppKind.ClaudeDesktop => "Claude Desktop", AiAppKind.Cursor => "Cursor", _ => "VS Code" };

    /// <summary>
    /// Which app this is, from the name it gives when it connects (claude-code, claude-ai, Cursor,
    /// Visual Studio Code). Null for any other app.
    /// </summary>
    public static AiAppKind? FromClient(string? name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant();
        if (n.Contains("claude-code") || n.Contains("claude code")) return AiAppKind.ClaudeCode;
        if (n.Contains("claude")) return AiAppKind.ClaudeDesktop;
        if (n.Contains("cursor")) return AiAppKind.Cursor;
        if (n.Contains("visual studio code") || n.Contains("vscode")) return AiAppKind.VsCode;
        return null;
    }

    /// <summary>Claude Desktop from the Microsoft Store keeps its settings inside its package folder, not in AppData.</summary>
    string ClaudeDesktopFolder
    {
        get
        {
            var packages = Path.Combine(places.LocalAppData, "Packages");
            try
            {
                if (Directory.Exists(packages) && Directory.GetDirectories(packages, "Claude_*").FirstOrDefault() is { } store)
                    return Path.Combine(store, "LocalCache", "Roaming", "Claude");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return Path.Combine(places.AppData, "Claude");
        }
    }

    /// <summary>The variable in Claude Desktop's setup that carries the key, so the key never sits in a command line.</summary>
    public const string DesktopKeyVariable = "CUETRA_AUTH";

    string? ClaudePath => places.FindOnPath("claude") is { } p ? p
        : File.Exists(Path.Combine(places.Home, ".local", "bin", "claude.exe")) ? Path.Combine(places.Home, ".local", "bin", "claude.exe") : null;

    /// <summary>The config file Cuetra writes for the app (Claude Code: the one it reads, written by its own command).</summary>
    public string ConfigFile(AiAppKind app) => app switch
    {
        AiAppKind.ClaudeCode => Path.Combine(places.Home, ".claude.json"),
        AiAppKind.ClaudeDesktop => Path.Combine(ClaudeDesktopFolder, "claude_desktop_config.json"),
        AiAppKind.Cursor => Path.Combine(places.Home, ".cursor", "mcp.json"),
        _ => Path.Combine(places.AppData, "Code", "User", "mcp.json"),
    };

    public bool IsInstalled(AiAppKind app) => app switch
    {
        AiAppKind.ClaudeCode => ClaudePath is not null,
        AiAppKind.ClaudeDesktop => Directory.Exists(ClaudeDesktopFolder) || Directory.Exists(Path.Combine(places.LocalAppData, "AnthropicClaude")),
        AiAppKind.Cursor => Directory.Exists(Path.Combine(places.Home, ".cursor")) || File.Exists(Path.Combine(places.LocalAppData, "Programs", "cursor", "Cursor.exe")),
        _ => Directory.Exists(Path.Combine(places.AppData, "Code", "User")) || File.Exists(Path.Combine(places.LocalAppData, "Programs", "Microsoft VS Code", "Code.exe")),
    };

    /// <summary>True when the app already has Cuetra at this address with this key, so Connect has nothing left to do.</summary>
    public bool IsConnected(AiAppKind app, string url, string key)
    {
        var root = Read(ConfigFile(app), quiet: true);
        var entry = root?[app == AiAppKind.VsCode ? "servers" : "mcpServers"]?[Name];
        if (app == AiAppKind.ClaudeDesktop)
            return entry?["args"] is JsonArray args && args.Any(a => a?.GetValue<string>() == url)
                && entry["env"]?[DesktopKeyVariable]?.GetValue<string>() == $"Bearer {key}";
        return entry?["url"]?.GetValue<string>() == url && entry["headers"]?["Authorization"]?.GetValue<string>() == $"Bearer {key}";
    }

    /// <summary>Adds (or updates) Cuetra in the app. Throws with what went wrong and what to do.</summary>
    public async Task ConnectAsync(AiAppKind app, string url, string key, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(key)) throw new AiAppException("Turn AI apps on first, so there is a key to connect with.");
        if (app == AiAppKind.ClaudeDesktop && places.FindOnPath("npx") is null)
            throw new AiAppException("Claude Desktop reaches apps on this PC through Node.js, which is not installed. Install it from nodejs.org, then press Connect again.");
        if (app == AiAppKind.ClaudeCode) { await ConnectClaudeCodeAsync(url, key, ct).ConfigureAwait(false); return; }

        var path = ConfigFile(app);
        var root = Read(path, quiet: false) ?? new JsonObject();
        var list = app == AiAppKind.VsCode ? "servers" : "mcpServers";
        if (root[list] is not JsonObject servers)
        {
            if (root[list] is not null) throw new AiAppException($"{Label(app)}'s {path} has \"{list}\" in a shape Cuetra does not know, so it was left alone. Use Copy setup under Other app instead.");
            root[list] = servers = new JsonObject();
        }
        servers[Name] = app == AiAppKind.ClaudeDesktop ? DesktopEntry(url, key) : new JsonObject
        {
            ["type"] = "http",
            ["url"] = url,
            ["headers"] = new JsonObject { ["Authorization"] = $"Bearer {key}" },
        };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AiAppException($"Could not save {path} ({ex.Message}). Close {Label(app)} and press Connect again.");
        }
    }

    /// <summary>
    /// Claude Desktop only starts local programs, so it reaches Cuetra through mcp-remote (run by npx).
    /// The key goes in through a variable: a space inside a Windows command line argument would break it.
    /// </summary>
    public static JsonObject DesktopEntry(string url, string key) => new()
    {
        ["command"] = "npx",
        ["args"] = new JsonArray("-y", "mcp-remote", url, "--allow-http", "--header", $"Authorization:${{{DesktopKeyVariable}}}"),
        ["env"] = new JsonObject { [DesktopKeyVariable] = $"Bearer {key}" },
    };

    async Task ConnectClaudeCodeAsync(string url, string key, CancellationToken ct)
    {
        var claude = ClaudePath ?? throw new AiAppException("Claude Code is not on this PC. Install it from claude.com/claude-code, then press Connect.");
        // An older Cuetra entry (another port or key) is replaced, not doubled.
        await _run(claude, new[] { "mcp", "remove", "--scope", "user", Name }, ct).ConfigureAwait(false);
        var (exit, output) = await _run(claude, new[] { "mcp", "add", "--scope", "user", "--transport", "http", Name, url, "--header", $"Authorization: Bearer {key}" }, ct).ConfigureAwait(false);
        if (exit != 0)
        {
            var why = output.Replace(key, "(key)").Trim();
            throw new AiAppException($"Claude Code could not add Cuetra{(why.Length > 0 ? $": {why}" : ".")} Use Copy setup under Other app instead.");
        }
    }

    /// <summary>The app's JSON, or null when there is no file. A file Cuetra must not rewrite throws (unless quiet).</summary>
    static JsonObject? Read(string path, bool quiet)
    {
        string text;
        try { if (!File.Exists(path)) return null; text = File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (quiet) return null;
            throw new AiAppException($"Could not read {path} ({ex.Message}).");
        }
        if (text.Trim().Length == 0) return new JsonObject();
        try { return JsonNode.Parse(text) as JsonObject ?? throw new JsonException(); }
        catch (JsonException)
        {
            if (quiet) return null;
            var lenient = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            try { JsonNode.Parse(text, documentOptions: lenient); }
            catch (JsonException) { throw new AiAppException($"{path} is not valid JSON, so Cuetra left it alone. Fix or delete it, or use Copy setup under Other app instead."); }
            throw new AiAppException($"{path} has comments, which Cuetra would lose by saving it, so it was left alone. Use Copy setup under Other app and paste it in yourself.");
        }
    }

    static async Task<(int, string)> RunAsync(string file, IReadOnlyList<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        Process process;
        try { process = Process.Start(start) ?? throw new AiAppException("Claude Code did not start."); }
        catch (System.ComponentModel.Win32Exception ex) { throw new AiAppException($"Could not run Claude Code ({ex.Message})."); }
        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw new AiAppException("Claude Code took over a minute to answer. Try again.");
            }
            return (process.ExitCode, (await output.ConfigureAwait(false)) + (await error.ConfigureAwait(false)));
        }
    }
}
