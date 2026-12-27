using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The @name list: who comes first, what matches, and what goes in the box, in the Chat window and the OBS dock.</summary>
public class ChatMentionsTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);

    static ChatMessage Said(string login, int minutesAgo, string? color = null, bool simulated = false) =>
        Make.Chat(login, "hi") with { At = Now.AddMinutes(-minutesAgo), Color = color, Simulated = simulated };

    [Fact]
    public void People_chatting_now_come_first_then_viewers_watching_then_everyone_else_known()
    {
        var history = new[] { Said("old_ada", 90), Said("bo", 3), Said("mia", 1), Said("cy", 30) };
        var present = new[] { ("twitch", "zed", "Zed"), ("twitch", "cy", "Cy") };
        var known = new[] { new ChatMentions.Known("twitch", "quinn", "Quinn", Now.AddDays(-2)), new ChatMentions.Known("twitch", "bo", "Bo", Now.AddDays(-9)) };
        var list = ChatMentions.Rank("", history, present, known, Array.Empty<string>(), Now, max: 20);
        // Mia and Bo chatted in the last few minutes, newest first; then Cy and Zed are on the viewer list (Cy chatted longer
        // ago, so is seen more recently than Zed's list); then Ada from chat history; then Quinn, only known from watch time.
        Assert.Equal(new[] { "Mia", "Bo", "Zed", "Cy", "Old_ada", "Quinn" }, list.Select(p => p.Name));
        Assert.True(list[0].Active);
        Assert.Equal("chatting now", list[0].Note);
        Assert.Equal("watching", list.Single(p => p.Name == "Cy").Note);
        Assert.Equal("", list.Single(p => p.Name == "Quinn").Note);
        Assert.Single(list, p => p.Name == "Bo");   // once, at their best place
    }

    [Fact]
    public void Names_match_by_display_name_or_login_starts_first_and_skip_you_and_simulated_lines()
    {
        var history = new[]
        {
            Said("ninja_cat", 2, "#FF0000"), Said("catherine", 60), Said("bo", 1), Said("theredgear", 1), Said("tester", 1, simulated: true),
            Make.Chat("x_9", "hi") with { At = Now.AddMinutes(-2), Author = new Events.Actor("kick", "k1", "x_9", "Xavier", Array.Empty<string>()) },
        };
        var list = ChatMentions.Rank("cat", history, [], [], ["#TheRedGear"], Now);
        // Catherine starts with "cat"; Ninja_cat only has it inside, so it comes after even though it is more recent.
        Assert.Equal(new[] { "Ninja_cat", "Catherine" }.OrderBy(n => n), list.Select(p => p.Name).OrderBy(n => n));
        Assert.Equal("Ninja_cat", list[0].Name);   // chatting now beats a better match from an hour ago
        Assert.Equal("#FF0000", list[0].Color);
        Assert.Equal("@Ninja_cat ", list[0].Insert);

        Assert.Equal(new[] { "Catherine", "Ninja_cat" }, ChatMentions.Rank("cat", history.Select(m => m with { At = Now }), [], [], [], Now).Select(p => p.Name));
        Assert.Equal("Xavier", Assert.Single(ChatMentions.Rank("x_9", history, [], [], [], Now)).Name);   // by login, shown by display name
        Assert.Empty(ChatMentions.Rank("theredgear", history, [], [], ["#TheRedGear"], Now));   // not yourself
        Assert.Empty(ChatMentions.Rank("tester", history, [], [], [], Now));                     // not simulated lines
        Assert.Empty(ChatMentions.Rank("zz", history, [], [], [], Now));
    }

    [Fact]
    public async Task Typing_an_at_sign_in_the_Chat_window_lists_people_and_picking_puts_in_their_name()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("mia", "hello"));
            await host.Chat.IngestAsync(Make.Chat("mike_r", "yo") with { At = DateTimeOffset.UtcNow.AddHours(-3) });
            host.WatchTime.SetViewers("twitch", [("id-mo", "mo", "Mo")]);

            chat.Draft = "nice one @m";
            Assert.True(chat.HasMentionSuggestions);
            Assert.False(chat.HasEmoteSuggestions);
            Assert.Equal(new[] { "Mia", "Mo", "Mike_r" }, chat.MentionSuggestions.Select(p => p.Name));
            Assert.Equal("Mia", chat.MentionSuggestion!.Name);

            chat.MoveSuggestion.Execute("1");
            Assert.Equal("Mo", chat.MentionSuggestion!.Name);
            chat.Submit.Execute(null);   // Enter picks while the list is open, and sends nothing
            Assert.Equal("nice one @Mo ", chat.Draft);
            Assert.False(chat.HasMentionSuggestions);

            chat.Draft = "@mik";
            chat.Complete.Execute(null);   // Tab
            Assert.Equal("@Mike_r ", chat.Draft);

            chat.Draft = "hey @mi";
            chat.CloseSuggestions.Execute(null);   // Esc
            Assert.False(chat.HasMentionSuggestions);
            chat.Draft = "email me@";   // an @ inside a word is not a name
            Assert.False(chat.HasMentionSuggestions);
        }
    }

    [Fact]
    public async Task The_OBS_dock_gets_the_same_list()
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var _ = host;
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
        await host.Chat.IngestAsync(Make.Chat("ava", "hi") with { Color = "#4CC38A" });
        var people = JsonDocument.Parse(await http.GetStringAsync("dock/mentions?q=av")).RootElement.GetProperty("people");
        var ava = Assert.Single(people.EnumerateArray());
        Assert.Equal(("Ava", "#4CC38A", "chatting now"), (ava.GetProperty("name").GetString(), ava.GetProperty("color").GetString(), ava.GetProperty("note").GetString()));
        using var bare = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await bare.GetAsync("dock/mentions?q=av")).StatusCode);
    }
}
