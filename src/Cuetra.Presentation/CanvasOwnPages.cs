using System.Collections.ObjectModel;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Your own pages on the Canvas page: the HTML overlay pages that were on Overlays > Canvas (Your own pages). The canvas builder
/// is where overlays are made, so opening one puts it on a canvas of its own as a full-size project folder layer,
/// where layers, moves, widgets and Add to OBS work as for any canvas. The old workspace view, with its test
/// buttons and console, still opens from the card for pages that need it.
/// </summary>
public sealed partial class CanvasesPage
{
    OverlaysWorkspace? _workspace;
    bool _workspaceOpen;

    /// <summary>The pages that were on Workspace. Set by the shell.</summary>
    public OverlaysWorkspace? Workspace
    {
        get => _workspace;
        set
        {
            _workspace = value;
            if (value is not null) value.Library.Changed += () => _ui.Post(RefreshOwnPages);
            RefreshOwnPages();
        }
    }

    public ObservableCollection<OwnPageCard> OwnPages { get; } = new();
    public bool HasOwnPages => OwnPages.Count > 0;

    /// <summary>The workspace view (test buttons and console for one of your pages) is open on this page.</summary>
    public bool IsWorkspaceOpen => _workspaceOpen;

    void RefreshOwnPages()
    {
        OwnPages.Clear();
        if (_workspace is { } w)
            foreach (var e in w.Library.All)
            {
                var full = w.Library.FullPathOf(e);
                OwnPages.Add(new OwnPageCard(this, new OverlayRow(e, full, w.Library.IsServed(e), File.Exists(full))));
            }
        Raise(nameof(HasOwnPages));
    }

    /// <summary>The canvas a page is on: one with a project folder layer showing that file.</summary>
    CanvasFile? CanvasOf(string fullPath) => _canvasStore.All.FirstOrDefault(c => c.Layers.Any(l =>
        l.Kind == CanvasKinds.Folder && l.Folder is { } f && string.Equals(Path.GetFullPath(Path.Combine(f, l.Start)), Path.GetFullPath(fullPath), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Opens one of your pages in the canvas builder: on the canvas it is on, or a new one it fills.</summary>
    internal void OpenOwnPage(OverlayRow row)
    {
        if (!row.Exists) { Message = $"{row.Name}: {row.FullPath} is not there any more."; return; }
        if (CanvasOf(row.FullPath) is { } on) { Widen(on, row); Open(on.Id); return; }
        Try(() =>
        {
            var names = _canvasStore.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = row.Name;
            for (var n = 2; names.Contains(name); n++) name = $"{row.Name} {n}";
            var c = _canvasStore.New(name, Math.Clamp(row.Entry.Width, CanvasStore.SmallestSide, CanvasStore.BiggestSide), Math.Clamp(row.Entry.Height, CanvasStore.SmallestSide, CanvasStore.BiggestSide));
            var (folder, start) = _workspace is { } w ? w.Library.ProjectFolder(row.Entry)
                : (Path.GetDirectoryName(row.FullPath), Path.GetFileName(row.FullPath));
            c.Layers.Add(new CanvasLayer
            {
                Kind = CanvasKinds.Folder, Name = row.Name, X = 0, Y = 0, W = c.Width, H = c.Height,
                Folder = folder, Start = start,
            });
            if (_canvasStore.Save(c) is { } problem) { Message = problem; return; }
            Open(c.Id);
            Message = $"{row.Name} is on its own canvas now, filling it. Add layers around it, and use this canvas's link in OBS.";
        });
    }

    /// <summary>
    /// A canvas made before pages got their top folder serves only the page's own folder, so files it shares
    /// with the pages beside it do not load. Moves its layer up to the page's project folder.
    /// </summary>
    void Widen(CanvasFile canvas, OverlayRow row)
    {
        if (_workspace is not { } w) return;
        var (folder, start) = w.Library.ProjectFolder(row.Entry);
        var changed = false;
        foreach (var l in canvas.Layers.Where(l => l.Kind == CanvasKinds.Folder && l.Folder is { Length: > 0 }))
        {
            if (!string.Equals(Path.GetFullPath(Path.Combine(l.Folder!, l.Start)), Path.GetFullPath(row.FullPath), StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(Path.GetFullPath(l.Folder!), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) continue;
            l.Folder = folder;
            l.Start = start;
            changed = true;
        }
        if (changed && _canvasStore.Save(canvas) is { } problem) Message = problem;
    }

    /// <summary>
    /// Makes a Your page widget from one of your pages: its project folder is served, so pages that share files one
    /// folder up still load. A widget has its own size and link, can be copied for a second size, goes on any
    /// canvas beside other widgets, and has an On switch. A page that already has one opens the Widgets tab on it.
    /// </summary>
    internal CanvasFile? MakeWidgetFrom(OverlayRow row)
    {
        if (!row.Exists) { Message = $"{row.Name}: {row.FullPath} is not there any more."; return null; }
        var (folder, start) = _workspace is { } w ? w.Library.ProjectFolder(row.Entry)
            : (Path.GetDirectoryName(row.FullPath) ?? "", Path.GetFileName(row.FullPath));
        start = start.Replace('\\', '/');
        ShowWidgets = true;
        var had = _widgetStore.All.Where(x => x.Type == WidgetTypes.Files && x.Start == start && x.Folder is { } f
            && string.Equals(Path.GetFullPath(f), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)).ToList();
        if (had.Count > 0)
        {
            Message = $"{row.Name} is a widget already: {string.Join(", ", had.Select(x => x.Name))}. Use Copy on its card for another size.";
            return had[0];
        }
        CanvasFile? made = null;
        Try(() =>
        {
            var c = _widgetStore.New(NextWidgetName(row.Name), Math.Clamp(row.Entry.Width, CanvasStore.SmallestSide, CanvasStore.BiggestSide),
                Math.Clamp(row.Entry.Height, CanvasStore.SmallestSide, CanvasStore.BiggestSide));
            (c.Type, c.Folder, c.Start) = (WidgetTypes.Files, folder, start);
            if (_widgetStore.Save(c) is { } problem) { Message = problem; return; }
            made = c;
        });
        if (made is null) return null;
        RefreshWidgets();
        Message = $"Made the widget {made.Name}, {made.Width} x {made.Height}. Change its size on its card, Copy it for another size, and put it on a canvas with Add > Widget.";
        return made;
    }

    /// <summary>Opens the old workspace view for a page: its test buttons and console.</summary>
    internal void OpenTestAndConsole(OverlayRow? row)
    {
        if (_workspace is null) return;
        if (_canvas is not null) Close();
        if (row is not null) _workspace.Open.Execute(_workspace.Items.FirstOrDefault(r => r.Id == row.Id) ?? row);
        _workspaceOpen = true;
        _workspace.OnShown();
        RaiseAll();
        Raise(nameof(IsWorkspaceOpen));
    }

    void CloseWorkspace()
    {
        _workspaceOpen = false;
        _workspace?.OnHidden();
        RefreshOwnPages();
        RaiseAll();
        Raise(nameof(IsWorkspaceOpen));
    }
}

/// <summary>One of your own pages on the Canvas list.</summary>
public sealed class OwnPageCard
{
    public OwnPageCard(CanvasesPage page, OverlayRow row)
    {
        Row = row;
        Open = new RelayCommand(() => page.OpenOwnPage(row));
        Copy = new RelayCommand(() => page.Workspace?.CopyAddress.Execute(row));
        AddToObs = new RelayCommand(() => page.Workspace?.AddToObs.Execute(row));
        Test = new RelayCommand(() => page.OpenTestAndConsole(row));
        MakeWidget = new RelayCommand(() => page.MakeWidgetFrom(row));
    }

    public OverlayRow Row { get; }
    public string Name => Row.Name;
    public string Detail => Row.Detail;
    public RelayCommand Open { get; }
    public RelayCommand Copy { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand Test { get; }
    public RelayCommand MakeWidget { get; }
}
