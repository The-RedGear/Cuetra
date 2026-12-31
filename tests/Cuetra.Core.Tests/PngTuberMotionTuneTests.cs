using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Each motion has its own strength, speed and easing: how it starts, plays and ends.</summary>
public class PngTuberMotionTuneTests
{
    static PngPartMotion Talking(string kinds) => new() { Talk = kinds, Strength = 100, Speed = 1 };
    static PngTalk Since(double start) => new(true, start, double.MaxValue);

    [Fact]
    public void Each_motion_has_its_own_strength_and_speed()
    {
        var m = Talking("squash, tilt");
        var t = 0.37;
        var before = PngAnimate.Motion(m, t, Since(5));
        m.TuneToChange("tilt").Strength = 0;
        var noTilt = PngAnimate.Motion(m, t, Since(5));
        Assert.Equal(0, noTilt.Turn, 6);
        // Squash is left alone.
        Assert.Equal(before.Sy, noTilt.Sy, 6);

        m.TuneToChange("squash").Strength = 200;
        var doubled = PngAnimate.Motion(m, t, Since(5));
        Assert.Equal((1 - before.Sy) * 2, 1 - doubled.Sy, 6);

        // A faster tilt reaches a different point in its swing at the same moment.
        var tilt = Talking("tilt");
        var normal = PngAnimate.Motion(tilt, 0.1, Since(5)).Turn;
        tilt.TuneToChange("tilt").Speed = 2;
        Assert.NotEqual(normal, PngAnimate.Motion(tilt, 0.1, Since(5)).Turn, 3);
    }

    [Fact]
    public void Start_and_end_ease_a_talking_motion_in_and_out_at_its_own_pace()
    {
        var talk = new PngTalk(true, 0, double.MaxValue);
        Assert.Equal(0, talk.Level(300, 300), 6);
        Assert.Equal(0.5, new PngTalk(true, 0.15, double.MaxValue).Level(300, 300), 6);
        Assert.Equal(1, new PngTalk(true, 0.3, double.MaxValue).Level(300, 300), 6);
        // Start 0: full strength the moment you talk.
        Assert.Equal(1, talk.Level(0, 300), 6);

        // Stopped 0.1 s ago after talking a while, with a 400 ms end: still settling.
        var settling = new PngTalk(false, 2, 0.1).Level(150, 400);
        Assert.InRange(settling, 0.5, 0.99);
        Assert.Equal(0, new PngTalk(false, 2, 0.4).Level(150, 400), 6);
        // End 0 stops at once.
        Assert.Equal(0, new PngTalk(false, 2, 0.01).Level(150, 0), 6);
        // A short blip that never got going does not jump up when it stops.
        Assert.True(new PngTalk(false, 0.05, 0.01).Level(1000, 400) < 0.01);
        Assert.Equal(0, PngTalk.Quiet.Level(150, 200), 6);
    }

    [Fact]
    public void Play_shapes_the_swing_sharp_or_gentle()
    {
        Assert.Equal(0.5, PngAnimate.Wave(0.5, 50), 6);
        Assert.True(PngAnimate.Wave(0.5, 0) > 0.5);     // sharp: out at the ends sooner
        Assert.True(PngAnimate.Wave(0.5, 100) < 0.5);   // gentle: lingers near rest
        Assert.Equal(-PngAnimate.Wave(0.5, 80), PngAnimate.Wave(-0.5, 80), 6);
        Assert.Equal(1, PngAnimate.Wave(1, 0), 6);
        Assert.Equal(1, PngAnimate.Wave(1, 100), 6);
    }

    [Fact]
    public void Old_avatars_without_tunes_move_exactly_as_before()
    {
        var m = new PngPartMotion { Idle = "float", Talk = "bounce", Strength = 60, Speed = 1.3 };
        var p = PngAnimate.Motion(m, 1.7, Since(5));
        var expectedFloat = -14 * 0.6 * Math.Sin(2 * Math.PI * 1.7 * 1.3 / 3);
        var expectedBounce = -18 * 0.6 * Math.Abs(Math.Sin(2 * Math.PI * 1.7 * 1.3 * 2.2));
        Assert.Equal(expectedFloat + expectedBounce, p.Dy, 6);
    }

    [Fact]
    public async Task The_page_adjusts_the_picked_motion_and_the_browser_source_gets_it()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            Assert.False(page.HasTuneKinds);
            page.SetMotion(idle: true, "sway", on: true);
            page.SetMotion(idle: false, "squash", on: true);
            Assert.Equal(["Sway", "Squash"], page.TuneKinds);
            Assert.Equal("Sway", page.TuneKind);
            Assert.False(page.TuneIsTalk);   // idle motions always run, so no Start or End

            page.TuneKind = "Squash";
            Assert.True(page.TuneIsTalk);
            page.TuneStrength = 180;
            page.TuneIn = 404;
            page.TunePlay = 90;
            page.TuneOut = 0;
            Assert.Equal(("180%", "400 ms", "Gentle", "At once"), (page.TuneStrengthText, page.TuneInText, page.TunePlayText, page.TuneOutText));
            var tune = session.Host.PngTuber.Avatar.Main().Motion.Tune("squash");
            Assert.Equal((180, 400, 90, 0), (tune.Strength, tune.InMs, tune.Play, tune.OutMs));
            Assert.Equal(100, session.Host.PngTuber.Avatar.Main().Motion.Tune("sway").Strength);

            // The browser source gets each motion's settings and does the same sums.
            var json = System.Text.Json.JsonSerializer.Serialize(session.Host.PngTuber.Data());
            Assert.Contains("\"tunes\":[{\"kind\":\"squash\",\"strength\":180,\"speed\":1,\"inMs\":400,\"play\":90,\"outMs\":0}]", json);
            Assert.Contains("function level(tune", PngTuberSource.Html);
            Assert.Contains("const wave = ", PngTuberSource.Html);

            page.ResetTune.Execute(null);
            Assert.Equal(100, session.Host.PngTuber.Avatar.Main().Motion.Tune("squash").Strength);
            page.OnHidden();
        }
    }

    [Fact]
    public async Task Picking_a_motion_to_adjust_does_not_loop_when_the_list_clears_its_pick()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            page.SetMotion(idle: true, "float", on: true);
            page.SetMotion(idle: false, "squash", on: true);
            page.SetMotion(idle: false, "tilt", on: true);

            // Like the list on screen: a new list clears its pick, which sets the pick to nothing.
            var depth = 0;
            page.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(PngTuberPage.TuneKinds)) return;
                if (++depth > 20) throw new InvalidOperationException("The motion list keeps changing: this crashed Cuetra.");
                page.TuneKind = null;
                depth--;
            };
            page.TuneKind = "Tilt";
            Assert.Equal("Tilt", page.TuneKind);
            page.TuneKind = "Squash";
            Assert.Equal("Squash", page.TuneKind);
            page.TuneStrength = 150;
            Assert.Equal(150, session.Host.PngTuber.Avatar.Main().Motion.Tune("squash").Strength);

            // Turning a motion off changes the list once and keeps the pick on one that is still on.
            page.SetMotion(idle: false, "squash", on: false);
            Assert.Equal(["Float", "Tilt"], page.TuneKinds);
            Assert.Contains(page.TuneKind, page.TuneKinds);
            page.OnHidden();
        }
    }

    [Fact]
    public async Task A_step_adjusts_one_motion_and_saves()
    {
        using var d = new TempUserData();
        await using var host = new Hosting.ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe { Id = "t", Name = "Tune", Steps =
        {
            Make.Step("pngtuber.motion", ("talk", "tilt")),
            Make.Step("pngtuber.motion-tune", ("motion", "tilt"), ("strength", "+50"), ("start", "0"), ("play", "%gentle%")),
            Make.Step("log", ("message", "TUNE=%pngMotionStrength% %pngMotionStart% %pngMotionPlay% %pngMotionEnd%")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.motion-tune", ("motion", "spin")) } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("t", new Dictionary<string, object?> { ["gentle"] = "80" });
        Assert.True(r.Success, r.Error);
        var tune = host.PngTuber.Avatar.Main().Motion.Tune("tilt");
        Assert.Equal((150, 0, 80, 200), (tune.Strength, tune.InMs, tune.Play, tune.OutMs));
        Assert.Contains("TUNE=150 0 80 200", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));

        // Saved: the avatar file has it.
        var saved = File.ReadAllText(Directory.GetFiles(d.Paths.PngTuber, "*.json", SearchOption.AllDirectories).Single(f => File.ReadAllText(f).Contains("\"tunes\"")));
        Assert.Contains("\"strength\": 150", saved);

        Assert.Contains("Motion takes breathe, float, sway", (await host.Runtime.RunAsync("bad")).Error);
    }
}
