using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>One section in the Credits widget: its title, how many, and the names as one line each.</summary>
public sealed record CreditSectionRow(string Title, string CountText, IReadOnlyList<string> Names)
{
    public string NamesText => string.Join(",  ", Names);
    /// <summary>The heading as the browser source shows it, in capitals.</summary>
    public string Heading => Title.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>
/// the Credits widget on Overlays > Canvas: everyone who showed up this stream, by section, the browser source address
/// for rolling credits, Roll now, Reset, and the two switches.
/// </summary>
public sealed class CreditsPage : PageViewModel, IPageMenu, IBuilderSource
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string? _message;
    int _back, _tab;

    public CreditsPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        AddToObs = AddToObsPage.Opener(s, ui, () => ("Credits", Url, 1920, 1080));
        CopyUrl = new RelayCommand(() => { ui.CopyText(Url); Message = "Address copied. In OBS add a Browser source and paste it as the URL."; });
        OpenPreview = new RelayCommand(() => ui.OpenUrl(Url + "?loop=false"));
        Roll = new RelayCommand(() => { s.Host.Overlay.RollCredits(); Message = "Rolling the credits on every browser source showing them."; });
        Reset = new RelayCommand(DoReset);
        OpenTextFolder = new RelayCommand(() =>
        {
            s.Host.CreditsOutputs.WriteTexts();
            Directory.CreateDirectory(s.Host.CreditsOutputs.TextFolder);
            ui.OpenFolder(s.Host.CreditsOutputs.TextFolder);
        });
        CopyJsonUrl = new RelayCommand(() => { ui.CopyText(JsonUrl); Message = "Data address copied. Your own page can read it, or listen with Cuetra.on('credits', ...)."; });
        s.Host.Credits.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    CreditsService Book => _s.Host.Credits;

    public override string Title => "Credits";
    public override string? Subtitle => "Everyone who showed up this stream, rolling at the end.";

    public ObservableCollection<CreditSectionRow> Sections { get; } = new();
    public bool HasNone => Sections.Count == 0;

    /// <summary>The first line of the credits.</summary>
    public string RollTitle { get => Book.Look.Title; set => Book.ChangeLook(l => l.Title = value); }
    /// <summary>Name size in pixels on the 1920 x 1080 browser source.</summary>
    public int RollSize { get => Book.Look.Size; set => Book.ChangeLook(l => l.Size = value); }
    /// <summary>Pixels a second.</summary>
    public int RollSpeed { get => Book.Look.Speed; set => Book.ChangeLook(l => l.Speed = value); }
    public bool RollLoop { get => Book.Look.Loop; set => Book.ChangeLook(l => l.Loop = value); }
    public bool RollWait { get => Book.Look.Wait; set => Book.ChangeLook(l => l.Wait = value); }
    /// <summary>"About 40 seconds for everyone now", from the names and the speed.</summary>
    public string RollTimeText
    {
        get
        {
            // Matches the page's CSS: title 1.6x + gap, headings with space around them, names with a little gap.
            double size = RollSize, height = 1080 + size * 1.6 * 2.4;
            foreach (var s in Sections) height += size * 0.8 * 3.9 + s.Names.Count * size * 1.65;
            if (Sections.Count == 0) height += size * 1.65;
            var seconds = (int)Math.Round(height / RollSpeed);
            return seconds < 90 ? $"About {seconds} seconds to roll everyone now" : $"About {Math.Round(seconds / 60.0)} minutes to roll everyone now";
        }
    }
    /// <summary>The preview's lines when nobody has shown up yet, like the browser source.</summary>
    public string EmptyLine => "Thanks to everyone who stopped by";
    public double PreviewTitleSize => RollSize * 1.6;
    public double PreviewHeadSize => RollSize * 0.8;
    public double PreviewNameSize => RollSize;

    /// <summary>What the preview sits on. Only the page; OBS shows your scene.</summary>
    public IReadOnlyList<string> Backs { get; } = ["Clear", "Green", "Dark", "Game"];
    public int BackIndex { get => _back; set { if (Set(ref _back, Math.Clamp(value, 0, 3))) Raise(nameof(Back)); } }
    public string Back => Backs[_back].ToLowerInvariant();

    /// <summary>The settings on the right: Look, Motion or Data.</summary>
    public IReadOnlyList<string> Tabs { get; } = ["Look", "Motion", "Data"];
    public int TabIndex { get => _tab; set { if (Set(ref _tab, Math.Clamp(value, 0, 2))) { Raise(nameof(IsLook)); Raise(nameof(IsMotion)); Raise(nameof(IsData)); } } }
    public bool IsLook => _tab == 0;
    public bool IsMotion => _tab == 1;
    public bool IsData => _tab == 2;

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
    public string JsonUrl => Url + ".json";

    /// <summary>Where the text files are, as the page shows it.</summary>
    public string TextFolderText => "UserData/Overlays/Text: credits.txt (every section, one name a line), credits-line.txt (all on one line, for a ticker), and one file per section like credits-cheers.txt.";

    public bool WriteTextFiles
    {
        get => Book.WriteTextFiles;
        set { Book.WriteTextFiles = value; if (value) _s.Host.CreditsOutputs.WriteTexts(); Raise(); }
    }

    public bool ResetWhenLive { get => Book.ResetWhenLive; set { Book.ResetWhenLive = value; Raise(); } }
    public bool IncludeChat { get => Book.IncludeChat; set { Book.IncludeChat = value; Raise(); } }

    public string? Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand CopyUrl { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand CopyBrowserSource => CopyUrl;
    public RelayCommand OpenPreview { get; }
    public RelayCommand Roll { get; }
    public RelayCommand Reset { get; }
    public RelayCommand OpenTextFolder { get; }
    public RelayCommand CopyJsonUrl { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy the browser source address", () => CopyUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Roll the credits now", () => Roll.Execute(null), Glyphs.Live),
        MenuEntry.Do("Open the text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Copy the data address for your own page", () => CopyJsonUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Clear the credits...", () => Reset.Execute(null), Glyphs.Delete),
    };

    void DoReset()
    {
        var confirm = new ConfirmDialog("Clear the credits", $"Clear all {Book.Count} names and start counting again from now? This cannot be undone.", "Clear");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        Book.Reset("from the Credits widget");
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
        foreach (var n in new[] { nameof(RollTitle), nameof(RollSize), nameof(RollSpeed), nameof(RollLoop), nameof(RollWait), nameof(RollTimeText),
                                  nameof(PreviewTitleSize), nameof(PreviewHeadSize), nameof(PreviewNameSize) })
            Raise(n);
    }
}
