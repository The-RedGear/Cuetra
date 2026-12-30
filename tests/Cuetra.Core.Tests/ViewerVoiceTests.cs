using System.Collections.Concurrent;
using System.Text;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Moderation;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Viewer voices, role voices, voices for a while, Read chat message, and [sound] effects with censor sounds.</summary>
public class ViewerVoiceTests
{
    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(10);
        }
    }

    sealed class Setup : IAsyncDisposable
    {
        public readonly TempUserData Temp = new();
        public readonly ManualTime Time = new();
        public readonly ShowHost Host;
        public readonly FakeVoices Engine = new();
        public readonly FakeOutput Output = new() { AutoFinish = true };
        public readonly ConcurrentQueue<ShowEvent> Events = new();
        readonly IDisposable _sub;

        public Setup(bool withTime = false)
        {
            Host = withTime ? new ShowHost(Temp.Paths, writeLogFiles: false, time: Time) : new ShowHost(Temp.Paths, writeLogFiles: false);
            Host.Speech.AddEngine(Engine);
            Host.Speech.Output = Output;
            _sub = Host.Bus.Subscribe("test", (ev, _) => { if (ev.Source == "cuetra" && ev.Type.StartsWith("voice.")) Events.Enqueue(ev); return Task.CompletedTask; });
            Plankton = Host.Voices.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
            Squidward = Host.Voices.Save(new VoiceAlias { Name = "Squidward", EngineVoice = "david" });
        }

        public VoiceAlias Plankton { get; }
        public VoiceAlias Squidward { get; }

        /// <summary>Runs the steps, then logs the variables these tests look at as VARS name=value.</summary>
        public async Task<(bool Ok, string Log, string Vars)> Run(Dictionary<string, object?> vars, params Step[] steps)
        {
            var tag = Guid.NewGuid().ToString("N")[..6];
            var all = steps.Append(new Step { Kind = "log", Args = { ["message"] = $"VARS{tag} voice=%viewerVoice%|before=%viewerVoiceBefore%|has=%viewerHasVoice%|skipped=%speechSkipped%" } }).ToList();
            Host.Runtime.Load([new Recipe { Id = "v", Name = "Voice", Steps = all }]);
            var result = await Host.Runtime.RunAsync("v", vars, simulated: false);
            var messages = Host.Activity.Snapshot().Select(e => e.Message).ToList();
            return (result.Success, string.Join("\n", messages), messages.LastOrDefault(m => m.StartsWith("VARS" + tag)) ?? "");
        }

        public async ValueTask DisposeAsync()
        {
            _sub.Dispose();
            await Host.DisposeAsync();
            Temp.Dispose();
        }
    }

    static Dictionary<string, object?> Chat(string login, string text, bool mod = false, bool sub = false) => new()
    {
        ["user"] = login.ToUpperInvariant()[..1] + login[1..], ["userName"] = login, ["message"] = text, ["platform"] = "twitch",
        ["isMod"] = mod, ["isSub"] = sub, ["isVip"] = false, ["isBroadcaster"] = false,
    };

    static Step S(string kind, params (string K, string V)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    static Step ReadChat(params (string K, string V)[] args) => S("tts.read-chat", args.Append(("wait", "true")).ToArray());

    [Fact]
    public async Task Read_chat_message_uses_the_viewer_voice_then_the_role_voice_then_the_default()
    {
        await using var s = new Setup();
        s.Host.Speech.SetViewerVoice("mia", "Plankton", "test");
        s.Host.Voices.SetRoleVoice(Roles.Moderator, s.Squidward.Id);

        var (ok, log, _) = await s.Run(Chat("mia", "hello there"), ReadChat());
        Assert.True(ok, log);
        (ok, log, _) = await s.Run(Chat("kai", "i moderate", mod: true), ReadChat());
        Assert.True(ok, log);
        (ok, log, _) = await s.Run(Chat("zed", "just me"), ReadChat());
        Assert.True(ok, log);

        var said = s.Host.Speech.Messages.Reverse().ToList();
        Assert.Equal(["Plankton", "Squidward", "Plankton"], said.Select(m => m.Parts[0].Voice.Name).ToArray());   // zed gets the default (the first saved)
        Assert.Equal("their viewer voice", said[0].Parts[0].Why);
        Assert.Equal("the voice for their role", said[1].Parts[0].Why);
        Assert.Equal("the default voice", said[2].Parts[0].Why);
        Assert.All(said, m => Assert.Equal(SpeechFrom.Chat, m.From));
    }

    [Fact]
    public async Task Read_chat_message_skips_commands_can_say_the_name_and_cuts_long_messages()
    {
        await using var s = new Setup();
        var (ok, log, vars) = await s.Run(Chat("mia", "!lurk"), ReadChat());
        Assert.True(ok, log);
        Assert.Contains("skipped=True", vars, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(s.Host.Speech.Messages);

        (ok, log, _) = await s.Run(Chat("mia", "this is a fairly long message from chat"), ReadChat(("nameFirst", "true"), ("maxLength", "20")));
        Assert.True(ok, log);
        Assert.Equal("Mia says this is a fairly", s.Host.Speech.Messages[0].Text);   // cut at a whole word
    }

    [Fact]
    public async Task Speak_text_keeps_your_voice_unless_read_as_viewer_names_someone()
    {
        await using var s = new Setup();
        s.Host.Voices.SetDefault(s.Squidward.Id);
        s.Host.Speech.SetViewerVoice("mia", "Plankton", "test");
        var (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.speak", ("text", "Mia just followed!"), ("wait", "true")));
        Assert.True(ok, log);
        Assert.Equal("Squidward", s.Host.Speech.Messages[0].Parts[0].Voice.Name);   // an alert stays in your voice
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.speak", ("text", "hi"), ("who", "@Mia"), ("wait", "true")));
        Assert.True(ok, log);
        Assert.Equal("Plankton", s.Host.Speech.Messages[0].Parts[0].Voice.Name);
    }

    [Fact]
    public async Task Viewer_voice_step_sets_gets_clears_and_fires_its_trigger()
    {
        await using var s = new Setup();
        var (ok, log, vars) = await s.Run(Chat("mia", "!voice plankton"), S("tts.viewer-voice", ("action", "set"), ("voice", "[plankton]")));
        Assert.True(ok, log);
        Assert.Contains("voice=Plankton|before=|", vars);
        Assert.Equal("Plankton", s.Host.Voices.ViewerVoiceFor("Mia")!.Name);
        await Until(() => s.Events.Any(e => e.Type == SpeechQueue.ViewerChangedType), "viewer voice changed");
        var changed = s.Events.Single(e => e.Type == SpeechQueue.ViewerChangedType);
        Assert.Equal("mia", changed.Data["viewerVoiceUser"]);
        Assert.Equal("recipe Voice", changed.Data["viewerVoiceBy"]);

        (ok, log, vars) = await s.Run(Chat("mia", ""), S("tts.viewer-voice", ("action", "get")));
        Assert.Contains("has=True", vars, StringComparison.OrdinalIgnoreCase);
        (ok, log, vars) = await s.Run(Chat("mia", ""), S("tts.viewer-voice", ("action", "set"), ("voice", "random")));
        Assert.True(ok, log);
        Assert.Matches("voice=(Plankton|Squidward)\\|", vars);
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.viewer-voice", ("action", "set"), ("voice", "Gary")));
        Assert.False(ok);
        Assert.Contains("There is no voice called Gary. Your voices: Plankton, Squidward.", log);
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.viewer-voice", ("action", "clear")));
        Assert.True(ok, log);
        Assert.Null(s.Host.Voices.ViewerVoiceFor("mia"));
    }

    [Fact]
    public void Deleting_a_voice_frees_the_viewers_and_roles_that_used_it_and_survives_a_restart()
    {
        using var temp = new TempUserData();
        var store = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        var a = store.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        var b = store.Save(new VoiceAlias { Name = "Squidward", EngineVoice = "david" });
        store.SetViewerVoice("mia", a.Id, DateTimeOffset.UtcNow);
        store.SetViewerVoice("kai", b.Id, DateTimeOffset.UtcNow);
        store.SetRoleVoice(Roles.Vip, a.Id);
        var again = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        Assert.Equal(2, again.ViewerVoices.Count);
        Assert.Equal(a.Id, again.RoleVoices[Roles.Vip]);
        again.Delete(a.Id);
        Assert.Equal(["kai"], again.ViewerVoices.Select(v => v.Viewer).ToArray());
        Assert.Empty(again.RoleVoices);
        Assert.Throws<InvalidOperationException>(() => again.SetRoleVoice("lurker", b.Id));
    }

    [Fact]
    public async Task Voice_for_a_while_changes_everyone_or_one_viewer_then_ends_by_itself()
    {
        await using var s = new Setup(withTime: true);
        var (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.voice-for", ("action", "start"), ("voice", "Squidward"), ("for", "2m")));
        Assert.True(ok, log);
        (ok, log, _) = await s.Run(Chat("mia", "hi all"), ReadChat());
        Assert.True(ok, log);
        Assert.Equal("Squidward", s.Host.Speech.Messages[0].Parts[0].Voice.Name);
        Assert.Equal("the voice everyone uses for a while", s.Host.Speech.Messages[0].Parts[0].Why);
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.speak", ("text", "an alert"), ("voice", "Plankton"), ("wait", "true")));
        Assert.Equal("Plankton", s.Host.Speech.Messages[0].Parts[0].Voice.Name);   // a picked voice still wins

        // One viewer beats everyone.
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.voice-for", ("action", "start"), ("who", "%userName%"), ("voice", "Windows \u00b7 Microsoft David Desktop"), ("for", "30s")));
        Assert.True(ok, log);
        (ok, log, _) = await s.Run(Chat("mia", "me again"), ReadChat());
        Assert.Equal("Microsoft David Desktop", s.Host.Speech.Messages[0].Parts[0].Voice.Name);
        Assert.Equal(2, s.Host.Speech.Swaps.Count);

        s.Time.Advance(TimeSpan.FromSeconds(31));
        Assert.Single(s.Host.Speech.Swaps);   // mia's ran out
        await Until(() => s.Events.Count(e => e.Type == SpeechQueue.SwapEndedType) == 1, "mia's swap ended");
        Assert.Equal("mia", s.Events.Single(e => e.Type == SpeechQueue.SwapEndedType).Data["swapViewer"]);
        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.voice-for", ("action", "end")));
        Assert.Empty(s.Host.Speech.Swaps);
        Assert.Equal(2, s.Events.Count(e => e.Type == SpeechQueue.SwapStartedType));

        (ok, log, _) = await s.Run(Chat("mia", ""), S("tts.voice-for", ("action", "start"), ("voice", "Plankton"), ("for", "forever")));
        Assert.False(ok);
        Assert.Contains("For how long should be like 30s, 5m or 1h", log);
    }

    static string Wav(string folder, string name, string pcmText)
    {
        var pcm = Encoding.ASCII.GetBytes(pcmText);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, new SpeechAudio(pcm, 22050, 1, 16).ToWav());
        return path;
    }

    [Fact]
    public async Task A_sound_tag_plays_the_sound_between_the_words_and_the_voice_carries_on()
    {
        await using var s = new Setup();
        var boom = Wav(s.Temp.Paths.Root, "boom.wav", "BOOMBOOM");
        s.Host.Voices.SaveSound(new VoiceSound { Name = "boom", Files = [boom] });
        var m = s.Host.Speech.Speak(new SpeechAsk("[Plankton] nice shot [boom] wow"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["nice shot", "BOOMBOOM", "wow"], s.Output.Texts);
        Assert.Equal(["Plankton", "Plankton", "Plankton"], m.Parts.Select(p => p.Voice.Name).ToArray());
        Assert.Equal("boom", m.Parts[1].Sound!.Name);
        Assert.Equal(["nice shot", "wow"], s.Engine.Made.Select(x => x.Text).ToArray());   // the sound was not read out

        // A sound whose file is gone warns and the message still plays.
        File.Delete(boom);
        var again = s.Host.Speech.Speak(new SpeechAsk("then [boom] quiet"));
        await again.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SpeechStatus.Done, again.Status);
        Assert.Contains(s.Host.Activity.Snapshot(), e => e.Message.Contains("The sound boom could not find its file (boom.wav)"));
        // An unknown tag stays as text.
        var odd = s.Host.Speech.Speak(new SpeechAsk("a [bang] here"));
        await odd.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("a [bang] here", s.Engine.Made.Select(x => x.Text));
    }

    [Fact]
    public void Sound_and_voice_names_never_clash_and_files_must_be_sounds()
    {
        using var temp = new TempUserData();
        var store = new VoiceStore(Path.Combine(temp.Paths.Root, "Voice"), new Activity.ActivityLog());
        store.Save(new VoiceAlias { Name = "Plankton", EngineVoice = "zira" });
        var ex = Assert.Throws<InvalidOperationException>(() => store.SaveSound(new VoiceSound { Name = "plankton", Files = ["a.wav"] }));
        Assert.Contains("There is a voice called Plankton", ex.Message);
        store.SaveSound(new VoiceSound { Name = "boom", Files = ["a.wav"] });
        ex = Assert.Throws<InvalidOperationException>(() => store.Save(new VoiceAlias { Name = "Boom", EngineVoice = "zira" }));
        Assert.Contains("There is a sound called boom", ex.Message);
        ex = Assert.Throws<InvalidOperationException>(() => store.SaveSound(new VoiceSound { Name = "doc", Files = ["notes.txt"] }));
        Assert.Contains("notes.txt is not a sound Cuetra can play", ex.Message);
    }

    [Fact]
    public async Task A_bleep_rule_can_play_one_of_your_sounds_instead_of_the_tone()
    {
        await using var s = new Setup();
        s.Host.Voices.SaveSound(new VoiceSound { Name = "quack", Files = [Wav(s.Temp.Paths.Root, "quack.wav", "QUACKQUACK")] });
        s.Host.Spam.Save(new SpamFilterSettings
        {
            Enabled = true,
            Rules = [new SpamRule { Name = "Words", Kind = SpamKind.Phrases, Words = ["darn"], Use = SpamUse.Voice, VoiceAction = SpamVoiceAction.Bleep, BleepSound = "quack" }],
        });
        var m = s.Host.Speech.Speak(new SpeechAsk("oh darn it"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["oh", "QUACKQUACK", "it"], s.Output.Texts);
    }

    [Fact]
    public async Task Speak_page_chips_add_tags_and_the_new_pages_save_viewers_and_sounds()
    {
        await using var s = new Setup();
        var ui = new FakeShell();
        var wav = Wav(s.Temp.Paths.Root, "boom.wav", "BOOMBOOM");

        var sounds = new VoiceSoundsPage(s.Host, ui);
        Assert.True(sounds.HasNone);
        ui.NextOpenPath = wav;
        ui.Answers.Enqueue(d =>
        {
            var e = (SoundEditorDialog)d;
            e.Ok.Execute(null);
            Assert.Equal("Add a sound file to play.", e.Error);
            e.AddFile.Execute(null);
            Assert.Equal("boom", e.Name);   // named after the file
            e.Volume = 60;
            e.Ok.Execute(null);
        });
        sounds.Add.Execute(null);
        var row = Assert.Single(sounds.Rows);
        Assert.Equal("[boom]", row.Tag);
        Assert.Equal("boom.wav", row.FilesText);
        Assert.Equal(60, s.Host.Voices.Sounds.Single().Volume);

        var speak = new VoiceSpeakPage(s.Host, ui);
        Assert.Equal(["[Plankton]", "[Squidward]"], speak.VoiceTags.Select(t => t.Tag).OrderBy(t => t).ToArray());
        Assert.Equal(["[boom]"], speak.SoundTags.Select(t => t.Tag).ToArray());
        speak.Text = "hi";
        speak.PickedTag = speak.SoundTags[0];
        Assert.Equal("hi [boom] ", speak.Text);

        // A filter tag still on at the end says how to stop it; closed, the hint goes.
        speak.PickedTag = speak.FilterTags.First(t => t.Tag == "[echo]");
        Assert.Equal("hi [boom] [echo] ", speak.Text);
        Assert.Equal("Echo is on to the end. Write [/echo] where it should stop.", speak.FilterHint);
        speak.Text += "loud [/echo] quiet";
        Assert.False(speak.HasFilterHint);

        var viewers = new VoiceViewersPage(s.Host, ui);
        Assert.True(viewers.HasNone);
        Assert.Equal(4, viewers.RoleRows.Count);
        ui.Answers.Enqueue(d =>
        {
            var e = (ViewerVoiceDialog)d;
            e.Ok.Execute(null);
            Assert.Contains("Type the viewer's name", e.Error);
            e.Viewer = "@Mia";
            e.Voice = "Squidward";
            e.Ok.Execute(null);
        });
        viewers.Add.Execute(null);
        var mia = Assert.Single(viewers.Rows);
        Assert.Equal(("Mia", "Squidward"), (mia.Viewer, mia.VoiceName));
        viewers.RoleRows.Single(r => r.Role == Roles.Subscriber).Picked = "Plankton";
        Assert.Equal(s.Plankton.Id, s.Host.Voices.RoleVoices[Roles.Subscriber]);
        viewers.Selected = mia;
        viewers.Remove.Execute(null);
        Assert.True(viewers.HasNone);

        var rule = new SpamRule { Name = "Words", Kind = SpamKind.Phrases, Use = SpamUse.Voice, VoiceAction = SpamVoiceAction.Bleep };
        var spamRow = new SpamRuleRow(rule, [], 0, () => { }, ["boom"]);
        Assert.True(spamRow.ShowBleepSound);
        Assert.Equal(["Bleep tone", "boom"], spamRow.BleepSounds);
        spamRow.BleepSound = "boom";
        Assert.Equal("boom", spamRow.ToRule().BleepSound);
        spamRow.BleepSound = "Bleep tone";
        Assert.Null(spamRow.ToRule().BleepSound);
    }

    [Fact]
    public void The_new_steps_and_triggers_are_in_the_Voice_group()
    {
        foreach (var kind in new[] { "tts.read-chat", "tts.viewer-voice", "tts.voice-for" })
            Assert.Equal("Voice", Catalog.Step(kind)!.Category);
        foreach (var type in new[] { SpeechQueue.ViewerChangedType, SpeechQueue.SwapStartedType, SpeechQueue.SwapEndedType })
            Assert.Equal("Voice", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = type, Source = SpeechQueue.Source })!.Group);
    }
}
