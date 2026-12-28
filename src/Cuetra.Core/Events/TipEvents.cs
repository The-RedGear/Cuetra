namespace Cuetra.Core.Events;

/// <summary>
/// The shape of a tip on the bus, the same live and in Simulate. A donor is a name typed on a tip page, not a
/// viewer from a chat platform, so there is no Actor: nothing lands in a viewer's points, history or roles.
/// The name is in %user% and the message in %message%, next to each service's Streamer.bot names.
/// </summary>
public static class TipEvents
{
    public const string StreamElements = "streamelements";
    public const string StreamElementsTip = "tip";
    public const string Streamlabs = "streamlabs";
    public const string StreamlabsDonation = "donation";

    public static bool Is(string? source, string? type) =>
        Same(source, StreamElements) && Same(type, StreamElementsTip) || Same(source, Streamlabs) && Same(type, StreamlabsDonation);

    /// <summary>"Ava, 5.00 USD" for a tip, null for any other event.</summary>
    public static string? Line(ShowEvent ev)
    {
        if (!Is(ev.Source, ev.Type)) return null;
        string Data(string key) => Convert.ToString(ev.Data.GetValueOrDefault(key), System.Globalization.CultureInfo.InvariantCulture) ?? "";
        var own = Same(ev.Source, StreamElements) ? "tip" : "donation";
        return $"{Data("user")}, {Data(own + "Amount")} {Data(own + "Currency")}".Trim();
    }

    static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static ShowEvent ForStreamElements(string from, string avatar, decimal amount, string currency, string message, bool simulated = false) => new()
    {
        Source = StreamElements, Type = StreamElementsTip, Text = message, Simulated = simulated,
        Data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["user"] = from, ["tipUsername"] = from, ["tipAvatar"] = avatar, ["tipAmount"] = amount, ["tipCurrency"] = currency, ["tipMessage"] = message,
        },
    };

    public static ShowEvent ForStreamlabs(string from, decimal amount, string currency, string formatted, string message, bool isTest, bool simulated = false) => new()
    {
        Source = Streamlabs, Type = StreamlabsDonation, Text = message, Simulated = simulated,
        Data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["user"] = from, ["donationFrom"] = from, ["donationAmount"] = amount, ["donationCurrency"] = currency,
            ["donationFormattedAmount"] = formatted, ["donationMessage"] = message, ["isTest"] = isTest,
        },
    };

    /// <summary>A sample tip of 5.00 USD for Simulate. A scenario's own values replace the sample ones.</summary>
    internal static ShowEvent Sample(string source, string? user, string? message, IReadOnlyDictionary<string, object?>? own = null)
    {
        var name = Same(source, StreamElements) ? "tipUsername" : "donationFrom";
        var from = own?.GetValueOrDefault(name)?.ToString() is { Length: > 0 } typed ? typed : string.IsNullOrWhiteSpace(user) ? "Tester" : user.Trim();
        var text = own?.GetValueOrDefault(Same(source, StreamElements) ? "tipMessage" : "donationMessage")?.ToString() ?? message ?? "Great stream!";
        var ev = Same(source, StreamElements)
            ? ForStreamElements(from, "", 5.00m, "USD", text, simulated: true)
            : ForStreamlabs(from, 5.00m, "USD", "$5.00", text, isTest: false, simulated: true);
        if (own is null || own.Count == 0) return ev;
        var data = new Dictionary<string, object?>(ev.Data, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in own) data[k] = v;
        if (data.ContainsKey("donationFormattedAmount") && !own.ContainsKey("donationFormattedAmount") && (own.ContainsKey("donationAmount") || own.ContainsKey("donationCurrency")))
            data["donationFormattedAmount"] = $"{data["donationAmount"]} {data["donationCurrency"]}".Trim();
        return ev with { Data = data };
    }
}
