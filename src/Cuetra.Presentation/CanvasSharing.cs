using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Sharing on the Canvas page: Share... on a canvas or widget card saves it as one .cuetra-canvas file, and
/// Import (or dropping the file on the page) shows what is in a file, warns about code, and brings it in as a copy.
/// </summary>
public sealed partial class CanvasesPage
{
    RelayCommand? _import;
    public RelayCommand ImportCanvas => _import ??= new(() =>
    {
        if (_ui.PickOpenFile("Import a canvas or widget", CanvasShare.Filter + "|Everything|*.*") is { } file) ImportFile(file);
    });

    /// <summary>Saves a canvas or widget as one file, where the streamer picks.</summary>
    internal void Share(CanvasStore store, CanvasFile c)
    {
        var isWidget = ReferenceEquals(store, _widgetStore);
        if (_ui.PickSaveFile($"Share {c.Name}", CanvasShare.Filter, CanvasShare.FileNameFor(c.Name)) is not { } path) return;
        try
        {
            var done = CanvasShare.Export(_canvasStore, _widgetStore, c.Id, isWidget, path);
            var code = done.CodeLayers == 0 ? "" : done.CodeLayers == 1 ? " It has 1 code layer, so tell who you send it to." : $" It has {done.CodeLayers} code layers, so tell who you send it to.";
            Message = $"Saved {Path.GetFileName(path)}: {done.Summary}.{code}";
            _s.Host.Activity.Info(CanvasStore.Category, $"Shared the {store.Noun} {c.Name} as {Path.GetFileName(path)} ({done.Summary}).");
        }
        catch (CanvasShareException e) { Message = e.Message; }
    }

    /// <summary>Shows what is in a canvas file and, if the streamer says so, imports it as a copy.</summary>
    public void ImportFile(string path)
    {
        CanvasShareContents what;
        try { what = CanvasShare.Read(path); }
        catch (CanvasShareException e) { Message = e.Message; return; }
        var ask = new CanvasImportDialog(what);
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        try
        {
            var made = CanvasShare.Import(_canvasStore, _widgetStore, path);
            var widgets = what.Widgets.Count == 0 ? "" : what.Widgets.Count == 1 ? ", with 1 new widget" : $", with {what.Widgets.Count} new widgets";
            _s.Host.Activity.Info(CanvasStore.Category, $"Imported {Path.GetFileName(path)} as the {(what.IsWidget ? "widget" : "canvas")} {made.Name}{widgets}.");
            if (_canvas is not null) Back.Execute(null);
            RefreshList();
            if (what.IsWidget) ShowWidgets = true; else ShowCanvases = true;
            Message = $"Imported {made.Name} as a copy{widgets}.";
        }
        catch (CanvasShareException e) { Message = e.Message; }
    }
}

/// <summary>Import a canvas file? What is in it, a warning when it has code, and what is never in it.</summary>
public sealed class CanvasImportDialog(CanvasShareContents what) : DialogViewModel
{
    public override string Title => $"Import {What.Name}?";
    public override string OkText => "Import as a copy";
    public CanvasShareContents What { get; } = what;
    public string Summary => (What.IsWidget ? "Widget · " : "") + What.Summary;
    public string? CodeWarning => What.CodeLayers switch
    {
        0 => null,
        1 => "It has 1 code layer. Code runs in OBS like a web page. Only import it if you trust who sent it.",
        var n => $"It has {n} code layers. Code runs in OBS like a web page. Only import it if you trust who sent it.",
    };
    public string Note => "It comes in as a copy with its own name and never replaces anything. Steps, recipes, variables and keys are never in the file.";
    protected override bool TryAccept() => true;
}
