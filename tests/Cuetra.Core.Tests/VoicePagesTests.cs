using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The Voice place: the Queue page, adding a voice, the Output page and the docked player.</summary>
public class VoicePagesTests
{
    [Fact]
    public async Task Add_a_voice_speak_from_the_queue_page_and_the_player_follows()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var engine = new FakeVoices();
        var output = new FakeOutput();
        host.Speech.AddEngine(engine);
        host.Speech.Output = output;
        var ui = new FakeShell();

        var voices = new VoicesPage(host, ui);
        Assert.True(voices.HasNone);
        ui.Answers.Enqueue(d =>
        {
            var e = (VoiceEditorDialog)d;
            Assert.Equal("Microsoft David Desktop", e.EngineVoice!.Name);
            e.Name = "Plank[ton]";
            e.Ok.Execute(null);
            Assert.Contains("[ or ]", e.Error);   // kept open with the reason
            e.Name = "Plankton";
            e.EngineVoice = e.EngineVoices[1];
            e.Pitch = 4;
            e.Ok.Execute(null);
        });
        voices.Add.Execute(null);
        var row = Assert.Single(voices.Rows);
        Assert.Equal("[Plankton]", row.Tag);
        Assert.Equal("Microsoft Zira Desktop", row.EngineName);
        Assert.True(row.IsDefault);
        Assert.Equal(4, host.Voices.Default!.Pitch);
        row.Enabled = false;
        Assert.False(host.Voices.All.Single().Enabled);

        var player = new SpeechPlayer(host, ui, () => { });
        Assert.False(player.Visible);
        var queue = new VoiceQueuePage(host, ui);
        Assert.Equal("Plankton", queue.Voice!.Name);   // the default voice is picked
        queue.Text = "hello chat";
        queue.Speak.Execute(null);
        Assert.Equal("", queue.Text);
        await Until(() => output.Played.Count == 1 && player.Speaking);
        Assert.True(player.Visible);
        Assert.Equal("hello chat", player.Text);
        Assert.Equal("Plankton", player.Who);
        await Until(() => queue.Rows.Count == 1 && queue.Rows[0].StatusText == "Speaking");
        Assert.Equal("typed here", host.Speech.Messages.Single().Origin);

        player.TogglePause.Execute(null);
        Assert.True(output.Last.Paused);
        Assert.True(player.Paused);
        player.TogglePause.Execute(null);
        Assert.False(output.Last.Paused);
        player.PausingAfter = true;
        Assert.True(host.Speech.PausesAfterCurrent);
        player.PausingAfter = false;
        player.StopAll.Execute(null);
        await Until(() => !player.Visible);

        queue.FilterIndex = 2;
        Assert.True(queue.HasNone);
        Assert.Equal("Nothing has failed.", queue.EmptyText);
        queue.CopyCaptions.Execute(null);
        Assert.EndsWith("/voice/captions", ui.Clipboard);
    }

    [Fact]
    public async Task Output_page_picks_devices_and_volume()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Speech.Output = new FakeOutput();
        var page = new VoiceOutputPage(host, new FakeShell());
        Assert.Equal(["Windows default", "Speakers", "Headphones", "VB-Cable"], page.Devices);
        page.OutputDevice = "VB-Cable";
        page.PreviewDevice = "Headphones";
        page.Volume = 62.4;
        page.WriteTextFiles = false;
        var s = host.Voices.Settings;
        Assert.Equal(("VB-Cable", "Headphones", 62, false), (s.OutputDevice, s.PreviewDevice, s.Volume, s.WriteTextFiles));
        page.OutputDevice = "Windows default";
        Assert.Null(host.Voices.Settings.OutputDevice);
        Assert.Equal("62%", page.VolumeText);
    }
}
