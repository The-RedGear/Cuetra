using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Step and trigger editors keep their long help behind ? icons, so they open on the settings.</summary>
public sealed class StepHelpTests
{
    [Fact]
    public void The_step_description_sits_behind_the_titles_question_mark_and_each_hint_behind_its_fields()
    {
        var info = Catalog.Step("tts.speak")!;
        var dlg = new StepEditorDialog(info, new Step { Kind = "tts.speak" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(), isNew: true);
        Assert.Equal(info.Description, dlg.HelpTip);

        var text = dlg.Fields.Single(f => f.Spec.Name == "text");
        Assert.True(text.HasHelpTip);
        Assert.False(text.HelpInline);
        Assert.Contains("1000 characters", text.HelpText);

        // A dialog with nothing to explain has no ?.
        Assert.Null(new ConfirmDialog("Delete", "Delete it?", "Delete").HelpTip);
    }

    [Fact]
    public void Live_help_like_a_folders_sound_count_stays_under_the_box()
    {
        var dlg = new StepEditorDialog(Catalog.Step("sound.play")!, new Step { Kind = "sound.play" }, new EditorChoices([], [], []), StepRegistry.CreateDefault(),
            isNew: true, new PresentationTests.FakeShell());
        var folder = dlg.Fields.Single(f => f.Spec.Name == "folder");
        Assert.True(folder.HelpInline);
        Assert.False(folder.HasHelpTip);
        var file = dlg.Fields.Single(f => f.Spec.Name == "path");
        Assert.False(file.HelpInline);
    }

    [Fact]
    public void A_trigger_editor_keeps_its_description_behind_the_question_mark()
    {
        var info = Catalog.Triggers.First(t => t.Description.Length > 0);
        var dlg = new TriggerEditorDialog(info.Create(), info, new EditorChoices([], [], []), isNew: true);
        Assert.Equal(info.Description, dlg.HelpTip);
    }
}
