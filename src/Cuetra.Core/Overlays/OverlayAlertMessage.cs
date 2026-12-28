using System.Text.RegularExpressions;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Overlays;

/// <summary>
/// Some alert pages never listen for cheers or subs themselves. They wait for a message that a Streamer.bot
/// action broadcasts, with a name for the page (its context) and an alertType. This finds that name in the
/// page's code and makes ordinary recipes that send the same message, one for each kind of alert, so they
/// can be edited, turned off or replaced like any other.
/// </summary>
public sealed partial record OverlayAlertMessage(string Context, string Event)
{
    [GeneratedRegex("""\b(?:const|let|var)\s+\w*context\w*\s*=\s*["'`]([^"'`$]{1,100})["'`]|\bcontext\b["'\])]*\s*[!=]==?\s*["'`]([^"'`$]{1,100})["'`]""", RegexOptions.IgnoreCase)] private static partial Regex Contexts();

    public static OverlayAlertMessage? In(string code)
    {
        if (!code.Contains("alertType", StringComparison.Ordinal) || Contexts().Match(code) is not { Success: true } m) return null;
        var word = new[] { "timed", "alert", "show" }.FirstOrDefault(w => Regex.IsMatch(code, $"""[=!]==?\s*["'`]{w}["'`]|case\s+["'`]{w}["'`]"""));
        return new(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, word ?? "alert");
    }

    /// <summary>The recipes for one overlay, not added yet.</summary>
    public IReadOnlyList<Recipe> Recipes(OverlayEntry e)
    {
        Recipe Make(string id, string name, string source, string type, string fields, string who = """
            "user": "%user%", "displayName": "%user%", "userName": "%userName%"
            """)
        {
            var send = new Step { Kind = "websocket.broadcast" };
            send.Args["message"] = $$"""
                {
                  "context": {{System.Text.Json.JsonSerializer.Serialize(Context)}},
                  "event": {{System.Text.Json.JsonSerializer.Serialize(Event)}},
                  "data": { {{fields}}, {{who}}, "durationMs": 10000, "playAlertSound": true }
                }
                """;
            return new Recipe
            {
                Id = $"overlay-{e.Id}-{id}", Name = $"{e.Name}: {name}",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = source, Type = type, IgnoreBots = false } }, Steps = { send },
            };
        }
        const string Tip = """
            "user": "%user%", "displayName": "%user%", "userName": ""
            """;
        const string Tier = """
            "tier": "%tier%", "isPrime": "%isPrime%"
            """;
        var gift = Make("gift", "gifted sub", "twitch", EventTypes.GiftSubscription, """
            "alertType": "gift", "gifts": 1, "recipient": "%recipient%", "tier": "%tier%"
            """);
        // A gift bomb has its own alert, so the subs inside it stay quiet.
        var bomb = new Step { Kind = "if", Then = [new Step { Kind = "stop" }] };
        bomb.Args["left"] = "%fromGiftBomb%"; bomb.Args["op"] = "isTrue";
        gift.Steps.Insert(0, bomb);
        return
        [
            Make("cheer", "bits", "twitch", "chat.cheer", """
                "alertType": "cheer", "bits": %bits%, "message": "%message%"
                """),
            Make("sub", "new sub", "twitch", EventTypes.Subscription, $"\"alertType\": \"sub\", \"months\": %months%, {Tier}"),
            Make("resub", "resub", "twitch", EventTypes.Resubscription, $"\"alertType\": \"resub\", \"months\": %months%, \"message\": \"%message%\", {Tier}"),
            gift,
            Make("bomb", "gift bomb", "twitch", "subscriptions.gift-bomb", """
                "alertType": "giftbomb", "gifts": %gifts%, "tier": "%tier%"
                """),
            Make("raid", "raid", "twitch", EventTypes.Raid, """
                "alertType": "raid", "viewers": %viewers%
                """),
            Make("tip", "StreamElements tip", TipEvents.StreamElements, TipEvents.StreamElementsTip, """
                "alertType": "donation", "amount": "%tipAmount%", "currency": "%tipCurrency%", "message": "%tipMessage%"
                """, Tip),
            Make("donation", "Streamlabs tip", TipEvents.Streamlabs, TipEvents.StreamlabsDonation, """
                "alertType": "donation", "amount": "%donationAmount%", "currency": "%donationCurrency%", "message": "%donationMessage%"
                """, Tip),
            Make("superchat", "Super Chat", "youtube", "chat.super-chat", """
                "alertType": "donation", "amount": "%amount%", "currency": "%currencyCode%", "message": "%message%"
                """),
        ];
    }

    /// <summary>Adds them in a group named after the overlay. Ones you already have stay as you left them. Returns how many were added.</summary>
    public int AddRecipes(ShowHost host, OverlayEntry e)
    {
        var group = e.Name + " alerts";
        var have = GroupFiles.ReadIds(host.Paths.Recipes);
        var add = Recipes(e).Where(r => !have.Contains(r.Id)).ToList();
        foreach (var r in add)
        {
            r.Group = group;
            GroupFiles.Upsert(GroupFiles.PathForGroup(host.Paths.Recipes, group), group, r);
        }
        if (add.Count == 0) return 0;
        host.ReloadRecipes();
        host.Activity.Info("overlays", $"Added {add.Count} recipes to {group}. They send {e.Name} the message it waits for on bits, subs, gifts, raids and tips.");
        return add.Count;
    }
}
