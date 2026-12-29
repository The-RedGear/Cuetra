using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Modded in the left bar: the Mods page asks before a mod is turned on, and a mod's own page is drawn and its buttons work.</summary>
[Collection(ModdedCatalog.Name)]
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

            // The row: a pill, one summary line, what it may use as icons, details only when clicked open.
            Assert.Equal("Off", row.Pill);
            Assert.Equal("idle", row.Level);
            Assert.StartsWith("1.0.0 by RedGear \u00b7 Vouchers are free uses", row.Summary);
            Assert.DoesNotContain(". ", row.Summary);
            Assert.Equal(new[] { "Send chat messages", "Read and change your variables", "See who is in chat", "Keep its own saved data" }, row.Needs.Select(n => n.Text));
            Assert.All(row.Needs, n => Assert.False(n.IsNew));
            Assert.Contains(row.AddLines, a => a.Text == "8 steps, under Add > Modded");
            Assert.Contains(row.AddLines, a => a.Text == "2 pages: Vouchers, Discounts");
            Assert.Null(row.Problem);
            Assert.False(row.Expanded);
            row.ToggleDetails.Execute(null);
            Assert.True(row.Expanded);
            row.OpenData.Execute(null);
            Assert.True(Directory.Exists(Path.Combine(d.Paths.ModData, "vouchers")));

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
            Assert.Equal("On", row.Pill);
            Assert.Equal("ok", row.Level);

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

    static string Manifest(string needs) => $$"""
        { "id": "hello", "name": "Hello", "version": "1.2.0", "author": "Tester",
          "description": "Says hello. Nothing more.", "needs": [{{needs}}],
          "steps": [ { "id": "greet", "title": "Greet" } ] }
        """;

    const string Code = """
        public class HelloMod : CuetraMod
        {
            public override void RunStep(StepCall step) => step.Set("greeting", "hello");
        }
        """;

    [Fact]
    public async Task An_updated_mod_that_asks_for_more_shows_needs_your_OK_and_marks_the_new_ask()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Mods, "hello");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), Manifest("\"chat\""));
        File.WriteAllText(Path.Combine(dir, "Hello.cs"), Code);
        await using (var first = new ShowHost(d.Paths, writeLogFiles: false))
        {
            first.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
            await first.Mods.SetEnabledAsync("hello", true);
        }

        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), Manifest("\"chat\", \"points\""));
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        await host.Mods.Started;
        var row = Assert.Single(new ModsPage(host, new FakeShell()).Mods);
        Assert.Equal("Needs your OK", row.Pill);
        Assert.Equal("warn", row.Level);
        Assert.False(row.Enabled);
        Assert.Equal("1.2.0 by Tester \u00b7 Says hello", row.Summary);
        Assert.Contains("points", row.Problem);
        Assert.False(row.Needs.Single(n => n.Text == "Send chat messages").IsNew);
        Assert.True(row.Needs.Single(n => n.Text == "Read and change viewers' points").IsNew);
    }
}
