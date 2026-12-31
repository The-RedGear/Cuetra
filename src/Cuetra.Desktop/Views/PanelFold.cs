using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Set on a panel's title: clicking the title folds the panel shut, with an arrow beside it, and the
/// page (an <see cref="IPanelFolds"/>) remembers it for next time. The panel's body must be a StackPanel,
/// with the title, or the row holding it, first. Everything after it moves into one body that hides.
/// </summary>
public static class PanelFold
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(PanelFold), new PropertyMetadata(null, OnKey));
    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    static readonly DependencyProperty DoneProperty = DependencyProperty.RegisterAttached(
        "Done", typeof(bool), typeof(PanelFold), new PropertyMetadata(false));

    static void OnKey(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock title || e.OldValue is not null) return;
        title.Loaded += (_, _) => Build(title);
    }

    static void Build(TextBlock title)
    {
        if ((bool)title.GetValue(DoneProperty) || GetKey(title) is not { } key) return;
        // The panel's StackPanel and the child of it that holds the title.
        FrameworkElement header = title;
        while (header.Parent is FrameworkElement up && up is not StackPanel) header = up;
        if (header.Parent is not StackPanel panel) return;
        if (header == title && title.Parent != panel) return;
        title.SetValue(DoneProperty, true);

        var folds = FindFolds(title);
        var body = new StackPanel();
        var index = panel.Children.IndexOf(header);
        var rest = panel.Children.Cast<UIElement>().Skip(index + 1).ToList();
        foreach (var r in rest) panel.Children.Remove(r);
        foreach (var r in rest) body.Children.Add(r);
        panel.Children.Insert(index + 1, body);

        // The title goes inside a flat button with an arrow, where it stood.
        var holder = (Panel)title.Parent;
        var at = holder.Children.IndexOf(title);
        holder.Children.RemoveAt(at);
        var arrow = new TextBlock
        {
            FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        arrow.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        DockPanel.SetDock(arrow, Dock.Left);
        var titleMargin = title.Margin;
        var row = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
        var button = new Button
        {
            Content = row, Cursor = Cursors.Hand, Margin = titleMargin, Padding = new Thickness(0),
            HorizontalAlignment = title.HorizontalAlignment, VerticalAlignment = title.VerticalAlignment,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Template = FlatTemplate(),
        };
        DockPanel.SetDock(button, DockPanel.GetDock(title));
        Grid.SetRow(button, Grid.GetRow(title));
        Grid.SetColumn(button, Grid.GetColumn(title));
        title.Margin = new Thickness(0);
        row.Children.Add(arrow);
        row.Children.Add(title);
        holder.Children.Insert(at, button);

        var headerMargin = header == title ? titleMargin : header.Margin;
        void Show(bool folded)
        {
            body.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
            arrow.Text = folded ? "\uE76C" : "\uE70D";
            var m = headerMargin;
            var shut = new Thickness(m.Left, m.Top, m.Right, folded ? 0 : m.Bottom);
            if (header == title) button.Margin = shut; else header.Margin = shut;
            AutomationProperties.SetName(button, (folded ? "Show " : "Hide ") + title.Text);
            AutomationProperties.SetHelpText(button, folded ? "Folded shut" : "Open");
        }
        Show(folds?.IsFolded(key) == true);
        button.Click += (_, _) =>
        {
            var folded = body.Visibility == Visibility.Visible;
            Show(folded);
            FindFolds(button)?.SetFolded(key, folded);
        };
    }

    static IPanelFolds? FindFolds(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: IPanelFolds f }) return f;
        return null;
    }

    static ControlTemplate FlatTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        border.AppendChild(content);
        t.VisualTree = border;
        return t;
    }
}
