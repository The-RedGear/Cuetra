using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

public class MotionCurvesTests
{
    public static TheoryData<string> Curves => new() { "Standard", "Enter", "Exit" };

    static CubicBezier Curve(string name) => name switch
    {
        "Standard" => MotionCurves.Standard,
        "Enter" => MotionCurves.Enter,
        _ => MotionCurves.Exit,
    };

    [Theory, MemberData(nameof(Curves))]
    public void A_curve_starts_at_0_ends_at_1_and_never_goes_back(string name)
    {
        var curve = Curve(name);
        Assert.Equal(0, curve.At(0));
        Assert.Equal(1, curve.At(1));
        var last = 0.0;
        for (var t = 0.01; t <= 1; t += 0.01)
        {
            var at = curve.At(t);
            Assert.InRange(at, last - 1e-9, 1);
            last = at;
        }
    }

    [Fact]
    public void Time_outside_0_to_1_holds_at_the_ends()
    {
        Assert.Equal(0, MotionCurves.Standard.At(-0.5));
        Assert.Equal(1, MotionCurves.Standard.At(3));
        Assert.Equal(0, MotionCurves.Standard.At(double.NaN));
    }

    [Fact]
    public void A_straight_curve_is_linear()
    {
        var linear = new CubicBezier(0, 0, 1, 1);
        foreach (var t in new[] { 0.1, 0.25, 0.5, 0.9 })
            Assert.Equal(t, linear.At(t), 5);
    }

    [Fact]
    public void Matches_the_browser_ease_curve()
    {
        // CSS "ease" is cubic-bezier(0.25, 0.1, 0.25, 1); at half time it is about 80% of the way.
        Assert.Equal(0.8024, new CubicBezier(0.25, 0.1, 0.25, 1).At(0.5), 3);
    }

    [Fact]
    public void Enter_is_mostly_there_early()
    {
        // cubic-bezier(0.16, 1, 0.3, 1): about 80% of the way a quarter of the way in.
        Assert.InRange(MotionCurves.Enter.At(0.25), 0.75, 0.9);
        Assert.True(MotionCurves.Exit.At(0.3) > 0.8);
        Assert.True(MotionCurves.Standard.At(0.5) > 0.8);
    }

    [Fact]
    public void A_curve_with_x_outside_0_to_1_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezier(1.2, 0, 0, 1));
    }

    [Fact]
    public void The_spring_is_crisp_lands_exactly_on_1_and_barely_passes_it()
    {
        var spring = MotionCurves.Spring;
        Assert.Equal(0, spring.At(0));
        Assert.Equal(1, spring.At(1));
        var peak = Enumerable.Range(1, 99).Max(i => spring.At(i / 100.0));
        // Stiffness 400, damping 30, mass 0.8: under 1% past, which reads as no bounce at all.
        Assert.InRange(peak, 1, 1.01);
        Assert.InRange(spring.Peak, 1, 1.01);
        // Settles in about a third of a second.
        Assert.InRange(spring.Duration.TotalMilliseconds, 250, 450);
        Assert.True(spring.At(0.5) > 0.95);
    }

    [Fact]
    public void The_switch_spring_is_lively_and_quick()
    {
        // The owner's pick: a lively spring squeezed into about 300 ms, passing its place by about an eighth.
        var s = MotionCurves.Switch;
        Assert.InRange(s.Duration.TotalMilliseconds, 250, 350);
        Assert.InRange(s.Peak, 1.08, 1.18);
        Assert.Equal(1, s.At(1));
    }

    [Fact]
    public void A_press_springs_back_with_a_small_bounce_and_selection_glides_without_one()
    {
        Assert.InRange(MotionCurves.Release.Peak, 1.08, 1.2);
        Assert.InRange(MotionCurves.Glide.Peak, 1, 1.005);
        Assert.InRange(MotionCurves.Glide.Duration.TotalMilliseconds, 350, 550);
    }

    [Fact]
    public void A_thrown_drop_keeps_its_speed_at_the_start()
    {
        var still = MotionCurves.Drop();
        var thrown = MotionCurves.Drop(velocity: 8);
        // Early on, the thrown one is further along, and it carries on past its slot a little more.
        Assert.True(thrown.At(0.05) > still.At(0.05) + 0.05);
        Assert.True(thrown.Peak > still.Peak);
        Assert.Equal(1, thrown.At(1));
        // Thrown the wrong way, it first goes back, then comes home.
        var back = MotionCurves.Drop(velocity: -8);
        Assert.True(back.At(0.02) < 0);
        Assert.Equal(1, back.At(1));
    }

    [Fact]
    public void A_spring_with_no_starting_speed_is_the_same_as_before()
    {
        var a = new Spring(300, 60, 1);          // heavily damped: the two-curve branch
        var b = new Spring(300, 60, 1, velocity: 0);
        foreach (var t in new[] { 0.1, 0.3, 0.7 }) Assert.Equal(a.At(t), b.At(t), 9);
        Assert.Equal(1, a.Peak);
    }

    [Fact]
    public void The_picks_match_the_owners_choices_from_the_motion_lab()
    {
        Assert.Equal(300, MotionPicks.PageIn.TotalMilliseconds);
        Assert.Equal(280, MotionPicks.TabIn.TotalMilliseconds);
        Assert.Equal(300, MotionPicks.PopupIn.TotalMilliseconds);
        Assert.Equal(0.96, MotionPicks.PopupFrom);
        Assert.Equal(0.94, MotionPicks.MenuFrom);
        Assert.Equal(300, MotionPicks.DialogIn.TotalMilliseconds);
        Assert.Equal(40, MotionPicks.DialogRise);
        Assert.Equal(300, MotionPicks.Fold.TotalMilliseconds);
        Assert.Equal(280, MotionPicks.NewLine.TotalMilliseconds);
        Assert.Equal(150, MotionPicks.HoverOut.TotalMilliseconds);
        Assert.Equal(0.94, MotionPicks.PressTo);
        Assert.Equal(140, MotionPicks.PressDown.TotalMilliseconds);
        Assert.Equal(300, MotionPicks.ToastIn.TotalMilliseconds);
        Assert.Equal(600, MotionPicks.Count.TotalMilliseconds);
        Assert.Equal(360, MotionPicks.ShakeTime.TotalMilliseconds);
        // Leaving is always quicker than arriving.
        Assert.True(MotionPicks.PageOut < MotionPicks.PageIn);
        Assert.True(MotionPicks.TabOut < MotionPicks.TabIn);
        Assert.True(MotionPicks.PopupOut < MotionPicks.PopupIn);
        Assert.True(MotionPicks.DialogOut < MotionPicks.DialogIn);
        Assert.True(MotionPicks.ToastOut < MotionPicks.ToastIn);
    }

    [Fact]
    public void A_shake_starts_and_ends_in_place_and_dies_away()
    {
        var s = MotionPicks.Shake;
        Assert.Equal(0, s[0]);
        Assert.Equal(0, s[^1]);
        for (var i = 2; i < s.Count - 1; i++) Assert.True(Math.Abs(s[i]) <= Math.Abs(s[i - 1]) + 1e-9);
    }

    [Theory]
    [InlineData(0, 3, 1)]
    [InlineData(5, 2, -1)]
    [InlineData(2, 2, 0)]
    [InlineData(-1, 2, 0)]
    [InlineData(2, -1, 0)]
    public void A_slide_goes_the_way_you_went(int from, int to, int way)
    {
        Assert.Equal(way, MotionPicks.Way(from, to));
    }

    [Fact]
    public void A_heavily_damped_spring_never_passes_rest()
    {
        var slow = new Spring(100, 40, 1);
        Assert.Equal(1, slow.Peak);
        Assert.True(Enumerable.Range(1, 99).All(i => slow.At(i / 100.0) <= 1));
        Assert.Equal(1, slow.At(1));
    }

    [Fact]
    public void A_spring_that_would_not_settle_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Spring(400, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Spring(0, 30, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Spring(400, 30, 0));
    }
}

public class NumberRollTests
{
    [Fact]
    public void Counts_the_number_and_keeps_the_words()
    {
        var roll = NumberRoll.Plan("3 / 15 subs", "7 / 15 subs")!;
        Assert.Equal("3 / 15 subs", roll.At(0));
        Assert.Equal("5 / 15 subs", roll.At(0.5));
        Assert.Equal("7 / 15 subs", roll.At(1));
    }

    [Fact]
    public void Keeps_decimals_and_thousands_commas()
    {
        var money = NumberRoll.Plan("$12.50", "$20.00")!;
        Assert.Equal("$16.25", money.At(0.5));
        var viewers = NumberRoll.Plan("980", "1,240")!;
        Assert.Equal("1,110", viewers.At(0.5));
        Assert.Equal("1,240", viewers.At(1));
    }

    [Fact]
    public void Counts_down_and_through_zero_without_minus_zero()
    {
        var roll = NumberRoll.Plan("-2", "2")!;
        Assert.Equal("0", roll.At(0.5));
        Assert.Equal("40%", NumberRoll.Plan("80%", "0%")!.At(0.5));
    }

    [Fact]
    public void Never_counts_past_the_new_number()
    {
        Assert.Equal("10", NumberRoll.Plan("0", "10")!.At(1.1));
        Assert.Equal("0", NumberRoll.Plan("0", "10")!.At(-0.2));
    }

    [Theory]
    [InlineData("3 / 15 subs", "3 / 15 subs")]
    [InlineData("3 / 15 subs", "3 / 15 bits")]
    [InlineData("Sub goal", "Bit goal")]
    [InlineData("3 / 15", "3 / 15 / 20")]
    [InlineData("", "5")]
    [InlineData(null, "5")]
    [InlineData("5", null)]
    public void Shows_the_new_text_at_once_when_there_is_nothing_to_count(string? from, string? to)
    {
        Assert.Null(NumberRoll.Plan(from, to));
    }

    [Fact]
    public void Counts_every_number_that_changed()
    {
        var roll = NumberRoll.Plan("2 of 10, 20%", "6 of 10, 60%")!;
        Assert.Equal("4 of 10, 40%", roll.At(0.5));
    }
}

public class GlideStartTests
{
    [Fact]
    public void A_mark_glides_only_from_a_place_seen_just_now_moved_by_scrolling_and_on_screen()
    {
        var now = TimeSpan.FromMilliseconds(40);
        Assert.Equal(120, GlideStart.Top(120, now, 0, 600, 32));
        // Scrolled down 50 since: the old line is now 50 higher.
        Assert.Equal(70, GlideStart.Top(120, now, 50, 600, 32));
        // Seen a while ago: no glide, the mark appears in place.
        Assert.Null(GlideStart.Top(120, TimeSpan.FromSeconds(3), 0, 600, 32));
        // Off screen, below or above: no glide from there.
        Assert.Null(GlideStart.Top(780, now, 0, 600, 32));
        Assert.Null(GlideStart.Top(20, now, 100, 600, 32));
        // Partly showing still counts.
        Assert.Equal(-20, GlideStart.Top(30, now, 50, 600, 32));
    }
}

/// <summary>Which way a page slides when you pick another one in the side menu.</summary>
public class PageWayTests
{
    [Fact]
    public async Task Going_down_the_menu_slides_up_and_going_back_up_slides_down()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var top = shell.Nav[0];
            var lower = shell.Nav[3];
            var settings = shell.BottomNav[0];
            shell.Go(top);
            shell.Go(lower);
            Assert.Equal(1, shell.PageWay);
            shell.Go(settings);
            Assert.Equal(1, shell.PageWay);
            shell.Go(top);
            Assert.Equal(-1, shell.PageWay);
        }
    }

    [Fact]
    public void A_place_comes_before_its_tabs_and_the_places_inside_it()
    {
        var a = new Page("a"); var a1 = new Page("a1"); var a2 = new Page("a2"); var b = new Page("b");
        var order = ShellViewModel.MenuPages([new NavNode("A", "", a, new NavNode("A1", "", a1), new NavNode("A2", "", a2)), new NavNode("B", "", b)]).ToList();
        Assert.Equal(new PageViewModel[] { a, a1, a2, b }, order);
    }

    sealed class Page(string title) : PageViewModel
    {
        public override string Title => title;
    }
}
