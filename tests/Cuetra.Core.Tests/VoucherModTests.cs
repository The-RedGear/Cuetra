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
        result = await host.Mods.ActionAsync("vouchers", "vouchers", "limits", null, new Dictionary<string, string> { ["max"] = "0", ["hours"] = "24" });
        Assert.True(result.Failed);
        Assert.Contains("from 1 to 100", result.Message);

        page = await host.Mods.PageAsync("vouchers", "discounts");
        Assert.Equal("Discounts", page.Title);
        Assert.Contains(page.Blocks.OfType<ModFormBlock>(), f => f.Title == "Channel sale");
    }
}
