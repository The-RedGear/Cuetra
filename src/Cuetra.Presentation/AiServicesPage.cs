using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > AI services: the one place a streamer adds the AI that answers AI steps (AI reply,
/// Ask AI, Summarize chat, If AI flags a message) and Try it. One list of added services, one Add
/// button that takes any key (Cuetra knows whose it is from its shape) or an OpenRouter sign-in, and
/// the personalities and longest reply. Every key goes to SecretStore through <see cref="AiReplies"/>.
/// </summary>
public sealed class AiServicesPage : PageViewModel, IAsyncDisposable, IPageMenu, ISecretField
{
    readonly ShowHost _host;
    IShellServices? _ui;
    readonly Dictionary<string, AiServiceRow> _rows = new();

    public AiServicesPage(ShowHost host)
    {
        _host = host;
        StartAdding = new RelayCommand(() => { IsAdding = true; AddNote = ""; });
        StopAdding = new RelayCommand(() => { IsAdding = false; StopWatching(null); AddNote = ""; PastedKey = ""; });
        AddPasted = new AsyncCommand(_ => AddPastedAsync(), ex => AddNote = ex.Message, _ => !_checking);
        GetClaudeKey = new RelayCommand(() => WatchForKey(AiService.Claude));
        GetOpenAiKey = new RelayCommand(() => WatchForKey(AiService.ChatGpt));
        StopKeyWatch = new RelayCommand(() => StopWatching("Stopped watching for a copied key."), () => _watching is not null);
        SignInOpenRouter = new AsyncCommand(_ => SignInOpenRouterAsync(), ex => AddNote = ex.Message, _ => !_signingIn);
        CancelOpenRouter = new RelayCommand(() => _signInStop?.Cancel(), () => _signingIn);
        NewPersonality = new RelayCommand(() => Show(new PersonalityDialog(host), RaiseAll));
        _openAiModels = host.Replies.Settings.OpenAiModel is { Length: > 0 } m ? new[] { new ChoiceItem(m, m) } : Array.Empty<ChoiceItem>();
        _openRouterModels = host.Replies.Settings.OpenRouterModel is { Length: > 0 } om ? new[] { new ChoiceItem(om, om) } : Array.Empty<ChoiceItem>();
        _longest = host.Replies.Settings.Longest.ToString();
        host.Replies.Changed += RaiseAll;
        host.RecipesReloaded += _ => Raise(nameof(Personalities));
        UpdateSummary();
    }

    public override string Title => "AI services";
    public override string? Subtitle => "The AI that answers your AI steps, like AI reply on a !ask command.";
    public PlatformStatus Summary { get; } = new("AI services");

    public void AttachUi(IShellServices ui)
    {
        _ui = ui;
        // A key that is saved but has no model picked yet gets its list on first show.
        if (_host.Replies.HasOpenAiKey && _openAiModels.Count <= 1) _ = LoadModelsAsync();
        if (_host.Replies.HasOpenRouterKey && _openRouterModels.Count <= 1) _ = LoadOpenRouterModelsAsync();
    }

    // ---- The list: one row per service that has a key

    public IReadOnlyList<AiServiceRow> Services => _host.Replies.AddedServices.Select(Row).ToList();
    public bool HasServices => _host.Replies.AddedServices.Count > 0;
    public bool NoServices => !HasServices;

    AiServiceRow Row(string service)
    {
        if (!_rows.TryGetValue(service, out var row)) _rows[service] = row = new AiServiceRow(service, this);
        return row;
    }

    internal ShowHost Host => _host;
    internal bool IsDefault(string service) => _host.Replies.Settings.Service == service;

    /// <summary>Whether the service can answer right now: a key, and a model for the two that pick from a list.</summary>
    internal bool Ready(string service) => _host.Replies.HasKeyFor(service) && service switch
    {
        AiService.ChatGpt => _host.Replies.Settings.OpenAiModel.Length > 0,
        AiService.OpenRouter => _host.Replies.Settings.OpenRouterModel.Length > 0,
        _ => true,
    };

    internal IReadOnlyList<ChoiceItem> ModelsFor(string service) => service switch
    {
        AiService.ChatGpt => _openAiModels,
        AiService.OpenRouter => _openRouterModels,
        _ => ClaudeModels,
    };

    internal string ModelOf(string service) => service switch
    {
        AiService.ChatGpt => _host.Replies.Settings.OpenAiModel,
        AiService.OpenRouter => _host.Replies.Settings.OpenRouterModel,
        _ => _host.Replies.Settings.Model,
    };

    internal void SetModel(string service, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id == ModelOf(service)) return;
        var s = _host.Replies.Settings.Copy();
        switch (service)
        {
            case AiService.ChatGpt: s.OpenAiModel = id; break;
            case AiService.OpenRouter: s.OpenRouterModel = id; break;
            default: s.Model = id; break;
        }
        _host.Replies.Save(s);
    }

    internal string ModelNote(string service) => service switch
    {
        AiService.ChatGpt => _modelsNote,
        AiService.OpenRouter => _openRouterNote,
        _ => "",
    };

    internal Task LoadModelsFor(string service) => service switch
    {
        AiService.ChatGpt => LoadModelsAsync(),
        AiService.OpenRouter => LoadOpenRouterModelsAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>Makes the service the one AI steps ask when they do not pick one.</summary>
    internal void MakeDefault(string service)
    {
        if (IsDefault(service)) return;
        var s = _host.Replies.Settings.Copy();
        s.Service = service;
        _host.Replies.Save(s);
        var label = AiService.Label(service);
        _host.Activity.Info("ai", Ready(service)
            ? $"AI steps now ask {label}, unless a step picks another one."
            : $"AI steps now ask {label}, unless a step picks another one. Pick a {label} model first, or they stop with a message.");
    }

    internal void Remove(string service)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog("Remove AI service", $"Remove {AiService.Label(service)}? Its key is deleted from this PC.", "Remove");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        var label = AiService.Label(service);
        var next = _host.Replies.RemoveService(service);
        _rows.Remove(service);
        _host.Activity.Info("ai", next is not null
            ? $"Removed {label}. AI steps now ask {AiService.Label(next)}."
            : $"Removed {label}. AI steps that use {label} stop with a message until you add it again.");
    }

    /// <summary>Change key: the Add panel, ready for the new key. A key for the same service replaces the old one.</summary>
    internal void ChangeKey(string service)
    {
        IsAdding = true;
        AddNote = service == AiService.OpenRouter
            ? "Press Sign in with OpenRouter to get a new key."
            : $"Paste your new {AiService.Label(service)} key below. It replaces the old one.";
    }

    // ---- Add AI service: one panel, three ways in

    bool _adding, _checking;
    string _pastedKey = "", _addNote = "";

    public RelayCommand StartAdding { get; }
    public RelayCommand StopAdding { get; }
    public AsyncCommand AddPasted { get; }

    public bool IsAdding { get => _adding; set => Set(ref _adding, value); }
    /// <summary>What is in the paste box: never shown again or logged.</summary>
    public string PastedKey { get => _pastedKey; set => Set(ref _pastedKey, value); }

    /// <summary>
    /// From the paste box. A whole key is added the moment it lands: nothing else to press. Anything
    /// else waits for Add, which says what is wrong with it.
    /// </summary>
    public string Secret
    {
        set
        {
            PastedKey = value;
            if (AiService.SpotKey(value) is not null && AddPasted.CanExecute(null)) AddPasted.Execute(null);
        }
    }
    /// <summary>Under the Add panel: what happened with the last key, sign-in or watch.</summary>
    public string AddNote { get => _addNote; private set => Set(ref _addNote, value); }

    internal async Task AddPastedAsync()
    {
        var key = PastedKey.Trim();
        if (key.Length == 0) { AddNote = "Paste a key first."; return; }
        if (AiService.SpotKey(key) is not { } service)
        {
            AddNote = "That does not look like a Claude, ChatGPT or OpenRouter key. Copy the whole key and paste it again.";
            return;
        }
        await TakeKeyAsync(service, key);
    }

    /// <summary>Checks the key with its service (free), then adds it. A key the service turns down is not saved.</summary>
    internal async Task TakeKeyAsync(string service, string key)
    {
        var label = AiService.Label(service);
        _checking = true;
        AddPasted.NotifyCanExecuteChanged();
        AddNote = $"Checking your {label} key...";
        try
        {
            await _host.Replies.CheckKeyAsync(service, key);
        }
        catch (AiReplyException ex) when (ex.KeyRejected)
        {
            AddNote = $"{label} did not accept that key, so it was not saved. Make a new one and copy it.";
            return;
        }
        catch (AiReplyException ex)
        {
            await Add($"Added {label}, but Cuetra could not check the key just now: {ex.Message}");
            return;
        }
        finally
        {
            _checking = false;
            AddPasted.NotifyCanExecuteChanged();
        }
        await Add(null);

        async Task Add(string? note)
        {
            var replaced = _host.Replies.HasKeyFor(service);
            var isDefault = _host.Replies.AddService(service, key);
            PastedKey = "";
            IsAdding = false;
            AddNote = "";
            Row(service).Note = note ?? (replaced ? "New key saved." : isDefault ? "Added. AI steps use it." : $"Added. Press Use for AI steps to make it the default.");
            _host.Activity.Info("ai", replaced ? $"Saved a new {label} key." : $"Added {label} on AI services{(isDefault ? ". AI steps use it." : ".")}");
            await LoadModelsFor(service);
        }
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

    public bool IsWatching => _watching is not null;

    internal void WatchForKey(string service)
    {
        if (_ui is null) return;
        StopWatching(null);
        // Whatever is on the clipboard now was there before, so only a new copy counts.
        _clipboardSeen = _ui.ReadClipboardText();
        _watching = service;
        _watchEnds = _host.Time.GetUtcNow() + KeyWatchTime;
        AddNote = "Make a key on the page that just opened and press its Copy button. Cuetra picks it up from here, nothing to paste.";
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
        if (was is not null && why is not null) AddNote = why;
        RaiseWatching();
    }

    void RaiseWatching()
    {
        Raise(nameof(IsWatching));
        StopKeyWatch.NotifyCanExecuteChanged();
    }

    /// <summary>Once a second while watching. The clipboard text is never logged or shown, only checked for a key shape.</summary>
    internal void LookAtClipboard()
    {
        if (_watching is null || _ui is null) return;
        if (_host.Time.GetUtcNow() >= _watchEnds)
        {
            StopWatching("Stopped watching after 10 minutes. Press Get a key to try again, or paste the key.");
            return;
        }
        string? text;
        try { text = _ui.ReadClipboardText(); } catch (Exception) { return; }   // another app holds the clipboard; try next second
        if (text == _clipboardSeen) return;
        _clipboardSeen = text;
        if (AiService.SpotKey(text) is not { } kind) return;
        StopWatching(null);
        _ = TakeKeyAsync(kind, text!.Trim());
    }

    // ---- OpenRouter: one sign-in, no key to copy

    public AsyncCommand SignInOpenRouter { get; }
    public RelayCommand CancelOpenRouter { get; }

    bool _signingIn, _loadingOpenRouter, _loadingModels;
    CancellationTokenSource? _signInStop;
    string _openRouterNote = "", _modelsNote = "";
    IReadOnlyList<ChoiceItem> _openRouterModels, _openAiModels;

    public bool IsSigningIn => _signingIn;

    /// <summary>A sensible first pick when nothing is chosen yet: a Claude Sonnet if OpenRouter lists one, else the first.</summary>
    internal static ChoiceItem FirstPick(IReadOnlyList<ChoiceItem> models) =>
        models.Where(m => m.Id.StartsWith("anthropic/claude-sonnet", StringComparison.Ordinal)).OrderByDescending(m => m.Id, StringComparer.Ordinal).FirstOrDefault() ?? models[0];

    internal async Task SignInOpenRouterAsync()
    {
        AddNote = "";
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _signInStop = stop;
        SetSigningIn(true);
        try
        {
            var replaced = _host.Replies.HasOpenRouterKey;
            var signIn = _host.Replies.BeginOpenRouterSignIn();
            _ui?.OpenUrl(signIn.Url);
            await _host.Replies.CompleteOpenRouterSignInAsync(signIn, stop.Token);
            // The sign-in saved the key; AddService makes it the default when nothing else can answer.
            var isDefault = _host.Replies.UseIfNoneAnswers(AiService.OpenRouter);
            IsAdding = false;
            Row(AiService.OpenRouter).Note = replaced ? "Signed in again." : isDefault ? "Added. AI steps use it." : "Added. Press Use for AI steps to make it the default.";
            _host.Activity.Info("ai", "Signed in to OpenRouter. AI steps can use any model it offers, paid from your OpenRouter credits.");
            await LoadOpenRouterModelsAsync();
        }
        catch (OperationCanceledException) { AddNote = "Sign-in stopped. Press Sign in with OpenRouter to try again."; }
        catch (AiReplyException ex) { AddNote = ex.Message; }
        finally
        {
            _signInStop = null;
            SetSigningIn(false);
            RaiseAll();
        }
    }

    void SetSigningIn(bool on)
    {
        _signingIn = on;
        Raise(nameof(IsSigningIn));
        SignInOpenRouter.NotifyCanExecuteChanged();
        CancelOpenRouter.NotifyCanExecuteChanged();
    }

    internal async Task LoadOpenRouterModelsAsync()
    {
        if (_loadingOpenRouter) return;
        _loadingOpenRouter = true;
        _openRouterNote = "Loading OpenRouter's models...";
        RaiseRow(AiService.OpenRouter);
        try
        {
            var models = (await _host.Replies.OpenRouterModelsAsync()).Select(m => new ChoiceItem(m.Id, m.Name)).ToList();
            if (models.Count == 0) { _openRouterNote = "OpenRouter listed no models right now. Try again in a moment."; return; }
            _openRouterModels = models;
            if (_host.Replies.Settings.OpenRouterModel.Length == 0) SetModel(AiService.OpenRouter, FirstPick(models).Id);
            var saved = _host.Replies.Settings.OpenRouterModel;
            _openRouterNote = models.All(m => m.Id != saved) ? $"{saved} is not offered any more. Pick another." : "";
        }
        catch (AiReplyException ex) { _openRouterNote = ex.Message; }
        finally
        {
            _loadingOpenRouter = false;
            RaiseRow(AiService.OpenRouter);
        }
    }

    internal async Task LoadModelsAsync()
    {
        if (_loadingModels) return;
        _loadingModels = true;
        _modelsNote = "Loading the models your OpenAI account offers...";
        RaiseRow(AiService.ChatGpt);
        try
        {
            var models = await _host.Replies.OpenAiModelsAsync();
            if (models.Count == 0) { _modelsNote = "This OpenAI key offers no chat models. Check the key's project at platform.openai.com."; return; }
            _openAiModels = models.Select(m => new ChoiceItem(m, m)).ToList();
            // A new key: start on the newest model. A saved pick stays, even if it is not listed any more.
            if (_host.Replies.Settings.OpenAiModel.Length == 0) SetModel(AiService.ChatGpt, models[0]);
            var saved = _host.Replies.Settings.OpenAiModel;
            _modelsNote = !models.Contains(saved) ? $"{saved} is not offered to this key any more. Pick another." : "";
        }
        catch (AiReplyException ex) { _modelsNote = ex.Message; }
        finally
        {
            _loadingModels = false;
            RaiseRow(AiService.ChatGpt);
        }
    }

    static readonly IReadOnlyList<ChoiceItem> ClaudeModels = AiReplySettings.Models.Select(m => new ChoiceItem(m.Id, m.Label)).ToList();

    // ---- Personalities and longest reply

    public RelayCommand NewPersonality { get; }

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

    internal void EditPersonality(string name) => Show(new PersonalityDialog(_host, name), RaiseAll);
    internal void CopyPersonality(string name) => Show(new PersonalityDialog(_host, null, name), RaiseAll);

    internal void MakeDefaultPersonality(string name)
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

    // ---- Glue

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Add AI service...", () => StartAdding.Execute(null), Glyphs.Add),
        MenuEntry.Separator,
        MenuEntry.Do("New personality...", () => NewPersonality.Execute(null), Glyphs.Add),
        MenuEntry.Do("Edit the default personality", () => EditPersonality(_host.Replies.Settings.Default), Glyphs.Edit),
    };

    void Show(DialogViewModel dialog, Action after)
    {
        if (_ui is null) return;
        dialog.CloseRequested += () => { if (dialog.Accepted) after(); };
        _ui.ShowDialog(dialog);
    }

    void RaiseRow(string service) { if (_rows.TryGetValue(service, out var r)) r.Refresh(); }

    void UpdateSummary()
    {
        var s = _host.Replies.Settings.Service;
        if (Ready(s)) Summary.SetConnected($"{AiService.Label(s)} answers AI steps");
        else if (HasServices) Summary.SetProblem($"AI steps ask {AiService.Label(s)}, which is not set up", "Add it, or press Use for AI steps on another one");
        else Summary.SetOff();
    }

    void RaiseAll()
    {
        foreach (var r in _rows.Values) r.Refresh();
        Raise(nameof(Services));
        Raise(nameof(HasServices));
        Raise(nameof(NoServices));
        Raise(nameof(Personalities));
        UpdateSummary();
    }

    public ValueTask DisposeAsync()
    {
        // Closing can run off the window's thread: stop the watch without touching anything on screen.
        _watch?.Dispose();
        _watch = null;
        _watching = null;
        _signInStop?.Cancel();
        return ValueTask.CompletedTask;
    }
}

/// <summary>One added AI service: its name, whether AI steps use it, its model, and what can be done with it.</summary>
public sealed class AiServiceRow : ObservableObject, IHasMenu
{
    readonly AiServicesPage _page;
    string _note = "";

    internal AiServiceRow(string service, AiServicesPage page)
    {
        Service = service;
        _page = page;
        MakeDefault = new RelayCommand(() => page.MakeDefault(service), () => !IsDefault);
        Remove = new RelayCommand(() => page.Remove(service));
        ChangeKey = new RelayCommand(() => page.ChangeKey(service));
        ReloadModels = new AsyncCommand(_ => page.LoadModelsFor(service), _ => { }, _ => CanReload);
    }

    public string Service { get; }
    public string Label => AiService.Label(Service);
    /// <summary>"claude", "openrouter" or "chatgpt": the logo to show, when there is one.</summary>
    public string Logo => Service;
    public string Mark => Service switch { AiService.ChatGpt => "G", AiService.OpenRouter => "O", _ => "C" };
    public bool IsDefault => _page.IsDefault(Service);
    public bool IsNotDefault => !IsDefault;
    public string Status => _page.Ready(Service) ? (IsDefault ? "AI steps use this" : "Ready") : "Pick a model";
    public bool IsReady => _page.Ready(Service);
    public IReadOnlyList<ChoiceItem> Models => _page.ModelsFor(Service);
    public ChoiceItem? Model
    {
        get => Models.FirstOrDefault(m => m.Id == _page.ModelOf(Service));
        set { if (value is not null) _page.SetModel(Service, value.Id); }
    }
    public bool CanReload => Service != AiService.Claude;
    /// <summary>What just happened to this service, or a model problem. Empty most of the time.</summary>
    public string Note
    {
        get => _page.ModelNote(Service) is { Length: > 0 } problem ? problem : _note;
        internal set { _note = value; Raise(); Raise(nameof(HasNote)); }
    }
    public bool HasNote => Note.Length > 0;

    public RelayCommand MakeDefault { get; }
    public RelayCommand Remove { get; }
    public RelayCommand ChangeKey { get; }
    public AsyncCommand ReloadModels { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Use for AI steps", () => MakeDefault.Execute(null), Glyphs.Star, !IsDefault),
        MenuEntry.Do(Service == AiService.OpenRouter ? "Sign in again..." : "Change key...", () => ChangeKey.Execute(null), Glyphs.Edit),
        MenuEntry.Do("Load the models again", () => ReloadModels.Execute(null), Glyphs.Reload, CanReload),
        MenuEntry.Separator,
        MenuEntry.Do("Remove", () => Remove.Execute(null), Glyphs.Delete),
    };

    internal void Refresh()
    {
        foreach (var n in new[] { nameof(IsDefault), nameof(IsNotDefault), nameof(Status), nameof(IsReady), nameof(Models), nameof(Model), nameof(Note), nameof(HasNote) }) Raise(n);
        MakeDefault.NotifyCanExecuteChanged();
    }
}
