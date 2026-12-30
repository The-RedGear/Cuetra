using System.Net;
using System.Text.Json;

namespace Cuetra.Core.Viewers;

/// <summary>
/// Twitch viewers' pronouns from alejo.io, the same list the Twitch pronouns extension and Streamer.bot use.
/// alejo.io gives the subject and object (He/Him); the other forms (his, himself, is, was) come from the
/// table below. Answers are kept for an hour, so a busy chat does not ask again for every message.
/// </summary>
public sealed class Pronouns
{
    public const string Site = "https://api.pronouns.alejo.io/v1/";
    static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

    /// <summary>One set of pronouns, with every form a sentence needs.</summary>
    public sealed record Set(string Id, string Display, string Subject, string Object, string Possessive, string Pronoun, string Reflexive, string CurrentTense, string PastTense, bool Plural);

    // Possessive, possessive pronoun, reflexive, is or are, was or were, plural. Unknown sets use they forms.
    static readonly Dictionary<string, (string Possessive, string Pronoun, string Reflexive, bool Plural)> Forms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hehim"] = ("His", "His", "Himself", false),
        ["sheher"] = ("Her", "Hers", "Herself", false),
        ["theythem"] = ("Their", "Theirs", "Themselves", true),
        ["itits"] = ("Its", "Its", "Itself", false),
        ["xexem"] = ("Xyr", "Xyrs", "Xemself", false),
        ["aeaer"] = ("Aer", "Aers", "Aerself", false),
        ["eem"] = ("Eir", "Eirs", "Emself", false),
        ["faefaer"] = ("Faer", "Faers", "Faerself", false),
        ["perper"] = ("Per", "Pers", "Perself", false),
        ["vever"] = ("Vis", "Vis", "Verself", false),
        ["ziehir"] = ("Hir", "Hirs", "Hirself", false),
    };

    HttpClient _http;
    string _site;
    readonly TimeProvider _time;
    readonly object _gate = new();
    Dictionary<string, (string Name, string Subject, string Object, bool Singular)>? _list;
    readonly Dictionary<string, (Set? Found, DateTimeOffset At)> _users = new(StringComparer.OrdinalIgnoreCase);

    public Pronouns(TimeProvider? time = null, HttpClient? http = null)
    {
        _time = time ?? TimeProvider.System;
        _http = http ?? NewClient();
        _site = Site;
    }

    static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Cuetra");
        return http;
    }

    /// <summary>Tests point it at a local fake.</summary>
    internal void Redirect(HttpClient http, string site) { _http = http; _site = site.TrimEnd('/') + "/"; lock (_gate) { _list = null; _users.Clear(); } }

    /// <summary>A viewer's pronouns and when they were read, or null when they have not set any. Throws HttpRequestException when alejo.io cannot be reached.</summary>
    public async Task<(Set? Found, DateTimeOffset At)> ForAsync(string login, CancellationToken ct = default)
    {
        login = login.Trim().TrimStart('@').ToLowerInvariant();
        lock (_gate)
            if (_users.TryGetValue(login, out var kept) && _time.GetUtcNow() - kept.At < KeepFor) return kept;
        var list = await ListAsync(ct).ConfigureAwait(false);
        using var response = await _http.GetAsync(_site + "users/" + Uri.EscapeDataString(login), ct).ConfigureAwait(false);
        Set? found = null;
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("pronoun_id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } pid)
                found = Make(pid, list);
        }
        var answer = (found, _time.GetUtcNow());
        lock (_gate) _users[login] = answer;
        return answer;
    }

    readonly Dictionary<string, Task<Set?>> _asking = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when this viewer was looked up within the hour; found is null when they set none.</summary>
    public bool TryKnown(string login, out Set? found)
    {
        login = login.Trim().TrimStart('@').ToLowerInvariant();
        lock (_gate)
        {
            if (_users.TryGetValue(login, out var kept) && _time.GetUtcNow() - kept.At < KeepFor) { found = kept.Found; return true; }
            found = null;
            return false;
        }
    }

    /// <summary>For the Chat window: one lookup per viewer however many lines they send at once. Throws like ForAsync.</summary>
    public Task<Set?> ForChatAsync(string login)
    {
        login = login.Trim().TrimStart('@').ToLowerInvariant();
        lock (_gate)
        {
            if (_asking.TryGetValue(login, out var open)) return open;
            var task = Ask(login);
            _asking[login] = task;
            return task;
        }
        async Task<Set?> Ask(string who)
        {
            try { return (await ForAsync(who).ConfigureAwait(false)).Found; }
            finally { lock (_gate) _asking.Remove(who); }
        }
    }

    /// <summary>"She/Her" for the Chat window: the name without its brackets.</summary>
    public static string Short(Set set) => set.Display.Trim('(', ')');

    async Task<Dictionary<string, (string Name, string Subject, string Object, bool Singular)>> ListAsync(CancellationToken ct)
    {
        lock (_gate) if (_list is { } kept) return kept;
        var json = await _http.GetStringAsync(_site + "pronouns", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var list = new Dictionary<string, (string, string, string, bool)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var v = p.Value;
            list[p.Name] = (Str(v, "name") ?? p.Name, Str(v, "subject") ?? "", Str(v, "object") ?? "", v.TryGetProperty("singular", out var s) && s.ValueKind == JsonValueKind.True);
        }
        lock (_gate) _list = list;
        return list;
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static Set Make(string id, Dictionary<string, (string Name, string Subject, string Object, bool Singular)> list)
    {
        var (_, subject, obj, singular) = list.TryGetValue(id, out var p) ? p : (id, "They", "Them", false);
        var display = singular || obj.Length == 0 ? $"({subject})" : $"({subject}/{obj})";
        if (Forms.TryGetValue(id, out var f))
            return new Set(id, display, subject, obj, f.Possessive, f.Pronoun, f.Reflexive, f.Plural ? "Are" : "Is", f.Plural ? "Were" : "Was", f.Plural);
        // Any, Other, or one alejo.io adds later: words for a sentence come from they, the name from alejo.io.
        return new Set(id, display, singular ? "They" : subject, singular ? "Them" : obj, "Their", "Theirs", "Themselves", "Are", "Were", true);
    }

    /// <summary>The variables Streamer.bot's Add Pronouns for User sets, with an optional prefix like "target.".</summary>
    public static Dictionary<string, object?> Variables(Set? found, DateTimeOffset at, string prefix = "")
    {
        var vars = new Dictionary<string, object?> { [prefix + "userFound"] = found is not null };
        if (found is not { } s) return vars;
        void Two(string name, string value) { vars[prefix + name] = value; vars[prefix + name + "Lower"] = value.ToLowerInvariant(); }
        vars[prefix + "pronouns"] = s.Display;
        vars[prefix + "pronounId"] = s.Id;
        Two("pronounSubject", s.Subject);
        Two("pronounObject", s.Object);
        Two("pronounPossessive", s.Possessive);
        Two("pronounPronoun", s.Pronoun);
        Two("pronounReflexive", s.Reflexive);
        Two("pronounCurrentTense", s.CurrentTense);
        Two("pronounPastTense", s.PastTense);
        vars[prefix + "pronounPluralLower"] = s.Plural ? "true" : "false";
        vars[prefix + "pronounLastCached"] = at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        return vars;
    }
}
