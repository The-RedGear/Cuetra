using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class EditorDialogTests
{
    const string Svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path fill="currentColor" d="M12 2L2 22h20z"/></svg>""";

    [Fact]
    public async Task Editor_imports_an_icon_and_saves_the_new_options()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            session.Host.Iconify = new Core.Icons.IconifyClient(new HttpClient(new FakeIconify()));
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                e.FindIcons.Execute(null);
                Assert.Contains("https://icones.js.org/", ui.Opened);

                void Import(string text) { e.ImportInput = text; e.ImportIcon.ExecuteAsync().GetAwaiter().GetResult(); }

                Import("not an icon");
                Assert.Contains("not an icon code", e.ImportError);

                Import("mdi:nope");                  // the fake Iconify knows only mdi:triangle
                Assert.Contains("no icon called mdi:nope", e.ImportError);

                Import("https://icones.js.org/collection/mdi?icon=mdi:triangle");
                Assert.Null(e.ImportError);
                Assert.Equal("custom:mdi-triangle", e.Icon);
                Assert.Equal("", e.ImportInput);
                Assert.True(e.SelectedIcon!.IsCustom);
                Assert.NotNull(e.IconImage.Custom);

                e.Color = "3BA7FF";          // the # is optional
                e.AlwaysRun = true;
                e.Random = true;
                e.Concurrent = true;
                e.ExcludeFromHistory = true;
                e.Ok.Execute(null);
                Assert.True(e.Accepted);
            });
            shell.Recipes.EditRecipe(shell.Recipes.Items.Single(r => r.Id == "hello"));

            var r = session.Host.Runtime.Find("hello")!;
            Assert.Equal("custom:mdi-triangle", r.Icon);
            Assert.Equal("#3BA7FF", r.Color);
            Assert.True(r.AlwaysRun && r.Random && r.Concurrent && r.ExcludeFromHistory);
            Assert.NotNull(shell.Recipes.Items.Single(x => x.Id == "hello").Image.Custom);
        }
    }

    /// <summary>Answers like api.iconify.design: SVG for mdi/triangle, 404 for anything else.</summary>
    sealed class FakeIconify : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/mdi/triangle.svg"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Svg) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("404") });
    }

    [Fact]
    public async Task Browse_adds_an_svg_file_and_pasted_svg_still_works()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var file = Path.Combine(d.Paths.Root, "My Sword.svg");
            File.WriteAllText(file, Svg);
            ui.NextOpenPath = file;
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                e.BrowseIcon.Execute(null);
                Assert.Equal("custom:my-sword", e.Icon);

                e.ImportInput = Svg;
                e.ImportIcon.ExecuteAsync().GetAwaiter().GetResult();
                Assert.Equal("custom:icon-1", e.Icon);

                // Picking a color with the sliders writes the hex; typing a hex moves the sliders.
                e.Hue = 0; e.Saturation = 100; e.Brightness = 100;
                Assert.Equal("#FF0000", e.Color);
                e.Color = "#3BA7FF";
                Assert.InRange(e.Hue, 205, 207);
                e.Cancel.Execute(null);
            });
            shell.Recipes.EditRecipe(shell.Recipes.Items.First());
            Assert.NotNull(session.Host.Icons.Get("my-sword"));
        }
    }

    [Fact]
    public void Icon_codes_are_read_from_codes_and_links()
    {
        Assert.Equal(("mdi", "cog"), Core.Icons.IconifyClient.ParseCode(" mdi:cog "));
        Assert.Equal(("material-symbols", "home-outline"), Core.Icons.IconifyClient.ParseCode("material-symbols/home-outline"));
        Assert.Equal(("ph", "sword-bold"), Core.Icons.IconifyClient.ParseCode("https://icones.js.org/collection/ph?icon=ph:sword-bold"));
        Assert.Null(Core.Icons.IconifyClient.ParseCode("cog"));
        Assert.Null(Core.Icons.IconifyClient.ParseCode("mdi:co g"));
    }

    [Fact]
    public async Task Imported_icons_can_be_deleted_from_the_picker()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            session.Host.Icons.Import("tri", Svg);
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                var choice = e.Icons.Single(i => i.Id == "custom:tri");
                Assert.Null(e.MenuFor(e.Icons.First()));      // built-in icons have no menu
                e.MenuFor(choice)!.Click("Delete icon tri");
                Assert.DoesNotContain(e.Icons, i => i.Id == "custom:tri");
                e.Cancel.Execute(null);
            });
            shell.Recipes.EditRecipe(shell.Recipes.Items.First());
            Assert.Null(session.Host.Icons.Get("tri"));
        }
    }

    [Fact]
    public async Task Bulk_queue_controls_hold_then_release_a_recipe()
    {
        var (session, shell, _, d) = await Open();
        using (d) await using (session)
        {
            var queues = (QueuesViewModel)shell.Nav.Single(n => n.Title == "Recipes & Queues").Children.Single(c => c.Title == "Queues").Page;
            var runtime = session.Host.Runtime;
            queues.PauseAll.Execute(null);
            Assert.True(runtime.IsPaused("default"));
            Assert.True(runtime.IsPaused("alerts"));
            var waiting = runtime.RunAsync("hello", simulated: true);
            Assert.False(waiting.IsCompleted);
            queues.MenuFor(queues.Items.First())!.Click("Resume all queues");
            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(runtime.PausedQueues);
            queues.MenuFor(queues.Items.First())!.Click("Pause all queues");
            Assert.True(runtime.IsPaused("alerts"));
            queues.ResumeAll.Execute(null);
            Assert.Empty(runtime.PausedQueues);
        }
    }

    [Fact]
    public async Task Recipe_menu_has_the_streamer_bot_options_and_queues_pause()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var row = shell.Recipes.Items.Single(r => r.Id == "hello");
            foreach (var option in new[] { "Always Run", "Random", "Concurrent", "Exclude from History" })
            {
                shell.Recipes.Items.Single(r => r.Id == "hello").BuildMenu().Click(option);
            }
            var r = session.Host.Runtime.Find("hello")!;
            Assert.True(r.AlwaysRun && r.Random && r.Concurrent && r.ExcludeFromHistory);

            var queues = (QueuesViewModel)shell.Nav.Single(n => n.Title == "Recipes & Queues").Children.Single(c => c.Title == "Queues").Page;
            await session.Host.Runtime.RunAsync("hello", simulated: true);
            await Until(() => queues.Items.Any(q => q.Name == "default"));
            queues.MenuFor(queues.Items.Single(q => q.Name == "default"))!.Click("Pause");
            Assert.True(session.Host.Runtime.IsPaused("default"));
            await Until(() => queues.Items.Single(q => q.Name == "default").Paused);
            queues.MenuFor(queues.Items.Single(q => q.Name == "default"))!.Click("Resume");
            Assert.False(session.Host.Runtime.IsPaused("default"));
        }
    }
}
