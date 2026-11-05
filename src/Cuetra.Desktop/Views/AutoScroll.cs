using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: keeps a live list pinned to the newest item, unless the user has scrolled
/// up to read. Usage: views:AutoScroll.Enabled="True" on a ListBox.
/// </summary>
public static class AutoScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(AutoScroll), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    static readonly DependencyProperty HookProperty = DependencyProperty.RegisterAttached(
        "Hook", typeof(Hook), typeof(AutoScroll), new PropertyMetadata(null));

    static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list || e.NewValue is not true) return;
        var hook = new Hook(list);
        list.SetValue(HookProperty, hook);
        list.Loaded += (_, _) => { hook.Attach(); hook.ScrollToEnd(); };
        list.Unloaded += (_, _) => hook.Detach();
    }

    sealed class Hook(ListBox list)
    {
        INotifyCollectionChanged? _source;

        public void Attach()
        {
            Detach();
            _source = list.ItemsSource as INotifyCollectionChanged;
            if (_source is not null) _source.CollectionChanged += OnChanged;
        }

        public void Detach()
        {
            if (_source is not null) _source.CollectionChanged -= OnChanged;
            _source = null;
        }

        void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && IsNearBottom()) ScrollToEnd();
        }

        bool IsNearBottom()
        {
            var sv = Find(list);
            return sv is null || sv.VerticalOffset >= sv.ScrollableHeight - 2;
        }

        public void ScrollToEnd()
        {
            if (list.Items.Count > 0) list.ScrollIntoView(list.Items[list.Items.Count - 1]);
        }

        static ScrollViewer? Find(DependencyObject d)
        {
            if (d is ScrollViewer sv) return sv;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (Find(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
            return null;
        }
    }
}
