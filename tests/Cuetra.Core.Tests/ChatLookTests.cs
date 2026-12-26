using System.Net;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Core.Tests;

/// <summary>Chat badges and emotes: native ones from each platform, BTTV, FFZ and 7TV by word, each with its own switch.</summary>
public class ChatLookTests
{
    sealed class FakeEmoteApis : HttpMessageHandler
    {
        public bool FailFfz;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            string? body = url switch
            {
                "https://api.betterttv.net/3/cached/emotes/global" => """[{"id":"b1","code":"catJAM"}]""",
                "https://api.betterttv.net/3/cached/users/twitch/42" => """{"channelEmotes":[{"id":"b2","code":"ourBTTV"}],"sharedEmotes":[{"id":"b3","code":"KEKW"}]}""",
                "https://api.frankerfacez.com/v1/set/global" => """{"default_sets":[3],"sets":{"3":{"emoticons":[{"name":"ZreknarF","urls":{"1":"//cdn.frankerfacez.com/emote/1/1"}}]},"9":{"emoticons":[{"name":"NotDefault","urls":{"1":"x"}}]}}}""",
                "https://api.frankerfacez.com/v1/room/id/42" => """{"room":{"set":77},"sets":{"77":{"emoticons":[{"name":"KEKW","urls":{"1":"https://cdn.frankerfacez.com/emote/9/1"}}]}}}""",
                "https://7tv.io/v3/emote-sets/global" => """{"emotes":[{"name":"EZ","data":{"host":{"url":"//cdn.7tv.app/emote/s1","files":[{"name":"1x.webp"},{"name":"1x.png"}]}}}]}""",
                "https://7tv.io/v3/users/twitch/42" => null,
                _ => "",
            };
            if (FailFfz && url.Contains("frankerfacez")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            if (body is null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    static ChatMessage Msg(string text, IReadOnlyList<ChatEmote>? emotes = null, IReadOnlyList<ChatBadge>? badges = null, params string[] roles) =>
        new("m1", "twitch", "chan", new Actor("twitch", "1", "bo", "Bo", roles), text, DateTimeOffset.UtcNow, Badges: badges, Emotes: emotes);

    [Fact]
    public void Twitch_emote_positions_count_characters_so_emoji_do_not_shift_them()
    {
        var text = "😀 Kappa hi Kappa";
        var emotes = ChatLook.ParseTwitchEmotes("25:2-6,11-15", text);
        Assert.Equal(2, emotes.Count);
        Assert.All(emotes, e => Assert.Equal("Kappa", e.Code));
        Assert.Equal("https://static-cdn.jtvnw.net/emoticons/v2/25/default/dark/1.0", emotes[0].ImageUrl);
        Assert.Empty(ChatLook.ParseTwitchEmotes("", text));
        Assert.Empty(ChatLook.ParseTwitchEmotes("25:90-99", text));   // out of range is ignored, not a crash
    }

    [Fact]
    public void Kick_emotes_in_the_text_become_names_with_pictures()
    {
        var (text, emotes) = ChatLook.ParseKickEmotes("gg [emote:37226:KEKW] nice [emote:x:bad]");
        Assert.Equal("gg KEKW nice [emote:x:bad]", text);
        var e = Assert.Single(emotes);
        Assert.Equal((3, 4, "KEKW"), (e.Start, e.Length, e.Code));
        Assert.Equal("https://files.kick.com/emotes/37226/fullsize", e.ImageUrl);
    }

    [Fact]
    public async Task Extension_emotes_load_match_by_word_and_each_has_its_own_switch()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var look = new ChatLook(d.Paths.Services, log, new FakeEmoteApis());
        await look.LoadExtensionsAsync("42");
        Assert.Equal(3, look.Count(ChatLook.Bttv));
        Assert.Equal(2, look.Count(ChatLook.Ffz));   // the default global set and the channel's, not set 9
        Assert.Equal(1, look.Count(ChatLook.SevenTv));   // no 7TV account for the channel is fine

        var native = ChatLook.ParseTwitchEmotes("25:0-4", "Kappa catJAM KEKW EZ ZreknarF plain");
        var parts = look.Parts(Msg("Kappa catJAM KEKW EZ ZreknarF plain", native));
        Assert.Equal(new[] { "Kappa", " ", "catJAM", " ", "KEKW", " ", "EZ", " ", "ZreknarF", " plain" }, parts.Select(p => p.Text));
        Assert.Equal(new[] { ChatLook.Native, ChatLook.Bttv, ChatLook.Ffz, ChatLook.SevenTv, ChatLook.Ffz }, parts.Where(p => p.IsEmote).Select(p => p.Provider));
        Assert.Equal("https://cdn.7tv.app/emote/s1/1x.png", parts.Single(p => p.Text == "EZ").ImageUrl);
        Assert.Equal("https://cdn.frankerfacez.com/emote/9/1", parts.Single(p => p.Text == "KEKW").ImageUrl);   // FFZ before BTTV

        look.Save(new ChatLookSettings { Ffz = false, SevenTv = false, NativeEmotes = false });
        parts = look.Parts(Msg("Kappa catJAM KEKW EZ ZreknarF plain", native));
        Assert.Equal(new[] { ChatLook.Bttv, ChatLook.Bttv }, parts.Where(p => p.IsEmote).Select(p => p.Provider));
        Assert.Equal("https://cdn.betterttv.net/emote/b3/1x", parts.Single(p => p.Text == "KEKW").ImageUrl);
        Assert.Equal("Kappa ", parts[0].Text);

        // Switches are remembered.
        var again = new ChatLook(d.Paths.Services, log, new FakeEmoteApis());
        Assert.False(again.Settings.Ffz);
        Assert.True(again.Settings.Bttv);
    }

    [Fact]
    public async Task A_source_that_fails_is_a_warning_and_the_others_still_load()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var look = new ChatLook(d.Paths.Services, log, new FakeEmoteApis { FailFfz = true });
        await look.LoadExtensionsAsync("42");
        Assert.Equal(0, look.Count(ChatLook.Ffz));
        Assert.Equal(3, look.Count(ChatLook.Bttv));
        Assert.Contains(log.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.StartsWith("FFZ emotes could not be loaded"));
    }

    [Fact]
    public void Badges_get_pictures_when_known_and_titles_always()
    {
        using var d = new TempUserData();
        var look = new ChatLook(d.Paths.Services, new ActivityLog());
        look.SetBadge("twitch", "moderator", "1", "https://img/mod", "Moderator");
        var badges = look.BadgesFor(Msg("hi", badges: new[] { new ChatBadge("moderator"), new ChatBadge("subscriber", "12", "Subscriber, 14 months") }));
        Assert.Equal("https://img/mod", badges[0].ImageUrl);
        // Not loaded yet: Twitch's own standard sub badge, from its picture server.
        Assert.Equal("https://static-cdn.jtvnw.net/badges/v1/5d9f2208-5dd8-11e7-8513-2ff4adfae661/2", badges[1].ImageUrl);
        Assert.Equal("Subscriber, 14 months", badges[1].Title);
        // The channel's own sub badges: 14 months shows the 12 month art, a tier 3 badge stays in tier 3.
        look.SetBadge("twitch", "subscriber", "0", "https://img/sub0");
        look.SetBadge("twitch", "subscriber", "12", "https://img/sub12");
        look.SetBadge("twitch", "subscriber", "18", "https://img/sub18");
        look.SetBadge("twitch", "subscriber", "3000", "https://img/t3");
        Assert.Equal("https://img/sub12", look.BadgesFor(Msg("hi", badges: new[] { new ChatBadge("subscriber", "14") }))[0].ImageUrl);
        Assert.Equal("https://img/t3", look.BadgesFor(Msg("hi", badges: new[] { new ChatBadge("subscriber", "3006") }))[0].ImageUrl);
        // A badge Twitch has no standard picture for, never loaded: no picture, the glyph tile draws instead.
        Assert.Null(look.BadgesFor(Msg("hi", badges: new[] { new ChatBadge("glhf-pledge") }))[0].ImageUrl);
        // No badge list (simulated chat): roles are drawn as badges.
        Assert.Equal(new[] { "VIP" }, look.BadgesFor(Msg("hi", roles: "vip")).Select(b => b.Title));
        look.Save(new ChatLookSettings { Badges = false });
        Assert.Empty(look.BadgesFor(Msg("hi", roles: "vip")));
    }
}
