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
}
