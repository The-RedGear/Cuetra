using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Read file, Write file and If file exists, on real files in a scratch folder.</summary>
public class FileStepTests
{
    static async Task<(RunResult Result, List<string> Sent)> Run(ShowHost host, FakeConnection twitch, bool simulated, params Step[] steps)
    {
        host.Runtime.Load(new[] { new Recipe { Id = "f", Name = "Files", Steps = steps.ToList() } });
        int before;
        lock (twitch.Sent) before = twitch.Sent.Count;
        var result = await host.Runtime.RunAsync("f", new() { ["user"] = "Zoë" }, simulated: simulated);
        lock (twitch.Sent) return (result, twitch.Sent.Skip(before).Select(s => s.Text).ToList());
    }

    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    [Fact]
    public async Task Lines_are_added_read_back_by_number_and_at_random_and_replaced()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);

        var (wrote, _) = await Run(host, twitch, false,
            Make.Step("file.write", ("path", "raids.txt"), ("text", "%user% raided")),
            Make.Step("file.write", ("path", "raids.txt"), ("text", "Bob raided")),
            Make.Step("file.write", ("path", "raids.txt"), ("text", " twice"), ("mode", "add text")));
        Assert.True(wrote.Success, wrote.Error);
        var file = Path.Combine(d.Paths.Files, "raids.txt");
        Assert.Equal($"Zoë raided{Environment.NewLine}Bob raided{Environment.NewLine} twice", File.ReadAllText(file));

        var (read, sent) = await Run(host, twitch, false,
            Make.Step("file.read", ("path", file), ("read", "line number"), ("line", "2")), Say("%fileLine% (%fileLineNumber% of %fileLineCount%)"),
            Make.Step("file.read", ("path", "raids.txt"), ("read", "every line")), Say("%fileLine1% / %fileLine3%"),
            Make.Step("file.read", ("path", "raids.txt"), ("read", "random line")), Say("random %fileLineNumber%"));
        Assert.True(read.Success, read.Error);
        Assert.Equal("Bob raided (2 of 3)", sent[0]);
        Assert.Equal("Zoë raided /  twice", sent[1]);
        Assert.Matches("^random [123]$", sent[2]);

        var (replaced, _) = await Run(host, twitch, false, Make.Step("file.write", ("path", "raids.txt"), ("text", "fresh"), ("mode", "replace")));
        Assert.True(replaced.Success, replaced.Error);
        Assert.Equal("fresh", File.ReadAllText(file));

        var (tooFar, _) = await Run(host, twitch, false, Make.Step("file.read", ("path", "raids.txt"), ("read", "line number"), ("line", "4")));
        Assert.Contains("has 1 line, so there is no line 4", tooFar.Error);
    }

    [Fact]
    public async Task Exists_branches_simulated_runs_write_nothing_and_cuetra_data_is_protected()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        var exists = new Step { Kind = "file.exists", Args = { ["path"] = "notes.txt" }, Then = new() { Say("yes %fileExists%") }, Else = new() { Say("no %fileExists%") } };

        var (_, first) = await Run(host, twitch, false, exists);
        Assert.Equal("no false", Assert.Single(first));
        var (sim, _) = await Run(host, twitch, true, Make.Step("file.write", ("path", "notes.txt"), ("text", "x")));
        Assert.True(sim.Success, sim.Error);
        Assert.False(File.Exists(Path.Combine(d.Paths.Files, "notes.txt")));
        await Run(host, twitch, false, Make.Step("file.write", ("path", "notes.txt"), ("text", "x")));
        var (_, second) = await Run(host, twitch, false, exists);
        Assert.Equal("yes true", Assert.Single(second));

        var (escape, _) = await Run(host, twitch, false, Make.Step("file.write", ("path", "..\\Recipes\\x.json"), ("text", "{}")));
        Assert.Contains("leaves the Files folder", escape.Error);
        var (inside, _) = await Run(host, twitch, false, Make.Step("file.write", ("path", Path.Combine(d.Paths.Recipes, "x.json")), ("text", "{}")));
        Assert.Contains("can only write to the Files and Overlays folders", inside.Error);
        var (secret, _) = await Run(host, twitch, false, Make.Step("file.read", ("path", Path.Combine(d.Paths.Secrets, "twitch.bin"))));
        Assert.Contains("Secrets folder is off limits", secret.Error);
        var (missing, _) = await Run(host, twitch, false, Make.Step("file.read", ("path", "nope.txt")));
        Assert.Contains("Files\\nope.txt does not exist", missing.Error);
    }

    [Fact]
    public async Task Backups_beside_UserData_are_protected_too()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(new UserDataPaths(Path.Combine(d.Paths.Root, "UserData"), Path.Combine(d.Paths.Root, "Backups")), writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        var target = Path.Combine(d.Paths.Root, "Backups", "Manual", "one.zip");
        var (run, _) = await Run(host, twitch, false, Make.Step("file.write", ("path", target), ("text", "x")));
        Assert.Contains("cannot write to the Backups folder", run.Error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void The_editor_shows_Line_number_only_when_reading_one_line()
    {
        var dlg = new StepEditorDialog(Catalog.Step("file.read")!, new Step { Kind = "file.read" }, new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), Cuetra.Core.Recipes.Steps.StepRegistry.CreateDefault(), isNew: true);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);
        Assert.False(F("line").IsShown);
        F("read").Value = "line number";
        Assert.True(F("line").IsShown);
    }
}
