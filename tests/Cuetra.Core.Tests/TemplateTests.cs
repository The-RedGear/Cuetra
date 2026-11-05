using Cuetra.Core.Templating;

namespace Cuetra.Core.Tests;

public class TemplateTests
{
    static readonly Dictionary<string, object?> Vars = new(StringComparer.OrdinalIgnoreCase)
    {
        ["user"] = "Gear",
        ["balance"] = 1250L,
        ["ratio"] = 1.5m,
        ["ok"] = true,
        ["points.cogCoins"] = 7,
    };

    [Fact]
    public void Replaces_known_variables_case_insensitively()
    {
        Assert.Equal("Hi Gear, you have 1250.", Template.Render("Hi %USER%, you have %balance%.", Vars));
    }

    [Fact]
    public void Formats_numbers_and_bools_invariantly()
    {
        Assert.Equal("1.5 true 7", Template.Render("%ratio% %ok% %points.cogCoins%", Vars));
    }

    [Fact]
    public void Leaves_unknown_names_visible_and_reports_them()
    {
        var text = Template.Render("Hi %usr%!", Vars, out var missing);
        Assert.Equal("Hi %usr%!", text);
        Assert.Equal("usr", Assert.Single(missing));
    }

    [Fact]
    public void Double_percent_is_a_literal_percent()
    {
        Assert.Equal("100% sure, Gear", Template.Render("100%% sure, %user%", Vars));
    }

    [Fact]
    public void Lone_percent_signs_are_kept()
    {
        Assert.Equal("50 % off", Template.Render("50 % off", Vars));
        Assert.Equal("ends with %", Template.Render("ends with %", Vars));
    }
}
