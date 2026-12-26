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
    /// The buttons for one place, in recipe order. A button shows as long as its own trigger is on,
    /// also when its recipe is turned off: clicking it is you running the recipe, like Run now.
    /// </summary>
    public static IReadOnlyList<QuickAction> For(RecipeRuntime runtime, string where) =>
        runtime.Recipes
            .SelectMany(r => r.Triggers.Where(t => t.Enabled && t.Kind == TriggerKind.Event && string.Equals(t.Type, where, StringComparison.OrdinalIgnoreCase))
                .Select(t => new QuickAction(r.Id, string.IsNullOrWhiteSpace(t.Name) ? r.Name : t.Name!.Trim(), where, t.Icon ?? r.Icon, t.Color ?? r.Color, string.IsNullOrWhiteSpace(t.Platform) ? null : t.Platform.Trim(), t.Collapse)))
            .GroupBy(a => (a.RecipeId, a.Label)).Select(g => g.First())
            .ToList();

    /// <summary>
    /// Runs the recipe for a click. The viewer, message and event become the run's variables, as if
    /// the recipe had been set off by them: %user%, %message%, %msgId%, and the event's own.
    /// </summary>
    public static Task<RunResult> RunAsync(RecipeRuntime runtime, QuickAction action, ChatMessage? message = null, Actor? viewer = null, ShowEvent? clicked = null)
    {
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["quickAction"] = action.Label };
        if (clicked is not null)
        {
            foreach (var (k, v) in clicked.Data) data[k] = v;
            data["clickedEventType"] = clicked.Type;
            data["clickedEventSource"] = clicked.Source;
        }
        var who = viewer ?? message?.Author ?? clicked?.Actor;
        var ev = new ShowEvent
        {
            Source = Source,
            Type = action.Where,
            Actor = who,
            Channel = message?.Channel ?? clicked?.Channel,
            Text = message?.Text ?? clicked?.Text,
            Data = data,
        };
        var vars = new Dictionary<string, object?>(data, StringComparer.OrdinalIgnoreCase);
        if (message is not null) { vars["message"] = message.Text; vars["msgId"] = message.Id; vars["rawInput"] = message.Text; }
        if (who is not null) { vars["targetUser"] = who.DisplayName; vars["targetUserName"] = who.Login; vars["targetUserId"] = who.UserId; vars["targetPlatform"] = who.Platform; }
        return runtime.RunAsync(action.RecipeId, vars, ev);
    }
}
