using Cuetra.Core.Hosting;
using Cuetra.Core.Moderation;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>Spam filter rules set to Voice or Both: words left out, bleeped, or the message skipped.</summary>
public class SpeechSpamTests
{
    static SpamFilterSettings Rules(params SpamRule[] rules) => new() { Enabled = true, Rules = rules.ToList() };

    static SpamRule Words(SpamUse use, SpamVoiceAction action, params string[] words) =>
        new() { Name = "No swearing", Kind = SpamKind.SwearWords, Words = words.ToList(), Use = use, VoiceAction = action };

    static async Task<(ShowHost Host, FakeOutput Output, TempUserData Temp)> HostAsync(SpamFilterSettings settings)
    {
        var temp = new TempUserData();
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Speech.AddEngine(new FakeVoices());
        var output = new FakeOutput { AutoFinish = true };
        host.Speech.Output = output;
        host.Spam.Save(settings);
        await Task.Yield();
        return (host, output, temp);
    }

    [Fact]
    public void Leave_out_cuts_only_the_words_even_spelled_sneakily()
    {
        var (host, _, temp) = HostAsync(Rules(Words(SpamUse.Voice, SpamVoiceAction.LeaveOut, "darn", "heck off"))).Result;
        using (temp)
        {
            var r = host.Spam.ScreenSpeech("well d4rn it, just heck off now")!;
            Assert.Null(r.SkipRule);
            Assert.Equal("well it, just now", string.Join(" ", r.Pieces.Select(p => p.Text)));
            Assert.Null(host.Spam.ScreenSpeech("a perfectly fine message"));
            host.DisposeAsync().AsTask().Wait();
        }
    }

    [Fact]
    public void A_chat_only_rule_never_touches_speech_and_a_voice_only_rule_never_touches_chat()
    {
        var chatOnly = Words(SpamUse.Chat, SpamVoiceAction.LeaveOut, "darn");
        var (host, _, temp) = HostAsync(Rules(chatOnly)).Result;
        using (temp)
        {
            Assert.Null(host.Spam.ScreenSpeech("darn"));
            Assert.NotNull(host.Spam.Test("darn", new SpamTester(true, Array.Empty<string>())));
            host.Spam.Save(Rules(Words(SpamUse.Voice, SpamVoiceAction.LeaveOut, "darn")));
            Assert.Null(host.Spam.Test("darn", new SpamTester(true, Array.Empty<string>())));
            Assert.NotNull(host.Spam.ScreenSpeech("darn"));
            host.Spam.Save(new SpamFilterSettings { Enabled = false, Rules = new() { Words(SpamUse.Both, SpamVoiceAction.Skip, "darn") } });
            Assert.Null(host.Spam.ScreenSpeech("darn"));   // the filter switched off covers voice too
            host.DisposeAsync().AsTask().Wait();
        }
    }

    [Fact]
    public async Task Bleep_plays_a_tone_where_the_word_was_and_captions_never_show_it()
    {
        var (host, output, temp) = await HostAsync(Rules(Words(SpamUse.Both, SpamVoiceAction.Bleep, "darn")));
        using (temp)
        await using (host)
        {
            var m = host.Speech.Speak(new SpeechAsk("oh darn darn that"));
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SpeechStatus.Done, m.Status);
            Assert.Equal(new[] { false, true, false }, m.Parts.Select(p => p.IsBleep));   // two words in a row are one bleep
            Assert.Equal("oh **** that", m.Text);
            Assert.DoesNotContain(output.Texts, t => t.Contains("darn"));
            Assert.Equal(3, output.Played.Count);
        }
    }

    [Fact]
    public async Task Skip_keeps_the_message_out_and_says_which_rule()
    {
        var links = new SpamRule { Name = "Shouting", Kind = SpamKind.Caps, Threshold = 70, Use = SpamUse.Voice, VoiceAction = SpamVoiceAction.LeaveOut };
        var (host, output, temp) = await HostAsync(Rules(links));
        using (temp)
        await using (host)
        {
            // Caps is not about words, so it can only skip, whatever was saved.
            var m = host.Speech.Speak(new SpeechAsk("THIS IS ALL SHOUTING IN CAPITALS", Who: "loud_viewer"));
            Assert.Equal(SpeechStatus.Skipped, m.Status);
            Assert.Equal("Not read aloud: it broke the Shouting rule in Moderation.", m.Error);
            Assert.Equal("(not read aloud)", m.Text);
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(output.Played);
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("loud_viewer"));
        }
    }

    [Fact]
    public async Task A_skip_fires_Speech_skipped_with_the_rule_and_the_filter_can_be_turned_off()
    {
        var caps = new SpamRule { Name = "Shouting", Kind = SpamKind.Caps, Threshold = 70, Use = SpamUse.Voice };
        var (host, output, temp) = await HostAsync(Rules(caps));
        using (temp)
        await using (host)
        {
            var events = new System.Collections.Concurrent.ConcurrentQueue<Cuetra.Core.Events.ShowEvent>();
            using var sub = host.Bus.Subscribe("test", (ev, _) => { if (ev.Type.StartsWith("voice.")) events.Enqueue(ev); return Task.CompletedTask; });
            host.Speech.Speak(new SpeechAsk("STOP SHOUTING AT ME PLEASE", Who: "loud_viewer"));
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!events.Any(e => e.Type == SpeechQueue.SkippedType) && DateTime.UtcNow < until) await Task.Delay(10);
            var skipped = Assert.Single(events, e => e.Type == SpeechQueue.SkippedType);
            Assert.Equal("Shouting", skipped.Data["speechRule"]);
            Assert.Equal("STOP SHOUTING AT ME PLEASE", skipped.Data["speechText"]);
            Assert.DoesNotContain(events, e => e.Type == SpeechQueue.FailedType);

            var read = host.Speech.Speak(new SpeechAsk("STOP SHOUTING AT ME PLEASE", UseFilter: false));
            await read.Spoken.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(SpeechStatus.Done, read.Status);
            Assert.Single(output.Played);
        }
    }

    static SpamRule Closer(SpamVoiceAction action, params string[] words) { var r = Words(SpamUse.Voice, action, words); r.CloserMatch = true; return r; }

    static async Task<SpeechMessage> Say(ShowHost host, SpeechAsk ask)
    {
        var m = host.Speech.Speak(ask);
        await m.Spoken.WaitAsync(TimeSpan.FromSeconds(10));
        return m;
    }

    [Fact]
    public async Task Say_something_else_puts_your_word_in_place_with_either_match()
    {
        var rule = Words(SpamUse.Voice, SpamVoiceAction.Replace, "darn", "heck off");
        var (host, output, temp) = await HostAsync(Rules(rule));
        using (temp)
        await using (host)
        {
            Assert.Equal("well beep it, just beep now", (await Say(host, new SpeechAsk("well d4rn it, just heck off now"))).Text);
            rule.Replacement = " oops ";
            rule.CloserMatch = true;
            host.Spam.Save(Rules(rule));
            Assert.Equal("oops, darning socks", (await Say(host, new SpeechAsk("d*rn, darning socks"))).Text);
            Assert.Equal(new[] { "well beep it, just beep now", "oops, darning socks" }, output.Texts);
            rule.Replacement = "";
            host.Spam.Save(Rules(rule));
            Assert.Equal("oh, no", (await Say(host, new SpeechAsk("oh darn, no"))).Text);
            var nothing = await Say(host, new SpeechAsk("darn!"));
            Assert.Equal("Not read aloud: the spam filter left nothing to say.", nothing.Error);
        }
    }

    [Fact]
    public async Task Closer_match_leaves_out_bleeps_or_skips_and_leaves_longer_words_alone()
    {
        var (host, output, temp) = await HostAsync(Rules(Closer(SpamVoiceAction.Bleep, "darn")));
        using (temp)
        await using (host)
        {
            var m = await Say(host, new SpeechAsk("oh d.a.r.n, d*rn that darning"));
            Assert.Equal(new[] { false, true, false }, m.Parts.Select(p => p.IsBleep));
            Assert.Equal("oh **** that darning", m.Text);
            host.Spam.Save(Rules(Closer(SpamVoiceAction.LeaveOut, "darn")));
            Assert.Equal("oh that", (await Say(host, new SpeechAsk("oh d\u0430rn that"))).Text);   // a Cyrillic a
            host.Spam.Save(Rules(Closer(SpamVoiceAction.Skip, "darn")));
            var skipped = await Say(host, new SpeechAsk("oh d*rn"));
            Assert.Equal((SpeechStatus.Skipped, "Not read aloud: it broke the No swearing rule in Moderation."), (skipped.Status, skipped.Error));
        }
    }

    [Fact]
    public async Task Names_are_cleaned_when_said_and_where_they_show_on_stream()
    {
        var rule = Closer(SpamVoiceAction.Replace, "darn");
        var (host, output, temp) = await HostAsync(Rules(rule));
        using (temp)
        await using (host)
        {
            host.Runtime.Load([new Recipe { Id = "r", Name = "R", Steps = [Make.Step("tts.read-chat", ("nameFirst", "true"), ("wait", "true"))] }]);
            await host.Runtime.RunAsync("r", new() { ["user"] = "BigDarn_Dan", ["userName"] = "bigdarn_dan", ["message"] = "good game", ["platform"] = "twitch" }, simulated: false);
            Assert.EndsWith("beep says good game", Assert.Single(output.Texts));

            output.AutoFinish = false;
            var m = host.Speech.Speak(new SpeechAsk("good game", Who: "BigDarn_Dan", Login: "bigdarn_dan"));
            var file = Path.Combine(temp.Paths.Overlays, "Text", SpeechOutputs.SpeakerFile);
            var until = DateTime.UtcNow.AddSeconds(10);
            while (LiveFile.Read(file) is not { Length: > 0 } && DateTime.UtcNow < until) await Task.Delay(10);
            Assert.Equal("beep", LiveFile.Read(file));
            // The text file and voice.json are written one after the other: on a busy PC the second can be a moment behind.
            string Voice() => System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /voice.json HTTP/1.1").Body);
            while (!Voice().Contains("\"user\":\"beep\"") && DateTime.UtcNow < until) await Task.Delay(10);
            Assert.Contains("\"user\":\"beep\"", Voice());
            Assert.Equal("BigDarn_Dan", m.Who);   // you still see who it was
            output.Last.Finish();
            await m.Spoken.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("Glass_Dan", host.Spam.CleanName("Glass_Dan", "glass_dan"));
            rule.CloserMatch = false;
            host.Spam.Save(Rules(rule));
            Assert.Equal("BigDarn_Dan", host.Spam.CleanName("BigDarn_Dan", "bigdarn_dan"));
        }
    }

    [Fact]
    public async Task Rules_saved_before_closer_match_catch_exactly_what_they_did()
    {
        using var temp = new TempUserData();
        Directory.CreateDirectory(Path.Combine(temp.Paths.Root, "Services"));
        File.WriteAllText(Path.Combine(temp.Paths.Root, "Services", "spam-filter.json"), """
            { "Enabled": true, "Rules": [ { "Id": "a", "Name": "Mine", "Kind": 5, "Enabled": true, "Words": [ "darn", "hell*" ], "Ladder": [ { "Action": 2 } ], "Use": 2, "VoiceAction": 1 } ] }
            """);
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var rule = Assert.Single(host.Spam.Settings.Rules);
        Assert.Equal((SpamKind.SwearWords, SpamUse.Both, SpamVoiceAction.Bleep, false), (rule.Kind, rule.Use, rule.VoiceAction, rule.CloserMatch));
        foreach (var (text, caught) in new[] { ("d4rn", "darn"), ("d a r n", "darn"), ("daaarn", "darn"), ("hello", "hell*"), ("d*rn", null), ("BigDarn_99", null), ("darning", null) })
        {
            Assert.Equal(caught, host.Spam.Test(text, new SpamTester(false, []))?.Match);   // chat, where this rule bans
            Assert.Equal(caught is not null, host.Spam.ScreenSpeech(text, text, text) is not null);
        }
        rule.CloserMatch = true;
        Assert.Equal("darn", SpamFilter.Check(rule, "d*rn"));
    }

    [Fact]
    public void Bleep_tone_is_short_and_starts_silent()
    {
        var b = SpeechQueue.Bleep();
        Assert.InRange(b.Duration.TotalSeconds, 0.3, 0.6);
        Assert.Equal(0, BitConverter.ToInt16(b.Pcm, 0));
    }
}
