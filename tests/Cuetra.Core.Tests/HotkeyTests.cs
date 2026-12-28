using Cuetra.Core.Recipes;
using Cuetra.Presentation;

public class HotkeyTests
{
    [Theory]
    [InlineData("B")]
    [InlineData("Ctrl+Ctrl+B")]
    [InlineData("Alt+F12")]
    [InlineData("Ctrl+A+B")]
    public void RejectsInvalidShortcuts(string text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void SharesRegistrationAndReleasesOnDisableAndClose()
    {
        var info = Catalog.Triggers.Single(i => i.Type == Hotkey.Type);
        Assert.True(info.Live);
        var t = info.Create();
        t.Gesture = "shift + ctrl + b";
        var recipe = new Recipe { Triggers = { t, t } };
        var ids = new List<int>();
        var released = new List<int>();
        var errors = new List<string>();
        var bindings = new HotkeyBindings((id, _) => { ids.Add(id); return ids.Count != 2; }, released.Add, errors.Add);
        bindings.Refresh([recipe]);
        bindings.Refresh([recipe]);
        var first = Assert.Single(ids);
        Assert.Equal("Ctrl+Shift+B", bindings.Lookup(first)?.ToString());
        Assert.Equal("Ctrl+Shift+B", Simulation.EventFor(t).Data["hotkey"]);
        t.Enabled = false;
        bindings.Refresh([recipe]);
        Assert.Null(bindings.Lookup(first));
        Assert.Equal(first, Assert.Single(released));
        t.Enabled = true;
        bindings.Refresh([recipe]);
        Assert.Single(errors);
        Assert.Null(bindings.Lookup(ids[1]));
        bindings.Refresh([recipe]);
        bindings.Dispose();
        bindings.Dispose();
        Assert.Equal(new[] { first, ids[2] }, released);
    }
}
