using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Themes for the overlays Cuetra serves to OBS: what pages get, what is saved, and the Themes page.</summary>
public class OverlayThemesTests
{
    static readonly string[] Addresses = ["/", "/chat", "/timer?id=brb&size=80", "/leaderboard?align=right", "/voice/captions", "/credits", "/goal?id=sub-goal"];
    static readonly string[] Ids = ["alerts", "chat", "timer", "leaderboard", "captions", "credits", "goal"];

    static string Get(AlertOverlay overlay, string address)
    {
        var (status, _, body) = overlay.Route($"GET {address} HTTP/1.1");
        Assert.Equal("200 OK", status);
        return Encoding.UTF8.GetString(body);
    }

    static (string Rev, string? Css) Look(AlertOverlay overlay, string id, string rev = "", string from = "/theme.json")
    {
        using var json = JsonDocument.Parse(Get(overlay, $"{from}?for={id}&rev={rev}"));
        return (json.RootElement.GetProperty("rev").GetString()!, json.RootElement.GetProperty("css").GetString());
    }

    static string StyleOf(string page) => Regex.Match(page, "<style id=\"cuetra-theme\">(.*?)</style>", RegexOptions.Singleline).Groups[1].Value;

    static (AlertOverlay Overlay, OverlayThemes Themes, ActivityLog Log) Serve(TempUserData d)
    {
        var log = new ActivityLog();
        var themes = new OverlayThemes(d.Paths.Overlays, log);
        return (new AlertOverlay(0) { Folder = d.Paths.Overlays, Themes = themes }, themes, log);
    }

    // ------------------------------------------------------------------ what pages get

    [Fact]
    public void Until_a_theme_is_picked_no_overlay_gets_any_style_and_nothing_is_written()
    {
        using var d = new TempUserData();
        var (overlay, themes, log) = Serve(d);
        using (overlay)
        {
            for (var i = 0; i < Ids.Length; i++)
            {
                Assert.Equal("", StyleOf(Get(overlay, Addresses[i])));
                Assert.Equal("", Look(overlay, Ids[i]).Rev);
                Assert.Null(themes.For(Ids[i]));
            }
            Assert.False(File.Exists(Path.Combine(d.Paths.Overlays, OverlayThemes.FileName)));
            Assert.Empty(log.Snapshot());
        }
    }

    [Fact]
    public void A_theme_dresses_every_overlay_at_its_old_address_and_the_original_look_takes_it_all_off()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            var before = Addresses.Select(a => Get(overlay, a)).ToList();
            themes.UseEverywhere("neon");
            foreach (var a in Addresses) Assert.Contains("--cuetra-accent:#00E1FF", StyleOf(Get(overlay, a)));
            themes.UseEverywhere(OverlayThemes.Original);
            Assert.Equal(before, Addresses.Select(a => Get(overlay, a)));
        }
    }

    [Fact]
    public void The_goal_bar_wears_a_theme_and_keeps_a_color_picked_for_the_goal()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            themes.UseEverywhere("midnight");
            var page = Get(overlay, "/goal?id=sub-goal");
            Assert.Contains("#g{background:", StyleOf(page));
            Assert.Contains("--fill: var(--bar, var(--cuetra-accent,", page);
            Assert.DoesNotContain("--bar", StyleOf(page));
        }
    }

    [Fact]
    public void Every_overlay_a_theme_can_dress_is_in_the_preview_with_sample_data()
    {
        using var d = new TempUserData();
        var (overlay, _, _) = Serve(d);
        using (overlay)
        {
            var scene = Get(overlay, "/theme-preview?show=all");
            foreach (var o in OverlayTheme.Overlays)
            {
                // Once in the picture of all of them, once alone.
                Assert.Equal(2, Regex.Matches(scene, $@"^\s+{o.Id}: \[", RegexOptions.Multiline).Count);
                Assert.Contains("window.__cuetraPreview", Get(overlay, "/theme-preview/" + o.Id));
            }
            Assert.Contains("'/goals': () => [{ id: 'preview'", Get(overlay, "/theme-preview/goal"));
        }
    }

    [Fact]
    public void One_overlay_can_differ_from_the_rest_in_either_direction()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            themes.UseEverywhere("midnight");
            themes.UseOn("chat", "cozy");
            themes.UseOn("timer", OverlayThemes.Original);
            Assert.Equal("cozy", themes.For("chat")!.Id);
            Assert.Equal("midnight", themes.For("alerts")!.Id);
            Assert.Equal("", StyleOf(Get(overlay, "/timer")));

            // Its own choice stays when the rest changes, and is saved.
            themes.UseEverywhere("brass");
            var again = new OverlayThemes(d.Paths.Overlays, new ActivityLog());
            Assert.Equal(("cozy", "brass"), (again.For("chat")!.Id, again.For("alerts")!.Id));
            Assert.Null(again.For("timer"));

            themes.UseOn("chat", null);
            themes.UseOn("timer", null);
            Assert.Equal(("brass", "brass"), (themes.For("chat")!.Id, themes.For("timer")!.Id));
        }
    }

    [Fact]
    public void An_open_overlay_hears_about_a_change_once_and_only_when_it_is_about_that_overlay()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            var page = Get(overlay, "/chat");
            Assert.Contains("<script src=\"/theme.js\" data-overlay=\"chat\" data-rev=\"\">", page);
            Assert.Contains("/theme.json", Get(overlay, "/theme.js"));
            Assert.Null(Look(overlay, "chat").Css);

            themes.UseEverywhere("broadcast");
            var (rev, css) = Look(overlay, "chat");
            Assert.NotEqual("", rev);
            Assert.Equal(StyleOf(Get(overlay, "/chat")), css);
            Assert.Null(Look(overlay, "chat", rev).Css);

            themes.UseOn("alerts", "neon");
            Assert.Equal((rev, null), Look(overlay, "chat", rev));

            // Back to the original look: empty CSS, which is not the same as no news.
            themes.UseEverywhere(OverlayThemes.Original);
            Assert.Equal(("", ""), Look(overlay, "chat", rev));
        }
    }

    [Fact]
    public void A_page_that_asks_while_Cuetra_is_opening_keeps_the_look_it_has()
    {
        using var overlay = new AlertOverlay(0);
        Assert.Equal(("ABC123", null), Look(overlay, "chat", "ABC123"));
        Assert.Equal("", StyleOf(Get(overlay, "/chat")));
    }

    [Fact]
    public void Your_own_pages_are_served_untouched_and_can_ask_for_the_theme_values()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            const string mine = "<html><head><style>p { color: red }</style></head><body><p>Mine</p></body></html>";
            File.WriteAllText(Path.Combine(d.Paths.Overlays, "mine.html"), mine);
            themes.UseEverywhere("neon");
            Assert.Equal(mine, Get(overlay, "/o/mine.html"));

            var css = Look(overlay, "").Css!;
            Assert.Contains("--cuetra-box:", css);
            Assert.Contains("--cuetra-font:", css);
            // Values and fonts only: no rule that could restyle a page of yours.
            Assert.All(Regex.Matches(css, @"([^{}]+)\{"), m => Assert.Contains(m.Groups[1].Value.Trim(), new[] { ":root", "@font-face" }));
        }
    }

    [Fact]
    public void Everything_a_theme_needs_comes_from_this_PC()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            foreach (var theme in OverlayTheme.BuiltIns)
            {
                themes.UseEverywhere(theme.Id);
                foreach (var id in Ids)
                {
                    var css = Look(overlay, id).Css!;
                    Assert.DoesNotMatch("https?:|@import", css);
                    var fonts = Regex.Matches(css, @"url\([""']?([^""')]+)").Select(m => m.Groups[1].Value).ToList();
                    Assert.NotEmpty(fonts);
                    foreach (var font in fonts)
                    {
                        var (status, type, body) = overlay.Route($"GET {font} HTTP/1.1");
                        Assert.Equal(("200 OK", "font/woff2"), (status, type));
                        Assert.Equal("wOF2", Encoding.ASCII.GetString(body, 0, 4));
                    }
                }
            }
            Assert.Equal("404 Not Found", overlay.Route("GET /fonts/OFL.txt HTTP/1.1").Status);
            Assert.Equal("404 Not Found", overlay.Route("GET /fonts/../_themes.json HTTP/1.1").Status);
        }
    }

    // ------------------------------------------------------------------ readable

    [Fact]
    public void Built_in_themes_read_over_any_video_exactly_as_drawn()
    {
        Assert.Equal(5, OverlayTheme.BuiltIns.Count);
        foreach (var t in OverlayTheme.BuiltIns)
        {
            Assert.True(OverlayColors.Worst(t.Text, t.Box, t.Solid / 100.0) >= OverlayColors.TextRatio, t.Name);
            Assert.True(t.SameLook(t.Safe()), t.Name);
        }
    }

    [Theory]
    [InlineData("#808080", "#808080", 100)]
    [InlineData("#FFFFFF", "#FFFFFF", 80)]
    [InlineData("#000000", "#000000", 0)]
    [InlineData("#FFFFFF", "#101010", 10)]
    [InlineData("#FF0000", "#00AA00", 50)]
    [InlineData("#777777", "#FFF6E8", 60)]
    public void Any_colors_you_pick_are_drawn_so_text_still_reads(string text, string box, int solid)
    {
        var safe = new OverlayTheme { Text = text, Box = box, Solid = solid }.Safe();
        Assert.Equal(box, safe.Box);
        Assert.True(OverlayColors.Worst(safe.Text, safe.Box, safe.Solid / 100.0) >= OverlayColors.TextRatio, $"{safe.Text} on {safe.Box} at {safe.Solid}%");
    }

    [Fact]
    public void Contrast_counts_video_that_matches_the_text_as_unreadable()
    {
        Assert.Equal(21, OverlayColors.Worst("#FFFFFF", "#000000", 1), 1);
        Assert.Equal(1, OverlayColors.Worst("#808080", "#000000", 0));
        Assert.Equal("#1E90FF", OverlayColors.Readable("#1E90FF", "#000000", 1, 4.5));
        Assert.NotEqual("#0000FF", OverlayColors.Readable("#0000FF", "#000000", 1, 4.5));
    }

    // ------------------------------------------------------------------ your own themes

    [Fact]
    public void Your_theme_is_saved_changed_renamed_and_deleted()
    {
        using var d = new TempUserData();
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            var look = themes.Find("cozy")!;
            look.Accent = "#123456";
            var mine = themes.SaveNew(" Jack's look ", look);
            Assert.Equal("Jack's look", mine.Name);
            Assert.Equal("cozy", mine.Style);
            themes.UseEverywhere(mine.Id);
            var (rev, css) = Look(overlay, "chat");
            Assert.Contains("--cuetra-accent:#123456", css);

            look.Accent = "#654321";
            themes.Update(mine.Id, look);
            Assert.Contains("--cuetra-accent:#654321", Look(overlay, "chat", rev).Css);
            themes.Rename(mine.Id, "Friday show");
            var again = new OverlayThemes(d.Paths.Overlays, new ActivityLog());
            Assert.Equal(("Friday show", "#654321", false), (again.For("chat")!.Name, again.For("chat")!.Accent, again.For("chat")!.BuiltIn));

            // Deleted while overlays wear it: everywhere goes back to the original look, one overlay to the rest.
            themes.UseOn("chat", mine.Id);
            themes.Delete(mine.Id);
            Assert.Equal(OverlayThemes.Original, themes.Everywhere);
            Assert.Null(themes.OwnChoice("chat"));
            Assert.Equal("", Look(overlay, "chat").Rev);
            Assert.Equal(5, themes.All.Count);
        }
    }

    [Fact]
    public void Built_in_themes_cannot_be_changed_and_names_are_not_used_twice()
    {
        using var d = new TempUserData();
        var themes = new OverlayThemes(d.Paths.Overlays, new ActivityLog());
        var look = themes.Find("neon")!;
        Assert.Throws<ArgumentException>(() => themes.Update("neon", look));
        Assert.Throws<ArgumentException>(() => themes.Delete("neon"));
        Assert.Throws<ArgumentException>(() => themes.Rename("neon", "Mine"));
        Assert.Throws<ArgumentException>(() => themes.UseEverywhere("gone"));
        Assert.Throws<ArgumentException>(() => themes.UseOn("nothing", "neon"));
        foreach (var bad in new[] { "", "  ", "NEON", "original look", new string('x', 41) }) Assert.Throws<ArgumentException>(() => themes.SaveNew(bad, look));
        var mine = themes.SaveNew("Mine", look);
        Assert.Contains("already", themes.NameProblem("mine"));
        Assert.Null(themes.NameProblem("mine", mine.Id));
        look.Text = "#000000";
        Assert.Equal("#EAFBFF", themes.Find("neon")!.Text);
    }

    [Fact]
    public void A_file_edited_by_hand_cannot_put_anything_but_a_look_in_the_page()
    {
        using var d = new TempUserData();
        File.WriteAllText(Path.Combine(d.Paths.Overlays, OverlayThemes.FileName), """
            { "theme": "mine-1", "mine": [ { "id": "mine-1", "name": "Odd", "style": "nope", "text": "red;}</style><script>", "box": null, "accent": "#12",
              "font": "Evil\"}</style><script>alert(1)</script>", "solid": 900, "corners": -5 }, null, { "id": "neon", "name": "Not neon" } ] }
            """);
        var (overlay, themes, _) = Serve(d);
        using (overlay)
        {
            var css = StyleOf(Get(overlay, "/chat"));
            Assert.Contains("--cuetra-text:#F4F6FF", css);
            Assert.DoesNotContain("<", css);
            var t = themes.For("chat")!.Normalized();
            Assert.Equal(("midnight", 100, 0), (t.Style, t.Solid, t.Corners));
            Assert.Equal("Neon", themes.Find("neon")!.Name);
        }
    }

    [Fact]
    public void A_broken_file_is_named_in_Activity_and_never_written_over()
    {
        using var d = new TempUserData();
        var file = Path.Combine(d.Paths.Overlays, OverlayThemes.FileName);
        File.WriteAllText(file, "{ not json");
        var (overlay, themes, log) = Serve(d);
        using (overlay)
        {
            var entry = Assert.Single(log.Snapshot());
            Assert.Equal(ActivityLevel.Error, entry.Level);
            Assert.Contains(OverlayThemes.FileName, entry.Message);
            Assert.Equal("", StyleOf(Get(overlay, "/chat")));
            Assert.Throws<ArgumentException>(() => themes.UseEverywhere("neon"));
            Assert.Equal("{ not json", File.ReadAllText(file));
        }
    }

    [Fact]
    public void A_theme_that_is_gone_gives_the_original_look_and_says_so()
    {
        using var d = new TempUserData();
        File.WriteAllText(Path.Combine(d.Paths.Overlays, OverlayThemes.FileName), """{ "theme": "neon", "overlays": { "chat": "mine-gone" } }""");
        var (overlay, themes, log) = Serve(d);
        using (overlay)
        {
            Assert.Null(themes.For("chat"));
            Assert.Equal("neon", themes.For("alerts")!.Id);
            var entry = Assert.Single(log.Snapshot());
            Assert.Equal(ActivityLevel.Warning, entry.Level);
            Assert.Contains("mine-gone", entry.Message);
        }
    }

    // ------------------------------------------------------------------ the Themes page

    static async Task WithPage(Func<OverlayThemesPage, AppSession, PresentationTests.FakeShell, Task> test)
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
            await test(Assert.IsType<OverlayThemesPage>(shell.Find("Themes").Page), session, ui);
    }

    static void Pick(OverlayThemesPage page, string id) => page.Selected = page.Cards.Single(c => c.Id == id);

    [Fact]
    public Task Picking_and_adjusting_changes_the_preview_and_not_OBS() => WithPage((page, session, _) =>
    {
        var overlay = session.Host.Overlay;
        Assert.True(page.Selected.IsOriginal);
        Assert.False(page.CanAdjust);
        Assert.Equal(7, page.Overlays.Count);

        Pick(page, "midnight");
        var (rev, css) = Look(overlay, "chat", "", "/theme-preview/theme.json");
        Assert.Contains("--cuetra-accent:#8B7CFF", css);
        page.Colors.Single(c => c.Title == "Accent").Hex = "ff8800";
        page.Corners = 3;
        page.Font = "Nunito";
        css = Look(overlay, "chat", rev, "/theme-preview/theme.json").Css;
        Assert.Contains("--cuetra-accent:#FF8800", css);
        Assert.Contains("Nunito", css);
        Assert.True(page.IsEdited && page.HasUnsavedEdits);

        // Half a color code changes nothing and says what to type.
        page.Colors[3].Hex = "##14b8a6";
        Assert.Equal("#14b8a6", page.Colors[3].Hex);
        Assert.Equal("#14B8A6", page.Colors[3].Color);

        page.Colors[0].Hex = "#12";
        Assert.NotNull(page.Colors[0].Problem);
        Assert.Equal("#F4F6FF", page.Colors[0].Color);

        Assert.Equal("", Look(overlay, "chat").Rev);
        Assert.EndsWith("/theme-preview?show=all", page.PreviewAddress);
        Assert.Equal(200, (int)HttpStatus(overlay, page.PreviewAddress));
        page.Show = page.Shows.Single(x => x.Id == "chat");
        Assert.EndsWith("/theme-preview?show=chat", page.PreviewAddress);
        page.Undo.Execute(null);
        Assert.False(page.HasUnsavedEdits);
        Assert.Equal(14, page.Corners);
        return Task.CompletedTask;
    });

    static int HttpStatus(AlertOverlay overlay, string address) => int.Parse(overlay.Route($"GET {new Uri(address).PathAndQuery} HTTP/1.1").Status[..3]);

    [Fact]
    public Task Using_a_changed_theme_saves_it_as_yours_first() => WithPage((page, session, ui) =>
    {
        var themes = session.Host.OverlayThemes;
        Pick(page, "brass");
        page.Corners = 22;

        page.UseEverywhere.Execute(null);   // the name box is cancelled
        Assert.Equal(OverlayThemes.Original, themes.Everywhere);
        Assert.True(page.IsEdited);

        ui.Answers.Enqueue(x =>
        {
            var ask = Assert.IsType<PromptDialog>(x);
            Assert.Equal("My Brass", ask.Text);
            ask.Text = "Friday show";
            ask.Ok.Execute(null);
        });
        page.UseEverywhere.Execute(null);
        var mine = themes.For("credits")!;
        Assert.Equal(("Friday show", 22, "brass"), (mine.Name, mine.Corners, mine.Style));
        Assert.Equal(mine.Id, page.Selected.Id);
        Assert.Equal("On all overlays", page.Selected.Detail);
        Assert.Contains("Friday show", page.NowText);
        Assert.False(page.CanUse);

        // From here Save changes the theme overlays wear, without asking.
        page.Solid = 100;
        Assert.Equal("Save changes", page.SaveText);
        page.Save.Execute(null);
        Assert.Equal(100, themes.For("chat")!.Solid);

        ui.Answers.Enqueue(x => { Assert.Contains("wear this theme", Assert.IsType<ConfirmDialog>(x).Message); x.Ok.Execute(null); });
        page.Delete.Execute(null);
        Assert.Null(themes.For("chat"));
        Assert.True(page.Selected.IsOriginal);
        return Task.CompletedTask;
    });

    [Fact]
    public Task One_overlay_is_changed_from_its_row_and_its_address_is_the_one_OBS_has() => WithPage((page, session, ui) =>
    {
        var themes = session.Host.OverlayThemes;
        var chat = page.Overlays.Single(o => o.Title == "Chat");
        Assert.Equal(session.Host.Overlay.Url.TrimEnd('/') + "/chat", chat.Address);
        chat.Copy.Execute(null);
        Assert.Equal(chat.Address, ui.Clipboard);

        ui.Clipboard = null;
        page.PageMenu().Single(m => m.Header == "Copy OBS address").Children!.Single(m => m.Header == "Chat").Command!.Execute(null);
        Assert.Equal(chat.Address, ui.Clipboard);

        chat.Choice = chat.Choices.Single(c => c.Id == "neon");
        Assert.Equal("neon", themes.OwnChoice("chat"));
        Assert.Null(themes.For("alerts"));
        Assert.Equal("On chat", page.Cards.Single(c => c.Id == "neon").Detail);

        chat = page.Overlays.Single(o => o.Title == "Chat");
        Assert.Equal("neon", chat.Choice.Id);
        chat.Choice = chat.Choices[0];
        Assert.Null(themes.OwnChoice("chat"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Colors_that_would_not_read_are_explained_and_saving_on_quit_keeps_every_change() => WithPage((page, session, _) =>
    {
        Pick(page, "cozy");
        Assert.Null(page.Note);
        page.Colors.Single(c => c.Title == "Text").Hex = "#FFF6E8";
        Assert.Contains("readable", page.Note);
        Pick(page, "neon");
        page.Corners = 1;
        page.SaveEdits();
        Assert.False(page.HasUnsavedEdits);
        Assert.Equal(new[] { "My Cozy", "My Neon" }, session.Host.OverlayThemes.All.Where(t => !t.BuiltIn).Select(t => t.Name));
        Assert.Equal("My Neon", page.Selected.Name);
        return Task.CompletedTask;
    });
}
