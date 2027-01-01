// Discount coupons, ported from Gearworks (GrantDiscount, DiscountStatus, ResolveDiscountedPrice).
// A coupon takes a percent off one item. Its timer starts the first time the viewer uses it; an
// unused coupon is gone a day after it was given. The channel sale (a global variable holding a
// percent off) applies to everyone, and the viewer pays whichever price is lower.

public sealed class Discounts
{
    const string CouponsFile = "coupons";
    const string SaleFile = "sale";
    readonly ModShow _show;

    public Discounts(ModShow show) => _show = show;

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

    /// <summary>What the viewer pays: the coupon when it takes more off than the sale, else the sale.</summary>
    public (long Price, int Percent, string Source) PriceFor(Viewer viewer, string item, long full, bool start)
    {
        if (full <= 0) return (Math.Max(0, full), 0, "none");
        var coupons = Load();
        var sale = SalePercent();
        var saleOff = Math.Max(0, sale);
        coupons.TryGetValue(Key(viewer), out var coupon);
        var usable = coupon is not null && string.Equals(coupon.Item, item, StringComparison.OrdinalIgnoreCase)
            && (Active(coupon, _show.Now) || Waiting(coupon, _show.Now)) && coupon.Percent > saleOff;

        int percent;
        string source;
        if (usable)
        {
            percent = coupon!.Percent;
            source = "coupon";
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

    public string StatusOf(Viewer viewer)
    {
        Load().TryGetValue(Key(viewer), out var c);
        if (c is null || c.Percent <= 0) return $"@{viewer.Login}, you do not have a discount coupon right now.";
        if (Active(c, _show.Now)) return $"@{viewer.Login}, your {c.Percent}% off {c.Item} is on for {Left(c.EndsAt!.Value)} more.";
        if (Waiting(c, _show.Now)) return $"@{viewer.Login}, you have {c.Percent}% off {c.Item}. Use it to start it, then it lasts {c.Minutes}m.";
        return $"@{viewer.Login}, your discount coupon has run out.";
    }

    void Status(StepCall step)
    {
        var viewer = step.Viewer ?? throw new ModFailed("there is no viewer here. Start the recipe from chat.");
        var text = StatusOf(viewer);
        step.Set("discountStatus", text);
        if (step.Switch("announce", true)) _show.Say(text);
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
            .Number("percent", "Percent off for everyone", salePercent, "0 ends the sale. A coupon only counts when it takes more off.")
            .Text("variable", "Kept in the global variable", sale.Variable);
        return page;
    }

    public string OnButton(PageCall call)
    {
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
