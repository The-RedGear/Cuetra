using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Stream summary: counted from going live to the end, then the trigger, the outputs and Get stream summary.</summary>
public class StreamSummaryTests
{
    static ShowEvent Ev(string source, string type, string? who = null, params (string K, object? V)[] data) => new()
    {
        Source = source,
        Type = type,
        Actor = who is null ? null : Make.Viewer(who),
        Data = data.ToDictionary(d => d.K, d => d.V),
    };

    [Fact]
    public async Task A_stream_is_counted_and_summed_up_when_it_ends_and_kept_after_a_restart()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        var ended = new List<ShowEvent>();
        await using (var host = new ShowHost(d.Paths, time, writeLogFiles: false))
        {
            host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == StreamSummary.EndedType) lock (ended) ended.Add(ev); return Task.CompletedTask; });
            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "early"));   // before going live: not counted
            host.WatchTime.SetLive("twitch", true, time.GetUtcNow());
            host.Watch.SetViewers("twitch", 30);

            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "ava"));
            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "ava"));   // following again counts once
            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "fin"));
            await host.Bus.PublishAsync(Ev("twitch", EventTypes.Subscription, "bo", ("tier", "1000")));
            await host.Bus.PublishAsync(Ev("twitch", EventTypes.GiftSubscription, "cy", ("tier", "1000")));
            await host.Bus.PublishAsync(Ev("twitch", EventTypes.GiftSubscription, "cy", ("tier", "1000")));
            await host.Bus.PublishAsync(Ev("twitch", "chat.cheer", "di", ("bits", 250)));
            await host.Bus.PublishAsync(Ev("youtube", "chat.super-chat", "el", ("microAmount", 5_000_000), ("currencyCode", "usd")));
            await host.Bus.PublishAsync(Ev("twitch", EventTypes.Raid, "raider", ("viewers", 12)));
            foreach (var (who, n) in new[] { ("ava", 3), ("fin", 2) })
                for (var i = 0; i < n; i++) await host.Chat.IngestAsync(Make.Chat(who, "hi"));
            await host.Chat.IngestAsync(Make.Chat("newbie", "first time here") with { FirstTime = true });
            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "pretend") with { Simulated = true });   // simulated: never counted

            // Get stream summary while live gives the stream so far
            var run = await host.Runtime.RunStepsAsync("t", [Make.Step("summary.get"), Make.Step("global.set", ("name", "so-far"), ("value", "%summaryFollows% %summaryLive%"))], null, simulated: false);
            Assert.True(run.Success, run.Error);
            Assert.Equal("2 true", host.Variables.GetGlobal("so-far")?.Value);

            time.Advance(TimeSpan.FromMinutes(90));
            host.Watch.Check();
            host.WatchTime.SetLive("twitch", false);
            await PresentationTests.Until(() => ended.Count == 1);
            var v = ended[0].Data;
            Assert.Equal((2, 3, 2, 250m, "USD 5.00", 1, 6, 3, 1), ((int)v["summaryFollows"]!, (int)v["summarySubs"]!, (int)v["summaryGiftSubs"]!, (decimal)v["summaryBits"]!, (string)v["summaryTips"]!, (int)v["summaryRaids"]!, (int)v["summaryMessages"]!, (int)v["summaryChatters"]!, (int)v["summaryFirstTimers"]!));
            Assert.Equal(30, v["summaryPeakViewers"]);
            Assert.Equal("Ava (3), Fin (2), Newbie (1)", v["summaryTopChatters"]);
            Assert.Equal("Raider", v["summaryRaiders"]);
            Assert.Equal(90L, v["summaryMinutes"]);
            Assert.StartsWith("Live for 1:30:00, peak 30 viewers, 2 new followers, 3 subs (2 gifted), 250 bits, tips USD 5.00, 1 raid, 6 chat messages, 1 first-time chatter", (string)v["summaryText"]!);

            Assert.Contains("Top chatters: Ava (3), Fin (2), Newbie (1)", File.ReadAllText(Path.Combine(d.Paths.Overlays, "Text", StreamSummary.TextName)));
            var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /summary.json HTTP/1.1").Body);
            Assert.Contains("\"live\":false", json);
            Assert.Contains("\"follows\":2", json);
        }

        // After a restart, Get stream summary still has the last stream
        await using (var host = new ShowHost(d.Paths, time, writeLogFiles: false))
        {
            var run = await host.Runtime.RunStepsAsync("t", [Make.Step("summary.get"), Make.Step("global.set", ("name", "last"), ("value", "%summaryFound% %summaryFollows% %summaryLive%"))], null, simulated: false);
            Assert.True(run.Success, run.Error);
            Assert.Equal("true 2 false", host.Variables.GetGlobal("last")?.Value);

            // Back within half an hour: the same stream carries on
            time.Advance(TimeSpan.FromMinutes(10));
            host.WatchTime.SetLive("twitch", true, null);
            await host.Bus.PublishAsync(Ev("twitch", "channel.follow", "gus"));
            Assert.Equal(3, host.Summary.Current()!.Follows);
        }
    }

    [Fact]
    public async Task Before_any_stream_Get_stream_summary_says_none_was_found()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, new ManualTime(), writeLogFiles: false);
        var run = await host.Runtime.RunStepsAsync("t", [Make.Step("summary.get"), Make.Step("global.set", ("name", "x"), ("value", "%summaryFound%"))], null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Equal("false", host.Variables.GetGlobal("x")?.Value);
        Assert.Contains("\"found\":false", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /summary.json HTTP/1.1").Body));
    }
}
