using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Code steps saved as .cs, .py and .js files under UserData/Scripts, and edits there coming back.</summary>
public class ScriptFilesTests
{
    static Recipe CodeRecipe(string id = "greet") => new()
    {
        Id = id, Name = "Greet", Group = "Fun",
        Steps =
        {
            new Step { Kind = "code.csharp", Args = { ["code"] = "cuetra.Say(\"hi\");", ["name"] = "Say hi" } },
            new Step { Kind = "if", Args = { ["left"] = "1", ["op"] = "equals", ["right"] = "1" },
                Then = new() { new Step { Kind = "code.python", Args = { ["code"] = "cuetra.say('py')" } } } },
        },
    };

    static string StepCode(ShowHost host, string id, int index = 0) => host.Runtime.Find(id)!.Steps[index].Arg("code")!;

    [Fact]
    public async Task Saving_writes_each_code_step_to_its_own_file_and_an_edit_there_comes_back_on_reload()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Store.Save(CodeRecipe());

        var cs = Path.Combine(temp.Paths.Scripts, "greet", "say-hi.cs");
        var py = Path.Combine(temp.Paths.Scripts, "greet", "script.py");
        Assert.Equal("cuetra.Say(\"hi\");", File.ReadAllText(cs));
        Assert.Equal("cuetra.say('py')", File.ReadAllText(py));
        host.Store.Save(new Recipe { Id = "jsdemo", Name = "Js demo", Steps = { new Step { Kind = "code.javascript", Args = { ["code"] = "cuetra.say('js');", ["name"] = "Js" } } } });
        Assert.Equal("cuetra.say('js');", File.ReadAllText(Path.Combine(temp.Paths.Scripts, "jsdemo", "js.js")));
        // The recipe keeps its own copy, so exports and backups still have the code.
        var json = JsonNode.Parse(File.ReadAllText(Directory.GetFiles(temp.Paths.Recipes, "fun*.json").Single()))!.ToJsonString();
        var saved = JsonNode.Parse(json)!["recipes"]![0]!["steps"]![0]!["args"]!;
        Assert.Equal("cuetra.Say(\"hi\");", saved["code"]!.GetValue<string>());
        Assert.Equal("greet/say-hi.cs", saved["file"]!.GetValue<string>());

        File.WriteAllText(cs, "cuetra.Say(\"edited in VS Code\");");
        host.ReloadRecipes();
        Assert.Equal("cuetra.Say(\"edited in VS Code\");", StepCode(host, "greet"));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Greet: took your edit to Scripts/greet/say-hi.cs.");
        Assert.Contains("edited in VS Code", File.ReadAllText(Directory.GetFiles(temp.Paths.Recipes, "fun*.json").Single()));
    }

    [Fact]
    public async Task Code_from_before_gets_its_file_on_load_and_copies_and_odd_paths_get_files_of_their_own()
    {
        using var temp = new TempUserData();
        await using (var first = new ShowHost(temp.Paths, writeLogFiles: false))
        {
            var r = CodeRecipe();
            first.Store.Save(r);
        }
        // As if made before Scripts existed: no file setting, no files. Under a full test run something
        // (the file indexer or a scanner) can still hold a file for a moment after the show closes.
        for (var tries = 0; ; tries++)
        {
            try { Directory.Delete(temp.Paths.Scripts, recursive: true); break; }
            catch (IOException) when (tries < 20) { await Task.Delay(100); }
        }
        Directory.CreateDirectory(temp.Paths.Scripts);
        var path = Directory.GetFiles(temp.Paths.Recipes, "fun*.json").Single();
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"file\"", "\"oldfile\""));

        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        Assert.True(File.Exists(Path.Combine(temp.Paths.Scripts, "greet", "say-hi.cs")));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Saved the code of 1 recipe(s) as .cs and .py files under Scripts"));

        var copy = host.Store.Duplicate(host.Runtime.Find("greet")!);
        Assert.Equal($"{copy.Id}/say-hi.cs", copy.Steps[0].Arg("file"));

        var odd = CodeRecipe("odd");
        odd.Steps[0].Args["file"] = "../../evil.cs";
        odd.Steps.Add(new Step { Kind = "code.csharp", Args = { ["code"] = "x();", ["name"] = "Say hi" } });
        host.Store.Save(odd);
        Assert.Equal("odd/say-hi.cs", odd.Steps[0].Arg("file"));
        Assert.Equal("odd/say-hi-2.cs", odd.Steps[2].Arg("file"));
        Assert.False(File.Exists(Path.Combine(temp.Paths.Root, "..", "evil.cs")));
    }

    [Fact]
    public async Task A_change_noticed_while_Cuetra_saves_the_file_is_never_taken_for_an_outside_edit()
    {
        // The Scripts watcher can look at a file in the middle of Cuetra's own save. It used to read the
        // old text after Cuetra had noted the new one, call that an edit from outside and reload.
        using var temp = new TempUserData();
        var files = new ScriptFiles(temp.Paths.Scripts);
        var recipe = CodeRecipe();
        files.Write(recipe);
        var path = files.PathOf(recipe.Steps[0].Arg("file"))!;
        var until = DateTime.UtcNow.AddSeconds(1.5);
        var outside = 0;
        var watching = Task.Run(() =>
        {
            while (DateTime.UtcNow < until) if (files.ChangedOutside(path)) Interlocked.Increment(ref outside);
        });
        var saving = Task.Run(() =>
        {
            for (var i = 0; DateTime.UtcNow < until; i++) { recipe.Steps[0].Args["code"] = $"cuetra.Say(\"{i}\");"; files.Write(recipe); }
        });
        await Task.WhenAll(watching, saving);
        Assert.Equal(0, outside);
    }

    [Fact]
    public async Task Saving_in_an_editor_reloads_by_itself_and_Cuetras_own_saves_do_not()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false) { ScriptQuietTime = TimeSpan.FromMilliseconds(50) };
        host.Store.Save(CodeRecipe());
        host.ReloadRecipes();
        var reloads = 0;
        host.RecipesReloaded += _ => Interlocked.Increment(ref reloads);

        var again = host.Runtime.Find("greet")!;
        again.Steps[0].Args["code"] = "cuetra.Say(\"saved in Cuetra\");";
        host.Store.Save(again);
        await Task.Delay(600);
        Assert.Equal(0, reloads);

        File.WriteAllText(Path.Combine(temp.Paths.Scripts, "greet", "say-hi.cs"), "cuetra.Say(\"from the editor\");");
        for (var i = 0; i < 100 && StepCode(host, "greet") != "cuetra.Say(\"from the editor\");"; i++) await Task.Delay(50);
        Assert.Equal("cuetra.Say(\"from the editor\");", StepCode(host, "greet"));
    }
}
