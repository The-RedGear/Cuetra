using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One saved quote. Numbers never change, so "quote 12" stays the same quote after a delete.</summary>
public sealed record Quote(int Id, string Text, string? Game, string? AddedBy, string? Platform, DateTimeOffset AddedAt);

/// <summary>
/// The channel's quotes, in Services/quotes.json. If the file cannot be read, quotes still show
/// what loaded but nothing is saved over it, so a typo in the file never wipes the list.
/// </summary>
public sealed class QuoteBook
{
    public const int MaxLength = 500;
    const string FileName = "quotes.json";

    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly List<Quote> _quotes = new();
    string? _broken;

    public QuoteBook(string servicesDirectory, ActivityLog activity)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _activity = activity;
        try { _quotes.AddRange((AtomicFile.ReadJson<List<Quote>>(_path) ?? new()).Where(q => q.Id > 0 && !string.IsNullOrWhiteSpace(q.Text)).OrderBy(q => q.Id)); }
        catch (JsonException ex)
        {
            _broken = $"Services/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then quotes cannot be added or deleted.";
            _activity.Error("quotes", _broken);
        }
    }

    public event Action? Changed;

    /// <summary>"added" or "shown", with the quote: the Quote Added and Quote Shown triggers.</summary>
    public event Action<string, Quote>? QuoteEvent;

    /// <summary>A recipe showed this quote. Fires the Quote Shown trigger.</summary>
    public void Shown(Quote quote) { try { QuoteEvent?.Invoke("shown", quote); } catch { } }

    public IReadOnlyList<Quote> All { get { lock (_gate) return _quotes.ToArray(); } }

    public int Count { get { lock (_gate) return _quotes.Count; } }

    public Quote? Get(int id) { lock (_gate) return _quotes.FirstOrDefault(q => q.Id == id); }

    public Quote? Random(Random rng)
    {
        lock (_gate)
        {
            if (_quotes.Count == 0) return null;
            lock (rng) return _quotes[rng.Next(_quotes.Count)];
        }
    }

    /// <summary>A random quote whose text or game has every word, case ignored.</summary>
    public Quote? Search(string words, Random rng)
    {
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lock (_gate)
        {
            var hits = _quotes.Where(q => parts.All(p => q.Text.Contains(p, StringComparison.OrdinalIgnoreCase) || (q.Game ?? "").Contains(p, StringComparison.OrdinalIgnoreCase))).ToList();
            if (hits.Count == 0) return null;
            lock (rng) return hits[rng.Next(hits.Count)];
        }
    }

    /// <summary>Adds a quote and saves. Simulated: returns what it would add, nothing saved.</summary>
    public Quote Add(string text, string? game, string? addedBy, string? platform, DateTimeOffset at, bool simulated)
    {
        text = text.Trim();
        if (text.Length == 0) throw new StepException("Add quote: there is no text to save. Check the text and the variables it uses.");
        if (text.Length > MaxLength) throw new StepException($"Add quote: {text.Length} characters is too long; the most is {MaxLength}.");
        Quote quote;
        lock (_gate)
        {
            quote = new Quote(_quotes.Count == 0 ? 1 : _quotes.Max(q => q.Id) + 1, text, Blank(game), Blank(addedBy), Blank(platform), at);
            if (simulated) return quote;
            Writable("Add quote");
            _quotes.Add(quote);
            Save();
            _activity.Info("quotes", $"Quote #{quote.Id} added{(quote.AddedBy is { } by ? $" by {by}" : "")}: {quote.Text}");
        }
        try { QuoteEvent?.Invoke("added", quote); } catch { }
        return quote;
    }

    /// <summary>Deletes a quote by number and saves. Returns it, or null when there was none.</summary>
    public Quote? Delete(int id, bool simulated)
    {
        lock (_gate)
        {
            var quote = _quotes.FirstOrDefault(q => q.Id == id);
            if (quote is null || simulated) return quote;
            Writable("Delete quote");
            _quotes.Remove(quote);
            Save();
            _activity.Info("quotes", $"Quote #{id} deleted: {quote.Text}");
            return quote;
        }
    }

    /// <summary>Changes a quote's text and game and saves. Its number, who added it and when stay the same.</summary>
    public Quote Update(int id, string text, string? game)
    {
        text = text.Trim();
        if (text.Length == 0) throw new StepException("Edit quote: a quote needs some text.");
        if (text.Length > MaxLength) throw new StepException($"Edit quote: {text.Length} characters is too long; the most is {MaxLength}.");
        lock (_gate)
        {
            var i = _quotes.FindIndex(q => q.Id == id);
            if (i < 0) throw new StepException($"Edit quote: there is no quote #{id} any more.");
            Writable("Edit quote");
            var quote = _quotes[i] with { Text = text, Game = Blank(game) };
            _quotes[i] = quote;
            Save();
            _activity.Info("quotes", $"Quote #{id} changed: {quote.Text}");
            return quote;
        }
    }

    /// <summary>Why quotes cannot change right now (the file could not be read), or null.</summary>
    public string? Problem => _broken;

    void Writable(string title)
    {
        if (_broken is not null) throw new StepException($"{title}: {_broken}");
    }

    void Save()
    {
        AtomicFile.WriteJson(_path, _quotes);
        try { Changed?.Invoke(); } catch { }
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
