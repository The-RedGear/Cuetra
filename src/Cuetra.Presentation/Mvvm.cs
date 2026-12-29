using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Cuetra.Presentation;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute()) { }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => execute(parameter);
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Async command that disables itself while running and reports failures instead of crashing the app.</summary>
public sealed class AsyncCommand : ICommand
{
    readonly Func<object?, Task> _execute;
    readonly Func<object?, bool>? _canExecute;
    readonly Action<Exception> _onError;
    bool _running;

    public AsyncCommand(Func<object?, Task> execute, Action<Exception> onError, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _onError = onError;
        _canExecute = canExecute;
    }

    public AsyncCommand(Func<Task> execute, Action<Exception> onError, Func<bool>? canExecute = null)
        : this(_ => execute(), onError, canExecute is null ? null : _ => canExecute()) { }

    public event EventHandler? CanExecuteChanged;

    /// <summary>
    /// On: the button can be pressed again while the last press is still going, like Test sound,
    /// which starts the sound over. The work itself stops the earlier run. Off by default.
    /// </summary>
    public bool Restartable { get; init; }
    public bool CanExecute(object? parameter) => (Restartable || !_running) && (_canExecute?.Invoke(parameter) ?? true);
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    public async void Execute(object? parameter) => await ExecuteAsync(parameter);

    /// <summary>Same as Execute, but awaitable. Errors go to the error callback, never out.</summary>
    public async Task ExecuteAsync(object? parameter = null)
    {
        _running = true;
        NotifyCanExecuteChanged();
        try { await _execute(parameter); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onError(ex); }
        finally
        {
            _running = false;
            NotifyCanExecuteChanged();
        }
    }
}

/// <summary>Things only the real UI can do. The desktop app implements this.</summary>
public interface IShellServices
{
    /// <summary>Runs an action on the UI thread.</summary>
    void Post(Action action);
    void OpenFolder(string path);
    void OpenUrl(string url);

    /// <summary>Opens a file in its default app, for example a recipe .json in your editor.</summary>
    void OpenFile(string path);

    void CopyText(string text);

    /// <summary>Calls action on the UI thread every interval until disposed. Used for live timer displays.</summary>
    IDisposable Every(TimeSpan interval, Action action);

    /// <summary>Shows a page in its own window (Chat, Activity). Showing it again brings the window to the front.</summary>
    void ShowWindow(PageViewModel page, string title, double width, double height);

    /// <summary>File pickers. Return null when the user cancels.</summary>
    string? PickOpenFile(string title, string filter);
    string? PickSaveFile(string title, string filter, string suggestedName);
    string? PickFolder(string title) => throw new NotSupportedException("Picking a folder is not available here.");

    string? ReadClipboardText();

    /// <summary>The names of the fonts on this PC.</summary>
    IReadOnlyList<string> InstalledFonts() => [];

    /// <summary>Shows a modal dialog and returns when it closes. Check dialog.Accepted afterwards.</summary>
    void ShowDialog(DialogViewModel dialog);

    /// <summary>Opens a code file in VS Code, or the app Windows uses for it. Returns what was used, for the status line.</summary>
    string OpenCodeFile(string path) => throw new NotSupportedException("Opening files is not available here.");

    /// <summary>Whether Windows Firewall lets another PC reach the overlay port.</summary>
    OverlayFirewallKind OverlayFirewall(int port) => OverlayFirewallKind.Unknown;

    /// <summary>Asks Windows to allow overlay pages from the home network. Null when it worked, otherwise what to do.</summary>
    string? AllowOverlayFirewall(int port) => "Allowing overlays in the firewall is only available in the Windows app.";
}

/// <summary>What Windows Firewall does with overlay pages on another PC.</summary>
public enum OverlayFirewallKind { Unknown, Off, NoRule, Open, Blocked, Public }

/// <summary>
/// A list the views watch, that can also swap everything in it as one change. Lists draw a reset
/// once, where clearing and adding a line at a time redraws for every line.
/// </summary>
public sealed class ResettableCollection<T> : System.Collections.ObjectModel.ObservableCollection<T>
{
    public void Reset(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }
}
