using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Something the side panel of the code editor can insert at the cursor.</summary>
public sealed record CodeSnippet(string Label, string Insert, string Hint);

/// <summary>Font and size for the code editor. Saved for next time; losing them is never worth an error.</summary>
public sealed class CodeEditorSettings
{
    public string FontFamily { get; set; } = "Cascadia Mono";
    public double FontSize { get; set; } = 14;
    public bool Minimap { get; set; } = true;
    public bool SidePanel { get; set; }

    public static CodeEditorSettings Load(string path)
    {
        try { return AtomicFile.ReadJson<CodeEditorSettings>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { return new(); }
    }

    public void Save(string path)
    {
        try { AtomicFile.WriteJson(path, this); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>What the code editor needs to know about one language.</summary>
public sealed record CodeLanguage(
    string Kind, string Name, string Highlighting,
    Func<string, CancellationToken, Task<CodeProblem?>> Check,
    Func<string, CancellationToken, Task<string>> Format,
    IReadOnlyList<CodeSnippet> Helpers)
{
    public static CodeLanguage Python { get; } = new("code.python", "Python", "Python",
        (code, ct) => PythonCheck.RunAsync(code, ct: ct),
        (code, _) => Task.FromResult(CodeFormat.Python(code)),
        new[]
        {
            new CodeSnippet("cuetra.say(text)", "cuetra.say(\"\")", "Sends a chat message"),
            new CodeSnippet("cuetra.step(kind, ...)", "cuetra.step(\"twitch.marker\")", "Runs any Cuetra step"),
            new CodeSnippet("cuetra.log(text)", "cuetra.log(\"\")", "Writes a line to Activity"),
            new CodeSnippet("cuetra.stop()", "cuetra.stop()", "Ends the recipe here"),
            new CodeSnippet("cuetra.simulated", "cuetra.simulated", "True in a test run"),
            new CodeSnippet("try / StepFailed", "try:\n    cuetra.step(\"twitch.clip\")\nexcept StepFailed as e:\n    print(\"No clip:\", e)", "Carry on when a step fails"),
        });

    public static CodeLanguage CSharp { get; } = new("code.csharp", "C#", "C#",
        (code, ct) => CSharpCheck.RunAsync(code, ct: ct),
        (code, ct) => CodeFormat.CSharpAsync(code, ct: ct),
        new[]
        {
            new CodeSnippet("cuetra.Say(text)", "cuetra.Say(\"\");", "Sends a chat message"),
            new CodeSnippet("cuetra.Step(kind, ...)", "cuetra.Step(\"twitch.marker\", new { description = \"\" });", "Runs any Cuetra step"),
            new CodeSnippet("args.Get<int>(name)", "args.Get<int>(\"\")", "A variable as a number"),
            new CodeSnippet("Console.WriteLine(text)", "Console.WriteLine(\"\");", "Writes a line to Activity"),
            new CodeSnippet("cuetra.Stop()", "cuetra.Stop();", "Ends the recipe here"),
            new CodeSnippet("cuetra.Simulated", "cuetra.Simulated", "True in a test run"),
            new CodeSnippet("try / StepFailed", "try\n{\n    cuetra.Step(\"twitch.clip\");\n}\ncatch (StepFailed e)\n{\n    Console.WriteLine(\"No clip: \" + e.Message);\n}", "Carry on when a step fails"),
        });

    public static CodeLanguage JavaScript { get; } = new("code.javascript", "JavaScript", "JavaScript",
        (code, ct) => JavaScriptCheck.RunAsync(code, ct: ct),
        (code, _) => Task.FromResult(code),
        new[]
        {
            new CodeSnippet("cuetra.say(text)", "cuetra.say(\"\");", "Sends a chat message"),
            new CodeSnippet("cuetra.step(kind, {...})", "cuetra.step(\"twitch.marker\", { description: \"\" });", "Runs any Cuetra step"),
            new CodeSnippet("cuetra.log(text)", "cuetra.log(\"\");", "Writes a line to Activity"),
            new CodeSnippet("cuetra.stop()", "cuetra.stop();", "Ends the recipe here"),
            new CodeSnippet("cuetra.simulated", "cuetra.simulated", "True in a test run"),
            new CodeSnippet("try / StepFailed", "try {\n    cuetra.step(\"twitch.clip\");\n} catch (e) {\n    if (!(e instanceof StepFailed)) throw e;\n    console.log(\"No clip:\", e.message);\n}", "Carry on when a step fails"),
        });

    public static CodeLanguage For(string kind) => kind == CSharp.Kind ? CSharp : kind == JavaScript.Kind ? JavaScript : Python;
}

/// <summary>
/// The full-size editor for a code step (Run Python, Run C#): code with line numbers and colors on the left,
/// this recipe's variables and Cuetra's helpers on the right, and Problems, Test, Settings and Editor
/// tabs underneath. Mistakes are found as you type and marked on their line.
/// </summary>
public sealed class CodeEditorDialog : DialogViewModel
{
    public static readonly string[] Fonts = { "Cascadia Mono", "Cascadia Code", "Consolas", "Courier New", "Lucida Console" };
    public static readonly double[] Sizes = { 11, 12, 13, 14, 15, 16, 18, 20, 24 };

    readonly StepInfo _info;
    readonly Step _original;
    readonly StepRegistry _registry;
    readonly RecipeRuntime _runtime;
    readonly string _recipeName;
    readonly bool _isNew;
    readonly string _settingsPath;
    readonly Func<string, CancellationToken, Task<CodeProblem?>> _check;
    readonly CodeLanguage _language;
    string _code, _timeout, _name, _description, _tab = "Log";
    bool _enabled, _testing;
    CodeProblem? _problem;
    string _checkState = "";
    CancellationTokenSource? _pendingCheck;

    public CodeEditorDialog(StepInfo info, Step step, Recipe recipe, StepRegistry registry, RecipeRuntime runtime, string userDataRoot, bool isNew,
        Func<string, CancellationToken, Task<CodeProblem?>>? check = null)
    {
        _info = info;
        _original = step;
        _registry = registry;
        _runtime = runtime;
        _recipeName = recipe.Name;
        _isNew = isNew;
        _language = CodeLanguage.For(step.Kind);
        _referenceText = step.Arg("references") ?? "";
        _check = check ?? (_language.Kind == CodeLanguage.CSharp.Kind
            ? (code, ct) => CSharpCheck.RunAsync(code, ct: ct, references: CSharpWorker.ReferencesOf(_referenceText))
            : _language.Check);
        _settingsPath = Path.Combine(userDataRoot, "code-editor.json");
        Settings = CodeEditorSettings.Load(_settingsPath);
        _code = step.Arg("code") ?? "";
        _timeout = step.Arg("timeout") ?? "10";
        _name = step.Arg("name") ?? "";
        _description = step.Arg("description") ?? "";
        _enabled = step.Enabled;

        // The variables this recipe's triggers give, plus the ones every run has.
        var names = recipe.Triggers.Select(Catalog.TriggerFor).OfType<TriggerInfo>()
            .SelectMany(t => t.AllVariables)
            .Where(v => !v.Contains("[]") && !v.Contains('#'))
            .Concat(new[] { "user", "userName", "recipeName", "eventType" })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(40).ToList();
        _variableNames = names;
        Variables = names.Select(n => new CodeSnippet(n, $"args[\"{n}\"]", $"Reads %{n}%")).ToList();
        // Test runs get a believable value in every variable, like Simulate.
        _samples = names.Where(n => n is not ("recipeName" or "eventType"))
            .ToDictionary(n => n, n => n is "user" or "userName" ? "tester" : Simulation.SampleValue(n), StringComparer.OrdinalIgnoreCase);

        Insert = new RelayCommand(p => { if (p is CodeSnippet s) InsertRequested?.Invoke(s.Insert); });
        Check = new AsyncCommand(CheckToLogAsync, ex => { Output.Add(ex.Message); TestFailed = true; });
        Save = new RelayCommand(SaveAndStay);
        Test = new AsyncCommand(TestAsync, ex => { Output.Add(ex.Message); TestFailed = true; }, () => !_testing);
        PickTab = new RelayCommand(p => { if (p is string t) Tab = t; });
        Format = new AsyncCommand(FormatAsync, ex => CheckState = ex.Message);
        ToggleSidePanel = new RelayCommand(() => ShowSidePanel = !ShowSidePanel);
        OpenFile = new RelayCommand(OpenInEditor, () => SaveNow is not null && FileFor is not null && OpenCodeFile is not null);
    }

    /// <summary>Edit in VS Code: saves, then opens the step's .cs or .py file. Saving there comes back here.</summary>
    public RelayCommand OpenFile { get; }
    /// <summary>Set by the Recipes page: the full path of the saved step's file, or null.</summary>
    public Func<Step, string?>? FileFor { get; set; }
    /// <summary>Set by the Recipes page: opens a file and says with what.</summary>
    public Func<string, string>? OpenCodeFile { get; set; }

    void OpenInEditor()
    {
        if (Build() is not { } step || SaveNow?.Invoke(step) != true) return;
        if (FileFor?.Invoke(step) is not { } path) { Status = "Saved, but the code file is not ready. Try again."; return; }
        try
        {
            var with = OpenCodeFile!(path);
            Error = null;
            Status = $"Opened in {with}. Save there and Cuetra picks it up. Close this window first, so its copy does not overwrite yours.";
        }
        catch (Exception ex) { Error = $"Could not open {Path.GetFileName(path)}: {ex.Message}"; }
    }

    readonly IReadOnlyList<string> _variableNames;
    readonly Dictionary<string, object?> _samples;
    string _status = "";

    /// <summary>
    /// Save without closing, like Streamer.bot's Save: the recipe gets the code now and the editor
    /// stays open. Set by the Recipes page; returns false when it could not be saved.
    /// </summary>
    public Func<Step, bool>? SaveNow { get; set; }

    /// <summary>"Saved at 21:04." after Save.</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    public RelayCommand Save { get; }

    void SaveAndStay()
    {
        if (Build() is not { } step) return;
        if (SaveNow?.Invoke(step) == true) { Error = null; Status = $"Saved at {DateTime.Now:HH:mm}."; }
    }

    /// <summary>Check from the button: the answer goes to the Log tab.</summary>
    async Task CheckToLogAsync()
    {
        Tab = "Log";
        Output.Clear();
        TestFailed = false;
        TestSummary = "Checking...";
        await CheckNowAsync(CancellationToken.None);
        TestSummary = Problem is null ? (_code.Trim().Length == 0 ? "No code to check." : "No problems found. Nothing was run.") : "Found a problem. Click it to go to its line.";
    }

    /// <summary>C#: the namespaces every script has and the CPH methods Cuetra runs. Python: which Python runs it.</summary>
    public IReadOnlyList<string> References => _references ??= _language.Kind == CodeLanguage.CSharp.Kind
        ? CSharpWorker.Namespaces.Select(n => "using " + n + ";").Prepend("All of .NET 8 and Newtonsoft.Json. Plain code (no class) has these namespaces ready to use:")
            .Append("")
            .Append("Scripts written for Streamer.bot (public class CPHInline with bool Execute()) run too. The CPH methods Cuetra has:")
            .Concat(CSharpWorker.CphMethods.Select(m => "CPH." + m))
            .ToList()
        : PythonFinder.Find() is { } py
            ? new[] { $"Python {py.Version}", string.Join(" ", py.Prefix.Prepend(py.File)), "Any module that Python has installed can be imported." }
            : new[] { PythonFinder.NotFound };
    IReadOnlyList<string>? _references;

    public string ReferencesNote => _language.Kind == CodeLanguage.CSharp.Kind
        ? "Any other CPH method stops the code from compiling and names the method. Each run starts fresh: Init runs before every run, and static fields do not carry over."
        : "Set the CUETRA_PYTHON environment variable to a python.exe to use a different Python.";

    /// <summary>Only the action's name, so it never gets cut off. Add or Save on the button says which.</summary>
    public override string Title => _info.Title;
    public override string OkText => _isNew ? "Add" : "Save";
    public override double Width => 1180;
    public string RecipeName => _recipeName;
    public string Language => _language.Name;
    public string Highlighting => _language.Highlighting;

    public string Code
    {
        get => _code;
        set { if (Set(ref _code, value)) ScheduleCheck(); }
    }

    public string Timeout { get => _timeout; set => Set(ref _timeout, value); }

    /// <summary>Run C# only: your own DLLs, one full path per line.</summary>
    public string ReferenceText
    {
        get => _referenceText;
        set { if (Set(ref _referenceText, value)) ScheduleCheck(); }
    }
    string _referenceText = "";
    public bool HasReferenceBox => _language.Kind == CodeLanguage.CSharp.Kind;
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

    /// <summary>Shown in the step list instead of the code.</summary>
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Description { get => _description; set => Set(ref _description, value); }

    public IReadOnlyList<CodeSnippet> Variables { get; }
    public IReadOnlyList<CodeSnippet> Helpers => _language.Helpers;

    public CodeEditorSettings Settings { get; }
    public IReadOnlyList<string> FontChoices => Fonts;
    public IReadOnlyList<double> SizeChoices => Sizes;
    public string EditorFont { get => Settings.FontFamily; set { Settings.FontFamily = value; Raise(); Settings.Save(_settingsPath); } }
    public double EditorFontSize { get => Settings.FontSize; set { Settings.FontSize = value; Raise(); Settings.Save(_settingsPath); } }
    public bool ShowMinimap { get => Settings.Minimap; set { Settings.Minimap = value; Raise(); Settings.Save(_settingsPath); } }

    /// <summary>The variables and helpers panel on the right. Closing it gives the code the whole width.</summary>
    public bool ShowSidePanel
    {
        get => Settings.SidePanel;
        set { Settings.SidePanel = value; Raise(); Raise(nameof(SidePanelButton)); Settings.Save(_settingsPath); }
    }

    public string SidePanelButton => ShowSidePanel ? "Hide variables" : "Show variables";

    /// <summary>The mistake found in the code as it is now, or null. The view marks Problem.Line.</summary>
    public CodeProblem? Problem
    {
        get => _problem;
        private set { if (Set(ref _problem, value)) { Raise(nameof(ProblemCount)); Raise(nameof(LogTab)); } }
    }

    public int ProblemCount => _problem is null ? 0 : 1;
    public string LogTab => _problem is null ? "Log" : "Log (1 problem)";

    /// <summary>"Checking...", "No problems found." or why the check could not run.</summary>
    public string CheckState { get => _checkState; private set => Set(ref _checkState, value); }

    public ObservableCollection<string> Output { get; } = new();
    bool _testFailed;
    public bool TestFailed { get => _testFailed; private set => Set(ref _testFailed, value); }
    string _testSummary = "";
    public string TestSummary { get => _testSummary; private set => Set(ref _testSummary, value); }

    public string Tab { get => _tab; set => Set(ref _tab, value); }

    public RelayCommand Insert { get; }
    public AsyncCommand Check { get; }
    public AsyncCommand Test { get; }
    public RelayCommand PickTab { get; }
    public AsyncCommand Format { get; }
    public RelayCommand ToggleSidePanel { get; }

    /// <summary>The view puts this text in place of the whole code, as one undo step.</summary>
    public event Action<string>? CodeReplaced;

    /// <summary>Format Document: tidies the code without changing what it does.</summary>
    public async Task FormatAsync()
    {
        if (_code.Trim().Length == 0) return;
        var before = _code;
        var formatted = await _language.Format(before, CancellationToken.None);
        if (before != _code || formatted == before) return;
        Code = formatted;
        CodeReplaced?.Invoke(formatted);
    }

    /// <summary>Autocomplete for the word at the cursor. Asked is true for Ctrl+Space.</summary>
    public CompletionResult? Complete(string text, int caret, bool asked) =>
        CodeCompletion.Suggest(_language.Kind, text, caret, _variableNames, asked);

    /// <summary>The view inserts this text at the cursor.</summary>
    public event Action<string>? InsertRequested;

    void ScheduleCheck()
    {
        _pendingCheck?.Cancel();
        var cts = _pendingCheck = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(CheckDelay, cts.Token);
                await CheckNowAsync(cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (StepException ex) { CheckState = ex.Message; }
        });
    }

    /// <summary>How long after the last key press the code is checked. Tests set it to zero.</summary>
    public TimeSpan CheckDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    public async Task CheckNowAsync(CancellationToken ct)
    {
        var code = _code;
        if (code.Trim().Length == 0) { Problem = null; CheckState = ""; return; }
        CheckState = "Checking...";
        var found = await _check(code, ct);
        if (ct.IsCancellationRequested || code != _code) return;
        Problem = found;
        CheckState = found is null ? "No problems found." : "";
    }

    /// <summary>Runs the code as it is in the editor, simulated, with sample values in the variables.</summary>
    public async Task TestAsync()
    {
        _testing = true;
        Test.NotifyCanExecuteChanged();
        Tab = "Log";
        Output.Clear();
        TestFailed = false;
        TestSummary = "Running...";
        try
        {
            var step = new Step { Kind = _original.Kind };
            step.Args["code"] = _code;
            step.Args["timeout"] = _timeout;
            var problems = _registry.Find(step.Kind)?.Validate(step).ToList() ?? new();
            if (problems.Count > 0) { Output.Add(problems[0]); TestFailed = true; TestSummary = "Not run."; return; }

            var result = await _runtime.TestAsync(_recipeName, new[] { step }, new Dictionary<string, object?>(_samples, StringComparer.OrdinalIgnoreCase));
            foreach (var e in _runtime.Activity.ForRun(result.RunId).Where(e => e.Category == "recipe.code"))
                Output.Add(e.Message.StartsWith(_recipeName + ": ", StringComparison.Ordinal) ? e.Message[(_recipeName.Length + 2)..] : e.Message);
            if (!result.Success)
            {
                Output.Add(result.Error ?? "The test failed.");
                TestFailed = true;
                if (result.Error is { } err && (err.StartsWith("Python error", StringComparison.Ordinal) || err.StartsWith("C# error", StringComparison.Ordinal))) Problem = CodeProblem.FromError(err);
            }
            TestSummary = result.Success
                ? $"Test run finished in {result.Duration.TotalSeconds:0.0} s{(result.Stopped ? ", the code stopped the recipe" : "")}. Steps it called were simulated, with sample values like user = tester."
                : "The test failed.";
        }
        finally
        {
            _testing = false;
            Test.NotifyCanExecuteChanged();
        }
    }

    public Step? Result { get; private set; }

    /// <summary>The step as the editor has it now, or null with Error set.</summary>
    Step? Build()
    {
        var step = new Step { Kind = _original.Kind, Weight = _original.Weight, Enabled = Enabled, Node = _original.Node };
        foreach (var (k, v) in _original.Args) step.Args[k] = v;
        step.Args["code"] = _code;
        step.Args["timeout"] = _timeout.Trim();
        var refs = HasReferenceBox ? string.Join("\n", CSharpWorker.ReferencesOf(_referenceText)) : "";
        foreach (var (key, value) in new[] { ("name", _name.Trim()), ("description", _description.Trim()), ("references", refs) })
        {
            if (value.Length > 0) step.Args[key] = value;
            else step.Args.Remove(key);
        }
        var problems = _registry.Find(step.Kind)?.Validate(step).ToList() ?? new();
        if (problems.Count > 0) { Error = problems[0]; return null; }
        return step;
    }

    protected override bool TryAccept()
    {
        if (Build() is not { } step) return false;
        _pendingCheck?.Cancel();
        Result = step;
        return true;
    }
}
