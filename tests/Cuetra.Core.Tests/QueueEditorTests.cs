using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class QueueEditorTests
{
    static void Click(IReadOnlyList<MenuEntry>? menu, params string[] path) => menu!.Find(path)!.Command!.Execute(null);

    /// <summary>What the "user" types in the next queue window before pressing its button.</summary>
    static void Answer(PresentationTests.FakeShell ui, Action<QueueEditorDialog> fill) =>
        ui.Answers.Enqueue(dlg => { fill((QueueEditorDialog)dlg); dlg.Ok.Execute(null); });

    static QueueEditorDialog Last(PresentationTests.FakeShell ui) => (QueueEditorDialog)ui.Dialogs[^1];

    // The bug: after editing a queue, the page form stayed on that queue, so typing a new name tried to
    // rename it. For the default queue, or any queue a recipe used, that was refused, and no new queue
    // could be made. New queue now always opens an empty window that adds a queue.
    [Fact]
    public async Task Renaming_a_used_queue_moves_its_recipes_and_New_queue_starts_empty()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d)
        {
            await using (session)
            {
                var page = (QueuesViewModel)shell.Find("Queues").Page!;
                Assert.Contains(session.Host.Runtime.Recipes, r => r.Queue == "alerts");

                // Renaming alerts takes its recipes with it, then back again.
                var users = session.Host.Runtime.Recipes.Count(r => r.Queue == "alerts");
                Answer(ui, q => q.QueueName = "big-alerts");
                page.Edit(page.Items.Single(q => q.Name == "alerts"));
                Assert.Equal("Edit queue: alerts", Last(ui).Title);
                Assert.True(Last(ui).Accepted, Last(ui).Error);
                Assert.Equal(users, session.Host.Runtime.Recipes.Count(r => r.Queue == "big-alerts"));
                Assert.DoesNotContain(session.Host.Runtime.Recipes, r => r.Queue == "alerts");
                Answer(ui, q => q.QueueName = "alerts");
                page.Edit(page.Items.Single(q => q.Name == "big-alerts"));
                Assert.True(Last(ui).Accepted, Last(ui).Error);
                Assert.Equal(users, session.Host.Runtime.Recipes.Count(r => r.Queue == "alerts"));

                // New queue starts empty and adds the queue, whatever was edited before.
                Answer(ui, q => { Assert.Equal("", q.QueueName); q.QueueName = " music "; q.Blocking = true; });
                page.NewQueue.Execute(null);
                Assert.True(Last(ui).Accepted, Last(ui).Error);
                Assert.Equal("Blocking", page.Items.Single(q => q.Name == "music").Mode);
                var saved = session.Host.Store.LoadAll().Queues;
                Assert.True(saved.Single(q => q.Name == "music").Blocking);
                Assert.True(saved.Single(q => q.Name == "alerts").Blocking);

                // A recipe can use it, and its runs go through it.
                var recipes = (RecipesViewModel)shell.Find("Recipes").Page!;
                Click(recipes.RowMenu(recipes.Items.Single(r => r.Id == "raid-thanks")), "Queue", "music");
                Assert.Equal("music", session.Host.Runtime.Find("raid-thanks")!.Queue);
                await session.Host.Runtime.SimulateAsync("raid-thanks", new SimScenario { Trigger = "raid", User = "BigStreamer", Args = { ["viewers"] = "250" } });
                await PresentationTests.Until(() => page.Items.Single(q => q.Name == "music").Completed == 1);

                // An unused custom queue can be renamed; a name already taken cannot.
                Answer(ui, q => q.QueueName = "spare");
                page.NewQueue.Execute(null);
                Answer(ui, q => q.QueueName = "MUSIC");
                page.NewQueue.Execute(null);
                Assert.Contains("already a queue called MUSIC", Last(ui).Error);
                Answer(ui, q => q.QueueName = "extra");
                page.Edit(page.Items.Single(q => q.Name == "spare"));
                Assert.True(Last(ui).Accepted, Last(ui).Error);
                Assert.DoesNotContain(page.Items, q => q.Name == "spare");
                Assert.Contains(page.Items, q => q.Name == "extra");
            }

            // Still there after a restart.
            await using var again = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
            var queues = again.Host.Runtime.QueueDefinitions;
            Assert.True(queues.Single(q => q.Name == "music").Blocking);
            Assert.Contains(queues, q => q.Name == "extra");
            Assert.Equal("music", again.Host.Runtime.Find("raid-thanks")!.Queue);
        }
    }

    [Fact]
    public async Task Save_validates_names_and_persists_edits()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new QueuesViewModel(session, ui);
            Answer(ui, q => q.QueueName = " ");
            page.NewQueue.Execute(null);
            Assert.Contains("Type a queue name", Last(ui).Error);
            Assert.Equal("New queue", Last(ui).Title);

            Answer(ui, q => q.QueueName = "default");
            page.NewQueue.Execute(null);
            Assert.Contains("already a queue", Last(ui).Error);

            Answer(ui, q => { q.QueueName = " Music "; q.Blocking = true; });
            page.NewQueue.Execute(null);
            var row = page.Items.Single(q => q.Name == "Music");
            Assert.Equal("Blocking", row.Mode);
            Assert.Equal("Saved Music.", page.Message);

            Answer(ui, q => { Assert.True(q.Blocking); Assert.Equal("Music", q.QueueName); q.QueueName = "Songs"; q.Blocking = false; });
            page.Edit(row);
            var saved = session.Host.Store.LoadAll().Queues;
            Assert.DoesNotContain(saved, q => q.Name == "Music");
            Assert.False(saved.Single(q => q.Name == "Songs").Blocking);
            Assert.Contains(saved, q => q.Name == "default");

            // The default queue keeps its name.
            Answer(ui, q => q.QueueName = "main");
            page.Edit(page.Items.Single(q => q.Name == "default"));
            Assert.Contains("default queue keeps its name", Last(ui).Error);

            // Cancelling changes nothing.
            page.NewQueue.Execute(null);
            Assert.False(Last(ui).Accepted);
            Assert.Equal(saved.Count, session.Host.Store.LoadAll().Queues.Count);
        }
    }

    [Fact]
    public async Task Limits_are_checked_saved_and_used_by_the_queue()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new QueuesViewModel(session, ui);
            Answer(ui, q => { q.QueueName = "Sounds"; q.MaxRunning = "0"; });
            page.NewQueue.Execute(null);
            Assert.Contains("At once", Last(ui).Error);
            Answer(ui, q => { q.QueueName = "Sounds"; q.MaxRunning = "3"; q.MaxWaiting = "lots"; });
            page.NewQueue.Execute(null);
            Assert.Contains("Most waiting", Last(ui).Error);
            Answer(ui, q => { q.QueueName = "Sounds"; q.MaxRunning = "3"; q.MaxWaiting = "10"; });
            page.NewQueue.Execute(null);
            var saved = session.Host.Store.LoadAll().Queues.Single(q => q.Name == "Sounds");
            Assert.Equal((3, 10), (saved.MaxRunning, saved.MaxWaiting));
            var live = session.Host.Runtime.QueueDefinitions.Single(q => q.Name == "Sounds");
            Assert.Equal((3, 10), (live.RunningLimit, live.WaitingLimit));

            // Editing loads them back; empty goes back to the defaults.
            Answer(ui, q => { Assert.Equal(("3", "10"), (q.MaxRunning, q.MaxWaiting)); q.MaxRunning = ""; q.MaxWaiting = ""; });
            page.Edit(page.Items.Single(q => q.Name == "Sounds"));
            saved = session.Host.Store.LoadAll().Queues.Single(q => q.Name == "Sounds");
            Assert.Equal(((int?)null, (int?)null), (saved.MaxRunning, saved.MaxWaiting));

            // A blocking queue runs one at a time, so At once is off.
            var dialog = new QueueEditorDialog(null, false, null, null, _ => null);
            dialog.Blocking = true;
            Assert.False(dialog.CanSetRunning);
        }
    }
}
