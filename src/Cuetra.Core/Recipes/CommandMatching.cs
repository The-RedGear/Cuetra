using System.Text.RegularExpressions;

namespace Cuetra.Core.Recipes;

public enum CommandMode { Basic, Regex }
public enum CommandLocation { Start, Exact, Anywhere }

public static class CommandMatching
{
    internal record struct Hit(string Command, string Input);
    static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(50);

    static string Pattern(Trigger t, string pattern) => t.Location switch
    {
        CommandLocation.Start => @"\A(?:" + pattern + ")",
        CommandLocation.Exact => @"\A(?:" + pattern + @")\z",
        _ => pattern
    };

    static RegexOptions Options(Trigger t) => RegexOptions.CultureInvariant |
        (t.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);

    public static string? Validate(Trigger t)
    {
        if (!Enum.IsDefined(t.Mode) || !Enum.IsDefined(t.Location)) return "Choose a valid command mode and location.";
        foreach (var word in (t.Aliases ?? new()).Prepend(t.Command))
        {
            if (string.IsNullOrWhiteSpace(word)) return "Enter a command and remove blank aliases.";
            if (t.Mode == CommandMode.Basic)
            {
                if (word.Contains('\n') || word.Contains('\r') || word.Contains('\t')) return "Put each command on its own line.";
                continue;
            }
            if (word.Length > 512) return "Keep each command regex under 513 characters.";
            try { _ = new Regex(Pattern(t, word), Options(t), Timeout); }
            catch (ArgumentException ex) { return "Invalid command regex: " + ex.Message; }
        }
        return null;
    }

    /// <summary>For the command editor's tester: what a chat line would match, and the rest of the line (%rawInput%). Null: no match.</summary>
    public static (string Command, string Input)? Test(Trigger t, string text) => Find(t, text) is { } hit ? (hit.Command, hit.Input) : null;

    internal static Hit? Find(Trigger t, string text)
    {
        var message = text.Trim();
        var comparison = t.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var word in (t.Aliases ?? new()).Prepend(t.Command))
        {
            if (string.IsNullOrWhiteSpace(word)) continue;
            if (t.Mode == CommandMode.Regex)
            {
                if (word.Length > 512) continue;
                try
                {
                    var m = Regex.Match(message, Pattern(t, word), Options(t), Timeout);
                    if (m.Length > 0) return new(m.Value, message[(m.Index + m.Length)..].Trim());
                }
                catch (RegexMatchTimeoutException) { return null; }
                catch (ArgumentException) { return null; }
                continue;
            }
            var index = t.Location == CommandLocation.Anywhere ? message.IndexOf(word, comparison) : 0;
            if (index < 0 || !message.AsSpan(index).StartsWith(word, comparison)) continue;
            var end = index + word.Length;
            if (t.Location == CommandLocation.Exact && end != message.Length) continue;
            if (t.Location == CommandLocation.Start && end < message.Length && !char.IsWhiteSpace(message[end])) continue;
            return new(message[index..end], message[end..].Trim());
        }
        return null;
    }
}
