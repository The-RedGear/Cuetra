using Cuetra.Core.Hosting;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Activities > Request lists: what viewers asked for with Add to list, like songs, level codes or clips to watch.
/// Next takes the first one; Skip takes one off and gives back what it cost.
/// </summary>
public sealed class RequestListsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<RequestListView> _lists = new();
    string _note = "";

    public RequestListsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        host.Tools.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Request lists";
    public override string? Subtitle => "Songs, levels and clips viewers asked for. Skip gives back what they paid.";

    public IReadOnlyList<RequestListView> Lists => _lists;
    public bool HasNone => _lists.Count == 0;
    public string Url => _host.Overlay.Url.TrimEnd('/') + "/lists.json";
    /// <summary>What the last button did, or why it could not.</summary>
    public string Note { get => _note; private set => Set(ref _note, value); }

    public IReadOnlyList<MenuEntry> PageMenu() => _lists.Select(l => MenuEntry.Do($"Next from {l.Name}", () => l.Next.Execute(null), Glyphs.Play))
        .Append(MenuEntry.Do("Copy overlay data address", () => _ui?.CopyText(Url), Glyphs.Copy))
        .Append(MenuEntry.Do("Open the Text folder", () => _ui?.OpenFolder(Path.Combine(_host.Paths.Overlays, "Text")), Glyphs.Folder))
        .ToList();

    void Refresh()
    {
        _lists = _host.Tools.Lists.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => new RequestListView(this, l)).ToList();
        Raise(nameof(Lists));
        Raise(nameof(HasNone));
    }

    internal void Next(string list)
    {
        var item = _host.Tools.List(list, false, l =>
        {
            if (l.Items.Count == 0) return null;
            var it = l.Items[0];
            l.Items.RemoveAt(0);
            (l.Picked, l.PickedFrom) = (it, 0);
            return it;
        });
        Note = item is null ? $"{list} is empty." : $"Now: {item.Text} from {item.Viewer.Name}.";
    }

    internal void Done(string list) => _host.Tools.List(list, false, l => { l.Picked = null; return 0; });

    /// <summary>Takes one off (position 0 is the one playing now), and gives back what it cost when refund is on.</summary>
    internal async Task SkipAsync(string list, int position, bool refund)
    {
        var item = _host.Tools.Take(list, position, simulated: false);
        if (item is null) { Note = "That request is not on the list any more."; return; }
        if (!refund || !item.Refundable)
        {
            Note = $"Took \"{item.Text}\" off {list}.";
            _host.Activity.Info("tools", $"Took \"{item.Text}\" from {item.Viewer.Name} off {list}.");
            return;
        }
        try
        {
            var back = await _host.Tools.RefundAsync(item).ConfigureAwait(true);
            Note = $"Skipped \"{item.Text}\" and gave {item.Viewer.Name} back {back}.";
            _host.Activity.Info("tools", $"Skipped \"{item.Text}\" from {item.Viewer.Name} on {list} and gave back {back}.");
        }
        catch (InvalidOperationException ex)
        {
            Note = $"Took \"{item.Text}\" off, but could not refund it: {ex.Message}";
            _host.Activity.Error("tools", $"Took \"{item.Text}\" from {item.Viewer.Name} off {list}, but could not refund it: {ex.Message}");
        }
    }

    internal void Clear(string list)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog("Clear list", $"Take everything off {list}? Nobody gets anything back.", "Clear");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        var n = _host.Tools.List(list, false, l => { var c = l.Items.Count; l.Items.Clear(); l.Picked = null; return c; });
        Note = $"Cleared {list} ({n} {(n == 1 ? "request" : "requests")}).";
    }
}

/// <summary>One list on the page: what plays now and what waits.</summary>
public sealed class RequestListView
{
    public RequestListView(RequestListsPage page, RequestList list)
    {
        Name = list.Name;
        Now = list.Picked is { } p ? new RequestRow(page, list.Name, 0, p) : null;
        Waiting = list.Items.Select((i, n) => new RequestRow(page, list.Name, n + 1, i)).ToList();
        Next = new RelayCommand(() => page.Next(Name), () => Waiting.Count > 0);
        Done = new RelayCommand(() => page.Done(Name), () => Now is not null);
        Clear = new RelayCommand(() => page.Clear(Name), () => Waiting.Count > 0 || Now is not null);
    }

    public string Name { get; }
    public RequestRow? Now { get; }
    public bool HasNow => Now is not null;
    public IReadOnlyList<RequestRow> Waiting { get; }
    public string CountText => Waiting.Count == 1 ? "1 waiting" : $"{Waiting.Count} waiting";
    public string TextFile => "Overlays/Text/" + ListOutputs.FileFor(Name);
    public RelayCommand Next { get; }
    public RelayCommand Done { get; }
    public RelayCommand Clear { get; }
}

/// <summary>One request: what was asked, by whom, and whether Skip gives anything back.</summary>
public sealed class RequestRow : IHasMenu
{
    readonly RequestListsPage _page;
    readonly string _list;
    readonly int _position;

    public RequestRow(RequestListsPage page, string list, int position, ListItem item)
    {
        (_page, _list, _position) = (page, list, position);
        Text = item.Text;
        Viewer = item.Viewer.Name;
        Refundable = item.Refundable;
        Paid = item.RedemptionId is { Length: > 0 } ? "Paid with a reward" : item.Paid > 0 ? $"Paid {item.Paid} {item.Currency}" : "Free";
        Skip = new AsyncCommand(_ => page.SkipAsync(list, position, refund: true), _ => { });
        Remove = new AsyncCommand(_ => page.SkipAsync(list, position, refund: false), _ => { });
    }

    public string Position => _position == 0 ? "Now" : _position.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Text { get; }
    public string Viewer { get; }
    public string Paid { get; }
    public bool Refundable { get; }
    public string SkipText => Refundable ? "Skip and refund" : "Skip";
    public AsyncCommand Skip { get; }
    public AsyncCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => Refundable
        ? new[] { MenuEntry.Do("Skip and refund", () => Skip.Execute(null), Glyphs.Coin), MenuEntry.Do("Take off without a refund", () => Remove.Execute(null), Glyphs.Delete) }
        : new[] { MenuEntry.Do("Skip", () => Skip.Execute(null), Glyphs.Delete) };
}
