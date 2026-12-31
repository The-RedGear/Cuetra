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
    public async Task The_motion_list_adds_adjusts_switches_off_and_removes_and_the_browser_source_gets_it()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            var m = session.Host.PngTuber.Avatar.Main().Motion;
            page.SetMotion(idle: false, "none", on: true);
            Assert.True(page.HasNoMotionRows);

            // Add motion: idle ones, then talking ones, with a colored tile each.
            page.AddMotion.Execute(null);
            Assert.True(page.MotionPickerOpen);
            Assert.Equal(["While idle", "While talking"], page.MotionPickGroups.Select(g => g.Title));
            Assert.Equal(["Breathe", "Float", "Sway"], page.MotionPickGroups[0].Items.Select(i => i.Name));
            page.MotionPickGroups[1].Items.Single(i => i.Name == "Squash").Pick.Execute(null);
            Assert.False(page.MotionPickerOpen);
            page.AddMotionKind("sway");
            Assert.Equal(["sway", "squash"], page.MotionRows.Select(r => r.Kind));   // idle first, whatever order they came in
            Assert.Equal("sway", m.Idle);
            Assert.Equal("squash", m.Talk);
            Assert.True(page.MotionRows.All(r => r.Expanded));   // a new one opens to its sliders
            Assert.False(page.MotionPickGroups[1].Items.Single(i => i.Name == "Squash").CanPick);
            page.MotionSearch = "jump";
            Assert.Equal("Hop", Assert.Single(Assert.Single(page.MotionPickGroups).Items).Name);

            var sway = page.MotionRows[0];
            var squash = page.MotionRows[1];
            Assert.False(sway.Eases);   // idle motions always run, so no Start or End
            Assert.True(squash.Eases);
            Assert.Equal((MotionLooks.IdleColor, MotionLooks.TalkColor), (sway.Color, squash.Color));
            squash.Strength = 180;
            squash.In = 404;
            squash.Play = 90;
            squash.Out = 0;
            Assert.Equal(("180%", "400 ms", "Gentle", "At once"), (squash.StrengthText, squash.InText, squash.PlayText, squash.OutText));
            Assert.Equal("Talking · 180% · 1x · Gentle", squash.Summary);
            var tune = m.Tune("squash");
            Assert.Equal((180, 400, 90, 0), (tune.Strength, tune.InMs, tune.Play, tune.OutMs));
            Assert.Equal(100, m.Tune("sway").Strength);

            // The browser source gets each motion's settings and does the same sums.
            var json = System.Text.Json.JsonSerializer.Serialize(session.Host.PngTuber.Data());
            Assert.Contains("\"tunes\":[{\"kind\":\"squash\",\"strength\":180,\"speed\":1,\"inMs\":400,\"play\":90,\"outMs\":0}]", json);
            Assert.Contains("function level(tune", PngTuberSource.Html);

            // Off: it stops running but stays listed with its settings, and comes back as it was.
            squash.On = false;
            Assert.Equal("none", m.Talk);
            Assert.Same(squash, page.MotionRows[1]);
            Assert.True(squash.Dim);
            Assert.StartsWith("Off · 180%", squash.Summary);
            Assert.Equal(PngPose.None, PngAnimate.Motion(new PngPartMotion { Talk = m.Talk, Tunes = m.Tunes }, 0.3, talk: 1));
            squash.On = true;
            Assert.Equal("squash", m.Talk);
            Assert.Equal(180, squash.Strength);
            Assert.False(m.Tune("squash").Off);

            squash.Reset.Execute(null);
            Assert.Equal(100, m.Tune("squash").Strength);
            squash.Remove.Execute(null);
            Assert.Equal(["sway"], page.MotionRows.Select(r => r.Kind));
            Assert.DoesNotContain(m.Tunes, t => t.Kind == "squash");
            page.OnHidden();
        }
    }

    [Fact]
    public async Task Dragging_a_slider_keeps_the_same_rows_so_the_list_never_rebuilds_under_you()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            page.SetMotion(idle: true, "float", on: true);
            page.SetMotion(idle: false, "squash", on: true);
            page.SetMotion(idle: false, "tilt", on: true);
            var rows = page.MotionRows.ToList();
            var changes = 0;
            page.MotionRows.CollectionChanged += (_, _) => changes++;

            // A list rebuilt on every change crashed Cuetra once: sliders and switches must leave the rows be.
            rows[1].Strength = 150;
            rows[2].Speed = 2;
            rows[2].On = false;
            rows[2].On = true;
            page.MotionStrength = 80;
            Assert.Equal(0, changes);
            Assert.Equal(rows, page.MotionRows);
            Assert.Equal(150, session.Host.PngTuber.Avatar.Main().Motion.Tune("squash").Strength);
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
