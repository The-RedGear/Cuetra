// Discount coupons, ported from Gearworks (GrantDiscount, DiscountStatus, ResolveDiscountedPrice).
// A coupon takes a percent off one item. Its timer starts the first time the viewer uses it; an
// unused coupon is gone a day after it was given. The channel sale (a global variable holding a
// percent off) applies to everyone, item sales take a set percent off chosen commands, rewards,
// recipes and reward tags for everyone, and the viewer pays whichever price is lowest.

public sealed class Discounts
{
    const string CouponsFile = "coupons";
    const string SaleFile = "sale";
    const string ItemSalesFile = "item-sales";
    public const int MaxItemSales = 100;
    readonly ModShow _show;
    readonly Messages _messages;

    public Discounts(ModShow show, Messages messages)
    {
        _show = show;
        _messages = messages;
    }

    public sealed class Coupon
    {
        public string Platform { get; set; } = "";
        public string UserId { get; set; } = "";
        public string Login { get; set; } = "";
        public string Item { get; set; } = "";
        public int Percent { get; set; }
        public int Minutes { get; set; }
        public DateTimeOffset GivenAt { get; set; }
        /// <summary>When an unused coupon is gone.</summary>
        public DateTimeOffset UnusedUntil { get; set; }
        /// <summary>Set the first time it is used: the timer runs from here.</summary>
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? EndsAt { get; set; }
        public int Used { get; set; }
        public long Saved { get; set; }
    }

    public sealed class Sale
    {
        /// <summary>The global variable that holds the channel sale, as a percent off. Gearworks called it CogCoinDiscount.</summary>
        public string Variable { get; set; } = "channelSale";
    }

    /// <summary>A command, reward, recipe or reward tag that is always this much off, for everyone.</summary>
    public sealed class ItemSale
    {
        public string Kind { get; set; } = Kinds.Command;
        public string Name { get; set; } = "";
        public int Percent { get; set; } = 10;
    }

    public sealed class ItemSales
    {
        public List<ItemSale> Items { get; set; } = new();
    }

    ItemSales LoadItemSales() => _show.Data.Load<ItemSales>(ItemSalesFile);
    void SaveItemSales(ItemSales sales) => _show.Data.Save(ItemSalesFile, sales);

    /// <summary>The most any item sale takes off this item, 0 when none covers it. A tag covers every reward that has it.</summary>
    public int ItemSalePercent(string item)
    {
        var sales = LoadItemSales().Items;
        if (sales.Count == 0 || item.Trim().Length == 0) return 0;
        var lib = LibraryNow.Read(_show);
        return sales.Where(s => lib.ItemsFor(s.Kind, s.Name).Any(i => LibraryNow.Same(i, item)))
            .Select(s => Math.Clamp(s.Percent, 1, 90)).DefaultIfEmpty(0).Max();
    }

    public static bool Active(Coupon c, DateTimeOffset now) => c.Percent > 0 && c.EndsAt is { } end && end > now;
    public static bool Waiting(Coupon c, DateTimeOffset now) => c.Percent > 0 && c.StartedAt is null && c.UnusedUntil > now;

    Dictionary<string, Coupon> Load() => new(_show.Data.Load<Dictionary<string, Coupon>>(CouponsFile), StringComparer.OrdinalIgnoreCase);

    void Save(Dictionary<string, Coupon> coupons)
    {
        foreach (var key in coupons.Where(c => !Active(c.Value, _show.Now) && !Waiting(c.Value, _show.Now)).Select(c => c.Key).ToList()) coupons.Remove(key);
        _show.Data.Save(CouponsFile, coupons);
    }

    static string Key(Viewer v) => v.Platform + ":" + v.UserId;

    /// <summary>The channel sale as a percent off, from its global variable. 0 when there is none.</summary>
    public int SalePercent()
    {
        var name = _show.Data.Load<Sale>(SaleFile).Variable;
        return (int)Math.Clamp(_show.GetGlobalNumber(name, 0), -90, 90);
    }

    public void RunStep(StepCall step)
    {
        switch (step.Step)
        {
            case "give-discount": Give(step); break;
            case "price": Price(step); break;
            case "discount-status": Status(step); break;
            default: throw new ModFailed($"this mod has no step {step.Step}.");
        }
    }

    Viewer Target(StepCall step)
    {
        var name = step.Setting("viewer").TrimStart('@');
        if (name.Length == 0) return step.Viewer ?? throw new ModFailed("there is no viewer here. Fill in Viewer, or start the recipe from chat.");
        return _show.FindViewer(name) ?? throw new ModFailed($"Cuetra has not seen {name} in chat yet, so it cannot give them a coupon.");
    }

    public Coupon GiveTo(Viewer viewer, string item, int percent, int minutes)
    {
        var coupons = Load();
        var coupon = new Coupon
        {
            Platform = viewer.Platform, UserId = viewer.UserId, Login = viewer.Login, Item = item,
            Percent = Math.Clamp(percent, 1, 90), Minutes = Math.Clamp(minutes, 1, 30),
            GivenAt = _show.Now, UnusedUntil = _show.Now.AddDays(1),
        };
        coupons[Key(viewer)] = coupon;
        Save(coupons);
        _show.Trigger("discount-given", new { discountItem = item, discountPercent = coupon.Percent, discountMinutes = coupon.Minutes }, viewer);
        return coupon;
    }

    void Give(StepCall step)
    {
        var viewer = Target(step);
        var coupon = GiveTo(viewer, step.Setting("item"), (int)step.Number("percent", 25), (int)step.Number("minutes", 12));
        step.Set("discountItem", coupon.Item);
        step.Set("discountPercent", coupon.Percent);
        step.Set("discountMinutes", coupon.Minutes);
    }

    /// <summary>What the viewer pays: whichever of their coupon, the item's sale and the channel sale takes the most off.</summary>
    public (long Price, int Percent, string Source) PriceFor(Viewer viewer, string item, long full, bool start)
    {
        if (full <= 0) return (Math.Max(0, full), 0, "none");
        var coupons = Load();
        var sale = SalePercent();
        var itemOff = ItemSalePercent(item);
        var best = Math.Max(Math.Max(0, sale), itemOff);
        coupons.TryGetValue(Key(viewer), out var coupon);
        var usable = coupon is not null && string.Equals(coupon.Item, item, StringComparison.OrdinalIgnoreCase)
            && (Active(coupon, _show.Now) || Waiting(coupon, _show.Now)) && coupon.Percent > best;

        int percent;
        string source;
        if (usable)
        {
            percent = coupon!.Percent;
            source = "coupon";
        }
        else if (itemOff > 0 && itemOff >= sale)
        {
            percent = itemOff;
            source = "item";
        }
        else
        {
            // A sale below zero is a markup, like Gearworks' CogCoinDiscount.
            percent = sale;
            source = sale == 0 ? "none" : "sale";
        }
        var price = percent == 0 ? full : Math.Max(1, (long)Math.Round(full * (1 - percent / 100.0)));
        if (usable && start)
        {
            if (coupon!.StartedAt is null)
            {
                coupon.StartedAt = _show.Now;
                coupon.EndsAt = _show.Now.AddMinutes(coupon.Minutes);
            }
            coupon.Used++;
            coupon.Saved += full - price;
            Save(coupons);
        }
        return (price, percent, source);
    }

    void Price(StepCall step)
    {
        var viewer = step.Viewer ?? throw new ModFailed("there is no viewer here. Start the recipe from chat or a reward.");
        var full = step.Number("price", -1);
        if (full < 0) throw new ModFailed("Full price must be a whole number, like 500.");
        var (price, percent, source) = PriceFor(viewer, step.Setting("item"), full, step.Switch("start", true));
        step.Set("discountPrice", price);
        step.Set("discountPercent", percent);
        step.Set("discountSaved", Math.Max(0, full - price));
        step.Set("discountSource", source);
    }

    /// <summary>The sentence about the viewer's coupon, from the Chat messages on the Discounts page (or the step's own).</summary>
    public string StatusOf(StepCall? step, Viewer viewer)
    {
        Load().TryGetValue(Key(viewer), out var c);
        var id = c is null || c.Percent <= 0 ? Messages.Ids.StatusNone
            : Active(c, _show.Now) ? Messages.Ids.StatusOn
            : Waiting(c, _show.Now) ? Messages.Ids.StatusWaiting
            : Messages.Ids.StatusOver;
        return _messages.Text(step, id, new Dictionary<string, object?>
        {
            ["viewer"] = viewer.Login, ["item"] = c?.Item ?? "", ["percent"] = c?.Percent ?? 0, ["minutes"] = c?.Minutes ?? 0,
            ["left"] = c?.EndsAt is { } end ? Left(end) : "",
        });
    }

    void Status(StepCall step)
    {
        var viewer = step.Viewer ?? throw new ModFailed("there is no viewer here. Start the recipe from chat.");
        var text = StatusOf(step, viewer);
        step.Set("discountStatus", text);
        if (text.Length > 0 && step.Switch("announce", true)) _show.Say(text);
    }

    string Left(DateTimeOffset at)
    {
        var left = at - _show.Now;
        if (left <= TimeSpan.Zero) return "0m";
        return left.TotalMinutes >= 60 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}m";
    }

    // ------------------------------------------------------------------ page

    public Page Draw()
    {
        var coupons = Load();
        var sale = _show.Data.Load<Sale>(SaleFile);
        var salePercent = SalePercent();
        var page = new Page(text: "A coupon's timer starts the first time it is used. An unused coupon is gone after a day.")
            .Stats(("Coupons", coupons.Values.Count(c => Active(c, _show.Now) || Waiting(c, _show.Now))),
                   ("In use now", coupons.Values.Count(c => Active(c, _show.Now))),
                   ("Channel sale", salePercent == 0 ? "None" : salePercent > 0 ? $"{salePercent}% off" : $"{-salePercent}% more"));
        var table = page.Table("Coupons", "Viewer", "Item", "Off", "State").Empty("No one has a coupon.");
        foreach (var c in coupons.Values.Where(c => Active(c, _show.Now) || Waiting(c, _show.Now)).OrderBy(c => c.Login, StringComparer.OrdinalIgnoreCase))
            table.Row(c.Login, c.Item, $"{c.Percent}%", Active(c, _show.Now) ? $"On, {Left(c.EndsAt!.Value)} left" : $"Not used yet ({c.Minutes}m once used)")
                .With(new Button("remove", "Remove", $"{c.Platform}:{c.UserId}", Confirm: $"Remove {c.Login}'s coupon?"));
        page.Form("Give a coupon", "give", "Give")
            .Text("viewer", "Viewer", help: "Their name in chat.")
            .Text("item", "Item")
            .Number("percent", "Percent off", 25)
            .Duration("minutes", "Lasts", TimeSpan.FromMinutes(12), "From the first time it is used.", "minutes", "hours");
        page.Form("Channel sale", "sale", "Save")
            .Number("percent", "Percent off for everyone", salePercent, "0 ends the sale. A coupon or an item sale counts instead when it takes more off.")
            .Text("variable", "Kept in the global variable", sale.Variable);
        _messages.Draw(page, "discounts");
        DrawItemSales(page);
        return page;
    }

    // ------------------------------------------------------------------ item sales panel

    readonly ItemPicker _picker = new("sale", "the sale");
    string? _editing;

    static string SaleKey(ItemSale s) => Kinds.Key(s.Kind, s.Name);

    void DrawItemSales(Page page)
    {
        var sales = LoadItemSales();
        var lib = LibraryNow.Read(_show);
        var side = page.Side("On sale", "Price with discount takes this much off for everyone. A viewer's coupon or the channel sale counts instead when it takes more off.");
        var list = side.List("On sale now").Empty("Nothing is on sale. Find something below and press +. A tag puts every reward with that tag on sale.");
        foreach (var s in sales.Items)
        {
            var found = lib.ItemsFor(s.Kind, s.Name).Count;
            var what = Kinds.Label(s.Kind) + (s.Kind == Kinds.Tag ? $" ({(found == 1 ? "1 reward" : $"{found} rewards")})" : found == 0 ? " (not found)" : "");
            list.Item(s.Name, what, $"{s.Percent}% off", current: SaleKey(s) == _editing)
                .With(new Button("sale-edit", "Change " + s.Name, SaleKey(s), Icon: "settings", Active: SaleKey(s) == _editing),
                      new Button("sale-remove", $"Take {s.Name} off sale", SaleKey(s), Icon: "remove"));
        }
        if (sales.Items.FirstOrDefault(s => SaleKey(s) == _editing) is { } editing)
            side.Form($"{Kinds.Label(editing.Kind)}: {editing.Name}", "sale-save", "Save")
                .Number("percent", "Percent off", editing.Percent, "1 to 90, for everyone.");
        _picker.Draw(side, "Put on sale", lib, sales.Items.Select(SaleKey).ToHashSet(StringComparer.OrdinalIgnoreCase), "On sale");
    }

    string? OnItemSaleButton(PageCall call)
    {
        if (_picker.OnNavigate(call) is { } moved) return moved;
        switch (call.Action)
        {
            case "sale-add":
            {
                var (kind, name) = Kinds.Parse(call.Arg, "the sale");
                var sales = LoadItemSales();
                if (sales.Items.Any(s => s.Kind == kind && LibraryNow.Same(s.Name, name))) return $"{name} is already on sale.";
                if (sales.Items.Count >= MaxItemSales) throw new ModFailed($"up to {MaxItemSales} things can be on sale. Take one off first.");
                var item = new ItemSale { Kind = kind, Name = name };
                sales.Items.Add(item);
                SaveItemSales(sales);
                _editing = SaleKey(item);
                return $"{name} is on sale at {item.Percent}% off. Change the percent above.";
            }
            case "sale-edit":
                _editing = _editing == call.Arg ? null : call.Arg;
                return "";
            case "sale-save":
            {
                var sales = LoadItemSales();
                var item = sales.Items.FirstOrDefault(s => SaleKey(s) == _editing) ?? throw new ModFailed("pick something on sale to change first.");
                var percent = call.Number("percent", -1);
                if (percent < 1 || percent > 90) throw new ModFailed("percent off is a number from 1 to 90.");
                item.Percent = (int)percent;
                SaveItemSales(sales);
                _editing = null;
                return $"{item.Name} is {item.Percent}% off for everyone.";
            }
            case "sale-remove":
            {
                var sales = LoadItemSales();
                var at = sales.Items.FindIndex(s => SaleKey(s) == call.Arg);
                if (at < 0) return "That is already off sale.";
                var gone = sales.Items[at];
                sales.Items.RemoveAt(at);
                SaveItemSales(sales);
                if (_editing == SaleKey(gone)) _editing = null;
                return $"{gone.Name} is off sale.";
            }
            default:
                return null;
        }
    }

    public string OnButton(PageCall call)
    {
        if (OnItemSaleButton(call) is { } sold) return sold;
        switch (call.Action)
        {
            case "give":
            {
                var name = call.Value("viewer").TrimStart('@');
                var item = call.Value("item");
                if (name.Length == 0 || item.Length == 0) throw new ModFailed("fill in Viewer and Item.");
                var viewer = _show.FindViewer(name) ?? throw new ModFailed($"Cuetra has not seen {name} in chat yet.");
                if (call.Duration("minutes") is not { } lasts || lasts.TotalMinutes < 1 || lasts.TotalMinutes % 1 != 0)
                    throw new ModFailed("Lasts is a whole number of minutes or hours.");
                var c = GiveTo(viewer, item, (int)call.Number("percent", 25), (int)lasts.TotalMinutes);
                return $"Gave {viewer.Login} {c.Percent}% off {c.Item}.";
            }
            case "remove":
            {
                var coupons = Load();
                if (!coupons.Remove(call.Arg ?? "")) return "That coupon is already gone.";
                Save(coupons);
                return "Coupon removed.";
            }
            case "sale":
            {
                var variable = call.Value("variable", "channelSale");
                var percent = call.Number("percent", 0);
                if (percent < -90 || percent > 90) throw new ModFailed("the sale is a percent from -90 to 90.");
                _show.Data.Save(SaleFile, new Sale { Variable = variable });
                _show.SetGlobal(variable, percent);
                return percent == 0 ? "The channel sale is off." : $"The channel sale is {percent}% off.";
            }
            default:
                throw new ModFailed($"the button {call.Action} does nothing yet.");
        }
    }
}
