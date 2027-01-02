// Every chat message this mod sends, each with an editable template. The Vouchers and Discounts pages
// have a Chat messages form to change them, and a step that announces has a setting per message it can
// send that overrides the page's text for that step. Templates use the mod's own {placeholders}; a
// step's setting also gets Cuetra's %variables%, filled in before the mod sees it. An empty template on
// the page means that message is not sent.

public sealed class Messages
{
    const string File = "messages";
    readonly ModShow _show;

    public Messages(ModShow show) => _show = show;

    /// <summary>One message: where it is edited, its text to start with, what it can use, and the step setting that overrides it.</summary>
    public sealed record Def(string Id, string Page, string Label, string Default, string[] Placeholders, string Setting);

    public static class Ids
    {
        public const string VoucherGiven = "voucher-given", VoucherVoided = "voucher-voided", VoucherList = "voucher-list", VoucherListNone = "voucher-list-none",
            VoucherEveryone = "voucher-everyone", PrizeVoucher = "prize-voucher", PrizeDiscount = "prize-discount", PrizeVoided = "prize-voided",
            StatusNone = "status-none", StatusOn = "status-on", StatusWaiting = "status-waiting", StatusOver = "status-over";
    }

    public static readonly IReadOnlyList<Def> All = new Def[]
    {
        new(Ids.VoucherGiven, "vouchers", "Voucher given", "{viewer} got {count}x {item} {vouchers}.", new[] { "viewer", "item", "count", "vouchers", "total", "max" }, "message"),
        new(Ids.VoucherVoided, "vouchers", "Voucher voided (they hold the most)", "@{viewer}, your {item} voucher was voided because you already hold {total}/{max}. Your vouchers: {list}.", new[] { "viewer", "item", "total", "max", "list" }, "voidedMessage"),
        new(Ids.VoucherList, "vouchers", "Their vouchers", "@{viewer}, your vouchers: {list}", new[] { "viewer", "list", "total" }, "message"),
        new(Ids.VoucherListNone, "vouchers", "They have no vouchers", "@{viewer}, you do not have any vouchers right now.", new[] { "viewer" }, "noneMessage"),
        new(Ids.VoucherEveryone, "vouchers", "Given to everyone here", "{chatters} chatters got {amount} {item} {vouchers}!", new[] { "chatters", "amount", "count", "item", "vouchers" }, "message"),
        new(Ids.PrizeVoucher, "vouchers", "Prize: won a voucher", "{viewer} won a free {item} voucher!", new[] { "viewer", "item" }, "voucherMessage"),
        new(Ids.PrizeDiscount, "vouchers", "Prize: won a discount", "{viewer} won {percent}% off {item}! It starts the first time you use it and lasts {minutes}m.", new[] { "viewer", "item", "percent", "minutes" }, "discountMessage"),
        new(Ids.PrizeVoided, "vouchers", "Prize: voucher voided", "@{viewer}, you won a {item} voucher, but it was voided because you already hold {total}/{max}.", new[] { "viewer", "item", "total", "max" }, "voidedMessage"),
        new(Ids.StatusNone, "discounts", "Status: no coupon", "@{viewer}, you do not have a discount coupon right now.", new[] { "viewer" }, "noneMessage"),
        new(Ids.StatusOn, "discounts", "Status: coupon running", "@{viewer}, your {percent}% off {item} is on for {left} more.", new[] { "viewer", "item", "percent", "left", "minutes" }, "onMessage"),
        new(Ids.StatusWaiting, "discounts", "Status: coupon not used yet", "@{viewer}, you have {percent}% off {item}. Use it to start it, then it lasts {minutes}m.", new[] { "viewer", "item", "percent", "minutes" }, "waitingMessage"),
        new(Ids.StatusOver, "discounts", "Status: coupon ran out", "@{viewer}, your discount coupon has run out.", new[] { "viewer", "item", "percent" }, "overMessage"),
    };

    public static Def Find(string id) => All.First(d => d.Id == id);

    /// <summary>The streamer's changed templates, by id. A template they never changed is not here, so it keeps the default.</summary>
    Dictionary<string, string> Load() => new(_show.Data.Load<Dictionary<string, string>>(File), StringComparer.OrdinalIgnoreCase);

    public string Template(string id) => Load().TryGetValue(id, out var t) ? t : Find(id).Default;

    static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{(\w+)\}");

    /// <summary>The placeholders a template uses that the message does not have, so saving or running it can say so.</summary>
    static List<string> Unknown(Def def, string template) =>
        Placeholder.Matches(template).Select(m => m.Groups[1].Value)
            .Where(n => !def.Placeholders.Contains(n, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static string Fill(string template, IReadOnlyDictionary<string, object?> values) =>
        Placeholder.Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : m.Value);

    /// <summary>
    /// The message's text: the step's own setting when it has one, else the page's template, with the values
    /// filled in. Empty when the template is empty. A placeholder the message does not have stops the step.
    /// </summary>
    public string Text(StepCall? step, string id, IReadOnlyDictionary<string, object?> values)
    {
        var def = Find(id);
        var own = step?.Setting(def.Setting) ?? "";
        var template = own.Length > 0 ? own : Template(id);
        if (Unknown(def, template) is { Count: > 0 } bad)
            throw new ModFailed($"the message \"{def.Label}\" uses {string.Join(", ", bad.Select(b => "{" + b + "}"))}, which it does not have. It can use {Names(def)}. "
                + (own.Length > 0 ? $"Fix the step's {def.Setting} setting." : $"Fix it under Chat messages on the {(def.Page == "discounts" ? "Discounts" : "Vouchers")} page."));
        var values2 = new Dictionary<string, object?>(values, StringComparer.OrdinalIgnoreCase);
        return Fill(template, values2).Trim();
    }

    /// <summary>Says the message in chat when its text is not empty. Returns what it said, or "".</summary>
    public string Say(StepCall? step, string id, IReadOnlyDictionary<string, object?> values)
    {
        var text = Text(step, id, values);
        if (text.Length > 0) _show.Say(text);
        return text;
    }

    static string Names(Def def) => string.Join(", ", def.Placeholders.Select(p => "{" + p + "}"));

    /// <summary>"voucher" or "vouchers", for {vouchers}.</summary>
    public static string Vouchers(int count) => count == 1 ? "voucher" : "vouchers";

    // ------------------------------------------------------------------ page

    public void Draw(Page page, string pageId)
    {
        var saved = Load();
        var form = page.Form("Chat messages", "messages-save", "Save");
        foreach (var def in All.Where(d => d.Page == pageId))
            form.Text(def.Id, def.Label, saved.TryGetValue(def.Id, out var t) ? t : def.Default,
                $"Can use {Names(def)}. Empty: not sent. A step's own {def.Setting} setting overrides it.");
        if (All.Any(d => d.Page == pageId && saved.ContainsKey(d.Id)))
            page.Buttons(new Button("messages-reset", "Put back the starting messages", Confirm: "Put every message on this page back to how it started?"));
    }

    /// <summary>The Chat messages buttons. Returns the result line when it was one of them, null otherwise.</summary>
    public string? OnButton(PageCall call)
    {
        var defs = All.Where(d => d.Page == call.Page).ToList();
        switch (call.Action)
        {
            case "messages-save":
            {
                var saved = Load();
                foreach (var def in defs)
                {
                    if (!call.Values.TryGetValue(def.Id, out var text)) continue;
                    text = text.Trim();
                    if (Unknown(def, text) is { Count: > 0 } bad)
                        throw new ModFailed($"\"{def.Label}\" uses {string.Join(", ", bad.Select(b => "{" + b + "}"))}, which it does not have. It can use {Names(def)}. Nothing was saved.");
                    if (text == def.Default) saved.Remove(def.Id);
                    else saved[def.Id] = text;
                }
                _show.Data.Save(File, saved);
                var off = defs.Where(d => saved.TryGetValue(d.Id, out var t) && t.Length == 0).Select(d => d.Label).ToList();
                return off.Count == 0 ? "Chat messages saved." : $"Chat messages saved. Not sent now: {string.Join(", ", off)}.";
            }
            case "messages-reset":
            {
                var saved = Load();
                foreach (var def in defs) saved.Remove(def.Id);
                _show.Data.Save(File, saved);
                return "The chat messages on this page are back to how they started.";
            }
            default:
                return null;
        }
    }
}
