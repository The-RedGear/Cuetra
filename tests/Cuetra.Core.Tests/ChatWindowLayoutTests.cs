using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;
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
    public async Task Events_count_while_you_are_on_another_tab_and_the_side_menu_shows_only_in_settings()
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

            Assert.False(chat.RailShown);   // chat gets the whole width
            chat.OpenSettingsHere.Execute(null);
            Assert.True(chat.RailShown);    // the cog brings the settings and their side menu
            chat.CloseSettings.Execute(null);
            Assert.False(chat.RailShown);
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

    [Fact]
    public async Task Quick_actions_are_made_in_chat_settings_from_a_recipe_you_pick()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe { Id = "tts", Name = "Speak from chat", Steps = { Make.Step("log", ("message", "%message%")) } });
            host.ReloadRecipes();
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            var place = settings.QuickPlaces.Single(p => p.Where == QuickActions.Message);

            // Add, then pick the recipe: the button is saved on that recipe as a quick action trigger.
            place.Add.Execute(null);
            Assert.True(place.NeedsRecipe);
            place.EditTitle = "TTS Message";
            place.EditRecipe = place.Recipes.Single(r => r.Id == "tts");
            await PresentationTests.Until(() => host.Runtime.Recipes.Single(r => r.Id == "tts").Triggers.Any(t => t.Type == QuickActions.Message));
            var trigger = host.Runtime.Recipes.Single(r => r.Id == "tts").Triggers.Single();
            Assert.Equal("TTS Message", trigger.Name);
            Assert.Equal("TTS Message", Assert.Single(place.Buttons).Label);
            Assert.Equal("TTS Message", place.EditTitle);   // still editing the same button

            // Only on Twitch.
            place.EditPlatform = "Twitch";
            await PresentationTests.Until(() => host.Runtime.Recipes.Single(r => r.Id == "tts").Triggers.Single().Platform == "twitch");

            // It shows on your own messages and simulated ones too, not only viewers'.
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("theredgear", "test") with { IsSelf = true });
            await host.Chat.IngestAsync(Make.Chat("bo", "hi") with { Platform = "kick" });
            await PresentationTests.Until(() => chat.Messages.Count == 2);
            Assert.Contains(chat.Messages[0].Actions, a => a.Label == "TTS Message");
            Assert.DoesNotContain(chat.Messages[0].Actions, a => a.Label == "Reply");     // no reply or moderation on yourself
            Assert.DoesNotContain(chat.Messages[1].Actions, a => a.Label == "TTS Message");   // Kick: Twitch only

            place.Remove.Execute(null);
            await PresentationTests.Until(() => host.Runtime.Recipes.Single(r => r.Id == "tts").Triggers.Count == 0);
            Assert.False(place.HasButtons);
        }
    }

    [Fact]
    public async Task Chats_you_are_not_connected_to_get_no_tab_and_the_draft_shows_its_emotes()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            // Nothing connected in a test: no platform tabs and no Send to logos.
            Assert.Empty(chat.Targets);
            Assert.Equal(new[] { ChatViewModel.AllTab, ChatViewModel.EventsTab }, chat.Tabs);

            session.Host.Look.SetPlatformEmotes("twitch", new[] { ("gearPog", "https://e/gearpog", true) });
            chat.Draft = "test";
            Assert.False(chat.HasDraftEmotes);
            chat.Draft = "test gearPog";
            Assert.True(chat.HasDraftEmotes);
            Assert.Contains(chat.DraftParts, p => p.Text == "gearPog" && p.IsEmote);
        }
    }

    [Fact]
    public async Task Every_quick_action_you_made_shows_on_hover_and_Collapse_puts_it_in_the_menu()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            // A recipe that is turned off, like a new one: its buttons still show and run.
            host.Store.Save(new Recipe
            {
                Id = "read", Name = "Read message", Enabled = false,
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "TTS", Color = "#E5484D" },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Combat", Collapse = true },
                },
                Steps = { Make.Step("log", ("message", "read %message%")) },
            });
            host.ReloadRecipes();
            var chat = shell.Chat;
            await host.Chat.IngestAsync(Make.Chat("bo", "hello there"));
            await PresentationTests.Until(() => chat.Messages.Count == 1);
            var line = chat.Messages[0];
            Assert.Equal("TTS", line.Actions[0].Label);                       // yours first, before reply and moderation
            Assert.DoesNotContain(line.Actions, a => a.Label == "Combat");   // collapsed: not a button of its own
            var menu = chat.MenuFor(line)!;
            Assert.Equal("Combat", menu[0].Header);                          // the ⋮ menu has it at the top

            line.Actions[0].Run.Execute(null);
            await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("read hello there")));

            // A button made while the message is already in chat shows on it too, and the screen is told.
            var told = false;
            line.PropertyChanged += (_, e) => told |= e.PropertyName == nameof(ChatLine.Actions);
            var r = host.Store.LoadAll().Recipes.Single(x => x.Id == "read");
            r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Later" });
            host.Store.Save(r);
            host.ReloadRecipes();
            await PresentationTests.Until(() => line.Actions.Any(a => a.Label == "Later"));
            Assert.True(told);
        }
    }

    [Fact]
    public async Task Up_and_Down_in_the_message_box_go_through_what_you_sent()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            chat.Simulate = true;   // nothing connected in a test: simulated lines are remembered too
            foreach (var text in new[] { "first", "second" })
            {
                chat.Draft = text;
                chat.Send.Execute(null);
                await PresentationTests.Until(() => chat.Draft == "");
            }
            chat.Draft = "half typ";
            chat.MoveSuggestion.Execute("-1");
            Assert.Equal("second", chat.Draft);
            chat.MoveSuggestion.Execute("-1");
            Assert.Equal("first", chat.Draft);
            chat.MoveSuggestion.Execute("-1");
            Assert.Equal("first", chat.Draft);      // stays at the oldest
            chat.MoveSuggestion.Execute("1");
            Assert.Equal("second", chat.Draft);
            chat.MoveSuggestion.Execute("1");
            Assert.Equal("half typ", chat.Draft);   // past the newest: what you were typing comes back
            Assert.Equal(chat.Draft.Length, chat.CaretAt);
        }
    }
}
