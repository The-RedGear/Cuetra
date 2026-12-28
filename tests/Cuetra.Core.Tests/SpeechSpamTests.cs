using Cuetra.Core.Hosting;
using Cuetra.Core.Moderation;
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
            Assert.Equal("Not read aloud: it broke the Shouting rule on the Spam filter page.", m.Error);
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

    [Fact]
    public void Bleep_tone_is_short_and_starts_silent()
    {
        var b = SpeechQueue.Bleep();
        Assert.InRange(b.Duration.TotalSeconds, 0.3, 0.6);
        Assert.Equal(0, BitConverter.ToInt16(b.Pcm, 0));
    }
}
