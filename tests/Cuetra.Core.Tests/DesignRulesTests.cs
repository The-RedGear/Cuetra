using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// The rules the UI audit holds every screen to: words on the type scale and never below 10 px,
/// click targets at least 20 px each way, and one accent button per screen.
/// </summary>
public class DesignRulesTests
{
    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(54)]
    public void Sizes_on_the_scale_and_big_display_text_pass(double size) =>
        Assert.Null(DesignRules.TextSize(size));

    [Theory]
    [InlineData(12.5, 13)]
    [InlineData(11.5, 12)]
    [InlineData(11, 12)]
    [InlineData(15, 16)]
    [InlineData(20, 24)]
    public void Sizes_off_the_scale_name_the_size_to_use(double size, double use)
    {
        var problem = DesignRules.TextSize(size);
        Assert.NotNull(problem);
        Assert.Contains("off the type scale", problem);
        Assert.EndsWith($"Use {use} px.", problem);
    }

    [Fact]
    public void Text_below_the_floor_is_too_small_even_though_12_is_the_nearest_size()
    {
        var problem = DesignRules.TextSize(9);
        Assert.NotNull(problem);
        Assert.Contains("below the 10 px floor", problem);
        Assert.Null(DesignRules.TextSize(12.004));   // rounding in layout does not count
    }

    [Fact]
    public void The_nearest_size_takes_the_larger_on_a_tie() =>
        Assert.Equal(14, DesignRules.Nearest(13.5));

    [Theory]
    [InlineData(20, 20, true)]
    [InlineData(28, 28, true)]
    [InlineData(19.6, 32, true)]   // half a pixel of layout rounding is fine
    [InlineData(18, 32, false)]
    [InlineData(120, 16, false)]
    public void Click_targets_need_20_px_each_way(double width, double height, bool ok)
    {
        var problem = DesignRules.Target(width, height);
        if (ok) Assert.Null(problem);
        else Assert.Contains("at least 20 x 20 px", problem);
    }

    [Fact]
    public void One_accent_button_per_screen_and_the_report_names_them()
    {
        Assert.Null(DesignRules.PrimaryButtons(Array.Empty<string>()));
        Assert.Null(DesignRules.PrimaryButtons(new[] { "Save" }));

        var two = DesignRules.PrimaryButtons(new[] { "Save", "Connect" });
        Assert.NotNull(two);
        Assert.StartsWith("2 accent buttons on one screen (\"Save\", \"Connect\")", two);

        var six = DesignRules.PrimaryButtons(new[] { "A", "B", "C", "D", "E", "F" });
        Assert.Contains("\"D\" and 2 more", six);
    }
}
