using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cuetra.Presentation;

/// <summary>
/// Counts the numbers in a piece of text from their old values to their new ones, so "3 / 15 subs"
/// becomes "4 / 15 subs" by counting instead of jumping. Only the numbers change: when the words
/// around them differ, or there are no numbers, the new text shows at once.
/// </summary>
public sealed partial class NumberRoll
{
    /// <summary>How long a count takes. The same as a goal bar filling, so the number and the bar land together.</summary>
    public static readonly TimeSpan Time = TimeSpan.FromMilliseconds(600);

    readonly string[] _words;
    readonly Number[] _from, _to;

    NumberRoll(string[] words, Number[] from, Number[] to) => (_words, _from, _to) = (words, from, to);

    /// <summary>
    /// A count from <paramref name="from"/> to <paramref name="to"/>, or null when there is nothing to count:
    /// either side empty, no number changed, or the words around the numbers changed.
    /// </summary>
    public static NumberRoll? Plan(string? from, string? to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) return null;
        var (oldWords, oldNumbers) = Split(from);
        var (newWords, newNumbers) = Split(to);
        if (newNumbers.Length == 0 || oldNumbers.Length != newNumbers.Length || !oldWords.SequenceEqual(newWords)) return null;
        if (oldNumbers.Zip(newNumbers).All(p => p.First.Value == p.Second.Value)) return null;
        return new NumberRoll(newWords, oldNumbers, newNumbers);
    }

    /// <summary>The text at <paramref name="progress"/> (0 is the old text's numbers, 1 is exactly the new text).</summary>
    public string At(double progress)
    {
        // Held to 0..1: a number never counts past where it is going and back.
        var p = double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 1;
        var text = new StringBuilder(_words[0]);
        for (var i = 0; i < _to.Length; i++)
        {
            var to = _to[i];
            text.Append(p >= 1 ? to.Text : to.Format(_from[i].Value + (to.Value - _from[i].Value) * p));
            text.Append(_words[i + 1]);
        }
        return text.ToString();
    }

    // A number: optional minus, digits with optional thousands commas, optional decimals.
    [GeneratedRegex(@"-?\d{1,3}(?:,\d{3})+(?:\.\d+)?|-?\d+(?:\.\d+)?")]
    private static partial Regex NumberPattern();

    static (string[] Words, Number[] Numbers) Split(string text)
    {
        var words = new List<string>();
        var numbers = new List<Number>();
        var at = 0;
        foreach (Match m in NumberPattern().Matches(text))
        {
            words.Add(text[at..m.Index]);
            numbers.Add(Number.Parse(m.Value));
            at = m.Index + m.Length;
        }
        words.Add(text[at..]);
        return (words.ToArray(), numbers.ToArray());
    }

    readonly record struct Number(string Text, double Value, int Decimals, bool Commas)
    {
        public static Number Parse(string text)
        {
            var dot = text.IndexOf('.');
            return new(text, double.Parse(text.Replace(",", ""), CultureInfo.InvariantCulture),
                dot < 0 ? 0 : text.Length - dot - 1, text.Contains(','));
        }

        /// <summary>A value written the way this number is written: same decimals, commas if it has them.</summary>
        public string Format(double value)
        {
            var rounded = Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0) rounded = 0; // no "-0" on the way up from a negative
            return rounded.ToString((Commas ? "#,0" : "0") + (Decimals > 0 ? "." + new string('0', Decimals) : ""), CultureInfo.InvariantCulture);
        }
    }
}
