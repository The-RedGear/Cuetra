using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Folders and picking several layers on the Canvas editor. Ctrl or Shift and a click (on the stage or in the
/// list) adds a layer to the picked ones; dragging one of them moves them all, Delete takes them all away, and
/// Ctrl+G (or New folder) puts them in a folder. A folder hides, locks, fades and moves everything in it; on
/// the stage a click picks the folder, and a double-click picks the layer in it. Ctrl+Shift+G takes the layers
/// out of a folder again.
/// </summary>
public sealed partial class CanvasesPage
{
    /// <summary>Layers picked besides <see cref="Selected"/>.</summary>
    readonly HashSet<string> _more = new(StringComparer.Ordinal);
    /// <summary>Folders closed in the list.</summary>
    readonly HashSet<string> _folded = new(StringComparer.Ordinal);
    bool _keepMore;
    Dictionary<string, CanvasLayer>? _starts;

    /// <summary>Every picked layer, bottom first.</summary>
    internal IReadOnlyList<CanvasLayer> Picked =>
        _canvas?.Layers.Where(l => l.Id == _selectedId || _more.Contains(l.Id)).ToList() ?? [];

    public int PickedCount => Picked.Count;
    public bool IsGroup => Selected?.Kind == CanvasKinds.Group;
    public string? FolderText => Selected is { Kind: CanvasKinds.Group } g && _canvas is not null
        ? Plural(_canvas.Layers.Count(l => l.Group == g.Id), "layer") + " inside" : null;
    public string? PickedText => _more.Count > 0 ? $"{PickedCount} layers picked. Drag one to move them all, Ctrl+G puts them in a folder." : null;

    RelayCommand? _newFolder, _ungroup;
    public RelayCommand NewFolder => _newFolder ??= new(GroupPicked);
    public RelayCommand Ungroup => _ungroup ??= new(UngroupSelected);

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>Ctrl or Shift and a click: adds the layer to the picked ones, or takes it off.</summary>
    public void TogglePick(string id)
    {
        if (_canvas is null || LayerOf(id) is null) return;
        if (_selectedId is null) { Select(id); return; }
        if (id == _selectedId)
        {
            if (_more.Count == 0) return;
            var next = _more.First();
            _more.Remove(next);
            _keepMore = true;
            try { Select(next); } finally { _keepMore = false; }
        }
        else if (!_more.Remove(id)) _more.Add(id);
        AfterPicks();
    }

    void ClearMore()
    {
        if (_more.Count == 0) return;
        _more.Clear();
        AfterPicks();
    }

    void AfterPicks()
    {
        foreach (var r in Layers) r.IsPicked = _more.Contains(r.Id);
        Raise(nameof(PickedCount));
        Raise(nameof(PickedText));
        DrawSelection();
    }

    /// <summary>A layer can be clicked on the stage: shown, unlocked, not a folder itself, in no hidden or locked folder.</summary>
    bool Pickable(CanvasLayer l)
    {
        if (l.Hidden || l.Locked || l.Kind == CanvasKinds.Group) return false;
        return l.Group is null || LayerOf(l.Group) is not { } g || !g.Hidden && !g.Locked;
    }

    /// <summary>What a click on a layer picks: its folder, unless that folder or a layer in it is picked already.</summary>
    CanvasLayer PickFor(CanvasLayer hit)
    {
        if (hit.Group is not { } gid || LayerOf(gid) is not { } g) return hit;
        if (Selected is { } s && (s.Id == hit.Id || s.Group == gid)) return hit;
        return g;
    }

    // ------------------------------------------------------------------ making and undoing folders

    /// <summary>Puts the picked layers in a new folder, where the top one of them was. Folders do not go in folders.</summary>
    internal void GroupPicked()
    {
        if (_canvas is null) return;
        var picked = Picked;
        if (picked.Count == 0) { Message = "Pick the layers first. Ctrl+click adds more."; return; }
        if (picked.Any(l => l.Kind == CanvasKinds.Group)) { Message = "A folder can not go in another folder. Pick layers, not folders."; return; }
        var ids = picked.Select(l => l.Id).ToHashSet();
        var folder = new CanvasLayer { Kind = CanvasKinds.Group, Name = UniqueName("Folder") };
        Edit(c =>
        {
            var layers = c.Layers.Where(l => ids.Contains(l.Id)).ToList();
            var at = c.Layers.IndexOf(layers[^1]) - layers.Count + 1;
            c.Layers.RemoveAll(l => ids.Contains(l.Id));
            foreach (var l in layers) l.Group = folder.Id;
            CanvasGroups.Fit(folder, layers);
            c.Layers.InsertRange(Math.Clamp(at, 0, c.Layers.Count), [.. layers, folder]);
        });
        _more.Clear();
        _selectedId = null;
        Select(folder.Id);
        AfterPicks();
        Message = $"Made {folder.Name} with {Plural(ids.Count, "layer")}. Ctrl+Shift+G takes them out again.";
    }

    /// <summary>Takes the layers out of the picked folder and drops the folder. They stay where they are.</summary>
    internal void UngroupSelected()
    {
        if (_canvas is null || Selected is not { Kind: CanvasKinds.Group } g) return;
        var children = _canvas.Layers.Where(l => l.Group == g.Id).Select(l => l.Id).ToList();
        Edit(c =>
        {
            foreach (var l in c.Layers.Where(l => l.Group == g.Id)) l.Group = null;
            c.Layers.RemoveAll(l => l.Id == g.Id);
            foreach (var m in c.Moves) m.Lanes.RemoveAll(x => x.Layer == g.Id);
        });
        _selectedId = null;
        Select(children.LastOrDefault());
        foreach (var id in children.Take(children.Count - 1)) _more.Add(id);
        AfterPicks();
        Message = $"Took {Plural(children.Count, "layer")} out of {g.Name}.";
    }

    /// <summary>Flips a folder: its layers trade sides around the folder's middle and flip themselves.</summary>
    void FlipFolder(CanvasLayer g, bool across)
    {
        var id = g.Id;
        Edit(c =>
        {
            if (c.Layers.FirstOrDefault(l => l.Id == id) is not { } f) return;
            foreach (var l in c.Layers.Where(l => l.Group == id))
            {
                if (across) { l.X = Math.Round(2 * f.X + f.W - l.X - l.W, 2); l.FlipX = !l.FlipX; }
                else { l.Y = Math.Round(2 * f.Y + f.H - l.Y - l.H, 2); l.FlipY = !l.FlipY; }
                l.Rotation = -l.Rotation;
            }
        });
    }

    // ------------------------------------------------------------------ moving the order

    /// <summary>The blocks the order is made of: a layer on its own, or a folder with the layers in it. Bottom first.</summary>
    static List<List<CanvasLayer>> Blocks(CanvasFile c, string? inFolder) => inFolder is null
        ? c.Layers.Where(l => l.Group is null).Select(l => CanvasGroups.Block(c, l)).ToList()
        : c.Layers.Where(l => l.Group == inFolder).Select(l => new List<CanvasLayer> { l }).ToList();

    static void PutBlocks(CanvasFile c, string? inFolder, List<List<CanvasLayer>> blocks)
    {
        if (inFolder is null) { c.Layers.Clear(); c.Layers.AddRange(blocks.SelectMany(b => b)); return; }
        var first = c.Layers.FindIndex(l => l.Group == inFolder);
        c.Layers.RemoveAll(l => l.Group == inFolder);
        c.Layers.InsertRange(first, blocks.SelectMany(b => b));
    }

    /// <summary>Moves a layer (a folder with what is in it, or a layer inside its folder) up or down past its neighbors.</summary>
    void ArrangeBlock(string id, int by, bool toEnd)
    {
        if (_canvas is null || LayerOf(id) is not { } l) return;
        var blocks = Blocks(_canvas, l.Group);
        var at = blocks.FindIndex(b => b[^1].Id == id);
        if (at < 0) return;
        var to = toEnd ? (by > 0 ? blocks.Count - 1 : 0) : Math.Clamp(at + by, 0, blocks.Count - 1);
        if (to == at) return;
        Edit(c =>
        {
            var bs = Blocks(c, l.Group);
            var b = bs[at];
            bs.RemoveAt(at);
            bs.Insert(to, b);
            PutBlocks(c, l.Group, bs);
        });
    }

    /// <summary>
    /// A row dropped in the list. On a folder (Into) the layer goes in it, at the top. Beside a layer in a folder it
    /// joins that folder there; beside anything else it is in no folder. A folder moves with what is in it.
    /// </summary>
    void DropBlock(string draggedId, string targetId, DropPlace place)
    {
        if (_canvas is null || LayerOf(draggedId) is not { } d || LayerOf(targetId) is not { } t) return;
        if (d.Kind == CanvasKinds.Group && t.Group == d.Id) return;
        if (d.Kind == CanvasKinds.Group && t.Group is { } tg) t = LayerOf(tg)!;
        Edit(c =>
        {
            var block = CanvasGroups.Block(c, c.Layers.First(x => x.Id == d.Id));
            c.Layers.RemoveAll(block.Contains);
            var target = c.Layers.First(x => x.Id == t.Id);
            int at;
            if (place == DropPlace.Into && target.Kind == CanvasKinds.Group && d.Kind != CanvasKinds.Group)
            {
                block[0].Group = target.Id;
                at = c.Layers.IndexOf(target);   // the top of the folder: right under the folder itself
            }
            else
            {
                if (d.Kind != CanvasKinds.Group) block[0].Group = target.Group;
                // The list shows the top first: before a row is above it on the canvas.
                var targetBlock = target.Group is null ? CanvasGroups.Block(c, target) : [target];
                at = place == DropPlace.Before ? c.Layers.IndexOf(targetBlock[^1]) + 1 : c.Layers.IndexOf(targetBlock[0]);
            }
            c.Layers.InsertRange(at, block);
        });
        Select(d.Id);
    }

    // ------------------------------------------------------------------ copies

    /// <summary>Copies of layers with new ids; layers in a copied folder name the copy.</summary>
    static List<CanvasLayer> CloneAll(IEnumerable<CanvasLayer> layers, out Dictionary<string, string> ids)
    {
        var list = layers.ToList();
        var map = list.ToDictionary(l => l.Id, _ => CanvasLayer.NewId());
        ids = map;
        return list.Select(l =>
        {
            var copy = l.Copy();
            copy.Id = map[l.Id];
            if (copy.Group is { } g) copy.Group = map.TryGetValue(g, out var ng) ? ng : g;
            return copy;
        }).ToList();
    }

    internal bool IsFolded(string id) => _folded.Contains(id);
    internal string CountIn(string id) => Plural(_canvas?.Layers.Count(l => l.Group == id) ?? 0, "layer");

    internal void ToggleFolded(string id)
    {
        if (!_folded.Remove(id)) _folded.Add(id);
        RefreshLayers();
    }
}
