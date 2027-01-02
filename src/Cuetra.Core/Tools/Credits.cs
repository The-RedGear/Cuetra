using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One name in a credits section. Amount is bits, gifts, raid viewers or how many times, by section.</summary>
public sealed record CreditEntry(string Name, long Amount = 0, string? Platform = null);

/// <summary>One section of the credits, in the order they roll.</summary>
public sealed record CreditSection(string Key, string Title, IReadOnlyList<CreditEntry> Entries, string? AmountWord);

/// <summary>What credits.json holds.</summary>
public sealed class CreditsFile
{
    public DateTimeOffset StartedAt { get; set; }
    /// <summary>Clear the credits when the stream goes live. On by default.</summary>
    public bool ResetWhenLive { get; set; } = true;
    /// <summary>Count chatters, moderators and VIPs who spoke. On by default.</summary>
    public bool IncludeChat { get; set; } = true;
    /// <summary>Keep Overlays/Text/credits*.txt up to date for OBS Text sources. On by default.</summary>
    public bool WriteTextFiles { get; set; } = true;
    /// <summary>Section key (or a custom section's title) to names, in the order they were first seen.</summary>
    public Dictionary<string, List<CreditEntry>> Sections { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Redemption ids already counted, so a Twitch reward that Cuetra also reports counts once.</summary>
    public HashSet<string> Seen { get; set; } = new();
    /// <summary>How the rolling credits browser source looks and moves. The address can still override each one.</summary>
    public CreditsLook Look { get; set; } = new();
}

/// <summary>The rolling credits' title, name size, speed, and whether they loop or wait for Roll now.</summary>
public sealed class CreditsLook
{
    public const string DefaultTitle = "Thanks for watching";
    public string Title { get; set; } = DefaultTitle;
    /// <summary>Name size in pixels, 16 to 96.</summary>
    public int Size { get; set; } = 34;
    /// <summary>Pixels a second, 10 to 300.</summary>
    public int Speed { get; set; } = 50;
    /// <summary>Start over at the end.</summary>
    public bool Loop { get; set; } = true;
    /// <summary>Stay blank until Roll now or a Roll credits step.</summary>
    public bool Wait { get; set; }

    public CreditsLook Copy() => (CreditsLook)MemberwiseClone();

    /// <summary>The same settings inside their limits, with a blank title back to the default.</summary>
    public CreditsLook Normalized()
    {
        var c = Copy();
        c.Title = string.IsNullOrWhiteSpace(c.Title) ? DefaultTitle : c.Title.Trim();
        c.Size = Math.Clamp(c.Size, 16, 96);
        c.Speed = Math.Clamp(c.Speed, 10, 300);
        return c;
    }
}

/// <summary>
/// End-of-stream credits, like Streamer.bot's: who followed, subscribed, gifted, cheered, raided,
/// sent a Super Chat or tip, became a member, redeemed a reward, and who chatted (with mods and VIPs
/// apart), on every platform. Kept in Services/credits.json so a restart mid-stream loses nothing,
/// cleared when the stream goes live (unless turned off) or by Reset. Recipes add their own sections.
/// </summary>
public sealed class CreditsService : IDisposable
{
    public const string Follows = "follows", Subs = "subs", Gifts = "gifts", Cheers = "cheers", Raids = "raids",
        Tips = "tips", Members = "members", Rewards = "rewards", Moderators = "moderators", Vips = "vips", Chatters = "chatters";

    /// <summary>Built-in sections in the order they roll: title, and the word after an amount (null: names only).</summary>
    public static readonly IReadOnlyList<(string Key, string Title, string? AmountWord)> BuiltIn =
    [
        (Subs, "Subscribers", null),
        (Gifts, "Gifted subs", "gifted"),
        (Cheers, "Cheers", "bits"),
        (Tips, "Super Chats and tips", null),
        (Members, "New members", null),
        (Raids, "Raids", "viewers"),
        (Follows, "New followers", null),
        (Rewards, "Rewards redeemed", "times"),
        (Moderators, "Moderators", null),
        (Vips, "VIPs", null),
        (Chatters, "Chat", null),
    ];

    const string FileName = "credits.json";
    readonly string _path;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    CreditsFile _file;

    public CreditsService(string servicesDirectory, EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _activity = activity;
        _time = time ?? TimeProvider.System;
        try { _file = AtomicFile.ReadJson<CreditsFile>(_path) ?? new CreditsFile { StartedAt = _time.GetUtcNow() }; }
        catch (JsonException ex)
        {
            _activity.Warn("credits", $"Services/{FileName} could not be read ({ex.Message}), so the credits start empty. The old file is kept as {FileName}.broken.");
            try { File.Copy(_path, _path + ".broken", overwrite: true); } catch (IOException) { }
            _file = new CreditsFile { StartedAt = _time.GetUtcNow() };
        }
        _file.Sections = new(_file.Sections ?? new(), StringComparer.OrdinalIgnoreCase);
        _file.Seen ??= new();
        _subscription = bus.Subscribe("credits", (ev, _) => { OnEvent(ev); return Task.CompletedTask; });
    }

    /// <summary>Raised after any change. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when a new name joins a section (the section's key and the name). May come from any thread.</summary>
    public event Action<string, CreditEntry>? Added;

    public DateTimeOffset StartedAt { get { lock (_gate) return _file.StartedAt; } }

    public bool ResetWhenLive
    {
        get { lock (_gate) return _file.ResetWhenLive; }
        set { lock (_gate) { if (_file.ResetWhenLive == value) return; _file.ResetWhenLive = value; Save(); } Raise(); }
    }

    public bool IncludeChat
    {
        get { lock (_gate) return _file.IncludeChat; }
        set { lock (_gate) { if (_file.IncludeChat == value) return; _file.IncludeChat = value; Save(); } Raise(); }
    }

    public bool WriteTextFiles
    {
        get { lock (_gate) return _file.WriteTextFiles; }
        set { lock (_gate) { if (_file.WriteTextFiles == value) return; _file.WriteTextFiles = value; Save(); } Raise(); }
    }

    /// <summary>How the rolling credits look and move, inside their limits.</summary>
    public CreditsLook Look { get { lock (_gate) return (_file.Look ?? new()).Normalized(); } }

    /// <summary>Changes how the rolling credits look and move, and tells every browser source.</summary>
    public void ChangeLook(Action<CreditsLook> change)
    {
        lock (_gate)
        {
            var next = (_file.Look ?? new()).Copy();
            change(next);
            next = next.Normalized();
            var now = (_file.Look ?? new()).Normalized();
            if (next.Title == now.Title && next.Size == now.Size && next.Speed == now.Speed && next.Loop == now.Loop && next.Wait == now.Wait) return;
            _file.Look = next;
            Save();
        }
        Raise();
    }

    /// <summary>Every section with names, built-in ones first in their order, then recipe-made ones. Biggest amounts first where there are amounts.</summary>
    public IReadOnlyList<CreditSection> Sections()
    {
        lock (_gate)
        {
            var list = new List<CreditSection>();
            foreach (var (key, title, word) in BuiltIn)
                if (_file.Sections.TryGetValue(key, out var names) && names.Count > 0)
                    list.Add(new(key, title, word is null ? names.ToList() : names.OrderByDescending(n => n.Amount).ToList(), word));
            foreach (var (key, names) in _file.Sections)
                if (!BuiltIn.Any(b => string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase)) && names.Count > 0)
                    list.Add(new(key, key, names.ToList(), null));
            return list;
        }
    }

    /// <summary>The names in one section (a built-in key or title, or a recipe's own section), or empty.</summary>
    public IReadOnlyList<CreditEntry> Section(string keyOrTitle)
    {
        var key = KeyFor(keyOrTitle);
        return Sections().FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase))?.Entries ?? [];
    }

    /// <summary>How many names in all sections.</summary>
    public int Count { get { lock (_gate) return _file.Sections.Values.Sum(v => v.Count); } }

    /// <summary>Empties every section and starts counting again from now.</summary>
    public void Reset(string why)
    {
        lock (_gate)
        {
            _file.Sections.Clear();
            _file.Seen.Clear();
            _file.StartedAt = _time.GetUtcNow();
            Save();
        }
        Raise();
        _activity.Info("credits", $"Credits cleared: {why}.");
    }

    /// <summary>
    /// Adds a name to a section, or adds to the amount they already have. A built-in title like
    /// "Cheers" means that section; anything else makes a section of its own.
    /// </summary>
    public void Add(string section, string name, long amount = 0, string? platform = null)
    {
        name = name.Trim();
        section = section.Trim();
        if (name.Length == 0 || section.Length == 0) return;
        var key = KeyFor(section);
        CreditEntry? added = null;
        lock (_gate)
        {
            if (!_file.Sections.TryGetValue(key, out var names)) _file.Sections[key] = names = new();
            var i = names.FindIndex(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) names.Add(added = new CreditEntry(name, amount, platform));
            else if (amount == 0) return;   // already listed: nothing changes, nothing to save
            else names[i] = names[i] with { Amount = names[i].Amount + amount };
            Save();
        }
        Raise();
        if (added is not null) try { Added?.Invoke(key, added); } catch { }
    }

    /// <summary>A built-in section's key for its key or title, else the text itself (a recipe's section).</summary>
    public static string KeyFor(string keyOrTitle) =>
        BuiltIn.FirstOrDefault(b => string.Equals(b.Key, keyOrTitle, StringComparison.OrdinalIgnoreCase) || string.Equals(b.Title, keyOrTitle, StringComparison.OrdinalIgnoreCase)).Key
        ?? keyOrTitle.Trim();

    void OnEvent(ShowEvent ev)
    {
        if (ev.Simulated) return;   // Simulate tries recipes; it does not put test names in the credits
        var type = ev.Type;
        if (type == "channel.stream-online")
        {
            if (ResetWhenLive) Reset("the stream went live");
            return;
        }
        if (ev.Actor is not { } who) return;
        var name = Name(who);
        long Num(string key) => ev.Data.GetValueOrDefault(key) switch
        {
            null => 0, long l => l, int i => i, double d => (long)d, var o => long.TryParse(o.ToString(), out var n) ? n : 0,
        };

        switch (type)
        {
            case EventTypes.ChatMessage:
                if (!IncludeChat || who.Roles.Contains(Roles.Broadcaster)) return;
                if (who.Roles.Contains(Roles.Moderator)) Add(Moderators, name, 0, who.Platform);
                else if (who.Roles.Contains(Roles.Vip)) Add(Vips, name, 0, who.Platform);
                Add(Chatters, name, 0, who.Platform);
                return;
            case "channel.follow" or "follow":
                Add(Follows, name, 0, who.Platform);
                return;
            case EventTypes.Subscription or EventTypes.Resubscription or "shared-chat.sub" or "shared-chat.resub"
                or "subscriptions.gift-paid-upgrade" or "subscriptions.prime-paid-upgrade":
                Add(Subs, name, 0, who.Platform);
                return;
            case EventTypes.GiftSubscription or "shared-chat.sub-gift" or "membership.gift":
                // Each gift arrives on its own (a gift bomb too), so each counts one.
                Add(Gifts, who.Login is "ananonymousgifter" or "" ? "Anonymous" : name, type == "membership.gift" ? Math.Max(1, Num("count")) : 1, who.Platform);
                return;
            case "chat.cheer":
                Add(Cheers, name, Math.Max(1, Num("bits")), who.Platform);
                return;
            case EventTypes.Raid:
                Add(Raids, name, Num("viewers"), who.Platform);
                return;
            case "chat.super-chat" or "chat.super-sticker" or "kicks.gifted" or "chat.jewels-gifted":
                Add(Tips, name, 0, who.Platform);
                return;
            case "general.new-sponsor" or "membership.member-milestone":
                Add(Members, name, 0, who.Platform);
                return;
            case Core.Rewards.RewardService.RedeemedType or "channel-reward.reward-redemption":
                var id = ev.Data.GetValueOrDefault("twitchRedemptionId")?.ToString() is { Length: > 0 } tw ? tw : ev.Data.GetValueOrDefault("redemptionId")?.ToString();
                if (id is { Length: > 0 })
                    lock (_gate) if (!_file.Seen.Add(id)) return;   // the same redemption, told twice
                Add(Rewards, name, 1, who.Platform);
                return;
        }
    }

    static string Name(Actor a) => a.DisplayName is { Length: > 0 } d ? d : a.Login;

    /// <summary>Writes the file. Called inside the lock; Raise comes after it is let go.</summary>
    void Save() => AtomicFile.WriteJson(_path, _file);

    /// <summary>
    /// Tells listeners, never from inside the lock: a listener that waits for another thread which needs the
    /// credits (a page refreshing on the window's thread) would otherwise wait forever.
    /// </summary>
    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    public void Dispose() => _subscription.Dispose();
}
