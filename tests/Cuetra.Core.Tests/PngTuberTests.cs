using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>PNG Tuber: the avatar file, hearing the mic and Cuetra's own voices and sounds, and the /pngtuber browser source over a real socket.</summary>
public class PngTuberTests
{
    /// <summary>The first bytes of a PNG this size: enough for Cuetra to read its size.</summary>
    static byte[] Png(int w, int h)
    {
        var b = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    static string Temp(string name, byte[] bytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    sealed class FakeMic : IMicInput
    {
        public List<string?> Opened { get; } = new();
        public int Open;
        public Action<short[], int>? Heard;
        public bool Fail;
        public IReadOnlyList<string> Devices() => ["Desk mic", "Headset"];
        public IDisposable Listen(string? device, Action<short[], int> heard)
        {
            if (Fail) throw new InvalidOperationException("Windows said: the device is in use.");
            Opened.Add(device);
            Open++;
            Heard = heard;
            return new Closer(this);
        }
        sealed class Closer(FakeMic mic) : IDisposable { public void Dispose() { mic.Open--; mic.Heard = null; } }
    }

    static short[] Tone(short amplitude) => Enumerable.Range(0, 320).Select(i => i % 2 == 0 ? amplitude : (short)-amplitude).ToArray();

    /// <summary>16 kHz mono: loud for <paramref name="loudMs"/>, then silent for <paramref name="quietMs"/>.</summary>
    static SpeechAudio Clip(int loudMs, int quietMs, short quiet = 0)
    {
        var samples = (loudMs + quietMs) * 16;
        var pcm = new byte[samples * 2];
        for (var i = 0; i < samples; i++)
        {
            var a = i < loudMs * 16 ? (short)16000 : quiet;
            var v = (short)(i % 2 == 0 ? a : -a);
            pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        return new SpeechAudio(pcm, 16000, 1, 16);
    }

    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(5);
        }
    }

    [Fact]
    public void A_clip_has_a_level_for_every_twenty_ms()
    {
        var levels = MicLevel.Envelope(Clip(100, 100));
        Assert.Equal(10, levels.Length);
        Assert.All(levels.Take(5), l => Assert.True(l > -10, $"loud part read {l} dB"));
        Assert.All(levels.Skip(5), l => Assert.Equal(MicLevel.Silence, l));
        Assert.Empty(MicLevel.Envelope(new SpeechAudio([], 16000, 1, 16)));
        var stereo8 = new SpeechAudio(Enumerable.Repeat((byte)255, 16000 * 2 / 10).ToArray(), 16000, 2, 8);   // 8-bit is read too
        Assert.Equal(5, MicLevel.Envelope(stereo8).Length);
    }

    [Fact]
    public async Task A_voice_moves_the_mouth_while_it_is_loud_and_a_pause_shuts_it()
    {
        using var d = new TempUserData();
        long now = 1000;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => now, watch: false);
        var play = new FakePlay("hi", null, 100);
        var watched = tuber.Watch(play, Clip(200, 400), sound: false);
        Assert.NotSame(play, watched);
        await Until(() => { tuber.Tick(); return tuber.IsTalking; }, "the voice to open the mouth");
        Assert.Equal("voice", tuber.TalkingFrom);
        Assert.Contains("\"from\":\"voice\"", tuber.LiveJson());
        now += 100; tuber.Tick();
        Assert.True(tuber.IsTalking);
        now += 300; tuber.Tick();                 // 400 ms in: quiet for longer than Stay open
        Assert.False(tuber.IsTalking);

        var second = new FakePlay("again", null, 100);
        var w2 = tuber.Watch(second, Clip(500, 0), sound: false);
        await Until(() => { tuber.Tick(); return tuber.IsTalking; }, "the second voice to open the mouth");
        now += 100;
        w2.Pause();
        Assert.True(second.Paused);               // the queue's pause still reaches the player
        now += 200; tuber.Tick();
        Assert.False(tuber.IsTalking);            // paused: the mouth shuts after Stay open
        now += 5000;
        w2.Resume();
        Assert.True(tuber.IsTalking);             // it goes on from the loud spot it paused at
        w2.Stop();
        Assert.True(second.Stopped);
        now += 200; tuber.Tick();
        Assert.False(tuber.IsTalking);
    }

    [Fact]
    public async Task A_voice_shuts_the_mouth_in_its_soft_gaps_not_only_in_silence()
    {
        // Speech is rarely silent between words, only softer: about 24 dB under the loud part here,
        // still well over -40 dB. The mouth follows the voice's own loudness, so it shuts there.
        using var d = new TempUserData();
        long now = 1000;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => now, watch: false);
        tuber.Watch(new FakePlay("hi", null, 100), Clip(200, 600, quiet: 1000), sound: false);
        await Until(() => { tuber.Tick(); return tuber.IsTalking; }, "the voice to open the mouth");
        now += 500; tuber.Tick();                 // 500 ms in: soft for 300 ms, longer than Stay open
        Assert.False(tuber.IsTalking);
    }

    [Fact]
    public async Task Sounds_move_the_mouth_only_when_switched_on_and_voices_can_be_switched_off()
    {
        using var d = new TempUserData();
        long now = 1000;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => now, watch: false);
        var play = new FakePlay("boom", null, 100);
        Assert.Same(play, tuber.Watch(play, Clip(200, 0), sound: true));   // off by default
        tuber.Avatar.Voice.Sounds = true;
        tuber.Avatar.Voice.Voices = false;
        tuber.Save();
        Assert.Same(play, tuber.Watch(play, Clip(200, 0), sound: false));
        tuber.Watch(play, Clip(200, 0), sound: true);
        await Until(() => { tuber.Tick(); return tuber.IsTalking; }, "the sound to open the mouth");
        Assert.Equal("sound", tuber.TalkingFrom);
        play.Finish();
        await Until(() => { now += 300; tuber.Tick(); return !tuber.IsTalking; }, "the mouth to shut when the sound ends");
    }

    sealed class SeenWatcher : IPlaybackWatcher
    {
        public readonly List<bool> Sounds = new();
        public readonly List<string?> Who = new();
        public IPlayback Watch(IPlayback playback, SpeechAudio audio, bool sound, string? who) { lock (Sounds) { Sounds.Add(sound); Who.Add(who); } return playback; }
    }

    [Fact]
    public async Task The_speech_queue_shows_each_voice_it_plays_to_the_png_tuber()
    {
        using var temp = new TempUserData();
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        await using var _ = host;
        Assert.Same(host.PngTubers, host.Speech.Watcher);
        var output = new FakeOutput { AutoFinish = true };
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        var seen = new SeenWatcher();
        host.Speech.Watcher = seen;
        var m = host.Speech.Speak(new SpeechAsk("hello there"));
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([false], seen.Sounds);
    }

    [Fact]
    public async Task Expressions_have_their_own_pictures_switch_go_back_and_fire_triggers()
    {
        using var d = new TempUserData();
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        // The tuber publishes from its own timer thread, so read a copy taken under the same lock.
        List<(string Type, Dictionary<string, object?> Data)> Fired() { lock (fired) return fired.ToList(); }
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false)
        {
            Publish = (type, data) => { lock (fired) fired.Add((type, data)); return Task.CompletedTask; },
        };
        Assert.Equal("Normal", tuber.Avatar.Default().Name);
        tuber.AddPicture(PngTuberService.Quiet, Temp("calm.png", Png(400, 400)));
        tuber.AddPicture(PngTuberService.Talking, Temp("calm-open.png", Png(400, 400)));
        var happy = tuber.AddExpression("Happy")!;
        Assert.Equal("Added as the Neutral picture for Happy.", tuber.AddPicture(happy.Id, PngTuberService.Quiet, Temp("smile.png", Png(400, 400))));
        Assert.True(File.Exists(Path.Combine(tuber.AvatarFolder, happy.Id + "-quiet.png")));
        Assert.Equal("Happy 2", tuber.AddExpression("Happy")!.Name);   // names stay apart

        var part = tuber.Avatar.Main();
        Assert.Equal(happy.Id + "-quiet.png", part.Showing(happy.Id, talking: true)!.File);   // only a Quiet picture: it shows while talking too
        Assert.Equal("talking.png", part.Showing("nobody", talking: true)!.File);           // unknown: the first expression's

        Assert.Same(happy, tuber.SetExpression("happy", by: "test"));   // by name, any case
        Assert.Equal(happy.Id, tuber.Expression);
        Assert.Contains($"\"expression\":\"{happy.Id}\"", tuber.LiveJson());
        Assert.Null(tuber.SetExpression("Grumpy"));
        var change = Assert.Single(Fired(), f => f.Type == PngTuberService.ExpressionType);
        Assert.Equal(("Happy", "Normal", "test"), ((string)change.Data["pngExpression"]!, (string)change.Data["pngExpressionBefore"]!, (string)change.Data["pngExpressionBy"]!));

        tuber.SetExpression(happy.Id, backAfterSeconds: 1);
        await Until(() => tuber.Expression == "default", "going back to the first expression after a second");
        Assert.Equal("time", (string)Fired().Last(f => f.Type == PngTuberService.ExpressionType).Data["pngExpressionBy"]!);

        tuber.TalkFor(50);
        Assert.Contains(Fired(), f => f.Type == PngTuberService.StartedTalkingType && (string)f.Data["pngTalkingFrom"]! == "test");
        await Until(() => Fired().Any(f => f.Type == PngTuberService.StoppedTalkingType), "the mouth to shut");

        // The browser source gets each expression and which pictures belong to it.
        var data = JsonSerializer.Serialize(tuber.Data());
        Assert.Contains("\"name\":\"Happy\"", data);
        Assert.Contains($"\"expression\":\"{happy.Id}\"", data);

        Assert.True(tuber.RemoveExpression(happy.Id));
        Assert.False(File.Exists(Path.Combine(tuber.AvatarFolder, happy.Id + "-quiet.png")));
        Assert.False(tuber.RemoveExpression("default"));   // the first one stays
    }

    [Fact]
    public void Expression_hotkeys_are_checked_kept_apart_and_switch_when_pressed()
    {
        using var d = new TempUserData();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var changed = 0;
        tuber.HotkeysChanged += () => changed++;
        var angry = tuber.AddExpression("Angry")!;
        Assert.Contains("is not a shortcut", tuber.SetHotkey(angry, "F2"));   // a modifier is needed, like every Cuetra hotkey
        Assert.Null(tuber.SetHotkey(angry, "ctrl+shift+2"));
        Assert.Equal("Ctrl+Shift+2", angry.Hotkey);
        Assert.Equal(1, changed);
        Assert.Contains("already picks Angry", tuber.SetHotkey(tuber.Avatar.Default(), "Ctrl+Shift+2"));
        Assert.True(tuber.Pressed("Ctrl+Shift+2"));
        Assert.Equal(angry.Id, tuber.Expression);
        Assert.False(tuber.Pressed("Ctrl+Shift+9"));
        Assert.Equal("Ctrl+Shift+2", Assert.Single(tuber.Hotkeys()).Chord.ToString());
    }

    [Fact]
    public async Task A_voice_with_its_own_look_shows_it_while_it_talks_then_goes_back()
    {
        using var d = new TempUserData();
        long now = 1000;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => now, watch: false);
        var robot = tuber.AddExpression("Robot")!;
        tuber.SetLook("bot-voice", robot.Id);
        Assert.Equal(robot.Id, tuber.LookFor("BOT-VOICE"));
        tuber.Avatar.Voice.Voices = false;   // the look still works when voices do not move the mouth
        tuber.Save();
        var play = new FakePlay("beep", null, 100);
        var watched = tuber.Watch(play, Clip(200, 0), sound: false, who: "bot-voice");
        Assert.NotSame(play, watched);
        tuber.Tick();
        Assert.Equal(robot.Id, tuber.Expression);
        Assert.Equal("default", tuber.PickedExpression);
        Assert.False(tuber.IsTalking);
        play.Finish();
        await Until(() => { tuber.Tick(); return tuber.Expression == "default"; }, "the look to end with the voice");
        Assert.Same(play, tuber.Watch(play, Clip(200, 0), sound: false, who: "plain-voice"));   // no look, no mouth: left alone
        tuber.RemoveExpression(robot.Id);
        Assert.Equal("", tuber.LookFor("bot-voice"));
    }

    [Fact]
    public async Task Steps_switch_expressions_change_every_setting_and_read_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var tuber = host.PngTuber;
        var happy = tuber.AddExpression("Happy")!;
        var voice = host.Voices.Save(new Cuetra.Core.Voice.VoiceAlias { Name = "Robo", Engine = "windows", EngineVoice = "x" });
        host.Store.Save(new Recipe { Id = "p", Name = "Png", Steps =
        {
            Make.Step("pngtuber.expression", ("expression", "%face%"), ("seconds", "0")),
            Make.Step("log", ("message", "E=%pngExpression% B=%pngExpressionBefore% L=%pngExpressions% N=%pngExpressionCount%")),
            Make.Step("pngtuber.setting", ("setting", "talk at"), ("value", "-40")),
            Make.Step("pngtuber.setting", ("setting", "talk at"), ("value", "+5")),
            Make.Step("pngtuber.setting", ("setting", "size"), ("value", "150")),
            Make.Step("pngtuber.setting", ("setting", "move by"), ("value", "10,-20")),
            Make.Step("pngtuber.setting", ("setting", "hop"), ("value", "toggle")),
            Make.Step("pngtuber.setting", ("setting", "sounds move the mouth"), ("value", "on")),
            Make.Step("pngtuber.setting", ("setting", "sound expression"), ("value", "Happy")),
            Make.Step("pngtuber.expression-setting", ("expression", "Happy"), ("setting", "hotkey"), ("value", "Ctrl+Alt+H")),
            Make.Step("pngtuber.expression-setting", ("expression", "Happy"), ("setting", "go back after"), ("value", "12")),
            Make.Step("pngtuber.add-expression", ("name", "Sleepy")),
            Make.Step("pngtuber.voice-look", ("voice", "Robo"), ("expression", "Sleepy")),
            Make.Step("pngtuber.next"),
            Make.Step("pngtuber.get"),
            Make.Step("log", ("message", "NOW=%pngExpression% TALK=%pngTalkAt% SIZE=%pngSize% HOP=%pngHop%")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.expression", ("expression", "Grumpy")) } });
        host.Store.Save(new Recipe { Id = "bad2", Name = "Bad2", Steps = { Make.Step("pngtuber.setting", ("setting", "hop"), ("value", "maybe")) } });
        host.ReloadRecipes();
        var x = tuber.Avatar.Main().X;
        var r = await host.Runtime.RunAsync("p", new Dictionary<string, object?> { ["face"] = "happy" });
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("E=Happy B=Normal L=Normal, Happy N=2", log);
        Assert.Contains("NOW=Sleepy TALK=-35 SIZE=150 HOP=false", log);   // Next went from Happy to the new Sleepy
        var a = tuber.Avatar;
        Assert.Equal(x + 10, a.Main().X);
        Assert.True(a.Voice.Sounds);
        Assert.Equal(happy.Id, a.Voice.SoundExpression);
        Assert.Equal(("Ctrl+Alt+H", 12), (happy.Hotkey, happy.BackAfterSeconds));
        Assert.Equal(a.FindExpression("Sleepy")!.Id, tuber.LookFor(voice.Id));
        Assert.Contains("\"talkAtDb\": -35", File.ReadAllText(tuber.AvatarFile));   // saved

        Assert.Contains("no expression called \"Grumpy\"", (await host.Runtime.RunAsync("bad")).Error);
        Assert.Contains("on, off or toggle", (await host.Runtime.RunAsync("bad2")).Error);
        host.Store.Save(new Recipe { Id = "sim", Name = "Sim", Steps =
        {
            Make.Step("pngtuber.expression", ("expression", "Normal")),
            Make.Step("pngtuber.setting", ("setting", "size"), ("value", "50")),
            Make.Step("pngtuber.remove-expression", ("expression", "Happy")),
        } });
        host.ReloadRecipes();
        var sim = await host.Runtime.RunAsync("sim", simulated: true);
        Assert.True(sim.Success, sim.Error);
        Assert.Equal(1.5, a.Main().Scale);                // simulated: nothing changed
        Assert.NotNull(a.FindExpression("Happy"));
    }

    [Fact]
    public void The_png_tuber_lists_its_steps_triggers_and_variables()
    {
        foreach (var kind in new[] { "pngtuber.expression", "pngtuber.reset", "pngtuber.talk", "pngtuber.next", "pngtuber.setting", "pngtuber.expression-setting", "pngtuber.add-expression", "pngtuber.remove-expression", "pngtuber.picture", "pngtuber.voice-look", "pngtuber.get" })
            Assert.Contains(Catalog.Steps, s => s.Kind == kind && s.Category == "PNG Tuber");
        foreach (var type in new[] { PngTuberService.ExpressionType, PngTuberService.StartedTalkingType, PngTuberService.StoppedTalkingType })
            Assert.Contains(Catalog.Triggers, t => t.Type == type && t.Group == "PNG Tuber");
        using var d = new TempUserData();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false);
        foreach (var name in PngTuberService.VariableNames) Assert.NotNull(tuber.Variable(name));
        Assert.Equal("Normal", tuber.Variable("PNGEXPRESSION"));
        Assert.Null(tuber.Variable("pngNothing"));
    }

    [Fact]
    public void Talking_starts_at_the_line_and_stays_open_between_words()
    {
        var t = new TalkDetector { TalkAtDb = -30, StayOpenMs = 200 };
        Assert.False(t.Hear(-45, 0));
        Assert.True(t.Hear(-20, 10));    // louder than the line: talking
        Assert.True(t.Talking);
        Assert.False(t.Hear(-50, 150));  // a pause shorter than Stay open keeps the mouth open
        Assert.True(t.Talking);
        Assert.True(t.Hear(-50, 211));   // longer: closed
        Assert.False(t.Talking);
        t.Hear(-10, 300);
        Assert.True(t.Reset());          // the mic stopped
        Assert.False(t.Talking);
    }

    [Fact]
    public void Mic_level_is_decibels_below_full_scale()
    {
        Assert.Equal(MicLevel.Silence, MicLevel.Db(new short[320]));
        Assert.Equal(MicLevel.Silence, MicLevel.Db(ReadOnlySpan<short>.Empty));
        Assert.InRange(MicLevel.Db(Tone(32767)), -0.1, 0.1);
        Assert.InRange(MicLevel.Db(Tone(16384)), -6.2, -5.8);
    }

    [Fact]
    public void Picture_sizes_are_read_from_png_gif_jpeg_and_webp()
    {
        Assert.Equal((640, 480), ImageSize.Read(Png(640, 480)));
        Assert.Equal((300, 200), ImageSize.Read(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 44, 1, 200, 0 }));
        // JPEG: start, an APP0 block to skip, then the frame with height 120 and width 160.
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, 0xFF, 0xC0, 0, 11, 8, 0, 120, 0, 160, 3, 0, 0, 0 };
        Assert.Equal((160, 120), ImageSize.Read(jpeg));
        var webp = new byte[30];
        "RIFF"u8.CopyTo(webp); "WEBPVP8X"u8.CopyTo(webp.AsSpan(8));
        webp[24] = 0xFF; webp[25] = 3;              // width - 1 = 1023
        webp[27] = 0xFF; webp[28] = 1;              // height - 1 = 511
        Assert.Equal((1024, 512), ImageSize.Read(webp));
        Assert.Null(ImageSize.Read("not a picture"u8));
    }

    [Fact]
    public void Browser_source_keeps_part_settings_off_the_browsers_own_part_property()
    {
        // el.part is the browser's CSS part list: whatever is put there turns into text, so the
        // avatar lost its place and its motion. Floating never moved in OBS because of it.
        Assert.DoesNotMatch(@"\bel\.part\b|\be\.part\b", PngTuberSource.Html);
        Assert.Contains("el.cuePart = p;", PngTuberSource.Html);
        Assert.Contains("avatar.fps > 0", PngTuberSource.Html);
    }

    [Fact]
    public void Undo_and_redo_take_back_changes_and_bring_back_a_removed_picture()
    {
        using var d = new TempUserData();
        long t = 0;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => t, watch: false);
        Assert.False(tuber.CanUndo);
        t += 1000; tuber.AddPicture(PngTuberService.Quiet, Temp("me.png", Png(800, 800)));
        t += 1000; tuber.Avatar.Main().X = 100; tuber.Save();
        t += 100; tuber.Avatar.Main().X = 150; tuber.Save();   // a moment later: the same change
        t += 1000; tuber.Avatar.Main().FlipX = true; tuber.Save();
        var quiet = Path.Combine(tuber.AvatarFolder, "quiet.png");
        t += 1000; tuber.RemovePicture(PngTuberService.Quiet);
        Assert.False(File.Exists(quiet));

        Assert.True(tuber.Undo());
        Assert.True(File.Exists(quiet));
        Assert.Equal("quiet.png", tuber.Avatar.Main().For("default", PngTuberService.Quiet)!.File);
        Assert.True(tuber.Undo());
        Assert.False(tuber.Avatar.Main().FlipX);
        Assert.Equal(150, tuber.Avatar.Main().X);
        Assert.True(tuber.Undo());
        Assert.Equal(400, tuber.Avatar.Main().X);
        Assert.True(tuber.CanRedo);

        Assert.True(tuber.Redo());
        Assert.Equal(150, tuber.Avatar.Main().X);
        // A new change after Undo drops what Redo could put back.
        t += 1000; tuber.Avatar.Main().Y = 10; tuber.Save();
        Assert.False(tuber.CanRedo);
        // Saved to disk too, so the browser source shows what Undo brought back.
        var onDisk = Cuetra.Core.Storage.AtomicFile.ReadJson<PngAvatar>(tuber.AvatarFile)!;
        Assert.Equal(150, onDisk.Main().X);
    }

    [Fact]
    public void Adding_pictures_copies_them_in_fits_the_first_and_survives_a_restart()
    {
        using var d = new TempUserData();
        var activity = new ActivityLog();
        using (var tuber = new PngTuberService(d.Paths.PngTuber, activity, watch: false))
        {
            Assert.Contains("Added", tuber.AddPicture(PngTuberService.Quiet, Temp("me.png", Png(1600, 1000))));
            var part = tuber.Avatar.Main();
            Assert.Equal(400, part.X);
            Assert.Equal(0.45, part.Scale);   // 90% of 800 / 1600
            Assert.True(File.Exists(Path.Combine(tuber.AvatarFolder, "quiet.png")));
            tuber.AddPicture(PngTuberService.Talking, Temp("open.png", Png(1600, 1000)));
            Assert.Equal(0.45, part.Scale);   // only the first picture is fitted
            Assert.Contains("PNG, GIF, WebP or JPEG", tuber.AddPicture(PngTuberService.Talking, Temp("me.bmp", Png(10, 10))));
            Assert.Contains("does not look like a picture", tuber.AddPicture(PngTuberService.Talking, Temp("fake.png", "hello"u8.ToArray())));
            part.X = 123;
            tuber.Save();
        }
        using var again = new PngTuberService(d.Paths.PngTuber, activity, watch: false);
        Assert.Equal(123, again.Avatar.Main().X);
        Assert.Equal("talking.png", again.Avatar.Main().For("default", PngTuberService.Talking)!.File);
        Assert.Equal(1600, again.Avatar.Main().For("default", PngTuberService.Quiet)!.Width);
        again.RemovePicture(PngTuberService.Talking);
        Assert.False(File.Exists(Path.Combine(again.AvatarFolder, "talking.png")));
        Assert.Equal("quiet.png", again.Avatar.Main().Showing("default", talking: true)!.File);   // no Talking picture: Quiet shows while talking
    }

    [Fact]
    public void A_broken_avatar_file_is_kept_aside_and_named_in_activity()
    {
        using var d = new TempUserData();
        var folder = Path.Combine(d.Paths.PngTuber, "default");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "avatar.json"), "{ not json");
        var activity = new ActivityLog();
        using var tuber = new PngTuberService(d.Paths.PngTuber, activity, watch: false);
        Assert.True(Make.HasActivity(activity, "avatar.json in UserData/PngTuber/default could not be read"));
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(folder, "avatar.json.bad")));
        Assert.Single(tuber.Avatar.Parts);
    }

    [Fact]
    public void The_mic_opens_only_while_something_shows_the_avatar_and_hears_you_talk()
    {
        using var d = new TempUserData();
        var mic = new FakeMic();
        long now = 1000;
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), () => now, watch: false) { Mic = mic };
        tuber.CheckMic();
        Assert.Equal(0, mic.Open);              // nothing shows the avatar: the mic stays closed
        tuber.PageOpen = true;
        Assert.Equal(1, mic.Open);
        Assert.Null(mic.Opened.Single());       // Windows default
        var changes = 0;
        tuber.Changed += () => changes++;
        mic.Heard!(Tone(16000), 320);           // about -6 dB, over the -34 dB line
        Assert.True(tuber.IsTalking);
        Assert.Equal(1, changes);
        now += 1000;
        mic.Heard!(new short[320], 320);        // silence after Stay open
        Assert.False(tuber.IsTalking);

        tuber.Avatar.Voice.Mic = "Headset";
        tuber.Save();
        tuber.CheckMic();
        Assert.Equal("Headset", mic.Opened.Last());   // a new mic is opened in place of the old
        Assert.Equal(1, mic.Open);
        mic.Heard!(Tone(16000), 320);
        tuber.PageOpen = false;
        Assert.Equal(0, mic.Open);
        Assert.False(tuber.IsTalking);          // closing the mic closes the mouth
    }

    [Fact]
    public void A_mic_that_will_not_open_is_reported_once()
    {
        using var d = new TempUserData();
        var activity = new ActivityLog();
        using var tuber = new PngTuberService(d.Paths.PngTuber, activity, watch: false) { Mic = new FakeMic { Fail = true } };
        tuber.PageOpen = true;
        tuber.CheckMic();
        tuber.CheckMic();
        Assert.Single(activity.Snapshot(), e => e.Message.Contains("could not open the mic (Windows default)") && e.Message.Contains("device is in use"));
    }

    [Fact]
    public async Task The_browser_source_gets_the_avatar_and_hears_talking_at_once()
    {
        using var d = new TempUserData();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false);
        tuber.AddPicture(PngTuberService.Quiet, Temp("me.png", Png(400, 400)));
        using var overlay = new AlertOverlay(0)
        {
            PngTuberState = tuber.Data,
            PngTuberFolder = tuber.AvatarFolder,
            PngTuberLive = (after, ct) => tuber.WaitAsync(after, TimeSpan.FromSeconds(10), ct),
        };
        using var http = new HttpClient { BaseAddress = new Uri(overlay.Url) };

        Assert.Contains("/pngtuber/live", await http.GetStringAsync("pngtuber"));
        var data = JsonDocument.Parse(await http.GetStringAsync("pngtuber.json")).RootElement;
        Assert.Equal(800, data.GetProperty("width").GetInt32());
        var url = data.GetProperty("parts")[0].GetProperty("variants")[0].GetProperty("url").GetString()!;
        Assert.Equal(Png(400, 400), await http.GetByteArrayAsync(url.TrimStart('/')));
        Assert.Equal(404, (int)(await http.GetAsync("pngtuber/files/..%2Favatar.json")).StatusCode);

        var first = JsonDocument.Parse(await http.GetStringAsync("pngtuber/live?after=-1")).RootElement;
        Assert.False(first.GetProperty("talking").GetBoolean());
        var v = first.GetProperty("v").GetInt64();
        var waiting = http.GetStringAsync($"pngtuber/live?after={v}");
        await PresentationTests.Until(() => tuber.Sources == 1);
        Assert.False(waiting.IsCompleted);      // nothing new yet: the browser source waits
        var clock = System.Diagnostics.Stopwatch.StartNew();
        tuber.HearDb(-10);
        var answer = JsonDocument.Parse(await waiting).RootElement;
        Assert.True(answer.GetProperty("talking").GetBoolean());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), "the answer came when talking started, not on a timer");
    }

    [Fact]
    public async Task The_page_moves_the_avatar_sets_the_line_and_saves()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var tuber = session.Host.PngTuber;
            var page = new PngTuberPage(session, ui);
            Assert.True(page.HasNoPicture);
            ui.NextOpenPath = Temp("me.png", Png(400, 200));
            page.PickQuiet.Execute(null);
            Assert.Equal("Added as the Neutral picture.", page.Message);
            Assert.Equal(400, page.PartWidth);
            Assert.Equal(200, page.PartLeft);

            page.MovePart(50, -500);
            Assert.Equal(450, tuber.Avatar.Main().X);
            Assert.Equal(0, tuber.Avatar.Main().Y);   // kept on the canvas
            page.EndMove();
            Assert.Contains("\"x\": 450", File.ReadAllText(tuber.AvatarFile));

            page.SetTalkAtFraction(0.5);
            Assert.Equal(-30, page.TalkAtDb);
            Assert.Equal("-30 dB", page.TalkAtText);
            page.StayOpenMs = 333;
            Assert.Equal("330 ms", page.StayOpenText);

            page.OnShown();
            foreach (var tick in ui.Tickers.ToList()) { tick(); tick(); tick(); }   // the save waits a moment after the last change
            Assert.Contains("\"talkAtDb\": -30", File.ReadAllText(tuber.AvatarFile));
            Assert.Equal(PngTuberPage.DefaultMic, page.Mics.First());

            Assert.True(page.TalkWithVoices);
            Assert.False(page.TalkWithSounds);
            page.TalkWithSounds = true;
            page.TalkWithVoices = false;
            var saved = File.ReadAllText(tuber.AvatarFile);
            Assert.Contains("\"sounds\": true", saved);
            Assert.Contains("\"voices\": false", saved);
            Assert.Equal("Talking", page.TalkingText);

            // Expressions: a tile each, the slots edit the one picked, and its hotkey and name save.
            Assert.Equal("Pictures", page.EditingTitle);
            page.AddExpression.Execute(null);
            Assert.Equal(2, page.Expressions.Count);
            Assert.True(page.Expressions[1].IsEditing);
            Assert.Null(page.QuietFile);                       // the new one has no pictures yet
            page.ExpressionName = "Happy";
            Assert.Equal("Pictures for Happy", page.EditingTitle);
            page.ExpressionHotkey = "Ctrl+Shift+H";
            Assert.Equal("Ctrl+Shift+H", page.Expressions[1].Hotkey);
            Assert.Equal("H", page.Expressions[1].Key);   // the tile's badge
            page.ExpressionHotkey = "H";
            Assert.Contains("not a shortcut", page.Message);
            page.Expressions[0].Pick.Execute(null);
            Assert.Equal("default", tuber.PickedExpression);
            Assert.NotNull(page.QuietFile);
            Assert.False(page.DeleteExpression.CanExecute(null));   // the first one stays
            Assert.Equal([PngTuberPage.NoLook, "Normal", "Happy"], page.LookChoices);
            page.SoundLook = "Happy";
            Assert.Equal(tuber.Avatar.FindExpression("Happy")!.Id, tuber.Avatar.Voice.SoundExpression);

            page.CopyUrl.Execute(null);
            Assert.EndsWith("/pngtuber?avatar=default", ui.Clipboard);   // each avatar's own link
            page.OnHidden();
            Assert.False(tuber.PageOpen);
        }
    }
}
