using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A control made of parts (pieces of XAML set as properties). Each part is a logical child, so
/// resources, DataContext and named lookups reach it as if it were written inside the control.
/// </summary>
public abstract class PartsControl : Control
{
    readonly List<DependencyProperty> _parts = new();

    protected static DependencyProperty Part<T>(string name) where T : PartsControl => DependencyProperty.Register(name, typeof(object), typeof(T),
        new PropertyMetadata(null, (o, e) =>
        {
            var c = (PartsControl)o;
            if (e.OldValue is not null) { c.RemoveLogicalChild(e.OldValue); c._parts.Remove(e.Property); }
            if (e.NewValue is not null) { c.AddLogicalChild(e.NewValue); if (!c._parts.Contains(e.Property)) c._parts.Add(e.Property); }
        }));

    protected override IEnumerator LogicalChildren
    {
        get
        {
            foreach (var p in _parts.ToArray())
                if (GetValue(p) is { } part) yield return part;
        }
    }
}

/// <summary>
/// The layout every in-app builder shares, taken from the Canvas editor: a header on top, a narrow
/// tool strip down the left, a side panel (layers, parts, what it shows), the stage in the middle,
/// the inspector on the right, and the Test bar and timeline across the bottom. A builder fills the
/// parts it has; a part left empty takes no room. The look lives in one style (BuilderShell in
/// Pages.xaml), so changing it changes every builder.
/// </summary>
public sealed class BuilderShell : PartsControl
{
    public static readonly DependencyProperty HeaderProperty = Part<BuilderShell>(nameof(Header));
    public static readonly DependencyProperty ToolsProperty = Part<BuilderShell>(nameof(Tools));
    public static readonly DependencyProperty SideProperty = Part<BuilderShell>(nameof(Side));
    public static readonly DependencyProperty StageProperty = Part<BuilderShell>(nameof(Stage));
    public static readonly DependencyProperty InspectorProperty = Part<BuilderShell>(nameof(Inspector));
    public static readonly DependencyProperty BottomProperty = Part<BuilderShell>(nameof(Bottom));
    public static readonly DependencyProperty CoverProperty = Part<BuilderShell>(nameof(Cover));

    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    /// <summary>The narrow strip on the far left: tools you pick, one at a time.</summary>
    public object? Tools { get => GetValue(ToolsProperty); set => SetValue(ToolsProperty, value); }
    /// <summary>The left panel: layers, parts, or what it shows.</summary>
    public object? Side { get => GetValue(SideProperty); set => SetValue(SideProperty, value); }
    public object? Stage { get => GetValue(StageProperty); set => SetValue(StageProperty, value); }
    /// <summary>The right panel: settings for what is picked.</summary>
    public object? Inspector { get => GetValue(InspectorProperty); set => SetValue(InspectorProperty, value); }
    /// <summary>Across the bottom, under the side panel, stage and inspector: the Test bar, then the timeline.</summary>
    public object? Bottom { get => GetValue(BottomProperty); set => SetValue(BottomProperty, value); }
    /// <summary>Drawn over the whole body, under the header: a picker that covers the builder.</summary>
    public object? Cover { get => GetValue(CoverProperty); set => SetValue(CoverProperty, value); }
}

/// <summary>
/// A builder's header, the same in every builder: Back, an optional icon tile, the name (large, click
/// to rename), what sits beside it (help, pickers), a short note (where it is used), and the actions
/// on the right (Add to OBS, Copy browser source).
/// </summary>
public sealed class BuilderHeader : PartsControl
{
    public static readonly DependencyProperty BackProperty = DependencyProperty.Register(nameof(Back), typeof(ICommand), typeof(BuilderHeader));
    public static readonly DependencyProperty BackTipProperty = DependencyProperty.Register(nameof(BackTip), typeof(string), typeof(BuilderHeader), new PropertyMetadata("Back"));
    public static readonly DependencyProperty NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(BuilderHeader));
    public static readonly DependencyProperty LeadProperty = Part<BuilderHeader>(nameof(Lead));
    public static readonly DependencyProperty NameBoxProperty = Part<BuilderHeader>(nameof(NameBox));
    public static readonly DependencyProperty ExtrasProperty = Part<BuilderHeader>(nameof(Extras));
    public static readonly DependencyProperty ActionsProperty = Part<BuilderHeader>(nameof(Actions));

    public ICommand? Back { get => (ICommand?)GetValue(BackProperty); set => SetValue(BackProperty, value); }
    public string? BackTip { get => (string?)GetValue(BackTipProperty); set => SetValue(BackTipProperty, value); }
    /// <summary>A short muted line after the name: where it is used.</summary>
    public string? Note { get => (string?)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    /// <summary>Before the name: a widget's icon tile.</summary>
    public object? Lead { get => GetValue(LeadProperty); set => SetValue(LeadProperty, value); }
    /// <summary>The name. A TextBox with the BuilderName style.</summary>
    public object? NameBox { get => GetValue(NameBoxProperty); set => SetValue(NameBoxProperty, value); }
    /// <summary>After the name: the help button, pickers.</summary>
    public object? Extras { get => GetValue(ExtrasProperty); set => SetValue(ExtrasProperty, value); }
    /// <summary>On the right: the buttons, the primary one last.</summary>
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
}
