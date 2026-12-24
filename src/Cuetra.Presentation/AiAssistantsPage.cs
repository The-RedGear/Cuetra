using System.Net.Sockets;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Mcp;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > AI assistants. Lets Claude, ChatGPT, Cursor and other AI apps on this PC use Cuetra
/// through MCP. Off until turned on; each kind of action has its own switch; the key lives in
/// SecretStore and only leaves it when the streamer presses a Copy button.
/// </summary>
public sealed class AiAssistantsPage : PageViewModel, IAsyncDisposable, IPageMenu
{
    readonly ShowHost _host;
    readonly AiSettings _settings;
    readonly AiTools _tools;
    IShellServices? _ui;
    McpServer? _server;
    string _port;
    string _note = "";

    public AiAssistantsPage(ShowHost host)
    {
        _host = host;
        try { _settings = AiSettings.Load(host.Paths); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            host.Activity.Error("ai", $"Connections/{AiSettings.FileName} could not be read ({ex.Message}). AI assistants stay off until it is fixed or deleted.");
            _settings = new AiSettings();
        }
        _port = _settings.Port.ToString();
        _tools = new AiTools(host, () => _settings);
        Permissions = Enum.GetValues<AiPermission>().Select(p => new AiPermissionRow(p, _settings.Allows(p), on => SetAllowed(p, on))).ToList();
        CopyClaudeCode = new RelayCommand(() => Copy(ClaudeCodeSetup()), () => IsOn);
        CopyJson = new RelayCommand(() => Copy(JsonSetup()), () => IsOn);
        NewKey = new RelayCommand(MakeNewKey, () => IsOn);
        SetClaudeKey = new RelayCommand(() => Show(new ClaudeKeyDialog(host.Replies), RaiseReplies));
        RemoveClaudeKey = new RelayCommand(() => { host.Replies.SetKey(""); RaiseReplies(); host.Activity.Info("ai", "Removed the Claude API key. AI reply steps stop until a new one is pasted."); }, () => host.Replies.HasKey);
        NewPersonality = new RelayCommand(() => Show(new PersonalityDialog(host), RaiseReplies));
        Models = AiReplySettings.Models.Select(m => new ChoiceItem(m.Id, m.Label)).ToList();
        _longest = host.Replies.Settings.Longest.ToString();
        host.Replies.Changed += RaiseReplies;
        host.RecipesReloaded += _ => RaiseReplies();
    }

    // ---- AI replies: the AI reply step's Claude key, model and default personality

    public RelayCommand SetClaudeKey { get; }
    public RelayCommand RemoveClaudeKey { get; }
    public RelayCommand NewPersonality { get; }
    public IReadOnlyList<ChoiceItem> Models { get; }

    /// <summary>The saved personalities, the default first, then by name.</summary>
    public IReadOnlyList<PersonalityRow> Personalities
    {
        get
        {
            var s = _host.Replies.Settings;
            return s.Personalities
                .OrderByDescending(p => p.Name.Equals(s.Default, StringComparison.OrdinalIgnoreCase)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new PersonalityRow(this, p.Name, p.Text, p.Name.Equals(s.Default, StringComparison.OrdinalIgnoreCase), _host.PersonalityUses(p.Name)))
                .ToList();
        }
    }

    internal void EditPersonality(string name) => Show(new PersonalityDialog(_host, name), RaiseReplies);
    internal void CopyPersonality(string name) => Show(new PersonalityDialog(_host, null, name), RaiseReplies);

    internal void MakeDefault(string name)
    {
        _host.Replies.MakeDefault(name);
        _host.Activity.Info("ai", $"{name} is now your default personality. AI reply steps that do not pick one use it.");
    }

    internal void DeletePersonality(PersonalityRow row)
    {
        if (_ui is null) return;
        if (row.IsDefault) { _ui.ShowDialog(new ConfirmDialog("Delete personality", $"{row.Name} is your default personality. Make another one the default first, then delete it.", "OK")); return; }
        var warn = row.Uses == 0 ? "No steps use it." : $"{row.Uses} step{(row.Uses == 1 ? " uses" : "s use")} it. They stop with a message until you pick another personality.";
        var c = new ConfirmDialog("Delete personality", $"Delete {row.Name}? {warn}", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _host.Replies.DeletePersonality(row.Name);
        _host.Activity.Info("ai", $"Deleted the personality {row.Name}.");
    }

    string _longest;
    string _longestNote = "";

    /// <summary>The longest AI reply in characters, saved when it is 50 to 500.</summary>
    public string Longest
    {
        get => _longest;
        set
        {
            if (!Set(ref _longest, value)) return;
            if (int.TryParse(value, out var n) && n is >= AiReplySettings.MinLongest and <= AiReplySettings.MaxLongest)
            {
                var s = _host.Replies.Settings.Copy();
                s.Longest = n;
                _host.Replies.Save(s);
                LongestNote = "";
            }
            else LongestNote = $"Use {AiReplySettings.MinLongest} to {AiReplySettings.MaxLongest} characters (Twitch takes 500 a message).";
        }
    }

    public string LongestNote { get => _longestNote; private set => Set(ref _longestNote, value); }

    public string KeyStatus => _host.Replies.HasKey ? "Saved, encrypted on this PC." : "Not set. AI reply steps stop with a message until you add one.";

    public ChoiceItem? Model
    {
        get => Models.FirstOrDefault(m => m.Id == _host.Replies.Settings.Model) ?? Models[0];
        set
        {
            if (value is null || value.Id == _host.Replies.Settings.Model) return;
            var s = _host.Replies.Settings.Copy();
            s.Model = value.Id;
            _host.Replies.Save(s);
            Raise();
        }
    }

    void Show(DialogViewModel dialog, Action after)
    {
        if (_ui is null) return;
        dialog.CloseRequested += () => { if (dialog.Accepted) after(); };
        _ui.ShowDialog(dialog);
    }

    void RaiseReplies()
    {
        foreach (var n in new[] { nameof(KeyStatus), nameof(Personalities), nameof(Model) }) Raise(n);
        RemoveClaudeKey.NotifyCanExecuteChanged();
    }

    public override string Title => "AI assistants";

    /// <summary>The right-click menu: the personality, and the setup text for AI apps.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New personality...", () => NewPersonality.Execute(null), Glyphs.Add),
        MenuEntry.Do("Edit the default personality", () => EditPersonality(_host.Replies.Settings.Default), Glyphs.Edit),
        MenuEntry.Separator,
        MenuEntry.Do("Copy the setup for Claude Code", () => CopyClaudeCode.Execute(null), Glyphs.Copy, IsOn),
        MenuEntry.Do("Copy the setup as JSON", () => CopyJson.Execute(null), Glyphs.Copy, IsOn),
    };
    public override string? Subtitle => "Let Claude Code, Cursor or another AI app on this PC work with Cuetra through MCP.";

    public PlatformStatus Summary { get; } = new("AI assistants");
    public AiTools Tools => _tools;
    public IReadOnlyList<AiPermissionRow> Permissions { get; }

    public void AttachUi(IShellServices ui) => _ui = ui;

    /// <summary>Starts the server if it was on when Cuetra last closed.</summary>
    public void Start()
    {
        if (_settings.Enabled) TurnOn(quiet: true);
        else Summary.SetOff();
    }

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

    /// <summary>The port, saved when it is a number from 1024 to 65535. Takes effect the next time AI assistants turn on.</summary>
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
                Note = IsOn ? "The new port is used after you turn AI assistants off and on again." : "";
            }
            else Note = "The port is a number from 1024 to 65535.";
        }
    }

    public RelayCommand CopyClaudeCode { get; }
    public RelayCommand CopyJson { get; }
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
                ? $"Port {_settings.Port} is in use by another program. Pick another port below and turn AI assistants on again."
                : $"Cuetra could not listen on port {_settings.Port}: {ex.Message}";
            Summary.SetProblem(why, Url);
            _host.Activity.Error("ai", $"AI assistants did not start. {why}");
            Note = why;
            _settings.Enabled = false;
            Save();
            RaiseAll();
            return;
        }
        _server = server;
        _settings.Enabled = true;
        Save();
        Summary.SetConnected($"Waiting at {server.Url}");
        if (!quiet) _host.Activity.Info("ai", $"AI assistants turned on at {server.Url}. Only apps on this PC with the key can connect.");
        Note = "";
        RaiseAll();
    }

    async Task TurnOffAsync()
    {
        var server = _server;
        _server = null;
        _settings.Enabled = false;
        Save();
        Summary.SetOff();
        RaiseAll();
        if (server is not null) await server.DisposeAsync().ConfigureAwait(false);
        _host.Activity.Info("ai", "AI assistants turned off. No AI app can reach Cuetra now.");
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
        _host.Activity.Info("ai", $"AI assistants: \"{AiSettings.Label(p)}\" is now {(on ? "allowed" : "not allowed")}.");
    }

    void MakeNewKey()
    {
        _host.Secrets.Save(AiSettings.KeyName, AiSettings.NewKey());
        _host.Activity.Info("ai", "AI assistants have a new key. Apps set up with the old one can no longer connect until you copy the setup again.");
        Note = "New key made. Copy the setup again into your AI app.";
    }

    string Key => _host.Secrets.Load(AiSettings.KeyName) ?? "";

    /// <summary>One line for a terminal: adds Cuetra to Claude Code.</summary>
    /// <summary>User scope, so Claude Code has Cuetra in every folder, not only the one the command ran in.</summary>
    internal string ClaudeCodeSetup() => $"claude mcp add --scope user --transport http cuetra {Url} --header \"Authorization: Bearer {Key}\"";

    /// <summary>The mcpServers block that Claude Desktop (through mcp-remote), Cursor, VS Code and others read.</summary>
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

    void Copy(string text)
    {
        _ui?.CopyText(text);
        Note = "Copied. It holds your key, so paste it only into your own AI app.";
    }

    void Save()
    {
        try { _settings.Save(_host.Paths); }
        catch (IOException ex) { _host.Activity.Error("ai", $"Could not save Connections/{AiSettings.FileName}: {ex.Message}"); }
    }

    void RaiseAll()
    {
        Raise(nameof(Enabled));
        Raise(nameof(IsOn));
        Raise(nameof(Url));
        CopyClaudeCode.NotifyCanExecuteChanged();
        CopyJson.NotifyCanExecuteChanged();
        NewKey.NotifyCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is { } s) { _server = null; await s.DisposeAsync().ConfigureAwait(false); }
    }
}

/// <summary>One switch on the AI assistants page, like "Run recipes for real".</summary>
public sealed class AiPermissionRow(AiPermission permission, bool on, Action<bool> changed) : ObservableObject
{
    bool _on = on;
    public AiPermission Permission { get; } = permission;
    public string Label => AiSettings.Label(Permission);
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

/// <summary>One saved personality on the AI assistants page.</summary>
public sealed class PersonalityRow : IHasMenu
{
    readonly AiAssistantsPage _page;

    internal PersonalityRow(AiAssistantsPage page, string name, string text, bool isDefault, int uses)
    {
        _page = page;
        Name = name;
        IsDefault = isDefault;
        Uses = uses;
        var flat = text.Replace("\r", " ").Replace("\n", " ");
        Preview = flat.Length > 160 ? flat[..160].TrimEnd() + "..." : flat;
        Edit = new RelayCommand(() => _page.EditPersonality(Name));
        MakeDefault = new RelayCommand(() => _page.MakeDefault(Name));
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
        MenuEntry.Do("Make default", () => _page.MakeDefault(Name), null, !IsDefault),
        MenuEntry.Do("Duplicate...", () => _page.CopyPersonality(Name), Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.DeletePersonality(this), Glyphs.Delete, !IsDefault),
    };
}
