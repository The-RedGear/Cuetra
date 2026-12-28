using System.Globalization;
using System.Text.Json;

namespace Cuetra.Tips;

/// <summary>One tip as the service sent it. Amount keeps the digits it came with, so 5.00 stays 5.00 and never goes through a double.</summary>
/// <param name="Id">The service's own id for the tip, the same however often it is sent.</param>
/// <param name="Formatted">The amount the way the service shows it, like $5.00.</param>
public sealed record Tip(string Id, string From, decimal Amount, string Currency, string Message, string Formatted, bool IsTest = false)
{
    /// <summary>The donor's picture, when the service sends one.</summary>
    public string Avatar { get; init; } = "";

    /// <summary>"Ava, 5.00 USD".</summary>
    public string Line => $"{From}, {Amount.ToString(CultureInfo.InvariantCulture)} {Currency}".TrimEnd();
}

/// <summary>Reads fields from what the tip services send, without trusting that they are there or have the type the docs say.</summary>
static class TipJson
{
    public static string Text(this JsonElement e, params string[] path)
    {
        foreach (var name in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e)) return "";
        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString() ?? "",
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => e.GetRawText(),
            _ => "",
        };
    }

    public static bool IsTrue(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>
    /// The amount from its own digits, whether it came as a number or as text. Only plain digits with a decimal
    /// point count: "1,50" could be one and a half or a hundred and fifty, so it is refused instead of guessed.
    /// </summary>
    public static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out amount);
}
