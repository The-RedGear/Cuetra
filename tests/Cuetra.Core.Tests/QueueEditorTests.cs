using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class QueueEditorTests
{
    [Fact]
    public async Task Save_validates_names_and_persists_edits()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new QueuesViewModel(session, ui);
            page.QueueName = " ";
            page.SaveQueue.Execute(null);
            Assert.Contains("Enter", page.Message);
            page.QueueName = " Music ";
            page.Blocking = true;
            page.SaveQueue.Execute(null);
            var row = page.Items.Single(q => q.Name == "Music");
            Assert.Equal("Blocking", row.Mode);
            page.QueueName = "MUSIC";
            page.SaveQueue.Execute(null);
            Assert.Contains("already exists", page.Message);
            page.Edit(row);
            Assert.True(page.Blocking);
            page.QueueName = "Songs";
            page.Blocking = false;
            page.SaveQueue.Execute(null);
            var saved = session.Host.Store.LoadAll().Queues;
            Assert.DoesNotContain(saved, q => q.Name == "Music");
            Assert.False(saved.Single(q => q.Name == "Songs").Blocking);
            Assert.Contains(saved, q => q.Name == "default");
        }
    }

    [Fact]
    public async Task Limits_are_checked_saved_and_used_by_the_queue()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new QueuesViewModel(session, ui);
            page.QueueName = "Sounds";
            page.MaxRunning = "0";
            page.SaveQueue.Execute(null);
            Assert.Contains("At once", page.Message);
            page.MaxRunning = "3";
            page.MaxWaiting = "lots";
            page.SaveQueue.Execute(null);
            Assert.Contains("Most waiting", page.Message);
            page.MaxWaiting = "10";
            page.SaveQueue.Execute(null);
            var saved = session.Host.Store.LoadAll().Queues.Single(q => q.Name == "Sounds");
            Assert.Equal((3, 10), (saved.MaxRunning, saved.MaxWaiting));
            Assert.Equal((3, 10), (session.Host.Runtime.QueueDefinitions.Single(q => q.Name == "Sounds").RunningLimit, session.Host.Runtime.QueueDefinitions.Single(q => q.Name == "Sounds").WaitingLimit));

            // Editing loads them back; empty goes back to the defaults.
            page.Edit(page.Items.Single(q => q.Name == "Sounds"));
            Assert.Equal(("3", "10"), (page.MaxRunning, page.MaxWaiting));
            page.MaxRunning = "";
            page.MaxWaiting = "";
            page.SaveQueue.Execute(null);
            saved = session.Host.Store.LoadAll().Queues.Single(q => q.Name == "Sounds");
            Assert.Equal(((int?)null, (int?)null), (saved.MaxRunning, saved.MaxWaiting));

            // A blocking queue runs one at a time, so At once is off.
            page.Blocking = true;
            Assert.False(page.CanSetRunning);
        }
    }
}
