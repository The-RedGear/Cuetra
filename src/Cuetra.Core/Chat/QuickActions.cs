using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Chat;

/// <summary>A recipe button in the Chat window: on the chat bar, on a viewer, on a message or on an event.</summary>
public sealed record QuickAction(string RecipeId, string Label, string Where, string? Icon, string? Color, string? Platform = null, bool Collapsed = false)
{
    /// <summary>Whether the button shows on something from this platform.</summary>
    public bool On(string? platform) => string.IsNullOrEmpty(Platform) || string.Equals(Platform, platform, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Quick actions: recipes with a Quick action trigger show as buttons in the Chat window, and run
/// with the viewer, message or event they were clicked on. A trigger's Name is the button's label.
/// </summary>
public static class QuickActions
{
    public const string Source = "cuetra";
    public const string Global = "chat.quick-global";
    public const string Viewer = "chat.quick-viewer";
    public const string Message = "chat.quick-message";
    public const string Event = "chat.quick-event";
    public static readonly string[] All = [Global, Viewer, Message, Event];

    /// <summary>
    /// The buttons for one place, in the order you dragged them into (then recipe order). A button shows as long as its own trigger is on,
    /// also when its recipe is turned off: clicking it is you running the recipe, like Run now.
    /// </summary>
    public static IReadOnlyList<QuickAction> For(RecipeRuntime runtime, string where) =>
        runtime.Recipes
            .SelectMany(r => r.Triggers.Where(t => t.Enabled && t.Kind == TriggerKind.Event && string.Equals(t.Type, where, StringComparison.OrdinalIgnoreCase))
                .Select(t => (r, t)))
            .OrderBy(x => x.t.Order ?? int.MaxValue)
            .Select(x => new QuickAction(x.r.Id, string.IsNullOrWhiteSpace(x.t.Name) ? x.r.Name : x.t.Name!.Trim(), where, x.t.Icon ?? x.r.Icon, x.t.Color ?? x.r.Color,
                string.IsNullOrWhiteSpace(x.t.Platform) ? null : x.t.Platform.Trim(), x.t.Collapse))
            .GroupBy(a => (a.RecipeId, a.Label)).Select(g => g.First())
            .ToList();

    /// <summary>
    /// Runs the recipe for a click. The viewer, message and event become the run's variables, as if
    /// the recipe had been set off by them: %user%, %message%, %msgId%, and the event's own.
    /// With <paramref name="simulateAs"/> (Simulate as a viewer is on) it runs as a simulation, set
    /// off by that fake viewer: nothing reaches real chat, OBS or a platform. The clicked line's
    /// viewer stays the target.
    /// A simulated message, event or viewer makes it a simulation too, one that never changes stats, but shows and
    /// sounds for real on this PC: see <see cref="PracticeSteps"/>. Say so with
    /// <paramref name="onSimulated"/> when only the viewer is passed on from a simulated line.
    /// </summary>
    public static Task<RunResult> RunAsync(RecipeRuntime runtime, QuickAction action, ChatMessage? message = null, Actor? viewer = null, ShowEvent? clicked = null, Actor? simulateAs = null, bool onSimulated = false)
    {
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["quickAction"] = action.Label };
        if (clicked is not null)
        {
            foreach (var (k, v) in clicked.Data) data[k] = v;
            data["clickedEventType"] = clicked.Type;
            data["clickedEventSource"] = clicked.Source;
        }
        var who = viewer ?? message?.Author ?? clicked?.Actor;
        // A button on a simulated line runs as a simulation: nothing leaves this PC.
        var practice = onSimulated || message?.Simulated == true || clicked?.Simulated == true || Simulation.IsSimulated(who);
        var simulated = practice || simulateAs is not null;
        var ev = new ShowEvent
        {
            Simulated = simulated,
            Practice = practice,
            Source = Source,
            Type = action.Where,
            Actor = simulateAs ?? who,
            Channel = message?.Channel ?? clicked?.Channel,
            Text = message?.Text ?? clicked?.Text,
            Data = data,
        };
        var vars = new Dictionary<string, object?>(data, StringComparer.OrdinalIgnoreCase);
        if (message is not null) { vars["message"] = message.Text; vars["msgId"] = message.Id; vars["rawInput"] = message.Text; }
        if (simulateAs is not null && who is null) who = simulateAs;
        if (who is not null) { vars["targetUser"] = who.DisplayName; vars["targetUserName"] = who.Login; vars["targetUserId"] = who.UserId; vars["targetPlatform"] = who.Platform; }
        return runtime.RunAsync(action.RecipeId, vars, ev, simulated);
    }
}

/// <summary>One quick action button as it is saved: a trigger on a recipe, at its place in the trigger list.</summary>
public sealed record QuickActionSlot(string RecipeId, int Index, string Where, string Label, string? Title, string? Icon, string? Color,
    string? Platform, bool Collapse, string RecipeName, bool RecipeOff)
{
    /// <summary>"recipeId/3": names the button for the OBS dock. Goes stale when the recipe's triggers change.</summary>
    public string Key => $"{RecipeId}/{Index}";

    public QuickAction Action => new(RecipeId, Label, Where, Icon, Color, Platform, Collapse);
}

/// <summary>
/// Making and changing quick actions: the Chat settings page and the OBS dock both go through here,
/// so a button made in one shows in the other. Each change loads the recipe from disk, changes it,
/// checks it, saves it and reloads recipes. A problem comes back as a sentence and goes to Activity.
/// </summary>
public static class QuickActionEdits
{
    /// <summary>Every button in one place, from every recipe (turned off ones too), in the order the chat shows them.</summary>
    public static IReadOnlyList<QuickActionSlot> Slots(RecipeRuntime runtime, string where)
    {
        var list = new List<(int? Order, QuickActionSlot Slot)>();
        foreach (var r in runtime.Recipes)
            for (var i = 0; i < r.Triggers.Count; i++)
                if (r.Triggers[i] is { Enabled: true, Kind: TriggerKind.Event } t && string.Equals(t.Type, where, StringComparison.OrdinalIgnoreCase))
                    list.Add((t.Order, new QuickActionSlot(r.Id, i, where, string.IsNullOrWhiteSpace(t.Name) ? r.Name : t.Name!.Trim(), t.Name, t.Icon ?? r.Icon, t.Color ?? r.Color,
                        string.IsNullOrWhiteSpace(t.Platform) ? null : t.Platform.Trim(), t.Collapse, r.Name, !r.Enabled)));
        return list.OrderBy(x => x.Order ?? int.MaxValue).Select(x => x.Slot).ToList();
    }

    /// <summary>
    /// Saves a new order for one place's buttons: each gets its place number, in every recipe it is in.
    /// All recipes are checked before any is saved. Null when it worked, else what went wrong, in words.
    /// </summary>
    public static string? Reorder(Hosting.ShowHost host, string where, IReadOnlyList<(string RecipeId, int Index)> order)
    {
        try
        {
            var all = host.Store.LoadAll().Recipes;
            var changed = new List<Recipe>();
            for (var n = 0; n < order.Count; n++)
            {
                var (id, index) = order[n];
                var recipe = all.FirstOrDefault(r => r.Id == id)
                    ?? throw new InvalidOperationException("one of its recipes is not there any more. It may have been deleted.");
                var t = At(recipe, index, where);
                if (t.Order == n + 1) continue;
                t.Order = n + 1;
                if (!changed.Contains(recipe)) changed.Add(recipe);
            }
            foreach (var r in changed)
                if (host.Store.Validate(r) is { Count: > 0 } issues) throw new InvalidOperationException($"{r.Name}: {string.Join(" ", issues)}");
            foreach (var r in changed) host.Store.Save(r);
            if (changed.Count > 0) host.ReloadRecipes();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            host.Activity.Error("ui", $"Quick action: could not move it: {ex.Message}");
            return $"Could not move it: {ex.Message}";
        }
    }

    /// <summary>The trigger at a slot, or a clear error when the recipe changed since the list was drawn.</summary>
    public static Trigger At(Recipe r, int index, string where) =>
        index >= 0 && index < r.Triggers.Count && r.Triggers[index] is { Kind: TriggerKind.Event } t && string.Equals(t.Type, where, StringComparison.OrdinalIgnoreCase)
            ? t : throw new InvalidOperationException($"{r.Name} changed since the list was drawn. Try again.");

    /// <summary>A new quick action trigger for a place.</summary>
    public static Trigger NewTrigger(string where, string? title, string? icon = null, string? color = null, string? platform = null, bool collapse = false) =>
        new() { Kind = TriggerKind.Event, Source = QuickActions.Source, Type = where, Name = Blank(title), Icon = Blank(icon), Color = Blank(color), Platform = Blank(platform), Collapse = collapse };

    /// <summary>Changes one recipe on disk. Null when it worked, else what went wrong, in words.</summary>
    public static string? ChangeRecipe(Hosting.ShowHost host, string recipeId, string what, Action<Recipe> change)
    {
        try
        {
            var recipe = host.Store.LoadAll().Recipes.FirstOrDefault(r => r.Id == recipeId)
                ?? throw new InvalidOperationException("its recipe is not there any more. It may have been deleted.");
            change(recipe);
            var issues = host.Store.Validate(recipe);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            host.Store.Save(recipe);
            host.ReloadRecipes();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            host.Activity.Error("ui", $"Quick action: could not {what}: {ex.Message}");
            return $"Could not {what}: {ex.Message}";
        }
    }

    /// <summary>
    /// A new recipe that holds this button, turned off and with no steps yet, for the dock's New recipe.
    /// Its steps are added in Cuetra. Returns the new recipe's id, or the problem.
    /// </summary>
    public static (string? Id, string? Error) NewRecipe(Hosting.ShowHost host, Trigger trigger, string name)
    {
        try
        {
            // The same starting point as New recipe on the Recipes page: turned off, ready for steps.
            var recipe = host.Store.Create(name, null, host.Store.LoadAll().Recipes.Select(r => r.Id));
            recipe.Enabled = false;
            recipe.Triggers.Add(trigger);
            host.Store.Save(recipe);
            host.ReloadRecipes();
            host.Activity.Info("ui", $"Quick action: made the recipe {name} for it. It starts turned off: add its steps under Recipes.");
            return (recipe.Id, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            host.Activity.Error("ui", $"Quick action: could not make a recipe for it: {ex.Message}");
            return (null, $"Could not make a recipe for it: {ex.Message}");
        }
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
