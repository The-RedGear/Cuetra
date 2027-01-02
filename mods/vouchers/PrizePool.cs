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
    readonly Messages _messages;
    readonly Random _random = new();

    public PrizePool(ModShow show, VouchersMod vouchers, Discounts discounts, Messages messages)
    {
        _show = show;
        _vouchers = vouchers;
        _discounts = discounts;
        _messages = messages;
    }

    // ------------------------------------------------------------------ data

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

    // ------------------------------------------------------------------ picking

    /// <summary>The items an entry can give right now. Empty when it is gone from the show, so it is left out of the pick.</summary>
    static List<string> ItemsFor(Entry e, LibraryNow lib) => lib.ItemsFor(e.Kind, e.Name);

    static bool Same(string a, string b) => LibraryNow.Same(a, b);

    /// <summary>A prize: what kind (voucher or discount), for which item, and how much off (100 for a voucher).</summary>
    public sealed record Prize(string Kind, string Item, int Percent, Entry From);

    /// <summary>Picks by weight, then an item and a percent in its range. Throws when nothing can be won. force is "voucher" or "discount" to pick only prizes that can give it, or null for what each prize says.</summary>
    public Prize Pick(Pool pool, string? force = null)
    {
        var lib = LibraryNow.Read(_show);
        var ready = new List<(Entry Entry, List<string> Items)>();
        var fits = pool.Entries.Where(e => e.Weight > 0 && force switch
        {
            "voucher" => e.Gives != Gives.Discount,
            "discount" => e.Gives != Gives.Voucher,
            _ => true,
        }).ToList();
        if (force is not null && fits.Count == 0 && pool.Entries.Count > 0)
            throw new ModFailed($"nothing in the prize pool gives a {force}. Set a prize to Voucher or discount, or {(force == "voucher" ? "Voucher only" : "Discount only")}, in the Prize pool panel on the Vouchers page.");
        foreach (var e in fits)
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
        var kind = force ?? pick.Entry.Gives switch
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
        var force = step.Setting("gives").ToLowerInvariant() switch
        {
            "voucher" => "voucher",
            "discount" => "discount",
            "" or "what the prize says" => null,
            var other => throw new ModFailed($"Gives is \"{other}\". Pick What the prize says, Voucher or Discount."),
        };
        var fixedPercent = step.Setting("percent");
        int? setPercent = null;
        if (fixedPercent.Length > 0)
        {
            if (!int.TryParse(fixedPercent, out var p) || p < 1 || p > 90) throw new ModFailed($"Percent off is \"{fixedPercent}\". Use a number from 1 to 90, or leave it empty for the prize's range.");
            setPercent = p;
        }
        var prize = Pick(pool, force);
        var kind = prize.Kind;
        var percent = kind == "discount" && setPercent is { } sp ? sp : prize.Percent;
        var announce = step.Switch("announce", true);
        var minutes = Math.Clamp(pool.CouponMinutes, 1, 30);

        (int Total, int Max) voidedAt = (0, 0);
        if (kind == "voucher" && !_vouchers.GiveOne(viewer, prize.Item, out var total, out var max))
        {
            if (prize.From.Gives == Gives.Either && force is null)
            {
                // A full viewer still wins something: the discount side of the same prize.
                kind = "discount";
                var (min, top) = Range(prize.From);
                percent = setPercent ?? _random.Next(min, top + 1);
            }
            else
            {
                kind = "voided";
                voidedAt = (total, max);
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
        if (!announce) return;
        var values = new Dictionary<string, object?>
        {
            ["viewer"] = viewer.Login, ["item"] = prize.Item, ["percent"] = percent, ["minutes"] = couponMinutes,
            ["total"] = voidedAt.Total, ["max"] = voidedAt.Max,
        };
        _messages.Say(step, kind switch { "discount" => Messages.Ids.PrizeDiscount, "voucher" => Messages.Ids.PrizeVoucher, _ => Messages.Ids.PrizeVoided }, values);
    }

    // ------------------------------------------------------------------ the panel

    // The prize being changed, and the shared picker's open tab and search words. Kept while the mod
    // runs, so a redraw after a button stays where the streamer was.
    readonly ItemPicker _picker = new("pool", "the prize pool");
    string? _editing;

    static string Key(Entry e) => Kinds.Key(e.Kind, e.Name);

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

    public void Draw(Page page)
    {
        var pool = Load();
        var lib = LibraryNow.Read(_show);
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

        _picker.Draw(side, "Add to the pool", lib, pool.Entries.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase), "In the pool");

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
        if (_picker.OnNavigate(call) is { } moved) return moved;
        switch (call.Action)
        {
            case "pool-add":
            {
                var (kind, name) = Kinds.Parse(call.Arg, "the pool");
                var pool = Load();
                if (pool.Entries.Any(e => e.Kind == kind && Same(e.Name, name))) return $"{name} is already in the prize pool.";
                if (pool.Entries.Count >= MaxEntries) throw new ModFailed($"the pool holds {MaxEntries} prizes. Remove one first.");
                var entry = new Entry { Kind = kind, Name = name };
                pool.Entries.Add(entry);
                Save(pool);
                _editing = Key(entry);
                return $"Added {name} to the prize pool. Set its weight and percent off above.";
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
