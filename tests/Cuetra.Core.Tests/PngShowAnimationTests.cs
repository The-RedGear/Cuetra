using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Show and hide made of pieces (fade, grow, slide, spin, squish, blur, flip) that play together.</summary>
public class PngShowAnimationTests
{
    [Fact]
    public void Pieces_read_from_words_and_say_themselves_back()
    {
        var (a, problem) = PngShowAnimation.Parse("slide below, spin 180 counterclockwise, fade, 500 ms, bouncy");
        Assert.Null(problem);
        Assert.Equal("slide below 100%, spin counterclockwise 180°, fade 0%, 500 ms, bouncy", a!.Text());
        Assert.True(a.HideBackwards);

        // Up and down read as top and below; numbers take % or °; pop and cut still work.
        Assert.Equal("slide top 40%, flip over 90°", string.Join(", ", PngShowAnimation.Parse("slide up 40%, flip over").Animation!.Pieces.Select(PngShowAnimation.Text)));
        Assert.Equal(PngShowAnimation.Bouncy, PngShowAnimation.Parse("pop").Animation!.Feel);
        Assert.Empty(PngShowAnimation.Parse("cut").Animation!.Pieces);

        Assert.Contains("is not a piece", PngShowAnimation.Parse("wiggle").Problem);
        Assert.Contains("Slide goes below, top, left, right", PngShowAnimation.Parse("slide sideways").Problem);
        Assert.Contains("Spin takes 0° to 1080°", PngShowAnimation.Parse("spin 5000").Problem);
        Assert.Contains("0 to 5000 ms", PngShowAnimation.Parse("fade, 9000 ms").Problem);
        Assert.Contains("at least one piece", PngShowAnimation.Parse(" ").Problem);
    }

    [Fact]
    public void The_browser_source_script_declares_each_name_once()
    {
        // A name declared twice at the top of the script stops the whole browser source: nothing shows in OBS.
        var names = System.Text.RegularExpressions.Regex.Matches(PngTuberSource.Html, @"(?m)^  (?:let|const|function|async function) (\w+)")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.True(names.Count > 20);
        Assert.Empty(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Fact]
    public void A_hide_never_holds_its_last_frame_so_a_later_show_cannot_be_covered_by_it()
    {
        // A hide that held its hidden pose (fill: forwards) could stay under the next show: the avatar showed only
        // while an animation played, then vanished, as when a recipe hides and shows it around every spoken message.
        Assert.DoesNotContain("fill:", PngTuberSource.Html);
        Assert.Contains("const turn = ++showTurn;", PngTuberSource.Html);       // only the latest show or hide settles
        Assert.Contains("if (turn !== showTurn) return;", PngTuberSource.Html);
        Assert.Contains("setTimeout(rest, ms + 100);", PngTuberSource.Html);    // settles even when the end is held back
    }

    [Fact]
    public void Pieces_of_the_same_kind_add_up_and_the_stage_pose_follows_the_feel()
    {
        var a = PngShowAnimation.Parse("slide left 100, slide top 100, fade, 400 ms, bouncy").Animation!;
        Assert.Equal(3, a.Cleaned().Pieces.Count);   // two slides both stay
        var corner = PngShowPose.Hidden(a.Pieces);
        Assert.Equal(-1, corner.MoveX, 3);
        Assert.Equal(-1, corner.MoveY, 3);           // in from the top left corner
        Assert.Equal(0, corner.Opacity, 3);

        Assert.Equal(corner, PngShowPose.At(a, true, 0));
        Assert.Equal(PngShowPose.Shown, PngShowPose.At(a, true, 400));
        Assert.Null(PngShowPose.At(a, false, 400));                       // gone once hidden
        Assert.Equal(PngShowPose.At(a, true, 100), PngShowPose.At(a, false, 300));   // hide is the show backwards
        Assert.True(Enumerable.Range(1, 99).Any(i => PngShowPose.Ease("bouncy", i / 100.0) > 1));   // Bouncy overshoots
        Assert.Equal(0.5, PngShowPose.Ease("even", 0.5), 6);

        a.HideBackwards = false;
        a.HidePieces = [new PngShowPiece { Kind = "grow", Amount = 0 }];
        Assert.Equal(0, PngShowPose.At(a, false, 399.9)!.Value.SizeX, 2);   // its own hide pieces
        Assert.Equal(PngShowPose.Shown, PngShowPose.At(new PngShowAnimation(), true, 0));   // no pieces: shown at once
    }

    [Fact]
    public void A_hidden_avatar_rests_see_through_because_its_pictures_set_their_own_visibility()
    {
        // Hiding the wrapper with visibility let each shown picture (visibility: visible) through: the avatar came back after every hide.
        Assert.Contains(".part > img.on { visibility: visible; }", PngTuberSource.Html);
        Assert.DoesNotContain("showEl.style.visibility", PngTuberSource.Html);
        Assert.Contains("if (!on) showEl.style.opacity = 0;", PngTuberSource.Html);
    }

    [Fact]
    public void Show_and_hide_only_pays_for_a_3D_turn_or_a_blur_when_a_piece_needs_one()
    {
        // A blur of 0 and a 3D camera on every frame made show and hide choppy in OBS.
        Assert.Contains("(use.flip ? ' perspective(1200px)' : '')", PngTuberSource.Html);
        Assert.Contains("if (use.blur) o.filter = `blur(${blur}px)`;", PngTuberSource.Html);
        Assert.DoesNotContain("filter: `blur(${blur}px)`, opacity", PngTuberSource.Html);
        Assert.Contains("Object.assign(showEl.style, RESTING);", PngTuberSource.Html);
    }

    [Fact]
    public void The_old_pop_fade_and_cut_become_pieces_and_an_old_file_keeps_how_it_showed()
    {
        Assert.Equal("grow 0%, 350 ms, bouncy", PngShowAnimation.FromOld("pop", 350).Text());
        Assert.Equal("fade 0%, 600 ms, smooth", PngShowAnimation.FromOld("fade", 600).Text());
        Assert.Equal("cut, 200 ms, smooth", PngShowAnimation.FromOld("cut", 200).Text());

        // Out of range and unknown pieces are brought in range or dropped, never sent to OBS.
        var bad = new PngShowAnimation { Pieces = [new() { Kind = "spin", From = "sideways", Amount = 99999 }, new() { Kind = "wiggle" }], Ms = -5, Feel = "weird" }.Cleaned();
        Assert.Equal("spin clockwise 1080°, 0 ms, bouncy", bad.Text());

        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.PngTuber);
        using (var first = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false)) first.Add("Cozy");
        var list = Path.Combine(d.Paths.PngTuber, PngTuberAvatars.FileName);
        var json = File.ReadAllText(list);
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        var entry = node["avatars"]![0]!.AsObject();
        entry.Remove("show");
        entry["showWith"] = "fade";
        entry["showMs"] = 700;
        File.WriteAllText(list, node.ToJsonString());
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        Assert.Equal("fade 0%, 700 ms, smooth", all.ShowAnimationOf(all.Shown).Text());
    }

    [Fact]
    public async Task The_save_step_sets_show_and_its_own_hide_and_bad_words_say_what_is_wrong()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe { Id = "set", Name = "Set", Steps =
        {
            Make.Step("set", ("name", "side"), ("value", "left")),
            Make.Step("pngtuber.show-animation", ("show", "slide %side%, spin 90, 400 ms, smooth"), ("hide", "blur 30, fade")),
            Make.Step("log", ("message", "ANIM=%pngShowAnimation%")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.show-animation", ("show", "slide sideways")) } });
        host.ReloadRecipes();

        var ran = await host.Runtime.RunAsync("set");
        Assert.True(ran.Success, ran.Error);
        var a = host.PngTubers.ShowAnimationOf(host.PngTubers.Shown);
        Assert.Equal("slide left 100%, spin clockwise 90°, 400 ms, smooth", a.Text());
        Assert.False(a.HideBackwards);
        Assert.Equal(["blur", "fade"], a.HidePieces.Select(p => p.Kind));
        Assert.Contains("ANIM=slide left 100%", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        using (var doc = JsonDocument.Parse(host.PngTubers.DataJson("")!))
            Assert.Equal(2, doc.RootElement.GetProperty("show").GetProperty("hide").GetArrayLength());

        var bad = await host.Runtime.RunAsync("bad");
        Assert.Contains("Slide goes below, top, left, right", bad.Error);
        Assert.Contains("pngShowAnimation", PngTuberAvatars.VariableNames);
    }

    [Fact]
    public async Task The_page_adds_sets_and_removes_pieces_and_follows_a_step()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            var all = session.Host.PngTubers;
            var me = session.Host.PngTuber;
            Assert.Equal(["Grow"], page.ShowPieces.Select(r => r.Name));   // a new avatar pops

            page.AddShowPiece.Execute(null);
            Assert.True(page.ShowPickerOpen);
            var picks = Assert.Single(page.ShowPickGroups).Items;
            Assert.Equal(["Fade", "Grow", "Slide", "Spin", "Squish", "Blur", "Flip"], picks.Select(p => p.Name));
            Assert.True(picks.Single(p => p.Name == "Grow").CanPick);   // the same kind again is fine
            picks.Single(p => p.Name == "Slide").Pick.Execute(null);
            Assert.False(page.ShowPickerOpen);
            var slide = page.ShowPieces[1];
            Assert.True(slide.Expanded);
            slide.From = "Left";
            slide.Amount = 63;   // snaps to 5s
            Assert.Equal("Left · 65%", slide.Summary);
            page.ShowFeel = "Snappy";
            page.ShowTime = 600;
            Assert.Equal("grow 0%, slide left 65%, 600 ms, snappy", all.ShowAnimationOf(me).Text());

            var before = page.ShowPieces.ToList();
            page.ShowPieces[0].Remove.Execute(null);
            Assert.Equal(["Slide"], page.ShowPieces.Select(r => r.Name));
            Assert.Same(before[1], page.ShowPieces[0]);   // saving does not rebuild the list under you

            page.HideBackwards = false;
            Assert.True(page.HasOwnHide);
            page.AddHidePiece.Execute(null);
            page.ShowPickGroups[0].Items.Single(p => p.Name == "Spin").Pick.Execute(null);
            Assert.Equal(["Spin"], page.HidePieces.Select(r => r.Name));
            Assert.Equal(["spin"], all.ShowAnimationOf(me).HidePieces.Select(p => p.Kind));

            // A step changes it: the page follows.
            all.SetShowAnimation(me, PngShowAnimation.Parse("blur 10, flip").Animation!);
            await PresentationTests.Until(() => page.ShowPieces.Count == 2 && page.ShowPieces[0].Name == "Blur");

            // Two of a kind: the picker never grays one out.
            page.AddShowPiece.Execute(null);
            Assert.All(page.ShowPickGroups[0].Items, p => Assert.True(p.CanPick));
            page.ShowPickGroups[0].Items.Single(p => p.Name == "Blur").Pick.Execute(null);
            Assert.Equal(["Blur", "Flip", "Blur"], page.ShowPieces.Select(r => r.Name));

            // Try it plays on the stage: hide, a gap, then show, and back to rest. No browser.
            var opened = ui.Opened.Count;
            page.TryShow.Execute(null);
            Assert.True(page.IsTryingShow);
            Assert.Equal(opened, ui.Opened.Count);
            var ms = all.ShowAnimationOf(me).Ms;
            page.ShowTryFrame(100);
            Assert.Equal(1, page.ShowTryOpacity);   // starts shown
            page.ShowTryFrame(100 + ms / 2000.0);
            Assert.True(page.ShowTryBlur > 0);      // partway out, blurring
            page.ShowTryFrame(100 + (ms + PngTuberPage.TryGapMs / 2) / 1000.0);
            Assert.Equal(0, page.ShowTryOpacity);   // gone in the gap
            page.ShowTryFrame(100 + (2 * ms + PngTuberPage.TryGapMs + 50) / 1000.0);
            Assert.False(page.IsTryingShow);
            Assert.Equal(1, page.ShowTryOpacity);
            Assert.Equal(Affine.Identity, page.ShowTryPlace);
            page.OnHidden();
        }
    }

    [Fact]
    public void Show_and_hide_each_have_their_own_speed_and_each_piece_can_have_its_own_too()
    {
        var a = new PngShowAnimation
        {
            Ms = 400, HideMs = 1000, Feel = PngShowAnimation.Even,
            Pieces =
            [
                new PngShowPiece { Kind = "fade", Amount = 0 },
                new PngShowPiece { Kind = "slide", From = "below", Amount = 100, Ms = 200, HideMs = 600, Delay = 100 },
            ],
        };
        Assert.Equal(400, a.TotalMs(true));          // fade 400; slide waits 100 then 200
        Assert.Equal(1000, a.TotalMs(false));        // fade hides over 1000; slide 100 + 600
        // 200 ms into the show: the fade is halfway, and the slide, 100 ms into its 200, is halfway too.
        var mid = PngShowPose.At(a, true, 200)!.Value;
        Assert.Equal(0.5, mid.Opacity, 3);
        Assert.Equal(0.5, mid.MoveY, 3);
        // On hide the slide waits 100 ms, then takes 600: at 400 ms it is halfway out; the fade is 40% out.
        var hiding = PngShowPose.At(a, false, 400)!.Value;
        Assert.Equal(0.5, hiding.MoveY, 3);
        Assert.Equal(0.6, hiding.Opacity, 3);
        Assert.Null(PngShowPose.At(a, false, 1000));
        Assert.Equal(PngShowPose.Shown, PngShowPose.At(a, true, 400));

        // Null hide time: the same as show, as avatars saved before stay the same.
        Assert.Equal(400, new PngShowAnimation { Ms = 400 }.HideTime);
    }

    [Fact]
    public void A_piece_can_play_on_show_only_or_on_hide_only()
    {
        var a = new PngShowAnimation
        {
            Ms = 500, Feel = PngShowAnimation.Even,
            Pieces =
            [
                new PngShowPiece { Kind = "slide", From = "left", Amount = 100, When = PngShowAnimation.ShowOnly },
                new PngShowPiece { Kind = "fade", Amount = 0, When = PngShowAnimation.HideOnly },
            ],
        };
        var showing = PngShowPose.At(a, true, 250)!.Value;
        Assert.Equal(-0.5, showing.MoveX, 3);
        Assert.Equal(1, showing.Opacity, 3);         // the fade only plays on hide
        var hiding = PngShowPose.At(a, false, 250)!.Value;
        Assert.Equal(0, hiding.MoveX, 3);            // the slide only plays on show
        Assert.Equal(0.5, hiding.Opacity, 3);
        // Nothing plays on hide: it cuts.
        var showOnly = new PngShowAnimation { Ms = 500, Pieces = [new PngShowPiece { Kind = "grow", Amount = 0, When = PngShowAnimation.ShowOnly }] };
        Assert.Equal(0, showOnly.TotalMs(false));
        Assert.Null(PngShowPose.At(showOnly, false, 0));
    }

    [Fact]
    public void Per_piece_speeds_and_when_it_plays_go_through_words_and_back()
    {
        var (a, problem) = PngShowAnimation.Parse("slide below in 300ms out 600ms after 100ms, fade show only, 400 ms, hide 900 ms, snappy");
        Assert.Null(problem);
        var slide = a!.Pieces[0];
        Assert.Equal((300, 600, 100), (slide.Ms, slide.HideMs, slide.Delay));
        Assert.Equal(PngShowAnimation.ShowOnly, a.Pieces[1].When);
        Assert.Equal((400, 900), (a.Ms, a.HideTime));
        var text = a.Text();
        Assert.Equal("slide below 100% in 300ms out 600ms after 100ms, fade 0% show only, 400 ms, hide 900 ms, snappy", text);
        Assert.Equal(text, PngShowAnimation.Parse(text).Animation!.Text());
        Assert.Contains("in takes a time", PngShowAnimation.Parse("slide below in soon").Problem);
        // Out of range and unknown values are kept in range when saved.
        var clean = PngShowAnimation.Clean(new PngShowPiece { Kind = "fade", When = "sometimes", Ms = -5, Delay = 99999 })!;
        Assert.Equal((PngShowAnimation.Both, 0, PngShowAnimation.LongestMs), (clean.When, clean.Ms, clean.Delay));
    }

    [Fact]
    public void The_browser_source_gets_each_piece_s_speeds_and_works_them_out_itself()
    {
        Assert.Contains("p.hideMs || hideMs", PngTuberSource.Html);
        Assert.Contains("(p.when || 'both') !== (on ? 'hide' : 'show')", PngTuberSource.Html);
        Assert.Contains("easing: 'linear'", PngTuberSource.Html);   // the frames carry the feel, so the browser only blends
    }
}
