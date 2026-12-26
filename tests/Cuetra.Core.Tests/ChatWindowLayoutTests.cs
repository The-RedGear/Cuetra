using Cuetra.Core.Chat;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The redesigned Chat window: newest at the top, the Events count, :name emotes, the emote panel, the rail and settings inside it.</summary>
public class ChatWindowLayoutTests
{
    static void Save(ChatLook look, Action<ChatLookSettings> change) { var x = look.Settings; change(x); look.Save(x); }

    [Fact]
    public async Task Newest_at_the_top_puts_each_new_message_first()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("bo", "one"));
            await host.Chat.IngestAsync(Make.Chat("bo", "two"));
            await PresentationTests.Until(() => chat.Messages.Count == 2);
            Assert.Equal(new[] { "one", "two" }, chat.Messages.Select(m => m.Text));

            Save(host.Look, x => x.NewestFirst = true);
            await PresentationTests.Until(() => chat.NewestFirst);
            Assert.Equal(new[] { "two", "one" }, chat.Messages.Select(m => m.Text));
            await host.Chat.IngestAsync(Make.Chat("bo", "three"));
            await PresentationTests.Until(() => chat.Messages.Count == 3);
            Assert.Equal("three", chat.Messages[0].Text);

            Save(host.Look, x => x.AlternateRows = true);
            await PresentationTests.Until(() => chat.AlternationCount == 2);
        }
    }

    [Fact]
    public async Task Typing_a_colon_and_a_name_lists_emotes_and_Enter_puts_one_in()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var look = session.Host.Look;
            look.SetPlatformEmotes("twitch", new[] { ("gearPog", "https://e/1", true), ("PogChamp", "https://e/2", false) });
            var chat = shell.Chat;

            chat.Draft = "nice :po";
            Assert.True(chat.HasEmoteSuggestions);
            Assert.Equal(new[] { "gearPog", "PogChamp" }, chat.EmoteSuggestions.Select(e => e.Code));   // the channel's own first
            chat.MoveSuggestion.Execute("1");
            Assert.Equal("PogChamp", chat.EmoteSuggestion!.Code);
            chat.Submit.Execute(null);   // Enter picks instead of sending
            Assert.Equal("nice PogChamp ", chat.Draft);
            Assert.Equal(chat.Draft.Length, chat.CaretAt);
            Assert.False(chat.HasEmoteSuggestions);
            Assert.Equal("PogChamp", look.Recent[0]);

            // :name: typed out in full becomes the emote, like Discord.
            chat.Draft = "gg :gearpog:";
            Assert.Equal("gg gearPog ", chat.Draft);

            // One letter is not enough, and Escape closes the list.
            chat.Draft = ":p";
            Assert.False(chat.HasEmoteSuggestions);
            chat.Draft = ":pog";
            chat.CloseSuggestions.Execute(null);
            Assert.False(chat.HasEmoteSuggestions);
        }
    }

    [Fact]
    public async Task The_emote_panel_groups_used_lately_then_channel_emotes_then_each_service()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var look = session.Host.Look;
            look.SetPlatformEmotes("twitch", new[] { ("gearPog", "https://e/1", true), ("Kappa", "https://e/2", false) });
            look.SetPlatformEmotes("kick", new[] { ("KEKW", "https://e/3", false) });
            look.UseEmote("Kappa");
            var chat = shell.Chat;
            chat.EmotePanelOpen = true;
            Assert.Equal(new[] { "Used lately", "Channel emotes", "Twitch", "Kick" }, chat.EmoteGroups.Select(g => g.Title));
            Assert.Equal(new[] { "All", "Twitch", "Kick" }, chat.EmoteSources);

            chat.EmoteSource = "Kick";
            Assert.Equal(new[] { "Kick" }, chat.EmoteGroups.Select(g => g.Title));
            chat.EmoteSource = "All";
            chat.EmoteSearch = "kap";
            Assert.Equal("Kappa", Assert.Single(Assert.Single(chat.EmoteGroups).Emotes).Code);

            chat.InsertEmote.Execute(chat.EmoteGroups[0].Emotes[0]);
            chat.InsertEmote.Execute(chat.EmoteGroups[0].Emotes[0]);
            Assert.Equal("Kappa Kappa ", chat.Draft);
            chat.HoverEmote.Execute(chat.EmoteGroups[0].Emotes[0]);
            Assert.Contains("Twitch", chat.HoveredText);
        }
    }

    [Fact]
    public async Task Events_count_while_you_are_on_another_tab_and_the_rail_folds_away()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            await host.Bus.PublishAsync(new Events.ShowEvent { Source = "twitch", Type = "raid", Actor = new Events.Actor("twitch", "1", "ava", "Ava", Array.Empty<string>()), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
            await PresentationTests.Until(() => chat.UnseenEvents == 1);
            chat.Tab = ChatViewModel.EventsTab;
            Assert.Equal(0, chat.UnseenEvents);

            Assert.True(chat.RailShown);
            chat.ToggleRail.Execute(null);
            await PresentationTests.Until(() => !chat.RailShown);
            Assert.True(host.Look.Settings.RailFolded);
            chat.OpenSettingsHere.Execute(null);
            Assert.True(chat.RailShown);   // settings pages live on the rail
            chat.CloseSettings.Execute(null);
            Assert.False(chat.RailShown);
            chat.ToggleRail.Execute(null);
            await PresentationTests.Until(() => chat.RailShown);
        }
    }

    [Fact]
    public async Task The_gear_opens_chat_settings_inside_the_window_page_by_page()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            Assert.True(chat.CanOpenSettings);
            chat.OpenSettingsHere.Execute(null);
            Assert.True(chat.SettingsOpen);
            Assert.False(chat.ChatOpen);
            Assert.Equal("General", chat.SettingsTitle);
            Assert.Contains(chat.SettingsPages, p => p.Key == "overlay");
            var events = chat.SettingsPages.First(p => p.HasMark);
            chat.SettingsPage = events;
            Assert.Equal("events", chat.SettingsSection);
            Assert.Equal(events.Title.Replace(" events", ""), chat.Settings!.EventPlatform);
            Assert.Contains(chat.ListMenu("settings-pages")!, e => e.Header == "Hide");
            Assert.Contains(chat.ListMenu("composer")!, e => e.Header == "Simulate as a viewer");

            chat.Settings.NewestFirst = true;
            Assert.True(session.Host.Look.Settings.NewestFirst);
            chat.Settings.Font = "Consolas";
            await PresentationTests.Until(() => chat.Look.Font == "Consolas");
            chat.Settings.Font = ChatSettingsViewModel.CuetraFont;
            await PresentationTests.Until(() => chat.Look.Font is null);
        }
    }
}
