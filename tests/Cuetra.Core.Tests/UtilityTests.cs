using Cuetra.Core.Hosting;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class UtilityTests
{
    [Fact]
    public async Task Transform_and_roll_in_chat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { Make.Command("roll", "!roll",
            Make.Step("text.upper", ("text", "%user%"), ("into", "label")),
            Make.Step("random.integer", ("min", "4"), ("max", "4"), ("into", "dice")),
            Make.Step("math.divide", ("left", "%dice%"), ("right", "8"), ("into", "score")),
            Make.Step("variable.increment", ("amount", "2"), ("into", "score")),
            Make.Step("variable.append", ("value", ":%score%"), ("into", "label")),
            Make.Step("chat.send", ("text", "%label%"))) });
        await host.Chat.IngestAsync(Make.Chat("alice", "!roll"));
        await host.Runtime.DrainAsync();
        Assert.Equal("ALICE:2.5", twitch.Sent.Single().Text);
    }
}
