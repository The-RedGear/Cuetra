using Cuetra.Core.Chat;
using Cuetra.Core.Overlays;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// The Test bar under the stage: test events run your recipes (simulated, so nothing reaches chat or a
/// platform), and the stage switches to Live to show what the canvas does on stream. Reset puts the canvas
/// back as it is saved.
/// </summary>
public sealed partial class CanvasesPage
{
    bool _liveView;

    /// <summary>The stage shows the canvas as OBS does, with what steps changed and moves playing. It can not be edited then.</summary>
    public bool LiveView
    {
        get => _liveView;
        set
        {
            if (!Set(ref _liveView, value)) return;
            if (value && IsCropping) CancelCrop();
            if (value) { ClearPen(); EndPoints(); }
            StopPlaying();
            Raise(nameof(StageUrl));
            Raise(nameof(Editable));
            DrawSelection();
            Message = value ? "Live: what OBS shows. Turn Live off to change the canvas." : null;
        }
    }

    /// <summary>False while Live shows: the stage is for looking then.</summary>
    public bool Editable => !_liveView;

    public IReadOnlyList<CanvasTestButton> TestButtons { get; private set; } = [];

    void MakeTestButtons() => TestButtons = OverlayTestEvents.Kinds
        .Select(k => new CanvasTestButton(k.Title(), k == OverlayTestKind.Chat
                ? "Sends a practice chat line: your recipes see it, simulated, and chat on the canvas shows it live"
                : $"Sends a test {k.Title().ToLowerInvariant()} to your recipes, simulated, and shows the canvas live",
            new RelayCommand(() => _ = TestAsync(k)))).ToList();

    /// <summary>Recipes with a canvas step for this canvas, so the Test bar can say which ones there are.</summary>
    public string UsedBy
    {
        get
        {
            if (_canvas is null) return "";
            var names = _s.Host.Runtime.Recipes
                .Where(r => ScriptFiles.Walk(r.Steps).Any(st => st.Kind.StartsWith("canvas.", StringComparison.Ordinal)
                    && st.Arg("canvas") is { } c && (c.Trim().Equals(_canvas.Name, StringComparison.OrdinalIgnoreCase) || c.Trim() == _canvas.Id)))
                .Select(r => r.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            return names.Count == 0 ? $"No recipe uses this {_store.Noun} yet. Add a canvas step, like Play canvas move, to a recipe."
                : names.Count == 1 ? $"Used by {names[0]}" : $"Used by {string.Join(", ", names.Take(3))}{(names.Count > 3 ? $" and {names.Count - 3} more" : "")}";
        }
    }

    /// <summary>A test event, run through your recipes simulated; the stage shows the result live.</summary>
    internal async Task TestAsync(OverlayTestKind kind)
    {
        if (_canvas is null) return;
        var amount = kind switch { OverlayTestKind.Resub => 3, OverlayTestKind.GiftBomb => 5, OverlayTestKind.Raid => 10, _ => 100 };
        OverlayTest test;
        try { test = OverlayTestEvents.Build(kind, "TestViewer", amount, kind is OverlayTestKind.Chat or OverlayTestKind.Resub or OverlayTestKind.Cheer ? "Great stream!" : null); }
        catch (ArgumentException ex) { Message = ex.Message; return; }
        LiveView = true;
        // A test chat goes in as a practice line of chat, the way Simulate on Recipes does it: recipes see it once,
        // and chat pages on the canvas (the chat overlay, or your own page with cuetra.js) draw it.
        if (kind == OverlayTestKind.Chat && test.Event.Actor is { } who)
            await _s.Host.Chat.IngestAsync(new ChatMessage(test.Event.Id, test.Event.Source, test.Event.Channel ?? "simulated", who, test.Event.Text ?? "", test.Event.At, Simulated: true));
        else
            await _s.Host.Bus.PublishAsync(test.Event);
        await _s.Host.Runtime.DrainAsync();
        var runs = _s.Host.Runtime.History.Recent().Where(r => r.EventId == test.Event.Id).ToList();
        var what = kind.Title().ToLowerInvariant();
        Message = runs.Count == 0
            ? $"No recipe reacts to a {what}. Make one with a canvas step to see it here."
            : $"Test {what}: {runs.Count} recipe{(runs.Count == 1 ? "" : "s")} ran, simulated. Activity has the details.";
        Raise(nameof(UsedBy));
    }

    public RelayCommand ResetLive => new(() =>
    {
        if (_canvas is null) return;
        _store.Live.Reset(_canvas.Id);
        Message = "Back as saved: changes from steps are gone and opening moves start again.";
    });

    /// <summary>The open move plays when the browser source opens; off, it waits for a Play canvas move step.</summary>
    public bool MoveOnOpen { get => OpenMove?.OnOpen == true; set => EditMove(m => m.OnOpen = value); }
}

/// <summary>A test event on the Test bar.</summary>
public sealed record CanvasTestButton(string Title, string Tip, RelayCommand Run);
