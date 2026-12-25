using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>One section on the Credits page: its title, how many, and the names as one line each.</summary>
public sealed record CreditSectionRow(string Title, string CountText, IReadOnlyList<string> Names)
{
    public string NamesText => string.Join(",  ", Names);
}

/// <summary>
/// Viewers > Credits: everyone who showed up this stream, by section, the browser source address
/// for rolling credits, Roll now, Reset, and the two switches.
/// </summary>
public sealed class CreditsPage : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string? _message;

    public CreditsPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        CopyUrl = new RelayCommand(() => { ui.CopyText(Url); Message = "Address copied. In OBS add a Browser source and paste it as the URL."; });
        OpenPreview = new RelayCommand(() => ui.OpenUrl(Url + "?loop=false"));
        Roll = new RelayCommand(() => { s.Host.Overlay.Send("credits.roll", null); Message = "Rolling the credits on every browser source showing them."; });
        Reset = new RelayCommand(DoReset);
        s.Host.Credits.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    CreditsService Book => _s.Host.Credits;

    public override string Title => "Credits";
    public override string? Subtitle => "Everyone who showed up this stream, on every platform, for rolling credits at the end.";

    public ObservableCollection<CreditSectionRow> Sections { get; } = new();
    public bool HasNone => Sections.Count == 0;

    /// <summary>"Counting since 18:02 today, 24 names."</summary>
    public string Since
    {
        get
        {
            var at = Book.StartedAt.ToLocalTime();
            var when = at.Date == DateTime.Today ? $"{at:HH:mm} today" : at.ToString("d MMM 'at' HH:mm", CultureInfo.CurrentCulture);
            var n = Book.Count;
            return $"Counting since {when}, {n} name{(n == 1 ? "" : "s")}.";
        }
    }

    public string Url => _s.Host.Overlay.Url.TrimEnd('/') + "/credits";

    public bool ResetWhenLive { get => Book.ResetWhenLive; set { Book.ResetWhenLive = value; Raise(); } }
    public bool IncludeChat { get => Book.IncludeChat; set { Book.IncludeChat = value; Raise(); } }

    public string? Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand CopyUrl { get; }
    public RelayCommand OpenPreview { get; }
    public RelayCommand Roll { get; }
    public RelayCommand Reset { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy the browser source address", () => CopyUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Roll the credits now", () => Roll.Execute(null), Glyphs.Live),
        MenuEntry.Separator,
        MenuEntry.Do("Clear the credits...", () => Reset.Execute(null), Glyphs.Delete),
    };

    void DoReset()
    {
        var confirm = new ConfirmDialog("Clear the credits", $"Clear all {Book.Count} names and start counting again from now? This cannot be undone.", "Clear");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        Book.Reset("from the Credits page");
        Message = "Credits cleared. Counting again from now.";
    }

    void Refresh()
    {
        Sections.Clear();
        foreach (var s in Book.Sections())
            Sections.Add(new CreditSectionRow(s.Title, s.Entries.Count.ToString(CultureInfo.CurrentCulture),
                s.Entries.Select(e => s.AmountWord is { } w && e.Amount > 0 ? $"{e.Name} ({e.Amount.ToString("N0", CultureInfo.CurrentCulture)} {w})" : e.Name).ToList()));
        Raise(nameof(HasNone));
        Raise(nameof(Since));
    }
}
