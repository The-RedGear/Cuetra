using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Mcp;

namespace Cuetra.Core.Tests;

/// <summary>Connections > AI apps, driven over real HTTP the way Claude Code or Cursor talks MCP.</summary>
public class AiAssistantsTests
{
    const string Key = "test-key-123";

    sealed class Client(int port) : IDisposable
    {
        readonly HttpClient _http = new();
        string? _session;
        int _id;
        public string Key { get; set; } = AiAssistantsTests.Key;

        public async Task<(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Raw)> PostAsync(JsonObject message, Action<HttpRequestMessage>? tweak = null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/mcp")
            {
                Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
            if (_session is not null) req.Headers.Add("Mcp-Session-Id", _session);
            tweak?.Invoke(req);
            var res = await _http.SendAsync(req);
            if (res.Headers.TryGetValues("Mcp-Session-Id", out var ids)) _session = ids.First();
            var text = await res.Content.ReadAsStringAsync();
            return (res.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), res);
        }

        public async Task<JsonNode> RequestAsync(string method, JsonObject? p = null)
        {
            var (status, body, _) = await PostAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = method, ["params"] = p ?? new JsonObject() });
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Null(body!["error"]);
            return body["result"]!;
        }

        /// <summary>The text the tool answered, and whether it said it failed.</summary>
        public async Task<(string Text, bool Failed)> CallAsync(string tool, JsonObject? args = null)
        {
            var r = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() });
            return ((string)r["content"]![0]!["text"]!, (bool)r["isError"]!);
        }

        public Task<JsonNode> ConnectAsync(string name = "claude-code") => RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = name, ["version"] = "1.0" },
        });

        public void Dispose() => _http.Dispose();
    }

    static async Task<(TempUserData Temp, ShowHost Host, AiSettings Settings, McpServer Server, Client Client)> Start()
    {
        var temp = new TempUserData();
        Make.WriteRecipe(temp.Paths, "hello.json", """
            { "id": "hello", "name": "Say hello", "enabled": true, "triggers": [ { "kind": "command", "command": "!hello" } ],
              "steps": [ { "kind": "chat.send", "args": { "text": "Hello %user%!" } } ] }
            """);
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var settings = new AiSettings { Enabled = true };
        var server = new McpServer(new AiTools(host, () => settings), host.Activity, () => Key, 0);
        server.Start();
        return (temp, host, settings, server, new Client(server.Port));
    }

    static string Activity(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Where(e => e.Category == "ai").Select(e => e.Message));

    [Fact]
    public async Task Only_apps_on_this_PC_with_the_key_get_in()
    {
        var (temp, host, _, server, client) = await Start();
        using (temp) using (client) await using (host) await using (server)
        {
            var ping = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" };

            client.Key = "wrong";
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(ping)).Status);
            Assert.Contains("wrong or missing key", Activity(host));

            client.Key = Key;
            // A web page in a browser sends its own Origin; a DNS trick sends another Host. Both are turned away.
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(ping, r => r.Headers.Add("Origin", "https://evil.example"))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(ping, r => r.Headers.Host = "evil.example")).Status);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(ping)).Status);
        }
    }

    [Fact]
    public async Task An_AI_app_connects_reads_recipes_and_simulates_them_and_Activity_names_it()
    {
        var (temp, host, _, server, client) = await Start();
        using (temp) using (client) await using (host) await using (server)
        {
            var init = await client.ConnectAsync();
            Assert.Equal("2025-06-18", (string?)init["protocolVersion"]);
            Assert.Equal("cuetra", (string?)init["serverInfo"]!["name"]);
            Assert.Contains("Claude connected to Cuetra.", Activity(host));

            var (_, notified, _) = await client.PostAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
            Assert.Null(notified);

            var tools = (await client.RequestAsync("tools/list"))["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
            Assert.Contains("save_recipe", tools);
            Assert.Contains("test_code", tools);

            var (list, _) = await client.CallAsync("list_recipes");
            Assert.Contains("\"id\": \"hello\"", list);
            Assert.Contains("command !hello", list);

            var (recipe, _) = await client.CallAsync("get_recipe", new JsonObject { ["id"] = "hello" });
            Assert.Contains("Hello %user%!", recipe);

            var (sim, failed) = await client.CallAsync("simulate_recipe", new JsonObject { ["id"] = "hello" });
            Assert.False(failed, sim);
            Assert.Contains("Simulated \"Say hello\"", sim);
            Assert.Contains("[simulated]", sim);
            Assert.Contains("Claude simulated \"Say hello\"", Activity(host));
            Assert.DoesNotContain(host.Chat.History, m => !m.Simulated);

            var (steps, _) = await client.CallAsync("find_steps", new JsonObject { ["query"] = "python" });
            Assert.Contains("code.python", steps);
        }
    }

    [Fact]
    public async Task An_AI_app_builds_a_recipe_with_CSharp_code_checks_it_and_it_starts_turned_off()
    {
        var (temp, host, settings, server, client) = await Start();
        using (temp) using (client) await using (host) await using (server)
        {
            await client.ConnectAsync("Claude Desktop");

            // A mistake on line 2 is found before anything is saved.
            var (problem, _) = await client.CallAsync("check_code", new JsonObject { ["language"] = "csharp", ["code"] = "var n = 1;\nn.Nope();" });
            Assert.StartsWith("Line 2:", problem);

            const string code = "public class CPHInline\n{\n    public bool Execute()\n    {\n        CPH.SetArgument(\"spin\", \"won\");\n        CPH.LogInfo(\"wheel landed\");\n        return true;\n    }\n}";
            var (ok, _) = await client.CallAsync("check_code", new JsonObject { ["language"] = "csharp", ["code"] = code });
            Assert.Equal("No problems found. Nothing was run.", ok);

            var (saved, failed) = await client.CallAsync("save_recipe", new JsonObject
            {
                ["recipe"] = new JsonObject
                {
                    ["name"] = "Wheel spin",
                    ["enabled"] = true,
                    ["triggers"] = new JsonArray(new JsonObject { ["kind"] = "command", ["command"] = "!wheel" }),
                    ["steps"] = new JsonArray(new JsonObject { ["kind"] = "code.csharp", ["args"] = new JsonObject { ["name"] = "Wheel", ["code"] = code } }),
                },
            });
            Assert.False(failed, saved);
            Assert.Contains("id \"wheel-spin\"", saved);
            var made = host.Runtime.Find("wheel-spin")!;
            Assert.False(made.Enabled);                                            // asked for on, starts off anyway
            Assert.Equal(code, made.Steps[0].Arg("code"));
            Assert.Contains("Claude created the recipe \"Wheel spin\" with 1 code step(s). It starts turned off.", Activity(host));

            // Testing code runs it on this PC, so it has its own switch, off unless turned on.
            var (refused, wasRefused) = await client.CallAsync("test_code", new JsonObject { ["language"] = "csharp", ["code"] = code });
            Assert.True(wasRefused);
            Assert.Contains("Test code on this PC", refused);
            Assert.Contains("Claude asked to test code. Turned away", Activity(host));

            settings.AllowTestCode = true;
            var (tested, testFailed) = await client.CallAsync("test_code", new JsonObject { ["language"] = "csharp", ["code"] = code });
            Assert.False(testFailed, tested);
            Assert.Contains("wheel landed", tested);

            // A broken recipe is not saved, and says why.
            var (bad, badFailed) = await client.CallAsync("save_recipe", new JsonObject { ["recipe"] = new JsonObject { ["name"] = "Broken", ["triggers"] = new JsonArray { new JsonObject { ["kind"] = "event" } } } });
            Assert.True(badFailed);
            Assert.Contains("event trigger needs 'type'", bad);
            Assert.Null(host.Runtime.Find("empty"));
        }
    }

    [Fact]
    public async Task Running_for_real_chat_and_variables_are_refused_until_the_streamer_allows_them()
    {
        var (temp, host, settings, server, client) = await Start();
        using (temp) using (client) await using (host) await using (server)
        {
            await client.ConnectAsync("ChatGPT");
            foreach (var (tool, args, label) in new[]
            {
                ("run_recipe", new JsonObject { ["id"] = "hello" }, "Run recipes for real"),
                ("send_chat", new JsonObject { ["message"] = "hi" }, "Send chat messages"),
                ("set_variable", new JsonObject { ["name"] = "deaths", ["value"] = "3" }, "Change variables"),
            })
            {
                var (text, failed) = await client.CallAsync(tool, args);
                Assert.True(failed, tool);
                Assert.Contains(label, text);
            }
            Assert.Null(host.Variables.GetGlobal("deaths"));
            Assert.Contains("ChatGPT asked to send a chat message. Turned away", Activity(host));

            settings.AllowVariables = true;
            Assert.False((await client.CallAsync("set_variable", new JsonObject { ["name"] = "deaths", ["value"] = "3" })).Failed);
            Assert.Equal("3", host.Variables.GetGlobal("deaths")!.Value);
            Assert.Contains("ChatGPT set %deaths% to \"3\".", Activity(host));

            // Edits switched off too: the recipe stays as it was.
            settings.AllowEdit = false;
            Assert.True((await client.CallAsync("set_recipe_enabled", new JsonObject { ["id"] = "hello", ["enabled"] = false })).Failed);
            Assert.True(host.Runtime.Find("hello")!.Enabled);
        }
    }

    [Fact]
    public async Task The_page_turns_the_server_on_and_off_keeps_the_key_secret_and_says_when_the_port_is_taken()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        using var taken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var busyPort = ((IPEndPoint)taken.LocalEndpoint).Port;
        int freePort;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); freePort = ((IPEndPoint)probe.LocalEndpoint).Port; }

        await using (var page = new Cuetra.Presentation.AiAssistantsPage(host))
        {
            page.Start();
            Assert.False(page.IsOn);                                               // off until the streamer turns it on
            page.Port = busyPort.ToString();
            page.Enabled = true;
            Assert.False(page.IsOn);
            Assert.Contains($"Port {busyPort} is in use", page.Note);
            Assert.Equal(Cuetra.Presentation.ConnectionPhase.Problem, page.Summary.Phase);

            page.Port = freePort.ToString();
            page.Enabled = true;
            Assert.True(page.IsOn);
            var key = host.Secrets.Load(AiSettings.KeyName)!;
            Assert.False(string.IsNullOrEmpty(key));
            Assert.DoesNotContain(key, File.ReadAllText(Path.Combine(temp.Paths.Connections, AiSettings.FileName)));
            Assert.StartsWith("claude mcp add --scope user ", page.ClaudeCodeSetup());
            Assert.Contains($"--transport http cuetra http://127.0.0.1:{freePort}/mcp --header \"Authorization: Bearer {key}\"", page.ClaudeCodeSetup());

            using var client = new Client(freePort) { Key = key };
            await client.ConnectAsync();
            page.Permissions.Single(p => p.Permission == AiPermission.Read).On = false;
            Assert.True((await client.CallAsync("list_recipes")).Failed);

            page.NewKey.Execute(null);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 9, ["method"] = "ping" })).Status);
        }

        // Saved as on, so it starts again with Cuetra; the read switch stays off.
        await using (var again = new Cuetra.Presentation.AiAssistantsPage(host))
        {
            again.Start();
            Assert.True(again.IsOn);
            Assert.False(again.Permissions.Single(p => p.Permission == AiPermission.Read).On);
            again.Enabled = false;
            await Task.Delay(100);
            Assert.False(again.IsOn);
            using var http = new HttpClient();
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://127.0.0.1:{freePort}/mcp"));
        }
    }

    [Fact]
    public void Apps_are_named_the_way_streamers_know_them()
    {
        Assert.Equal("Claude", McpServer.CallerName(JsonNode.Parse("""{"name":"claude-ai"}""")));
        Assert.Equal("Cursor", McpServer.CallerName(JsonNode.Parse("""{"name":"cursor-vscode"}""")));
        Assert.Equal("An AI app", McpServer.CallerName(null));
    }
}
