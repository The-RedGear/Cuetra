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
            Assert.Equal(new[] { "Send chat messages", "Read and change your variables", "See who is in chat", "See your chat commands, rewards, recipes and tags (it cannot change them)", "Keep its own saved data" }, row.Needs.Select(n => n.Text));
            Assert.All(row.Needs, n => Assert.False(n.IsNew));
            Assert.Contains(row.AddLines, a => a.Text == "9 steps, under Add > Modded");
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

    [Fact]
    public async Task A_mod_that_does_not_start_shows_its_problem_on_its_row_only_not_again_above_the_list()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Mods, "hello");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), Manifest(""));
        File.WriteAllText(Path.Combine(dir, "Hello.cs"), "public class HelloMod : CuetraMod\n{\n    int x = ;\n}\n");
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        var ui = new FakeShell();
        var page = new ModsPage(host, ui);
        var row = Assert.Single(page.Mods);

        ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));   // "Turn on Hello?"
        await page.TurnAsync(row, true);
        Assert.Contains("Hello.cs line 3", row.Problem);
        Assert.Null(page.Message);

        await page.RestartAsync(row);
        Assert.Contains("Hello.cs line 3", row.Problem);
        Assert.Null(page.Message);

        // Fixed: Start again says so above the list.
        File.WriteAllText(Path.Combine(dir, "Hello.cs"), "public class HelloMod : CuetraMod { }\n");
        await page.RestartAsync(row);
        Assert.Null(row.Problem);
        Assert.Equal("Hello started again.", page.Message);
    }

    static void InstallPages(TempUserData d, string id, string name, string pages)
    {
        var dir = Path.Combine(d.Paths.Mods, id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), $$"""{ "id": "{{id}}", "name": "{{name}}", "pages": [ {{pages}} ] }""");
        File.WriteAllText(Path.Combine(dir, "Mod.cs"), "public class PagesMod : CuetraMod { }");
    }

    static IReadOnlyList<string> PagesIn(ShellViewModel shell, string place) => shell.Nav.Single(n => n.Title == place).Pages.Select(p => p.Title).ToList();

    [Fact]
    public async Task A_mod_page_goes_where_it_asks_moves_where_the_streamer_puts_it_and_is_found_by_search()
    {
        using var d = new TempUserData();
        InstallPages(d, "music", "Music Box", """
            { "id": "player", "title": "Player", "place": "overlays", "words": "song tunes" },
            { "id": "stats", "title": "Stats" },
            { "id": "lost", "title": "Lost", "place": "Nowhere" }
            """);

        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(session, new FakeShell());
            // The mod asked for Overlays (any case): its page is the last one there, and in the menu's tabs.
            Assert.Equal("Player", PagesIn(shell, "Overlays").Last());
            Assert.Contains(shell.Nav.Single(n => n.Title == "Overlays").Tabs, t => t.Title == "Player");
            // No place asked: Modded. A place Cuetra does not have: Modded, and Activity says which places there are.
            Assert.Equal(new[] { "Mods", "Stats", "Lost" }, PagesIn(shell, "Modded"));
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("Music Box: its page Lost asks for \"Nowhere\"") && e.Message.Contains("Overlays"));

            // The search bar finds a mod page by its words, its mod's name and its title.
            shell.Search.Open();
            foreach (var query in new[] { "tunes", "music box", "player" })
            {
                shell.Search.Query = query;
                Assert.Contains(shell.Search.Results, r => r.Title == "Player");
            }
            shell.Search.Query = "music box";
            Assert.Contains(shell.Search.Results, r => r.Title == "Stats");

            // Show in, on the page's menu, lists every place that has pages, with the one it is in checked.
            var player = shell.Find("Player");
            var showIn = Assert.Single(((ModPageView)player.Page).PageMenu(), m => m.Header == "Show in");
            Assert.Equal(true, showIn.Children!.Single(c => c.Header == "Overlays").IsChecked);
            Assert.DoesNotContain(showIn.Children!, c => c.Header is "Home" or "Live" or "Connections");
            Assert.Contains(showIn.Children!, c => c.Header == "Modded");

            // The streamer moves it: it leaves Overlays and joins Voice at once, and stays open if it was.
            shell.Go(player);
            showIn.Children!.Single(c => c.Header == "Voice").Command!.Execute(null);
            Assert.Equal("Player", PagesIn(shell, "Voice").Last());
            Assert.DoesNotContain("Player", PagesIn(shell, "Overlays"));
            Assert.Same(player.Page, shell.Current);
            Assert.Equal("Voice", shell.Place?.Title);
        }

        // Cuetra opens again: the streamer's choice beats the mod's.
        await using (var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false)))
        {
            var shell = new ShellViewModel(session, new FakeShell());
            Assert.Equal("Player", PagesIn(shell, "Voice").Last());
            Assert.DoesNotContain("Player", PagesIn(shell, "Overlays"));
        }
    }

    [Fact]
    public async Task Pages_of_a_mod_added_or_taken_away_show_in_the_menu_without_a_restart()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var shell = new ShellViewModel(session, new FakeShell());
        Assert.Equal(new[] { "Mods" }, PagesIn(shell, "Modded"));

        InstallPages(d, "music", "Music Box", """{ "id": "player", "title": "Player" }""");
        await session.Host.Mods.ReloadAsync();
        Assert.Equal(new[] { "Mods", "Player" }, PagesIn(shell, "Modded"));
        Assert.Contains(shell.Nav.Single(n => n.Title == "Modded").Tabs, t => t.Title == "Player");
        // Settings > Navigation lists it too, so it can be hidden like any page.
        Assert.Contains(shell.Settings.Navigation.Single(p => p.Title == "Modded").Pages, p => p.Title == "Player");

        shell.Go(shell.Find("Player"));
        Directory.Delete(Path.Combine(d.Paths.Mods, "music"), recursive: true);
        await session.Host.Mods.ReloadAsync();
        Assert.Equal(new[] { "Mods" }, PagesIn(shell, "Modded"));
        // Its page was open: Cuetra goes Home instead of showing a page that is gone.
        Assert.Same(shell.Home, shell.Current);
    }

    const string Logo = """<svg viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script><path d="M0 0h24v24H0z"/></svg>""";

    static ModManifest LoadWithIcon(TempUserData d, string icon, string? svgName = "logo.svg", string svg = Logo)
    {
        var dir = Path.Combine(d.Paths.Root, "iconmod");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), $$"""{ "name": "Icon Mod", "icon": {{icon}} }""");
        if (svgName is not null) File.WriteAllText(Path.Combine(dir, svgName), svg);
        return ModManifest.Load(dir);
    }

    [Fact]
    public void A_mod_icon_is_an_svg_in_its_folder_with_a_color_and_a_tile()
    {
        using var d = new TempUserData();
        var m = LoadWithIcon(d, """{ "svg": "logo.svg", "color": "#1ed760", "tile": "#000000" }""");
        Assert.Equal("#1ED760", m.Icon!.Color);
        Assert.Equal("#000000", m.Icon.Tile);
        // Only shapes are read: the script is not.
        Assert.Single(m.Icon.Shapes.Shapes);
        // Colors left out: a white logo on Cuetra's dark tile.
        m = LoadWithIcon(d, """{ "svg": "logo.svg" }""");
        Assert.Equal("#FFFFFF", m.Icon!.Color);

        static string Problem(Func<ModManifest> load) => Assert.Throws<ModProblem>(() => load()).Message;
        Assert.Contains("not in the mod's folder", Problem(() => LoadWithIcon(d, """{ "svg": "gone.svg" }""", svgName: null)));
        Assert.Contains("not in the mod's folder", Problem(() => LoadWithIcon(d, """{ "svg": "../outside.svg" }""", svgName: "../outside.svg")));
        Assert.Contains("Write a color like", Problem(() => LoadWithIcon(d, """{ "svg": "logo.svg", "color": "green" }""")));
        Assert.Contains("an .svg file", Problem(() => LoadWithIcon(d, """{ "svg": "logo.png" }""")));
        Assert.Contains("\"icon\" is an object", Problem(() => LoadWithIcon(d, "\"logo.svg\"")));
        Assert.Contains("cannot be drawn", Problem(() => LoadWithIcon(d, """{ "svg": "logo.svg" }""", svg: "not svg at all")));
    }

    [Fact]
    public async Task A_mod_page_shows_its_mods_logo_in_the_menu_and_the_spotify_mod_has_one()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Mods, "spotify");
        Directory.CreateDirectory(dir);
        foreach (var file in Directory.GetFiles(Path.Combine(Path.GetDirectoryName(VoucherModTests.ModFolder())!, "spotify")))
            File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
        InstallPages(d, "plain", "Plain", """{ "id": "page", "title": "Plain page" }""");

        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var shell = new ShellViewModel(session, new FakeShell());
        var spotify = shell.Find("Spotify");
        Assert.True(spotify.HasLogo);
        Assert.Equal("#1ED760", spotify.LogoColor);
        Assert.Equal("#000000", spotify.LogoTile);
        Assert.NotNull(spotify.Logo!.Custom);
        // A mod without an icon keeps the page glyph.
        Assert.False(shell.Find("Plain page").HasLogo);

        // Under Add > Modded, its steps and triggers sit under the same logo, in its color.
        static IEnumerable<MenuEntry> All(IEnumerable<MenuEntry> menu) => menu.SelectMany(e => All(e.Children ?? []).Prepend(e));
        foreach (var add in new[] { shell.Recipes.StepAddMenu(_ => { }), shell.Recipes.TriggerAddMenu(_ => { }) })
        {
            var line = All(add).First(e => e.Header == "Spotify" && e.Children is { Count: > 0 });
            Assert.NotNull(line.Image!.Custom);
            Assert.Equal("#1ED760", line.ImageColor);
        }

        // The Mods page row shows the same logo; a mod without one keeps the puzzle piece.
        var rows = new ModsPage(session.Host, new FakeShell()).Mods;
        var row = rows.Single(r => r.Info.Id == "spotify");
        Assert.True(row.HasLogo);
        Assert.Equal("#1ED760", row.LogoColor);
        Assert.Equal("#000000", row.LogoTile);
        Assert.NotNull(row.Logo!.Custom);
        Assert.False(rows.Single(r => r.Info.Id == "plain").HasLogo);
    }
}
