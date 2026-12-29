using System.Text;
using Cuetra.Core.Goals;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>How goal bars move on the Goals page, the Chat window and the browser-source overlay.</summary>
public class GoalBarMotionTests
{
    [Theory]
    [InlineData(0.4, 0.4)]
    [InlineData(-0.2, 0)]
    [InlineData(1.7, 1)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    public void The_target_is_the_fill_kept_between_empty_and_full(double fill, double target) =>
        Assert.Equal(target, GoalBarMotion.Target(fill));

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public void Reduce_motion_or_windows_animations_off_means_the_bar_snaps(bool reduce, bool windows, bool animates)
    {
        Assert.Equal(animates, GoalBarMotion.Animates(reduce, windows));
        var move = GoalBarMotion.Plan(0.2, 0.6, GoalBarMotion.Animates(reduce, windows));
        Assert.Equal(animates ? GoalBarMoveKind.Up : GoalBarMoveKind.Snap, move.Kind);
        if (!animates) Assert.Equal((0.6, TimeSpan.Zero, 0.0), (move.To, move.Time, move.Highlight));
    }

    [Fact]
    public void Going_up_eases_over_600_ms_with_a_short_glow()
    {
        var move = GoalBarMotion.Plan(0.2, 0.5, animates: true);
        Assert.Equal((GoalBarMoveKind.Up, 0.5, TimeSpan.FromMilliseconds(600)), (move.Kind, move.To, move.Time));
        Assert.Equal(GoalBarMotion.UpGlow, move.Highlight);
        Assert.True(move.HighlightTime > TimeSpan.Zero);
    }

    [Fact]
    public void Going_down_eases_without_a_glow()
    {
        var move = GoalBarMotion.Plan(0.8, 0.3, animates: true);
        Assert.Equal((GoalBarMoveKind.Down, 0.3, TimeSpan.FromMilliseconds(600), 0.0), (move.Kind, move.To, move.Time, move.Highlight));
    }

    [Fact]
    public void Reaching_the_goal_glows_brighter_and_longer_than_a_normal_step()
    {
        var up = GoalBarMotion.Plan(0.5, 0.9, animates: true);
        var reached = GoalBarMotion.Plan(0.9, 1.4, animates: true);
        Assert.Equal((GoalBarMoveKind.Reached, 1.0), (reached.Kind, reached.To));
        Assert.True(reached.Highlight > up.Highlight);
        Assert.True(reached.HighlightTime > up.HighlightTime);
    }

    [Fact]
    public void A_bar_drawn_for_the_first_time_starts_where_it_belongs()
    {
        var move = GoalBarMotion.Plan(0, 0.7, animates: true, firstDraw: true);
        Assert.Equal((GoalBarMoveKind.Snap, 0.7), (move.Kind, move.To));
    }

    [Fact]
    public void No_change_draws_nothing()
    {
        Assert.Equal(GoalBarMoveKind.None, GoalBarMotion.Plan(0.5, 0.5, animates: true).Kind);
        Assert.Equal(GoalBarMoveKind.None, GoalBarMotion.Plan(1.2, 1, animates: true).Kind);
    }

    [Fact]
    public void Quick_jumps_retarget_from_where_the_bar_is_drawn_not_from_the_start()
    {
        // The bar was going 0.2 to 0.5 and is drawn at 0.35 when the next jump to 0.8 arrives:
        // the new move runs from 0.35, not from 0.2 or 0.5.
        var first = GoalBarMotion.Plan(0.2, 0.5, animates: true);
        var second = GoalBarMotion.Plan(0.35, 0.8, animates: true);
        Assert.Equal((GoalBarMoveKind.Up, GoalBarMoveKind.Up, 0.8), (first.Kind, second.Kind, second.To));
        // A drop below where the bar is drawn mid-move turns it around.
        Assert.Equal(GoalBarMoveKind.Down, GoalBarMotion.Plan(0.35, 0.3, animates: true).Kind);
    }

    // ------------------------------------------------------------------ the overlay

    static string GoalPage()
    {
        using var overlay = new AlertOverlay(0);
        var (status, _, body) = overlay.Route("GET /goal?id=sub-goal HTTP/1.1");
        Assert.Equal("200 OK", status);
        return Encoding.UTF8.GetString(body);
    }

    [Fact]
    public void The_overlay_bar_eases_and_glows_with_the_same_timings()
    {
        var page = GoalPage();
        Assert.Contains($"transition: width {GoalBarMotion.Time.TotalMilliseconds}ms cubic-bezier(", page);
        Assert.Contains($"animation: up {GoalBarMotion.HighlightTime.TotalMilliseconds}ms", page);
        Assert.Contains($"animation: reach {GoalBarMotion.ReachedHighlightTime.TotalMilliseconds}ms", page);
        Assert.Contains($"@keyframes up {{ 25% {{ opacity: {GoalBarMotion.UpGlow.ToString(System.Globalization.CultureInfo.InvariantCulture).TrimStart('0')}; }}", page);
        Assert.Contains($"@keyframes reach {{ 25% {{ opacity: {GoalBarMotion.ReachedGlow.ToString(System.Globalization.CultureInfo.InvariantCulture).TrimStart('0')}; }}", page);
    }

    [Fact]
    public void The_overlay_bar_honors_reduced_motion_and_does_not_slide_in_on_first_draw()
    {
        var page = GoalPage();
        Assert.Contains("@media (prefers-reduced-motion: reduce) { #fill { transition: none; } #fill::after { animation: none !important; } }", page);
        Assert.Contains("<div id=\"g\" class=\"still\" hidden>", page);
        Assert.Contains("#g.still #fill { transition: none; }", page);
        // Only a rise glows, and reaching 100% glows the bigger way.
        Assert.Contains("else if (pct > shown) glow(pct >= 100 ? \"reach\" : \"up\");", page);
    }
}
