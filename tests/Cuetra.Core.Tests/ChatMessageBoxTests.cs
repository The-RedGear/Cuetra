using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The message box: the speech player's buttons under it, and its animation, in the Chat window, Chat settings and the OBS dock.</summary>
public class ChatMessageBoxTests
{
    [Fact]
    public void Animation_styles_and_speeds_are_checked_and_speed_scales_every_moment()
    {
        var s = new ChatLookSettings();
        Assert.Equal((ChatInputMotion.Glow, ChatInputMotion.Normal), (s.InputMotion, s.InputMotionSpeed));   // on out of the box, and subtle
        s.InputMotion = "<b>bounce</b>";
        s.InputMotionSpeed = "warp";
        var n = s.Normalized();
        Assert.Equal((ChatInputMotion.Glow, ChatInputMotion.Normal), (n.InputMotion, n.InputMotionSpeed));

        var normal = ChatInputMotion.For(ChatInputMotion.Normal);
        var slow = ChatInputMotion.For(ChatInputMotion.Slow);
        var fast = ChatInputMotion.For(ChatInputMotion.Fast);
        Assert.True(slow.FocusMs > normal.FocusMs && normal.FocusMs > fast.FocusMs);
        Assert.True(slow.SendMs > normal.SendMs && normal.SendMs > fast.SendMs);
        Assert.True(slow.TypeMs > normal.TypeMs && normal.TypeMs > fast.TypeMs);
        Assert.Equal(normal, ChatInputMotion.For(null));
        Assert.True(normal.SendMs <= 400, "send stays quick");

        // Off reacts to nothing; each style reacts to send, and only glow to each key.
        Assert.False(ChatInputMotion.ReactsToSend(ChatInputMotion.Off) || ChatInputMotion.GlowsOnFocus(ChatInputMotion.Off) || ChatInputMotion.LiftsOnFocus(ChatInputMotion.Off));
        Assert.All(new[] { ChatInputMotion.Glow, ChatInputMotion.Lift, ChatInputMotion.Pulse }, m => Assert.True(ChatInputMotion.ReactsToSend(m)));
        Assert.Equal(new[] { ChatInputMotion.Glow }, ChatInputMotion.Styles.Where(ChatInputMotion.ReactsToTyping));
    }

    [Fact]
    public async Task Chat_settings_set_the_player_buttons_and_the_animation_in_the_Chat_window()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            Assert.NotNull(chat.Player);
            Assert.True(settings.ShowPlayer);
            Assert.True(chat.PlayerVisible);   // always there, even with nothing playing
            Assert.False(chat.Player!.Active);

            settings.ShowPlayer = false;
            await PresentationTests.Until(() => !chat.PlayerVisible);
            Assert.False(session.Host.Look.Settings.ShowPlayer);
            settings.ShowPlayer = true;
            await PresentationTests.Until(() => chat.PlayerVisible);

            Assert.True(settings.MotionGlow && settings.SpeedNormal && settings.MotionOn);
            settings.MotionPulse = true;
            settings.SpeedFast = true;
            await PresentationTests.Until(() => chat.InputMotion == ChatInputMotion.Pulse && chat.InputMotionTiming == ChatInputMotion.For(ChatInputMotion.Fast));
            Assert.True(chat.InputReactsToSend);
            Assert.False(chat.InputReactsToTyping);
            Assert.True(settings.MotionPulse && settings.SpeedFast);
            Assert.False(settings.MotionGlow);

            settings.MotionOff = true;
            await PresentationTests.Until(() => chat.InputMotion == ChatInputMotion.Off);
            Assert.False(settings.MotionOn);   // speed is greyed out while it is off
            Assert.False(chat.InputReactsToSend || chat.InputGlows || chat.InputLifts);
            Assert.Equal(ChatInputMotion.Off, session.Host.Look.Settings.InputMotion);
        }
    }

    [Fact]
    public async Task The_send_animation_plays_only_when_a_message_leaves_the_box()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var sent = new List<int>();
            chat.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ChatViewModel.Sent)) sent.Add(chat.Sent); };

            chat.Draft = "   ";
            chat.Send.Execute(null);
            chat.Draft = "nobody hears this";   // not connected anywhere: an error, and the text stays
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Error is not null);
            Assert.Equal("nobody hears this", chat.Draft);
            Assert.Equal(0, chat.Sent);

            chat.Simulate = true;
            chat.Draft = "hello from the box";
            chat.Send.Execute(null);
            await PresentationTests.Until(() => chat.Sent == 1);
            Assert.Equal("", chat.Draft);
            Assert.Equal(new[] { 1 }, sent);
        }
    }

    [Fact]
    public async Task The_OBS_dock_has_the_same_player_buttons_and_animation()
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var _ = host;
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
        async Task<JsonElement> Get(string path) => JsonDocument.Parse(await http.GetStringAsync("dock/" + path)).RootElement;
        async Task<JsonElement> Post(string path, object body) =>
            JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/" + path, body)).Content.ReadAsStringAsync()).RootElement;

        var state = await Get("state");
        var look = state.GetProperty("look");
        Assert.True(look.GetProperty("showPlayer").GetBoolean());
        Assert.Equal("glow", look.GetProperty("inputMotion").GetString());
        Assert.Equal(ChatInputMotion.For("normal").SendMs, look.GetProperty("inputTiming").GetProperty("sendMs").GetInt32());
        var player = state.GetProperty("player");
        Assert.False(player.GetProperty("speaking").GetBoolean());
        Assert.False(player.GetProperty("canBack").GetBoolean());

        // Pause and resume from the dock, and the dock hears about it.
        Assert.True((await Post("player", new { action = "pause" })).GetProperty("ok").GetBoolean());
        Assert.True(host.Speech.IsPaused);
        var feed = await Get("feed?after=0");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "player" && i.GetProperty("player").GetProperty("paused").GetBoolean());
        Assert.True((await Post("player", new { action = "pause" })).GetProperty("ok").GetBoolean());
        Assert.False(host.Speech.IsPaused);
        Assert.Contains("Nothing has played", (await Post("player", new { action = "back" })).GetProperty("error").GetString());
        Assert.Contains("not a player button", (await Post("player", new { action = "explode" })).GetProperty("error").GetString());

        // The dock changes the same settings as Chat settings, and only to real values.
        Assert.True((await Post("look", new { name = "inputMotion", value = "lift" })).GetProperty("ok").GetBoolean());
        Assert.True((await Post("look", new { name = "inputMotionSpeed", value = "slow" })).GetProperty("ok").GetBoolean());
        Assert.Equal(("lift", "slow"), (host.Look.Settings.InputMotion, host.Look.Settings.InputMotionSpeed));
        Assert.Contains("off, glow, lift or pulse", (await Post("look", new { name = "inputMotion", value = "spin" })).GetProperty("error").GetString());
        Assert.Contains("slow, normal or fast", (await Post("look", new { name = "inputMotionSpeed", value = 3 })).GetProperty("error").GetString());

        // Player buttons off: the dock hides them and its calls are refused.
        Assert.True((await Post("look", new { name = "showPlayer", value = false })).GetProperty("ok").GetBoolean());
        Assert.False((await Get("state")).GetProperty("look").GetProperty("showPlayer").GetBoolean());
        Assert.Contains("turned off", (await Post("player", new { action = "pause" })).GetProperty("error").GetString());
        Assert.False(host.Speech.IsPaused);
    }
}
