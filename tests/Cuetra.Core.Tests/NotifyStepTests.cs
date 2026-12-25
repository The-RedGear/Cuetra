using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Show notification: what reaches the desktop's notifier, long text, simulated runs and the runner.</summary>
public class NotifyStepTests
{
    [Fact]
    public async Task Notifications_reach_the_desktop_with_variables_and_long_text_is_shortened()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var shown = new List<(string Title, string Message)>();
        host.Runtime.Load(new[] { Make.Command("go", "!go", Make.Step("notify.show", ("title", "Hi %user%"), ("message", "%rawInput%"))) });

        await host.Chat.IngestAsync(Make.Chat("alice", "!go there"));
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "works in the Cuetra desktop app"));

        host.Notifications.Show = (t, m, _) => { lock (shown) shown.Add((t, m)); return Task.CompletedTask; };
        await host.Chat.IngestAsync(Make.Chat("alice", "!go there") with { Simulated = true });
        await host.Runtime.DrainAsync();
        Assert.Empty(shown);

        await host.Chat.IngestAsync(Make.Chat("alice", "!go there"));
        await host.Chat.IngestAsync(Make.Chat("bob", "!go " + new string('x', 400)));
        await host.Runtime.DrainAsync();
        Assert.Contains(("Hi Alice", "there"), shown);
        var longOne = shown.Single(s => s.Title == "Hi Bob");
        Assert.Equal(NotifyStep.MaxMessage, longOne.Message.Length);
        Assert.EndsWith("...", longOne.Message);
    }
}
