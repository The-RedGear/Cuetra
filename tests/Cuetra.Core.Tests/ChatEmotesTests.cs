using System.Net;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Core.Tests;

/// <summary>The emote list behind the emote panel and :name: your channel's emotes come before extension emotes.</summary>
public class ChatEmotesTests
{
    sealed class FakeEmoteApis : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string? body = request.RequestUri!.ToString() switch
            {
                "https://api.betterttv.net/3/cached/emotes/global" => """[{"id":"b1","code":"PogBTTV"}]""",
                "https://api.betterttv.net/3/cached/users/twitch/42" => """{"channelEmotes":[{"id":"b2","code":"ourPog"}],"sharedEmotes":[]}""",
                "https://api.frankerfacez.com/v1/set/global" => """{"default_sets":[3],"sets":{"3":{"emoticons":[]}}}""",
                "https://api.frankerfacez.com/v1/room/id/42" => null,
                "https://7tv.io/v3/emote-sets/global" => """{"emotes":[{"name":"Pog","data":{"host":{"url":"//cdn.7tv.app/emote/g1","files":[{"name":"1x.png"}]}}},{"name":"PogU","data":{"host":{"url":"//cdn.7tv.app/emote/g2","files":[{"name":"1x.png"}]}}}]}""",
                "https://7tv.io/v3/users/twitch/42" => """{"emote_set":{"emotes":[{"name":"poggies","data":{"host":{"url":"//cdn.7tv.app/emote/c1","files":[{"name":"1x.png"}]}}}]}}""",
                _ => null,
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    static async Task<ChatLook> Loaded(TempUserData d)
    {
        var look = new ChatLook(d.Paths.Services, new ActivityLog(), new FakeEmoteApis());
        await look.LoadExtensionsAsync("42");
        look.SetPlatformEmotes("twitch", new[]
        {
            ("redgearPog", "https://static-cdn.jtvnw.net/emoticons/v2/1/default/dark/1.0", true),
            ("PogChamp", "https://static-cdn.jtvnw.net/emoticons/v2/2/default/dark/1.0", false),
        });
        return look;
    }

    [Fact]
    public async Task Channel_emotes_come_before_extension_emotes_and_platform_globals_come_last()
    {
        using var d = new TempUserData();
        var look = await Loaded(d);
        var all = look.Emotes();
        Assert.Equal(new[] { "redgearPog", "poggies", "ourPog", "Pog", "PogU", "PogBTTV", "PogChamp" }, all.Select(e => e.Code));
        Assert.True(all.Single(e => e.Code == "poggies").Channel);
        Assert.False(all.Single(e => e.Code == "PogU").Channel);
        Assert.Equal("7TV, channel emote", all.Single(e => e.Code == "poggies").Where);
        Assert.Equal("Twitch", all.Single(e => e.Code == "PogChamp").Source);
    }

    [Fact]
    public async Task Typing_a_name_finds_an_exact_match_first_then_channel_emotes()
    {
        using var d = new TempUserData();
        var look = await Loaded(d);
        // "pog": Pog matches exactly, then the channel's own, then everyone else's.
        Assert.Equal(new[] { "Pog", "redgearPog", "poggies", "ourPog", "PogU", "PogBTTV", "PogChamp" }, look.Search(":pog", 10).Select(e => e.Code));
        Assert.Equal(new[] { "poggies" }, look.Search("gies").Select(e => e.Code));
        Assert.Equal(2, look.Search("pog", max: 2).Count);
        Assert.Empty(look.Search("nothinglikethis"));
    }

    [Fact]
    public async Task Emotes_you_used_lately_rise_and_are_remembered()
    {
        using var d = new TempUserData();
        var look = await Loaded(d);
        look.UseEmote("PogU");
        look.UseEmote("poggies");
        look.UseEmote("PogU");
        Assert.Equal(new[] { "PogU", "poggies" }, look.Recent);
        Assert.Equal("PogU", look.Search("pogu").First().Code);
        Assert.Equal(new[] { "Pog", "PogU", "poggies" }, look.Search("pog", 3).Select(e => e.Code));

        await look.RecentSaved;
        var again = new ChatLook(d.Paths.Services, new ActivityLog());
        Assert.Equal(new[] { "PogU", "poggies" }, again.Recent);
    }

    [Fact]
    public async Task Turning_a_source_off_takes_its_emotes_out_of_the_list()
    {
        using var d = new TempUserData();
        var look = await Loaded(d);
        look.Save(new ChatLookSettings { SevenTv = false, NativeEmotes = false });
        Assert.Equal(new[] { "ourPog", "PogBTTV" }, look.Emotes().Select(e => e.Code));
    }

    [Fact]
    public void Emotes_seen_in_chat_can_be_typed_later()
    {
        using var d = new TempUserData();
        var look = new ChatLook(d.Paths.Services, new ActivityLog());
        var (text, emotes) = ChatLook.ParseKickEmotes("gg [emote:37226:KEKW]");
        look.Parts(new ChatMessage("m1", "kick", "chan", new Actor("kick", "1", "bo", "Bo", Array.Empty<string>()), text, DateTimeOffset.UtcNow, Emotes: emotes));
        var e = Assert.Single(look.Search("kek"));
        Assert.Equal(("KEKW", "Kick", false), (e.Code, e.Source, e.Channel));
    }
}
