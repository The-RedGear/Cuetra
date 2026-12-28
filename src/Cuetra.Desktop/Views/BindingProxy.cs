using System.Windows;

namespace Cuetra.Desktop.Views;

/// <summary>Lets a DataGrid column (not part of the visual tree) bind to the page, like its Visibility.</summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy));

    public object? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
