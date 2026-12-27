using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Settings > Show starter recipes. On by default so new streamers find them; veterans turn it off
/// and every page's Starter recipes panel goes away. Saved in preferences.json.
/// </summary>
public sealed class StarterSwitch
{
    bool _show = true;
    Action<bool>? _save;

    /// <summary>Called once the preferences are read.</summary>
    public void Load(bool show, Action<bool> save) { _show = show; _save = save; Changed?.Invoke(); }

    public bool Show
    {
        get => _show;
        set
        {
            if (_show == value) return;
            _show = value;
            _save?.Invoke(value);
            Changed?.Invoke();
        }
    }

    public event Action? Changed;
}

/// <summary>One starter recipe on a page: what it does, and Add (or Added once it is in your recipes).</summary>
public sealed class StarterRow : ObservableObject
{
    bool _added;
    public StarterRow(StarterRecipe starter, bool added, IconImage image, Action<StarterRow> add)
    {
        Starter = starter;
        _added = added;
        Image = image;
        Add = new RelayCommand(() => add(this), () => !_added);
    }
    public StarterRecipe Starter { get; }
    public string Title => Starter.Title;
    public string Blurb => Starter.Blurb;
    public IconImage Image { get; }
    public RelayCommand Add { get; }
    public bool IsAdded { get => _added; set { if (Set(ref _added, value)) { Raise(nameof(AddText)); Add.NotifyCanExecuteChanged(); } } }
    public string AddText => _added ? "Added" : "Add";
}

/// <summary>
/// The Starter recipes panel a page shows, below the page's own content: a small header that folds
/// open to its ready-made recipes, one click each. Hidden when Settings > Show starter recipes is off. Shown on Voice > Speak, Sounds, Currencies, Timers,
/// Quotes, Rewards and Commands.
/// </summary>
public sealed class StarterPanel : ObservableObject
{
    readonly ShowHost _host;
    StarterSwitch _switch = new();
    string? _message;
    bool _problem;

    public StarterPanel(ShowHost host, string page, StarterSwitch? show = null)
    {
        _host = host;
        Page = page;
        var added = StarterRecipes.Added(host.Paths);
        foreach (var s in StarterRecipes.For(page))
            Rows.Add(new StarterRow(s, added.Contains(s.Id), IconImage.Resolve(s.Icon, host.Icons), AddRow));
        Attach(show ?? _switch);
        HideAll = new RelayCommand(() => _switch.Show = false);
        Toggle = new RelayCommand(() => IsOpen = !IsOpen);
        host.RecipesReloaded += _ => Refresh();
    }

    public string Page { get; }
    public ObservableCollection<StarterRow> Rows { get; } = new();

    /// <summary>Follows the app-wide switch. Pages made before the session is known call this with it.</summary>
    public void Attach(StarterSwitch show)
    {
        _switch.Changed -= OnSwitch;
        _switch = show;
        _switch.Changed += OnSwitch;
        Raise(nameof(Visible));
    }

    void OnSwitch() => Raise(nameof(Visible));

    public bool Visible => _switch.Show && Rows.Count > 0;

    bool _open;

    /// <summary>The panel sits at the bottom of its page as one quiet line that folds open. Closed until clicked.</summary>
    public bool IsOpen { get => _open; set { if (Set(ref _open, value)) Raise(nameof(Chevron)); } }
    public RelayCommand Toggle { get; }

    /// <summary>Segoe Fluent chevron: right when folded, down when open.</summary>
    public string Chevron => _open ? "\uE70D" : "\uE76C";

    /// <summary>Beside the header, like 3 ready, 1 added.</summary>
    public string CountText
    {
        get
        {
            var added = Rows.Count(r => r.IsAdded);
            return added == 0 ? $"{Rows.Count} ready" : $"{Rows.Count} ready, {added} added";
        }
    }

    /// <summary>Hide: turns Settings > Show starter recipes off, for every page.</summary>
    public RelayCommand HideAll { get; }

    /// <summary>What happened after Add: added, or what to do first.</summary>
    public string? Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => !string.IsNullOrEmpty(_message);
    public bool IsProblem { get => _problem; private set => Set(ref _problem, value); }

    /// <summary>Marks rows added or not again, after recipes change on disk or are deleted.</summary>
    public void Refresh()
    {
        var added = StarterRecipes.Added(_host.Paths);
        foreach (var r in Rows) r.IsAdded = added.Contains(r.Starter.Id);
        Raise(nameof(CountText));
    }

    void AddRow(StarterRow row)
    {
        try
        {
            StarterRecipes.Add(_host, row.Starter.Id);
            row.IsAdded = true;
            Raise(nameof(CountText));
            IsProblem = false;
            Message = $"Added {row.Title} to Recipes, in {row.Starter.Group}. Change it there like any recipe.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or Core.Rewards.RewardException)
        {
            IsProblem = true;
            Message = $"Could not add {row.Title}: {ex.Message}";
            _host.Activity.Error("recipe", Message);
        }
    }
}
