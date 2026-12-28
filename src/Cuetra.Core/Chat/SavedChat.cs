using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Chat;

/// <summary>
/// The one place that reads past chat for Simulate chat, and it only reads. Three sources, best first: the
/// Chat window's own history and the saved days in UserData/Chat have colors, badges and emotes, and viewer
/// history goes further back but has only the text.
/// </summary>
public sealed class SavedChat(ChatHub chat, string logs, ViewerHistory viewers, WatchTimeService watch, ChatLook look, ActivityLog activity, Func<string, bool> filtered)
{
    /// <summary>Someone who chatted, or who watched.</summary>
    public sealed record Person(string Platform, string Login, string Name, string? Color, IReadOnlyList<ChatBadge> Badges, IReadOnlyList<string> Roles);
    /// <summary>Something they really said.</summary>
    public sealed record Line(Person Who, string Text, IReadOnlyList<ChatEmote> Emotes);
    public sealed record Past(IReadOnlyList<Person> People, IReadOnlyList<Line> Lines, IReadOnlyList<ShowEvent> Events);

    /// <summary>Enough for hours without repeating, and quick to read.</summary>
    const int MostViewers = 500, MostEach = 40, MostLines = 6000, MostDays = 60, LongestText = 300;

    public Past Read()
    {
        var people = new Dictionary<(string, string), Person>();
        var lines = new List<Line>();
        var events = new List<ShowEvent>();
        var used = new HashSet<(string, string, string)>();
        static (string, string) Key(string platform, string login) => (platform.ToLowerInvariant(), login.ToLowerInvariant());

        var settings = look.Settings;
        var saved = Saved();
        var known = viewers.All().Where(v => v.Login.Length > 0).OrderByDescending(v => v.LastChat).ToList();

        // What a moderator took away stays away. Viewer history does not know which lines those were, so the text is compared.
        var removed = saved.Where(l => l.Deleted).Select(l => l.Message).OfType<ChatMessage>().Select(m => (Key(m.Platform, m.Author.Login), m.Text.Trim())).ToHashSet();
        var away = new HashSet<(string, string)>();
        var entries = new Dictionary<ViewerStats, IReadOnlyList<ViewerHistoryEntry>>();
        foreach (var v in known.Take(MostViewers))
        {
            var past = viewers.Entries(v.Key);
            if (past.Any(e => e.Detail is { } d && (d.EndsWith("/moderation.user-timed-out", StringComparison.Ordinal) || d.EndsWith("/moderation.user-banned", StringComparison.Ordinal))))
                away.Add(Key(v.Platform, v.Login));
            entries[v] = past;
        }

        bool Skip(string platform, string login) => login.Length == 0 || away.Contains(Key(platform, login)) || watch.OwnLogins.Contains(login)
            || chat.BotLogins.Contains(login) || settings.BotNames.Contains(login, StringComparer.OrdinalIgnoreCase);
        void Add(Person who, string text, IReadOnlyList<ChatEmote> emotes)
        {
            if (lines.Count >= MostLines || string.IsNullOrWhiteSpace(text) || text.Length > LongestText || text.TrimStart().StartsWith('!')) return;
            var key = Key(who.Platform, who.Login);
            if (removed.Contains((key, text.Trim())) || !used.Add((key.Item1, key.Item2, text.Trim())) || filtered(text)) return;
            lines.Add(new Line(who, text, emotes));
        }

        foreach (var l in saved)
        {
            if (l.Deleted) continue;
            if (l.Message is { } m)
            {
                if (m.IsSelf || Skip(m.Platform, m.Author.Login)) continue;
                var key = Key(m.Platform, m.Author.Login);
                if (!people.TryGetValue(key, out var who))
                    people[key] = who = new Person(m.Platform, m.Author.Login, m.Author.DisplayName, m.Color, m.Badges ?? [], m.Author.Roles.ToList());
                Add(who, m.Text, m.Emotes ?? []);
            }
            else if (l.Event is { Actor: { } a } ev && !Skip(a.Platform, a.Login) && !(ev.Text is { } said && filtered(said))) events.Add(ev);
        }
        foreach (var (v, past) in entries)
        {
            if (Skip(v.Platform, v.Login)) continue;
            var key = Key(v.Platform, v.Login);
            if (!people.TryGetValue(key, out var who))
                people[key] = who = new Person(v.Platform, v.Login, v.Name.Length > 0 ? v.Name : v.Login, null, [], v.Roles);
            foreach (var e in past.Reverse().Where(e => e.Kind == HistoryKinds.Chat && !e.Simulated).Take(MostEach)) Add(who, e.Text, []);
        }
        foreach (var w in watch.All())
            if (!Skip(w.Platform, w.Login)) people.TryAdd(Key(w.Platform, w.Login), new Person(w.Platform, w.Login, w.Name.Length > 0 ? w.Name : w.Login, null, [], []));
        return new Past(people.Values.ToList(), lines, events);
    }

    /// <summary>What was really said, newest first, so a person has the color and badges they have now.</summary>
    List<ChatHistoryEntry> Saved()
    {
        var saved = chat.Lines.Where(l => !l.Simulated).Reverse().ToList();
        var seen = saved.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            foreach (var day in ChatLogFiles.Days(logs).Reverse().Take(MostDays))
            {
                if (saved.Count >= MostLines) break;
                if (!File.Exists(day.DataPath)) continue;
                saved.AddRange(ChatLogFiles.Read(day.DataPath, MostLines).Entries.Where(l => !l.Simulated && seen.Add(l.Id)).Reverse());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            activity.Warn("chat", $"Simulate chat could not read all of your saved chat, so it uses what it could: {ex.Message}");
        }
        return saved;
    }
}
