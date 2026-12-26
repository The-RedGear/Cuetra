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

    public AiAssistantsPage(ShowHost host, AiApps? apps = null)
    {
        _host = host;
        _apps = apps ?? new AiApps(AiAppPlaces.ThisPc());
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
        SetClaudeKey = new RelayCommand(() => Show(new AiKeyDialog(host.Replies, AiService.Claude), RaiseReplies));
        RemoveClaudeKey = new RelayCommand(() => { host.Replies.SetKey(""); RaiseReplies(); host.Activity.Info("ai", "Removed the Claude API key. AI steps that use Claude stop until a new one is pasted."); }, () => host.Replies.HasKey);
        SetOpenAiKey = new RelayCommand(() => Show(new AiKeyDialog(host.Replies, AiService.ChatGpt), () => { RaiseReplies(); LoadModels.Execute(null); }));
        RemoveOpenAiKey = new RelayCommand(() => { host.Replies.SetOpenAiKey(""); RaiseReplies(); host.Activity.Info("ai", "Removed the OpenAI API key. AI steps that use ChatGPT stop until a new one is pasted."); }, () => host.Replies.HasOpenAiKey);
        LoadModels = new AsyncCommand(_ => LoadModelsAsync(), ex => ModelsNote = "Could not load the models: " + ex.Message, _ => host.Replies.HasOpenAiKey && !_loadingModels);
        _openAiModels = host.Replies.Settings.OpenAiModel is { Length: > 0 } m ? new[] { m } : Array.Empty<string>();
        _openRouterModels = host.Replies.Settings.OpenRouterModel is { Length: > 0 } om ? new[] { new ChoiceItem(om, om) } : Array.Empty<ChoiceItem>();
        SignInOpenRouter = new AsyncCommand(_ => SignInOpenRouterAsync(), ex => OpenRouterNote = ex.Message, _ => !_signingIn);
        CancelOpenRouter = new RelayCommand(() => _signInStop?.Cancel(), () => _signingIn);
        SignOutOpenRouter = new RelayCommand(() =>
        {
            host.Replies.SetOpenRouterKey("");
            RaiseReplies();
            host.Activity.Info("ai", "Signed out of OpenRouter. AI steps that use OpenRouter stop until you sign in again.");
        }, () => host.Replies.HasOpenRouterKey);
        GetClaudeKey = new RelayCommand(() => WatchForKey(AiService.Claude));
        GetOpenAiKey = new RelayCommand(() => WatchForKey(AiService.ChatGpt));
        StopKeyWatch = new RelayCommand(() => StopWatching("Stopped watching for a copied key."), () => _watching is not null);
        LoadOpenRouterModels = new AsyncCommand(_ => LoadOpenRouterModelsAsync(), ex => OpenRouterNote = "Could not load the models: " + ex.Message, _ => !_loadingOpenRouter);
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

    // ---- which AI answers: Claude or ChatGPT, each with its own key and model

    public RelayCommand SetOpenAiKey { get; }
    public RelayCommand RemoveOpenAiKey { get; }
    public AsyncCommand LoadModels { get; }

    bool UsesChatGpt => _host.Replies.Settings.Service == AiService.ChatGpt;
    bool UsesOpenRouter => _host.Replies.Settings.Service == AiService.OpenRouter;
    bool UsesClaude => !UsesChatGpt && !UsesOpenRouter;
    public bool IsClaude { get => UsesClaude; set { if (value) SetService(AiService.Claude); } }
    public bool IsChatGpt { get => UsesChatGpt; set { if (value) SetService(AiService.ChatGpt); } }
    public bool IsOpenRouter { get => UsesOpenRouter; set { if (value) SetService(AiService.OpenRouter); } }
    public string ClaudeTag => UsesClaude ? "In use" : "";
    public string ChatGptTag => UsesChatGpt ? "In use" : "";
    public string OpenRouterTag => UsesOpenRouter ? "In use" : "";
    public string OpenRouterMissing => _host.Replies.HasOpenRouterKey && _host.Replies.Settings.OpenRouterModel.Length > 0 ? "" : "Not set up";
    /// <summary>Beside the service's name when it can't answer yet, in muted text rather than a tag.</summary>
    public string ClaudeMissing => _host.Replies.HasKey ? "" : "Not set up";
    public string ChatGptMissing => _host.Replies.HasOpenAiKey && _host.Replies.Settings.OpenAiModel.Length > 0 ? "" : "Not set up";

    void SetService(string service)
    {
        if (_host.Replies.Settings.Service == service) return;
        var s = _host.Replies.Settings.Copy();
        s.Service = service;
        _host.Replies.Save(s);
        var label = AiService.Label(service);
        var ready = _host.Replies.HasKeyFor(service) && service switch
        {
            AiService.ChatGpt => s.OpenAiModel.Length > 0,
            AiService.OpenRouter => s.OpenRouterModel.Length > 0,
            _ => true,
        };
        var todo = service switch
        {
            AiService.ChatGpt => "Paste an OpenAI key and pick a model",
            AiService.OpenRouter => "Sign in with OpenRouter and pick a model",
            _ => "Paste a Claude key",
        };
        _host.Activity.Info("ai", ready
            ? $"AI steps now ask {label}, unless a step picks another one."
            : $"AI steps now ask {label}, unless a step picks another one. {todo} first, or they stop with a message.");
    }

    // ---- Get a key: opens the service's key page, then picks up the key the moment it is copied

    public RelayCommand GetClaudeKey { get; }
    public RelayCommand GetOpenAiKey { get; }
    public RelayCommand StopKeyWatch { get; }

    /// <summary>How long Get a key waits for a copied key before it stops looking.</summary>
    public static readonly TimeSpan KeyWatchTime = TimeSpan.FromMinutes(10);

    string? _watching;
    IDisposable? _watch;
    string? _clipboardSeen;
    DateTimeOffset _watchEnds;
    string _claudeKeyNote = "", _openAiKeyNote = "";

    public bool IsWatchingClaude => _watching == AiService.Claude;
    public bool IsWatchingOpenAi => _watching == AiService.ChatGpt;
    /// <summary>Under the Claude key row: watching, checking, or how the picked-up key went.</summary>
    public string ClaudeKeyNote { get => _claudeKeyNote; private set => Set(ref _claudeKeyNote, value); }
    public string OpenAiKeyNote { get => _openAiKeyNote; private set => Set(ref _openAiKeyNote, value); }

    void KeyNote(string service, string text) { if (service == AiService.ChatGpt) OpenAiKeyNote = text; else ClaudeKeyNote = text; }

    internal void WatchForKey(string service)
    {
        if (_ui is null) return;
        StopWatching(null);
        ClaudeKeyNote = OpenAiKeyNote = "";
        // Whatever is on the clipboard now was there before, so only a new copy counts.
        _clipboardSeen = _ui.ReadClipboardText();
        _watching = service;
        _watchEnds = _host.Time.GetUtcNow() + KeyWatchTime;
        KeyNote(service, $"Make a key on the page that just opened and press its Copy button. Cuetra picks it up from here, nothing to paste.");
        _ui.OpenUrl(AiService.KeyPage(service));
        _watch = _ui.Every(TimeSpan.FromSeconds(1), LookAtClipboard);
        RaiseWatching();
    }

    void StopWatching(string? why)
    {
        var was = _watching;
        _watch?.Dispose();
        _watch = null;
        _watching = null;
        if (was is not null && why is not null) KeyNote(was, why);
        RaiseWatching();
    }

    void RaiseWatching()
    {
        Raise(nameof(IsWatchingClaude));
        Raise(nameof(IsWatchingOpenAi));
        StopKeyWatch.NotifyCanExecuteChanged();
    }

    /// <summary>Once a second while watching. The clipboard text is never logged or shown, only checked for a key shape.</summary>
    internal void LookAtClipboard()
    {
        if (_watching is not { } service || _ui is null) return;
        if (_host.Time.GetUtcNow() >= _watchEnds)
        {
            StopWatching("Stopped watching after 10 minutes. Press Get a key to try again, or Paste key.");
            return;
        }
        string? text;
        try { text = _ui.ReadClipboardText(); } catch (Exception) { return; }   // another app holds the clipboard; try next second
        if (text == _clipboardSeen) return;
        _clipboardSeen = text;
        if (AiService.SpotKey(text) is not { } kind) return;
        StopWatching(null);
        _ = TakeKeyAsync(kind, text!.Trim(), asked: service);
    }

    internal async Task TakeKeyAsync(string service, string key, string asked)
    {
        var label = service == AiService.ChatGpt ? "OpenAI" : "Claude";
        var where = service == asked ? "" : $" That was a{(service == AiService.ChatGpt ? "n" : "")} {label} key, so it went under {label}.";
        if (service != asked) KeyNote(asked, "");
        KeyNote(service, $"Got a key. Checking it with {label}...");
        try
        {
            await _host.Replies.CheckKeyAsync(service, key);
        }
        catch (AiReplyException ex) when (ex.KeyRejected)
        {
            KeyNote(service, $"{label} did not accept the key you copied, so it was not saved. Make a new one and copy it, or press Paste key.");
            return;
        }
        catch (AiReplyException ex)
        {
            Save();
            KeyNote(service, $"Saved the key, but Cuetra could not check it just now: {ex.Message}{where}");
            return;
        }
        Save();
        KeyNote(service, $"Got your {label} key and it works. Saved, encrypted on this PC.{where}");
        _host.Activity.Info("ai", $"Picked up a copied {label} API key and checked it. AI steps can use {(service == AiService.ChatGpt ? "ChatGPT" : "Claude")}.");

        void Save()
        {
            if (service == AiService.ChatGpt) _host.Replies.SetOpenAiKey(key); else _host.Replies.SetKey(key);
            RaiseReplies();
            if (service == AiService.ChatGpt) LoadModels.Execute(null);
        }
    }

    // ---- OpenRouter: one sign-in, no key to copy, hundreds of models paid from the streamer's own credits

    public AsyncCommand SignInOpenRouter { get; }
    public RelayCommand CancelOpenRouter { get; }
    public RelayCommand SignOutOpenRouter { get; }
    public AsyncCommand LoadOpenRouterModels { get; }

    bool _signingIn, _loadingOpenRouter;
    CancellationTokenSource? _signInStop;
    string _openRouterNote = "";
    IReadOnlyList<ChoiceItem> _openRouterModels;

    public bool IsSigningIn => _signingIn;
    public bool HasOpenRouter => _host.Replies.HasOpenRouterKey;
    public string OpenRouterStatus => _signingIn
        ? "Waiting for you to finish on OpenRouter's page in your browser..."
        : _host.Replies.HasOpenRouterKey ? "Signed in. The key is saved, encrypted on this PC." : "Not signed in. Free to make an account; you add credits there and pay only for what you use.";
    public string OpenRouterNote { get => _openRouterNote; private set => Set(ref _openRouterNote, value); }
    public IReadOnlyList<ChoiceItem> OpenRouterModels { get => _openRouterModels; private set => Set(ref _openRouterModels, value); }
    public bool CanPickOpenRouterModel => _host.Replies.HasOpenRouterKey && _openRouterModels.Count > 0;

    public ChoiceItem? OpenRouterModel
    {
        get => _openRouterModels.FirstOrDefault(m => m.Id == _host.Replies.Settings.OpenRouterModel);
        set
        {
            if (value is null || value.Id == _host.Replies.Settings.OpenRouterModel) return;
            var s = _host.Replies.Settings.Copy();
            s.OpenRouterModel = value.Id;
            _host.Replies.Save(s);
            Raise();
        }
    }

    /// <summary>A sensible first pick when nothing is chosen yet: a Claude Sonnet if OpenRouter lists one, else the first.</summary>
    internal static ChoiceItem FirstPick(IReadOnlyList<ChoiceItem> models) =>
        models.Where(m => m.Id.StartsWith("anthropic/claude-sonnet", StringComparison.Ordinal)).OrderByDescending(m => m.Id, StringComparer.Ordinal).FirstOrDefault() ?? models[0];

    internal async Task SignInOpenRouterAsync()
    {
        OpenRouterNote = "";
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _signInStop = stop;
        SetSigningIn(true);
        try
        {
            var signIn = _host.Replies.BeginOpenRouterSignIn();
            _ui?.OpenUrl(signIn.Url);
            await _host.Replies.CompleteOpenRouterSignInAsync(signIn, stop.Token);
            _host.Activity.Info("ai", "Signed in to OpenRouter. AI steps can use any model it offers, paid from your OpenRouter credits.");
            if (!UsesOpenRouter && !_host.Replies.HasKey && !_host.Replies.HasOpenAiKey) SetService(AiService.OpenRouter);
            await LoadOpenRouterModelsAsync();
        }
        catch (OperationCanceledException) { OpenRouterNote = "Sign-in stopped. Press Sign in with OpenRouter to try again."; }
        catch (AiReplyException ex) { OpenRouterNote = ex.Message; }
        finally
        {
            _signInStop = null;
            SetSigningIn(false);
            RaiseReplies();
        }
    }

    void SetSigningIn(bool on)
    {
        _signingIn = on;
        Raise(nameof(IsSigningIn));
        Raise(nameof(OpenRouterStatus));
        SignInOpenRouter.NotifyCanExecuteChanged();
        CancelOpenRouter.NotifyCanExecuteChanged();
    }

    internal async Task LoadOpenRouterModelsAsync()
    {
        _loadingOpenRouter = true;
        LoadOpenRouterModels.NotifyCanExecuteChanged();
        OpenRouterNote = "Loading OpenRouter's models...";
        try
        {
            var models = (await _host.Replies.OpenRouterModelsAsync()).Select(m => new ChoiceItem(m.Id, m.Name)).ToList();
            OpenRouterModels = models;
            if (models.Count == 0) { OpenRouterNote = "OpenRouter listed no models right now. Try again in a moment."; return; }
            if (OpenRouterModel is null && _host.Replies.Settings.OpenRouterModel.Length == 0) OpenRouterModel = FirstPick(models);
            var saved = _host.Replies.Settings.OpenRouterModel;
            OpenRouterNote = saved.Length > 0 && models.All(m => m.Id != saved) ? $"{saved} is not offered any more. Pick another." : "";
        }
        catch (AiReplyException ex) { OpenRouterNote = ex.Message; }
        finally
        {
            _loadingOpenRouter = false;
            LoadOpenRouterModels.NotifyCanExecuteChanged();
            Raise(nameof(CanPickOpenRouterModel));
            Raise(nameof(OpenRouterModel));
            Raise(nameof(OpenRouterMissing));
        }
    }

    public string OpenAiKeyStatus => _host.Replies.HasOpenAiKey ? "Saved, encrypted on this PC." : "Not set. Press Get a key, or make one at platform.openai.com.";

    IReadOnlyList<string> _openAiModels;
    bool _loadingModels;
    string _modelsNote = "";

    /// <summary>The OpenAI models this key can chat with, newest first, from the account itself.</summary>
    public IReadOnlyList<string> OpenAiModels { get => _openAiModels; private set => Set(ref _openAiModels, value); }
    public string ModelsNote { get => _modelsNote; private set => Set(ref _modelsNote, value); }
    public bool CanPickOpenAiModel => _host.Replies.HasOpenAiKey && _openAiModels.Count > 0;

    public string? OpenAiModel
    {
        get => _host.Replies.Settings.OpenAiModel is { Length: > 0 } m ? m : null;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == _host.Replies.Settings.OpenAiModel) return;
            var s = _host.Replies.Settings.Copy();
            s.OpenAiModel = value;
            _host.Replies.Save(s);
            Raise();
        }
    }

    internal async Task LoadModelsAsync()
    {
        _loadingModels = true;
        LoadModels.NotifyCanExecuteChanged();
        ModelsNote = "Loading the models your OpenAI account offers...";
        try
        {
            var models = await _host.Replies.OpenAiModelsAsync();
            OpenAiModels = models;
            if (models.Count == 0) { ModelsNote = "This OpenAI key offers no chat models. Check the key's project at platform.openai.com."; return; }
            // A new key: start on the newest model. A saved pick stays, even if it is not listed any more.
            if (OpenAiModel is null) OpenAiModel = models[0];
            ModelsNote = OpenAiModel is { } m && !models.Contains(m) ? $"{m} is not offered to this key any more. Pick another." : "";
        }
        catch (AiReplyException ex) { ModelsNote = ex.Message; }
        finally
        {
            _loadingModels = false;
            LoadModels.NotifyCanExecuteChanged();
            Raise(nameof(CanPickOpenAiModel));
            Raise(nameof(OpenAiModel));
        }
    }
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

    public string KeyStatus => _host.Replies.HasKey ? "Saved, encrypted on this PC." : "Not set. Press Get a key, or make one at console.anthropic.com.";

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
        foreach (var n in new[] { nameof(KeyStatus), nameof(Personalities), nameof(Model), nameof(OpenAiKeyStatus), nameof(IsClaude), nameof(IsChatGpt),
                                  nameof(ClaudeTag), nameof(ChatGptTag), nameof(ClaudeMissing), nameof(ChatGptMissing), nameof(CanPickOpenAiModel), nameof(OpenAiModel),
                                  nameof(IsOpenRouter), nameof(OpenRouterTag), nameof(OpenRouterMissing), nameof(OpenRouterStatus), nameof(HasOpenRouter), nameof(CanPickOpenRouterModel), nameof(OpenRouterModel) }) Raise(n);
        SignOutOpenRouter.NotifyCanExecuteChanged();
        RemoveClaudeKey.NotifyCanExecuteChanged();
        RemoveOpenAiKey.NotifyCanExecuteChanged();
        LoadModels.NotifyCanExecuteChanged();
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

    /// <summary>Stops and starts the server again when it is on, for the top bar's Refresh. False when it is off.</summary>
    public async Task<bool> RestartAsync()
    {
        if (_server is not { } old) return false;
        _server = null;
        await old.DisposeAsync().ConfigureAwait(false);
        TurnOn(quiet: true);
        if (IsOn) _host.Activity.Info("ai", $"AI assistants restarted at {Url}.");
        return true;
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
        Note = "New key made. Press Connect again for your apps, or copy the setup again.";
        RefreshApps();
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

    // ---- Connect: set up Claude Code, Cursor and VS Code found on this PC in one click

    readonly AiApps _apps;
    IReadOnlyList<AiAppRow>? _appRows;

    /// <summary>The AI apps on this PC, each with Connect. Looked for once, when the page first shows them.</summary>
    public IReadOnlyList<AiAppRow> Apps => _appRows ??= Enum.GetValues<AiAppKind>()
        .Where(_apps.IsInstalled)
        .Select(a => new AiAppRow(a, this))
        .ToList();
    public bool NoAppsFound => Apps.Count == 0;

    internal bool AppConnected(AiAppKind app) => IsOn && _apps.IsConnected(app, Url, Key);

    internal async Task ConnectAppAsync(AiAppRow row)
    {
        var label = AiApps.Label(row.App);
        try
        {
            await _apps.ConnectAsync(row.App, Url, Key);
            row.Refresh();
            Note = row.App == AiAppKind.ClaudeCode
                ? "Claude Code has Cuetra now. Start a new Claude Code session to use it."
                : $"{label} has Cuetra now. If {label} is open, restart it so it loads Cuetra.";
            _host.Activity.Info("ai", $"Connected {label} to Cuetra's AI assistant server.");
        }
        catch (AiAppException ex)
        {
            Note = ex.Message;
            _host.Activity.Warn("ai", $"Could not connect {label}: {ex.Message}");
        }
    }

    void RefreshApps() { if (_appRows is { } rows) foreach (var r in rows) r.Refresh(); }

    void RaiseAll()
    {
        RefreshApps();
        Raise(nameof(Enabled));
        Raise(nameof(IsOn));
        Raise(nameof(Url));
        CopyClaudeCode.NotifyCanExecuteChanged();
        CopyJson.NotifyCanExecuteChanged();
        NewKey.NotifyCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        // Closing can run off the window's thread: stop the watch without touching anything on screen.
        _watch?.Dispose();
        _watch = null;
        _watching = null;
        if (_server is { } s) { _server = null; await s.DisposeAsync().ConfigureAwait(false); }
    }
}

/// <summary>One AI app found on this PC: its name, whether it has Cuetra, and Connect.</summary>
public sealed class AiAppRow : ObservableObject
{
    readonly AiAssistantsPage _page;

    internal AiAppRow(AiAppKind app, AiAssistantsPage page)
    {
        App = app;
        _page = page;
        Connect = new AsyncCommand(() => page.ConnectAppAsync(this), _ => { }, () => page.IsOn);
    }

    public AiAppKind App { get; }
    public string Label => AiApps.Label(App);
    /// <summary>"claude", "cursor" or "vscode": the logo to show, when there is one.</summary>
    public string Logo => App switch { AiAppKind.ClaudeCode => "claude", AiAppKind.Cursor => "cursor", _ => "vscode" };
    public AsyncCommand Connect { get; }
    public bool IsConnected => _page.AppConnected(App);
    public string Status => IsConnected ? "Connected" : _page.IsOn ? "Found on this PC" : "Found. Turn AI assistants on to connect";


    public void Refresh()
    {
        Raise(nameof(IsConnected));
        Raise(nameof(Status));
        Connect.NotifyCanExecuteChanged();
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
