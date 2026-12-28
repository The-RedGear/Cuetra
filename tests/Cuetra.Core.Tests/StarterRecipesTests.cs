using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Starter recipes on the pages: each one is added with one click, has no icon or color, and works
/// for real when chat types the command or the event happens. Settings > Show starter recipes hides them.
/// </summary>
public class StarterRecipesTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeConnection Chat = new();
        public readonly FakeOutput Output = new() { AutoFinish = true };

        public Setup(bool voices = true)
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(new FakeVoices());
            Host.Speech.Output = Output;
            Host.Chat.Register(Chat);
            // Start from no recipes: a first run installs a few of the starters already.
            foreach (var file in GroupFiles.RecipeFiles(Temp.Paths.Recipes).ToList()) File.Delete(file);
            Host.ReloadRecipes();
            if (voices)
            {
                Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
                Host.Voices.Save(new VoiceAlias { Name = "Squidward", EngineVoice = "david" });
            }
        }

        public void Add(params string[] ids)
        {
            foreach (var id in ids) Assert.True(StarterRecipes.Add(Host, id), id);
        }

        /// <summary>A viewer types in chat. Waits for the bot's next message and returns it.</summary>
        public async Task<string> Say(string login, string text, params string[] roles)
        {
            int before;
            lock (Chat.Sent) before = Chat.Sent.Count;
            await Host.Bus.PublishAsync(Make.ChatEvent(login, text, roles));
            await Until(() => { lock (Chat.Sent) return Chat.Sent.Count > before; }, () => $"a reply to {text}. Activity:\n" + string.Join("\n", Host.Activity.Snapshot().Take(15).Select(e => e.Message)));
            lock (Chat.Sent) return Chat.Sent[before].Text;
        }

        public string Wav(string name, string text)
        {
            var path = Path.Combine(Temp.Paths.Root, name);
            File.WriteAllBytes(path, new SpeechAudio(Encoding.ASCII.GetBytes(text), 22050, 1, 16).ToWav());
            return path;
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static async Task Until(Func<bool> condition, Func<string> what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what());
            await Task.Delay(10);
        }
    }

    static ViewerKey Key(string login) => new("twitch", "id-" + login);

    [Fact]
    public async Task Every_starter_adds_once_as_a_plain_recipe_that_loads_cleanly()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "Horn", Files = [new SoundFile { Path = s.Wav("horn.wav", "HORN") }] });
        Assert.Equal(StarterRecipes.All.Count, StarterRecipes.All.Select(r => r.Id).Distinct().Count());
        foreach (var starter in StarterRecipes.All)
        {
            Assert.True(StarterRecipes.Add(s.Host, starter.Id), starter.Id);
            Assert.False(StarterRecipes.Add(s.Host, starter.Id), starter.Id + " a second time");
        }
        var report = s.Host.ReloadRecipes();
        Assert.Empty(report.Problems);
        foreach (var starter in StarterRecipes.All)
        {
            var recipe = Assert.Single(s.Host.Runtime.Recipes, r => r.Id == starter.Id);
            Assert.Equal(starter.Group, recipe.Group);
            Assert.Null(recipe.Icon);
            Assert.Null(recipe.Color);
            Assert.Empty(StepRegistry.CreateDefault().Validate(recipe.Steps));
            Assert.DoesNotContain('\u2014', starter.Title + starter.Blurb);
            Assert.DoesNotContain('\u2013', starter.Title + starter.Blurb);
        }
        Assert.Equal(StarterRecipes.All.Count, StarterRecipes.Added(s.Host.Paths).Count);
        foreach (var page in new[] { StarterRecipes.Voice, StarterRecipes.Sounds, StarterRecipes.Points, StarterRecipes.Timers, StarterRecipes.Quotes, StarterRecipes.Rewards, StarterRecipes.Commands, StarterRecipes.Goals })
            Assert.NotEmpty(StarterRecipes.For(page));
        Assert.Contains("Added the starter recipe !voice: viewers pick their voice", string.Join("\n", s.Host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task Voice_command_lists_picks_tells_a_wrong_name_and_resets()
    {
        await using var s = new Setup();
        s.Add("voice-pick");

        Assert.Equal("Pick a voice with !voice and a name: Plankton, Squidward", await s.Say("mia", "!voice"));
        // Mia is a mod from here on, so the 5 second cooldown does not hold the next tries back.
        Assert.Equal("You now talk as Squidward.", await s.Say("mia", "!voice squidward", Roles.Moderator));
        Assert.Equal("Squidward", s.Host.Voices.ViewerVoiceFor("mia")?.Name);

        Assert.Equal("You talk as Squidward. Pick another with !voice and a name: Plankton, Squidward. !voice reset goes back.", await s.Say("mia", "!voice list", Roles.Moderator));
        Assert.Equal("There is no voice called Gary. Your voices: Plankton, Squidward.", await s.Say("mia", "!voice Gary", Roles.Moderator));
        Assert.Equal("Squidward", s.Host.Voices.ViewerVoiceFor("mia")?.Name);   // a typo keeps what they had

        Assert.Equal("You are back to the normal voice.", await s.Say("mia", "!voice reset", Roles.Moderator));
        Assert.Null(s.Host.Voices.ViewerVoiceFor("mia"));

        // Their chat is read in the voice they picked once Read chat aloud is added too.
        await s.Say("mia", "!voice Plankton", Roles.Moderator);
        s.Add("voice-read-chat");
        await s.Host.Bus.PublishAsync(Make.ChatEvent("mia", "hello everyone"));
        await Until(() => s.Output.Texts.Contains("hello everyone"), () => "chat read aloud");
        Assert.Equal("Plankton", s.Host.Speech.Messages.First(m => m.Text == "hello everyone").Parts[0].Voice.Name);
    }

    [Fact]
    public async Task Voice_command_says_so_when_there_are_no_voices_and_simulates_cleanly()
    {
        await using var s = new Setup(voices: false);
        s.Add("voice-pick");
        Assert.Equal("There are no voices to pick yet.", await s.Say("mia", "!voice"));

        await using var v = new Setup();
        v.Add("voice-pick");
        var run = await v.Host.Runtime.RunAsync("voice-pick", new() { ["user"] = "Mia", ["userName"] = "mia", ["input0"] = "Plankton", ["rawInput"] = "Plankton" }, simulated: true);
        Assert.True(run.Success, run.Error);
        Assert.Null(v.Host.Voices.ViewerVoiceFor("mia"));   // Simulate changes nothing
        Assert.Empty(v.Chat.Sent);
    }

    [Fact]
    public async Task Tts_and_skip_starters_speak_and_cut_off()
    {
        await using var s = new Setup();
        s.Add("voice-tts", "voice-skip");
        Assert.Equal("Type !tts and what to say, like !tts hello chat", await s.Say("ava", "!tts"));
        await s.Host.Bus.PublishAsync(Make.ChatEvent("bea", "!tts good game"));   // ava waits out the 30 second cooldown
        await Until(() => s.Output.Texts.Contains("good game"), () => "!tts read aloud. Activity:\n" + string.Join("\n", s.Host.Activity.Snapshot().Select(e => e.Message)));

        await s.Host.Bus.PublishAsync(Make.ChatEvent("mod", "!skip", Roles.Moderator));
        await Until(() => s.Host.Runtime.History.Recent().Any(h => h.RecipeId == "voice-skip" && h.State is RunState.Completed or RunState.Failed), () => "!skip ran");
        var skip = s.Host.Runtime.History.Recent().First(h => h.RecipeId == "voice-skip");
        Assert.True(skip.State == RunState.Completed, skip.Error);
    }

    [Fact]
    public async Task Points_starters_earn_show_the_balance_lead_and_pay_a_daily_bonus_once()
    {
        await using var s = new Setup();
        s.Add("earn-for-chatting", "coins", "top", "daily-bonus");

        await s.Host.Bus.PublishAsync(Make.ChatEvent("ava", "hi"));
        await Until(() => s.Host.Points.Get(Key("ava"), "cogCoins") == 5, () => "points for chatting");

        var balance = await s.Say("ava", "!coins");
        Assert.Matches(@"^You have \d+ Cog Coins\.$", balance);

        var daily = await s.Say("ava", "!daily");
        var m = System.Text.RegularExpressions.Regex.Match(daily, @"^You got (\d+) Cog Coins today\. Come back tomorrow!$");
        Assert.True(m.Success, daily);
        var got = int.Parse(m.Groups[1].Value);
        Assert.InRange(got, 10, 50);
        Assert.StartsWith("You already got your bonus today. Next one in", await s.Say("ava", "!daily"));
        var after = s.Host.Points.Get(Key("ava"), "cogCoins");
        Assert.InRange(after, 5 + got, 5 + got + 5);   // chatting may have paid once more, the bonus only once

        Assert.StartsWith("Top 5: ", await s.Say("ava", "!top"));
    }

    [Fact]
    public async Task Points_starters_use_your_own_currency_when_there_is_no_Cog_Coins()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        // The streamer removed Cog Coins and made their own.
        Storage.AtomicFile.WriteJson(Path.Combine(temp.Paths.Currencies, "currencies.json"), new List<Currency> { new() { Id = "gems", Name = "Gem", PluralName = "Gems" } });
        host.Points.ReloadCurrencies();
        foreach (var file in GroupFiles.RecipeFiles(temp.Paths.Recipes).ToList()) File.Delete(file);
        host.ReloadRecipes();
        Assert.Null(host.Points.GetCurrency("cogCoins"));
        Assert.True(StarterRecipes.Add(host, "coins"));
        var recipe = host.Runtime.Recipes.Single(r => r.Id == "coins");
        Assert.Equal("gems", recipe.Steps[0].Arg("currency"));
        Assert.Contains("Gems", recipe.Steps[1].Arg("text"));
    }

    [Fact]
    public async Task Brb_starters_make_the_timer_start_it_for_mods_and_say_when_it_is_over()
    {
        await using var s = new Setup();
        foreach (var t in s.Host.Timers.All().ToList()) s.Host.Timers.Delete(t.Id);
        s.Add("brb", "brb-over");
        Assert.NotNull(s.Host.Timers.Find(StarterRecipes.BrbTimer));

        await s.Host.Bus.PublishAsync(Make.ChatEvent("ava", "!brb"));   // viewers can't
        Assert.Equal("Be right back! Back in 5:00.", await s.Say("mod", "!brb", Roles.Moderator));
        Assert.Equal(Timers.TimerState.Running, s.Host.Timers.Get(StarterRecipes.BrbTimer)!.State);
        Assert.DoesNotContain(s.Chat.Sent, m => m.Text.Contains("back in", StringComparison.OrdinalIgnoreCase) && m.Text != "Be right back! Back in 5:00.");

        var over = Assert.Single(s.Host.Runtime.Recipes, r => r.Id == "brb-over");
        Assert.Equal(StarterRecipes.BrbTimer, over.Triggers[0].Timer);
        var run = await s.Host.Runtime.RunAsync("brb-over", new(), simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Contains(s.Chat.Sent, m => m.Text == "And we're back!");
    }

    [Fact]
    public async Task Quote_starters_save_a_quote_for_mods_and_show_it()
    {
        await using var s = new Setup();
        s.Add("quote", "addquote");
        Assert.Equal("Type the quote after the command, like !addquote I never miss.", await s.Say("mod", "!addquote", Roles.Moderator));
        Assert.Equal("Added quote #1.", await s.Say("mod", "!addquote I never miss", Roles.Moderator));
        Assert.StartsWith("Quote #1: \"I never miss\"", await s.Say("ava", "!quote 1"));
        // A second !quote within 10 seconds waits out the cooldown, so ask for one that is not there with the recipe itself.
        var none = await s.Host.Runtime.RunAsync("quote", new() { ["user"] = "Ava", ["userName"] = "ava", ["input0"] = "99", ["rawInput"] = "99" }, simulated: false);
        Assert.True(none.Success, none.Error);
        Assert.Contains(s.Chat.Sent, m => m.Text == "No quote matches that. Try !quote for a random one.");
    }

    [Fact]
    public async Task Hydrate_reward_starter_makes_the_reward_and_chat_redeems_it_with_points()
    {
        await using var s = new Setup();
        s.Add("reward-hydrate");
        var reward = s.Host.Rewards.Find(StarterRecipes.HydrateReward);
        Assert.NotNull(reward);
        Assert.Equal((100L, "cogCoins"), (reward!.PointsCost!.Value, reward.Currency));
        Assert.Equal(reward.Id, s.Host.Runtime.Recipes.Single(r => r.Id == "reward-hydrate").Triggers[0].Reward);

        s.Host.Points.Add(Key("ava"), "cogCoins", 150, "test", "ava");
        await s.Host.Bus.PublishAsync(Make.ChatEvent("ava", "!redeem Hydrate"));
        await Until(() => { lock (s.Chat.Sent) return s.Chat.Sent.Any(m => m.Text == "Ava says: time to drink some water!"); }, () => "the hydrate reminder");
        Assert.Equal(50, s.Host.Points.Get(Key("ava"), "cogCoins"));
    }

    [Fact]
    public async Task Sound_starters_need_a_sound_first_then_play_it_for_a_follow()
    {
        await using var s = new Setup();
        var panel = new StarterPanel(s.Host, StarterRecipes.Sounds);
        var follow = panel.Rows.Single(r => r.Starter.Id == "sound-follow");
        follow.Add.Execute(null);
        Assert.False(follow.IsAdded);
        Assert.True(panel.IsProblem);
        Assert.Equal("Could not add Sound when someone follows: Add a sound on Voice > Sounds first, then add this.", panel.Message);
        Assert.Contains(s.Host.Activity.Snapshot(), e => e.Message == panel.Message);

        s.Host.Voices.SaveSound(new VoiceSound { Name = "Horn", Files = [new SoundFile { Path = s.Wav("horn.wav", "HORN") }] });
        follow.Add.Execute(null);
        Assert.True(follow.IsAdded);
        Assert.False(panel.IsProblem);
        Assert.Equal("Horn", s.Host.Runtime.Recipes.Single(r => r.Id == "sound-follow").Steps[0].Arg("sound"));

        await s.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("fin") });
        await Until(() => s.Output.Played.Any(p => p.Text == "HORN"), () => "the follow sound");

        s.Add("sound-raid");
        await s.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Raid, Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 12 } });
        await Until(() => { lock (s.Chat.Sent) return s.Chat.Sent.Any(m => m.Text == "Thank you Ava for the raid with 12 viewers!"); }, () => "the raid thanks");
    }

    [Fact]
    public async Task Command_starters_greet_lurk_and_roll()
    {
        await using var s = new Setup();
        s.Add("hello", "lurk", "dice");
        Assert.Equal("Hi Ava, welcome in!", await s.Say("ava", "!hi"));
        Assert.Equal("Ava is lurking. Enjoy the stream!", await s.Say("ava", "!lurk"));
        Assert.Matches("^You rolled a [1-6]\\.$", await s.Say("ava", "!roll"));
    }

    [Fact]
    public async Task One_switch_hides_every_page_panel_and_is_remembered()
    {
        await using var s = new Setup();
        var show = new StarterSwitch();
        bool? saved = null;
        show.Load(true, on => saved = on);
        var timers = new StarterPanel(s.Host, StarterRecipes.Timers, show);
        var speak = new VoiceSpeakPage(s.Host, new FakeShell());
        speak.Starters.Attach(show);
        Assert.True(timers.Visible);
        Assert.True(speak.Starters.Visible);

        speak.Starters.HideAll.Execute(null);
        Assert.False(timers.Visible);
        Assert.False(speak.Starters.Visible);
        Assert.False(saved);

        show.Show = true;
        Assert.True(timers.Visible);
        Assert.True(saved);

        var path = Path.Combine(s.Temp.Paths.Root, "preferences.json");
        var prefs = Preferences.Load(path);
        Assert.True(prefs.ShowStarters);   // on for new streamers
        prefs.ShowStarters = false;
        Assert.True(prefs.Save(path));
        Assert.False(Preferences.Load(path).ShowStarters);
    }

    [Fact]
    public async Task A_page_shows_a_starter_as_added_again_after_it_is_deleted()
    {
        await using var s = new Setup();
        var panel = new StarterPanel(s.Host, StarterRecipes.Commands);
        var hello = panel.Rows.Single(r => r.Starter.Id == "hello");
        hello.Add.Execute(null);
        Assert.True(hello.IsAdded);
        Assert.Equal("Added !hello to Recipes, in Chat commands. Change it there like any recipe.", panel.Message);
        Make.RemoveRecipe(s.Host.Paths, "hello");
        s.Host.ReloadRecipes();
        Assert.False(hello.IsAdded);
        Assert.True(hello.Add.CanExecute(null));
    }

    [Fact]
    public async Task Recipes_a_first_run_installed_show_as_already_added()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var commands = new StarterPanel(host, StarterRecipes.Commands);
        Assert.True(commands.Rows.Single(r => r.Starter.Id == "hello").IsAdded);
        Assert.False(commands.Rows.Single(r => r.Starter.Id == "lurk").IsAdded);
        Assert.False(StarterRecipes.Add(host, "hello"));   // the first-run one is kept as it is
    }

    [Fact]
    public async Task The_panel_is_one_folded_line_that_opens_and_counts_what_is_added()
    {
        await using var s = new Setup();
        var panel = new StarterPanel(s.Host, StarterRecipes.Commands);
        Assert.False(panel.IsOpen);   // quiet until clicked
        Assert.Equal("3 ready", panel.CountText);
        panel.Toggle.Execute(null);
        Assert.True(panel.IsOpen);
        panel.Rows.Single(r => r.Starter.Id == "lurk").Add.Execute(null);
        Assert.Equal("3 ready, 1 added", panel.CountText);
        panel.Toggle.Execute(null);
        Assert.False(panel.IsOpen);
    }

    /// <summary>The owner asked for starters below each page's own content, never above it.</summary>
    [Fact]
    public void Every_page_shows_its_starters_below_its_own_content()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(dir!.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"));
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var placed = xaml.Descendants().Where(e => e.Name.LocalName == "ContentControl" && (string?)e.Attribute("Content") == "{Binding Starters}").ToList();
        var pages = new[] { "CommandsViewModel", "TimersViewModel", "CurrenciesViewModel", "QuotesPage", "VoiceSpeakPage", "VoiceSoundsPage", "RewardsPage", "GoalsViewModel" };
        Assert.Equal(pages.Length, placed.Count);
        foreach (var page in pages)
        {
            var template = xaml.Descendants().Single(e => e.Name.LocalName == "DataTemplate" && (string?)e.Attribute("DataType") == "{x:Type vm:" + page + "}");
            var cc = Assert.Single(placed, c => c.Ancestors().Contains(template));
            var dock = (string?)cc.Attribute(System.Xml.Linq.XName.Get("DockPanel.Dock"));
            if (dock is not null) Assert.True(dock == "Bottom", page + " docks its starters to the " + dock);
            else Assert.True(cc.ElementsAfterSelf().All(e => e.Name.LocalName.Contains('.')), page + " has content below its starters");
        }
    }
}
