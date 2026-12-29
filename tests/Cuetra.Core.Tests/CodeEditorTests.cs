using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The code editor for Run Python: opening, checking as you type, testing, saving. Uses the real Python.</summary>
public class CodeEditorTests
{
    static CodeEditorDialog Editor(AppSession session, string code, Func<string, CancellationToken, Task<CodeProblem?>>? check = null)
    {
        var step = new Step { Kind = "code.python" };
        step.Args["code"] = code;
        return new CodeEditorDialog(PythonStep.Info, step, session.Host.Runtime.Find("hello")!, session.Host.Steps, session.Host.Runtime,
            session.Host.Paths.Root, isNew: false, check) { CheckDelay = TimeSpan.Zero };
    }

    [Fact]
    public async Task Add_Run_Python_opens_the_code_editor_and_saves_the_code()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");

            CodeEditorDialog? editor = null;
            var inserted = new List<string>();
            ui.Answers.Enqueue(dlg =>
            {
                editor = (CodeEditorDialog)dlg;
                editor.InsertRequested += inserted.Add;
                // The side panel offers this recipe's variables (a chat command gives %user%) and Cuetra's helpers.
                editor.Insert.Execute(editor.Variables.First(v => v.Label == "user"));
                editor.Insert.Execute(editor.Helpers.First(h => h.Label == "cuetra.say(text)"));
                // Empty code is refused with the step's own message.
                editor.Ok.Execute(null);
                Assert.Equal("Run Python: write some code.", editor.Error);
                editor.Code = "cuetra.say('hi ' + args['user'])";
                editor.Timeout = "20";
                editor.Ok.Execute(null);
            });
            page.StepListMenu().Click("Add", "Code", "Run Python");

            Assert.Equal(new[] { "args[\"user\"]", "cuetra.say(\"\")" }, inserted);
            Assert.Equal("Add step: Code > Run Python", editor!.Title);
            var saved = session.Host.Runtime.Find("hello")!.Steps.Last();
            Assert.Equal("code.python", saved.Kind);
            Assert.Equal("cuetra.say('hi ' + args['user'])", saved.Arg("code"));
            Assert.Equal("20", saved.Arg("timeout"));
            // The step list shows one line, never the whole script.
            Assert.Equal("1 line", page.Steps.Last().Summary);
            Assert.Equal("Wheel spin   (3 lines)", RecipesViewModel.CodeSummary(" Wheel spin ", "# Thanks\n\nx = 1\r\nprint(x)\n"));
            Assert.Equal("no code yet", RecipesViewModel.CodeSummary(null, "  \n"));

            // Editing it opens the code editor again, with the code in it.
            page.Selected = page.Items.Single(r => r.Id == "hello");
            ui.Answers.Enqueue(dlg => { Assert.Equal("cuetra.say('hi ' + args['user'])", ((CodeEditorDialog)dlg).Code); dlg.Cancel.Execute(null); });
            page.Steps.Last().EditCommand.Execute(null);
        }
    }

    [Fact]
    public async Task Mistakes_are_found_as_you_type_and_marked_on_their_line()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var editor = Editor(session, "x = 1");
            editor.Code = "x = 1\nif x > 0\n    print(x)";
            await Until(() => editor.Problem is not null);
            Assert.Equal(2, editor.Problem!.Line);
            Assert.StartsWith("SyntaxError", editor.Problem.Message);
            Assert.Equal("Log (1 problem)", editor.LogTab);

            editor.Code = "x = 1\nif x > 0:\n    print(x)";
            await Until(() => editor.Problem is null && editor.CheckState == "No problems found.");
            Assert.Equal("Log", editor.LogTab);
        }
    }

    [Fact]
    public async Task Check_finds_the_line_without_running_the_code()
    {
        Assert.Null(await PythonCheck.RunAsync("print('fine')"));
        // Checking never runs it: this would hang for a minute if it did.
        Assert.Null(await PythonCheck.RunAsync("import time\ntime.sleep(60)"));
        var problem = await PythonCheck.RunAsync("a = 1\nb = (2\nc = 3");
        Assert.NotNull(problem);
        Assert.Equal(2, problem!.Line);
        Assert.Equal("Line 2: " + problem.Message, problem.Text);
        await Assert.ThrowsAsync<Cuetra.Core.Recipes.StepException>(() => PythonCheck.RunAsync("x", () => null));
    }

    [Fact]
    public async Task Test_runs_the_unsaved_code_simulated_and_shows_what_it_printed()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var chat = new FakeConnection();
            session.Host.Chat.Register(chat);
            var before = session.Host.Runtime.Find("hello")!.Steps.Count;
            // No sample values to fill in: every variable this recipe's trigger gives has one, like Simulate.
            var editor = Editor(session, "print('user:', args['user'], 'userName' in args)\ncuetra.say('hello chat')\nprint('test run' if cuetra.simulated else 'live')");
            await editor.TestAsync();

            Assert.Equal(new[] { "user: tester True", "test run" }, editor.Output);
            Assert.False(editor.TestFailed);
            Assert.StartsWith("Test run finished in", editor.TestSummary);
            Assert.Equal("Log", editor.Tab);
            Assert.Empty(chat.Sent);
            Assert.Equal(before, session.Host.Runtime.Find("hello")!.Steps.Count);
            Assert.DoesNotContain(session.Host.Runtime.History.Recent(), r => r.RecipeName == "Say hello");

            // A crash shows in Test and marks its line.
            editor.Code = "a = 1\nb = a + nope";
            await editor.TestAsync();
            Assert.True(editor.TestFailed);
            Assert.Equal(2, editor.Problem!.Line);
            Assert.Contains("NameError", editor.Output.Last());
        }
    }

    [Fact]
    public async Task Save_puts_the_code_in_the_recipe_and_keeps_the_editor_open()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            List<Step> Steps() => session.Host.Runtime.Find("hello")!.Steps;
            var before = Steps().Count;

            ui.Answers.Enqueue(dlg =>
            {
                var editor = (CodeEditorDialog)dlg;
                editor.Code = "print(1)";
                editor.Name = "Wheel spin";
                editor.Save.Execute(null);
                // Saved while still open: the new step is in the recipe, once.
                Assert.Equal(before + 1, Steps().Count);
                Assert.Equal("print(1)", Steps().Last().Arg("code"));
                Assert.StartsWith("Saved at", editor.Status);
                editor.Code = "print(2)";
                editor.Save.Execute(null);
                Assert.Equal(before + 1, Steps().Count);
                editor.Code = "print(3)";
                editor.Ok.Execute(null);
            });
            page.StepListMenu().Click("Add", "Code", "Run Python");
            Assert.Equal(before + 1, Steps().Count);
            Assert.Equal("print(3)", Steps().Last().Arg("code"));
            Assert.Equal("Wheel spin", Steps().Last().Arg("name"));
            Assert.Equal("Wheel spin   (1 line)", page.Steps.Last().Summary);

            // Saved, then cancelled: what was saved stays. Edits inside a branch land in that branch.
            page.Selected = page.Items.Single(r => r.Id == "hello");
            ui.Answers.Enqueue(dlg => { var e = (CodeEditorDialog)dlg; e.Code = "print(4)"; e.Save.Execute(null); e.Code = "print(5)"; e.Cancel.Execute(null); });
            page.Steps.Last().EditCommand.Execute(null);
            Assert.Equal("print(4)", Steps().Last().Arg("code"));
            Assert.Equal(before + 1, Steps().Count);
        }
    }

    [Fact]
    public async Task Code_inside_a_branch_saves_into_that_branch()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            ui.Answers.Enqueue(dlg => { var e = (StepEditorDialog)dlg; e.Fields.Single(f => f.Spec.Name == "left").Value = "1"; e.Fields.Single(f => f.Spec.Name == "right").Value = "1"; e.Ok.Execute(null); });
            page.StepListMenu().Click("Add", "Flow", "If / else");
            var then = page.Steps.First(s => s.IsBranch && s.Branch == "then");
            ui.Answers.Enqueue(dlg => { var e = (CodeEditorDialog)dlg; e.Code = "print('in then')"; e.Save.Execute(null); e.Code = "print('saved twice')"; e.Ok.Execute(null); });
            then.BuildMenu().Click("Add", "Code", "Run Python");
            var branch = session.Host.Runtime.Find("hello")!.Steps.Last().Then!;
            Assert.Equal("print('saved twice')", Assert.Single(branch).Arg("code"));
        }
    }

    [Fact]
    public void The_namespaces_listed_under_References_are_the_ones_the_CSharp_runner_gives()
    {
        Assert.Equal(Cuetra.Scripting.Worker.Compiler.Usings, CSharpWorker.Namespaces);
        var real = typeof(Cuetra.Scripting.CphMethods).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Distinct().OrderBy(n => n).ToList();
        Assert.Equal(real, CSharpWorker.CphMethods.OrderBy(n => n).ToList());
    }

    [Fact]
    public async Task Font_size_and_overview_are_remembered()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var editor = Editor(session, "x = 1", (_, _) => Task.FromResult<CodeProblem?>(null));
            Assert.True(editor.ShowMinimap);
            editor.EditorFontSize = 18;
            editor.EditorFont = "Consolas";
            editor.ShowMinimap = false;
            var again = Editor(session, "x = 1", (_, _) => Task.FromResult<CodeProblem?>(null));
            Assert.Equal(18, again.EditorFontSize);
            Assert.Equal("Consolas", again.EditorFont);
            Assert.False(again.ShowMinimap);
        }
    }

    [Fact]
    public void Autocomplete_offers_cuetra_args_variables_modules_and_words_by_what_is_before_the_cursor()
    {
        var vars = new[] { "user", "viewers", "userId" };
        CompletionResult? At(string kind, string text, bool asked = false) => CodeCompletion.Suggest(kind, text, text.Length, vars, asked);
        string[] Words(CompletionResult? r) => r!.Items.Select(i => i.Text).ToArray();

        // After cuetra. : its members, the word starting right after the dot.
        var members = At("code.python", "x = 1\ncuetra.s");
        Assert.Equal(13, members!.Start);
        Assert.Equal(new[] { "say", "step", "stop", "set", "simulated" }, Words(members).Take(5).ToArray());
        Assert.Equal("say(", members.Items[0].InsertText);
        Assert.Contains("Say", Words(At("code.csharp", "cuetra.")));
        Assert.Equal("Get<", At("code.csharp", "args.G")!.Items[0].InsertText);
        Assert.Contains("randint", Words(At("code.python", "random.")));
        Assert.Contains("WriteLine", Words(At("code.csharp", "Console.")));
        Assert.Null(At("code.python", "nothing_known."));

        // Inside args[" : the recipe's variables.
        Assert.Equal(new[] { "user", "userId" }, Words(At("code.python", "name = args[\"us")));
        Assert.Equal(new[] { "viewers" }, Words(At("code.csharp", "var n = args.Get<int>(\"vi")));

        // Words: two letters before it offers anything, Ctrl+Space asks at once. Names used in the code are offered too.
        Assert.Null(At("code.python", "p"));
        Assert.Contains("print", Words(At("code.python", "pr")));
        Assert.Contains("print", Words(At("code.python", "p", asked: true)));
        Assert.Contains("total_points", Words(At("code.python", "total_points = 5\nprint(tot")));
        Assert.Contains("foreach", Words(At("code.csharp", "fore")));
        // Not inside text or comments, and nothing when the only match is what is already typed.
        Assert.Null(At("code.python", "print(\"pr"));
        Assert.Null(At("code.python", "# pr"));
        Assert.Null(At("code.csharp", "// fore"));
        Assert.Null(At("code.python", "x = lambda"));
    }

    [Fact]
    public async Task Format_tidies_the_code_in_one_step_and_the_variables_panel_can_be_closed()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var editor = Editor(session, "if True:\n  print( 1 )   \n", (_, _) => Task.FromResult<CodeProblem?>(null));
            string? replaced = null;
            editor.CodeReplaced += t => replaced = t;
            await editor.FormatAsync();
            Assert.Equal("if True:\n    print( 1 )\n", editor.Code);
            Assert.Equal(editor.Code, replaced);

            // Closed at first, like Streamer.bot's editor; the choice is remembered.
            Assert.False(editor.ShowSidePanel);
            Assert.Equal("Show variables", editor.SidePanelButton);
            editor.ToggleSidePanel.Execute(null);
            Assert.True(editor.ShowSidePanel);
            Assert.Equal("Hide variables", editor.SidePanelButton);
            Assert.True(Editor(session, "x = 1").ShowSidePanel);
        }
    }

    [Fact]
    public async Task Run_CSharp_gets_the_same_editor_with_its_own_helpers_check_format_and_test()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            CodeEditorDialog? editor = null;
            ui.Answers.Enqueue(dlg => { editor = (CodeEditorDialog)dlg; editor.Code = "Console.WriteLine(\"hi\");"; editor.Ok.Execute(null); });
            page.StepListMenu().Click("Add", "Code", "Run C#");
            Assert.Equal("C#", editor!.Language);
            Assert.Equal("C#", editor.Highlighting);
            Assert.Equal("cuetra.Say(text)", editor.Helpers[0].Label);
            Assert.Equal("code.csharp", session.Host.Runtime.Find("hello")!.Steps.Last().Kind);

            var step = new Step { Kind = "code.csharp" };
            step.Args["code"] = "var a = 1;";
            var cs = new CodeEditorDialog(CSharpStep.Info, step, session.Host.Runtime.Find("hello")!, session.Host.Steps, session.Host.Runtime,
                session.Host.Paths.Root, isNew: false) { CheckDelay = TimeSpan.Zero };
            cs.Code = "var a = 1;\nvar b = a +;";
            await Until(() => cs.Problem is not null);
            Assert.Equal(2, cs.Problem!.Line);
            Assert.StartsWith("CS", cs.Problem.Message);

            cs.Code = "if(args.Get<bool>(\"isMod\")==false){\nConsole.WriteLine( \"hi \" + args[\"user\"] );\n}";
            await cs.FormatAsync();
            Assert.Equal("if (args.Get<bool>(\"isMod\") == false)\n{\n    Console.WriteLine(\"hi \" + args[\"user\"]);\n}\n", cs.Code);
            await cs.TestAsync();
            Assert.False(cs.TestFailed, string.Join(" | ", cs.Output));
            Assert.Equal(new[] { "hi tester" }, cs.Output);
            Assert.Contains("using System.Text.Json;", cs.References);
            Assert.Contains("CPH.SetGlobalVar", cs.References);
            Assert.True(cs.HasReferenceBox);
            cs.ReferenceText = " \"C:\\libs\\a.dll\" \n\n// old one\nC:\\libs\\b.dll";
            cs.Ok.Execute(null);
            Assert.Equal("C:\\libs\\a.dll\nC:\\libs\\b.dll", cs.Result!.Arg("references"));
        }
    }

    static async Task Until(Func<bool> condition)
    {
        // A C# check starts the compiler in its own process, and Cuetra gives that up to 30 seconds
        // (CSharpWorker), so a test on a busy PC waits a little longer than that before it gives up.
        var until = DateTime.UtcNow.AddSeconds(35);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("The editor never got there.");
            await Task.Delay(20);
        }
    }
}
