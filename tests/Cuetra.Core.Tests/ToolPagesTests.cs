using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class ToolPagesTests
{
    [Fact]
    public async Task Simulate_reports_what_ran_what_skipped_and_what_it_did()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var sim = shell.Simulate;
            sim.Presets.Single(p => p.Title == "!hello from a viewer").Apply();
            await sim.Fire.ExecuteAsync();

            var hello = sim.Results.Single(r => r.Recipe == "Say hello");
            Assert.Equal("Completed", hello.Outcome);
            Assert.Contains(hello.Output, o => o.Contains("Hi Tester, welcome in!"));
            Assert.Contains(sim.Results, r => r.Recipe == "Earn Cog Coins for chatting");
            Assert.Contains("Simulated: nothing was posted", sim.Summary);
            Assert.Contains(shell.Chat.Messages, m => m.Text == "!hello" && m.IsSimulated);

            sim.Kind = "Chat message";
            sim.User = "Rando";
            sim.Message = "!brb";
            sim.IsMod = false;
            await sim.Fire.ExecuteAsync();
            var skip = sim.Results.Single(r => r.Recipe == "Start the BRB countdown");
            Assert.Equal("Skipped", skip.Outcome);
            Assert.Contains("needs role moderator", skip.Detail);

            sim.Presets.Single(p => p.Title == "BRB countdown finished").Apply();
            Assert.True(sim.IsTimer);
            await sim.Fire.ExecuteAsync();
            Assert.Contains(sim.Results.Single(r => r.Recipe == "BRB countdown finished").Output, o => o.Contains("And we're back!"));

            sim.Kind = "Gift sub";
            await sim.Fire.ExecuteAsync();
            Assert.Contains("no recipe reacts to this", sim.Summary);
        }
    }

    [Fact]
    public async Task Simulate_raid_carries_the_viewer_count()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var sim = shell.Simulate;
            sim.Presets.Single(p => p.Title == "Raid with 25 viewers").Apply();
            await sim.Fire.ExecuteAsync();
            Assert.Contains(sim.Results.Single(r => r.Recipe == "Thank raiders").Output, o => o.Contains("with 25 viewers"));
        }
    }

    [Fact]
    public async Task User_data_page_shows_files_and_never_secrets()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.UserData;
            Assert.Equal("Recipes", page.Folder!.Name);
            page.File = page.Files.Single(f => f.Name == "chat-commands.json");
            Assert.Contains("!hello", page.Preview);

            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "1"), "cogCoins", 3, "first", "a");
            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "1"), "cogCoins", 4, "second", "a");
            page.Folder = page.Folders.Single(f => f.Name == "Currencies");
            page.File = page.Files.Single(f => f.Name == "ledger.jsonl");
            Assert.True(page.Preview.IndexOf("second") < page.Preview.IndexOf("first"), "newest first");

            session.Host.Secrets.Save("twitch-account", "super secret token");
            page.Folder = page.Folders.Single(f => f.Name == "Secrets");
            page.File = page.Files.Single(f => f.Name == "twitch-account.secret");
            Assert.Equal("", page.Preview);
            Assert.Contains("never shows it", page.PreviewNote);

            shell.Save.Execute(null);
            page.Folder = page.Folders.Single(f => f.Name == "Backups");
            Assert.Contains(page.Files, f => f.Name.StartsWith("Manual") && f.Name.EndsWith(".zip"));
            page.File = page.Files.First(f => f.Name.EndsWith(".zip"));
            Assert.Contains("Recipes/chat-commands.json", page.Preview);
            Assert.DoesNotContain("Secrets", page.Preview);
            Assert.Contains("Saved at", shell.Toast);
        }
    }

    [Fact]
    public async Task Console_runs_commands_and_streams_events()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var console = (ConsoleViewModel)shell.BottomNav.Single().Children.Single(c => c.Title == "Console").Page;
            console.Input = "help";
            await console.Execute.ExecuteAsync();
            Assert.Contains(console.Lines, l => l.Kind == "result" && l.Text.Contains("timer start|pause|reset"));

            console.Input = "sim Gear !hello";
            await console.Execute.ExecuteAsync();
            await Until(() => console.Lines.Any(l => l.Kind == "event" && l.Text.Contains("twitch/chat.message from gear: !hello")));
            Assert.Contains(console.Lines, l => l.Text.Contains("Hi Gear, welcome in!"));
            Assert.Equal("", console.Input);

            console.PreviousCommand.Execute(null);
            Assert.Equal("sim Gear !hello", console.Input);
        }
    }

    [Fact]
    public async Task Export_as_text_then_import_it_back()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            shell.OpenExport.Execute(null);
            Assert.Same(shell.Export, shell.Current);
            shell.Export.None.Execute(null);
            shell.Export.Items.Single(i => i.Kind == "Recipe" && i.Id == "top").Picked = true;
            shell.Export.CopyText.Execute(null);
            Assert.StartsWith("CUETRA1:", ui.Clipboard);

            Make.RemoveRecipe(d.Paths, "top");
            shell.Reload.Execute(null);
            Assert.Null(session.Host.Runtime.Find("top"));
            Assert.StartsWith("Reloaded 9 recipe(s)", shell.Toast);

            shell.OpenImport.Execute(null);
            shell.Import.PasteText.Execute(null);
            Assert.True(shell.Import.HasPackage);
            Assert.Equal("New", shell.Import.Rows.Single().Status);
            shell.Import.DoImport.Execute(null);
            Assert.Contains("1 added", shell.Import.Message);
            Assert.NotNull(session.Host.Runtime.Find("top"));

            shell.Import.Pasted = "nonsense";
            shell.Import.LoadPasted.Execute(null);
            Assert.Contains("not a Cuetra import string", shell.Import.Message);
            Assert.False(shell.Import.HasPackage);
        }
    }

    [Fact]
    public async Task Export_to_a_file()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            ui.NextSavePath = Path.Combine(d.Paths.Root, "pack.cuetra");
            shell.Export.Refresh();
            shell.Export.SaveFile.Execute(null);
            Assert.True(File.Exists(ui.NextSavePath));
            Assert.Contains("Saved", shell.Export.Message);

            ui.NextOpenPath = ui.NextSavePath;
            shell.Import.OpenFile.Execute(null);
            Assert.True(shell.Import.Rows.Count > 5);
            Assert.All(shell.Import.Rows, r => Assert.Equal("You have this, kept as is", r.Status));
        }
    }

    [Fact]
    public async Task Timers_page_makes_a_schedule()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Timers;
            string? firstTry = null;
            ui.Answers.Enqueue(dlg =>
            {
                var editor = (TimerEditorDialog)dlg;
                Assert.True(editor.IsSchedule);
                editor.Name = "Drop";
                editor.At = "lunchtime";
                editor.Ok.Execute(null);
                firstTry = editor.Error;
                editor.At = "7:30 pm";
                editor.Days.Single(x => x.Day == DayOfWeek.Friday).On = true;
                editor.Ok.Execute(null);
            });
            Assert.Equal("drop", page.NewTimer(TimerMode.Schedule));
            Assert.Contains("not a time of day", firstTry);
            Assert.Null(page.Error);
            var row = page.Items.Single(t => t.Name == "Drop");
            Assert.Equal("Fri at 7:30 PM", row.Length);
            Assert.Equal("On", row.State);
            Assert.StartsWith("in ", row.Display);
            Assert.Equal("Turn off", row.PauseTip);

            page.Pause.Execute(row);
            row = page.Items.Single(t => t.Name == "Drop");
            Assert.Equal("Off", row.State);
            Assert.Equal(TimerState.Stopped, session.Host.Timers.Get("drop")!.State);
        }
    }

    [Fact]
    public async Task Twitch_page_explains_a_missing_client_id_and_saves_with_Save()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var tw = shell.Twitch;
            Assert.False(tw.Streamer.SignedIn);
            Assert.Equal("Recipes cannot speak in chat until you sign in.", tw.SpeaksAs);
            if (string.IsNullOrEmpty(Cuetra.Twitch.TwitchApp.ClientId))
            {
                Assert.True(tw.NeedsClientId);
                tw.Bot.SignIn.Execute(null);
                await Until(() => tw.Message is not null);
                Assert.Contains("no Twitch app built in", tw.Message);
                Assert.True(tw.ShowAdvanced);
                Assert.False(tw.IsSigningIn);
            }

            tw.Channel = "https://twitch.tv/TheRedGear";
            tw.BotLogins = "mybot, other";
            shell.Save.Execute(null); // the top-bar Save writes edits still sitting in pages
            Assert.Equal("theredgear", session.Twitch.Settings.Channel);
            Assert.Equal(new[] { "mybot", "other" }, session.Twitch.Settings.BotLogins);
            Assert.Equal("theredgear", tw.Channel);
        }
    }
}
