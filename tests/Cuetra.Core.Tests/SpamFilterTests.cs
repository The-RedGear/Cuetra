using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Moderation;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Tests;

public class SpamFilterTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    readonly ActivityLog _log = new();
    readonly TwitchControl _twitch = new();
    readonly List<string> _calls = new();
    readonly HashSet<string> _followers = new(StringComparer.OrdinalIgnoreCase);
    ChatHub _chat = null!;
    ViewerGroups _groups = null!;
    SpamFilter _spam = null!;
    RecipeRuntime _runtime = null!;
    PointsLedger _points = null!;
    FakeConnection _conn = null!;

    public Task InitializeAsync()
    {
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _conn = new FakeConnection();
        _chat.Register(_conn);
        _groups = new ViewerGroups(_data.Paths.Groups, _log);
        _spam = new SpamFilter(_data.Paths.Services, bus, _chat, _groups, _twitch, _log, _time);
        _chat.Screen = _spam.ScreenAsync;
        _twitch.Execute = (kind, args, ct) =>
        {
            _calls.Add(kind + " " + string.Join(",", args.OrderBy(a => a.Key).Select(a => a.Key + "=" + a.Value)));
            IReadOnlyDictionary<string, string> reply = kind == "twitch.follow-age"
                ? new Dictionary<string, string> { ["followedAt"] = _followers.Contains(args["user"]) ? "2025-01-01T00:00:00Z" : "" }
                : new Dictionary<string, string>();
            return Task.FromResult(reply);
        };
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _runtime = new RecipeRuntime(_log, _chat, _points, StepRegistry.CreateDefault(), _time) { Groups = _groups };
        bus.Subscribe("recipes", _runtime.HandleEventAsync);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    void Only(params SpamRule[] rules) => _spam.Save(new SpamFilterSettings { Rules = rules.ToList() });

    async Task Say(string login, string text, params string[] roles)
    {
        await _chat.IngestAsync(Make.Chat(login, text, roles) with { Id = "m-" + login + "-" + _calls.Count });
        await _runtime.DrainAsync();
    }

    static SpamRule Words(SpamKind kind, params string[] words) => new() { Name = kind.ToString(), Kind = kind, Words = words.ToList() };

    [Theory]
    [InlineData("you are a sh1t streamer", "shit*")]
    [InlineData("SHIIIIT that was close", "shit*")]
    [InlineData("s h i t", "shit*")]
    [InlineData("$hit!", "shit*")]
    [InlineData("what the fuuuuck", "fuck*")]
    [InlineData("this is fucking great", "fuck*")]
    public void Swear_words_catch_leetspeak_stretched_and_spaced_letters(string text, string expected) =>
        Assert.Equal(expected, SpamFilter.Check(Words(SpamKind.SwearWords, "fuck*", "shit*", "ass"), text));

    [Theory]
    [InlineData("as far as I know")]
    [InlineData("I passed the class")]
    [InlineData("shiitake mushrooms are good")]   // not a stretched "shit*": the word is longer for other reasons
    [InlineData("hello there!")]
    public void Swear_words_leave_ordinary_words_alone(string text)
    {
        var rule = Words(SpamKind.SwearWords, "ass", "hell");
        Assert.Null(SpamFilter.Check(rule, text));
    }

    [Fact]
    public void Phrases_links_caps_pixel_art_and_emote_walls()
    {
        Assert.Equal("cheap viewers", SpamFilter.Check(Words(SpamKind.Phrases, "cheap viewers"), "Hey! Want CHEEEAP   viewers? dm me"));

        var links = Words(SpamKind.Links, "clips.twitch.tv", "youtube.com/@mychannel");
        Assert.Equal("twitch.tv/somebody", SpamFilter.Check(links, "check out my stream at twitch.tv/somebody"));
        Assert.Null(SpamFilter.Check(links, "great clip https://clips.twitch.tv/Abc123 lol"));
        Assert.Null(SpamFilter.Check(links, "new video www.youtube.com/@mychannel/videos"));
        Assert.Equal("youtube.com/@other", SpamFilter.Check(links, "youtube.com/@other"));
        Assert.Null(SpamFilter.Check(links, "see you at 5.30 ok"));

        var caps = new SpamRule { Kind = SpamKind.Caps, Threshold = 70 };
        Assert.NotNull(SpamFilter.Check(caps, "WHY IS NOBODY TALKING TO ME"));
        Assert.Null(SpamFilter.Check(caps, "LOL"));                       // too short to count
        Assert.Null(SpamFilter.Check(caps, "Going to NYC with the GPU"));

        var pixel = new SpamRule { Kind = SpamKind.PixelArt, Threshold = 30 };
        Assert.Equal("100% pixel art characters", SpamFilter.Check(pixel, "⣿⣿⣿⣿⣿⡿⠿⠛⠛⠛⠿⣿⣿⣿"));
        Assert.NotNull(SpamFilter.Check(pixel, "look █▀▀█ █▄▄█ ▀▀▀▀"));
        Assert.Null(SpamFilter.Check(pixel, "rate it ★★★★☆ █"));

        var emotes = new SpamRule { Kind = SpamKind.Emotes, Threshold = 5 };
        Assert.Equal("KEKW 6 times", SpamFilter.Check(emotes, "KEKW KEKW KEKW KEKW KEKW KEKW"));
        Assert.Null(SpamFilter.Check(emotes, "KEKW KEKW nice"));
    }

    [Fact]
    public async Task A_caught_message_is_removed_and_never_reaches_commands()
    {
        Only(Words(SpamKind.Phrases, "cheap viewers"));
        _runtime.Load(new[] { Make.Command("hi", "!hi", Make.Step("chat.send", ("text", "hello"))) });

        await Say("bot123", "!hi cheap viewers at example");
        Assert.Empty(_conn.Sent);
        Assert.Contains(_calls, c => c.StartsWith("twitch.delete-message message=m-bot123"));
        Assert.True(Make.HasActivity(_log, "Spam filter: Phrases caught Bot123 (cheap viewers), strike 1: removed the message."));
        Assert.Equal(1, _spam.Caught(_spam.Settings.Rules[0].Id));

        await Say("mod", "!hi cheap viewers", Roles.Moderator);   // moderators are never caught
        Assert.Single(_conn.Sent);
    }

    [Fact]
    public async Task The_strike_ladder_climbs_says_why_and_resets()
    {
        var rule = Words(SpamKind.Phrases, "buy followers");
        rule.Ladder = new()
        {
            new SpamStep { Action = SpamAction.Delete, Say = "@%user%, no %spamRule% here (strike %spamStrike%)" },
            new SpamStep { Action = SpamAction.Timeout, Seconds = 600, Reason = "Scam" },
            new SpamStep { Action = SpamAction.Ban, Reason = "Scam bot" },
        };
        rule.StrikeResetMinutes = 10;
        Only(rule);

        await Say("ava", "buy followers");
        await Say("ava", "buy followers now");
        await Say("ava", "BUY FOLLOWERS");
        await Say("ava", "buy followers");   // the last step repeats
        Assert.Equal("@Ava, no Phrases here (strike 1)", _conn.Sent.Single().Text);
        Assert.Contains("twitch.timeout reason=Scam,seconds=600,user=ava", _calls);
        Assert.Equal(2, _calls.Count(c => c == "twitch.ban reason=Scam bot,user=ava"));

        _time.Advance(TimeSpan.FromMinutes(11));
        await Say("ava", "buy followers");
        Assert.Equal(2, _conn.Sent.Count);   // back to strike 1
    }

    [Fact]
    public async Task Each_kind_of_viewer_gets_its_own_setting_and_follows_are_asked_once()
    {
        var rule = Words(SpamKind.Links, "clips.twitch.tv");
        rule.Name = "Links";
        rule.Audience = new()
        {
            new() { Who = "VIPs", Action = SpamAudience.Allow },
            new() { Who = SpamFilter.AudienceFollowers, Action = SpamAudience.Warn },
        };
        rule.WarnText = "@%user%, ask a mod before posting links.";
        Only(rule);
        _followers.Add("fan");

        await Say("vip", "my site.com", Roles.Vip);
        Assert.DoesNotContain(_calls, c => c.Contains("user=vip"));     // allowed by group: Twitch is not even asked
        Assert.False(Make.HasActivity(_log, "caught Vip"));

        await Say("fan", "my site.com");
        await Say("fan", "my site.com again");
        Assert.Single(_calls, c => c == "twitch.follow-age user=fan");  // remembered
        Assert.Equal(2, _conn.Sent.Count(s => s.Text == "@Fan, ask a mod before posting links."));
        Assert.True(Make.HasActivity(_log, "warned (Followers are only warned)"));
        Assert.DoesNotContain(_calls, c => c.StartsWith("twitch.timeout") || c.StartsWith("twitch.ban"));

        await Say("stranger", "my site.com");
        Assert.True(Make.HasActivity(_log, "caught Stranger (site.com), strike 1"));
    }

    [Fact]
    public async Task Same_message_again_counts_per_viewer_inside_the_window()
    {
        Only(new SpamRule { Name = "Repeat", Kind = SpamKind.Repeat, Threshold = 3, WindowSeconds = 60 });
        await Say("ava", "first!!");
        await Say("bob", "first!!");
        await Say("ava", "FIRST");
        Assert.Empty(_calls);
        await Say("ava", "first");
        Assert.Single(_calls);
        _time.Advance(TimeSpan.FromSeconds(61));
        await Say("ava", "first");
        Assert.Single(_calls);
    }

    [Fact]
    public async Task Spam_caught_runs_recipes_and_a_signed_out_twitch_is_an_error()
    {
        Only(Words(SpamKind.Phrases, "cheap viewers"));
        var recipe = new Recipe
        {
            Id = "spam", Name = "Spam reaction", Enabled = true,
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = SpamFilter.CaughtEvent } },
            Steps = { Make.Step("log", ("message", "caught %user% by %spamRule% for %spamMatch%: %spamAction%")) },
        };
        _runtime.Load(new[] { recipe });
        _twitch.Execute = null;

        await Say("bot", "cheap viewers");
        Assert.True(Make.HasActivity(_log, "caught Bot by Phrases for cheap viewers: removed the message"));
        Assert.True(Make.HasActivity(_log, "could not remove the message: Twitch is not signed in"));
    }

    [Fact]
    public void Settings_save_and_the_tester_shows_who_is_let_off()
    {
        Assert.Equal(SpamPresets.Names.Count, _spam.Settings.Rules.Count);
        Assert.Equal(new[] { "Follower scams", "Pixel art" }, _spam.Settings.Rules.Where(r => r.Enabled).Select(r => r.Name));

        var s = _spam.Settings;
        s.Rules.Single(r => r.Name == "Links").Enabled = true;
        _spam.Save(s);
        _spam.Reload();
        Assert.True(_spam.Settings.Rules.Single(r => r.Name == "Links").Enabled);

        var stranger = _spam.Test("check out twitch.tv/somebody", new SpamTester(false, Array.Empty<string>()));
        Assert.Equal(("Links", SpamAudience.Catch), (stranger!.Rule.Name, stranger.Action));
        Assert.Equal(SpamAudience.Warn, _spam.Test("check out twitch.tv/somebody", new SpamTester(true, Array.Empty<string>()))!.Action);
        Assert.Null(_spam.Test("check out twitch.tv/somebody", new SpamTester(false, new[] { Roles.Subscriber })));
    }
}
