using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

public partial class ObsPanel : System.Windows.Controls.UserControl
{
    public ObsPanel() => InitializeComponent();

    async void Apply(object sender, System.Windows.RoutedEventArgs e)
    {
        IsEnabled = false;
        try { await ((ObsSettings)DataContext).ApplyAsync(Secret.Password); }
        finally { Secret.Clear(); IsEnabled = true; }
    }
}
