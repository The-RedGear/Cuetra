using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>One line on the Quotes page.</summary>
public sealed record QuoteRow(Quote Quote)
{
    public int Id => Quote.Id;
    public string Number => "#" + Quote.Id.ToString(CultureInfo.InvariantCulture);
    public string Text => Quote.Text;
    public string Game => Quote.Game ?? "";
    public string AddedBy => Quote.AddedBy ?? "";
    public string Added => Quote.AddedAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}

/// <summary>
/// Commands > Quotes: every saved quote, newest first, with search, add, edit and delete.
/// The same list the Add quote, Get quote and Delete quote steps use.
/// </summary>
public sealed class QuotesPage : PageViewModel, IRowMenus, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string _filter = "", _newText = "", _newGame = "", _summary = "";
    string? _message;

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public QuotesPage(AppSession s, IShellServices ui)
    {
        _s = s;
        Starters = new StarterPanel(s.Host, Core.Hosting.StarterRecipes.Quotes, s.Starters);
        _ui = ui;
        Add = new RelayCommand(AddQuote);
        Edit = new RelayCommand(p => { if (p is QuoteRow r) EditQuote(r); });
        Delete = new RelayCommand(p => { if (p is QuoteRow r) DeleteQuote(r); });
        s.Host.Quotes.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    QuoteBook Book => _s.Host.Quotes;

    public override string Title => "Quotes";
    public override string? Subtitle => "Your channel's quotes. Viewers type !quote, !quote 12 or !quote some words; mods add one with !addquote.";

    public ObservableCollection<QuoteRow> Items { get; } = new();
    public bool HasNone => Items.Count == 0;
    /// <summary>What the empty table says: no quotes yet, or none match the search.</summary>
    public string EmptyText => Book.Count == 0 ? "No quotes yet. Add one above, or have a mod type !addquote in chat." : "No quote has those words.";

    /// <summary>Words to look for in the text, the game or who added it. A number finds that quote.</summary>
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public string NewText { get => _newText; set => Set(ref _newText, value); }
    public string NewGame { get => _newGame; set => Set(ref _newGame, value); }
    /// <summary>What just happened, or why it could not.</summary>
    public string? Message { get => _message; private set => Set(ref _message, value); }
    /// <summary>Set when quotes.json could not be read: quotes show but cannot change until it is fixed.</summary>
    public string? Problem => Book.Problem;

    public RelayCommand Add { get; }
    public RelayCommand Edit { get; }
    public RelayCommand Delete { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open the Services folder", () => _ui.OpenFolder(_s.Host.Paths.Services), Glyphs.Folder),
    };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is QuoteRow r
        ? new[]
        {
            MenuEntry.Do("Edit...", () => EditQuote(r), Glyphs.Edit),
            MenuEntry.Do("Copy quote", () => _ui.CopyText($"Quote {r.Number}: \"{r.Text}\"{(r.Game.Length > 0 ? $" ({r.Game})" : "")}"), Glyphs.Copy),
            MenuEntry.Separator,
            MenuEntry.Do("Delete...", () => DeleteQuote(r), Glyphs.Delete),
        }
        : null;

    void AddQuote()
    {
        Message = null;
        try
        {
            var by = _s.Twitch.Streamer is { } me ? me.DisplayName ?? me.Login : null;
            var q = Book.Add(NewText, NewGame, by, by is null ? null : "twitch", DateTimeOffset.Now, simulated: false);
            NewText = NewGame = "";
            Message = $"Added quote {"#" + q.Id}.";
        }
        catch (Core.Recipes.StepException ex) { Message = ex.Message.Replace("Add quote: ", ""); }
    }

    void EditQuote(QuoteRow row)
    {
        var dialog = new QuoteDialog(row.Quote);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        try
        {
            Book.Update(row.Id, dialog.Text, dialog.Game);
            Message = $"Saved quote {row.Number}.";
        }
        catch (Core.Recipes.StepException ex) { Message = ex.Message; }
    }

    void DeleteQuote(QuoteRow row)
    {
        var confirm = new ConfirmDialog("Delete quote", $"Delete quote {row.Number}? \"{Short(row.Text)}\" The other quotes keep their numbers. This cannot be undone.", "Delete");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        try
        {
            Book.Delete(row.Id, simulated: false);
            Message = $"Deleted quote {row.Number}.";
        }
        catch (Core.Recipes.StepException ex) { Message = ex.Message; }
    }

    static string Short(string s) => s.Length <= 80 ? s : s[..77] + "...";

    void Refresh()
    {
        var all = Book.All;
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var number = words.Length == 1 && int.TryParse(words[0].TrimStart('#'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (int?)null;
        var shown = all.Where(q => number is { } id ? q.Id == id
                : words.All(w => q.Text.Contains(w, StringComparison.OrdinalIgnoreCase) || (q.Game ?? "").Contains(w, StringComparison.OrdinalIgnoreCase) || (q.AddedBy ?? "").Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(q => q.Id).ToList();
        Items.Clear();
        foreach (var q in shown) Items.Add(new QuoteRow(q));
        Summary = all.Count == 0 ? "" : shown.Count == all.Count ? $"{all.Count} quote{(all.Count == 1 ? "" : "s")}" : $"{shown.Count} of {all.Count} quotes";
        Raise(nameof(HasNone));
        Raise(nameof(EmptyText));
        Raise(nameof(Problem));
    }
}

/// <summary>Edit a quote's text and game. Its number, who added it and when stay the same.</summary>
public sealed class QuoteDialog : DialogViewModel
{
    string _text, _game;

    public QuoteDialog(Quote quote)
    {
        Number = quote.Id;
        _text = quote.Text;
        _game = quote.Game ?? "";
        AddedText = $"Added {quote.AddedAt.ToLocalTime():d MMM yyyy}{(quote.AddedBy is { } by ? $" by {by}" : "")}.";
    }

    public override string Title => $"Edit quote #{Number}";
    public int Number { get; }
    public string AddedText { get; }
    public string Text { get => _text; set => Set(ref _text, value); }
    public string Game { get => _game; set => Set(ref _game, value); }
    public int MaxLength => QuoteBook.MaxLength;

    protected override bool TryAccept()
    {
        if (string.IsNullOrWhiteSpace(Text)) { Error = "A quote needs some text. To remove it, use Delete instead."; return false; }
        if (Text.Trim().Length > QuoteBook.MaxLength) { Error = $"That is {Text.Trim().Length} characters; the most is {QuoteBook.MaxLength}."; return false; }
        return true;
    }
}
