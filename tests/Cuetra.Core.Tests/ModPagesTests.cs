using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Modded in the left bar: the Mods page asks before a mod is turned on, and a mod's own page is drawn and its buttons work.</summary>
public class ModPagesTests
{
    [Fact]
    public async Task The_Mods_page_asks_first_and_a_mods_page_draws_and_answers_its_buttons()
    {
        using var d = new TempUserData();
        var target = Path.Combine(d.Paths.Mods, "vouchers");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(VoucherModTests.ModFolder())) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));

        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        var session = new AppSession(host);
        var ui = new FakeShell();
        var shell = new ShellViewModel(session, ui);
        await using (session)
        {
            // Modded holds the Mods page and one page per page the mod declares.
            var modded = shell.Nav.Single(n => n.Title == "Modded");
            Assert.Equal(new[] { "Mods", "Vouchers", "Discounts" }, modded.Pages.Select(p => p.Title));

            var row = Assert.Single(shell.Mods.Mods);
            Assert.Equal("Vouchers and Discounts", row.Name);
            Assert.False(row.Enabled);
            Assert.Contains("Send chat messages", row.Access);
            Assert.Contains(row.Adds, a => a.StartsWith("Steps: Give voucher", StringComparison.Ordinal));

            // A mod that is off says so on its page instead of drawing it.
            var vouchers = (ModPageView)shell.Find("Vouchers").Page;
            await vouchers.LoadAsync();
            Assert.True(vouchers.IsProblem);
            Assert.Contains("turned off", vouchers.Message);

            // Saying no to the question keeps it off.
            row.Enabled = true;
            await ModTests.Until(() => ui.Dialogs.Count == 1);
            var ask = Assert.IsType<ConfirmDialog>(ui.Dialogs[0]);
            Assert.Contains("Send chat messages", ask.Message);
            Assert.False(row.Enabled);
            Assert.Equal(ModState.Off, host.Mods.Find("vouchers")!.State);

            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            row.Enabled = true;
            await ModTests.Until(() => host.Mods.Find("vouchers")!.State == ModState.On, 90);
            Assert.True(row.Enabled);
            Assert.Equal("On", row.State);

            host.WatchTime.SetViewers("twitch", new[] { ("11", "bo", "Bo") });
            await vouchers.LoadAsync();
            Assert.False(vouchers.IsProblem);
            Assert.Contains(vouchers.Blocks, b => b is ModTableView { IsEmpty: true });
            var give = vouchers.Blocks.OfType<ModFormView>().First(f => f.Title == "Give a voucher");
            give.Fields.Single(f => f.Name == "viewer").Value = "@bo";
            give.Fields.Single(f => f.Name == "item").Value = "Hydrate";
            give.Submit.Command.Execute(null);
            await ModTests.Until(() => vouchers.Message is not null);
            Assert.Equal("Gave bo 1x Hydrate.", vouchers.Message);
            Assert.False(vouchers.IsProblem);
            var table = vouchers.Blocks.OfType<ModTableView>().First();
            var holder = Assert.Single(table.Rows);
            Assert.Contains("bo", holder.Cells);
            Assert.Equal("Take one back", Assert.Single(holder.Buttons).Label);

            // A mistake in the form comes back as the mod's own words, marked as a problem.
            give = vouchers.Blocks.OfType<ModFormView>().First(f => f.Title == "Give a voucher");
            give.Submit.Command.Execute(null);
            await ModTests.Until(() => vouchers.IsProblem);
            Assert.Equal("Fill in Viewer and Item.", vouchers.Message);

            // Turning it off asks nothing and stops it.
            row.Enabled = false;
            await ModTests.Until(() => host.Mods.Find("vouchers")!.State == ModState.Off);
            Assert.Single(ui.Dialogs.Skip(1));
        }
    }
}
