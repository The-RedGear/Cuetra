using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Viewers;

public enum FirstWordsAction { Fire, Skip }

/// <summary>What First Words does for viewers in one group. Rules are checked top to bottom; the first match decides.</summary>
public sealed class FirstWordsRule
{
    public string Group { get; set; } = "Everyone";
    public FirstWordsAction Action { get; set; } = FirstWordsAction.Fire;

    /// <summary>Optional: a message Cuetra says straight away, no recipe needed. %user% and friends work.</summary>
    public string? Greeting { get; set; }
}

public sealed class FirstWordsSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Platforms First Words listens on. Null (left out) means all, including ones added later.</summary>
    public List<string>? Platforms { get; set; }
    public bool IgnoreBots { get; set; } = true;
    /// <summary>Checked top to bottom. No rules (or no match) means everyone gets First Words.</summary>
    public List<FirstWordsRule> Rules { get; set; } = new();
}

public sealed record SpokenViewer(string Platform, string UserId, string Name, string Group, bool Fired, DateTimeOffset At, bool Simulated);

/// <summary>
/// First Words as a service: the first chat message from each viewer this session raises a
/// chat.first event (and can greet them), on the platforms you pick, differently per viewer group.
/// Simulated chat keeps its own list, so testing never uses up a real viewer's first words.
/// </summary>
public sealed class FirstWordsService : IDisposable
{
    readonly EventBus _bus;
    readonly ChatHub _chat;
    readonly ViewerGroups _groups;
    readonly ActivityLog _activity;
    readonly string _path;
    readonly object _gate = new();
    readonly Dictionary<string, SpokenViewer> _spoken = new(StringComparer.OrdinalIgnoreCase);
    readonly IDisposable _subscription;
    FirstWordsSettings _settings = new();

    public FirstWordsService(string servicesDirectory, EventBus bus, ChatHub chat, ViewerGroups groups, ActivityLog activity)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, "first-words.json");
        _bus = bus;
        _chat = chat;
        _groups = groups;
        _activity = activity;
        Reload();
        _subscription = bus.Subscribe("first-words", OnEventAsync);
    }

    public event Action? Changed;

    public FirstWordsSettings Settings { get { lock (_gate) return Copy(_settings); } }

    /// <summary>Who has spoken this session, newest first (live chat only unless asked).</summary>
    public IReadOnlyList<SpokenViewer> Spoken(bool includeSimulated = false)
    {
        lock (_gate) return _spoken.Values.Where(v => includeSimulated || !v.Simulated).OrderByDescending(v => v.At).ToList();
    }

    public int Count => Spoken().Count;

    public void Save(FirstWordsSettings settings)
    {
        var clean = Copy(settings);
        clean.Rules = clean.Rules.Where(r => !string.IsNullOrWhiteSpace(r.Group)).ToList();
        lock (_gate) { _settings = clean; AtomicFile.WriteJson(_path, clean); }
        Raise();
    }

    public void Reset()
    {
        lock (_gate) _spoken.Clear();
        _activity.Info("chat", "First Words reset. Everyone's next message counts as their first.");
        Raise();
    }

    /// <summary>Forget one viewer, so their next message counts as their first again.</summary>
    public void Forget(string platform, string userId)
    {
        lock (_gate)
            foreach (var k in _spoken.Where(kv => kv.Value.Platform == platform && kv.Value.UserId == userId).Select(kv => kv.Key).ToList())
                _spoken.Remove(k);
        Raise();
    }

    public void Reload()
    {
        try { lock (_gate) _settings = AtomicFile.ReadJson<FirstWordsSettings>(_path) ?? new(); }
        catch (JsonException ex) { _activity.Error("chat", $"Services/first-words.json could not be read: {ex.Message}"); }
        Raise();
    }

    async Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Type != EventTypes.ChatMessage || ev.Actor is not { } who) return;
        _groups.Learn(who);
        FirstWordsSettings s;
        lock (_gate) s = _settings;
        if (!s.Enabled) return;
        if (s.Platforms is { } only && !only.Contains(ev.Source, StringComparer.OrdinalIgnoreCase)) return;
        if (s.IgnoreBots && _chat.BotLogins.Contains(who.Login)) return;

        var key = $"{(ev.Simulated ? "sim" : "live")}|{ev.Source}|{who.UserId}";
        var rule = s.Rules.FirstOrDefault(r => _groups.IsIn(who, r.Group));
        var fire = rule is null || rule.Action == FirstWordsAction.Fire;
        lock (_gate)
        {
            if (_spoken.ContainsKey(key)) return;
            _spoken[key] = new SpokenViewer(ev.Source, who.UserId, who.DisplayName, rule?.Group ?? "", fire, ev.At, ev.Simulated);
        }
        Raise();
        if (!fire)
        {
            _activity.Info("chat", $"First Words: {who.DisplayName} is in {rule!.Group}, which is set to skip.", simulated: ev.Simulated);
            return;
        }

        var group = rule?.Group ?? "Everyone";
        await _bus.PublishAsync(new ShowEvent
        {
            Id = ev.Id + ":first",
            Source = ev.Source,
            Type = EventTypes.FirstWords,
            At = ev.At,
            Actor = who,
            Channel = ev.Channel,
            Text = ev.Text,
            Simulated = ev.Simulated,
            // The message's own details come along, like %hasGif% and %gifUrl%.
            Data = new Dictionary<string, object?>(ev.Data, StringComparer.OrdinalIgnoreCase) { ["firstWordsGroup"] = group },
        }, ct).ConfigureAwait(false);

        if (rule?.Greeting is { Length: > 0 } greeting && ev.Channel is { } channel)
        {
            var text = Template.Render(greeting, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["user"] = who.DisplayName, ["userName"] = who.Login, ["message"] = ev.Text, ["firstWordsGroup"] = group,
            });
            var sent = await _chat.SendAsync(ev.Source, channel, text, null, ev.Simulated, ct).ConfigureAwait(false);
            if (!sent.Ok) _activity.Warn("chat", $"First Words could not greet {who.DisplayName}: {sent.Error}", simulated: ev.Simulated);
        }
    }

    static FirstWordsSettings Copy(FirstWordsSettings s) => new()
    {
        Enabled = s.Enabled,
        Platforms = s.Platforms?.ToList(),
        IgnoreBots = s.IgnoreBots,
        Rules = s.Rules.Select(r => new FirstWordsRule { Group = r.Group, Action = r.Action, Greeting = r.Greeting }).ToList(),
    };

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public void Dispose() => _subscription.Dispose();
}
