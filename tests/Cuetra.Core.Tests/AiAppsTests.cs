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

    string? _npx;

    AiApps Apps() => new(new AiAppPlaces(Home, AppData, Local, name => name == "claude" ? _claudeExe : name == "npx" ? _npx : null), (file, args, ct) =>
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
        Directory.CreateDirectory(Path.Combine(AppData, "Claude"));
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
        Assert.Equal("Turn AI apps on first, so there is a key to connect with.", ex.Message);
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
        Assert.EndsWith("Use Copy setup under Other app instead.", ex.Message);

        // Claude Code's own file says whether Cuetra is there with this key
        File.WriteAllText(apps.ConfigFile(AiAppKind.ClaudeCode), new JsonObject
        {
            ["mcpServers"] = new JsonObject { ["cuetra"] = new JsonObject { ["type"] = "http", ["url"] = Url, ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + Key } } },
        }.ToJsonString());
        Assert.True(apps.IsConnected(AiAppKind.ClaudeCode, Url, Key));
    }

    [Fact]
    public async Task Claude_Desktop_gets_Cuetra_through_mcp_remote_with_the_key_kept_out_of_the_command_line()
    {
        var apps = Apps();
        await Assert.ThrowsAsync<AiAppException>(() => apps.ConnectAsync(AiAppKind.ClaudeDesktop, Url, Key));   // no Node.js: says to install it
        Assert.False(File.Exists(apps.ConfigFile(AiAppKind.ClaudeDesktop)));

        _npx = Path.Combine(_pc, "node", "npx.cmd");
        var file = apps.ConfigFile(AiAppKind.ClaudeDesktop);
        Assert.Equal(Path.Combine(AppData, "Claude", "claude_desktop_config.json"), file);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """{"globalShortcut":"Ctrl+Space","mcpServers":{"other":{"command":"x"}}}""");
        await apps.ConnectAsync(AiAppKind.ClaudeDesktop, Url, Key);
        var root = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("Ctrl+Space", root["globalShortcut"]!.GetValue<string>());          // everything else stays
        Assert.NotNull(root["mcpServers"]!["other"]);
        var entry = root["mcpServers"]!["cuetra"]!;
        Assert.Equal("npx", entry["command"]!.GetValue<string>());
        Assert.Equal(new[] { "-y", "mcp-remote", Url, "--allow-http", "--header", "Authorization:${CUETRA_AUTH}" }, entry["args"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.Equal("Bearer " + Key, entry["env"]!["CUETRA_AUTH"]!.GetValue<string>());
        Assert.True(apps.IsConnected(AiAppKind.ClaudeDesktop, Url, Key));
        Assert.False(apps.IsConnected(AiAppKind.ClaudeDesktop, Url, "another-key"));

        // Claude Desktop from the Microsoft Store keeps its file in its package folder
        var store = Path.Combine(Local, "Packages", "Claude_pzs8sxrjxfjjc");
        Directory.CreateDirectory(store);
        Assert.Equal(Path.Combine(store, "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"), apps.ConfigFile(AiAppKind.ClaudeDesktop));
    }

    [Theory]
    [InlineData("claude-code", AiAppKind.ClaudeCode)]
    [InlineData("claude-ai", AiAppKind.ClaudeDesktop)]
    [InlineData("cursor-vscode", AiAppKind.Cursor)]
    [InlineData("Visual Studio Code", AiAppKind.VsCode)]
    [InlineData("codex-cli", null)]
    [InlineData("", null)]
    public void The_app_is_known_by_the_name_it_connects_with(string name, AiAppKind? app) => Assert.Equal(app, AiApps.FromClient(name));

    [Fact]
    public async Task One_press_of_Connect_turns_AI_apps_on_sets_the_app_up_and_it_shows_Connected_when_it_says_hello()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Directory.CreateDirectory(Path.Combine(Home, ".cursor"));
        await using var page = new AiAssistantsPage(host, Apps());
        page.AttachUi(new PresentationTests.FakeShell());

        Assert.Equal(Enum.GetValues<AiAppKind>(), page.Apps.Select(a => a.App));             // every app is listed, found or not
        var vscode = page.Apps.Single(a => a.App == AiAppKind.VsCode);
        Assert.Equal("Not found on this PC", vscode.Status);
        Assert.False(vscode.Connect.CanExecute(null));
        var row = page.Apps.Single(a => a.App == AiAppKind.Cursor);
        Assert.Equal("Found on this PC", row.Status);
        Assert.True(row.ShowConnect);
        Assert.False(page.IsOn);

        int port;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        page.Port = port.ToString();
        await row.Connect.ExecuteAsync();                                                    // nothing else to turn on first
        Assert.True(page.IsOn);
        Assert.True(row.IsSetUp);
        Assert.False(row.IsConnected);
        Assert.Equal("Set up. Restart Cursor if it is open.", row.Status);
        Assert.True(Make.HasActivity(host.Activity, "Connected Cursor to Cuetra. Restart Cursor if it is open."));
        var key = host.Secrets.Load(Core.Ai.AiSettings.KeyName)!;
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(key));

        // Cursor starts and says hello over MCP: the row turns Connected.
        using var http = new HttpClient();
        async Task Hello(string name)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, page.Url)
            {
                Content = new StringContent(new JsonObject
                {
                    ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize",
                    ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = name, ["version"] = "1" } },
                }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("Authorization", "Bearer " + key);
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            using var res = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }
        await Hello("cursor-vscode");
        Assert.True(row.IsConnected);
        Assert.StartsWith("Connected at ", row.Status);
        Assert.True(Make.HasActivity(host.Activity, "Cursor is connected to Cuetra."));

        await Hello("codex-cli");                                                            // an app Cuetra has no row for
        Assert.True(page.HasOtherHeard);
        Assert.StartsWith("Connected: codex-cli at ", page.OtherHeard);

        page.NewKey.Execute(null);                                                           // Disconnect every app
        Assert.False(row.IsSetUp);
        Assert.False(row.IsConnected);
        Assert.True(row.ShowConnect);
        Assert.Equal("Every app is disconnected. Press Connect for the ones you still use.", page.Note);
    }
}
