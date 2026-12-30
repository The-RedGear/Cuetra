using System.IO.Compression;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Moderation;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Viewers picking their voice in chat from the ones you allow, from the command to what is said, with fake voices.</summary>
public class ViewerPickTests
{
    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly FakeConnection Chat = new();
        public readonly VoiceAlias Plankton, Squidward;

        public Setup()
        {
            Host = new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.Output = Output;
            Host.Chat.Register(Chat);
            foreach (var file in GroupFiles.RecipeFiles(Temp.Paths.Recipes).ToList()) File.Delete(file);
            Host.ReloadRecipes();
            Plankton = Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
            Squidward = Host.Voices.Save(new VoiceAlias { Name = "Squidward", EngineVoice = "david" });
        }

        /// <summary>A mod types in chat, so the command's cooldown does not hold it back. Returns the reply.</summary>
        public async Task<string> Say(string login, string text)
        {
            int before;
            lock (Chat.Sent) before = Chat.Sent.Count;
            await Host.Bus.PublishAsync(Make.ChatEvent(login, text, [Roles.Moderator]));
            await Until(() => { lock (Chat.Sent) return Chat.Sent.Count > before; }, "a reply to " + text);
            lock (Chat.Sent) return Chat.Sent[before].Text;
        }

        public async Task<SpeechMessage> Speak(SpeechAsk ask)
        {
            var m = Host.Speech.Speak(ask);
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(10));
            return m;
        }

        public string Log => string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message));

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(10);
        }
    }

    // ---- Viewers pick their voice

    [Fact]
    public async Task Chat_can_only_pick_the_voices_you_allow_and_only_hears_about_those()
    {
        await using var s = new Setup();
        Assert.True(StarterRecipes.Add(s.Host, "voice-pick"));
        s.Host.Voices.SetViewersCanPick([s.Squidward.Id], false);

        Assert.Equal("Pick a voice with !voice and a name: Plankton", await s.Say("mia", "!voice list"));
        Assert.Equal("Squidward is not one viewers can pick. Your voices: Plankton.", await s.Say("mia", "!voice squidward"));
        Assert.Null(s.Host.Voices.ViewerVoiceFor("mia"));
        for (var i = 0; i < 8; i++) Assert.Equal("You now talk as Plankton.", await s.Say("mia", "!voice random"));
        Assert.True(Assert.Single(s.Host.Voices.ViewerVoices).Picked);

        s.Host.Voices.SetViewersCanPick([s.Plankton.Id], false);
        Assert.Equal("There are no voices to pick yet.", await s.Say("mia", "!voice"));
        Assert.Equal("There are no voices to pick yet.", await s.Say("mia", "!voice random"));
    }

    [Fact]
    public async Task A_pick_waits_while_its_voice_is_not_allowed_and_one_you_gave_does_not()
    {
        await using var s = new Setup();
        s.Host.Speech.SetViewerVoice("mia", "Squidward", "chat", picked: true);
        s.Host.Speech.SetViewerVoice("kai", "Squidward", "you");
        s.Host.Voices.SetViewersCanPick([s.Squidward.Id], false);

        var mia = await s.Speak(new SpeechAsk("hello", Who: "Mia", Login: "mia"));
        var kai = await s.Speak(new SpeechAsk("hello", Who: "Kai", Login: "kai"));
        Assert.Equal(("Plankton", "the default voice"), (mia.Parts[0].Voice.Name, mia.Parts[0].Why));
        Assert.Equal("Squidward", kai.Parts[0].Voice.Name);

        // The pick is remembered, also after a restart.
        var again = new VoiceStore(Path.Combine(s.Temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        Assert.Null(again.ViewerVoiceFor("mia"));
        again.SetViewersCanPick([s.Squidward.Id], true);
        Assert.Equal("Squidward", again.ViewerVoiceFor("mia")!.Name);
    }

    [Fact]
    public async Task A_viewer_voice_that_is_missing_is_read_in_the_default_voice_and_Activity_says_so()
    {
        await using var s = new Setup();
        s.Host.Voices.Save(new VoiceAlias { Name = "Gone", Engine = "gone-service", EngineVoice = "x" });
        s.Host.Speech.SetViewerVoice("mia", "Gone", "test");
        var m = await s.Speak(new SpeechAsk("hello there", Who: "Mia", Login: "mia"));
        Assert.Equal(SpeechStatus.Done, m.Status);
        Assert.Equal("Plankton", m.Parts[0].Voice.Name);
        Assert.Equal(["hello there"], s.Output.Texts);
        Assert.Contains("Gone could not be used for Mia, so Plankton reads it instead", s.Log);

        // A voice you picked yourself in a recipe still fails loudly.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => s.Speak(new SpeechAsk("an alert", Voice: "Gone")));
        Assert.Contains("Pick another voice on Voice > Voices", ex.Message);

        // A voice that was deleted lets go of its viewers.
        s.Host.Voices.Delete(s.Host.Voices.Find("Gone")!.Id);
        Assert.Equal("the default voice", (await s.Speak(new SpeechAsk("again", Who: "Mia", Login: "mia"))).Parts[0].Why);
    }

    [Fact]
    public async Task Viewers_page_picks_what_is_allowed_shows_who_chose_and_adds_the_command()
    {
        await using var s = new Setup();
        var ui = new FakeShell();
        var page = new VoiceViewersPage(s.Host, ui);
        Assert.Equal("All 2 voices", page.PickCountText);
        // The list under Picking in chat goes by category: no category first. The switches are the same rows.
        var squid = s.Host.Voices.Find("Squidward")!;
        squid.Group = "Bikini Bottom";
        s.Host.Voices.Save(squid);
        page = new VoiceViewersPage(s.Host, ui);
        Assert.False(page.ShowPicks);
        page.TogglePicks.Execute(null);
        Assert.True(page.ShowPicks);
        Assert.Equal(new[] { (null, "Plankton"), ("Bikini Bottom", "Squidward") }, page.PickGroups.Select(g => (g.Title, string.Join(",", g.Rows.Select(r => r.Name)))));
        Assert.Same(page.PickRows.Single(r => r.Name == "Squidward"), page.PickGroups[1].Rows[0]);
        Assert.True(page.NeedsCommand);
        page.AddCommand.Execute(null);
        Assert.False(page.NeedsCommand);
        Assert.Equal("Viewers type !voice and a name in chat.", page.CommandText);

        s.Host.Speech.SetViewerVoice("mia", "Squidward", "chat", picked: true);
        s.Host.Speech.SetViewerVoice("kai", "Squidward", "you");
        page.PickRows.Single(r => r.Name == "Squidward").Allowed = false;
        Assert.Equal(["Plankton"], s.Host.Voices.ForViewers.Select(v => v.Name).ToArray());
        Assert.Equal("1 of 2 voices", page.PickCountText);
        var mia = page.Rows.Single(r => r.Viewer == "mia");
        var kai = page.Rows.Single(r => r.Viewer == "kai");
        Assert.Equal(("Them, in chat", "not used: viewers cannot pick it"), (mia.FromText, mia.Unused));
        Assert.Equal(("You", null), (kai.FromText, kai.Unused));

        page.Selected = mia;
        page.Remove.Execute(null);
        Assert.Equal(["kai"], s.Host.Voices.ViewerVoices.Select(v => v.Viewer).ToArray());
        page.AllowNone.Execute(null);
        Assert.Empty(s.Host.Voices.ForViewers);
        page.AllowAll.Execute(null);
        Assert.Equal(2, s.Host.Voices.ForViewers.Count);

        // Editing a voice keeps whether viewers can pick it.
        page.PickRows[0].Allowed = false;
        var edited = s.Host.Voices.Find("Plankton")!;
        edited.Speed = 3;
        s.Host.Voices.Save(edited);
        Assert.False(s.Host.Voices.Find("Plankton")!.ViewersCanPick);
    }

    // ---- The file

    [Fact]
    public void Voice_settings_from_before_load_unchanged()
    {
        using var temp = new TempUserData();
        var folder = Path.Combine(temp.Paths.Root, "Voice");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, VoiceStore.FileName);
        const string before = """
            {
              "Settings": { "DefaultVoiceId": "a", "Volume": 70 },
              "Voices": [
                { "Id": "a", "Name": "Plankton", "EngineVoice": "zira", "Speed": 4, "Enabled": true },
                { "Id": "b", "Name": "Squidward", "EngineVoice": "david", "Pitch": -2, "Enabled": false }
              ],
              "Viewers": [ { "Viewer": "mia", "VoiceId": "b", "Set": "2026-12-01T10:00:00+00:00" } ],
              "RoleVoices": { "vip": "a" },
              "Pronunciations": []
            }
            """;
        File.WriteAllText(file, before);
        var log = new Activity.ActivityLog();
        var store = new VoiceStore(folder, log);
        Assert.Empty(log.Snapshot());
        Assert.Equal(before, File.ReadAllText(file));
        Assert.Equal([("Plankton", 4, 0, true), ("Squidward", 0, -2, false)], store.All.Select(v => (v.Name, v.Speed, v.Pitch, v.Enabled)).ToArray());
        Assert.Equal("a", store.Default!.Id);
        Assert.Equal("Squidward", store.ViewerVoiceFor("mia")!.Name);   // still theirs, though the voice is off
        Assert.Null(store.ViewerVoices.Single().Picked);
        Assert.Equal("a", store.RoleVoices["vip"]);
    }

    [Fact]
    public async Task A_backup_has_the_picks_the_allowed_voices_and_the_word_rules()
    {
        await using var s = new Setup();
        s.Host.Speech.SetViewerVoice("mia", "Plankton", "chat", picked: true);
        s.Host.Voices.SetViewersCanPick([s.Squidward.Id], false);
        s.Host.Spam.Save(new SpamFilterSettings { Rules = [new SpamRule { Name = "Words", Kind = SpamKind.SwearWords, Words = ["darn"], Use = SpamUse.Voice, VoiceAction = SpamVoiceAction.Replace, Replacement = "oops", CloserMatch = true }] });
        var zip = Backups.Create(s.Temp.Paths, "manual-save", automatic: false);

        using var other = new TempUserData();
        ZipFile.ExtractToDirectory(zip, other.Paths.Root);
        var back = new VoiceStore(Path.Combine(other.Paths.Root, "UserData", "Voice"), new Activity.ActivityLog());
        var mia = Assert.Single(back.ViewerVoices);
        Assert.Equal(("mia", s.Plankton.Id, true), (mia.Viewer, mia.VoiceId, mia.Picked));
        Assert.Equal(["Plankton"], back.ForViewers.Select(v => v.Name).ToArray());
        var rules = Storage.AtomicFile.ReadJson<SpamFilterSettings>(Path.Combine(other.Paths.Root, "UserData", "Services", "spam-filter.json"))!;
        var rule = Assert.Single(rules.Rules);
        Assert.Equal((SpamVoiceAction.Replace, "oops", true), (rule.VoiceAction, rule.Replacement, rule.CloserMatch));
        Assert.Equal(["darn"], rule.Words);
    }
}
