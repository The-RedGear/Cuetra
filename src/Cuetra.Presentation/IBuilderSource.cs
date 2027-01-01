namespace Cuetra.Presentation;

/// <summary>
/// A source editor that opens inside a widget on Overlays > Widgets (PNG Tuber, Chat overlay, Credits,
/// Captions). The builder's header above it is the same for all of them and shows these two buttons.
/// </summary>
public interface IBuilderSource
{
    /// <summary>Puts it in an OBS scene the streamer picks.</summary>
    RelayCommand AddToObs { get; }
    /// <summary>Copies its address, to paste into an OBS Browser source.</summary>
    RelayCommand CopyBrowserSource { get; }
}
