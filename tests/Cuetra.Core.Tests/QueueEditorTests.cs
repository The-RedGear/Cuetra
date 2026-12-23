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
}
