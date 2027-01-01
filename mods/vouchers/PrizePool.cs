// The prize pool: which commands, rewards, recipes and reward tags viewers can win a voucher or a
// discount coupon for, like Gearworks' wheel spin. Give a prize from the pool picks one by weight.
// A tag means any reward with that tag, picked at random when it is won. The won item is named the
// way Use voucher and Price with discount expect it: the command (!spin), the reward or the recipe.

public sealed class PrizePool
{
    const string PoolFile = "pool";
    public const int MaxEntries = 100;

    readonly ModShow _show;
    readonly VouchersMod _vouchers;
    readonly Discounts _discounts;
    readonly Random _random = new();

    public PrizePool(ModShow show, VouchersMod vouchers, Discounts discounts)
    {
        _show = show;
        _vouchers = vouchers;
        _discounts = discounts;
    }

    // ------------------------------------------------------------------ data

    public static class Kinds
    {
        public const string Command = "command", Reward = "reward", Recipe = "recipe", Tag = "tag";
        public static readonly string[] All = { Command, Reward, Recipe, Tag };
        public static string Label(string kind) => kind switch { Command => "Command", Reward => "Reward", Recipe => "Recipe", Tag => "Tag", _ => kind };
    }

    public static class Gives
    {
        public const string Either = "either", Voucher = "voucher", Discount = "discount";
        public static readonly string[] Labels = { "Voucher or discount", "Voucher only", "Discount only" };
        public static string Label(string gives) => gives switch { Voucher => Labels[1], Discount => Labels[2], _ => Labels[0] };
        public static string FromLabel(string label) =>
            label == Labels[1] ? Voucher : label == Labels[2] ? Discount : label == Labels[0] || label.Length == 0 ? Either
            : throw new ModFailed($"Gives is one of: {string.Join(", ", Labels)}.");
    }

    public sealed class Entry
    {
        /// <summary>command, reward, recipe or tag.</summary>
        public string Kind { get; set; } = Kinds.Command;
        public string Name { get; set; } = "";
        public int Weight { get; set; } = 1;
        /// <summary>either, voucher or discount.</summary>
        public string Gives { get; set; } = PrizePool.Gives.Either;
        public int MinPercent { get; set; } = 10;
        public int MaxPercent { get; set; } = 50;
    }

    public sealed class Pool
    {
        public List<Entry> Entries { get; set; } = new();
        /// <summary>How long a coupon from the pool lasts once the viewer first uses it, in minutes (1 to 30).</summary>
        public int CouponMinutes { get; set; } = 12;
    }

    public Pool Load() => _show.Data.Load<Pool>(PoolFile);
    void Save(Pool pool) => _show.Data.Save(PoolFile, pool);

    static string Label(Entry e) => $"{Kinds.Label(e.Kind)}: {e.Name}";

    // ------------------------------------------------------------------ picking

    /// <summary>
    /// The items an entry can give right now: itself, or for a tag every reward that has it. Empty when
    /// the thing is gone from the library, so it is left out of the pick.
    /// </summary>
    List<string> ItemsFor(Entry e, LibraryNow lib) => e.Kind switch
    {
        Kinds.Command => lib.Commands.Where(c => Same(c, e.Name)).Take(1).ToList(),
        Kinds.Reward => lib.Rewards.Where(r => Same(r.Name, e.Name)).Select(r => r.Name).Take(1).ToList(),
        Kinds.Recipe => lib.Recipes.Where(r => Same(r, e.Name)).Take(1).ToList(),
        Kinds.Tag => lib.Rewards.Where(r => r.Tags.Any(t => Same(t, e.Name))).Select(r => r.Name).ToList(),
        _ => new List<string>(),
    };

    sealed record LibraryNow(List<string> Commands, List<LibraryReward> Rewards, List<string> Recipes);

    LibraryNow ReadLibrary() => new(
        _show.Commands().Select(c => c.Command).ToList(),
        _show.Rewards().ToList(),
        _show.Recipes().Select(r => r.Name).ToList());

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>A prize: what kind (voucher or discount), for which item, and how much off (100 for a voucher).</summary>
    public sealed record Prize(string Kind, string Item, int Percent, Entry From);

    /// <summary>Picks an entry by weight, then an item and a percent in its range. Throws when nothing can be won.</summary>
    public Prize Pick(Pool pool)
    {
        var lib = ReadLibrary();
        var ready = new List<(Entry Entry, List<string> Items)>();
        foreach (var e in pool.Entries.Where(e => e.Weight > 0))
        {
            var items = ItemsFor(e, lib);
            if (items.Count == 0)
                _show.Warn(e.Kind == Kinds.Tag
                    ? $"Prize pool: no reward has the tag {e.Name} now, so it was left out of the pick. Put the tag on a reward, or remove it from the pool on the Vouchers page."
                    : $"Prize pool: there is no {Kinds.Label(e.Kind).ToLowerInvariant()} called {e.Name} now, so it was left out of the pick. Remove it from the pool on the Vouchers page.");
            else ready.Add((e, items));
        }
        if (ready.Count == 0)
            throw new ModFailed(pool.Entries.Count == 0
                ? "the prize pool is empty. Add prizes in the Prize pool panel on the Vouchers page."
                : "nothing in the prize pool can be won right now. Check the Prize pool panel on the Vouchers page.");

        var roll = _random.Next(ready.Sum(r => r.Entry.Weight));
        var pick = ready[^1];
        foreach (var r in ready)
        {
            if (roll < r.Entry.Weight) { pick = r; break; }
            roll -= r.Entry.Weight;
        }
        var item = pick.Items[_random.Next(pick.Items.Count)];
        var kind = pick.Entry.Gives switch
        {
            Gives.Voucher => "voucher",
            Gives.Discount => "discount",
            _ => _random.Next(2) == 0 ? "voucher" : "discount",
        };
        var (min, max) = Range(pick.Entry);
        return new Prize(kind, item, kind == "voucher" ? 100 : _random.Next(min, max + 1), pick.Entry);
    }

    static (int Min, int Max) Range(Entry e)
    {
        var min = Math.Clamp(e.MinPercent, 1, 90);
        var max = Math.Clamp(e.MaxPercent, 1, 90);
        return min <= max ? (min, max) : (max, min);
    }

    // ------------------------------------------------------------------ the step

    public void GivePrize(StepCall step, Viewer viewer)
    {
        var pool = Load();
        var prize = Pick(pool);
        var kind = prize.Kind;
        var percent = prize.Percent;
        var announce = step.Switch("announce", true);
        var minutes = Math.Clamp(pool.CouponMinutes, 1, 30);

        if (kind == "voucher" && !_vouchers.GiveOne(viewer, prize.Item, out var total, out var max))
        {
            if (prize.From.Gives == Gives.Either)
            {
                // A full viewer still wins something: the discount side of the same prize.
                kind = "discount";
                var (min, top) = Range(prize.From);
                percent = _random.Next(min, top + 1);
            }
            else
            {
                kind = "voided";
                if (announce) _show.Say($"@{viewer.Login}, you won a {prize.Item} voucher, but it was voided because you already hold {total}/{max}.");
            }
        }
        var couponMinutes = minutes;
        if (kind == "discount")
        {
            var coupon = _discounts.GiveTo(viewer, prize.Item, percent, minutes);
            percent = coupon.Percent;
            couponMinutes = coupon.Minutes;
        }

        // The prize is given and its variables set before chat hears it, so a chat problem never loses them.
        step.Set("prizeKind", kind);
        step.Set("prizeItem", prize.Item);
        step.Set("prizePercent", kind == "voided" ? 0 : percent);
        if (announce && kind == "discount") _show.Say($"{viewer.Login} won {percent}% off {prize.Item}! It starts the first time you use it and lasts {couponMinutes}m.");
        else if (announce && kind == "voucher") _show.Say($"{viewer.Login} won a free {prize.Item} voucher!");
    }

    // ------------------------------------------------------------------ the panel

    // What the panel shows now: the open tab, the search words and the prize being changed. Kept
    // while the mod runs, so a redraw after a button stays where the streamer was.
    string _tab = Kinds.Command;
    string _words = "";
    string? _editing;

    static string Key(string kind, string name) => kind + "|" + name;
    static string Key(Entry e) => Key(e.Kind, e.Name);

    static string TabLabel(string kind) => kind switch
    {
        Kinds.Command => "Commands", Kinds.Reward => "Rewards", Kinds.Recipe => "Recipes", _ => "Tags",
    };

    static string GivesText(Entry e)
    {
        var (min, max) = Range(e);
        var off = min == max ? $"{min}% off" : $"{min}-{max}% off";
        return e.Gives switch { Gives.Voucher => "Voucher", Gives.Discount => off, _ => "Voucher or " + off };
    }

    static string PercentText(Entry e)
    {
        var (min, max) = Range(e);
        return min == max ? min.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{min}-{max}";
    }

    /// <summary>One thing from the library in a tab: its name, a line about it, and what it is called in the pool.</summary>
    sealed record Pickable(string Kind, string Name, string About);

    List<Pickable> Pickables(LibraryNow lib) => _tab switch
    {
        Kinds.Command => _show.Commands().Select(c => new Pickable(Kinds.Command, c.Command, "Runs " + c.Recipe + (c.Enabled ? "" : " (off)"))).ToList(),
        Kinds.Reward => lib.Rewards.Select(r => new Pickable(Kinds.Reward, r.Name,
            string.Join(" | ", new[] { r.Cost is { } cost ? $"{cost} {r.Currency}" : null, r.Tags.Count > 0 ? string.Join(", ", r.Tags) : null }.Where(x => x is not null)))).ToList(),
        Kinds.Recipe => _show.Recipes().Select(r => new Pickable(Kinds.Recipe, r.Name, r.Trigger)).ToList(),
        _ => _show.Tags().Select(t => new Pickable(Kinds.Tag, t, Rewards(t, lib))).ToList(),
    };

    static string Rewards(string tag, LibraryNow lib)
    {
        var n = lib.Rewards.Count(r => r.Tags.Any(t => Same(t, tag)));
        return n == 0 ? "No rewards have it yet" : n == 1 ? "1 reward" : $"{n} rewards";
    }

    bool Matches(string text) => _words.Length == 0 || text.Contains(_words, StringComparison.OrdinalIgnoreCase);

    int CountFor(string kind, LibraryNow lib) => kind switch
    {
        Kinds.Command => lib.Commands.Count(Matches),
        Kinds.Reward => lib.Rewards.Count(r => Matches(r.Name)),
        Kinds.Recipe => lib.Recipes.Count(Matches),
        _ => _show.Tags().Count(Matches),
    };

    public void Draw(Page page)
    {
        var pool = Load();
        var lib = ReadLibrary();
        var total = pool.Entries.Where(e => e.Weight > 0 && ItemsFor(e, lib).Count > 0).Sum(e => e.Weight);
        var side = page.Side("Prize pool", "Give a prize from the pool picks one of these by weight.");

        var prizes = side.List("In the pool").Empty("Nothing in the pool yet. Find something below and press +. A tag is any reward with that tag.");
        foreach (var e in pool.Entries)
        {
            var found = ItemsFor(e, lib).Count;
            var chance = found == 0 ? "Not found" : e.Weight <= 0 || total == 0 ? "Never" : $"{Math.Round(100.0 * e.Weight / total)}%";
            var what = Kinds.Label(e.Kind) + (e.Kind == Kinds.Tag && found > 0 ? $" ({found} rewards)" : "");
            prizes.Item(e.Name, $"{what} | {GivesText(e)}", chance, current: Key(e) == _editing)
                .With(new Button("pool-edit", "Change " + e.Name, Key(e), Icon: "settings", Active: Key(e) == _editing),
                      new Button("pool-remove", "Remove " + e.Name + " from the pool", Key(e), Icon: "remove"));
        }

        var editing = pool.Entries.FirstOrDefault(e => Key(e) == _editing);
        if (editing is not null)
            side.Form($"{Kinds.Label(editing.Kind)}: {editing.Name}", "pool-save", "Save")
                .Number("weight", "Weight", editing.Weight, "How often it is won next to the others, 1 to 1000.")
                .Choice("gives", "Gives", Gives.Labels, Gives.Label(editing.Gives))
                .Text("percent", "Percent off", PercentText(editing), "A range like 10-50, or one number like 25. 1 to 90.");

        // Searching from a tab with nothing that matches shows the first tab that has something.
        if (_words.Length > 0 && CountFor(_tab, lib) == 0 && Kinds.All.FirstOrDefault(k => CountFor(k, lib) > 0) is { } better) _tab = better;
        side.Search("words", "pool-search", _words, hint: "Search commands, rewards, recipes and tags", title: "Add to the pool", live: true);
        side.Tabs("pool-tab", _tab, Kinds.All.Select(k => (k, $"{TabLabel(k)} {CountFor(k, lib)}")).ToArray());
        var inPool = pool.Entries.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = side.List().Empty(_words.Length == 0 ? $"You have no {TabLabel(_tab).ToLowerInvariant()} yet." : $"No {TabLabel(_tab).ToLowerInvariant()} match \"{_words}\".");
        foreach (var p in Pickables(lib).Where(p => Matches(p.Name)))
        {
            var added = inPool.Contains(Key(p.Kind, p.Name));
            list.Item(p.Name, p.About.Length > 0 ? p.About : null, added ? "In the pool" : null, current: added)
                .With(added
                    ? new Button("pool-edit", "Change " + p.Name, Key(p.Kind, p.Name), Icon: "settings")
                    : new Button("pool-add", "Add " + p.Name + " to the pool", Key(p.Kind, p.Name), Icon: "add"));
        }

        side.Form("Coupons from the pool", "pool-settings", "Save")
            .Duration("minutes", "Coupon lasts", TimeSpan.FromMinutes(pool.CouponMinutes), "From the first time it is used, 1 to 30 minutes. Vouchers last as long as Gone after says.", "minutes");
    }

    /// <summary>"10-50", "10 to 50" or "25": the least and most percent off, each 1 to 90.</summary>
    public static (int Min, int Max) ParsePercent(string text)
    {
        var parts = text.Replace("%", "").Split(new[] { '-', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.Equals("to", StringComparison.OrdinalIgnoreCase)).ToList();
        var numbers = parts.Select(x => int.TryParse(x, out var n) ? n : -1).ToList();
        if (numbers.Count is < 1 or > 2 || numbers.Any(n => n < 1 || n > 90))
            throw new ModFailed("percent off is a number from 1 to 90, or a range like 10-50.");
        var min = numbers.Min();
        var max = numbers.Max();
        return (min, max);
    }

    public string? OnButton(PageCall call)
    {
        switch (call.Action)
        {
            case "pool-tab":
                if (Kinds.All.Contains(call.Arg)) _tab = call.Arg!;
                return "";
            case "pool-search":
                _words = call.Value("words");
                return "";
            case "pool-add":
            {
                var parts = (call.Arg ?? "").Split('|', 2);
                if (parts.Length < 2 || !Kinds.All.Contains(parts[0])) throw new ModFailed("that is not something the pool can hold.");
                var pool = Load();
                if (pool.Entries.Any(e => e.Kind == parts[0] && Same(e.Name, parts[1]))) return $"{parts[1]} is already in the prize pool.";
                if (pool.Entries.Count >= MaxEntries) throw new ModFailed($"the pool holds {MaxEntries} prizes. Remove one first.");
                var entry = new Entry { Kind = parts[0], Name = parts[1] };
                pool.Entries.Add(entry);
                Save(pool);
                _editing = Key(entry);
                return $"Added {parts[1]} to the prize pool. Set its weight and percent off above.";
            }
            case "pool-edit":
                _editing = _editing == call.Arg ? null : call.Arg;
                return "";
            case "pool-save":
            {
                var pool = Load();
                var entry = pool.Entries.FirstOrDefault(e => Key(e) == _editing) ?? throw new ModFailed("pick a prize to change first.");
                var weight = call.Number("weight", 1);
                if (weight < 1 || weight > 1000) throw new ModFailed("weight is a number from 1 to 1000.");
                var (min, max) = ParsePercent(call.Value("percent", "10-50"));
                entry.Weight = (int)weight;
                entry.Gives = Gives.FromLabel(call.Value("gives"));
                entry.MinPercent = min;
                entry.MaxPercent = max;
                Save(pool);
                _editing = null;
                return $"Saved {entry.Name}: {GivesText(entry)}, weight {entry.Weight}.";
            }
            case "pool-remove":
            {
                var pool = Load();
                var parts = (call.Arg ?? "").Split('|', 2);
                var at = parts.Length < 2 ? -1 : pool.Entries.FindIndex(e => e.Kind == parts[0] && Same(e.Name, parts[1]));
                if (at < 0) return "That prize is already gone.";
                var gone = pool.Entries[at];
                pool.Entries.RemoveAt(at);
                Save(pool);
                if (_editing == Key(gone)) _editing = null;
                return $"Removed {gone.Name} from the prize pool.";
            }
            case "pool-settings":
            {
                var lasts = call.Duration("minutes");
                if (lasts is not { } span || span.TotalMinutes < 1 || span.TotalMinutes > 30 || span.TotalMinutes % 1 != 0)
                    throw new ModFailed("a coupon lasts whole minutes, 1 to 30.");
                var minutes = (long)span.TotalMinutes;
                var pool = Load();
                pool.CouponMinutes = (int)minutes;
                Save(pool);
                return "Prize pool saved.";
            }
            default:
                return null;
        }
    }
}
