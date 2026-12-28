using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class AppearanceTests
{
    [Fact]
    public void Icons_on_colored_tiles_pick_black_or_white_by_brightness()
    {
        Assert.Equal("#111111", Appearance.ContrastText("#F2C14E"));   // yellow: dark icon
        Assert.Equal("#111111", Appearance.ContrastText("#FFFFFF"));
        Assert.Equal("#FFFFFF", Appearance.ContrastText("#3A2A8F"));   // deep violet: light icon
        Assert.Equal("#FFFFFF", Appearance.ContrastText("#000000"));
    }

    [Fact]
    public void Palette_follows_the_accent_in_both_themes()
    {
        var dark = Appearance.Palette("#3ba7ff", dark: true);
        Assert.Equal("#3BA7FF", dark.Accent);
        Assert.NotEqual(dark.Accent, dark.Hover);
        Assert.True(Appearance.Luminance(dark.Soft) < Appearance.Luminance(dark.Accent));
        var light = Appearance.Palette("#3BA7FF", dark: false);
        Assert.True(Appearance.Luminance(light.Soft) > 0.7);
        Assert.Equal("#FF6B4A", Appearance.Palette("nope", true).Accent);
        Assert.Equal("#ABC123", Appearance.NormalizeHex("abc123"));
        Assert.Null(Appearance.NormalizeHex("#abc"));
    }

    public static IEnumerable<object[]> Accents() =>
        Appearance.AccentPresets.Select(p => p.Hex).Concat(new[] { "#FFFF00", "#00FFFF", "#FFFFFF", "#000000", "#777777" })
            .SelectMany(hex => new[] { new object[] { hex, true }, new object[] { hex, false } });

    [Theory]
    [MemberData(nameof(Accents))]
    public void Every_accent_stays_readable_in_both_themes(string hex, bool dark)
    {
        var p = Appearance.Palette(hex, dark);
        var content = dark ? "#1F1F22" : "#F8F6F7";
        var row = dark ? "#2A2A2E" : "#FFFFFF";

        // Words on a colored button, and on it while hovered.
        Assert.True(Appearance.Contrast(p.OnAccent, p.Accent) >= 4.5, $"button text {p.OnAccent} on {p.Accent}");
        Assert.True(Appearance.Contrast(p.OnAccent, p.Hover) >= 4.5, $"hovered button text {p.OnAccent} on {p.Hover}");
        // Accent-colored words and icons (links, check marks) on the page, rows and selected rows.
        foreach (var bg in new[] { content, row, p.Selected })
            Assert.True(Appearance.Contrast(p.Text, bg) >= 4.5, $"accent text {p.Text} on {bg}");
        // A switch that is on: its white knob stands out from the track.
        Assert.True(Appearance.Contrast(Appearance.SwitchKnob, p.SwitchOn) >= 3, $"knob on {p.SwitchOn}");
    }

    [Fact]
    public void Light_theme_buttons_always_have_white_text()
    {
        foreach (var (_, hex) in Appearance.AccentPresets)
            Assert.Equal("#FFFFFF", Appearance.Palette(hex, dark: false).OnAccent);
        // A strong accent is used as it is; a light one (pink) only gets as deep as it must.
        Assert.Equal("#9146FF", Appearance.Palette("#9146FF", dark: false).Accent);
        var pink = Appearance.Palette("#FF5FA2", dark: false).Accent;
        Assert.NotEqual("#FF5FA2", pink);
        Assert.True(Appearance.Contrast("#FFFFFF", pink) < 6, "deepened only as far as needed");
    }

    [Fact]
    public async Task Accent_and_theme_are_saved_and_come_back()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            AccentPalette? applied = null;
            shell.AccentChanged += p => applied = p;
            shell.Settings.AccentText = "9146ff";
            Assert.Equal("#9146FF", shell.Accent);
            Assert.Equal("#9146FF", applied!.Accent);
            shell.Settings.AccentText = "#12";                 // half typed: ignored
            Assert.Equal("#9146FF", shell.Accent);
            shell.Settings.DarkMode = false;

            var again = new ShellViewModel(session, new FakeShell());
            Assert.Equal("#9146FF", again.Accent);
            Assert.False(again.IsDark);

            shell.Settings.ResetAccent.Execute(null);
            Assert.Equal(Appearance.DefaultAccent, shell.Accent);
            shell.Settings.PickAccent.Execute(shell.Settings.AccentPresets.Single(p => p.Name == "Mint"));
            Assert.Equal("#2EC4A0", shell.Accent);
        }
    }

    [Fact]
    public async Task Reduce_motion_is_saved_and_tells_the_app()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.False(shell.ReduceMotion);
            bool? told = null;
            shell.MotionChanged += on => told = on;
            shell.Settings.ReduceMotion = true;
            Assert.True(told);
            Assert.True(new ShellViewModel(session, new FakeShell()).ReduceMotion);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Icon_tiles_are_a_soft_fill_border_and_icon_in_the_item_color_readable_in_each_theme(bool dark)
    {
        var rows = dark ? Appearance.DarkTileBackgrounds : Appearance.LightTileBackgrounds;
        var amount = dark ? Appearance.TileFillDark : Appearance.TileFillLight;
        // The presets, plus the hard ones: white and black, pale yellow, navy.
        foreach (var color in new[] { "#FF6B4A", "#F2C14E", "#4CC38A", "#3BA7FF", "#9B7BFF", "#FF5FA2", "#2EC4C4", "#A0A0A8", "#FFFFFF", "#000000", "#FFF6A0", "#101060" })
        {
            var t = Appearance.Tile(color, dark)!;
            Assert.Equal(t.Icon, t.Border);
            Assert.Equal(9, t.Fill.Length);                                   // #AARRGGBB
            Assert.Equal(t.Icon[1..], t.Fill[3..]);                           // the fill is the same color, see-through
            Assert.Equal((int)Math.Round(amount * 255), Convert.ToInt32(t.Fill[1..3], 16));
            foreach (var row in rows)
            {
                var onTile = Appearance.Mix(row, t.Icon, amount);             // what the fill looks like over that row
                Assert.True(Appearance.Contrast(t.Icon, row) >= Appearance.TileContrast, $"{color} on {row}: icon {t.Icon}");
                Assert.True(Appearance.Contrast(t.Icon, onTile) >= Appearance.TileContrast, $"{color} on its own fill over {row}: icon {t.Icon}");
            }
        }
        // A color that already reads is kept exactly as picked.
        Assert.Equal("#FF6B4A", Appearance.Tile("#FF6B4A", dark: true)!.Icon);
        Assert.Equal("#101060", Appearance.Tile("#101060", dark: false)!.Icon);
        // Same hue, just lighter or deeper: yellow stays yellow in dark, becomes gold in light.
        Assert.NotEqual(Appearance.Tile("#F2C14E", dark: true)!.Icon, Appearance.Tile("#F2C14E", dark: false)!.Icon);
        // No color: null, and the tile uses the theme's neutral line and text colors.
        Assert.Null(Appearance.Tile("", dark));
        Assert.Null(Appearance.Tile("not a color", dark));
    }

    [Fact]
    public void Solid_color_dots_keep_the_color_and_carry_a_mark_that_reads_on_it()
    {
        Assert.Equal(("#F2C14E", "#111111"), Appearance.Solid("#f2c14e"));
        Assert.Equal(("#101060", "#FFFFFF"), Appearance.Solid("#101060"));
        Assert.Null(Appearance.Solid(null));
    }
}
