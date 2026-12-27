using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Cuetra.Presentation;

namespace Cuetra.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this, App.IsDark);
        // Glue only: the shell decides whether the open menu has room.
        SizeChanged += (_, _) => { if (DataContext is ShellViewModel s) s.WindowWidth = ActualWidth; };
        // Glue only: the shell decides whether Cuetra may close (it asks when something is not saved).
        Closing += (_, e) => { if (DataContext is ShellViewModel s && !s.CanQuit()) e.Cancel = true; };
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ShellViewModel shell)
            {
                shell.Search.PropertyChanged += OnSearchChanged;
                // Restart now for an update: close the usual way, so unsaved edits still ask first.
                shell.CloseRequested += () => Dispatcher.BeginInvoke(Close);
            }
        };
    }

    /// <summary>Glue only: put the cursor in the Ctrl+K box when it opens, and keep the chosen row in view.</summary>
    void OnSearchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not CommandPalette search) return;
        if (e.PropertyName == nameof(CommandPalette.IsOpen) && search.IsOpen)
            Dispatcher.BeginInvoke(() => { SearchInput.Focus(); SearchInput.SelectAll(); }, DispatcherPriority.Input);
        if (e.PropertyName == nameof(CommandPalette.SelectedIndex) && search.Selected is { } item)
            SearchResults.ScrollIntoView(item);
    }
}
