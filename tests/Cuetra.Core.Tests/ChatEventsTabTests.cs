using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Chat's Events tab, the pause while you scroll up, and the event-by-event switches in Chat settings.</summary>
public class ChatEventsTabTests
{
    [Fact]
    public async Task The_Events_tab_holds_only_events_and_each_event_can_be_moved_between_chat_and_the_tab()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var chat = shell.Chat;
            Assert.Equal(ChatViewModel.EventsTab, chat.Tabs.Last());

            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = Make.Viewer("fin") });
            await host.Chat.IngestAsync(Make.Chat("priya", "hello"));
            await PresentationTests.Until(() => chat.Messages.Count >= 2);
            Assert.DoesNotContain(chat.Messages, m => m.Author == "Fin"); // follows are off in chat by default

            chat.Tab = ChatViewModel.EventsTab;
            Assert.All(chat.Messages, m => Assert.True(m.IsEvent));
            Assert.Equal(2, chat.Messages.Count); // the raid and the follow

            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            var raidRow = settings.EventRows.Single(r => r.Type == "raid");
            Assert.True(raidRow.InChat);
            Assert.True(raidRow.InFeed);
            Assert.Contains("of", settings.EventCount);
            Assert.True(ChatEvents.For("twitch").Count > 10); // every Twitch event can be picked

            raidRow.InFeed = false;
            await PresentationTests.Until(() => chat.Messages.Count == 1);
            Assert.False(settings.EventRows.Single(r => r.Type == "raid").InFeed);
            chat.Tab = ChatViewModel.AllTab;
            Assert.Contains(chat.Messages, m => m.EventKind == "raid"); // still in chat

            settings.EventFilter = "raid";
            Assert.All(settings.EventRows, r => Assert.Contains("aid", r.Title, StringComparison.OrdinalIgnoreCase));
            settings.EventFilter = "";
            settings.ResetEvents.Execute(null);
            Assert.Empty(host.Look.Settings.Events);

            // An event that is off everywhere out of the box can be turned on one by one.
            var vip = settings.EventRows.FirstOrDefault(r => !ChatEvents.IsFamiliar(r.Type));
            Assert.NotNull(vip);
            Assert.False(vip!.InChat);
            vip.InChat = true;
            Assert.True(ChatEvents.InChat(host.Look.Settings, "twitch", vip.Type));
        }
    }

    [Fact]
    public async Task Scrolling_up_pauses_chat_and_counts_what_comes_in_until_you_jump_back()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            chat.ScrolledUp = true;
            Assert.Equal("Paused", chat.PausedText);
            await session.Host.Chat.IngestAsync(Make.Chat("a", "one"));
            await session.Host.Chat.IngestAsync(Make.Chat("b", "two"));
            await PresentationTests.Until(() => chat.Unseen == 2);
            Assert.Equal("Paused, 2 new messages", chat.PausedText);
            chat.JumpToNewest.Execute(null);
            Assert.False(chat.ScrolledUp);
            Assert.Equal(0, chat.Unseen);
        }
    }

    [Fact]
    public async Task Chat_settings_lists_quick_actions_by_place_and_makes_new_ones_as_recipes()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "so", Name = "Shoutout recipe",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Shout" } },
                Steps = { Make.Step("log", ("message", "x")) },
            });
            host.ReloadRecipes();
            var settings = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            await PresentationTests.Until(() => settings.QuickPlaces.Single(p => p.Where == QuickActions.Message).HasButtons);

            Assert.Equal(new[] { "Chat bar", "On a message", "On a viewer", "On an event" }, settings.QuickPlaces.Select(p => p.Title));
            var shout = Assert.Single(settings.QuickPlaces.Single(p => p.Where == QuickActions.Message).Buttons);
            Assert.Equal(("Shout", "Shoutout recipe"), (shout.Label, shout.RecipeName));
            Assert.False(settings.QuickPlaces.Single(p => p.Where == QuickActions.Global).HasButtons);

            shout.Open.Execute(null);
            Assert.Same(shell.Find("Recipes").Page, shell.Current);

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Ok.Execute(null); });
            settings.QuickPlaces.Single(p => p.Where == QuickActions.Viewer).New!.Execute(null);
            await PresentationTests.Until(() => host.Runtime.Recipes.Any(r => r.Triggers.Any(t => t.Type == QuickActions.Viewer)));
        }
    }
}
