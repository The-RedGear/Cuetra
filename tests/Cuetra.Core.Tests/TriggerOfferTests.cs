using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Triggers Cuetra does not receive live yet are not offered anywhere, and come back once they work.</summary>
public class TriggerOfferTests
{
    static IEnumerable<MenuEntry> All(IEnumerable<MenuEntry> menu) => menu.SelectMany(e => All(e.Children ?? []).Prepend(e));

    [Fact]
    public async Task Triggers_that_do_not_work_live_are_not_offered_but_a_recipe_that_has_one_still_opens()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var later = Catalog.Triggers.First(t => !t.Live && t.Kind == TriggerKind.Event);
            var live = Catalog.Triggers.First(t => t.Live && t.Kind == TriggerKind.Event && t.Title != later.Title);

            var picked = new List<TriggerInfo>();
            var add = shell.Recipes.TriggerAddMenu(picked.Add);
            var lines = All(add).Where(e => e.Children is null && e.Command is not null).ToList();
            Assert.Contains(lines, e => e.Header == live.Title);
            Assert.DoesNotContain(lines, e => e.Header.Contains("simulate only"));
            foreach (var e in lines.Where(e => e.Header == later.Title)) { e.Command!.Execute(null); }
            Assert.DoesNotContain(picked, t => !t.Live);

            // Search leaves them out too.
            var search = add.SearchFor(later.Title);
            foreach (var e in search.Where(e => e.Command is not null)) e.Command!.Execute(null);
            Assert.DoesNotContain(picked, t => !t.Live);

            // An imported recipe that uses one still opens, and the editor says it does not work live yet.
            var t = later.Create();
            var editor = new TriggerEditorDialog(t, later, new EditorChoices([], [], []), isNew: false);
            Assert.Equal((later.Title, "Does not work live yet"), (editor.SelectedEvent!.Label, editor.SelectedEvent.Where));
            Assert.DoesNotContain(editor.EventChoices.Skip(1), c => Catalog.Triggers.Any(x => !x.Live && x.Type == c.Type && !Catalog.Triggers.Any(y => y.Live && y.Type == c.Type)));
        }
    }
}
