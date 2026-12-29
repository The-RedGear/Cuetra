using Cuetra.Core.Goals;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Every editor with an icon or a color shows them on one row at the top, with one Change button that
/// opens the shared Icon and color window. Steps too, where {x} turns both into %variable% boxes.
/// </summary>
public class IconColorRowTests
{
    [Fact]
    public async Task Change_opens_the_shared_window_with_the_editors_own_choices_and_keeps_what_you_pick()
    {
        var (session, _, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;

            // A reward always has an icon, so the window has no No icon choice either.
            var reward = new RewardEditorDialog(host, null, ui);
            ui.Answers.Enqueue(dlg =>
            {
                var look = Assert.IsType<LookDialog>(dlg);
                Assert.Equal(("Icon and color", "New reward"), (look.Title, look.PreviewName));
                Assert.DoesNotContain(look.ShownIcons, i => i.Id.Length == 0);
                look.Icon = "heart";
                look.Color = "#4CC38A";
                look.Ok.Execute(null);
            });
            reward.ChangeLook.Execute(null);
            Assert.Equal(("heart", "#4CC38A"), (reward.Icon, reward.Color));
            Assert.Equal("Heart icon, Green", reward.LookSummary);

            // Closing the window without saving changes nothing.
            ui.Answers.Enqueue(dlg => ((LookDialog)dlg).Icon = "bell");
            reward.ChangeLook.Execute(null);
            Assert.Equal("heart", reward.Icon);

            // A goal's usual icon is the first choice, and what the empty icon shows.
            var goal = new GoalEditorDialog(host, null, GoalType.Followers, ui);
            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                Assert.Equal("The usual icon", look.ShownIcons[0].Name);
                Assert.Equal(goal.IconImage.Glyph, look.IconImage.Glyph);
                look.Icon = "star";
                look.Ok.Execute(null);
            });
            goal.ChangeLook.Execute(null);
            Assert.Equal("star", goal.Icon);

            // Power-ups only have a color: the row and the window say Color, and the summary has no icon part.
            var power = new PowerUpEditorDialog(host, null, ui);
            Assert.Equal(("Color", "Change color"), (power.LookTitle, power.ChangeLookName));
            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                Assert.True(look.ColorOnly);
                Assert.Equal("Color", look.Title);
                look.Color = "#4CC38A";
                look.Ok.Execute(null);
            });
            power.ChangeLook.Execute(null);
            Assert.Equal(("#4CC38A", "Green"), (power.Color, power.LookSummary));

            // A voice works the same way.
            var voice = new VoiceEditorDialog(host, null, ui) { Name = "Bot" };
            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                Assert.Equal("Bot", look.PreviewName);
                look.Icon = "mic";
                look.Ok.Execute(null);
            });
            voice.ChangeLook.Execute(null);
            Assert.Equal("mic", voice.Icon);
        }
    }

    [Fact]
    public async Task A_steps_icon_and_color_share_one_row_at_the_top_and_x_makes_both_variables()
    {
        var (session, _, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var none = Array.Empty<string>();
            var step = new Step { Kind = "chat.header.show", Args = { ["text"] = "Hydrate!" } };
            var e = new StepEditorDialog(Catalog.Step("chat.header.show"), step, new EditorChoices(none, none, none), host.Steps, isNew: false, ui)
            {
                Icons = host.Icons,
                Iconify = host.Iconify,
            };

            var row = Assert.IsType<FieldLookRow>(e.Rows[0]);
            Assert.Equal(new[] { "icon", "color" }, row.Fields.Select(f => f.Spec.Name));
            Assert.DoesNotContain(e.Rows.Skip(1).OfType<FieldRow>().SelectMany(r => r.Fields), f => f.IsLook);
            Assert.Equal(("Icon and color", "No icon, Accent color"), (row.LookTitle, row.LookSummary));
            Assert.True(row.IsBare);

            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                look.Icon = "bell";
                look.Color = "#4CC38A";
                look.Ok.Execute(null);
            });
            row.ChangeLook!.Execute(null);
            Assert.Equal("Bell icon, Green", row.LookSummary);
            Assert.False(row.IsBare);

            // {x}: both settings become boxes for %variables%, and back to the row.
            row.UseVariable = true;
            Assert.All(row.Fields, f => Assert.True(f.UseVariable));
            row.Fields[0].Value = "%icon%";
            row.UseVariable = false;
            Assert.All(row.Fields, f => Assert.False(f.UseVariable));
        }
    }
}
