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
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                e.FindIcons.Execute(null);
                Assert.Contains("https://icones.js.org/", ui.Opened);

                e.ImportSvg = "not svg";
                e.ImportIcon.Execute(null);
                Assert.Contains("<svg", e.ImportError);

                e.ImportName = "Triangle";
                e.ImportSvg = Svg;
                e.ImportIcon.Execute(null);
                Assert.Null(e.ImportError);
                Assert.Equal("custom:triangle", e.Icon);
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
            Assert.Equal("custom:triangle", r.Icon);
            Assert.Equal("#3BA7FF", r.Color);
            Assert.True(r.AlwaysRun && r.Random && r.Concurrent && r.ExcludeFromHistory);
            Assert.NotNull(shell.Recipes.Items.Single(x => x.Id == "hello").Image.Custom);
        }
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
