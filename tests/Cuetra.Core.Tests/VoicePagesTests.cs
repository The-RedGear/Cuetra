using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The Voice place: the Queue page, adding a voice, the Output page and the player at the bottom of the window.</summary>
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
        player.OnVoicePage = true;   // the Voice pages always show it, like Yaploq
        Assert.True(player.Visible);
        Assert.Equal(("Nothing playing", "Queue empty"), (player.Who, player.Text));
        player.OnVoicePage = false;

        var speak = new VoiceSpeakPage(host, ui);
        var queue = new VoiceQueuePage(host, ui);
        Assert.Equal("Plankton", speak.Voice!.Name);   // the default voice is picked
        speak.Text = "hello chat";
        Assert.Equal("10 characters", speak.CountText);
        speak.ShowOptions = true;
        speak.Filters.PickGroups.SelectMany(g => g.Items).Single(i => i.Name == "Echo").Pick.Execute(null);
        speak.Volume = 50;
        Assert.Equal("Echo, 50% volume", speak.OptionsText);
        speak.Speak.Execute(null);
        Assert.Equal("", speak.Text);
        await Until(() => output.Played.Count == 1 && player.Speaking && player.Text == "hello chat");   // the player sets its text last
        Assert.True(player.Visible);
        Assert.Equal("hello chat", player.Text);
        Assert.Equal("Plankton", player.Who);
        // Lists are read through ui.Read: a refresh posted from the speech queue clears and refills them on
        // another thread, and a bare read can see the list empty in between.
        await Until(() => ui.Read(() => speak.UpNext.Count == 1 && speak.UpNext[0].StatusText == "Speaking"));
        Assert.Equal("Speaking", ui.Read(() => Assert.Single(speak.UpNext).StatusText));
        // Filters and volume reach this message only, on top of the voice's own.
        Assert.Equal("echo", Assert.Single(host.Speech.Messages.Single().Filters!).Type);
        Assert.Equal(0, engine.Made.Single().Voice.Speed);
        await Until(() => ui.Read(() => queue.Rows.Count == 1 && queue.Rows[0].StatusText == "Speaking"));
        Assert.Equal("typed here", host.Speech.Messages.Single().Origin);
        var speaking = ui.Read(() => queue.Rows.Single());
        Assert.Equal("Plankton", speaking.VoiceName);
        Assert.Equal("typed here", speaking.Viewer);

        // Two more wait; the toolbar moves the last one up, then removes it.
        speak.Text = "second";
        speak.Speak.Execute(null);
        speak.Text = "third";
        speak.Speak.Execute(null);
        await Until(() => ui.Read(() => queue.Rows.Count == 3));
        queue.Selected = ui.Read(() => queue.Rows.First(r => r.Text == "third"));
        Assert.True(queue.MoveUp.CanExecute(null));
        queue.MoveUp.Execute(null);
        Assert.Equal(new[] { "third", "second" }, host.Speech.Messages.Where(m => m.IsOpen && m != host.Speech.Current).Reverse().Select(m => m.Text));
        queue.Selected = ui.Read(() => queue.Rows.First(r => r.Text == "third"));
        queue.Remove.Execute(null);
        Assert.Equal(SpeechStatus.Cleared, host.Speech.Messages.First(m => m.Text == "third").Status);
        Assert.Equal("1 waiting", player.WaitingText);

        // The pop-out opens the same player in its own window.
        player.PopOut.Execute(null);
        Assert.Equal("Cuetra Voice", ui.Windows.Single());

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

        // The Voice player button shows the player on every page, even with nothing to play, and hides it again.
        Assert.False(player.Visible);
        Assert.Equal("Show the voice player", player.ShowTip);
        player.ToggleShown.Execute(null);
        Assert.True(player.Visible);
        Assert.Equal("Hide the voice player", player.ShowTip);
        player.Hide.Execute(null);
        Assert.False(player.Visible);
        player.OnVoicePage = true;
        Assert.False(player.Visible);     // hidden stays hidden, on the Voice pages too
        player.OnVoicePage = false;

        // Hidden while quiet, the next speech brings it back. Hidden while speaking, the button says something is being said.
        speak.Text = "fourth";
        speak.Speak.Execute(null);
        await Until(() => player.Speaking && player.Visible);
        player.Hide.Execute(null);
        Assert.False(player.Visible);
        Assert.True(player.SpeakingUnseen);
        player.ToggleShown.Execute(null);
        Assert.True(player.Visible);
        Assert.False(player.SpeakingUnseen);
        player.StopAll.Execute(null);
        await Until(() => !player.Active);
        Assert.True(player.Visible);      // shown with the button, it stays after the speech ends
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

        // Sound effects: with the voices until another device is picked, and the Windows default is its own pick.
        Assert.Equal(["Same as voices", "Windows default", "Speakers", "Headphones", "VB-Cable"], page.SoundDevices);
        Assert.Equal("Same as voices", page.SoundDevice);
        page.SoundDevice = "Speakers";
        Assert.Equal("Speakers", host.Voices.Settings.SoundDevice);
        page.SoundDevice = "Windows default";
        Assert.Equal(VoiceSettings.WindowsDefault, host.Voices.Settings.SoundDevice);
        Assert.Equal("Windows default", page.SoundDevice);
        page.SoundDevice = "Same as voices";
        Assert.Null(host.Voices.Settings.SoundDevice);
    }
    [Fact]
    public async Task Set_up_a_service_on_its_page_then_pick_its_voice_in_the_editor()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var fake = new FakeServices { Answer = (_, _) => FakeServices.Json("""{"voices":[{"voice_id":"rachel","name":"Rachel"}]}""") };
        host.VoiceServices.Redirect(new HttpClient(fake));
        host.Speech.AddEngine(new FakeVoices());
        var ui = new FakeShell();

        var page = new VoiceServicesPage(host, ui) { AddVoice = () => { } };
        var row = page.Rows.Single(r => r.Title == "ElevenLabs");
        Assert.Equal("Not set up", row.Status);
        Assert.Equal(new ServiceBrand("elevenlabs", "#111111", ""), row.Brand);
        page.Pick.Execute(row);
        var setup = page.Setup!;
        Assert.Equal("ElevenLabs", setup.Title);
        Assert.True(row.Selected);
        await setup.Save.ExecuteAsync(null);
        Assert.Equal("Add your API key.", setup.Error);
        setup.GetKey.Execute(null);
        Assert.Contains("elevenlabs.io", ui.Opened.Single());
        setup.Fields.Single().Secret = "el-key";
        await setup.Save.ExecuteAsync(null);
        await Until(() => page.Message?.Contains("1 voice") == true);
        Assert.Equal(NoticeKind.Ok, page.Note.Kind);   // success is green
        Assert.Equal("Add a voice", page.Note.ActionText);
        Assert.Equal("1 voice", page.Rows.First().Status);   // set up services come first
        Assert.True(page.Rows.First().IsReady);
        Assert.Equal("ElevenLabs", page.Setup!.Title);   // stays on the one just set up

        var voices = new VoicesPage(host, ui);
        ui.Answers.Enqueue(d =>
        {
            var e = (VoiceEditorDialog)d;
            Assert.Equal(new[] { "Windows", "ElevenLabs" }, e.Engines.Select(x => x.Title));
            e.Engine = e.Engines[1];
            Assert.False(e.HasPitch);
            Assert.Equal("Rachel", e.EngineVoice!.Name);
            e.Name = "Rachel";
            e.Ok.Execute(null);
        });
        voices.Add.Execute(null);
        var saved = host.Voices.All.Single();
        Assert.Equal(("elevenlabs", "rachel"), (saved.Engine, saved.EngineVoice));
        Assert.Equal(("Rachel", "ElevenLabs"), (voices.Rows.Single().EngineName, voices.Rows.Single().Service));
        Assert.Equal("ElevenLabs \u00b7 Rachel", voices.Rows.Single().ServiceLine);
        Assert.Equal("-", voices.Rows.Single().PitchText);   // ElevenLabs has no pitch
        Assert.Equal(new[] { "All services", "ElevenLabs" }, voices.Services);
        voices.Search = "zzz";
        Assert.True(voices.NoMatches);
        voices.Search = "rach";
        Assert.Single(voices.Rows);
        voices.ServiceFilter = "ElevenLabs";
        Assert.Single(voices.Rows);
    }

    [Fact]
    public async Task A_long_voice_list_gets_a_search_box_in_its_picker()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var list = string.Join(",", new[] { "Rachel", "Adam", "Bella", "Callum", "Daniel", "Emily", "Freya", "George", "Harry", "Josh" }
            .Select(n => $$"""{"voice_id":"{{n.ToLowerInvariant()}}","name":"{{n}}"}"""));
        var fake = new FakeServices { Answer = (_, _) => FakeServices.Json($$"""{"voices":[{{list}}]}""") };
        host.VoiceServices.Redirect(new HttpClient(fake));
        host.Speech.AddEngine(new FakeVoices());
        host.VoiceServices.Save("elevenlabs", new Dictionary<string, string?> { ["key"] = "el-key" });
        Assert.Equal(10, await host.VoiceServices.RefreshAsync("elevenlabs"));

        var e = new VoiceEditorDialog(host, null, new FakeShell());
        e.Engine = e.Engines.Single(x => x.Title == "ElevenLabs");
        Assert.True(e.ManyVoices);
        Assert.Equal("Adam", e.EngineVoice!.Name);   // sorted by name
        e.Engine = e.Engines.Single(x => x.Title == "Windows");
        Assert.False(e.ManyVoices);   // a short list needs no search
    }

    [Fact]
    public async Task A_voice_service_shows_on_Connections_once_it_is_set_up_and_the_player_shows_on_Voice_pages()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            Assert.DoesNotContain(shell.Connections.Items, i => i.Title == "VoiceStudio");
            session.Host.VoiceServices.Save("voicestudio", new Dictionary<string, string?> { ["url"] = "http://127.0.0.1:3900" });
            await Until(() => shell.Connections.Items.Any(i => i.Title == "VoiceStudio"));
            Assert.Equal("Services", shell.Connections.Items.Single(i => i.Title == "VoiceStudio").Group);
            Assert.Contains("VoiceStudio", shell.Overview.Card("Voice services").Status.Detail);

            var voice = shell.Nav.Single(n => n.Title == "Voice");
            Assert.Equal(new[] { "Speak", "Queue", "Voices", "Viewer voices", "Sounds", "Audio filters", "Pronunciation", "Output" }, voice.Children.Select(c => c.Title));
            shell.Go(voice.Children[0]);
            Assert.True(shell.Player.Visible);
            shell.Go(shell.Find("Voice services"));   // Test on a service speaks, so its buttons are there too
            Assert.True(shell.Player.Visible);
            shell.Go(shell.Nav.Single(n => n.Title == "Recipes"));
            Assert.False(shell.Player.Visible);
            Assert.Same(shell.Player, shell.Chat.Player);
        }
    }
}
