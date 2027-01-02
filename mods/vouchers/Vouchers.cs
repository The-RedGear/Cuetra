// Vouchers and Discounts for Cuetra, ported from Gearworks (GwEntitlements).
// A voucher is a free use of an item. Each viewer holds at most 3 (the Vouchers page changes that),
// and each voucher is gone 24 hours after it was given. A voucher for an item that would go over
// the limit is voided. Using one spends the voucher that runs out first.

public class VouchersMod : CuetraMod
{
    // Saved data, in UserData/ModData/vouchers.
    const string HoldersFile = "vouchers";
    const string SettingsFile = "settings";
    const string UndoFile = "undo";

    Discounts _discounts;
    PrizePool _pool;
    Messages _messages;

    public override void Start()
    {
        _messages = new Messages(Show);
        _discounts = new Discounts(Show, _messages);
        _pool = new PrizePool(Show, this, _discounts, _messages);
        var holders = Load();
        Show.Log($"Ready: {holders.Values.Sum(h => h.Total)} vouchers held by {holders.Count(h => h.Value.Total > 0)} viewers.");
    }

    public override void RunStep(StepCall step)
    {
        switch (step.Step)
        {
            case "give": Give(step); break;
            case "use": Use(step); break;
            case "list": List(step); break;
            case "give-everyone": GiveEveryone(step); break;
            case "undo-everyone": UndoEveryone(step); break;
            case "give-prize": _pool.GivePrize(step, Target(step)); break;
            default: _discounts.RunStep(step); break;
        }
    }

    // ------------------------------------------------------------------ data

    public sealed class Holder
    {
        public string Platform { get; set; } = "";
        public string UserId { get; set; } = "";
        public string Login { get; set; } = "";
        /// <summary>Item name to when each voucher for it runs out (one entry per voucher).</summary>
        public Dictionary<string, List<DateTimeOffset>> Items { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public int Total => Items.Values.Sum(v => v.Count);
        public int Count(string item) => Items.TryGetValue(item, out var list) ? list.Count : 0;
    }

    public sealed class VoucherSettings
    {
        public int MaxPerViewer { get; set; } = 3;
        public int Hours { get; set; } = 24;
    }

    public sealed class Undo
    {
        public string Item { get; set; } = "";
        public DateTimeOffset At { get; set; }
        /// <summary>Each viewer's vouchers for the item before the give, by viewer key.</summary>
        public Dictionary<string, List<DateTimeOffset>> Before { get; set; } = new();
    }

    static string Key(Viewer v) => v.Platform + ":" + v.UserId;

    Dictionary<string, Holder> Load()
    {
        var holders = Show.Data.Load<Dictionary<string, Holder>>(HoldersFile);
        var copy = new Dictionary<string, Holder>(holders, StringComparer.OrdinalIgnoreCase);
        foreach (var h in copy.Values) h.Items = new Dictionary<string, List<DateTimeOffset>>(h.Items, StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    void Save(Dictionary<string, Holder> holders)
    {
        foreach (var key in holders.Where(h => h.Value.Total == 0).Select(h => h.Key).ToList()) holders.Remove(key);
        Show.Data.Save(HoldersFile, holders);
    }

    internal VoucherSettings Settings() => Show.Data.Load<VoucherSettings>(SettingsFile);

    /// <summary>Drops vouchers whose time is up. True when any were.</summary>
    bool Prune(Holder h)
    {
        var changed = false;
        foreach (var item in h.Items.Keys.ToList())
        {
            var left = h.Items[item].Where(at => at > Show.Now).ToList();
            if (left.Count != h.Items[item].Count) changed = true;
            if (left.Count == 0) h.Items.Remove(item);
            else h.Items[item] = left;
        }
        return changed;
    }

    Holder HolderFor(Dictionary<string, Holder> holders, Viewer v)
    {
        if (!holders.TryGetValue(Key(v), out var h))
            holders[Key(v)] = h = new Holder { Platform = v.Platform, UserId = v.UserId, Login = v.Login };
        if (v.Login.Length > 0) h.Login = v.Login;
        Prune(h);
        return h;
    }

    Viewer Target(StepCall step)
    {
        var name = step.Setting("viewer").TrimStart('@');
        if (name.Length == 0) return step.Viewer ?? throw new ModFailed("there is no viewer here. Fill in Viewer, or start the recipe from chat.");
        return Show.FindViewer(name) ?? throw new ModFailed($"Cuetra has not seen {name} in chat yet, so it cannot give them anything.");
    }

    static string ListOf(Holder h) => string.Join(" | ", h.Items.OrderBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Select(i => $"{i.Key} x{i.Value.Count}"));

    // ------------------------------------------------------------------ steps

    /// <summary>Gives vouchers. False when it would take the viewer over the limit (the voucher is voided).</summary>
    internal bool GiveTo(Dictionary<string, Holder> holders, Viewer v, string item, int count, int hours, out Holder holder)
    {
        var settings = Settings();
        holder = HolderFor(holders, v);
        if (holder.Total + count > settings.MaxPerViewer) return false;
        if (!holder.Items.TryGetValue(item, out var list)) holder.Items[item] = list = new List<DateTimeOffset>();
        for (var i = 0; i < count; i++) list.Add(Show.Now.AddHours(hours));
        return true;
    }

    /// <summary>Gives one voucher for the usual hours and says so to recipes. False when the viewer is full (it is voided).</summary>
    internal bool GiveOne(Viewer viewer, string item, out int total, out int max)
    {
        var holders = Load();
        var given = GiveTo(holders, viewer, item, 1, Settings().Hours, out var holder);
        Save(holders);
        total = holder.Total;
        max = Settings().MaxPerViewer;
        if (given) Show.Trigger("voucher-given", new { voucherItem = item, voucherCount = holder.Count(item), voucherTotal = holder.Total }, viewer);
        else Show.Trigger("voucher-voided", new { voucherItem = item, voucherTotal = holder.Total }, viewer);
        return given;
    }

    void Give(StepCall step)
    {
        var item = step.Setting("item");
        var count = (int)Math.Clamp(step.Number("count", 1), 1, 100);
        var settings = Settings();
        var hours = (int)Math.Clamp(step.Number("hours", settings.Hours), 1, 24 * 30);
        var viewer = Target(step);
        var holders = Load();
        var given = GiveTo(holders, viewer, item, count, hours, out var holder);
        step.Set("voucherGiven", given);
        step.Set("voucherItem", item);
        step.Set("voucherCount", holder.Count(item));
        step.Set("voucherTotal", holder.Total);
        if (!given)
        {
            Save(holders);
            if (step.Switch("announce", true))
                _messages.Say(step, Messages.Ids.VoucherVoided, new Dictionary<string, object?>
                {
                    ["viewer"] = viewer.Login, ["item"] = item, ["total"] = holder.Total, ["max"] = settings.MaxPerViewer,
                    ["list"] = holder.Total == 0 ? "none" : ListOf(holder),
                });
            Show.Trigger("voucher-voided", new { voucherItem = item, voucherTotal = holder.Total }, viewer);
            return;
        }
        Save(holders);
        if (step.Switch("announce", true))
            _messages.Say(step, Messages.Ids.VoucherGiven, new Dictionary<string, object?>
            {
                ["viewer"] = viewer.Login, ["item"] = item, ["count"] = count, ["vouchers"] = Messages.Vouchers(count),
                ["total"] = holder.Total, ["max"] = settings.MaxPerViewer,
            });
        Show.Trigger("voucher-given", new { voucherItem = item, voucherCount = holder.Count(item), voucherTotal = holder.Total }, viewer);
    }

    void Use(StepCall step)
    {
        var item = step.Setting("item");
        var viewer = step.Viewer ?? throw new ModFailed("there is no viewer here. Start the recipe from chat or a reward.");
        var holders = Load();
        var holder = HolderFor(holders, viewer);
        if (!holder.Items.TryGetValue(item, out var list) || list.Count == 0)
        {
            step.Set("voucherUsed", false);
            step.Set("voucherLeft", 0);
            Save(holders);
            return;
        }
        list.Remove(list.Min());
        if (list.Count == 0) holder.Items.Remove(item);
        Save(holders);
        step.Set("voucherUsed", true);
        step.Set("voucherLeft", holder.Count(item));
        Show.Trigger("voucher-used", new { voucherItem = item, voucherLeft = holder.Count(item) }, viewer);
    }

    void List(StepCall step)
    {
        var viewer = step.Viewer ?? throw new ModFailed("there is no viewer here. Start the recipe from chat.");
        var holders = Load();
        var holder = HolderFor(holders, viewer);
        Save(holders);
        step.Set("voucherList", ListOf(holder));
        step.Set("voucherTotal", holder.Total);
        if (step.Switch("announce", true))
            _messages.Say(step, holder.Total == 0 ? Messages.Ids.VoucherListNone : Messages.Ids.VoucherList, new Dictionary<string, object?>
            {
                ["viewer"] = viewer.Login, ["list"] = ListOf(holder), ["total"] = holder.Total,
            });
    }

    void GiveEveryone(StepCall step)
    {
        var item = step.Setting("item");
        var count = (int)Math.Clamp(step.Number("count", 1), 1, 100);
        var given = GiveEveryone(item, count);
        step.Set("voucherGivenTo", given);
        if (given > 0 && step.Switch("announce", true))
            _messages.Say(step, Messages.Ids.VoucherEveryone, new Dictionary<string, object?>
            {
                ["chatters"] = given, ["amount"] = count > 1 ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "a", ["count"] = count,
                ["item"] = item, ["vouchers"] = Messages.Vouchers(count),
            });
    }

    internal int GiveEveryone(string item, int count)
    {
        var settings = Settings();
        var holders = Load();
        var undo = new Undo { Item = item, At = Show.Now };
        foreach (var viewer in Show.PresentViewers())
        {
            var holder = HolderFor(holders, viewer);
            var before = holder.Items.TryGetValue(item, out var list) ? list.ToList() : new List<DateTimeOffset>();
            if (GiveTo(holders, viewer, item, count, settings.Hours, out _)) undo.Before[Key(viewer)] = before;
        }
        if (undo.Before.Count == 0) return 0;
        Save(holders);
        Show.Data.Save(UndoFile, undo);
        return undo.Before.Count;
    }

    void UndoEveryone(StepCall step) => step.Set("voucherRestored", UndoEveryone());

    internal int UndoEveryone()
    {
        var undo = Show.Data.Load<Undo>(UndoFile);
        if (undo.Item.Length == 0) return 0;
        var holders = Load();
        foreach (var (key, before) in undo.Before)
        {
            if (!holders.TryGetValue(key, out var holder)) continue;
            if (before.Count == 0) holder.Items.Remove(undo.Item);
            else holder.Items[undo.Item] = before;
        }
        Save(holders);
        Show.Data.Save(UndoFile, new Undo());
        return undo.Before.Count;
    }

    // ------------------------------------------------------------------ pages

    public override Page GetPage(PageCall call)
    {
        if (call.Page == "discounts") return _discounts.Draw();
        var settings = Settings();
        var holders = Load();
        if (holders.Values.Aggregate(false, (changed, h) => Prune(h) | changed)) Save(holders);
        var rows = holders.Values.SelectMany(h => h.Items.Select(i => (Holder: h, Item: i.Key, Times: i.Value)))
            .OrderBy(r => r.Holder.Login, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Item, StringComparer.OrdinalIgnoreCase).ToList();

        var page = new Page(text: $"Each viewer holds up to {settings.MaxPerViewer}. A voucher is gone {settings.Hours} hours after it is given.")
            .Stats(("Vouchers out", rows.Sum(r => r.Times.Count)), ("Viewers holding one", rows.Select(r => r.Holder.UserId).Distinct().Count()));
        var table = page.Table("Vouchers", "Viewer", "Item", "How many", "Next one runs out").Empty("No one holds a voucher.");
        foreach (var r in rows)
            table.Row(r.Holder.Login, r.Item, r.Times.Count, Left(r.Times.Min()))
                .With(new Button("take", "Take one back", $"{r.Holder.Platform}:{r.Holder.UserId}|{r.Item}"));
        page.Form("Give a voucher", "give", "Give")
            .Text("viewer", "Viewer", help: "Their name in chat.")
            .Text("item", "Item")
            .Number("count", "How many", 1);
        var undo = Show.Data.Load<Undo>(UndoFile);
        if (undo.Item.Length > 0)
            page.Buttons(new Button("undo", $"Undo giving {undo.Item} to everyone ({undo.Before.Count} viewers)", Confirm: "Take back the vouchers given to everyone?"));
        page.Form("Limits", "limits", "Save")
            .Number("max", "Most vouchers per viewer", settings.MaxPerViewer)
            .Duration("hours", "Gone after", TimeSpan.FromHours(settings.Hours), "1 hour to 30 days.", "hours", "days");
        _messages.Draw(page, "vouchers");
        _pool.Draw(page);
        return page;
    }

    string Left(DateTimeOffset at)
    {
        var left = at - Show.Now;
        if (left <= TimeSpan.Zero) return "now";
        return left.TotalHours >= 1 ? $"in {(int)left.TotalHours}h {left.Minutes}m" : $"in {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}m";
    }

    public override string OnButton(PageCall call)
    {
        if (_messages.OnButton(call) is { } said) return said;
        if (call.Page == "discounts") return _discounts.OnButton(call);
        if (_pool.OnButton(call) is { } pooled) return pooled;
        switch (call.Action)
        {
            case "give":
            {
                var name = call.Value("viewer").TrimStart('@');
                var item = call.Value("item");
                if (name.Length == 0 || item.Length == 0) throw new ModFailed("fill in Viewer and Item.");
                var viewer = Show.FindViewer(name) ?? throw new ModFailed($"Cuetra has not seen {name} in chat yet.");
                var count = (int)Math.Clamp(call.Number("count", 1), 1, 100);
                var holders = Load();
                if (!GiveTo(holders, viewer, item, count, Settings().Hours, out var holder))
                    throw new ModFailed($"{viewer.Login} already holds {holder.Total}/{Settings().MaxPerViewer}. Take one back first, or raise the limit.");
                Save(holders);
                Show.Trigger("voucher-given", new { voucherItem = item, voucherCount = holder.Count(item), voucherTotal = holder.Total }, viewer);
                return $"Gave {viewer.Login} {count}x {item}.";
            }
            case "take":
            {
                var parts = (call.Arg ?? "").Split('|', 2);
                var holders = Load();
                if (parts.Length < 2 || !holders.TryGetValue(parts[0], out var holder) || !holder.Items.TryGetValue(parts[1], out var list) || list.Count == 0)
                    return "That voucher is already gone.";
                list.Remove(list.Min());
                if (list.Count == 0) holder.Items.Remove(parts[1]);
                Save(holders);
                return $"Took one {parts[1]} back from {holder.Login}.";
            }
            case "undo":
            {
                var restored = UndoEveryone();
                return restored == 0 ? "There was nothing to undo." : $"Put back {restored} viewers' vouchers as they were.";
            }
            case "limits":
            {
                var max = call.Number("max", 3);
                var gone = call.Duration("hours");
                if (max < 1 || max > 100) throw new ModFailed("most vouchers per viewer is a number from 1 to 100.");
                if (gone is not { } span || span.TotalHours < 1 || span.TotalDays > 30 || span.TotalHours % 1 != 0)
                    throw new ModFailed("gone after is whole hours, from 1 hour to 30 days.");
                var hours = (long)span.TotalHours;
                Show.Data.Save(SettingsFile, new VoucherSettings { MaxPerViewer = (int)max, Hours = (int)hours });
                return "Limits saved.";
            }
            default:
                throw new ModFailed($"the button {call.Action} does nothing yet.");
        }
    }
}
