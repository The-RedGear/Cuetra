using Cuetra.Core.Viewers;
using Cuetra.Core.Icons;
using Cuetra.Core.Variables;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Hosting;

/// <summary>
/// The composition root every surface shares (desktop app, headless runner, tests). It owns the
/// services and wires the spine: event in, recipe runtime, effects out, all traced in Activity.
/// Platform adapters live in their own projects and plug in through ChatHub.
/// </summary>
public sealed class ShowHost : IAsyncDisposable
{
    readonly IDisposable _runtimeSubscription;

    public ShowHost(UserDataPaths paths, TimeProvider? time = null, bool writeLogFiles = true)
    {
        Paths = paths.EnsureCreated();
        Activity = new ActivityLog(writeLogFiles ? Paths.Logs : null);
        Bus = new EventBus(Activity);
        Chat = new ChatHub(Bus, Activity);
        Points = new PointsLedger(Paths.Currencies, Activity);
        Secrets = new SecretStore(Paths.Secrets);
        Steps = StepRegistry.CreateDefault();
        Store = new RecipeStore(Paths.Recipes, Steps, Activity, Path.Combine(Paths.Backups, "Deleted"));
        Timers = new TimerService(Paths.Timers, Bus, Activity, time, runTickLoop: time is null);
        Variables = new VariableStore(Paths.Variables, Activity, time);
        Icons = new IconLibrary(Paths.Icons, Activity);
        Groups = new ViewerGroups(Paths.Groups, Activity);
        FirstWords = new FirstWordsService(Paths.Services, Bus, Chat, Groups, Activity);
        Runtime = new RecipeRuntime(Activity, Chat, Points, Steps, time, Timers, Variables);

        _runtimeSubscription = Bus.Subscribe("recipes", Runtime.HandleEventAsync);

        if (StarterContent.InstallIfEmpty(Paths, Points, Timers))
            Activity.Info("host", "Installed starter recipes and Cog Coins. Open UserData/Recipes to see how they work.");

        ReloadRecipes();
        Activity.Info("host", $"Cuetra ready. UserData: {Paths.Root}");
    }

    public UserDataPaths Paths { get; }
    public ActivityLog Activity { get; }
    public EventBus Bus { get; }
    public ChatHub Chat { get; }
    public PointsLedger Points { get; }
    public SecretStore Secrets { get; }
    public StepRegistry Steps { get; }
    public RecipeStore Store { get; }
    public RecipeRuntime Runtime { get; }
    public TimerService Timers { get; }
    public VariableStore Variables { get; }
    public IconLibrary Icons { get; }
    public ViewerGroups Groups { get; }
    public FirstWordsService FirstWords { get; }

    /// <summary>Fetches icons from icones.js.org by code. Replaceable for tests.</summary>
    public IconifyClient Iconify { get; set; } = new(SharedHttp);

    static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    public RecipeLoadReport LastLoad { get; private set; } = new(Array.Empty<Recipe>(), Array.Empty<QueueDefinition>(), Array.Empty<RecipeProblem>());

    public event Action<RecipeLoadReport>? RecipesReloaded;

    public RecipeLoadReport ReloadRecipes()
    {
        // Recipe files dropped in the old one-recipe layout are folded into their group's file.
        try { Store.MoveSingleFilesIntoGroups(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Activity.Error("recipes", $"Could not move recipe files into group files: {ex.Message}"); }
        var report = Store.LoadAll();
        Runtime.Load(report.Recipes, report.Queues);
        LastLoad = report;
        try { RecipesReloaded?.Invoke(report); } catch { }
        return report;
    }

    /// <summary>
    /// Re-reads everything editable on disk: recipes, queues, timers and currencies. Use it after
    /// editing files in UserData by hand (or after someone else adds recipes) while Cuetra is open.
    /// </summary>
    public string ReloadAll()
    {
        var recipes = ReloadRecipes();
        var timers = Timers.Reload();
        var currencies = Points.ReloadCurrencies();
        Variables.Reload();
        Icons.Reload();
        Groups.Reload();
        FirstWords.Reload();
        var problems = recipes.Problems.Select(p => p.File).Distinct().Count();
        var summary = $"Reloaded {recipes.Recipes.Count} recipe(s), {Math.Max(timers, 0)} timer(s), {currencies} currenc{(currencies == 1 ? "y" : "ies")}"
                      + (problems > 0 ? $". {problems} recipe file(s) have problems, see Recipes." : ".");
        Activity.Write(problems > 0 || timers < 0 ? ActivityLevel.Warning : ActivityLevel.Info, "host", summary, null, null, false);
        return summary;
    }

    /// <summary>
    /// Feeds a fake chat message through the real pipeline. Recipes run for real, but chat sends
    /// and point changes are marked simulated and do not touch real chat or real balances.
    /// </summary>
    /// <summary>
    /// Fires a simulated event for a trigger to every recipe, the way the real thing would, so you
    /// can see everything that reacts to it together. Returns the runs it started.
    /// </summary>
    public async Task<IReadOnlyList<RunRecord>> SimulateEveryoneAsync(Trigger trigger)
    {
        var ev = Simulation.EventFor(trigger);
        if (ev.Type == EventTypes.ChatMessage && ev.Actor is { } a)
            await Chat.IngestAsync(new ChatMessage(ev.Id, ev.Source, ev.Channel ?? "simulated", a, ev.Text ?? "", ev.At, Simulated: true)).ConfigureAwait(false);
        else
            await Bus.PublishAsync(ev).ConfigureAwait(false);
        await Runtime.DrainAsync().ConfigureAwait(false);
        return Runtime.History.Recent().Where(r => r.EventId == ev.Id || (ev.Type == EventTypes.ChatMessage && r.EventId == ev.Id + ":first")).Reverse().ToList();
    }

    public Task SimulateChatAsync(string login, string text, string platform = "twitch", string channel = "simulated", params string[] roles)
    {
        var actor = new Actor(platform, "sim-" + login.ToLowerInvariant(), login.ToLowerInvariant(), login, roles);
        return Chat.IngestAsync(new ChatMessage(Guid.NewGuid().ToString("n"), platform, channel, actor, text, DateTimeOffset.UtcNow, Simulated: true));
    }

    public async ValueTask DisposeAsync()
    {
        _runtimeSubscription.Dispose();
        FirstWords.Dispose();
        await Timers.DisposeAsync().ConfigureAwait(false);
        await Runtime.DisposeAsync().ConfigureAwait(false);
        Points.Dispose();
        await Activity.DisposeAsync().ConfigureAwait(false);
    }
}
