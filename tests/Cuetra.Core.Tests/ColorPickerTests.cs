using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Color settings in the step editor: your accent color, named colors and a custom one.</summary>
public class ColorPickerTests
{
    static ArgField Field(string value = "") => new(new ArgSpec("color", "Color", ArgKind.Color), value, []);

    [Fact]
    public void Swatches_pick_a_color_and_empty_is_your_accent_color()
    {
        var f = Field();
        var c = f.Color!;
        Assert.True(f.IsColor);
        Assert.False(f.IsPlain);
        Assert.True(c.IsAccent);
        Assert.Equal("Accent color", c.Summary);
        Assert.True(c.Swatches[0].IsSelected);

        c.Swatches.First(s => s.Name == "Green").Pick.Execute(null);
        Assert.Equal("#4CC38A", f.Value);
        Assert.Equal("Green", c.Summary);
        Assert.Single(c.Swatches, s => s.IsSelected);
        Assert.False(c.IsCustom);

        c.Swatches[0].Pick.Execute(null);
        Assert.Equal("", f.Value);
    }

    [Fact]
    public void A_custom_color_comes_from_the_sliders_or_the_box_and_the_sliders_follow_it()
    {
        var f = Field("#3BA7FF");
        var c = f.Color!;
        Assert.Equal("Blue", c.Summary);

        c.Typed = "ff0000";              // the # is added
        Assert.Equal("#FF0000", f.Value);
        Assert.True(c.IsCustom);
        Assert.Equal((0, 100, 100), ((int)c.Hue, (int)c.Saturation, (int)c.Brightness));
        c.Typed = "#12";                 // not a color yet: waits
        Assert.Equal("#FF0000", f.Value);

        c.Hue = 120;
        Assert.Equal("#00FF00", f.Value);
        c.Brightness = 50;
        Assert.Equal("#008000", f.Value);
        c.Saturation = 0;
        Assert.Equal("#808080", f.Value);
        Assert.Equal("#808080", c.PreviewHex);

        // A %variable% still works, with the {x} button.
        f.UseVariable = true;
        Assert.False(f.IsColor);
        Assert.True(f.IsPlain);
    }

    [Theory]
    [InlineData("#FF6B4A")]
    [InlineData("#4CC38A")]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    public void Colors_go_to_sliders_and_back_unchanged(string hex)
    {
        Assert.True(ColorPicker.TryParse(hex, out var r, out var g, out var b));
        var (h, s, v) = ColorPicker.ToHsv(r, g, b);
        Assert.Equal(hex, ColorPicker.FromHsv(h, s, v));
    }

    [Fact]
    public void Show_in_chat_header_offers_the_color_picker_and_its_animations()
    {
        var step = Catalog.Steps.Single(s => s.Kind == "chat.header.show");
        Assert.Equal(ArgKind.Color, step.Args.Single(a => a.Name == "color").Kind);
        Assert.Equal(new[] { "slide in", "fade", "pop", "typewriter", "scroll across", "none" }, step.Args.Single(a => a.Name == "animation").Choices);
    }
}
