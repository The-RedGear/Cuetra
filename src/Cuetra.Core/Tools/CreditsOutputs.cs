using System.Globalization;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>
/// Shows the credits outside Cuetra, every way a creator might want them:
/// <list type="bullet">
/// <item>OBS Text sources: Overlays/Text/credits.txt (one name a line, under section headings, for a
/// scrolling Text source), credits-line.txt (all on one line, for a ticker) and credits-&lt;section&gt;.txt
/// (one section's names, one a line). Rewritten a moment after a change, not on every chat message.</item>
/// <item>Your own browser sources: a "credits" event with every section after each change, a
/// "credits.added" event for each new name, and /credits.json for a page that just opened.</item>
/// </list>
/// </summary>
public sealed class CreditsOutputs : IDisposable
{
    readonly CreditsService _credits;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly Timer _timer;
    readonly object _gate = new();
    readonly HashSet<string> _written = new(StringComparer.OrdinalIgnoreCase);
    bool _warned, _disposed;

    public string TextFolder { get; }

    /// <summary>How long after a change the text files are rewritten, so a busy chat does not rewrite them on every message.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(750);

    public CreditsOutputs(CreditsService credits, AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        _credits = credits;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        _timer = new Timer(_ => { try { WriteTexts(); } catch (Exception ex) { _activity.Error("credits", $"Credits text files failed: {ex.Message}"); } });
        overlay.CreditsState = () => Payload();
        credits.Changed += OnChanged;
        credits.Added += OnAdded;
        // Write them once at start, so the files are there to pick in OBS before anyone shows up.
        if (credits.WriteTextFiles) _timer.Change(Delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>What /credits.json, the "credits" event and the "credits.roll" event carry.</summary>
    public object Payload()
    {
        var sections = _credits.Sections();
        var look = _credits.Look;
        return new
        {
            look = new { title = look.Title, size = look.Size, speed = look.Speed, loop = look.Loop, wait = look.Wait },
            startedAt = _credits.StartedAt.ToUnixTimeMilliseconds(),
            count = sections.Sum(s => s.Entries.Count),
            sections = sections.Select(c => new
            {
                key = c.Key, title = c.Title, amountWord = c.AmountWord, count = c.Entries.Count,
                entries = c.Entries.Select(e => new { name = e.Name, amount = e.Amount, platform = e.Platform }),
            }).ToList(),
        };
    }

    void OnChanged()
    {
        _overlay.Send("credits", Payload());
        if (_credits.WriteTextFiles) _timer.Change(Delay, Timeout.InfiniteTimeSpan);
    }

    void OnAdded(string key, CreditEntry entry)
    {
        var title = CreditsService.BuiltIn.FirstOrDefault(b => b.Key == key).Title ?? key;
        _overlay.Send("credits.added", new { section = key, title, name = entry.Name, amount = entry.Amount, platform = entry.Platform });
    }

    /// <summary>A section's text file name: credits-cheers.txt, or credits-artists.txt for a recipe's own section.</summary>
    public static string FileFor(string key)
    {
        var slug = new string(key.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return $"credits-{(slug.Length == 0 ? "section" : slug)}.txt";
    }

    static string Line(CreditEntry e, string? word) =>
        word is not null && e.Amount > 0 ? $"{e.Name} ({e.Amount.ToString("N0", CultureInfo.InvariantCulture)} {word})" : e.Name;

    /// <summary>Writes every credits text file now. Sections that emptied get an empty file, so OBS shows nothing rather than old names.</summary>
    public void WriteTexts()
    {
        if (!_credits.WriteTextFiles) return;
        var sections = _credits.Sections();
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var all = new StringBuilder();
        foreach (var s in sections)
        {
            if (all.Length > 0) all.AppendLine();
            all.AppendLine(s.Title);
            foreach (var e in s.Entries) all.AppendLine(Line(e, s.AmountWord));
        }
        files["credits.txt"] = all.ToString();
        files["credits-line.txt"] = string.Join("   |   ", sections.Select(s => $"{s.Title}: {string.Join(", ", s.Entries.Select(e => Line(e, s.AmountWord)))}"));
        foreach (var (key, _, _) in CreditsService.BuiltIn) files[FileFor(key)] = "";
        foreach (var s in sections) files[FileFor(s.Key)] = string.Join(Environment.NewLine, s.Entries.Select(e => Line(e, s.AmountWord)));

        lock (_gate)
        {
            if (_disposed) return;   // the show closed: its folder may be on its way somewhere else
            try
            {
                Directory.CreateDirectory(TextFolder);
                foreach (var (name, text) in files)
                {
                    AtomicFile.WriteAllText(Path.Combine(TextFolder, name), text);
                    _written.Add(name);
                }
                // A recipe's own section that is gone now (after Clear): empty its file too.
                foreach (var old in _written.Where(n => !files.ContainsKey(n)).ToList())
                {
                    AtomicFile.WriteAllText(Path.Combine(TextFolder, old), "");
                    _written.Remove(old);
                }
                _warned = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!_warned) _activity.Warn("credits", $"Could not write the credits text files in Overlays/Text for OBS: {ex.Message}. Trying again on the next change.");
                _warned = true;
            }
        }
    }

    public void Dispose()
    {
        _credits.Changed -= OnChanged;
        _credits.Added -= OnAdded;
        _timer.Dispose();
        // A write already running finishes first, and none starts after: a closed show's folder stays as it was left.
        lock (_gate) _disposed = true;
    }
}
