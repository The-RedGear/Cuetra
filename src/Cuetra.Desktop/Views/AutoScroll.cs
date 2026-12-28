using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: keeps a live list pinned to the newest item, unless the user has scrolled
/// away to read. Usage: views:AutoScroll.Enabled="True" on a ListBox. With NewestOnTop the newest
/// item is the first one and the list sticks to the top instead.
/// </summary>
public static class AutoScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(AutoScroll), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    /// <summary>True while the user has scrolled up to read. Bind it two-way: setting it to false from the
    /// view model jumps back to the newest line.</summary>
    public static readonly DependencyProperty AwayProperty = DependencyProperty.RegisterAttached(
        "Away", typeof(bool), typeof(AutoScroll), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnAwayChanged));

    public static bool GetAway(DependencyObject d) => (bool)d.GetValue(AwayProperty);
    public static void SetAway(DependencyObject d, bool value) => d.SetValue(AwayProperty, value);

    static void OnAwayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && d.GetValue(HookProperty) is Hook hook && !hook.Settling) hook.ScrollToEnd();
    }

    /// <summary>The newest item is at the top of the list (Newest at the top in Chat settings).</summary>
    public static readonly DependencyProperty NewestOnTopProperty = DependencyProperty.RegisterAttached(
        "NewestOnTop", typeof(bool), typeof(AutoScroll), new PropertyMetadata(false, (d, _) => (d.GetValue(HookProperty) as Hook)?.ScrollToEnd()));

    public static bool GetNewestOnTop(DependencyObject d) => (bool)d.GetValue(NewestOnTopProperty);
    public static void SetNewestOnTop(DependencyObject d, bool value) => d.SetValue(NewestOnTopProperty, value);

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
        ScrollViewer? _viewer;

        /// <summary>True while this hook itself writes Away, so it does not scroll in answer to itself.</summary>
        public bool Settling { get; private set; }

        public void Attach()
        {
            Detach();
            _source = list.ItemsSource as INotifyCollectionChanged;
            if (_source is not null) _source.CollectionChanged += OnChanged;
            _viewer = Find(list);
            if (_viewer is not null) _viewer.ScrollChanged += OnScrolled;
        }

        void OnScrolled(object sender, ScrollChangedEventArgs e)
        {
            // Only the reader's own scrolling counts; new lines growing the list do not.
            if (e.ExtentHeightChange != 0 && e.VerticalChange == 0) return;
            // A notice under the list opened or closed: stay on the newest line instead of covering it.
            if (e.ViewportHeightChange != 0 && !GetAway(list)) { ScrollToEnd(); return; }
            var away = !IsNearEnd();
            if (GetAway(list) == away) return;
            Settling = true;
            try { SetAway(list, away); } finally { Settling = false; }
        }

        public void Detach()
        {
            if (_source is not null) _source.CollectionChanged -= OnChanged;
            _source = null;
            if (_viewer is not null) _viewer.ScrollChanged -= OnScrolled;
            _viewer = null;
        }

        void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && GetNewestOnTop(list) && GetAway(list) && e.NewStartingIndex == 0 && _viewer is { CanContentScroll: true } sv)
            {
                // Reading further down: the new line pushes in above, so move with it and the text holds still.
                Settling = true;
                try { sv.ScrollToVerticalOffset(sv.VerticalOffset + (e.NewItems?.Count ?? 1)); } finally { Settling = false; }
            }
            else if (e.Action == NotifyCollectionChangedAction.Add && !GetAway(list) && IsNearEnd()) ScrollToEnd();
            else if (e.Action == NotifyCollectionChangedAction.Reset) ScrollToEnd();
        }

        bool IsNearEnd()
        {
            var sv = Find(list);
            if (sv is null) return true;
            return GetNewestOnTop(list) ? sv.VerticalOffset <= 1 : sv.VerticalOffset >= sv.ScrollableHeight - 2;
        }

        public void ScrollToEnd()
        {
            if (list.Items.Count == 0) return;
            if (GetNewestOnTop(list)) { list.ScrollIntoView(list.Items[0]); Find(list)?.ScrollToTop(); }
            else list.ScrollIntoView(list.Items[list.Items.Count - 1]);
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
