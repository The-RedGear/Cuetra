using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Save in the top bar shows a dot while something is not saved, and closing Cuetra asks first.</summary>
public class UnsavedChangesTests
{
    [Fact]
    public async Task Closing_with_unsaved_edits_asks_to_save_quit_anyway_or_stay()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            Assert.False(shell.HasUnsaved);
            Assert.True(shell.CanQuit());                       // nothing unsaved: closes without asking
            Assert.Empty(ui.Dialogs);

            var raised = 0;
            shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ShellViewModel.HasUnsaved)) raised++; };
            shell.Twitch.Channel = "gearchannel";               // typed, not saved yet
            Assert.True(raised > 0);
            Assert.True(shell.HasUnsaved);
            Assert.Equal(new[] { "Twitch" }, shell.UnsavedPages());

            // Cancel: Cuetra stays open and the edit is kept.
            Assert.False(shell.CanQuit());
            var ask = Assert.IsType<UnsavedChangesDialog>(ui.Dialogs.Last());
            Assert.Equal(("Save and quit", "Quit without saving"), (ask.OkText, ask.OtherText));
            Assert.Contains("Twitch has changes that are not saved", ask.Message);
            Assert.Equal("gearchannel", shell.Twitch.Channel);

            // Quit without saving: closes, nothing written, and Activity says so.
            ui.Answers.Enqueue(dlg => dlg.Other.Execute(null));
            Assert.True(shell.CanQuit());
            Assert.NotEqual("gearchannel", session.Twitch.Settings.Channel);
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("Closed without saving changes on Twitch"));

            // Save and quit: saved, then closes.
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Assert.True(shell.CanQuit());
            Assert.Equal("gearchannel", session.Twitch.Settings.Channel);
            Assert.False(shell.HasUnsaved);

            // The Save button saves too, and the dot goes away.
            shell.Twitch.ClientId = "abc123";
            Assert.True(shell.HasUnsaved);
            shell.Save.Execute(null);
            Assert.False(shell.HasUnsaved);
        }
    }
}
