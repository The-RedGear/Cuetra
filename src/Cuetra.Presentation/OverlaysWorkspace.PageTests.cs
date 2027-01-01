using System.Collections.ObjectModel;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>One field of a page's test: its label, what is typed in it, and values to pick from.</summary>
public sealed class PageTestArgRow : ObservableObject
{
    string _value;

    public PageTestArgRow(PageTestArg arg, string value)
    {
        Arg = arg;
        _value = value;
    }

    public PageTestArg Arg { get; }
    public string Name => Arg.Name.Trim();
    public string Title => string.IsNullOrWhiteSpace(Arg.Title) ? Name : Arg.Title.Trim();
    public string Tip => string.IsNullOrWhiteSpace(Arg.Tip) ? $"Used as %{Name}% in this test" : $"{Arg.Tip.Trim()} (%{Name}%)";
    public IReadOnlyList<string> Choices => Arg.Choices ?? (IReadOnlyList<string>)Array.Empty<string>();
    public bool HasChoices => Choices.Count > 0;
    public string Value { get => _value; set => Set(ref _value, value ?? ""); }
}

/// <summary>
/// The page's own tests, from cuetra-tests.json beside it (docs/overlays.md, Test buttons that come with
/// a page). They only reach the preview, like the other test buttons.
/// </summary>
public sealed partial class OverlaysWorkspace
{
    readonly Dictionary<string, Dictionary<string, string>> _typed = new(StringComparer.OrdinalIgnoreCase);
    IReadOnlyList<PageTest> _pageTests = Array.Empty<PageTest>();
    PageTest? _pickedTest;

    public IReadOnlyList<PageTest> PageTestList => _pageTests;
    public bool HasPageTests => _pageTests.Count > 0;
    public ObservableCollection<PageTestArgRow> PageTestArgs { get; } = new();
    public RelayCommand RunPageTest { get; }

    public PageTest? PickedTest
    {
        get => _pickedTest;
        set
        {
            Keep();
            if (!Set(ref _pickedTest, value)) return;
            PageTestArgs.Clear();
            if (value is not null)
            {
                _typed.TryGetValue(value.Label, out var typed);
                foreach (var a in value.Args)
                    PageTestArgs.Add(new PageTestArgRow(a, typed is not null && typed.TryGetValue(a.Name.Trim(), out var v) ? v : a.Value ?? ""));
            }
            Raise(nameof(PickedTestTip));
            Raise(nameof(HasPageTestArgs));
            RunPageTest.NotifyCanExecuteChanged();
        }
    }

    public bool HasPageTestArgs => PageTestArgs.Count > 0;

    /// <summary>The preview's test server, for tests that connect a pretend page to it.</summary>
    internal OverlayPreviewServer? PreviewServer => _server;

    public string PickedTestTip => _pickedTest switch
    {
        null => "",
        { Tip: { Length: > 0 } tip } => tip.Trim(),
        var t => Does(t),
    };

    static string Does(PageTest t)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(t.Event)) parts.Add($"sends {t.Event.Trim()} to the page");
        if (t.Broadcast is not null) parts.Add("sends a WebSocket broadcast (General.Custom)");
        if (!string.IsNullOrWhiteSpace(t.Recipe)) parts.Add($"runs {t.Recipe.Trim()}, simulated");
        return parts.Count == 0 ? "" : char.ToUpperInvariant(parts[0][0]) + string.Join(", then ", parts)[1..] + ".";
    }

    /// <summary>What was typed stays for each test while Cuetra is open, so switching tests does not lose it.</summary>
    void Keep()
    {
        if (_pickedTest is null) return;
        _typed[_pickedTest.Label] = PageTestArgs.ToDictionary(r => r.Name, r => r.Value, StringComparer.OrdinalIgnoreCase);
    }

    void LoadPageTests()
    {
        var was = _pickedTest?.Label;
        Keep();
        IReadOnlyList<string> problems = Array.Empty<string>();
        _pageTests = _open is null ? Array.Empty<PageTest>() : PageTests.Load(_open.FullPath, out problems);
        Report(problems);
        _pickedTest = null;
        PageTestArgs.Clear();
        Raise(nameof(HasPageTestArgs));
        Raise(nameof(PickedTestTip));
        RunPageTest.NotifyCanExecuteChanged();
        Raise(nameof(PageTestList));
        Raise(nameof(HasPageTests));
        PickedTest = _pageTests.FirstOrDefault(t => t.Label == was) ?? _pageTests.FirstOrDefault();
        Raise(nameof(PickedTest));
    }

    void Report(IReadOnlyList<string> problems)
    {
        foreach (var p in problems)
        {
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, p));
            _s.Host.Activity.Warn("overlays", $"{_open?.Name}: {p}");
        }
    }

    /// <summary>Runs the picked test with what is typed in its fields.</summary>
    public async Task RunPageTestAsync()
    {
        Message = null;
        if (_server is null || _pickedTest is not { } t) { Message = "Open a page first."; return; }
        Keep();
        var typed = PageTestArgs.ToDictionary(r => r.Name, r => r.Value, StringComparer.OrdinalIgnoreCase);
        PageTestRun run;
        try { run = PageTests.Fill(t, typed, Lookup); }
        catch (Cuetra.Core.Recipes.StepException ex) { Message = $"{t.Name}: {ex.Message}"; return; }
        if (run.Missing.Count > 0)
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, $"{t.Name}: {string.Join(", ", run.Missing.Select(m => "%" + m + "%"))} has no value here, so it was sent as written. Add it as an argument, set it on the Variables page, or type the value."));

        var why = $"(test: {t.Name})";
        if (run.Event is { } name) await _server.SendCuetraAsync(name, run.Data, why);
        if (run.Broadcast is { } text) await _server.SendCustomAsync(text, why);
        if (run.Recipe is { } recipeName) await RunTestRecipeAsync(t, recipeName, run);
    }

    async Task RunTestRecipeAsync(PageTest t, string recipeName, PageTestRun run)
    {
        var recipe = _s.Host.Runtime.Recipes.FirstOrDefault(r => r.Name.Equals(recipeName, StringComparison.OrdinalIgnoreCase));
        if (recipe is null)
        {
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, $"{t.Name}: there is no recipe called {recipeName}. Make it on Recipes, or fix the name in the tests file."));
            return;
        }
        var vars = new Dictionary<string, object?>(run.Args, StringComparer.OrdinalIgnoreCase);
        var user = string.IsNullOrWhiteSpace(TestUser) ? "TestViewer" : TestUser.Trim();
        vars.TryAdd("user", user);
        vars.TryAdd("userName", user.ToLowerInvariant());
        var result = await _s.Host.Runtime.RunAsync(recipe.Id, vars, simulated: true);
        await _s.Host.Runtime.DrainAsync();
        Add(new(DateTimeOffset.Now, result.Success ? OverlayLineKind.Note : OverlayLineKind.Warning, result.Success
            ? $"{recipe.Name} ran, simulated, with {(run.Args.Count == 0 ? "no arguments" : string.Join(", ", run.Args.Select(a => $"{a.Key} = {a.Value}")))}. What it sent to overlays is above."
            : $"{recipe.Name} stopped: {result.Error ?? "see Activity"}"));
    }
}
