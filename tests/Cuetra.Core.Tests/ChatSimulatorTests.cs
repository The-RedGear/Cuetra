using Cuetra.Core.Chat;

namespace Cuetra.Core.Tests;

/// <summary>Simulate chat: fake lines from known names, marked Simulated, and all taken away again when it is turned off.</summary>
public class ChatSimulatorTests
{
    [Fact]
    public async Task Simulate_chat_plays_known_names_and_turning_it_off_leaves_only_real_chat()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            await host.Chat.IngestAsync(Make.Chat("mia", "hello") with { Color = "#00FF00" });

            Assert.Null(host.FakeChat.Play());   // off: nothing plays
            shell.Chat.FakeChat = true;
            Assert.True(host.FakeChat.Running);
            var fake = host.FakeChat.Play()!;
            Assert.True(fake.Simulated);
            Assert.Equal("mia", fake.Author.Login);
            Assert.Equal("#00FF00", fake.Color);
            Assert.Contains(host.Chat.Lines, l => l.Message?.Id == fake.Id);
            Assert.Throws<ArgumentException>(() => host.Chat.ShowSimulated(Make.Chat("bo", "real")));

            shell.Chat.FakeChat = false;
            Assert.False(host.FakeChat.Running);
            Assert.DoesNotContain(host.Chat.Lines, l => l.Message?.Simulated == true);
            Assert.Contains(host.Chat.Lines, l => l.Message?.Author.Login == "mia" && l.Message.Simulated == false);
        }
    }
}
