using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Each avatar can be shown or hidden on stream, popping, fading or cutting in and out.</summary>
public class PngTuberVisibleTests
{
    [Fact]
    public async Task Hiding_an_avatar_wakes_its_browser_sources_fires_the_trigger_and_stays_after_a_restart()
    {
        using var d = new TempUserData();
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        using (var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false))
        {
            all.Publish = (type, data) => { lock (fired) fired.Add((type, data)); return Task.CompletedTask; };
            var me = all.Shown;
            var cozy = all.Add("Cozy").Avatar!;
            Assert.True(all.IsVisible(me));
            using (var first = JsonDocument.Parse(await all.WaitAsync("", -1, "", TimeSpan.FromSeconds(1), default)))
            {
                Assert.True(first.RootElement.GetProperty("visible").GetBoolean());
                var show = first.RootElement.GetProperty("show");
                Assert.Equal("grow", show.GetProperty("pieces")[0].GetProperty("kind").GetString());   // a new avatar pops: Grow with Bouncy
                Assert.Equal("bouncy", show.GetProperty("feel").GetString());
            }
            var v = JsonDocument.Parse(me.LiveJson()).RootElement.GetProperty("v").GetInt64();
            var seen = all.FolderOf(me);

            // A waiting browser source answers as soon as it is hidden.
            var waiting = all.WaitAsync("", v, seen, TimeSpan.FromSeconds(90), default);   // answered long before the wait runs out
            Assert.True(all.SetVisible(me, false, "page"));
            var answer = await waiting.WaitAsync(Wait.Long);
            using (var doc = JsonDocument.Parse(answer)) Assert.False(doc.RootElement.GetProperty("visible").GetBoolean());
            Assert.False(all.SetVisible(me, false));   // already hidden: no trigger
            var (type, data) = Assert.Single(fired);
            Assert.Equal(PngTuberAvatars.VisibleType, type);
            Assert.Equal(("My avatar", false, "page"), (data["pngAvatar"], data["pngAvatarShown"], data["pngAvatarBy"]));
            Assert.Equal(false, all.Variable("pngAvatarShown"));

            // A pinned source for another avatar is not hidden.
            using (var cozyDoc = JsonDocument.Parse(all.DataJson("Cozy")!)) Assert.True(cozyDoc.RootElement.GetProperty("visible").GetBoolean());

            all.SetShowAnimation(me, PngShowAnimation.Parse("slide left 50, spin 90, 600 ms, snappy").Animation!);
        }
        using var again = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        Assert.False(again.IsVisible(again.Shown));
        Assert.Equal("slide left 50%, spin clockwise 90°, 600 ms, snappy", again.ShowAnimationOf(again.Shown).Text());

        // The browser source plays the pieces together.
        Assert.Contains("function showOnStream(on, anim)", PngTuberSource.Html);
        Assert.Contains("showOnStream(r.visible !== false, r.show)", PngTuberSource.Html);
    }

    [Fact]
    public void The_show_hotkey_toggles_and_is_checked_against_the_other_hotkeys()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var me = all.Shown;
        var cozy = all.Add("Cozy").Avatar!;
        Assert.Null(all.SetHotkey(cozy, "Ctrl+Alt+1"));
        Assert.Contains("already switches to Cozy", all.SetShowHotkey(me, "Ctrl+Alt+1"));
        Assert.Null(all.SetShowHotkey(me, "Ctrl+Alt+H"));
        Assert.Contains("already shows and hides My avatar", all.SetHotkey(cozy, "Ctrl+Alt+H"));
        Assert.Contains(all.Hotkeys(), h => h.Owner == "PNG Tuber show or hide My avatar");

        Assert.True(all.Pressed("Ctrl+Alt+H"));
        Assert.False(all.IsVisible(me));
        Assert.True(all.Pressed("Ctrl+Alt+H"));
        Assert.True(all.IsVisible(me));
        Assert.Same(me, all.Shown);   // showing and hiding never switches avatars
    }

    [Fact]
    public async Task A_step_shows_hides_and_toggles_and_the_trigger_is_listed()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe { Id = "hide", Name = "Hide", Steps =
        {
            Make.Step("pngtuber.visible", ("do", "hide"), ("with", "spin 360, grow 0, 800 ms")),
            Make.Step("log", ("message", "SHOWN=%pngAvatarShown%")),
        } });
        host.Store.Save(new Recipe { Id = "toggle", Name = "Toggle", Steps = { Make.Step("pngtuber.visible") } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.visible", ("do", "vanish")) } });
        host.ReloadRecipes();

        Assert.True((await host.Runtime.RunAsync("hide")).Success);
        var me = host.PngTubers.Shown;
        Assert.False(host.PngTubers.IsVisible(me));
        // With pieces is for this time only: the browser source gets them, the avatar keeps its own.
        using (var doc = JsonDocument.Parse(host.PngTubers.DataJson("")!))
        {
            var show = doc.RootElement.GetProperty("show");
            Assert.Equal(["spin", "grow"], show.GetProperty("pieces").EnumerateArray().Select(p => p.GetProperty("kind").GetString()));
            Assert.Equal(800, show.GetProperty("ms").GetInt32());
        }
        Assert.Equal("grow 0%, 350 ms, bouncy", host.PngTubers.ShowAnimationOf(me).Text());
        Assert.Contains("SHOWN=false", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.True((await host.Runtime.RunAsync("toggle")).Success);
        Assert.True(host.PngTubers.IsVisible(me));
        Assert.Contains("Do takes show, hide or toggle", (await host.Runtime.RunAsync("bad")).Error);

        Assert.Contains(Catalog.Triggers, t => t.Type == PngTuberAvatars.VisibleType);
    }

    [Fact]
    public async Task The_page_switch_hides_it_and_follows_a_hotkey()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            Assert.True(page.OnStream);
            page.OnStream = false;
            Assert.False(session.Host.PngTubers.IsVisible(session.Host.PngTuber));
            Assert.Contains("hidden on stream", page.Message);
            Assert.True(Assert.Single(page.AvatarTiles).IsHidden);

            page.ShowTime = 820;
            Assert.Equal("800 ms", page.ShowTimeText);
            page.ShowHotkey = "Ctrl+Alt+H";
            Assert.Equal("Ctrl+Alt+H", session.Host.PngTubers.ShowHotkeyOf(session.Host.PngTuber));

            // Shown again from a hotkey: the switch follows.
            var raised = false;
            page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PngTuberPage.OnStream)) raised = true; };
            session.Host.PngTubers.Pressed("Ctrl+Alt+H");
            await PresentationTests.Until(() => raised);
            Assert.True(page.OnStream);
            Assert.False(Assert.Single(page.AvatarTiles).IsHidden);
            page.OnHidden();
        }
    }
}
