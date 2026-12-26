using System.Net;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Mcp;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// One-click Connect for Claude Code, Cursor and VS Code, against a pretend PC in a temp folder and a
/// pretend claude command. Nothing here touches the real apps.
/// </summary>
public class AiAppsTests : IDisposable
{
    readonly string _pc = Path.Combine(Path.GetTempPath(), "cuetra-tests", "pc-" + Guid.NewGuid().ToString("n"));
    readonly List<IReadOnlyList<string>> _claudeCalls = new();
    int _claudeExit;
    string? _claudeExe;

    string Home => Path.Combine(_pc, "home");
    string AppData => Path.Combine(_pc, "roaming");
    string Local => Path.Combine(_pc, "local");

    AiApps Apps() => new(new AiAppPlaces(Home, AppData, Local, name => name == "claude" ? _claudeExe : null), (file, args, ct) =>
    {
        Assert.Equal(_claudeExe, file);
        _claudeCalls.Add(args);
        return Task.FromResult((args[1] == "add" ? _claudeExit : 1, _claudeExit == 0 ? "" : "error: bad header Authorization: Bearer " + args[^1].Split(' ')[^1]));
    });

    public AiAppsTests() { Directory.CreateDirectory(Home); Directory.CreateDirectory(AppData); Directory.CreateDirectory(Local); }
    public void Dispose() { try { Directory.Delete(_pc, true); } catch { } }

    const string Url = "http://127.0.0.1:7474/mcp";
    const string Key = "cuetra-key-123";

    [Fact]
    public void Only_apps_on_this_PC_are_found()
    {
        var apps = Apps();
        Assert.DoesNotContain(Enum.GetValues<AiAppKind>(), apps.IsInstalled);

        _claudeExe = Path.Combine(_pc, "bin", "claude.exe");
        Directory.CreateDirectory(Path.Combine(Home, ".cursor"));
        Directory.CreateDirectory(Path.Combine(AppData, "Code", "User"));
        Assert.All(Enum.GetValues<AiAppKind>(), a => Assert.True(apps.IsInstalled(a)));

        // Claude Code installed by its own installer, not on PATH
        _claudeExe = null;
        Directory.CreateDirectory(Path.Combine(Home, ".local", "bin"));
        File.WriteAllText(Path.Combine(Home, ".local", "bin", "claude.exe"), "");
        Assert.True(apps.IsInstalled(AiAppKind.ClaudeCode));
    }

    [Fact]
    public async Task Cursor_and_VS_Code_get_Cuetra_added_and_keep_everything_else()
    {
        var apps = Apps();
        var cursor = apps.ConfigFile(AiAppKind.Cursor);
        Directory.CreateDirectory(Path.GetDirectoryName(cursor)!);
        File.WriteAllText(cursor, """{"mcpServers":{"github":{"url":"https://example.test/mcp"}},"other":1}""");

        Assert.False(apps.IsConnected(AiAppKind.Cursor, Url, Key));
        await apps.ConnectAsync(AiAppKind.Cursor, Url, Key);
        var c = JsonNode.Parse(File.ReadAllText(cursor))!;
        Assert.Equal("https://example.test/mcp", c["mcpServers"]!["github"]!["url"]!.GetValue<string>());
        Assert.Equal(1, c["other"]!.GetValue<int>());
        Assert.Equal(Url, c["mcpServers"]!["cuetra"]!["url"]!.GetValue<string>());
        Assert.Equal("Bearer " + Key, c["mcpServers"]!["cuetra"]!["headers"]!["Authorization"]!.GetValue<string>());
        Assert.True(apps.IsConnected(AiAppKind.Cursor, Url, Key));
        Assert.False(apps.IsConnected(AiAppKind.Cursor, Url, "a-new-key"));   // after New key, Connect again

        // VS Code: no file yet, and its list is called "servers"
        var vs = apps.ConfigFile(AiAppKind.VsCode);
        Assert.Equal(Path.Combine(AppData, "Code", "User", "mcp.json"), vs);
        await apps.ConnectAsync(AiAppKind.VsCode, Url, Key);
        var v = JsonNode.Parse(File.ReadAllText(vs))!;
        Assert.Equal("http", v["servers"]!["cuetra"]!["type"]!.GetValue<string>());
        Assert.True(apps.IsConnected(AiAppKind.VsCode, Url, Key));

        // Connecting again replaces Cuetra's entry, it doesn't add a second one
        await apps.ConnectAsync(AiAppKind.VsCode, "http://127.0.0.1:9000/mcp", Key);
        Assert.Single(JsonNode.Parse(File.ReadAllText(vs))!["servers"]!.AsObject());
    }

    [Fact]
    public async Task A_file_with_comments_or_broken_JSON_is_left_alone_with_a_message()
    {
        var apps = Apps();
        var vs = apps.ConfigFile(AiAppKind.VsCode);
        Directory.CreateDirectory(Path.GetDirectoryName(vs)!);
        const string withComments = "{\n  // my servers\n  \"servers\": {}\n}";
        File.WriteAllText(vs, withComments);
        var ex = await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.VsCode, Url, Key));
        Assert.Contains("has comments", ex.Message);
        Assert.Equal(withComments, File.ReadAllText(vs));

        File.WriteAllText(vs, "{ \"servers\": ");
        ex = await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.VsCode, Url, Key));
        Assert.Contains("is not valid JSON", ex.Message);
        Assert.False(apps.IsConnected(AiAppKind.VsCode, Url, Key));

        ex = await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.Cursor, Url, ""));
        Assert.Equal("Turn AI assistants on first, so there is a key to connect with.", ex.Message);
    }

    [Fact]
    public async Task Claude_Code_is_set_up_through_its_own_command_and_a_failure_never_shows_the_key()
    {
        var apps = Apps();
        var missing = await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.ClaudeCode, Url, Key));
        Assert.StartsWith("Claude Code is not on this PC.", missing.Message);

        _claudeExe = Path.Combine(_pc, "bin", "claude.cmd");
        await apps.ConnectAsync(AiAppKind.ClaudeCode, Url, Key);
        Assert.Equal(new[] { "mcp", "remove", "--scope", "user", "cuetra" }, _claudeCalls[0]);
        Assert.Equal(new[] { "mcp", "add", "--scope", "user", "--transport", "http", "cuetra", Url, "--header", "Authorization: Bearer " + Key }, _claudeCalls[1]);

        _claudeExit = 1;
        var ex = await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.ClaudeCode, Url, Key));
        Assert.DoesNotContain(Key, ex.Message);
        Assert.Contains("(key)", ex.Message);
        Assert.EndsWith("Use Copy setup for Claude Code instead.", ex.Message);

        // Claude Code's own file says whether Cuetra is there with this key
        File.WriteAllText(apps.ConfigFile(AiAppKind.ClaudeCode), new JsonObject
        {
            ["mcpServers"] = new JsonObject { ["cuetra"] = new JsonObject { ["type"] = "http", ["url"] = Url, ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + Key } } },
        }.ToJsonString());
        Assert.True(apps.IsConnected(AiAppKind.ClaudeCode, Url, Key));
    }

    [Fact]
    public async Task The_AI_page_lists_the_apps_it_found_and_Connect_sets_them_up()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Directory.CreateDirectory(Path.Combine(Home, ".cursor"));
        await using var page = new AiAssistantsPage(host, Apps());
        page.AttachUi(new PresentationTests.FakeShell());

        var row = Assert.Single(page.Apps);
        Assert.Equal("Cursor", row.Label);
        Assert.False(page.NoAppsFound);
        Assert.Equal("Found. Turn AI assistants on to connect", row.Status);
        Assert.False(row.Connect.CanExecute(null));

        int port;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        page.Port = port.ToString();
        page.Enabled = true;
        Assert.True(page.IsOn);
        Assert.Equal("Found on this PC", row.Status);
        Assert.True(row.Connect.CanExecute(null));

        await row.Connect.ExecuteAsync();
        Assert.True(row.IsConnected);
        Assert.Equal("Connected", row.Status);
        Assert.Equal("Cursor has Cuetra now. If Cursor is open, restart it so it loads Cuetra.", page.Note);
        Assert.True(Make.HasActivity(host.Activity, "Connected Cursor to Cuetra's AI assistant server."));
        var key = host.Secrets.Load(Core.Ai.AiSettings.KeyName)!;
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(key));

        page.NewKey.Execute(null);
        Assert.False(row.IsConnected);
        Assert.Equal("New key made. Press Connect again for your apps, or copy the setup again.", page.Note);
    }
}
