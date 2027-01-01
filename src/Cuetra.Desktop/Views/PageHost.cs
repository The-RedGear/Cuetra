using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Shows the current page and keeps the last few pages you opened, built, so going back to one puts it on
/// screen again instead of building it from scratch. A page you leave is taken out of the window (its parts
/// get Unloaded and stop their work, as before) and comes back with its scroll place and open parts as you
/// left them. Only the last <see cref="Keep"/> pages are kept, so memory stays small.
/// </summary>
public sealed class PageHost : ContentControl
{
    /// <summary>How many built pages are kept, the one on screen included.</summary>
    public const int Keep = 12;

    readonly List<(object Page, ContentPresenter View)> _kept = new();
    Border? _slot;
    ContentPresenter? _shown;

    public PageHost()
    {
        Focusable = false;
        Template = new ControlTemplate(typeof(PageHost)) { VisualTree = new FrameworkElementFactory(typeof(Border), "Slot") };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _slot = GetTemplateChild("Slot") as Border;
        if (_slot is not null) _slot.Child = _shown;
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        if (newContent is null) { Show(null); return; }
        var before = _shown is null ? null : PageTransition.Before(this);
        var at = _kept.FindIndex(k => ReferenceEquals(k.Page, newContent));
        ContentPresenter view;
        if (at >= 0)
        {
            view = _kept[at].View;
            _kept.RemoveAt(at);
        }
        else view = new ContentPresenter { Content = newContent };
        _kept.Insert(0, (newContent, view));
        if (_kept.Count > Keep) _kept.RemoveRange(Keep, _kept.Count - Keep);
        Show(view);
        PageTransition.Play(this, view, before);
    }

    void Show(ContentPresenter? view)
    {
        _shown = view;
        if (_slot is not null) _slot.Child = view;
    }
}
