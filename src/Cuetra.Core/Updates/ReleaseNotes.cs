using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Updates;

/// <summary>One line of a changelog as the updates window shows it. Text has no markdown marks.</summary>
public enum NoteKind { Heading, Paragraph, Bullet }

/// <summary>A changelog line ready to show. Display is the words a streamer reads.</summary>
public sealed record NoteLine(NoteKind Kind, string Text)
{
    public bool IsHeading => Kind == NoteKind.Heading;
    public bool IsBullet => Kind == NoteKind.Bullet;
    public string Display => Kind == NoteKind.Bullet ? "•  " + Text : Text;
}

/// <summary>
/// Release notes for GitHub and for the updates window. GitHub gets clean markdown it can render.
/// The window gets headings, bullets and paragraphs with the markdown marks taken off, so a
/// streamer never sees **stars**, # hashes or `backticks`.
/// </summary>
public static class ReleaseNotes
{
    static readonly Regex HtmlBreak = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex HtmlTag = new(@"</?[a-zA-Z][^>]*>", RegexOptions.CultureInvariant);
    static readonly Regex Image = new(@"!\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant);
    static readonly Regex Link = new(@"\[([^\]]+)\]\([^)]*\)", RegexOptions.CultureInvariant);
    static readonly Regex Bold = new(@"\*\*(.+?)\*\*|__(.+?)__", RegexOptions.CultureInvariant);
    static readonly Regex Italic = new(@"(?<!\*)\*(?!\*)(.+?)(?<!\*)\*(?!\*)", RegexOptions.CultureInvariant);
    static readonly Regex Code = new(@"`([^`]+)`", RegexOptions.CultureInvariant);
    static readonly Regex Heading = new(@"^\s{0,3}#{1,6}\s+(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex Bullet = new(@"^\s*(?:[-*+•]|\d+[.)])\s+(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex Rule = new(@"^\s{0,3}(?:-{3,}|\*{3,}|_{3,})\s*$", RegexOptions.CultureInvariant);
    static readonly Regex Fence = new(@"^\s*```", RegexOptions.CultureInvariant);
    static readonly Regex ManyBlanks = new(@"\n{3,}", RegexOptions.CultureInvariant);

    /// <summary>Markdown GitHub can render: headings, lists and bold, with HTML and broken marks removed.</summary>
    public static string ForGitHub(string? notes)
    {
        var text = Normalize(notes);
        if (text.Length == 0) return "What changed in this version.";
        var lines = new List<string>();
        var inFence = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (Fence.IsMatch(line))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence)
            {
                lines.Add(line);
                continue;
            }
            line = HtmlBreak.Replace(line, "\n");
            line = HtmlTag.Replace(line, "");
            line = WebUtility.HtmlDecode(line) ?? line;
            if (line.Contains('\n'))
            {
                foreach (var part in line.Split('\n')) lines.Add(CleanGitHubLine(part));
                continue;
            }
            lines.Add(CleanGitHubLine(line));
        }
        var joined = ManyBlanks.Replace(string.Join('\n', lines).Trim(), "\n\n");
        return joined.Length == 0 ? "What changed in this version." : joined;
    }

    /// <summary>The same notes as plain lines for the updates window. Markdown marks are gone.</summary>
    public static IReadOnlyList<NoteLine> ForApp(string? notes)
    {
        var github = ForGitHub(notes);
        var lines = new List<NoteLine>();
        var inFence = false;
        foreach (var raw in github.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (Fence.IsMatch(line)) { inFence = !inFence; continue; }
            if (inFence)
            {
                if (line.Trim().Length > 0) lines.Add(new NoteLine(NoteKind.Paragraph, line.Trim()));
                continue;
            }
            if (line.Trim().Length == 0 || Rule.IsMatch(line)) continue;
            var heading = Heading.Match(line);
            if (heading.Success)
            {
                var title = Plain(heading.Groups[1].Value);
                if (title.Length > 0) lines.Add(new NoteLine(NoteKind.Heading, title));
                continue;
            }
            var bullet = Bullet.Match(line);
            if (bullet.Success)
            {
                var item = Plain(bullet.Groups[1].Value);
                if (item.Length > 0) lines.Add(new NoteLine(NoteKind.Bullet, item));
                continue;
            }
            var paragraph = Plain(line);
            if (paragraph.Length > 0) lines.Add(new NoteLine(NoteKind.Paragraph, paragraph));
        }
        if (lines.Count == 0) lines.Add(new NoteLine(NoteKind.Paragraph, "No notes for this release."));
        return lines;
    }

    /// <summary>The updates window text, one line after another, with no markdown marks.</summary>
    public static string ToPlain(string? notes)
    {
        var sb = new StringBuilder();
        foreach (var line in ForApp(notes))
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line.Display);
        }
        return sb.ToString();
    }

    static string CleanGitHubLine(string line)
    {
        var trimmed = line.TrimEnd();
        if (trimmed.Length == 0) return "";
        if (Rule.IsMatch(trimmed)) return "";
        var bullet = Bullet.Match(trimmed);
        if (bullet.Success) return "- " + bullet.Groups[1].Value.Trim();
        var heading = Heading.Match(trimmed);
        if (heading.Success) return "## " + heading.Groups[1].Value.Trim().TrimEnd('#').Trim();
        return trimmed.Trim();
    }

    static string Plain(string text)
    {
        var s = text.Trim();
        s = Image.Replace(s, m => m.Groups[1].Value.Trim());
        s = Link.Replace(s, m => m.Groups[1].Value.Trim());
        s = Code.Replace(s, m => m.Groups[1].Value);
        s = Bold.Replace(s, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        s = Italic.Replace(s, m => m.Groups[1].Value);
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        s = HtmlTag.Replace(s, "");
        s = WebUtility.HtmlDecode(s) ?? s;
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    static string Normalize(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "";
        return notes.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }
}
