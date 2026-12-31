using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Mask on the Canvas editor's inspector: the picked layer shows only inside a circle, rounded box, star or
/// heart, inside the layer below it (like text filled with a video), or where a picture is not see-through.
/// Soft edge fades the border, Inside out turns it around.
/// </summary>
public sealed partial class CanvasesPage
{
    static readonly string[] MaskOrder = ["", .. CanvasMasks.All];

    public bool IsMaskable => Selected is { } l && CanvasKinds.Maskable(l.Kind);
    public IReadOnlyList<string> MaskTitles { get; } = MaskOrder.Select(m => CanvasMasks.Title(m)).ToList();

    public int MaskIndex
    {
        get => Math.Max(0, Array.IndexOf(MaskOrder, Selected?.Mask ?? ""));
        set
        {
            if (value < 0 || value >= MaskOrder.Length || Selected is null || value == MaskIndex) return;
            var mask = MaskOrder[value];
            EditLayer(l => l.Mask = mask.Length == 0 ? null : mask);
            if (mask == CanvasMasks.Picture && Selected?.MaskFile is null) ChooseMaskPicture.Execute(null);
        }
    }

    public bool HasMask => Selected?.Mask is { Length: > 0 };
    public bool MaskIsRounded => Selected?.Mask == CanvasMasks.Rounded;
    public bool MaskIsPicture => Selected?.Mask == CanvasMasks.Picture;
    public double MaskSoft { get => Num(l => l.MaskSoft); set { if (double.IsFinite(value)) EditLayer(l => l.MaskSoft = Math.Clamp(value, 0, 500), "masksoft"); } }
    public double MaskRound { get => Num(l => l.MaskRound); set { if (double.IsFinite(value)) EditLayer(l => l.MaskRound = Math.Clamp(value, 0, 5000), "maskround"); } }
    public bool MaskInvert { get => Selected?.MaskInvert == true; set => EditLayer(l => l.MaskInvert = value); }
    public string MaskFileName => Selected?.MaskFile is { } f ? Path.GetFileName(f) : "";

    /// <summary>A short word on what the mask does now, when it is not what you might expect. Null otherwise.</summary>
    public string? MaskNote
    {
        get
        {
            if (_canvas is null || Selected is not { Mask: { Length: > 0 } mask } l) return null;
            if (mask == CanvasMasks.Picture)
                return l.MaskFile is null ? "Choose a picture. This layer shows where the picture is not see-through." : null;
            if (mask != CanvasMasks.Below) return null;
            var at = _canvas.Layers.IndexOf(l);
            if (at <= 0) return "Nothing is under this layer, so it shows whole. Put it above the layer to fill.";
            var under = _canvas.Layers[at - 1];
            var shaped = under.Kind is CanvasKinds.Text or CanvasKinds.Shape || under.Kind == CanvasKinds.Picture && under.File is { Length: > 0 };
            return shaped
                ? $"Shows only inside {under.Name}."
                : $"Shows inside {under.Name}'s box. Text, shapes and picture files give their own shape.";
        }
    }

    public RelayCommand ChooseMaskPicture => new(() =>
    {
        if (_canvas is null || Selected is null) return;
        if (_ui.PickOpenFile("Pick a picture to mask with", $"Picture|{Patterns(CanvasKinds.PictureFiles)}|Everything|*.*") is not { } file) return;
        if (CanvasKinds.ForFile(file) != CanvasKinds.Picture) { Message = $"{Path.GetFileName(file)} is not a picture."; return; }
        Try(() => { var media = _store.AddMedia(_canvas.Id, file); EditLayer(l => { l.MaskFile = media; l.Mask = CanvasMasks.Picture; }); });
    });

    void RaiseMask()
    {
        foreach (var n in new[] { nameof(IsMaskable), nameof(MaskIndex), nameof(HasMask), nameof(MaskIsRounded), nameof(MaskIsPicture), nameof(MaskSoft), nameof(MaskRound), nameof(MaskInvert), nameof(MaskFileName), nameof(MaskNote) })
            Raise(n);
    }
}
