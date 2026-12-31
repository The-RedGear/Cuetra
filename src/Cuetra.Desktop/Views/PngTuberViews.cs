using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cuetra.Core.PngTuber;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The PNG Tuber page's mouse and drop handling, passed straight to <see cref="PngTuberPage"/>:
/// Meter (drag to set Talk at), Stage (pick, drag, size and turn, wheel to resize, arrow keys to nudge),
/// DropAs (drop a picture file or one of the part's pictures on a slot), PartRow (drag rows in the parts
/// list), DropParts (drop picture files on the list for new parts) and LibraryPicture (drag a part's picture).
/// </summary>
public static class PngTuberViews
{
    const string PartFormat = "Cuetra.PngPart", PictureFormat = "Cuetra.PngPicture";

    public static readonly DependencyProperty PartRowProperty = DependencyProperty.RegisterAttached(
        "PartRow", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnPartRow));
    public static bool GetPartRow(DependencyObject d) => (bool)d.GetValue(PartRowProperty);
    public static void SetPartRow(DependencyObject d, bool value) => d.SetValue(PartRowProperty, value);

    public static readonly DependencyProperty DropPartsProperty = DependencyProperty.RegisterAttached(
        "DropParts", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnDropParts));
    public static bool GetDropParts(DependencyObject d) => (bool)d.GetValue(DropPartsProperty);
    public static void SetDropParts(DependencyObject d, bool value) => d.SetValue(DropPartsProperty, value);

    public static readonly DependencyProperty LibraryPictureProperty = DependencyProperty.RegisterAttached(
        "LibraryPicture", typeof(string), typeof(PngTuberViews), new PropertyMetadata(null, OnLibraryPicture));
    public static string? GetLibraryPicture(DependencyObject d) => (string?)d.GetValue(LibraryPictureProperty);
    public static void SetLibraryPicture(DependencyObject d, string? value) => d.SetValue(LibraryPictureProperty, value);

    static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached(
        "Press", typeof(Point?), typeof(PngTuberViews), new PropertyMetadata(null));

    /// <summary>The name box of a part being renamed: takes the focus with the name selected, Enter keeps it, Esc puts the old one back.</summary>
    public static readonly DependencyProperty RenameBoxProperty = DependencyProperty.RegisterAttached(
        "RenameBox", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnRenameBox));
    public static bool GetRenameBox(DependencyObject d) => (bool)d.GetValue(RenameBoxProperty);
    public static void SetRenameBox(DependencyObject d, bool value) => d.SetValue(RenameBoxProperty, value);

    static void OnRenameBox(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;
        var done = false;
        void Finish(string? name)
        {
            if (done || box.DataContext is not PngPartRow row) return;
            done = true;
            row.FinishRename(name);
        }
        box.Loaded += (_, _) =>
        {
            if (box.DataContext is not PngPartRow { IsRenaming: true }) return;
            box.Dispatcher.BeginInvoke(() => { box.Focus(); Keyboard.Focus(box); box.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
        };
        box.KeyDown += (_, a) =>
        {
            if (a.Key == Key.Enter) { Finish(box.Text); a.Handled = true; }
            else if (a.Key == Key.Escape) { Finish(null); a.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => { if (box.IsVisible) Finish(box.Text); };
    }

    /// <summary>The page above an element whose DataContext is a row or a picture, not the page.</summary>
    static PngTuberPage? PageAbove(DependencyObject d)
    {
        for (var at = d; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement { DataContext: PngTuberPage page }) return page;
        return null;
    }

    static bool Dragged(UIElement u, MouseEventArgs a)
    {
        if (a.LeftButton != MouseButtonState.Pressed || u.GetValue(PressProperty) is not Point start) return false;
        var now = a.GetPosition(u);
        return Math.Abs(now.X - start.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(now.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    // ------------------------------------------------------------------ parts list

    static void OnPartRow(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.AllowDrop = true;
        f.PreviewMouseLeftButtonDown += (_, a) =>
        {
            f.SetValue(PressProperty, a.GetPosition(f));
            if (a.ClickCount == 2 && f.DataContext is PngPartRow { IsRenaming: false } row && a.OriginalSource is not TextBox)
            {
                f.SetValue(PressProperty, null);
                row.Rename.Execute(null);
                a.Handled = true;
            }
        };
        f.PreviewMouseLeftButtonUp += (_, _) => f.SetValue(PressProperty, null);
        f.PreviewMouseMove += (_, a) =>
        {
            if (!Dragged(f, a) || f.DataContext is not PngPartRow row) return;
            f.SetValue(PressProperty, null);
            // The row's button holds the mouse from the press: let go of it, or the drag fights it and a click follows the drop.
            Mouse.Captured?.ReleaseMouseCapture();
            DragDrop.DoDragDrop(f, new DataObject(PartFormat, row), DragDropEffects.Move);
            ShowLanding(null, null);
        };
        f.DragOver += (_, a) =>
        {
            if (a.Data.GetData(PartFormat) is PngPartRow moved && f.DataContext is PngPartRow target)
            {
                var where = Where(f, a, target);
                var can = moved != target && !PngAvatar.Within(target.Part, moved.Part);
                a.Effects = can ? DragDropEffects.Move : DragDropEffects.None;
                ShowLanding(can ? f : null, where);
            }
            else a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            a.Handled = true;
        };
        f.DragLeave += (_, _) => ShowLanding(null, null);
        f.Drop += (_, a) =>
        {
            ShowLanding(null, null);
            if (a.Data.GetData(PartFormat) is not PngPartRow moved) return;   // picture files go on to the list: new parts
            a.Handled = true;
            if (f.DataContext is not PngPartRow target || PageAbove(f) is not { } page || moved == target || PngAvatar.Within(target.Part, moved.Part)) return;
            page.DropPart(moved, target, Where(f, a, target));
        };
    }

    static string Where(FrameworkElement f, DragEventArgs a, PngPartRow target) =>
        PngTuberPage.DropWhere(target, a.GetPosition(f).Y / Math.Max(1, f.ActualHeight));

    // The line (or box, for into a group) that shows where a dragged part will land. One at a time.
    static LandingAdorner? _landing;

    static void ShowLanding(FrameworkElement? row, string? where)
    {
        if (_landing is not null && (row is null || _landing.AdornedElement != row))
        {
            AdornerLayer.GetAdornerLayer(_landing.AdornedElement)?.Remove(_landing);
            _landing = null;
        }
        if (row is null || where is null) return;
        if (_landing is null)
        {
            if (AdornerLayer.GetAdornerLayer(row) is not { } layer) return;
            var indent = row.DataContext is PngPartRow r ? r.Indent : 0;
            _landing = new LandingAdorner(row, indent);
            layer.Add(_landing);
        }
        _landing.Where = where;
    }

    sealed class LandingAdorner(UIElement row, double indent) : Adorner(row)
    {
        string _where = "";
        public string Where { get => _where; set { if (_where == value) return; _where = value; InvalidateVisual(); } }

        protected override void OnRender(DrawingContext dc)
        {
            IsHitTestVisible = false;
            var brush = Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.OrangeRed;
            var size = AdornedElement.RenderSize;
            var pen = new Pen(brush, 2);
            if (_where == "into")
            {
                dc.DrawRoundedRectangle(null, pen, new Rect(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2)), 6, 6);
                return;
            }
            // Between rows, at the row's own indent, so it shows which level it lands on.
            var y = _where == "above" ? 0 : size.Height + 1;
            var x = 6 + indent;
            dc.DrawEllipse(brush, null, new Point(x, y), 3.5, 3.5);
            dc.DrawLine(pen, new Point(x + 2, y), new Point(size.Width - 4, y));
        }
    }

    static void OnDropParts(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement u || e.NewValue is not true) return;
        u.AllowDrop = true;
        u.DragOver += (_, a) =>
        {
            if (a.Handled) return;
            // A part dragged under the last row goes to the very bottom, out of any group. Not in the gaps between rows.
            a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy
                : a.Data.GetDataPresent(PartFormat) && UnderTheRows(u, a) ? DragDropEffects.Move : DragDropEffects.None;
            ShowLanding(null, null);
            a.Handled = true;
        };
        u.Drop += (s, a) =>
        {
            if (a.Handled) return;
            if (a.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) PageAbove(u)?.AddPartsFrom(files);
            else if (a.Data.GetData(PartFormat) is PngPartRow moved && UnderTheRows(u, a)) PageAbove(u)?.DropPartAtBottom(moved);
            a.Handled = true;
        };
    }

    static bool UnderTheRows(UIElement list, DragEventArgs a) =>
        list is ScrollViewer { Content: FrameworkElement rows } && a.GetPosition(rows).Y > rows.ActualHeight - 6;

    static void OnLibraryPicture(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.OldValue is not null) return;
        f.PreviewMouseLeftButtonDown += (_, a) => f.SetValue(PressProperty, a.GetPosition(f));
        f.PreviewMouseLeftButtonUp += (_, _) => f.SetValue(PressProperty, null);
        f.MouseMove += (_, a) =>
        {
            if (!Dragged(f, a) || GetLibraryPicture(f) is not { } file) return;
            f.SetValue(PressProperty, null);
            DragDrop.DoDragDrop(f, new DataObject(PictureFormat, file), DragDropEffects.Copy);
        };
    }
    public static readonly DependencyProperty MeterProperty = DependencyProperty.RegisterAttached(
        "Meter", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnMeter));
    public static bool GetMeter(DependencyObject d) => (bool)d.GetValue(MeterProperty);
    public static void SetMeter(DependencyObject d, bool value) => d.SetValue(MeterProperty, value);

    public static readonly DependencyProperty StageProperty = DependencyProperty.RegisterAttached(
        "Stage", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnStage));
    public static bool GetStage(DependencyObject d) => (bool)d.GetValue(StageProperty);

    /// <summary>On the page's root: its keys (undo, flip, turn, snap...) go to the page, never while you type in a box.</summary>
    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached(
        "Keys", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnKeys));
    public static bool GetKeys(DependencyObject d) => (bool)d.GetValue(KeysProperty);
    public static void SetKeys(DependencyObject d, bool value) => d.SetValue(KeysProperty, value);

    static void OnKeys(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.KeyDown += (s, a) =>
        {
            if (a.Handled || PageOf(f) is not { } page) return;
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused is not null && EditKeysHost.IsTyping(focused)) return;
            var key = a.Key == Key.System ? a.SystemKey : a.Key;
            var mods = Keyboard.Modifiers;
            var onStage = focused is not null && GetStage(focused);
            if (page.Key(key.ToString(), mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt), onStage))
                a.Handled = true;
        };
    }
    public static void SetStage(DependencyObject d, bool value) => d.SetValue(StageProperty, value);

    /// <summary>
    /// On a ScrollViewer of same-width tiles: it shows only whole tiles (so no name is cut in half), the
    /// mouse wheel moves it a tile at a time, and the buttons beside it tagged "back" and "more" show only
    /// when tiles are hidden that way. The value is one tile's width with its gap.
    /// </summary>
    public static readonly DependencyProperty TileRowProperty = DependencyProperty.RegisterAttached(
        "TileRow", typeof(double), typeof(PngTuberViews), new PropertyMetadata(0.0, OnTileRow));
    public static double GetTileRow(DependencyObject d) => (double)d.GetValue(TileRowProperty);
    public static void SetTileRow(DependencyObject d, double value) => d.SetValue(TileRowProperty, value);

    static void OnTileRow(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.ScrollViewer sv || e.NewValue is not double tile || tile <= 0) return;
        sv.HorizontalAlignment = HorizontalAlignment.Left;
        System.Windows.Controls.Primitives.ButtonBase? back = null, more = null;
        void Find()
        {
            if (back is not null || sv.Parent is not System.Windows.Controls.Panel row) return;
            foreach (var b in row.Children.OfType<FrameworkElement>().SelectMany(c => c is System.Windows.Controls.Panel p ? p.Children.OfType<FrameworkElement>() : [c]))
            {
                if (b is not System.Windows.Controls.Primitives.ButtonBase button) continue;
                if (Equals(button.Tag, "back")) { back = button; button.Click += (_, _) => Move(-1); }
                if (Equals(button.Tag, "more")) { more = button; button.Click += (_, _) => Move(1); }
            }
        }
        void Move(int tiles) => sv.ScrollToHorizontalOffset(Math.Round((sv.HorizontalOffset + tiles * tile) / tile) * tile);
        void Fit()
        {
            Find();
            if (sv.Parent is not FrameworkElement row || row.ActualWidth <= 0) return;
            // Room beside the rest of the row. The arrows take room only when some tiles do not fit.
            var others = 0.0;
            if (row is System.Windows.Controls.Panel panel)
                foreach (var c in panel.Children.OfType<FrameworkElement>().Where(c => c != sv && c != more?.Parent && c.Visibility == Visibility.Visible))
                    others += c.ActualWidth + c.Margin.Left + c.Margin.Right;
            var room = row.ActualWidth - others;
            var all = (sv.Content as FrameworkElement)?.DesiredSize.Width ?? 0;
            if (all > room + 0.5) room -= 62;
            sv.MaxWidth = Math.Max(tile, Math.Floor(room / tile) * tile);
        }
        void Arrows()
        {
            Find();
            var hidden = sv.ScrollableWidth > 0.5;
            if (back is not null) { back.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed; back.IsEnabled = sv.HorizontalOffset > 0.5; }
            if (more is not null) { more.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed; more.IsEnabled = sv.HorizontalOffset < sv.ScrollableWidth - 0.5; }
        }
        sv.Loaded += (_, _) => { if (sv.Parent is FrameworkElement row) row.SizeChanged += (_, _) => Fit(); Fit(); Arrows(); };
        sv.ScrollChanged += (_, c) => { if (c.ExtentWidthChange != 0) Fit(); Arrows(); };   // a tile added or removed
        sv.PreviewMouseWheel += (_, w) =>
        {
            if (sv.ScrollableWidth <= 0) return;   // nothing hidden: the page scrolls as usual
            Move(w.Delta > 0 ? -1 : 1);
            w.Handled = true;
        };
    }

    public static readonly DependencyProperty DropAsProperty = DependencyProperty.RegisterAttached(
        "DropAs", typeof(string), typeof(PngTuberViews), new PropertyMetadata(null, OnDropAs));
    public static string? GetDropAs(DependencyObject d) => (string?)d.GetValue(DropAsProperty);
    public static void SetDropAs(DependencyObject d, string? value) => d.SetValue(DropAsProperty, value);

    static readonly DependencyProperty LastProperty = DependencyProperty.RegisterAttached(
        "Last", typeof(Point?), typeof(PngTuberViews), new PropertyMetadata(null));

    static PngTuberPage? PageOf(object sender) => (sender as FrameworkElement)?.DataContext as PngTuberPage;

    // ------------------------------------------------------------------ meter

    static void OnMeter(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.MouseLeftButtonDown += (s, a) => { f.CaptureMouse(); SetLine(f, a); a.Handled = true; };
        f.MouseMove += (s, a) => { if (f.IsMouseCaptured) SetLine(f, a); };
        f.MouseLeftButtonUp += (s, a) => f.ReleaseMouseCapture();
        f.Cursor = Cursors.SizeNS;
    }

    static void SetLine(FrameworkElement f, MouseEventArgs a)
    {
        if (f.ActualHeight <= 0) return;
        PageOf(f)?.SetTalkAtFraction(1 - a.GetPosition(f).Y / f.ActualHeight);
    }

    // ------------------------------------------------------------------ stage

    static void OnStage(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.Focusable = true;
        f.MouseLeftButtonDown += (s, a) =>
        {
            f.Focus();
            var at = a.GetPosition(f);
            if (PageOf(f)?.StagePress(at.X, at.Y, Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) == true)
            {
                f.CaptureMouse();
                f.SetValue(LastProperty, at);
            }
            a.Handled = true;
        };
        f.MouseMove += (s, a) =>
        {
            if (!f.IsMouseCaptured || f.GetValue(LastProperty) is not Point) return;
            var now = a.GetPosition(f);
            PageOf(f)?.StageDrag(now.X, now.Y);
            f.SetValue(LastProperty, now);
        };
        // Canvas pixels per screen pixel, so handles stay the same size however big the stage is.
        void Zoom()
        {
            if (PageOf(f) is not { } page || f.ActualWidth <= 0 || PresentationSource.FromVisual(f) is null) return;
            var a0 = f.PointToScreen(new Point(0, 0));
            var a1 = f.PointToScreen(new Point(100, 0));
            var dpi = VisualTreeHelper.GetDpi(f).DpiScaleX;
            var screen = (a1.X - a0.X) / dpi;
            if (screen > 0.01) page.StageZoom = 100 / screen;
        }
        f.LayoutUpdated += (_, _) => Zoom();
        f.MouseLeftButtonUp += (s, a) =>
        {
            f.ReleaseMouseCapture();
            f.SetValue(LastProperty, null);
            PageOf(f)?.EndMove();
        };
        f.MouseWheel += (s, a) =>
        {
            PageOf(f)?.ResizePart(a.Delta > 0 ? 1.05 : 1 / 1.05);
            a.Handled = true;
        };
        // The arrow keys reach the page through its Keys handler, which knows the stage has focus.
    }

    // ------------------------------------------------------------------ drop

    static void OnDropAs(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement u || e.OldValue is not null) return;
        u.AllowDrop = true;
        u.DragOver += (s, a) =>
        {
            a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) || a.Data.GetDataPresent(PictureFormat) ? DragDropEffects.Copy : DragDropEffects.None;
            a.Handled = true;
        };
        u.Drop += (s, a) =>
        {
            if (GetDropAs(u) is not { } when) return;
            if (a.Data.GetData(PictureFormat) is string kept) PageAbove(u)?.UseLibraryPicture(kept, when);
            else if (a.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) PageAbove(u)?.AddPicture(when, files[0]);
            a.Handled = true;
        };
    }
}

/// <summary>
/// A picture file for an Image, read whole so the file is not kept open: the PNG Tuber page replaces
/// its pictures in place, and OBS reads them too. Shows a GIF's first frame.
/// </summary>
public sealed class FilePictureConverter : IValueConverter
{
    // Decoded pictures by path, kept while the file is unchanged. The stage asks again on every mouth flap
    // and blink, and decoding a big PNG each time made the page lag.
    static readonly Dictionary<string, (DateTime Written, long Length, BitmapImage Image)> Cache = new(StringComparer.OrdinalIgnoreCase);
    const int MostCached = 96;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (Cache.TryGetValue(path, out var kept) && kept.Written == info.LastWriteTimeUtc && kept.Length == info.Length) return kept.Image;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            image.EndInit();
            image.Freeze();
            if (Cache.Count >= MostCached) Cache.Clear();
            Cache[path] = (info.LastWriteTimeUtc, info.Length, image);
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException)
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A 0 to 1 fraction as a star row height; ConverterParameter "rest" gives 1 minus it.</summary>
public sealed class StarsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var f = value is double d ? Math.Clamp(d, 0, 1) : 0;
        if (parameter as string == "rest") f = 1 - f;
        return new GridLength(Math.Max(f, 0.0001), GridUnitType.Star);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A PNG Tuber place from the page as a WPF transform, for a part's picture on the stage.</summary>
/// <summary>A blur of that many pixels, or none at 0, so the stage pays for a blur only while Try it blurs.</summary>
public sealed class BlurOfConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double r && r > 0.05 ? new System.Windows.Media.Effects.BlurEffect { Radius = r } : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class AffineConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Affine m ? new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, m.X, m.Y)) : Transform.Identity;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Path data text, like "M0,0 L10,0 Z", as a shape. Empty text draws nothing.</summary>
public sealed class PathDataConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string { Length: > 0 } text) return null;
        try { return Geometry.Parse(text); }
        catch (FormatException) { return null; }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// A spot on the moves timeline from a fraction of the move: fraction times (width minus the names
/// column) plus a shift. The parameter is "names|shift", like "110|-6".
/// </summary>
public sealed class TimelineLeftConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double f || values[1] is not double w) return 0.0;
        var bits = (parameter as string ?? "0|0").Split('|');
        var names = double.Parse(bits[0], CultureInfo.InvariantCulture);
        var shift = bits.Length > 1 ? double.Parse(bits[1], CultureInfo.InvariantCulture) : 0;
        return Math.Max(0, w - names) * f + shift;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The moves timeline: a click or drag right of the names column moves the playhead.</summary>
public sealed class PngTimeline : System.Windows.Controls.Grid
{
    public const double NamesWidth = 110;

    public PngTimeline()
    {
        Background = Brushes.Transparent;
        MouseLeftButtonDown += (_, a) =>
        {
            if (a.GetPosition(this).X < NamesWidth) return;
            CaptureMouse();
            Seek(a);
            a.Handled = true;
        };
        MouseMove += (_, a) => { if (IsMouseCaptured) Seek(a); };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
    }

    void Seek(MouseEventArgs a)
    {
        var w = ActualWidth - NamesWidth;
        if (w <= 0 || DataContext is not PngTuberPage page) return;
        page.SetPlayhead((a.GetPosition(this).X - NamesWidth) / w);
    }
}
