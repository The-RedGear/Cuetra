using System.Net.Sockets;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Mcp;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > AI apps. Lets Claude Code, Claude Desktop, Cursor, VS Code and other AI apps on this
/// PC work in Cuetra through MCP. Pick the app and press Connect: Cuetra turns the door on, sets the
/// app up with the address and key, and shows Connected once the app says hello. Each kind of action
/// has its own switch. The key lives in SecretStore and only leaves through Connect or Copy setup.
/// AI services (the AI that answers AI steps) are on <see cref="AiServicesPage"/>.
/// </summary>
public sealed class AiAssistantsPage : PageViewModel, IAsyncDisposable, IPageMenu
{
    readonly ShowHost _host;
    readonly AiSettings _settings;
    readonly AiTools _tools;
    readonly AiApps _apps;
    readonly Dictionary<AiAppKind, DateTimeOffset> _heard = new();
    readonly List<(string Name, DateTimeOffset At)> _otherHeard = new();
    IShellServices? _ui;
    McpServer? _server;
    string _port;
    string _note = "";

    public AiAssistantsPage(ShowHost host, AiApps? apps = null)
    {
        _host = host;
        _apps = apps ?? new AiApps(AiAppPlaces.ThisPc());
        try { _settings = AiSettings.Load(host.Paths); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            host.Activity.Error("ai", $"Connections/{AiSettings.FileName} could not be read ({ex.Message}). AI apps stay off until it is fixed or deleted.");
            _settings = new AiSettings();
        }
        _port = _settings.Port.ToString();
        _tools = new AiTools(host, () => _settings);
        Permissions = Enum.GetValues<AiPermission>().Select(p => new AiPermissionRow(p, _settings.Allows(p), on => SetAllowed(p, on))).ToList();
        Apps = Enum.GetValues<AiAppKind>().Select(a => new AiAppRow(a, this)).ToList();
        CopyClaudeCode = new RelayCommand(() => CopySetup(ClaudeCodeSetup()));
        CopyJson = new RelayCommand(() => CopySetup(JsonSetup()));
        NewKey = new RelayCommand(MakeNewKey, () => IsOn);
    }

    public override string Title => "AI apps";
    public override string? Subtitle => "Let Claude, Cursor or another AI app on this PC read and build your recipes.";
    public PlatformStatus Summary { get; } = new("AI apps");
    public AiTools Tools => _tools;
    public IReadOnlyList<AiPermissionRow> Permissions { get; }

    public void AttachUi(IShellServices ui) => _ui = ui;

    /// <summary>Starts the server if it was on when Cuetra last closed.</summary>
    public void Start()
    {
        if (_settings.Enabled) TurnOn(quiet: true);
        else Summary.SetOff();
    }

    // ---- Pick an app, press Connect, see it connected

    /// <summary>Claude Code, Claude Desktop, Cursor and VS Code, found on this PC or not. Other apps use Copy setup.</summary>
    public IReadOnlyList<AiAppRow> Apps { get; }

    internal bool IsInstalled(AiAppKind app) => _apps.IsInstalled(app);
    internal bool IsSetUp(AiAppKind app) => _apps.IsConnected(app, Url, Key);
    internal DateTimeOffset? HeardFrom(AiAppKind app) => _heard.TryGetValue(app, out var t) ? t : null;

    /// <summary>Other apps that connected with the key since Cuetra started, like "Codex at 6:04 PM".</summary>
    public string OtherHeard => _otherHeard.Count == 0 ? "" : "Connected: " + string.Join(", ", _otherHeard.Select(o => $"{o.Name} at {Clock(o.At)}"));
    public bool HasOtherHeard => _otherHeard.Count > 0;

    internal string Clock(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _host.Time.LocalTimeZone).ToString("h:mm tt");

    /// <summary>
    /// One press: turns AI apps on when they are off, then sets the app up. The row shows Connected
    /// once the app starts a session with Cuetra.
    /// </summary>
    internal async Task ConnectAppAsync(AiAppRow row)
    {
        var label = AiApps.Label(row.App);
        if (!IsOn) TurnOn(quiet: false);
        if (!IsOn) { row.Refresh(); return; }   // the port was taken: Note says what to do
        try
        {
            await _apps.ConnectAsync(row.App, Url, Key);
            Note = "";
            _host.Activity.Info("ai", $"Connected {label} to Cuetra. {AiAppRow.Finish(row.App)}");
        }
        catch (AiAppException ex)
        {
            Note = ex.Message;
            _host.Activity.Warn("ai", $"Could not connect {label}: {ex.Message}");
        }
        row.Refresh();
    }

    /// <summary>The server heard an app start a session. Off the window's thread, so the row updates through Post.</summary>
    void OnHello(string client)
    {
        var at = _host.Time.GetUtcNow();
        void Apply()
        {
            if (AiApps.FromClient(client) is { } app)
            {
                var first = !_heard.ContainsKey(app);
                _heard[app] = at;
                Apps.First(a => a.App == app).Refresh();
                if (first) _host.Activity.Info("ai", $"{AiApps.Label(app)} is connected to Cuetra.");
            }
            else
            {
                var name = client.Length == 0 ? "An AI app" : client.Length <= 40 ? client : client[..40];
                _otherHeard.RemoveAll(o => o.Name == name);
                _otherHeard.Add((name, at));
                Raise(nameof(OtherHeard));
                Raise(nameof(HasOtherHeard));
            }
        }
        if (_ui is { } ui) ui.Post(Apply); else Apply();
    }

    // ---- Other apps: copy the setup and paste it into the app's MCP settings

    public RelayCommand CopyClaudeCode { get; }
    public RelayCommand CopyJson { get; }

    void CopySetup(string text)
    {
        if (!IsOn) TurnOn(quiet: false);
        if (!IsOn) return;
        _ui?.CopyText(text);
        Note = "Copied. It holds your key, so paste it only into your own AI app.";
    }

    string Key => _host.Secrets.Load(AiSettings.KeyName) ?? "";

    /// <summary>One line for a terminal: adds Cuetra to Claude Code, for every folder (user scope).</summary>
    internal string ClaudeCodeSetup() => $"claude mcp add --scope user --transport http cuetra {Url} --header \"Authorization: Bearer {Key}\"";

    /// <summary>The mcpServers block that Cursor, VS Code and most other MCP apps read.</summary>
    internal string JsonSetup() => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            ["cuetra"] = new JsonObject
            {
                ["type"] = "http",
                ["url"] = Url,
                ["headers"] = new JsonObject { ["Authorization"] = $"Bearer {Key}" },
            },
        },
    }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    // ---- On and off, port, permissions, new key

    public bool Enabled
    {
        get => _settings.Enabled;
        set
        {
            if (value == _settings.Enabled) return;
            if (value) TurnOn(quiet: false); else _ = TurnOffAsync();
        }
    }

    public bool IsOn => _server is not null;
    public string Url => _server?.Url ?? $"http://127.0.0.1:{_settings.Port}{McpServer.Path}";
    public string Note { get => _note; private set => Set(ref _note, value); }

    /// <summary>The port, saved when it is a number from 1024 to 65535. Takes effect the next time AI apps turn on.</summary>
    public string Port
    {
        get => _port;
        set
        {
            if (!Set(ref _port, value)) return;
            if (int.TryParse(value, out var n) && n is >= 1024 and <= 65535)
            {
                _settings.Port = n;
                Save();
                Note = IsOn ? "The new port is used after you turn AI apps off and on again. Then press Connect again for each app." : "";
            }
            else Note = "The port is a number from 1024 to 65535.";
        }
    }

    /// <summary>"Disconnect every app": a new key, so apps set up with the old one can no longer get in.</summary>
    public RelayCommand NewKey { get; }

    void TurnOn(bool quiet)
    {
        var key = _host.Secrets.Load(AiSettings.KeyName);
        if (string.IsNullOrEmpty(key)) { key = AiSettings.NewKey(); _host.Secrets.Save(AiSettings.KeyName, key); }
        var server = new McpServer(_tools, _host.Activity, () => _host.Secrets.Load(AiSettings.KeyName), _settings.Port, AppSession.Version);
        try { server.Start(); }
        catch (SocketException ex)
        {
            _ = server.DisposeAsync();
            var why = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"Port {_settings.Port} is in use by another program. Pick another port under More and press Connect again."
                : $"Cuetra could not listen on port {_settings.Port}: {ex.Message}";
            Summary.SetProblem(why, Url);
            _host.Activity.Error("ai", $"AI apps did not start. {why}");
            Note = why;
            _settings.Enabled = false;
            Save();
            RaiseAll();
            return;
        }
        server.Hello += OnHello;
        _server = server;
        _settings.Enabled = true;
        Save();
        Summary.SetConnected($"Waiting at {server.Url}");
        if (!quiet) _host.Activity.Info("ai", $"AI apps turned on at {server.Url}. Only apps on this PC with the key can connect.");
        Note = "";
        RaiseAll();
    }

    /// <summary>Stops and starts the server again when it is on, for the top bar's Refresh. False when it is off.</summary>
    public async Task<bool> RestartAsync()
    {
        if (_server is not { } old) return false;
        _server = null;
        old.Hello -= OnHello;
        await old.DisposeAsync().ConfigureAwait(false);
        TurnOn(quiet: true);
        if (IsOn) _host.Activity.Info("ai", $"AI apps restarted at {Url}.");
        return true;
    }

    async Task TurnOffAsync()
    {
        var server = _server;
        _server = null;
        _settings.Enabled = false;
        Save();
        Summary.SetOff();
        _heard.Clear();
        _otherHeard.Clear();
        RaiseAll();
        if (server is not null) { server.Hello -= OnHello; await server.DisposeAsync().ConfigureAwait(false); }
        _host.Activity.Info("ai", "AI apps turned off. No AI app can reach Cuetra now.");
    }

    void SetAllowed(AiPermission p, bool on)
    {
        switch (p)
        {
            case AiPermission.Read: _settings.AllowRead = on; break;
            case AiPermission.Simulate: _settings.AllowSimulate = on; break;
            case AiPermission.Edit: _settings.AllowEdit = on; break;
            case AiPermission.TestCode: _settings.AllowTestCode = on; break;
            case AiPermission.Run: _settings.AllowRun = on; break;
            case AiPermission.Chat: _settings.AllowChat = on; break;
            case AiPermission.Variables: _settings.AllowVariables = on; break;
        }
        Save();
        Raise(nameof(AllowedSummary));
        _host.Activity.Info("ai", $"AI apps: \"{AiSettings.Label(p)}\" is now {(on ? "allowed" : "not allowed")}.");
    }

    /// <summary>One line for the switches when they are folded away, like "Read, Simulate, Create and edit".</summary>
    public string AllowedSummary
    {
        get
        {
            var on = Permissions.Where(p => p.On).Select(p => p.Short).ToList();
            return on.Count == 0 ? "Nothing yet" : string.Join(", ", on);
        }
    }

    void MakeNewKey()
    {
        _host.Secrets.Save(AiSettings.KeyName, AiSettings.NewKey());
        _heard.Clear();
        _otherHeard.Clear();
        _host.Activity.Info("ai", "AI apps have a new key. Every app set up with the old one is disconnected until you press Connect again.");
        Note = "Every app is disconnected. Press Connect for the ones you still use.";
        RaiseAll();
    }

    void Save()
    {
        try { _settings.Save(_host.Paths); }
        catch (IOException ex) { _host.Activity.Error("ai", $"Could not save Connections/{AiSettings.FileName}: {ex.Message}"); }
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy the setup for Claude Code", () => CopyClaudeCode.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Copy the setup as JSON", () => CopyJson.Execute(null), Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Disconnect every app (new key)", () => NewKey.Execute(null), Glyphs.Lock, IsOn),
    };

    void RaiseAll()
    {
        foreach (var r in Apps) r.Refresh();
        Raise(nameof(Enabled));
        Raise(nameof(IsOn));
        Raise(nameof(Url));
        Raise(nameof(OtherHeard));
        Raise(nameof(HasOtherHeard));
        NewKey.NotifyCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is { } s) { _server = null; s.Hello -= OnHello; await s.DisposeAsync().ConfigureAwait(false); }
    }
}

/// <summary>One AI app: found on this PC or not, set up or not, and Connected once it says hello.</summary>
public sealed class AiAppRow : ObservableObject
{
    readonly AiAssistantsPage _page;

    internal AiAppRow(AiAppKind app, AiAssistantsPage page)
    {
        App = app;
        _page = page;
        Connect = new AsyncCommand(() => page.ConnectAppAsync(this), _ => { }, () => IsInstalled);
    }

    public AiAppKind App { get; }
    public string Label => AiApps.Label(App);
    /// <summary>"claude", "cursor" or "vscode": the logo to show, when there is one.</summary>
    public string Logo => App switch { AiAppKind.ClaudeCode or AiAppKind.ClaudeDesktop => "claude", AiAppKind.Cursor => "cursor", _ => "vscode" };
    public AsyncCommand Connect { get; }

    public bool IsInstalled => _page.IsInstalled(App);
    public bool IsSetUp => _page.IsOn && _page.IsSetUp(App);
    /// <summary>The app started a session with Cuetra since AI apps turned on.</summary>
    public bool IsConnected => IsSetUp && _page.HeardFrom(App) is not null;
    public bool ShowConnect => IsInstalled && !IsSetUp;
    public bool ShowConnectAgain => IsSetUp;

    /// <summary>What to do after Connect so the app loads Cuetra.</summary>
    internal static string Finish(AiAppKind app) => app switch
    {
        AiAppKind.ClaudeCode => "Start a new Claude Code session.",
        AiAppKind.ClaudeDesktop => "Quit Claude Desktop (from the tray too) and open it again.",
        _ => $"Restart {AiApps.Label(app)} if it is open.",
    };

    public string Status =>
        !IsInstalled ? "Not found on this PC"
        : IsConnected ? $"Connected at {_page.Clock(_page.HeardFrom(App)!.Value)}"
        : IsSetUp ? $"Set up. {Finish(App)}"
        : "Found on this PC";

    public void Refresh()
    {
        foreach (var n in new[] { nameof(IsInstalled), nameof(IsSetUp), nameof(IsConnected), nameof(ShowConnect), nameof(ShowConnectAgain), nameof(Status) }) Raise(n);
        Connect.NotifyCanExecuteChanged();
    }
}

/// <summary>One switch on the AI apps page, like "Run recipes for real".</summary>
public sealed class AiPermissionRow(AiPermission permission, bool on, Action<bool> changed) : ObservableObject
{
    bool _on = on;
    public AiPermission Permission { get; } = permission;
    public string Label => AiSettings.Label(Permission);
    /// <summary>The word for the folded summary line.</summary>
    public string Short => Permission switch
    {
        AiPermission.Read => "Read",
        AiPermission.Simulate => "Simulate",
        AiPermission.Edit => "Create and edit",
        AiPermission.TestCode => "Test code",
        AiPermission.Run => "Run for real",
        AiPermission.Chat => "Send chat",
        AiPermission.Variables => "Change variables",
        _ => Permission.ToString(),
    };
    public string Help => Permission switch
    {
        AiPermission.Read => "Recipes, steps, triggers, variables and Activity. Changes nothing.",
        AiPermission.Simulate => "Practice runs that never reach chat, OBS or Twitch, and checking code for mistakes.",
        AiPermission.Edit => "New recipes start turned off. Changes to a recipe that is on take effect right away.",
        AiPermission.TestCode => "Runs C# or Python code on this PC once. Steps it calls are simulated, the code itself is not.",
        AiPermission.Run => "Runs a recipe the way a trigger would: chat messages go out, OBS changes.",
        AiPermission.Chat => "Sends messages to your chat as you.",
        AiPermission.Variables => "Sets global variables your recipes read.",
        _ => "",
    };
    public bool On { get => _on; set { if (Set(ref _on, value)) changed(value); } }
}

/// <summary>One saved personality on the AI services page.</summary>
public sealed class PersonalityRow : IHasMenu
{
    readonly AiServicesPage _page;

    internal PersonalityRow(AiServicesPage page, string name, string text, bool isDefault, int uses)
    {
        _page = page;
        Name = name;
        IsDefault = isDefault;
        Uses = uses;
        var flat = text.Replace("\r", " ").Replace("\n", " ");
        Preview = flat.Length > 160 ? flat[..160].TrimEnd() + "..." : flat;
        Edit = new RelayCommand(() => _page.EditPersonality(Name));
        MakeDefault = new RelayCommand(() => _page.MakeDefaultPersonality(Name));
    }

    public string Name { get; }
    public string Preview { get; }
    public bool IsDefault { get; }
    public bool IsNotDefault => !IsDefault;
    public int Uses { get; }
    public string UsedText => Uses == 0 ? "Not used yet" : $"Used by {Uses} step{(Uses == 1 ? "" : "s")}";
    public RelayCommand Edit { get; }
    public RelayCommand MakeDefault { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.EditPersonality(Name), Glyphs.Edit),
        MenuEntry.Do("Make default", () => _page.MakeDefaultPersonality(Name), null, !IsDefault),
        MenuEntry.Do("Duplicate...", () => _page.CopyPersonality(Name), Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.DeletePersonality(this), Glyphs.Delete, !IsDefault),
    };
}
