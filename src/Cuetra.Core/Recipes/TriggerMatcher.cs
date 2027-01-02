using Cuetra.Core.Events;

namespace Cuetra.Core.Recipes;

/// <summary>Decides whether a trigger matches an event and explains why when it nearly did.</summary>
internal static class TriggerMatcher
{
    public enum Verdict { NoMatch, Match, Filtered }

    /// <summary>Global Variable Created, Updated, Deleted and User Global Variable Updated.</summary>
    public const string GlobalVariablePrefix = "global-variables.";

    public readonly record struct Result(Verdict Verdict, string? Reason, CommandMatching.Hit? Hit = null)
    {
        public static readonly Result No = new(Verdict.NoMatch, null);
        public static Result Yes => new(Verdict.Match, null);
        public static Result Filtered(string why) => new(Verdict.Filtered, why);
    }

    public static Result Match(Trigger trigger, ShowEvent ev, ISet<string> botLogins)
    {
        if (!trigger.Enabled) return Result.No;
        if (!SourceMatches(trigger.Source, ev.Source)) return Result.No;

        CommandMatching.Hit? hit = null;
        switch (trigger.Kind)
        {
            case TriggerKind.Command:
                if (ev.Type != EventTypes.ChatMessage || string.IsNullOrWhiteSpace(trigger.Command) || ev.Text is null) return Result.No;
                hit = CommandMatching.Find(trigger, ev.Text);
                if (hit is null) return Result.No;
                break;

            case TriggerKind.Timer:
                if (ev.Source != Timers.TimerService.Source || ev.Type != Timers.TimerService.FinishedType || string.IsNullOrWhiteSpace(trigger.Timer)) return Result.No;
                if (trigger.Timer != "*" && !string.Equals(trigger.Timer, ev.Data.GetValueOrDefault("timerId")?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                return Result.Yes;

            case TriggerKind.Event:
                if (string.Equals(trigger.Type, Hotkey.Type, StringComparison.OrdinalIgnoreCase) &&
                    (ev.Source != "cuetra" || Hotkey.Parse(trigger.Gesture) is not { } chord ||
                     chord.ToString() != ev.Data.GetValueOrDefault("hotkey") as string)) return Result.No;
                if (string.IsNullOrWhiteSpace(trigger.Type)) return Result.No;
                if (trigger.Type != "*" && !string.Equals(trigger.Type, ev.Type, StringComparison.OrdinalIgnoreCase)) return Result.No;
                // A trigger at a time (Subathon time left reached) matches only the mark it names.
                if (Catalog.NeedsAt(trigger.Type) && !AtMatches(trigger.At, ev.Data.GetValueOrDefault(Timers.Subathon.MarkKey))) return Result.No;
                // An Audio level trigger runs only for the rule it set: its input, above or below, its level and hold.
                if (string.Equals(trigger.Type, Hosting.AudioLevels.Type, StringComparison.OrdinalIgnoreCase)
                    && Hosting.AudioLevels.RuleOf(trigger)?.Key != ev.Data.GetValueOrDefault(Hosting.AudioLevels.RuleKey)?.ToString()) return Result.No;
                // Active window changed can pick one program: obs64, obs64.exe or OBS64 all match.
                if (string.Equals(trigger.Type, Hosting.ActiveWindow.ChangedType, StringComparison.OrdinalIgnoreCase)
                    && trigger.EventName is { Length: > 0 } front && front.Trim() != "*"
                    && Tools.ProcessWatchService.Key(front) != Tools.ProcessWatchService.Key(ev.Data.GetValueOrDefault(Hosting.ActiveWindow.ProgramKey)?.ToString() ?? "")) return Result.No;
                // Chat went quiet, chat is busy, viewer count and scene on for a while: only the rule it set.
                if (Hosting.ShowWatch.IsType(trigger.Type)
                    && Hosting.ShowWatch.RuleOf(trigger)?.Key != ev.Data.GetValueOrDefault(Hosting.ShowWatch.RuleKey)?.ToString()) return Result.No;
                // A custom event trigger listens for one name, from Fire custom event.
                if (string.Equals(trigger.Type, Steps.CustomEventStep.Type, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } wanted && wanted.Trim() != "*"
                    && !string.Equals(wanted.Trim(), ev.Data.GetValueOrDefault(Steps.CustomEventStep.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // Widget turned on or off can listen for one widget, by its name.
                if (string.Equals(trigger.Type, Overlays.WidgetTypes.TurnedType, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } widget && widget.Trim() != "*"
                    && !string.Equals(widget.Trim(), ev.Data.GetValueOrDefault(Overlays.WidgetTypes.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // A Webhook received trigger can listen for one webhook, by its name.
                if (string.Equals(trigger.Type, Tools.WebhookInbox.ReceivedType, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } hook && hook.Trim() != "*"
                    && !string.Equals(hook.Trim(), ev.Data.GetValueOrDefault(Tools.WebhookInbox.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // File watcher and file tail triggers can pick one watcher by name, like Streamer.bot's Watcher list.
                if ((trigger.Type.StartsWith("file-folder-watcher.", StringComparison.OrdinalIgnoreCase) || string.Equals(trigger.Type, Tools.FileWatchService.TailType, StringComparison.OrdinalIgnoreCase))
                    && trigger.EventName is { Length: > 0 } watcher && watcher.Trim() != "*"
                    && !string.Equals(watcher.Trim(), ev.Data.GetValueOrDefault(Tools.FileWatchService.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // Voice Command can pick one command by its name on Controls > Voice control.
                if (string.Equals(trigger.Type, Tools.VoiceControl.CommandType, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } spoken && spoken.Trim() != "*"
                    && !string.Equals(spoken.Trim(), ev.Data.GetValueOrDefault(Tools.VoiceControl.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // MIDI Message can pick one input by its name on Controls > MIDI.
                if (string.Equals(trigger.Type, Tools.MidiService.MessageType, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } midiIn && midiIn.Trim() != "*"
                    && !string.Equals(midiIn.Trim(), ev.Data.GetValueOrDefault(Tools.MidiService.NameKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // WebSocket client and custom server triggers can pick one client or server by name.
                if (trigger.Type.StartsWith("websocket.client.", StringComparison.OrdinalIgnoreCase) || trigger.Type.StartsWith("websocket.custom-server.", StringComparison.OrdinalIgnoreCase))
                {
                    var key = trigger.Type.StartsWith("websocket.client.", StringComparison.OrdinalIgnoreCase) ? Tools.CustomWebSockets.ClientKey : Tools.CustomWebSockets.ServerKey;
                    if (trigger.EventName is { Length: > 0 } ws && ws.Trim() != "*"
                        && !string.Equals(ws.Trim(), ev.Data.GetValueOrDefault(key)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                }
                // Process Started and Stopped can pick one program on the list: obs64, obs64.exe or OBS64 all match.
                if (trigger.Type.StartsWith("processes.", StringComparison.OrdinalIgnoreCase)
                    && trigger.EventName is { Length: > 0 } program && program.Trim() != "*"
                    && Tools.ProcessWatchService.Key(program) != Tools.ProcessWatchService.Key(ev.Data.GetValueOrDefault("executable")?.ToString() ?? "")) return Result.No;
                // Global variable triggers can watch one variable, by its name.
                if (trigger.Type.StartsWith(GlobalVariablePrefix, StringComparison.OrdinalIgnoreCase) && trigger.EventName is { Length: > 0 } variable && variable.Trim() != "*"
                    && !string.Equals(variable.Trim(), ev.Data.GetValueOrDefault("global.name")?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // A Reward redeemed trigger can listen for one reward (its id, or its name as Twitch shows it).
                if (string.Equals(trigger.Type, Rewards.RewardService.RedeemedType, StringComparison.OrdinalIgnoreCase) && trigger.Reward is { Length: > 0 } reward && reward.Trim() != "*"
                    && !string.Equals(reward.Trim(), ev.Data.GetValueOrDefault("rewardId")?.ToString(), StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(reward.Trim(), ev.Data.GetValueOrDefault("rewardName")?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // Voice triggers can watch one voice, where the message came from, and one viewer.
                if (trigger.Type.StartsWith("voice.", StringComparison.OrdinalIgnoreCase) && SpeechFiltered(trigger, ev) is { } speechWhy) return Result.Filtered(speechWhy);
                // A subathon trigger can watch one subathon (its id in Timer), or any with * or nothing.
                if (trigger.Type.StartsWith("subathon.", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(trigger.Timer) && trigger.Timer.Trim() != "*"
                    && !string.Equals(trigger.Timer.Trim(), ev.Data.GetValueOrDefault(Timers.Subathon.IdKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                // A goal trigger can watch one goal (its id in Timer), and Goal milestone one percentage (in At).
                if (trigger.Type.StartsWith("goals.", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(trigger.Timer) && trigger.Timer.Trim() != "*"
                    && !string.Equals(trigger.Timer.Trim(), ev.Data.GetValueOrDefault(Goals.GoalService.IdKey)?.ToString(), StringComparison.OrdinalIgnoreCase)) return Result.No;
                if (Catalog.NeedsPercent(trigger.Type) && (Goals.GoalMath.Mark(trigger.At) is not { } percent || Goals.GoalMath.Mark(ev.Data.GetValueOrDefault(Goals.GoalService.MarkKey)?.ToString()) != percent)) return Result.No;
                break;

            default:
                return Result.No;
        }

        // From here the trigger "nearly matched": anything that stops it gets a reason.
        if (trigger.IgnoreBots && ev.Actor is { } bot && botLogins.Contains(bot.Login))
            return Result.Filtered($"{bot.Login} is on the bot list");

        if (trigger.Roles is { Count: > 0 } roles)
        {
            var actor = ev.Actor;
            var ok = actor is not null && (actor.HasRole(Roles.Broadcaster) || roles.Any(actor.HasRole));
            if (!ok) return Result.Filtered($"needs role {string.Join(" or ", roles)}");
        }

        var said = ev.Text ?? (ev.Type.StartsWith("voice.", StringComparison.OrdinalIgnoreCase) ? ev.Data.GetValueOrDefault("speechText")?.ToString() : null);
        if (!string.IsNullOrEmpty(trigger.TextContains) && !(said?.Contains(trigger.TextContains, StringComparison.OrdinalIgnoreCase) ?? false))
            return Result.Filtered($"message does not contain \"{trigger.TextContains}\"");

        if (trigger.Gif is { Length: > 0 } gif && gif.Trim() is var want && want is GifWith or GifWithout)
        {
            var has = ev.Data.GetValueOrDefault("hasGif") is true || string.Equals(ev.Data.GetValueOrDefault("hasGif")?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            if (want == GifWith && !has) return Result.Filtered("the message has no GIF");
            if (want == GifWithout && has) return Result.Filtered("the message has a GIF");
        }

        return Result.Yes with { Hit = hit };
    }

    /// <summary>Trigger.Gif: only messages with a GIF, or only ones without.</summary>
    public const string GifWith = "with", GifWithout = "without";

    static string? SpeechFiltered(Trigger trigger, ShowEvent ev)
    {
        string Data(string key) => ev.Data.GetValueOrDefault(key)?.ToString() ?? "";
        if (ev.Type.StartsWith("voice.sound", StringComparison.OrdinalIgnoreCase))
        {
            // Sound triggers pick a sound in the voice filter, and leave replays out unless they ask for them,
            // so playing a message again does not run its recipes twice.
            if (trigger.Voice is { Length: > 0 } sound && sound.Trim() != "*" && !string.Equals(sound.Trim().Trim('[', ']'), Data("soundName"), StringComparison.OrdinalIgnoreCase))
                return $"not the {sound.Trim()} sound";
            if (string.IsNullOrWhiteSpace(trigger.SpeechFrom) && Data("speechFrom") == Voice.SpeechFrom.Replay) return "a replay";
        }
        else if (trigger.Voice is { Length: > 0 } voice && voice.Trim() != "*"
            && !Data("speechVoice").Split(" + ", StringSplitOptions.TrimEntries).Contains(voice.Trim(), StringComparer.OrdinalIgnoreCase))
            return $"not in the {voice.Trim()} voice";
        if (trigger.SpeechFrom is { Length: > 0 } from && from.Trim() != "*")
        {
            var wanted = from.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!wanted.Contains(Data("speechFrom"), StringComparer.OrdinalIgnoreCase)) return $"not from {string.Join(" or ", wanted)}";
        }
        if (trigger.Viewer is { Length: > 0 } viewer && viewer.Trim() != "*"
            && !string.Equals(viewer.Trim().TrimStart('@'), Data("speechUser"), StringComparison.OrdinalIgnoreCase))
            return $"not read as {viewer.Trim()}";
        return null;
    }

    static bool AtMatches(string? at, object? mark) =>
        Timers.TimerSnapshot.ParseDuration(at ?? "") is { } want &&
        long.TryParse(mark?.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var got) && got == want;

    /// <summary>Empty or * is any platform; "twitch,kick" is either of them.</summary>
    internal static bool SourceMatches(string? wanted, string actual) =>
        string.IsNullOrWhiteSpace(wanted) || wanted == "*" ||
        wanted.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(w => w == "*" || string.Equals(w, actual, StringComparison.OrdinalIgnoreCase));

    internal static string FirstWord(string text)
    {
        var t = text.TrimStart();
        var end = 0;
        while (end < t.Length && !char.IsWhiteSpace(t[end])) end++;
        return t[..end];
    }

    /// <summary>The standard argument bag for an event. Same names in every recipe, whatever triggered it.</summary>
    public static Dictionary<string, object?> BuildVars(ShowEvent ev, Trigger? trigger, CommandMatching.Hit? hit = null)
    {
        var v = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["eventId"] = ev.Id,
            ["eventSource"] = ev.Source,
            ["eventType"] = ev.Type,
            // No actor (timers, system events): leave platform empty so chat.send uses the joined channel.
            ["platform"] = ev.Actor?.Platform,
            ["channel"] = ev.Channel,
            ["simulated"] = ev.Simulated,
        };

        if (ev.Actor is { } a)
        {
            v["user"] = a.DisplayName;
            v["displayName"] = a.DisplayName;
            v["userName"] = a.Login;
            v["userId"] = a.UserId;
            v["isBroadcaster"] = a.HasRole(Roles.Broadcaster);
            v["isMod"] = a.HasRole(Roles.Moderator) || a.HasRole(Roles.Broadcaster);
            v["isVip"] = a.HasRole(Roles.Vip);
            v["isSub"] = a.HasRole(Roles.Subscriber);
        }

        if (ev.Text is { } text)
        {
            v["message"] = text;
            v["msgId"] = ev.Id;

            var trimmed = text.Trim();
            var first = FirstWord(trimmed);
            var rest = trimmed.Length > first.Length ? trimmed[first.Length..].Trim() : "";
            if (trigger?.Kind == TriggerKind.Command)
            {
                hit ??= CommandMatching.Find(trigger, text);
                v["command"] = hit?.Command ?? first;
                rest = hit?.Input ?? rest;
                v["rawInput"] = rest;
                var words = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                v["inputCount"] = words.Length;
                for (var i = 0; i < words.Length; i++) v[$"input{i}"] = words[i];
                v["targetUser"] = words.Length > 0 ? words[0].TrimStart('@') : "";
            }
        }

        foreach (var kv in ev.Data) v.TryAdd(kv.Key, kv.Value); // adapter extras never overwrite the standard names
        return v;
    }
}
