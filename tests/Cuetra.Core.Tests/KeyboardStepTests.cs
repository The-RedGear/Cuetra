using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Press keys: what it reads, what it sends to the desktop's key sender, and when it refuses.</summary>
public class KeyboardStepTests
{
    [Fact]
    public void Keys_are_read_into_windows_key_codes()
    {
        var chords = KeyboardStep.Parse("Ctrl+Shift+F9, enter ,Win+Up, a, NumPad3, PlayPause");
        Assert.Equal(new[] { 0x11, 0x10 }, chords[0].Modifiers);
        Assert.Equal(0x78, chords[0].VirtualKey);
        Assert.Equal(0x0D, chords[1].VirtualKey);
        Assert.Equal(new[] { 0x5B }, chords[2].Modifiers);
        Assert.Equal(0x26, chords[2].VirtualKey);
        Assert.Equal('A', chords[3].VirtualKey);
        Assert.Equal(0x63, chords[4].VirtualKey);
        Assert.Equal(0xB3, chords[5].VirtualKey);
        Assert.Contains("does not know the key \"Banana\"", Assert.Throws<StepException>(() => KeyboardStep.Parse("Ctrl+Banana")).Message);
        Assert.Contains("is not Ctrl, Alt, Shift or Win", Assert.Throws<StepException>(() => KeyboardStep.Parse("Super+A")).Message);
        Assert.Contains("empty key", Assert.Throws<StepException>(() => KeyboardStep.Parse("Ctrl+")).Message);
    }

    [Fact]
    public async Task The_step_sends_through_the_desktop_and_simulated_runs_press_nothing()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var sent = new List<(string, TimeSpan, TimeSpan)>();
        host.Runtime.Load(new[] { Make.Command("go", "!go", Make.Step("keys.press", ("keys", "Ctrl+M, F13"))) });

        // Without a key sender (the headless runner) it says it cannot.
        await host.Chat.IngestAsync(Make.Chat("alice", "!go"));
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "works in the Cuetra desktop app"));

        host.Keyboard.Send = (chords, hold, gap, _) => { sent.Add((string.Join(" ", chords.Select(c => c.Text)), hold, gap)); return Task.CompletedTask; };
        host.Runtime.Load(new[] { Make.Command("go", "!go", Make.Step("set", ("name", "key"), ("value", "M")), Make.Step("keys.press", ("keys", "Ctrl+%key%, F13"), ("hold", "20"), ("gap", "5"))) });
        await host.Chat.IngestAsync(Make.Chat("alice", "!go") with { Simulated = true });
        await host.Runtime.DrainAsync();
        Assert.Empty(sent);
        Assert.True(Make.HasActivity(host.Activity, "simulated: nothing was pressed"));

        await host.Chat.IngestAsync(Make.Chat("alice", "!go"));
        await host.Runtime.DrainAsync();
        Assert.Equal(("Ctrl+M F13", TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5)), Assert.Single(sent));
    }
}
