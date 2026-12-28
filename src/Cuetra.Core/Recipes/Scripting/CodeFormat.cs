using System.Text;

namespace Cuetra.Core.Recipes.Scripting;

/// <summary>
/// Format Document for code steps. C# goes through Roslyn's formatter in the C# runner. Python is
/// tidied here without changing what it does: indentation becomes 4 spaces a level, tabs become
/// spaces, spaces at line ends go, and runs of blank lines shrink to two. Text inside strings and
/// lines that continue an open bracket keep their shape.
/// </summary>
public static class CodeFormat
{
    public static async Task<string> CSharpAsync(string code, Func<string?>? find = null, CancellationToken ct = default) =>
        await CSharpWorker.AskAsync("format", code, find, ct).ConfigureAwait(false);

    public static string Python(string code)
    {
        var lines = code.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var output = new List<string>();
        var widths = new Stack<int>();
        widths.Push(0);
        var inString = (string?)null;   // the open triple quote, while inside one
        var brackets = 0;               // open ( [ { carried to the next line
        var continued = false;          // the last line ended with a backslash
        var shift = 0;                  // how far the current logical line moved, for its continuation lines
        var blank = 0;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (inString is not null || brackets > 0 || continued)
            {
                // Inside a string: exactly as written. A continuation: moved with its first line.
                var keep = inString is not null ? raw : Shift(ExpandTabs(line), shift);
                output.Add(keep);
                Scan(line, ref inString, ref brackets, out continued);
                blank = 0;
                continue;
            }
            if (line.Trim().Length == 0)
            {
                if (++blank <= 2) output.Add("");
                continue;
            }
            blank = 0;

            var expanded = ExpandTabs(line);
            var width = expanded.Length - expanded.TrimStart().Length;
            if (width > widths.Peek()) widths.Push(width);
            else
            {
                while (widths.Count > 1 && widths.Peek() > width) widths.Pop();
                if (widths.Peek() != width) widths.Push(width); // uneven dedent: kept as its own level
            }
            var level = widths.Count - 1;
            shift = level * 4 - width;
            output.Add(new string(' ', level * 4) + expanded.TrimStart());
            Scan(line, ref inString, ref brackets, out continued);
        }

        while (output.Count > 0 && output[^1].Length == 0) output.RemoveAt(output.Count - 1);
        return string.Join("\n", output) + "\n";
    }

    static string ExpandTabs(string line)
    {
        var lead = line.Length - line.TrimStart(' ', '\t').Length;
        var width = 0;
        for (var i = 0; i < lead; i++) width = line[i] == '\t' ? (width / 8 + 1) * 8 : width + 1;
        return new string(' ', width) + line[lead..];
    }

    static string Shift(string line, int by)
    {
        if (by == 0 || line.Trim().Length == 0) return line.TrimEnd();
        var lead = line.Length - line.TrimStart().Length;
        return new string(' ', Math.Max(0, lead + by)) + line.TrimStart();
    }

    /// <summary>Follows strings, comments and brackets across one line.</summary>
    static void Scan(string line, ref string? inString, ref int brackets, out bool continued)
    {
        var i = 0;
        while (i < line.Length)
        {
            if (inString is not null)
            {
                if (line[i] == '\\') { i += 2; continue; }
                if (string.CompareOrdinal(line, i, inString, 0, 3) == 0) { i += 3; inString = null; continue; }
                i++;
                continue;
            }
            var c = line[i];
            if (c == '#') break;
            if (c is '"' or '\'')
            {
                var triple = new string(c, 3);
                if (string.CompareOrdinal(line, i, triple, 0, 3) == 0) { inString = triple; i += 3; continue; }
                i++;
                while (i < line.Length && line[i] != c) i += line[i] == '\\' ? 2 : 1;
                i++;
                continue;
            }
            if (c is '(' or '[' or '{') brackets++;
            else if (c is ')' or ']' or '}') brackets = Math.Max(0, brackets - 1);
            i++;
        }
        continued = inString is null && line.EndsWith('\\');
    }
}
