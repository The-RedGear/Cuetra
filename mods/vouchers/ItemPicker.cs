// The "find something and press +" picker shared by the prize pool (Vouchers page) and the item
// sales (Discounts page): a live search, tabs for Commands, Rewards, Recipes and Tags with how many
// match, and a list with + or a settings icon. Each page gives its own button prefix, so the two
// pickers keep their own open tab and search words.

public static class Kinds
{
    public const string Command = "command", Reward = "reward", Recipe = "recipe", Tag = "tag";
    public static readonly string[] All = { Command, Reward, Recipe, Tag };
    public static string Label(string kind) => kind switch { Command => "Command", Reward => "Reward", Recipe => "Recipe", Tag => "Tag", _ => kind };
    public static string TabLabel(string kind) => kind switch { Command => "Commands", Reward => "Rewards", Recipe => "Recipes", _ => "Tags" };
    public static string Key(string kind, string name) => kind + "|" + name;

    /// <summary>"kind|name" from a button back into its parts. Throws when it is not one of the four kinds.</summary>
    public static (string Kind, string Name) Parse(string? key, string what)
    {
        var parts = (key ?? "").Split('|', 2);
        if (parts.Length < 2 || !All.Contains(parts[0]) || parts[1].Trim().Length == 0) throw new ModFailed($"that is not something {what} can hold.");
        return (parts[0], parts[1]);
    }
}

/// <summary>What the show has right now, read once per page draw or step.</summary>
public sealed record LibraryNow(List<LibraryCommand> Commands, List<LibraryReward> Rewards, List<LibraryRecipe> Recipes, List<string> Tags)
{
    public static LibraryNow Read(ModShow show) => new(show.Commands().ToList(), show.Rewards().ToList(), show.Recipes().ToList(), show.Tags().ToList());

    public static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The item names a pick stands for now, named the way Use voucher and Price with discount expect them:
    /// the command (!spin), the reward or the recipe; a tag is every reward that has it. Empty when it is gone.
    /// </summary>
    public List<string> ItemsFor(string kind, string name) => kind switch
    {
        Kinds.Command => Commands.Where(c => Same(c.Command, name)).Select(c => c.Command).Take(1).ToList(),
        Kinds.Reward => Rewards.Where(r => Same(r.Name, name)).Select(r => r.Name).Take(1).ToList(),
        Kinds.Recipe => Recipes.Where(r => Same(r.Name, name)).Select(r => r.Name).Take(1).ToList(),
        Kinds.Tag => Rewards.Where(r => r.Tags.Any(t => Same(t, name))).Select(r => r.Name).ToList(),
        _ => new List<string>(),
    };

    public string TagRewards(string tag)
    {
        var n = Rewards.Count(r => r.Tags.Any(t => Same(t, tag)));
        return n == 0 ? "No rewards have it yet" : n == 1 ? "1 reward" : $"{n} rewards";
    }
}

public sealed class ItemPicker
{
    readonly string _prefix;
    readonly string _what;
    string _tab = Kinds.Command;
    string _words = "";

    /// <param name="prefix">Starts every button's action, like "pool" for pool-add, pool-edit, pool-tab and pool-search.</param>
    /// <param name="what">What the picks go into, for messages, like "the prize pool".</param>
    public ItemPicker(string prefix, string what)
    {
        _prefix = prefix;
        _what = what;
    }

    public string AddAction => _prefix + "-add";
    public string EditAction => _prefix + "-edit";

    bool Matches(string text) => _words.Length == 0 || text.Contains(_words, StringComparison.OrdinalIgnoreCase);

    int CountFor(string kind, LibraryNow lib) => kind switch
    {
        Kinds.Command => lib.Commands.Count(c => Matches(c.Command)),
        Kinds.Reward => lib.Rewards.Count(r => Matches(r.Name)),
        Kinds.Recipe => lib.Recipes.Count(r => Matches(r.Name)),
        _ => lib.Tags.Count(Matches),
    };

    IEnumerable<(string Name, string About)> Rows(LibraryNow lib) => _tab switch
    {
        Kinds.Command => lib.Commands.Select(c => (c.Command, "Runs " + c.Recipe + (c.Enabled ? "" : " (off)"))),
        Kinds.Reward => lib.Rewards.Select(r => (r.Name,
            string.Join(" | ", new[] { r.Cost is { } cost ? $"{cost} {r.Currency}" : null, r.Tags.Count > 0 ? string.Join(", ", r.Tags) : null }.Where(x => x is not null)))),
        Kinds.Recipe => lib.Recipes.Select(r => (r.Name, r.Trigger)),
        _ => lib.Tags.Select(t => (t, lib.TagRewards(t))),
    };

    /// <summary>
    /// Draws the search, the tabs and the list. chosen holds the "kind|name" keys already picked: those rows
    /// show chosenLabel and a settings icon (EditAction) instead of + (AddAction).
    /// </summary>
    public void Draw(Page side, string title, LibraryNow lib, ISet<string> chosen, string chosenLabel)
    {
        // Searching from a tab with nothing that matches shows the first tab that has something.
        if (_words.Length > 0 && CountFor(_tab, lib) == 0 && Kinds.All.FirstOrDefault(k => CountFor(k, lib) > 0) is { } better) _tab = better;
        side.Search("words", _prefix + "-search", _words, hint: "Search commands, rewards, recipes and tags", title: title, live: true);
        side.Tabs(_prefix + "-tab", _tab, Kinds.All.Select(k => (k, $"{Kinds.TabLabel(k)} {CountFor(k, lib)}")).ToArray());
        var list = side.List().Empty(_words.Length == 0
            ? $"You have no {Kinds.TabLabel(_tab).ToLowerInvariant()} yet."
            : $"No {Kinds.TabLabel(_tab).ToLowerInvariant()} match \"{_words}\".");
        foreach (var (name, about) in Rows(lib).Where(r => Matches(r.Name)))
        {
            var key = Kinds.Key(_tab, name);
            var added = chosen.Contains(key);
            list.Item(name, about.Length > 0 ? about : null, added ? chosenLabel : null, current: added)
                .With(added
                    ? new Button(EditAction, "Change " + name, key, Icon: "settings")
                    : new Button(AddAction, $"Add {name} to {_what}", key, Icon: "add"));
        }
    }

    /// <summary>The tab and search buttons. Returns "" (redraw) when it was one of them, null otherwise.</summary>
    public string? OnNavigate(PageCall call)
    {
        if (call.Action == _prefix + "-tab")
        {
            if (Kinds.All.Contains(call.Arg)) _tab = call.Arg!;
            return "";
        }
        if (call.Action == _prefix + "-search")
        {
            _words = call.Value("words");
            return "";
        }
        return null;
    }
}
