using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>
/// Request lists from every angle: /lists.json and the lists event for browser sources, and one text file per
/// list (Overlays/Text/list-requests.txt) with what is playing now and what waits, for an OBS Text source.
/// </summary>
public sealed class ListOutputs
{
    public const int TextLines = 10;
    readonly ShowTools _tools;
    readonly Recipes.Steps.AlertOverlay _overlay;
    readonly string _textFolder;
    readonly ActivityLog _activity;
    readonly Dictionary<string, string> _written = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    bool _warned;

    public ListOutputs(ShowTools tools, Recipes.Steps.AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        (_tools, _overlay, _textFolder, _activity) = (tools, overlay, textFolder, activity);
        overlay.ListsState = Payload;
        tools.Changed += Publish;
    }

    public static string FileFor(string list) => "list-" + new string(list.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()) + ".txt";

    /// <summary>What /lists.json and the lists event give. Names are part of the overlay format.</summary>
    public object Payload() => new
    {
        lists = _tools.Lists.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => new
        {
            name = l.Name,
            now = l.Picked is { } p ? new { text = p.Text, user = p.Viewer.Name } : null,
            items = l.Items.Select((i, n) => new { position = n + 1, text = i.Text, user = i.Viewer.Name, at = i.At }).ToList(),
        }).ToList(),
    };

    public static string TextFor(RequestList l)
    {
        var lines = new List<string>();
        if (l.Picked is { } p) lines.Add($"Now: {p.Text} ({p.Viewer.Name})");
        lines.AddRange(l.Items.Take(TextLines).Select((i, n) => $"{n + 1}. {i.Text} ({i.Viewer.Name})"));
        if (l.Items.Count > TextLines) lines.Add($"and {l.Items.Count - TextLines} more");
        return string.Join(Environment.NewLine, lines);
    }

    void Publish()
    {
        _overlay.Send("lists", Payload());
        lock (_gate)
        {
            try
            {
                foreach (var l in _tools.Lists)
                {
                    var file = FileFor(l.Name);
                    var text = TextFor(l);
                    if (_written.GetValueOrDefault(file) == text) continue;
                    Directory.CreateDirectory(_textFolder);
                    AtomicFile.WriteAllText(Path.Combine(_textFolder, file), text);
                    _written[file] = text;
                }
                _warned = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (_warned) return;
                _warned = true;
                _activity.Warn("tools", $"Could not write a request list's text file in Overlays/Text, so an OBS Text source there shows an old list: {ex.Message}");
            }
        }
    }
}
