using Cuetra.Core.Timers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Folding rebuilds a list with new category and folder lines. The window finds the line that was clicked
/// again by its fold key, to turn its arrow and settle in what appeared, so the key must survive a rebuild
/// and never be shared by two lines.
/// </summary>
public class FoldRowTests
{
    static TimerDefinition Timer(string id, string? group = null, string? folder = null) =>
        new() { Id = id, Name = id, Mode = TimerMode.Countdown, DurationSeconds = 60, Group = group, Folder = folder };

    static string[] Keys(IEnumerable<object> rows) => rows.OfType<IFoldRow>().Select(r => r.FoldKey).ToArray();

    [Fact]
    public async Task A_category_or_folder_keeps_its_fold_key_after_folding_and_no_two_lines_share_one()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Timers.Upsert(Timer("a", "Breaks", "Reminders"));
            session.Host.Timers.Upsert(Timer("b", "Reminders"));   // a category with the same name as the folder
            session.Host.Timers.Upsert(Timer("c"));
            var page = shell.Timers;
            var before = Keys(page.List.Rows);
            Assert.Equal(before.Length, before.Distinct().Count());

            var folder = page.List.Rows.OfType<ListFolderRow>().Single(f => f.Name == "Reminders");
            folder.Toggle.Execute(null);
            var after = page.List.Rows.OfType<ListFolderRow>().Single(f => f.Name == "Reminders");
            Assert.NotSame(folder, after);                                  // the line is new after the rebuild
            Assert.Equal(((IFoldRow)folder).FoldKey, ((IFoldRow)after).FoldKey);
            Assert.True(((IFoldRow)after).IsCollapsed);
            Assert.Equal(before, Keys(page.List.Rows));                    // folding a folder hides rows, not lines
        }
    }

    [Fact]
    public async Task Recipe_categories_and_folders_have_fold_keys_too()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var keys = Keys(shell.Recipes.Rows);
            Assert.NotEmpty(keys);
            Assert.Equal(keys.Length, keys.Distinct().Count());
            var header = shell.Recipes.Rows.OfType<RecipeGroupRow>().First();
            header.Toggle.Execute(null);
            var again = shell.Recipes.Rows.OfType<RecipeGroupRow>().Single(h => h.Key == header.Key);
            Assert.Equal(((IFoldRow)header).FoldKey, ((IFoldRow)again).FoldKey);
            Assert.True(again.IsCollapsed);
        }
    }
}
