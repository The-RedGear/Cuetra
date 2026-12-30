using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The PNG Tuber page's mouse and drop handling, passed straight to <see cref="PngTuberPage"/>:
/// Meter (drag to set Talk at), Stage (drag to move, wheel to resize, arrow keys to nudge) and
/// DropAs (drop a picture file on a slot).
/// </summary>
public static class PngTuberViews
{
    public static readonly DependencyProperty MeterProperty = DependencyProperty.RegisterAttached(
        "Meter", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnMeter));
    public static bool GetMeter(DependencyObject d) => (bool)d.GetValue(MeterProperty);
    public static void SetMeter(DependencyObject d, bool value) => d.SetValue(MeterProperty, value);

    public static readonly DependencyProperty StageProperty = DependencyProperty.RegisterAttached(
        "Stage", typeof(bool), typeof(PngTuberViews), new PropertyMetadata(false, OnStage));
    public static bool GetStage(DependencyObject d) => (bool)d.GetValue(StageProperty);
    public static void SetStage(DependencyObject d, bool value) => d.SetValue(StageProperty, value);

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
            f.CaptureMouse();
            f.SetValue(LastProperty, a.GetPosition(f));
            a.Handled = true;
        };
        f.MouseMove += (s, a) =>
        {
            if (!f.IsMouseCaptured || f.GetValue(LastProperty) is not Point last) return;
            var now = a.GetPosition(f);
            PageOf(f)?.MovePart(now.X - last.X, now.Y - last.Y);
            f.SetValue(LastProperty, now);
        };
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
        f.KeyDown += (s, a) =>
        {
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            var (dx, dy) = a.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) };
            if (dx == 0 && dy == 0 || PageOf(f) is not { } page) return;
            page.MovePart(dx, dy);
            page.EndMove();
            a.Handled = true;
        };
    }

    // ------------------------------------------------------------------ drop

    static void OnDropAs(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement u || e.OldValue is not null) return;
        u.AllowDrop = true;
        u.DragOver += (s, a) =>
        {
            a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            a.Handled = true;
        };
        u.Drop += (s, a) =>
        {
            if (a.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && GetDropAs(u) is { } when)
                PageOf(s)?.AddPicture(when, files[0]);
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
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            image.EndInit();
            image.Freeze();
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
