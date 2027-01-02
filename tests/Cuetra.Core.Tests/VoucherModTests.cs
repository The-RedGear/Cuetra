using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>
/// The example mod in mods/vouchers, the owner's Gearworks vouchers and discounts: up to 3
/// vouchers per viewer, each gone after 24 hours, voided over the limit, given to everyone here
/// with undo, and coupons whose timer starts on first use against the channel sale.
/// </summary>
[Collection(ModdedCatalog.Name)]
public class VoucherModTests
{
    static readonly Dictionary<string, object?> Bo = new() { ["platform"] = "twitch", ["userId"] = "11", ["userName"] = "bo", ["user"] = "bo" };

    internal static string ModFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "mods", "vouchers"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("mods/vouchers is not in the repo."), "mods", "vouchers");
    }

    static async Task<ShowHost> Start(TempUserData d, ManualTime time)
    {
        var target = Path.Combine(d.Paths.Mods, "vouchers");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(ModFolder())) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        var said = await host.Mods.SetEnabledAsync("vouchers", true);
        Assert.True(host.Mods.Find("vouchers")!.State == ModState.On, said);
        // Bo and Ada have chatted, so Cuetra knows them and counts them as here.
        host.WatchTime.SetViewers("twitch", new[] { ("11", "bo", "Bo"), ("12", "ada", "Ada") });
        return host;
    }

    static Task<Dictionary<string, object?>> Run(ShowHost host, string step, Dictionary<string, string> args, Dictionary<string, object?>? vars = null, bool simulated = false) =>
        ModTests.Run(host, "mod.vouchers." + step, args, vars ?? Bo, simulated);

    static Dictionary<string, string> Quiet(params (string, string)[] args)
    {
        var d = args.ToDictionary(a => a.Item1, a => a.Item2);
        d.TryAdd("announce", "false");
        return d;
    }

    [Fact]
    public async Task Vouchers_are_given_used_and_listed()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = await Start(d, time);

        var vars = await Run(host, "give", Quiet(("item", "Hydrate"), ("count", "2")));
        Assert.Equal(true, vars["voucherGiven"]);
        Assert.Equal(2L, vars["voucherCount"]);

        vars = await Run(host, "list", Quiet());
        Assert.Equal("Hydrate x2", vars["voucherList"]);

        vars = await Run(host, "use", new() { ["item"] = "hydrate" });
        Assert.Equal(true, vars["voucherUsed"]);
        Assert.Equal(1L, vars["voucherLeft"]);
        vars = await Run(host, "use", new() { ["item"] = "Hydrate" });
        Assert.Equal(0L, vars["voucherLeft"]);
        vars = await Run(host, "use", new() { ["item"] = "Hydrate" });
        Assert.Equal(false, vars["voucherUsed"]);
        Assert.Equal(0L, (await Run(host, "list", Quiet()))["voucherTotal"]);
    }

    [Fact]
    public async Task A_fourth_voucher_is_voided_and_vouchers_run_out_after_24_hours()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = await Start(d, time);

        await Run(host, "give", Quiet(("item", "Hydrate"), ("count", "2")));
        time.Advance(TimeSpan.FromHours(23));
        await Run(host, "give", Quiet(("item", "Spin")));
        var vars = await Run(host, "give", Quiet(("item", "Spin")));
        Assert.Equal(false, vars["voucherGiven"]);
        Assert.Equal(3L, vars["voucherTotal"]);

        // The first two run out at 24 hours, so there is room again.
        time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        Assert.Equal("Spin x1", (await Run(host, "list", Quiet()))["voucherList"]);
        Assert.Equal(true, (await Run(host, "give", Quiet(("item", "Spin"))))["voucherGiven"]);
        Assert.Equal("Spin x2", (await Run(host, "list", Quiet()))["voucherList"]);
    }

    [Fact]
    public async Task A_voucher_for_another_viewer_by_name_and_the_trigger_reaches_recipes()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "thanks", Name = "Thanks",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "mod.vouchers", Type = "voucher-given" } },
                Steps = { new Step { Kind = "global.set", Args = { ["name"] = "lastVoucher", ["value"] = "%user% %voucherItem% %voucherCount%" } } },
            },
        });

        await Run(host, "give", Quiet(("item", "Hydrate"), ("viewer", "@Ada")));
        await ModTests.Until(() => host.Variables.GetGlobal("lastVoucher")?.Value == "ada Hydrate 1");
        var ada = new Dictionary<string, object?> { ["platform"] = "twitch", ["userId"] = "12", ["userName"] = "ada" };
        Assert.Equal("Hydrate x1", (await Run(host, "list", Quiet(), ada))["voucherList"]);

        var error = await Assert.ThrowsAsync<StepException>(() => Run(host, "give", Quiet(("item", "Hydrate"), ("viewer", "nobody"))));
        Assert.Contains("Cuetra has not seen nobody in chat yet", error.Message);
    }

    [Fact]
    public async Task Give_to_everyone_here_skips_full_viewers_and_undo_puts_it_back()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        await Run(host, "give", Quiet(("item", "Spin"), ("count", "3")));   // bo is full

        var vars = await Run(host, "give-everyone", Quiet(("item", "Hydrate")));
        Assert.Equal(1L, vars["voucherGivenTo"]);
        var ada = new Dictionary<string, object?> { ["platform"] = "twitch", ["userId"] = "12", ["userName"] = "ada" };
        Assert.Equal("Hydrate x1", (await Run(host, "list", Quiet(), ada))["voucherList"]);

        Assert.Equal(1L, (await Run(host, "undo-everyone", new()))["voucherRestored"]);
        Assert.Equal(0L, (await Run(host, "list", Quiet(), ada))["voucherTotal"]);
        Assert.Equal("Spin x3", (await Run(host, "list", Quiet()))["voucherList"]);
        Assert.Equal(0L, (await Run(host, "undo-everyone", new()))["voucherRestored"]);
    }

    static string[] ChatSaid(ShowHost host) =>
        host.Activity.Snapshot().Where(e => e.Category == "chat.send").Select(e => e.Message[(e.Message.IndexOf(": ", StringComparison.Ordinal) + 2)..]).ToArray();

    [Fact]
    public async Task Every_chat_message_is_editable_on_the_page_and_per_step()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());

        // The starting text is what chat hears when nothing is changed.
        await Run(host, "give", new() { ["item"] = "Hydrate" }, simulated: true);
        Assert.Equal("bo got 1x Hydrate voucher.", ChatSaid(host).Last());

        // Each page lists its own messages with the placeholders each can use.
        var page = await host.Mods.PageAsync("vouchers", "vouchers");
        var form = page.Blocks.OfType<ModFormBlock>().Single(f => f.Title == "Chat messages");
        Assert.Equal(8, form.Fields.Count);
        var given = form.Fields.Single(f => f.Name == "voucher-given");
        Assert.Equal("{viewer} got {count}x {item} {vouchers}.", given.Value);
        Assert.Contains("{viewer}, {item}, {count}, {vouchers}, {total}, {max}", given.Help);
        var discounts = await host.Mods.PageAsync("vouchers", "discounts");
        Assert.Equal(4, discounts.Blocks.OfType<ModFormBlock>().Single(f => f.Title == "Chat messages").Fields.Count);

        // A placeholder the message does not have is refused, and nothing is saved.
        var bad = await Press(host, "messages-save", new() { ["voucher-given"] = "{viewer} got {prize}" });
        Assert.True(bad.Failed);
        Assert.Contains("{prize}", bad.Message);

        // Changing it on the page changes what chat hears; an empty one is not sent.
        var saved = await Press(host, "messages-save", new() { ["voucher-given"] = "Enjoy, {viewer}: {count} {item} ({total}/{max})", ["voucher-list"] = "" });
        Assert.Equal("Chat messages saved. Not sent now: Their vouchers.", saved.Message);
        await Run(host, "give", new() { ["item"] = "Hydrate" }, simulated: true);
        Assert.Equal("Enjoy, bo: 1 Hydrate (1/3)", ChatSaid(host).Last());
        var before = ChatSaid(host).Length;
        await Run(host, "give", Quiet(("item", "Spin")));
        await Run(host, "list", new());
        Assert.Equal(before, ChatSaid(host).Length);

        // A step's own message wins over the page, and gets %variables% as well as the placeholders.
        await Run(host, "give", new() { ["item"] = "Hydrate", ["message"] = "%user% has {item} x{count}" }, simulated: true);
        Assert.Equal("bo has Hydrate x1", ChatSaid(host).Last());
        var wrong = await Assert.ThrowsAnyAsync<Exception>(() => Run(host, "give", new() { ["item"] = "Hydrate", ["message"] = "{oops}" }, simulated: true));
        Assert.Contains("message setting", wrong.Message);

        // The discount status line comes from the Discounts page.
        await PressDiscounts(host, "messages-save", new() { ["status-none"] = "No coupon for {viewer}." });
        Assert.Equal("No coupon for bo.", (await Run(host, "discount-status", Quiet()))["discountStatus"]);

        // Putting them back restores the starting text.
        Assert.Equal("The chat messages on this page are back to how they started.", (await Press(host, "messages-reset", new())).Message);
        await Run(host, "give", new() { ["item"] = "Hydrate" }, simulated: true);
        Assert.Equal("bo got 1x Hydrate voucher.", ChatSaid(host).Last());
    }

    [Fact]
    public async Task A_test_run_saves_nothing()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());

        var vars = await Run(host, "give", Quiet(("item", "Hydrate")), simulated: true);
        Assert.Equal(true, vars["voucherGiven"]);
        Assert.Equal(0L, (await Run(host, "list", Quiet()))["voucherTotal"]);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("[simulated] Vouchers and Discounts would save vouchers"));
    }

    [Fact]
    public async Task A_coupon_starts_on_first_use_and_the_bigger_of_coupon_and_sale_wins()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = await Start(d, time);

        await Run(host, "give-discount", new() { ["item"] = "Spin", ["percent"] = "25", ["minutes"] = "12" });
        Assert.Contains("you have 25% off Spin", (string)(await Run(host, "discount-status", Quiet()))["discountStatus"]!);

        // Another item pays full price, and checking the price does not start the coupon.
        Assert.Equal(500L, (await Run(host, "price", new() { ["item"] = "Hydrate", ["price"] = "500" }))["discountPrice"]);
        var vars = await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500", ["start"] = "false" });
        Assert.Equal(375L, vars["discountPrice"]);
        Assert.Contains("Use it to start it", (string)(await Run(host, "discount-status", Quiet()))["discountStatus"]!);

        vars = await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500" });
        Assert.Equal(375L, vars["discountPrice"]);
        Assert.Equal(125L, vars["discountSaved"]);
        Assert.Equal("coupon", vars["discountSource"]);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Contains("is on for 7m more", (string)(await Run(host, "discount-status", Quiet()))["discountStatus"]!);

        // A bigger channel sale wins over the coupon.
        host.Variables.SetGlobal("channelSale", "40");
        vars = await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500" });
        Assert.Equal(300L, vars["discountPrice"]);
        Assert.Equal("sale", vars["discountSource"]);
        host.Variables.SetGlobal("channelSale", "0");

        time.Advance(TimeSpan.FromMinutes(8));
        Assert.Equal(500L, (await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500" }))["discountPrice"]);
        Assert.Contains("your discount coupon has run out", (string)(await Run(host, "discount-status", Quiet()))["discountStatus"]!);
    }

    [Fact]
    public async Task An_unused_coupon_is_gone_after_a_day()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = await Start(d, time);
        await Run(host, "give-discount", new() { ["item"] = "Spin", ["percent"] = "95" });
        var vars = await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500", ["start"] = "false" });
        Assert.Equal(90L, vars["discountPercent"]);   // 95 is more than a coupon may take off
        Assert.Equal(50L, vars["discountPrice"]);

        time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        Assert.Equal("none", (await Run(host, "price", new() { ["item"] = "Spin", ["price"] = "500" }))["discountSource"]);
    }

    [Fact]
    public async Task The_vouchers_page_lists_holders_and_gives_from_its_form()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        await Run(host, "give", Quiet(("item", "Hydrate"), ("count", "2")));

        var page = await host.Mods.PageAsync("vouchers", "vouchers");
        Assert.Equal("Vouchers", page.Title);
        Assert.Equal("2", Assert.IsType<ModStatsBlock>(page.Blocks[0]).Items[0].Value);
        var table = Assert.IsType<ModTableBlock>(page.Blocks[1]);
        Assert.Equal(new[] { "bo", "Hydrate", "2", "in 24h 0m" }, table.Rows[0].Cells);

        var result = await host.Mods.ActionAsync("vouchers", "vouchers", "give", null, new Dictionary<string, string> { ["viewer"] = "ada", ["item"] = "Spin", ["count"] = "1" });
        Assert.False(result.Failed, result.Message);
        Assert.Equal("Gave ada 1x Spin.", result.Message);
        result = await host.Mods.ActionAsync("vouchers", "vouchers", "take", table.Rows[0].Buttons[0].Arg, new Dictionary<string, string>());
        Assert.Equal("Took one Hydrate back from bo.", result.Message);
        result = await host.Mods.ActionAsync("vouchers", "vouchers", "limits", null, new Dictionary<string, string> { ["max"] = "0", ["hours"] = "86400" });
        Assert.True(result.Failed);
        Assert.Contains("from 1 to 100", result.Message);
        // Gone after is the same duration box as the Delay step: it sends seconds and refuses what is not whole hours.
        var limits = page.Blocks.OfType<ModFormBlock>().Single(f => f.Title == "Limits").Fields.Single(f => f.Name == "hours");
        Assert.Equal(("duration", "86400"), (limits.Type, limits.Value));
        result = await host.Mods.ActionAsync("vouchers", "vouchers", "limits", null, new Dictionary<string, string> { ["max"] = "3", ["hours"] = "soon" });
        Assert.Contains("whole hours, from 1 hour to 30 days", result.Message);
        result = await host.Mods.ActionAsync("vouchers", "vouchers", "limits", null, new Dictionary<string, string> { ["max"] = "3", ["hours"] = "172800" });
        Assert.Equal("Limits saved.", result.Message);
        Assert.Equal("172800", (await host.Mods.PageAsync("vouchers", "vouchers")).Blocks.OfType<ModFormBlock>().Single(f => f.Title == "Limits").Fields.Single(f => f.Name == "hours").Value);

        page = await host.Mods.PageAsync("vouchers", "discounts");
        Assert.Equal("Discounts", page.Title);
        Assert.Contains(page.Blocks.OfType<ModFormBlock>(), f => f.Title == "Channel sale");
    }

    /// <summary>The Gearworks wheel: !spin, and Sound Effect rewards (Hydrate, Airhorn), so the pool has something to offer.</summary>
    static void Library(ShowHost host)
    {
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "spin", Name = "Spin the wheel", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!spin" } } },
        });
        host.Points.UpsertCurrency(new Points.Currency { Id = "cogCoins", Name = "cogCoin", PluralName = "cogCoins" });
        host.Rewards.Save(new Rewards.Reward { Name = "Hydrate", PointsCost = 500, Currency = "cogCoins", Tags = { "Sound Effect" } });
        host.Rewards.Save(new Rewards.Reward { Name = "Airhorn", PointsCost = 300, Currency = "cogCoins", Tags = { "Sound Effect" } });
        host.Rewards.Save(new Rewards.Reward { Name = "Lurk", PointsCost = 100, Currency = "cogCoins" });
    }

    static Task<ModActionResult> Press(ShowHost host, string action, Dictionary<string, string> values, string? arg = null) =>
        host.Mods.ActionAsync("vouchers", "vouchers", action, arg, values);

    /// <summary>Adds a prize with its + button, then saves its weight, gives and percent in the form that opens for it.</summary>
    static async Task Add(ShowHost host, string kind, string name, string gives, int weight = 1, string percent = "10-50")
    {
        var added = await Press(host, "pool-add", new(), $"{kind}|{name}");
        Assert.False(added.Failed, added.Message);
        var saved = await Press(host, "pool-save", new() { ["weight"] = weight.ToString(), ["gives"] = gives, ["percent"] = percent });
        Assert.False(saved.Failed, saved.Message);
    }

    static ModListBlock Picker(ModPage page) => page.Side!.Blocks.OfType<ModListBlock>().Single(l => l.Title is null);

    [Fact]
    public async Task The_prize_pool_sits_in_the_side_panel_with_tabs_and_a_search()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        Library(host);

        var page = await host.Mods.PageAsync("vouchers", "vouchers");
        Assert.Equal("Prize pool", page.Side!.Title);
        Assert.Equal("Vouchers", Assert.IsType<ModTableBlock>(page.Blocks[1]).Title);   // the holders stay on the left
        Assert.Equal("In the pool", Assert.IsType<ModListBlock>(page.Side.Blocks[0]).Title);
        Assert.True(Assert.IsType<ModSearchBlock>(page.Side.Blocks[1]).Live);
        // Commands, rewards, recipes and tags each have their own tab, with how many there are.
        var tabs = Assert.IsType<ModTabsBlock>(page.Side.Blocks[2]);
        Assert.Equal(new[] { "Commands 1", "Rewards 3", "Recipes 1", "Tags 0" }.Take(3), tabs.Tabs.Select(t => t.Label).Take(3));
        Assert.Equal("command", tabs.Selected);
        var spin = Assert.Single(Picker(page).Items);
        Assert.Equal(("!spin", "Runs Spin the wheel"), (spin.Name, spin.Subtitle));
        Assert.Equal("add", spin.Buttons[0].Icon);

        // Add opens a form for it; saving sets weight, what it gives and the percent range.
        Assert.Equal("Added !spin to the prize pool. Set its weight and percent off above.", (await Press(host, "pool-add", new(), "command|!spin")).Message);
        page = await host.Mods.PageAsync("vouchers", "vouchers");
        var form = page.Side!.Blocks.OfType<ModFormBlock>().Single(f => f.Title == "Command: !spin");
        Assert.Equal("10-50", form.Fields.Single(f => f.Name == "percent").Value);
        Assert.Equal("In the pool", Picker(page).Items[0].Detail);
        Assert.Contains("range like 10-50", (await Press(host, "pool-save", new() { ["weight"] = "3", ["gives"] = "Discount only", ["percent"] = "95" })).Message);
        Assert.Equal("Saved !spin: 20-40% off, weight 3.", (await Press(host, "pool-save", new() { ["weight"] = "3", ["gives"] = "Discount only", ["percent"] = "40 - 20" })).Message);

        // The Tags tab and the search: only what matches, in the open tab.
        await Press(host, "pool-tab", new(), "tag");
        var tag = Picker(await host.Mods.PageAsync("vouchers", "vouchers")).Items.Single(i => i.Name == "Sound Effect");
        Assert.Equal("2 rewards", tag.Subtitle);
        await Add(host, "tag", "Sound Effect", "Voucher only");
        await Press(host, "pool-tab", new(), "reward");
        await Press(host, "pool-search", new() { ["words"] = "hyd" });
        page = await host.Mods.PageAsync("vouchers", "vouchers");
        Assert.Equal(new[] { "Hydrate" }, Picker(page).Items.Select(i => i.Name));
        Assert.Equal("Rewards 1", Assert.IsType<ModTabsBlock>(page.Side!.Blocks.Single(b => b is ModTabsBlock)).Tabs[1].Label);
        Assert.Equal("hyd", page.Side.Blocks.OfType<ModSearchBlock>().Single().Value);
        // A search with nothing in the open tab shows the tab that has it.
        await Press(host, "pool-search", new() { ["words"] = "wheel" });
        page = await host.Mods.PageAsync("vouchers", "vouchers");
        Assert.Equal("recipe", page.Side!.Blocks.OfType<ModTabsBlock>().Single().Selected);
        Assert.Equal(new[] { "Spin the wheel" }, Picker(page).Items.Select(i => i.Name));
        await Press(host, "pool-search", new() { ["words"] = "hyd" });

        var prizes = Assert.IsType<ModListBlock>(page.Side.Blocks[0]);
        Assert.Equal(("!spin", "Command | 20-40% off", "75%"), (prizes.Items[0].Name, prizes.Items[0].Subtitle, prizes.Items[0].Detail));
        Assert.Equal(("Sound Effect", "Tag (2 rewards) | Voucher", "25%"), (prizes.Items[1].Name, prizes.Items[1].Subtitle, prizes.Items[1].Detail));

        var removed = await Press(host, "pool-remove", new(), prizes.Items[0].Buttons[1].Arg);
        Assert.Equal("Removed !spin from the prize pool.", removed.Message);
        Assert.Single(Assert.IsType<ModListBlock>((await host.Mods.PageAsync("vouchers", "vouchers")).Side!.Blocks[0]).Items);

        // The page draws the pool in its right panel, and the Discounts page stays one column.
        var def = host.Mods.Find("vouchers")!.Manifest!.Pages;
        var view = new Presentation.ModPageView(host, new PresentationTests.FakeShell(), "vouchers", def[0]);
        await view.LoadAsync();
        Assert.False(view.IsProblem, view.Message);
        Assert.True(view.HasSide);
        Assert.Equal("Prize pool", view.SideTitle);
        Assert.Contains(view.SideBlocks, b => b is Presentation.ModSearchView { HasButton: false });
        Assert.False(view.SideBlocks.OfType<Presentation.ModListView>().First().HasPictures);
        // Typing in the live search filters the list without pressing Enter.
        var search = view.SideBlocks.OfType<Presentation.ModSearchView>().Single();
        search.Value = "air";
        await ModTests.Until(() => view.SideBlocks.OfType<Presentation.ModListView>().Last().Items.Select(i => i.Name).SequenceEqual(new[] { "Airhorn" }));
        Assert.Equal("air", search.Value);
        var discounts = new Presentation.ModPageView(host, new PresentationTests.FakeShell(), "vouchers", def[1]);
        await discounts.LoadAsync();
        Assert.True(discounts.HasSide);
        Assert.Equal("On sale", discounts.SideTitle);
    }

    [Fact]
    public async Task Give_a_prize_gives_a_matching_voucher_or_coupon_in_the_percent_range()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        Library(host);

        Assert.Contains("the prize pool is empty", (await Assert.ThrowsAsync<StepException>(() => Run(host, "give-prize", Quiet()))).Message);

        // Only a discount on !spin: every prize is a coupon for !spin, 10 to 50 percent off, that Price with discount finds.
        await Add(host, "command", "!spin", "Discount only");
        var percents = new HashSet<long>();
        for (var i = 0; i < 40; i++)
        {
            var vars = await Run(host, "give-prize", Quiet());
            Assert.Equal("discount", vars["prizeKind"]);
            Assert.Equal("!spin", vars["prizeItem"]);
            var percent = Convert.ToInt64(vars["prizePercent"]);
            Assert.InRange(percent, 10, 50);
            percents.Add(percent);
            var price = await Run(host, "price", new() { ["item"] = "!spin", ["price"] = "1000", ["start"] = "false" });
            Assert.Equal(percent, Convert.ToInt64(price["discountPercent"]));
        }
        Assert.True(percents.Count > 3, "the percent is picked at random in the range");

        // Only vouchers for the Sound Effect tag: any reward with the tag, picked at random, and Use voucher takes it.
        await Press(host, "pool-remove", new(), "command|!spin");
        await Add(host, "tag", "Sound Effect", "Voucher only");
        await Press(host, "limits", new() { ["max"] = "100", ["hours"] = "86400" });
        var items = new HashSet<string>();
        for (var i = 0; i < 30; i++)
        {
            var vars = await Run(host, "give-prize", Quiet());
            Assert.Equal("voucher", vars["prizeKind"]);
            Assert.Equal(100L, Convert.ToInt64(vars["prizePercent"]));
            items.Add((string)vars["prizeItem"]!);
        }
        Assert.Equal(new[] { "Airhorn", "Hydrate" }, items.Order());
        Assert.Equal(true, (await Run(host, "use", new() { ["item"] = "Hydrate" }))["voucherUsed"]);

        // A full viewer's voucher is voided when the prize can only be a voucher.
        await Press(host, "limits", new() { ["max"] = "1", ["hours"] = "86400" });
        var full = await Run(host, "give-prize", Quiet());
        Assert.Equal("voided", full["prizeKind"]);
        Assert.Equal(0L, Convert.ToInt64(full["prizePercent"]));
    }

    [Fact]
    public async Task Give_a_prize_can_force_a_voucher_or_a_set_percent_off()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        Library(host);
        await Press(host, "limits", new() { ["max"] = "100", ["hours"] = "86400" });
        // Like a wheel: one slot is always a voucher, another always 25% off, both picked from the same pool.
        await Add(host, "tag", "Sound Effect", "Voucher or discount", percent: "10-50");
        await Add(host, "reward", "Lurk", "Discount only", percent: "40");

        for (var i = 0; i < 20; i++)
        {
            var v = await Run(host, "give-prize", Quiet(("gives", "Voucher")));
            Assert.Equal("voucher", v["prizeKind"]);
            Assert.Contains((string)v["prizeItem"]!, new[] { "Airhorn", "Hydrate" });   // Lurk only gives discounts
            var c = await Run(host, "give-prize", Quiet(("gives", "Discount"), ("percent", "25")));
            Assert.Equal(("discount", 25L), ((string)c["prizeKind"]!, Convert.ToInt64(c["prizePercent"])));
        }

        // Forcing a kind nothing in the pool gives, or a percent out of range, says what to change.
        await Press(host, "pool-remove", new(), "tag|Sound Effect");
        Assert.Contains("nothing in the prize pool gives a voucher", (await Assert.ThrowsAsync<StepException>(() => Run(host, "give-prize", Quiet(("gives", "Voucher"))))).Message);
        Assert.Contains("Use a number from 1 to 90", (await Assert.ThrowsAsync<StepException>(() => Run(host, "give-prize", Quiet(("gives", "Discount"), ("percent", "95"))))).Message);
        Assert.Equal(40L, Convert.ToInt64((await Run(host, "give-prize", Quiet()))["prizePercent"]));
    }

    static Task<ModActionResult> PressDiscounts(ShowHost host, string action, Dictionary<string, string> values, string? arg = null) =>
        host.Mods.ActionAsync("vouchers", "discounts", action, arg, values);

    [Fact]
    public async Task Discounts_puts_commands_and_reward_tags_on_sale_from_the_same_picker()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        Library(host);
        async Task<(long Price, string Source)> Price(string item)
        {
            var v = await Run(host, "price", new() { ["item"] = item, ["price"] = "1000", ["start"] = "false" });
            return (Convert.ToInt64(v["discountPrice"]), (string)v["discountSource"]!);
        }

        // The panel is the same picker as the prize pool's, with its own buttons and its own tab and search.
        var page = await host.Mods.PageAsync("vouchers", "discounts");
        Assert.Equal("On sale", page.Side!.Title);
        Assert.Equal("sale-tab", page.Side.Blocks.OfType<ModTabsBlock>().Single().Id);
        Assert.Equal("Put on sale", page.Side.Blocks.OfType<ModSearchBlock>().Single().Title);
        Assert.Contains("Nothing is on sale", page.Side.Blocks.OfType<ModListBlock>().Single(l => l.Title == "On sale now").Empty);
        Assert.Equal("sale-add", Picker(page).Items.Single(i => i.Name == "!spin").Buttons.Single().Id);
        Assert.Equal((1000L, "none"), await Price("!spin"));

        // + puts it on sale at 10% and opens its percent; saving changes it.
        Assert.Equal("!spin is on sale at 10% off. Change the percent above.", (await PressDiscounts(host, "sale-add", new(), "command|!spin")).Message);
        Assert.Contains("1 to 90", (await PressDiscounts(host, "sale-save", new() { ["percent"] = "95" })).Message);
        Assert.Equal("!spin is 30% off for everyone.", (await PressDiscounts(host, "sale-save", new() { ["percent"] = "30" })).Message);
        Assert.Equal((700L, "item"), await Price("!spin"));

        // A tag puts every reward with it on sale; others keep their price.
        await PressDiscounts(host, "sale-tab", new(), "tag");
        await PressDiscounts(host, "sale-add", new(), "tag|Sound Effect");
        await PressDiscounts(host, "sale-save", new() { ["percent"] = "20" });
        Assert.Equal((800L, "item"), await Price("Airhorn"));
        Assert.Equal((800L, "item"), await Price("Hydrate"));
        Assert.Equal((1000L, "none"), await Price("Lurk"));
        page = await host.Mods.PageAsync("vouchers", "discounts");
        var onSale = page.Side!.Blocks.OfType<ModListBlock>().Single(l => l.Title == "On sale now").Items;
        Assert.Equal(new[] { ("!spin", "Command", "30% off"), ("Sound Effect", "Tag (2 rewards)", "20% off") }, onSale.Select(i => (i.Name, i.Subtitle ?? "", i.Detail ?? "")));
        Assert.Equal("tag", page.Side.Blocks.OfType<ModTabsBlock>().Single().Selected);
        // The prize pool's picker kept its own tab.
        Assert.Equal("command", (await host.Mods.PageAsync("vouchers", "vouchers")).Side!.Blocks.OfType<ModTabsBlock>().Single().Selected);

        // A coupon counts only when it takes more off than the item sale; the channel sale wins when it is bigger.
        await Run(host, "give-discount", new() { ["item"] = "!spin", ["percent"] = "25", ["minutes"] = "12" });
        Assert.Equal((700L, "item"), await Price("!spin"));
        await Run(host, "give-discount", new() { ["item"] = "!spin", ["percent"] = "50", ["minutes"] = "12" });
        Assert.Equal((500L, "coupon"), await Price("!spin"));
        await PressDiscounts(host, "sale", new() { ["percent"] = "40", ["variable"] = "channelSale" });
        Assert.Equal((600L, "sale"), await Price("Hydrate"));

        Assert.Equal("!spin is off sale.", (await PressDiscounts(host, "sale-remove", new(), "command|!spin")).Message);
        Assert.Equal((600L, "sale"), await Price("Airhorn"));
    }

    [Fact]
    public async Task A_prize_that_left_the_show_is_skipped_with_a_warning()
    {
        using var d = new TempUserData();
        await using var host = await Start(d, new ManualTime());
        Library(host);
        await Add(host, "recipe", "Spin the wheel", "Discount only", percent: "25");
        await Add(host, "command", "!spin", "Discount only", weight: 1000, percent: "30");
        host.Runtime.Load(new[] { new Recipe { Id = "spin", Name = "Spin the wheel", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "follow" } } } });

        var vars = await Run(host, "give-prize", Quiet());
        Assert.Equal(("Spin the wheel", 25L), ((string)vars["prizeItem"]!, Convert.ToInt64(vars["prizePercent"])));
        await ModTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("there is no command called !spin now")));
        var page = await host.Mods.PageAsync("vouchers", "vouchers");
        Assert.Equal("Not found", Assert.IsType<ModListBlock>(page.Side!.Blocks[0]).Items[1].Detail);
    }
}
