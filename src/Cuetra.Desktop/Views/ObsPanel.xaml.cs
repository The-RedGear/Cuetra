using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

public partial class ObsPanel : System.Windows.Controls.UserControl
{
    public ObsPanel()
    {
        InitializeComponent();
        // A PasswordBox cannot bind. Hand what is typed to the page, and clear the box once Connect has saved it.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ObsSettings obs)
                obs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ObsSettings.HasSavedPassword)) Secret.Clear(); };
        };
    }

    void PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ObsSettings obs) obs.PendingPassword = Secret.Password;
    }
}
