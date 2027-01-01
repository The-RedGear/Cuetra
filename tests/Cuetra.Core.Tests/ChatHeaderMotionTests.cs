using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Each chat header animation's own settings: speed, direction, bounce, typing speed and cursor, and scroll passes.</summary>
public class ChatHeaderMotionTests
{
    static async Task<RunResult> Run(ShowHost host, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "r", Name = "r", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("r");
    }

    [Fact]
    public async Task Every_animation_takes_its_own_settings_from_the_step()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);

        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "a"), ("animation", "slide in"), ("speed", "Slow"), ("from", "from the left"), ("when", "show right away")))).Success);
        var slide = host.Header.View().Takeover!.Motion;
        Assert.Equal((HeaderMotionOptions.Slow, HeaderMotionOptions.FromLeft, 2.0), (slide.Speed, slide.From, slide.Stretch));

        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "b"), ("animation", "fade"), ("speed", "fast"), ("when", "show right away")))).Success);
        Assert.Equal(0.5, host.Header.View().Takeover!.Motion.Stretch);

        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "c"), ("animation", "pop"), ("bounce", "false"), ("when", "show right away")))).Success);
        Assert.False(host.Header.View().Takeover!.Motion.Bounce);

        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "d"), ("animation", "typewriter"), ("letters", "60"), ("cursor", "true"), ("when", "show right away")))).Success);
        var type = host.Header.View().Takeover!.Motion;
        Assert.Equal((60, true), (type.Letters, type.Cursor));

        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "e"), ("animation", "scroll across"), ("scrollSpeed", "150"), ("scrollWay", "left to right"), ("when", "show right away")))).Success);
        var scroll = host.Header.View().Takeover!.Motion;
        Assert.Equal((150, HeaderMotionOptions.LeftToRight, 0), (scroll.ScrollSpeed, scroll.Way, scroll.Passes));

        // Nothing set: the old look.
        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "f"), ("when", "show right away")))).Success);
        Assert.Equal(HeaderMotionOptions.Default, host.Header.View().Takeover!.Motion);
    }

    [Fact]
    public async Task A_wrong_setting_stops_the_step_with_a_readable_message_but_a_leftover_one_does_not()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);

        Assert.False((await Run(host, Make.Step("chat.header.show", ("text", "hi"), ("animation", "typewriter"), ("letters", "500")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Show in chat header: Letters a second is 5 to 100, not \"500\""));
        Assert.False((await Run(host, Make.Step("chat.header.show", ("text", "hi"), ("animation", "scroll across"), ("scrollEnds", "never")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Ends is when its time is up, after 1 pass, after 2 passes, after 3 passes, not \"never\""));
        Assert.False((await Run(host, Make.Step("chat.header.show", ("text", "hi"), ("animation", "slide in"), ("from", "sideways")))).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Comes in is from below, from above, from the left, from the right, not \"sideways\""));
        Assert.Null(host.Header.View().Takeover);

        // Letters is only for typewriter: a fade does not read it.
        Assert.True((await Run(host, Make.Step("chat.header.show", ("text", "hi"), ("animation", "fade"), ("letters", "500")))).Success);
        Assert.Equal("hi", host.Header.View().Takeover!.Text);
    }

    [Fact]
    public async Task A_scroll_that_ends_after_its_passes_ends_when_the_chat_window_says_it_has_gone_by()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);

        // For (seconds) is not used, so a leftover value there does not stop it.
        Assert.True((await Run(host,
            Make.Step("chat.header.show", ("text", "Ava raided!"), ("animation", "scroll across"), ("scrollEnds", "after 2 passes"), ("seconds", "2")),
            Make.Step("chat.header.show", ("text", "next"), ("seconds", "5")))).Success);
        var scroll = host.Header.View().Takeover!;
        Assert.Equal(2, scroll.Motion.Passes);
        Assert.True(scroll.Length > TimeSpan.FromSeconds(2));

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("Ava raided!", host.Header.View().Takeover!.Text);   // still scrolling

        // The Chat window says it went by twice: the next one shows, and no done trigger fires.
        var done = 0;
        using var sub = host.Bus.Subscribe("t", (e, _) => { if (e.Type == ChatHeader.DoneType) done++; return Task.CompletedTask; });
        Assert.True(host.Header.Played(scroll.Id));
        Assert.Equal("next", host.Header.View().Takeover!.Text);
        Assert.False(host.Header.Played(scroll.Id));                       // already gone
        Assert.False(host.Header.Played(host.Header.View().Takeover!.Id)); // not a scroll by passes: only its time ends it
        Assert.Equal(0, done);

        // With no Chat window open to say so, it ends on its own at the latest.
        host.Header.ClearTakeovers();
        host.Header.TakeOver("alone", TimeSpan.FromSeconds(10), animation: HeaderAnimations.Scroll, motion: new HeaderMotionOptions { Passes = 1, ScrollSpeed = 400 });
        var alone = host.Header.View().Takeover!;
        Assert.Equal(new HeaderMotionOptions { Passes = 1, ScrollSpeed = 400 }.LongestScroll("alone"), alone.Length);
        time.Advance(alone.Length + TimeSpan.FromSeconds(1));
        Assert.Null(host.Header.View().Takeover);

        // A reminder stays after its passes: the window only stops scrolling it.
        var reminder = host.Header.TakeOver("Stretch", null, animation: HeaderAnimations.Scroll, motion: new HeaderMotionOptions { Passes = 1 });
        Assert.False(host.Header.Played(reminder));
        Assert.Equal("Stretch", host.Header.View().Takeover!.Text);
    }

    [Fact]
    public async Task The_chat_window_ends_a_scroll_through_its_played_command()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var id = host.Header.TakeOver("by", TimeSpan.FromSeconds(30), animation: HeaderAnimations.Scroll, motion: new HeaderMotionOptions { Passes = 1 });
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.HeaderTakenOver);
            chat.HeaderPlayed.Execute(id);
            await PresentationTests.Until(() => !chat.HeaderTakenOver);
        }
    }

    [Fact]
    public void The_step_editor_shows_only_the_settings_of_the_animation_picked()
    {
        var dlg = new StepEditorDialog(Catalog.Step("chat.header.show")!, new Step { Kind = "chat.header.show" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);
        string[] Shown() => dlg.Fields.Where(f => f.IsShown).Select(f => f.Spec.Name).Where(n => n is "speed" or "from" or "bounce" or "letters" or "cursor" or "scrollSpeed" or "scrollWay" or "scrollEnds" or "seconds").ToArray();

        Assert.Equal(new[] { "seconds", "speed", "from" }, Shown());   // slide in is the default
        F("animation").Value = "pop";
        Assert.Equal(new[] { "seconds", "speed", "bounce" }, Shown());
        F("animation").Value = "typewriter";
        Assert.Equal(new[] { "seconds", "letters", "cursor" }, Shown());
        F("animation").Value = "none";
        Assert.Equal(new[] { "seconds" }, Shown());

        // Ending after passes hides For (seconds), only while scroll across is picked.
        F("animation").Value = "scroll across";
        Assert.Equal(new[] { "seconds", "scrollSpeed", "scrollWay", "scrollEnds" }, Shown());
        F("scrollEnds").Value = "after 1 pass";
        Assert.Equal(new[] { "scrollSpeed", "scrollWay", "scrollEnds" }, Shown());
        F("animation").Value = "fade";
        Assert.Equal(new[] { "seconds", "speed" }, Shown());
        F("untilDone").Value = "true";
        Assert.Equal(new[] { "speed" }, Shown());
    }
}
