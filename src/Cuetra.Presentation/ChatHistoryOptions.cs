using System.Globalization;
using Cuetra.Core.Chat;

namespace Cuetra.Presentation;

/// <summary>
/// Chat settings, Chat history: save chat or not, how long it is kept, the space it takes, its folder and
/// Delete now. A shorter time that would delete chat says how much and asks first.
/// </summary>
public sealed class ChatHistoryOptions : ObservableObject
{
    public const string Forever = "Keep forever", Custom = "Custom";
    static readonly (string Text, int? Days)[] Times = { ("7 days", 7), ("30 days", 30), ("90 days", 90), ("1 year", 365), (Forever, null) };

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ChatHistoryStore _logs;
    string _choice = Forever, _customDays = "", _space = "Measuring...";
    string? _message, _problem;

    public ChatHistoryOptions(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _logs = s.Host.ChatLogs;
        UseCustom = new AsyncCommand(UseCustomAsync, Failed);
        DeleteNow = new AsyncCommand(DeleteAsync, Failed);
        OpenFolder = new RelayCommand(() => ui.OpenFolder(_logs.Folder));
        _logs.Changed += () => { ui.Post(ShowSettings); _ = MeasureAsync(); };
        ShowSettings();
    }

    public bool Save
    {
        get => _logs.Settings.Save;
        set
        {
            if (value == _logs.Settings.Save) return;
            Say(null);
            try { _logs.SetSave(value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed(ex); Raise(); }
        }
    }

    public IReadOnlyList<string> Choices { get; } = Times.Select(t => t.Text).Append(Custom).ToArray();

    public string Choice
    {
        get => _choice;
        set
        {
            if (value is null || !Set(ref _choice, value)) return;
            Raise(nameof(IsCustom));
            Say(null);
            if (value == Custom) return;   // the number comes next
            Applying = ApplyAsync(Times.First(t => t.Text == value).Days);
        }
    }

    /// <summary>The last pick, until it is saved, turned down or failed.</summary>
    internal Task Applying { get; private set; } = Task.CompletedTask;

    public bool IsCustom => _choice == Custom;
    public string CustomDays { get => _customDays; set => Set(ref _customDays, value ?? ""); }
    public AsyncCommand UseCustom { get; }
    public AsyncCommand DeleteNow { get; }
    public RelayCommand OpenFolder { get; }

    /// <summary>12.4 MB, 214 days of chat.</summary>
    public string Space { get => _space; private set => Set(ref _space, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public string CopiesNote => "Deleting chat here does not delete the copies in viewer profiles (Leaderboard) or in backups you already have.";
    public string BackupNote => $"A backup holds only your newest chat logs, up to {ChatLogFiles.Size(ChatLogFiles.BackupLimit)}. Restoring one adds its chat and never removes yours. To keep every log safe, copy the folder.";

    async Task UseCustomAsync()
    {
        if (!int.TryParse(CustomDays.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var days) || days is < 1 or > ChatHistorySettings.MaxDays)
        {
            Say(null, $"Type a whole number of days, from 1 to {ChatHistorySettings.MaxDays}.");
            return;
        }
        await ApplyAsync(days);
    }

    async Task ApplyAsync(int? days)
    {
        try
        {
            if (days is { } keep)
            {
                var old = await Task.Run(() => _logs.OlderThan(keep));
                if (old.Days > 0 && !Ask("Delete older chat?",
                        $"Keeping chat for {Days(keep)} deletes {Days(old.Days)} of saved chat now: {ChatLogFiles.Size(old.Bytes)}, {Span(old)}. From then on, each day is deleted once it is older than that.\n\nThis cannot be undone. {CopiesNote}",
                        $"Delete and keep {Days(keep)}"))
                {
                    _ui.Post(ShowSettings);
                    Say("Nothing was changed or deleted.");
                    return;
                }
            }
            var done = await _logs.KeepAsync(days);
            _ui.Post(ShowSettings);
            if (done.Failed.Count > 0) Say(null, FailedText(done));
            else if (days is null) Say("Chat is kept forever.");
            else Say(done.Days > 0 ? $"Deleted {Days(done.Days)} of saved chat ({ChatLogFiles.Size(done.Bytes)}). Chat is now kept for {Days(days.Value)}." : $"Chat is now kept for {Days(days.Value)}. Nothing is older than that yet.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Failed(ex); }
    }

    async Task DeleteAsync()
    {
        Say(null);
        var all = await Task.Run(_logs.Usage);
        if (!Ask("Delete all saved chat?",
                $"This deletes {(all.Days == 0 ? "all saved chat" : $"{Days(all.Days)} of saved chat: {ChatLogFiles.Size(all.Bytes)}, {Span(all)}")}. It also empties the Chat window, Event Feed and OBS dock. New chat is {(Save ? "saved as before" : "not saved, because Save chat is off")}.\n\nThis cannot be undone. {CopiesNote}",
                "Delete all")) return;
        var done = await _s.Host.Chat.DeleteSavedAsync();
        if (done.Failed.Count > 0) Say(null, FailedText(done));
        else Say("All saved chat is deleted.");
    }

    bool Ask(string title, string text, string ok)
    {
        var ask = new ConfirmDialog(title, text, ok);
        _ui.ShowDialog(ask);
        return ask.Accepted;
    }

    /// <summary>Reads how much is saved, off the window's thread: years of chat are many files.</summary>
    public async Task MeasureAsync()
    {
        string text;
        try
        {
            var all = await Task.Run(_logs.Usage);
            text = all.Days == 0 ? "No chat is saved yet" : $"{ChatLogFiles.Size(all.Bytes)}, {Days(all.Days)} of chat";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { text = $"Could not look in the folder: {ex.Message}"; }
        _ui.Post(() => Space = text);
    }

    void ShowSettings()
    {
        var days = _logs.Settings.KeepDays;
        _choice = Times.FirstOrDefault(t => t.Days == days).Text ?? Custom;
        _customDays = days?.ToString(CultureInfo.InvariantCulture) ?? "";
        Raise(nameof(Save)); Raise(nameof(Choice)); Raise(nameof(IsCustom)); Raise(nameof(CustomDays));
    }

    void Say(string? message, string? problem = null) => _ui.Post(() => { Message = message; Problem = problem; });

    void Failed(Exception ex)
    {
        _ui.Post(ShowSettings);
        Say(null, $"That did not work: {ex.Message}");
    }

    static string FailedText(ChatLogDeletion done) =>
        $"Could not delete {done.Failed.Count} file(s), like {done.Failed[0]}. Close any program that has them open and try again. Activity has the list.";

    static string Days(int n) => n == 1 ? "1 day" : n.ToString("N0", CultureInfo.InvariantCulture) + " days";

    static string Span(ChatLogUsage u) => u.From == u.To ? $"from {Date(u.From)}" : $"from {Date(u.From)} to {Date(u.To)}";

    static string Date(DateOnly? d) => d?.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture) ?? "";
}
