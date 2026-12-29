using Cuetra.Core.Moderation;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class SpamFilterPageTests
{
    static SpamFilterViewModel Page(ShellViewModel shell) =>
        (SpamFilterViewModel)shell.Find("Spam filter").Page!;
    static WordFilterPage Words(ShellViewModel shell) => (WordFilterPage)shell.Find("Word filter").Page!;

    [Fact]
    public async Task Edits_save_straight_away_and_the_tester_shows_who_gets_through()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            Assert.Equal("Follower scams", page.Selected!.Name);
            page.Selected = page.Rules.Single(r => r.Name == "Links");
            var links = page.Selected!;
            links.On = true;
            links.Words = "clips.twitch.tv\nyoutube.com/@mine";
            links.Audience.Single(a => a.Who == "Subscribers").Choice = (int)SpamAudience.Catch;
            Assert.False(links.Audience.Single(a => a.Who == "Moderators").CanChange);

            var saved = session.Host.Spam.Settings.Rules.Single(r => r.Name == "Links");
            Assert.True(saved.Enabled);
            Assert.Equal(new[] { "clips.twitch.tv", "youtube.com/@mine" }, saved.Words);
            Assert.DoesNotContain(saved.Audience, a => a.Who == "Subscribers");

            page.TryText = "watch me at twitch.tv/somebody";
            Assert.True(page.TryCaught);
            Assert.Equal("Caught by Links (twitch.tv/somebody): strike 1, removed the message. As a vip it would get through.", page.TryResult);
            page.TryAs = 1;
            Assert.StartsWith("Caught by Links (twitch.tv/somebody): removed and warned, because Followers are only warned.", page.TryResult);
            page.TryText = "my clip https://clips.twitch.tv/Abc";
            Assert.False(page.TryCaught);

            links.Ladder[0].ActionIndex = (int)SpamAction.Timeout;
            links.Ladder[0].Seconds = "soon";
            Assert.Equal(600, session.Host.Spam.Settings.Rules.Single(r => r.Name == "Links").Ladder[0].Seconds);   // not a number: kept
            links.AddStep.Execute(null);
            Assert.Equal("4th and on strike", links.Ladder.Last().Strike);
        }
    }

    [Fact]
    public async Task Word_rules_can_say_something_else_and_match_closer_and_the_tester_shows_what_is_read()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Words(shell);
            Assert.All(page.Rules, r => Assert.False(r.CloserMatch));   // rules already there keep how they match
            page.ListMenu("spam.add")!.Find("Swear words: strong")!.Command!.Execute(null);
            var rule = page.Selected!;
            Assert.True(rule.CloserMatch);
            rule.On = true;
            rule.UseIndex = (int)SpamUse.Voice;
            rule.Words = "darn";
            Assert.False(rule.ShowReplacement);
            rule.VoiceActionIndex = (int)SpamVoiceAction.Replace;
            Assert.True(rule.ShowReplacement);
            rule.Replacement = "oops";
            var saved = session.Host.Spam.Settings.Rules.Last();
            Assert.Equal((SpamVoiceAction.Replace, "oops", true), (saved.VoiceAction, saved.Replacement, saved.CloserMatch));

            page.TryText = "oh d*rn it";
            Assert.Equal("Gets through to your recipes. Read aloud as: oh oops it", page.TryResult);
            rule.VoiceActionIndex = (int)SpamVoiceAction.Skip;
            Assert.Equal("Gets through to your recipes. Not read aloud.", page.TryResult);
            page.TryText = "darning";
            Assert.Equal("Gets through to your recipes.", page.TryResult);
            rule.CloserMatch = false;
            Assert.False(session.Host.Spam.Settings.Rules.Last().CloserMatch);
        }
    }

    [Fact]
    public async Task Rules_are_added_from_presets_duplicated_and_deleted()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            var before = page.Rules.Count;
            page.ListMenu("spam.add")!.Find("Empty rule", "Pixel art")!.Command!.Execute(null);
            var all = session.Host.Spam.Settings.Rules.Count;
            Assert.Equal(before + 1, page.Rules.Count);
            Assert.Equal(30, page.Selected!.ToRule().Threshold);

            page.MenuFor(page.Selected)!.Find("Duplicate")!.Command!.Execute(null);
            Assert.Equal("Pixel art copy", page.Selected!.Name);

            page.MenuFor(page.Selected)!.Find("Delete rule...")!.Command!.Execute(null);   // no answer: cancelled
            Assert.Equal(before + 2, page.Rules.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.MenuFor(page.Selected)!.Find("Delete rule...")!.Command!.Execute(null);
            Assert.Equal(before + 1, page.Rules.Count);
            Assert.Equal(all, session.Host.Spam.Settings.Rules.Count);
        }
    }

    [Fact]
    public async Task Spam_filter_and_Word_filter_show_one_list_and_keep_each_others_rules()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var spam = Page(shell);
            var words = Words(shell);
            string[] Saved() => host.Spam.Settings.Rules.Select(r => r.Name).ToArray();
            void Add(SpamFilterViewModel page, params string[] what) => page.ListMenu("spam.add")!.Find(what)!.Command!.Execute(null);

            // Each rule is on one page, and each page offers only its own kinds.
            Assert.Empty(spam.Rules.Where(r => r.Kind == SpamKind.SwearWords));
            Assert.All(words.Rules, r => Assert.Equal(SpamKind.SwearWords, r.Kind));
            Assert.Equal(Saved().Order(), spam.Rules.Concat(words.Rules).Select(r => r.Name).Order());
            Assert.Null(spam.ListMenu("spam.add")!.Find("Swear words: strong"));
            Assert.Null(words.ListMenu("spam.add")!.Find("Links"));
            Assert.NotNull(words.ListMenu("spam.add")!.Find("Slurs"));

            // Saving on one page keeps what the other just did.
            var before = Saved().Length;
            Add(words, "Swear words: mild");
            words.Selected!.Name = "My words";
            Add(spam, "Links");
            spam.Selected!.Name = "My links";
            words.Selected!.Words = "darn";
            Assert.Equal(before + 2, Saved().Length);
            Assert.Equal(new[] { "My words", "My links" }, Saved()[^2..]);
            Assert.Equal(new[] { "darn" }, host.Spam.Settings.Rules.Single(r => r.Name == "My words").Words);
            Assert.DoesNotContain(spam.Rules, r => r.Name == "My words");

            // Move up goes past the rule above it on this page, wherever that one is in the whole list.
            Add(words, "Slurs");
            words.Selected!.Name = "My slurs";
            words.MenuFor(words.Selected)!.Find("Move up")!.Command!.Execute(null);
            Assert.Equal(new[] { "My slurs", "My words", "My links" }, Saved()[^3..]);
            Assert.Equal(new[] { "My slurs", "My words" }, words.Rules.Select(r => r.Name).TakeLast(2));

            // Trying a message checks the rules of both pages.
            words.Rules.Single(r => r.Name == "My words").On = true;
            spam.TryText = "darn";
            Assert.True(spam.TryCaught);
            words.Rules.Single(r => r.Name == "My words").On = false;
            Assert.False(spam.TryCaught);   // tried again after the change on the other page

            // One switch for all of it, and both pages show it.
            words.Enabled = false;
            Assert.False(spam.Enabled);
            Assert.False(host.Spam.Settings.Enabled);
            spam.Enabled = true;
            Assert.True(words.Enabled && host.Spam.Settings.Enabled);

            // The link from Spam filter.
            Assert.Null(words.OpenWordFilter);
            spam.OpenWordFilter!.Execute(null);
            Assert.Same(words, shell.Current);
        }
    }

    [Fact]
    public async Task A_save_that_fails_is_asked_about_once_for_the_page_it_was_on()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var spam = Page(shell);
            var words = Words(shell);
            var file = Path.Combine(session.Host.Paths.Services, "spam-filter.json");
            File.Delete(file);
            Directory.CreateDirectory(file);   // a folder in the way: nothing can be written there
            shell.Go(shell.Find("Word filter"));
            words.Rules[0].On = !words.Rules[0].On;
            Assert.True(words.HasUnsavedEdits);
            Assert.False(spam.HasUnsavedEdits);
            Assert.StartsWith("Could not save the spam filter", words.Message);
            Directory.Delete(file);
            words.SaveEdits();
            Assert.False(words.HasUnsavedEdits);
            Assert.Null(words.Message);
        }
    }
}
