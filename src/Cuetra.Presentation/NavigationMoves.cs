namespace Cuetra.Presentation;

/// <summary>
/// Carries the pages hidden in Settings > Navigation over to the menu Cuetra has now. A page that moved
/// is hidden after the move only if it was hidden before, by its own switch or by its old place's switch,
/// so nobody loses a page and nobody gets back one they put away.
/// </summary>
public static class NavigationMoves
{
    /// <summary>The menu the keys below lead to. Preferences without a number are for menu 1.</summary>
    public const int Menu = 5;

    /// <summary>
    /// Menu 2 to 3: Goals and Ads moved from During the show into Activities, and Polls and predictions
    /// became two pages. Activities used to hold only polls, so its switch now goes to those two pages.
    /// </summary>
    public static List<string> ApplyMenu3(IEnumerable<string> hidden)
    {
        var after = new List<string>();
        foreach (var key in hidden.Select(k => k.Trim()).Where(k => k.Length > 0))
        {
            if (key.Equals("Activities", StringComparison.OrdinalIgnoreCase) || key.Equals("Activities/Polls and predictions", StringComparison.OrdinalIgnoreCase))
                after.AddRange(["Activities/Polls", "Activities/Predictions"]);
            else if (key.Equals("Goals", StringComparison.OrdinalIgnoreCase)) after.Add("Activities/Goals");
            else if (key.Equals("Ads", StringComparison.OrdinalIgnoreCase)) after.Add("Activities/Ads");
            else after.Add(key);
        }
        return after.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Menu 3 to 4: Overlays > Canvases is called Canvas now.</summary>
    public static List<string> ApplyMenu4(IEnumerable<string> hidden) =>
        hidden.Select(k => k.Trim()).Where(k => k.Length > 0)
            .Select(k => k.Equals("Overlays/Canvases", StringComparison.OrdinalIgnoreCase) ? "Overlays/Canvas" : k)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Menu 4 to 5: the Modes tab on Rewards is called Scenes now, and Tags moved to Modes > Tags. Stream modes got a place of their own, Modes, which starts shown.</summary>
    public static List<string> ApplyMenu5(IEnumerable<string> hidden) =>
        hidden.Select(k => k.Trim()).Where(k => k.Length > 0)
            .Select(k => k.Equals("Rewards/Modes", StringComparison.OrdinalIgnoreCase) ? "Rewards/Scenes"
                : k.Equals("Rewards/Tags", StringComparison.OrdinalIgnoreCase) ? "Modes/Tags" : k)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Where each page was, and where it is. Pages that stayed where they were are not listed.
    static readonly (string[] Was, string Now)[] Moves =
    {
        (["Viewers/Quotes"], "Commands/Quotes"),
        (["Viewers/Currencies"], "Rewards/Currencies"),
        (["Viewers/Spam filter"], "Moderation/Spam filter"),
        (["Viewers/Spam filter"], "Moderation/Word filter"),
        // Activities has one page, so its place carries the switch.
        (["Rewards/Polls and predictions"], "Activities"),
        (["Voice/Voice control"], "Controls/Voice control"),
        (["Voice/Viewers"], "Voice/Viewer voices"),
        // Voice services had a page and a card, each with its own switch. One of them showing is enough to keep it.
        (["Voice/Services", "Connections/Voice services"], "Connections/Voice services"),
        (["Connections/StreamElements tips"], "Connections/StreamElements"),
        (["Connections/MIDI"], "Controls/MIDI"),
        (["Connections/Stream Deck"], "Controls/Stream Deck"),
        (["Connections/Webhooks"], "Dev tools/Webhooks"),
        (["Connections/WebSocket server"], "Dev tools/WebSocket server"),
        (["Connections/HTTP server"], "Dev tools/HTTP server"),
        (["Connections/UDP server"], "Dev tools/UDP server"),
        (["Connections/Custom WebSockets"], "Dev tools/Custom WebSockets"),
        (["Settings/Console"], "Dev tools/Console"),
    };

    // Integrations was a tab with cards that also showed on the Overview, so hiding it hid no page.
    static readonly string[] Gone = ["Connections/Integrations", "Connections/Overview"];

    // The pages that already were in a place another page moved into.
    static readonly Dictionary<string, string[]> Residents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Commands"] = ["Commands/Commands"],
        ["Rewards"] = ["Rewards/Rewards", "Rewards/Modes", "Rewards/Tags", "Rewards/Power Up Rewards", "Rewards/Redemptions", "Rewards/Redeem in chat"],
        ["Overlays"] = ["Overlays/Workspace", "Overlays/Themes"],
    };

    static readonly string[] BecameWidgets = ["Overlays/Chat overlay", "Overlays/Credits", "Overlays/PNG Tuber", "Controls/Captions"];

    static string PlaceOf(string key) => key.Split('/')[0];

    /// <summary>The hidden keys of menu 1, as keys of the menu Cuetra has now.</summary>
    public static List<string> Apply(IEnumerable<string> hidden)
    {
        var before = hidden.Select(k => k.Trim()).Where(k => k.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Pages that became widgets on Overlays > Canvas: hiding them hides nothing now.
        before.ExceptWith(BecameWidgets);
        var after = new HashSet<string>(before, StringComparer.OrdinalIgnoreCase);
        foreach (var key in Moves.SelectMany(m => m.Was).Concat(Gone))
            if (key != "Settings/Chat settings") after.Remove(key);   // that page is still there

        // A page still in its old place is hidden along with it: only its own switch has to be carried over.
        bool WasHidden((string[] Was, string Now) move) =>
            move.Was.All(w => before.Contains(w) || PlaceOf(w) != PlaceOf(move.Now) && before.Contains(PlaceOf(w)));

        // First the pages that showed: when their new place is hidden, it comes back with the pages it had hidden one by one.
        foreach (var move in Moves.Where(m => !WasHidden(m)))
            if (Residents.TryGetValue(PlaceOf(move.Now), out var pages) && after.Remove(PlaceOf(move.Now)))
                after.UnionWith(pages);
        foreach (var move in Moves.Where(WasHidden))
            if (!after.Contains(PlaceOf(move.Now))) after.Add(move.Now);
        return after.ToList();
    }
}
