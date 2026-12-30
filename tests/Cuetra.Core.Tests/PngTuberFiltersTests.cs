using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>PNG Tuber slice 6: filters on the whole avatar or one part, in every expression or one, with a fade between.</summary>
public class PngTuberFiltersTests
{
    static byte[] Png(int w, int h)
    {
        var b = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    static string Temp(string name, byte[] bytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    static PngFilter F(string kind, double amount, string color = "") => new() { Kind = kind, Amount = amount, Color = color };

    [Fact]
    public void Kinds_css_blends_and_the_color_matrix_do_the_browser_sums()
    {
        // Names, ids and a few plain words all find a kind; every kind is in the list once.
        Assert.Equal("seethrough", PngFilters.Kind("See-through")!.Id);
        Assert.Equal("grayscale", PngFilters.Kind("black and white")!.Id);
        Assert.Equal("shift", PngFilters.Kind("Color shift")!.Id);
        Assert.Null(PngFilters.Kind("sparkle"));
        Assert.Equal(12, PngFilters.Kinds.Select(k => k.Id).Distinct().Count());
        Assert.All(PngFilters.Kinds.Where(k => k.Id is "glow" or "outline" or "shadow"), k => Assert.True(k.HasColor));

        // Clean keeps amounts in range and gives a color only where one is needed.
        Assert.Equal(300, PngFilters.Clean(F("saturation", 900))!.Amount);
        Assert.Equal("#FFFFFF", PngFilters.Clean(F("glow", 5, "nonsense"))!.Color);
        Assert.Equal("", PngFilters.Clean(F("blur", 5, "#FF0000"))!.Color);
        Assert.Null(PngFilters.Clean(F("sparkle", 5)));
        Assert.Equal("-25°", PngFilters.AmountText(F("shift", -25)));

        // CSS, in order.
        Assert.Equal("hue-rotate(-25deg) saturate(160%) drop-shadow(0 0 6px rgba(255,0,0,1))",
            PngFilters.Css([F("shift", -25), F("saturation", 160), F("glow", 6, "#FF0000")]));
        Assert.Equal("opacity(70%)", PngFilters.Css([F("seethrough", 30)]));
        Assert.Equal(4, PngFilters.Css([F("outline", 3, "#000000")]).Split("drop-shadow").Length - 1);
        Assert.Equal("none", PngFilters.Css([]));

        // The same kinds slide; different kinds fade out and in, so nothing jumps.
        var slid = PngFilters.Blend([F("glow", 0, "#000000")], [F("glow", 10, "#FFFFFF")], 0.5);
        Assert.Equal(5, Assert.Single(slid).Amount, 6);
        Assert.Equal("#808080", slid[0].Color);
        var mixed = PngFilters.Blend([F("blur", 10)], [F("saturation", 200)], 0.25);
        Assert.Equal(["blur", "saturation"], mixed.Select(x => x.Kind));
        Assert.Equal(7.5, mixed[0].Amount, 6);    // blur on its way to 0
        Assert.Equal(125, mixed[1].Amount, 6);    // saturation on its way from 100
        Assert.Equal("saturation", Assert.Single(PngFilters.Blend([F("blur", 10)], [F("saturation", 200)], 1)).Kind);

        // The stage's color matrix: neutral amounts change nothing; invert and black and white do what CSS does.
        Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], PngFilters.ColorMatrix([F("saturation", 100), F("shift", 0), F("brightness", 100)]).Select(v => Math.Round(v, 6)));
        var inv = PngFilters.ColorMatrix([F("invert", 100)]);
        Assert.Equal((-1.0, 1.0), (inv[0], inv[3]));
        var bw = PngFilters.ColorMatrix([F("grayscale", 100)]);
        Assert.Equal(bw[0], bw[4], 6);            // every channel reads the same gray
        Assert.Equal(1, bw[0] + bw[1] + bw[2], 6);
        var both = PngFilters.ColorMatrix([F("brightness", 50), F("invert", 100)]);   // half as bright, then inverted
        Assert.Equal((-0.5, 1.0), (both[0], both[3]));
    }

    [Fact]
    public void Showing_stacks_every_expression_then_its_own_then_steps_and_simple_has_only_the_whole_avatar()
    {
        var a = new PngAvatar { Mode = PngAvatar.PartsMode, Expressions = { new PngExpression(), new PngExpression { Id = "angry", Name = "Angry" } } };
        a.Parts.Add(new PngPart { Id = "body", Name = "Body" });
        a.Filters.Add(new PngFilterList { Expression = "angry", Filters = { F("shift", -25) } });
        a.Filters.Add(new PngFilterList { Filters = { F("glow", 6, "#FF0000") } });
        a.Filters.Add(new PngFilterList { Part = "body", Filters = { F("saturation", 160) } });
        a.Filters.Add(new PngFilterList { Part = "gone", Filters = { F("blur", 3) } });

        var normal = PngFilters.Showing(a, "default");
        Assert.Equal(["glow"], normal[""].Select(f => f.Kind));
        Assert.Equal(["saturation"], normal["body"].Select(f => f.Kind));
        Assert.False(normal.ContainsKey("gone"));

        var angry = PngFilters.Showing(a, "angry", [("", "", F("invert", 100))]);
        Assert.Equal(["glow", "shift", "invert"], angry[""].Select(f => f.Kind));
        Assert.Contains("Whole avatar: Glow 6 px, Color shift -25°", PngFilters.Summary(a, angry));
        Assert.Contains("Body: Saturation 160%", PngFilters.Summary(a, angry));

        a.Mode = PngAvatar.Simple;
        Assert.Equal([""], PngFilters.Showing(a, "default").Keys);
    }

    [Fact]
    public async Task Filters_are_saved_sent_to_the_browser_source_and_steps_add_them_for_a_while()
    {
        using var d = new TempUserData();
        var activity = new ActivityLog();
        using (var tuber = new PngTuberService(d.Paths.PngTuber, activity, watch: false))
        {
            tuber.SetMode(true);
            var body = tuber.AddPart("Body")!;
            var angry = tuber.AddExpression("Angry")!;
            tuber.Avatar.Filters.Add(new PngFilterList { Part = body.Id, Expression = angry.Id, Filters = { F("shift", -25), F("glow", 6, "#FF0000") } });
            tuber.Avatar.FadeMs = 300;
            tuber.Save();

            // /pngtuber.json carries the saved lists and the fade; /pngtuber/live what shows now.
            var json = JsonSerializer.Serialize(tuber.Data());
            Assert.Contains("\"fade\":300", json);
            Assert.Contains($"\"part\":\"{body.Id}\",\"expression\":\"{angry.Id}\"", json);
            Assert.Empty(JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("filters").EnumerateArray());
            tuber.SetExpression("Angry");
            var live = JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("filters")[0];
            Assert.Equal(body.Id, live.GetProperty("part").GetString());
            Assert.Equal("shift", live.GetProperty("filters")[0].GetProperty("kind").GetString());
            Assert.Equal("Body: Color shift -25°, Glow 6 px", tuber.Variable("pngFilters"));

            // A step's filter is on top, not saved, and comes off by itself.
            var v = JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("v").GetInt64();
            tuber.AddFilter("", "", F("glow", 20, "#FF0000"), 0.3);
            Assert.True(JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("v").GetInt64() > v);   // browser sources hear at once
            Assert.Contains("Whole avatar: Glow 20 px", (string)tuber.Variable("pngFilters")!);
            Assert.DoesNotContain(Cuetra.Core.Storage.AtomicFile.ReadJson<PngAvatar>(tuber.AvatarFile)!.Filters.SelectMany(l => l.Filters), x => x.Amount == 20);
            for (var i = 0; i < 100 && tuber.AddedFilters().Count > 0; i++) await Task.Delay(20);
            Assert.Empty(tuber.AddedFilters());

            // Remove takes step filters off, and saved ones only when asked.
            tuber.AddFilter(body.Id, "", F("blur", 2), 0);
            Assert.Equal(1, tuber.RemoveFilters(null, null, "blur", saved: false));
            Assert.Equal(2, tuber.Avatar.Filters.Single().Filters.Count);
            Assert.Equal(1, tuber.SetFilterAmount(body.Id, null, "glow", 12));
            Assert.Equal(12, tuber.Avatar.Filters.Single().Filters[1].Amount);
        }

        // It comes back from avatar.json; a filter Cuetra does not know is skipped and said in Activity.
        var file = Path.Combine(d.Paths.PngTuber, "default", "avatar.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"shift\"", "\"sparkle\""));
        using (var again = new PngTuberService(d.Paths.PngTuber, activity, watch: false))
        {
            Assert.Equal(300, again.Avatar.FadeMs);
            Assert.Contains(activity.Snapshot(), e => e.Message.Contains("filter Cuetra does not know, \"sparkle\", on Body"));
            again.SetExpression("Angry");
            Assert.Equal("Body: Glow 12 px", again.Variable("pngFilters"));

            // Deleting the expression or the part takes its filters with it.
            again.RemoveExpression(again.Avatar.FindExpression("Angry")!.Id);
            Assert.Empty(again.Avatar.Filters);
            var body = again.Avatar.FindPart("Body")!;
            again.Avatar.Filters.Add(new PngFilterList { Part = body.Id, Filters = { F("blur", 2) } });
            again.RemovePart(body);
            Assert.Empty(again.Avatar.Filters);
        }

        // The browser source eases filters with the same sums.
        Assert.Contains("function blend(from, to, f)", PngTuberSource.Html);
        Assert.Contains("hue-rotate(", PngTuberSource.Html);
        Assert.Contains("fadeFilters(ms)", PngTuberSource.Html);
        Assert.Contains("requestAnimationFrame(frame)", PngTuberSource.Html);
    }

    [Fact]
    public async Task Steps_add_a_timed_flash_remove_filters_and_set_amounts_with_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var t = host.PngTuber;
        t.AddExpression("Angry");
        host.Store.Save(new Recipe { Id = "flash", Name = "Flash", Steps =
        {
            Make.Step("pngtuber.filter-add", ("kind", "%which%"), ("amount", "%howMuch%"), ("color", "#FF3B30"), ("seconds", "0.3")),
            Make.Step("log", ("message", "NOW=%pngFilters%")),
        } });
        host.Store.Save(new Recipe { Id = "stay", Name = "Stay", Steps =
        {
            Make.Step("pngtuber.filter-add", ("expression", "Angry"), ("kind", "Saturation"), ("amount", "150"), ("seconds", "")),
            Make.Step("pngtuber.filter-amount", ("kind", "saturation"), ("amount", "+20")),
        } });
        host.Store.Save(new Recipe { Id = "off", Name = "Off", Steps = { Make.Step("pngtuber.filter-remove", ("kind", "any")) } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.filter-add", ("kind", "Sparkle")) } });
        host.Store.Save(new Recipe { Id = "simple", Name = "Simple", Steps = { Make.Step("pngtuber.filter-add", ("part", "Hat"), ("kind", "Blur")) } });
        host.Store.Save(new Recipe { Id = "none", Name = "None", Steps = { Make.Step("pngtuber.filter-amount", ("kind", "Blur"), ("amount", "3")) } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("flash", new Dictionary<string, object?> { ["which"] = "glow", ["howMuch"] = "16" });
        Assert.True(r.Success, r.Error);
        var f = Assert.Single(t.AddedFilters()).Filter;
        Assert.Equal(("glow", 16.0, "#FF3B30"), (f.Kind, f.Amount, f.Color));
        Assert.Contains("NOW=Whole avatar: Glow 16 px", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        for (var i = 0; i < 100 && t.AddedFilters().Count > 0; i++) await Task.Delay(20);
        Assert.Empty(t.AddedFilters());   // the flash is over

        Assert.True((await host.Runtime.RunAsync("stay")).Success);
        var stay = Assert.Single(t.AddedFilters());
        Assert.Equal(170, stay.Filter.Amount);
        Assert.Equal(t.Avatar.FindExpression("Angry")!.Id, stay.Expression);
        Assert.Equal("", t.Variable("pngFilters"));    // only in Angry
        t.SetExpression("Angry");
        Assert.Equal("Whole avatar: Saturation 170%", t.Variable("pngFilters"));
        await Task.Delay(100);
        Assert.Single(t.AddedFilters());              // until changed: it stays
        Assert.True((await host.Runtime.RunAsync("off")).Success);
        Assert.Empty(t.AddedFilters());

        Assert.Contains("Filter takes Color shift, Saturation", (await host.Runtime.RunAsync("bad")).Error);
        Assert.Contains("is in Simple, so filters go on the whole avatar", (await host.Runtime.RunAsync("simple")).Error);
        Assert.Contains("there is no Blur filter", (await host.Runtime.RunAsync("none")).Error);

        Assert.Equal(NameList.PngPart, NameLists.Of("pngtuber.filter-add", "part"));
        Assert.Equal(NameList.PngExpression, NameLists.Of("pngtuber.filter-remove", "expression"));
        Assert.Contains("pngFilters", PngTuberService.VariableNames);
    }

    [Fact]
    public async Task The_page_adds_filters_to_the_avatar_or_a_part_and_the_stage_fades_between_expressions()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var tuber = session.Host.PngTuber;
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);

            // Simple: only the whole avatar, and with one expression nothing to pick for In.
            Assert.False(page.ShowFilterOn);
            Assert.False(page.ShowFilterIn);
            Assert.True(page.HasNoFilters);
            var menu = page.ListMenu(PngTuberPage.AddFilterMenu)!;
            Assert.Equal(PngFilters.Kinds.Length, menu.Count);
            menu.Single(m => m.Header == "Glow").Command!.Execute(null);
            var glow = Assert.Single(page.FilterRows);
            Assert.True(glow.HasColor);
            glow.Amount = 10;
            Assert.Equal("10 px", glow.AmountText);
            ui.Answers.Enqueue(dlg => { ((LookDialog)dlg).PickColor.Execute("#FF3B30"); dlg.Ok.Execute(null); });
            glow.PickColor.Execute(null);
            Assert.Equal("#FF3B30", glow.Color);
            var saved = tuber.Avatar.FilterList("", "")!.Filters.Single();
            Assert.Equal((10.0, "#FF3B30"), (saved.Amount, saved.Color));

            // The stage shows it.
            page.Animate(1);
            page.Animate(2);
            Assert.Equal("glow", Assert.Single(page.StageFilters).Kind);

            // A second expression with its own filter: In appears, and the stage eases into it.
            page.AddExpression.Execute(null);
            Assert.True(page.ShowFilterIn);
            page.FilterInOne = true;
            Assert.True(page.HasNoFilters);
            page.AddFilter(PngFilters.Kind("Color shift")!);
            Assert.Equal(tuber.PickedExpression, tuber.Avatar.Filters.Single(l => l.Expression.Length > 0).Expression);
            page.FadeMs = 400;
            Assert.Equal("400 ms", page.FadeText);
            page.Animate(3);
            Assert.Equal(["glow", "shift"], page.StageFilters.Select(f => f.Kind));   // an edit shows at once

            tuber.ResetExpression();   // back to the first: the shift fades out over 400 ms
            page.Animate(4);
            page.Animate(4.2);
            var mid = page.StageFilters.Single(f => f.Kind == "shift");
            Assert.InRange(mid.Amount, 1, 29);
            page.Animate(4.5);
            Assert.Equal(["glow"], page.StageFilters.Select(f => f.Kind));
            page.FiltersPreview = false;
            Assert.Empty(page.StageFilters);
            page.FiltersPreview = true;

            // Parts: On picks the part; the list tags it; a part's filters reach its picture on the stage.
            page.UseParts.Execute(null);
            Assert.True(page.ShowFilterOn);
            page.FilterInEvery = true;
            page.FilterOnPart = true;
            Assert.Equal(tuber.Avatar.Main().Name, page.FilterPartName);
            page.AddFilter(PngFilters.Kind("Blur")!);
            page.AddFilter(PngFilters.Kind("Shadow")!);
            Assert.Equal("2 filters", page.PartRows.Single(r => r.Part == tuber.Avatar.Main()).FilterTag);
            Assert.True(page.FilterRows[1].HasSoftness);
            page.FilterRows[1].MoveUp.Execute(null);
            Assert.Equal(["Shadow", "Blur"], page.FilterRows.Select(r => r.Name));
            page.Animate(6);
            Assert.Equal(["shadow", "blur"], page.StageParts.Single().Filters.Select(f => f.Kind));
            page.FilterRows[0].Remove.Execute(null);
            Assert.Equal("Blur", page.PartRows.Single(r => r.Part == tuber.Avatar.Main()).FilterTag);

            // A step's saved change shows in the panel.
            tuber.SetFilterAmount(tuber.Avatar.Main().Id, null, "blur", 9);
            Assert.Equal("9 px", Assert.Single(page.FilterRows).AmountText);

            // The stage can not draw color filters somewhere: it says so and offers the browser.
            page.FilterOnWhole = true;
            Assert.False(page.ShowsBrowserPreview);
            page.StageColorsFailed("no shader");
            tuber.SetExpression(tuber.Avatar.Expressions[1].Id);
            page.Animate(8);
            Assert.True(page.ShowsBrowserPreview);
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("the stage can not show color filters"));
        }
    }

    [Fact]
    public async Task Filters_stay_with_their_avatar_through_switching_steps_and_packs()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var all = session.Host.PngTubers;
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            var first = session.Host.PngTuber;
            page.ListMenu(PngTuberPage.AddFilterMenu)!.Single(m => m.Header == "Glow").Command!.Execute(null);
            Assert.Single(page.FilterRows);

            // A new avatar starts with no filters, and the panel follows the avatar on show.
            page.AddAvatar.Execute(null);
            var second = session.Host.PngTuber;
            Assert.NotSame(first, second);
            Assert.True(page.HasNoFilters);
            Assert.Contains("\"filters\":[]", JsonSerializer.Serialize(second.Data()));

            // A step with the Avatar box changes the one not on show.
            session.Host.Store.Save(new Recipe { Id = "f", Name = "Flash", Steps = { Make.Step("pngtuber.filter-add", ("kind", "Blur"), ("amount", "3"), ("avatar", "My avatar")) } });
            session.Host.ReloadRecipes();
            var r = await session.Host.Runtime.RunAsync("f");
            Assert.True(r.Success, r.Error);
            Assert.Contains("Blur", $"{first.Variable("pngFilters")}");
            Assert.Equal("", $"{second.Variable("pngFilters")}");
            Assert.Empty(JsonDocument.Parse(second.LiveJson()).RootElement.GetProperty("filters").EnumerateArray());

            page.AvatarTiles[0].Pick.Execute(null);
            Assert.Same(first, session.Host.PngTuber);
            Assert.Equal("Glow", Assert.Single(page.FilterRows).Name);

            // A pack carries the saved filters (not the ones a step added).
            var file = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n") + PngPack.Extension);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            all.ExportPack(first, file);
            var (copy, said) = all.AddPack(file);
            Assert.NotNull(copy);
            Assert.Equal("glow", copy!.Avatar.Filters.Single().Filters.Single().Kind);
            Assert.DoesNotContain("Blur", $"{copy.Variable("pngFilters")}");
        }
    }
}
