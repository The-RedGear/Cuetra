using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Live sound levels of OBS audio inputs, and the Audio level triggers that watch them. OBS sends levels
/// about 20 times a second while meters are on; Cuetra asks for them only while Live shows meters or a
/// recipe uses an Audio level trigger or an If audio level step (Wanted).
///
/// A trigger fires once when its input stays at or past the level for the hold time, then waits for the
/// level to cross back before it can fire again, so a loud minute is one event, not twenty a second.
/// </summary>
public sealed class AudioLevels
{
    public const string Source = "obs";
    public const string Type = "audio-level";
    /// <summary>The event's data names the rule it met, so only triggers with those exact settings run.</summary>
    public const string RuleKey = "audioRule";
    public const string IfStep = "obs.audio-if";
    public const string GetStep = "obs.audio-get";
    /// <summary>%audioLevel.Mic-Aux% is Mic/Aux's level now: the input's name with anything but letters, digits, dots and dashes as a dash.</summary>
    public const string VariablePrefix = "audioLevel.";
    public const string TextName = "audio.txt";
    /// <summary>A browser source that read /audio.json keeps levels coming this long.</summary>
    static readonly TimeSpan AskedFor = TimeSpan.FromMinutes(1);
    static readonly TimeSpan SendEvery = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(1);
    /// <summary>What the meters read at silence. OBS sends 0, which is minus infinity in dB.</summary>
    public const double Silence = -100;
    /// <summary>A level older than this reads as no level at all: OBS stopped sending.</summary>
    static readonly TimeSpan Stale = TimeSpan.FromSeconds(1);

    readonly RecipeRuntime _runtime;
    readonly EventBus _bus;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly Dictionary<string, (double Db, DateTimeOffset At)> _levels = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTimeOffset? Since, bool Fired)> _state = new(StringComparer.Ordinal);
    IReadOnlyList<Rule> _rules = [];
    bool _wanted, _usedByRecipes, _warned;
    DateTimeOffset _askedUntil, _sentAt, _writtenAt;
    string? _written;
    Recipes.Steps.AlertOverlay? _overlay;
    string? _textFolder;
    Activity.ActivityLog? _activity;

    /// <summary>Sends levels to browser sources (the audio event and /audio.json) and to Overlays/Text/audio.txt.</summary>
    public void Outputs(Recipes.Steps.AlertOverlay overlay, string textFolder, Activity.ActivityLog activity)
    {
        _overlay = overlay;
        _textFolder = textFolder;
        _activity = activity;
        overlay.AudioState = () => { Asked(); return Payload(); };
    }

    public string? TextPath => _textFolder is null ? null : Path.Combine(_textFolder, TextName);

    /// <summary>A browser source read /audio.json: keep levels coming for a minute.</summary>
    public void Asked()
    {
        lock (_gate) _askedUntil = _time.GetUtcNow() + AskedFor;
        UpdateWanted();
    }

    /// <summary>Every input's level now, as /audio.json and the audio event give it. Names are part of the overlay format.</summary>
    public object Payload()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return new
            {
                inputs = _levels.Where(l => now - l.Value.At < Stale).OrderBy(l => l.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(l => new { name = l.Key, variable = VariablePrefix + Slug(l.Key), db = l.Value.Db, level = Math.Round(Math.Pow(10, l.Value.Db / 20), 4) }).ToList(),
            };
        }
    }

    public static string Slug(string input) => new(input.Trim().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-').ToArray());

    /// <summary>%audioLevel.Mic-Aux%: an input's level in dB now, or null when the name is not one.</summary>
    public object? Variable(string name)
    {
        if (!name.StartsWith(VariablePrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var slug = name[VariablePrefix.Length..];
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var (input, l) in _levels)
                if (Slug(input).Equals(slug, StringComparison.OrdinalIgnoreCase)) return now - l.At < Stale ? l.Db : Silence;
        }
        return Silence;   // an input OBS is not sending reads as silence, like a muted mic
    }

    public AudioLevels(RecipeRuntime runtime, EventBus bus, TimeProvider? time = null)
    {
        _runtime = runtime;
        _bus = bus;
        _time = time ?? TimeProvider.System;
        runtime.RecipesLoaded += Reload;
        Reload();
    }

    /// <summary>One trigger's settings: which input (empty for any), above or below, the level in dB and how long.</summary>
    public sealed record Rule(string Input, bool Below, double Level, int HoldMs)
    {
        public string Key => $"{(Input.Length == 0 ? "*" : Input)}|{(Below ? "below" : "above")}|{Level.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{HoldMs}";
        public bool Met(double db) => Below ? db < Level : db >= Level;
    }

    /// <summary>The rule a trigger sets, or null when it is not an Audio level trigger.</summary>
    public static Rule? RuleOf(Trigger t) =>
        t.Kind == TriggerKind.Event && string.Equals(t.Type, Type, StringComparison.OrdinalIgnoreCase)
            ? new Rule(t.EventName?.Trim() is { Length: > 0 } i && i != "*" ? i : "", t.LevelBelow, t.Level ?? DefaultLevel, Math.Max(0, t.HoldMs ?? DefaultHoldMs))
            : null;

    public const double DefaultLevel = -20;
    public const int DefaultHoldMs = 300;

    /// <summary>True while a recipe needs levels, so OBS should send them.</summary>
    public bool Wanted { get { lock (_gate) return _wanted; } }
    /// <summary>Wanted changed: connections turn OBS's meters on or off.</summary>
    public event Action? WantedChanged;

    void Reload()
    {
        var recipes = _runtime.Recipes;
        var rules = recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers.Where(t => t.Enabled)).Select(RuleOf).OfType<Rule>()
            .DistinctBy(r => r.Key).ToList();
        var used = rules.Count > 0 || recipes.Any(r => r.Enabled && Uses(RecipeStates.TopSteps(r)));
        lock (_gate)
        {
            _rules = rules;
            foreach (var k in _state.Keys.Where(k => !rules.Any(r => k.StartsWith(r.Key + "#", StringComparison.Ordinal))).ToList()) _state.Remove(k);
            _usedByRecipes = used;
        }
        UpdateWanted();
    }

    void UpdateWanted()
    {
        bool changed;
        lock (_gate)
        {
            var wanted = _usedByRecipes || _askedUntil > _time.GetUtcNow();
            changed = wanted != _wanted;
            _wanted = wanted;
        }
        if (changed) WantedChanged?.Invoke();
    }

    /// <summary>The steps, and any step setting with %audioLevel.name%, need levels.</summary>
    static bool Uses(IEnumerable<Step> steps) => steps.Any(s => s.Enabled && (s.Kind is IfStep or GetStep
        || s.Args.Values.Any(v => v.Contains("%" + VariablePrefix, StringComparison.OrdinalIgnoreCase))
        || Uses(s.Then ?? []) || Uses(s.Else ?? []) || Uses(s.Steps ?? [])));

    /// <summary>OBS's level (0 to 1, its own scale) as dB, like -20. Silence is -100.</summary>
    public static double ToDb(float level) => level <= 0.00001f ? Silence : Math.Max(Silence, Math.Round(20 * Math.Log10(level), 1));

    /// <summary>The latest level of an input in dB, or null when OBS has not sent one lately.</summary>
    public double? Db(string input)
    {
        lock (_gate)
            return _levels.TryGetValue(input.Trim(), out var l) && _time.GetUtcNow() - l.At < Stale ? l.Db : null;
    }

    /// <summary>Inputs OBS sent levels for lately, for the editors' lists.</summary>
    public IReadOnlyList<string> Inputs()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return _levels.Where(l => now - l.Value.At < Stale).Select(l => l.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>One input's levels from an OBS connection, left and right. Called many times a second, so it stays cheap.</summary>
    void Publish(DateTimeOffset now)
    {
        bool send, write, expired;
        lock (_gate)
        {
            send = _overlay is not null && now - _sentAt >= SendEvery;
            if (send) _sentAt = now;
            write = _textFolder is not null && now - _writtenAt >= WriteEvery;
            if (write) _writtenAt = now;
            expired = _wanted && !_usedByRecipes && _askedUntil <= now;
        }
        if (expired) UpdateWanted();   // no browser source asked lately: Live alone decides again
        if (send) _overlay!.Send("audio", Payload());
        if (!write) return;
        string text;
        lock (_gate)
            text = string.Join(Environment.NewLine, _levels.Where(l => now - l.Value.At < Stale).OrderBy(l => l.Key, StringComparer.OrdinalIgnoreCase)
                .Select(l => $"{l.Key}: {l.Value.Db.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} dB"));
        if (text == _written) return;
        try
        {
            Directory.CreateDirectory(_textFolder!);
            Storage.AtomicFile.WriteAllText(TextPath!, text);
            _written = text;
            _warned = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_warned) return;
            _warned = true;
            _activity?.Warn("audio", $"Could not write {TextName} in Overlays/Text, so an OBS Text source there shows old levels: {ex.Message}");
        }
    }

    public void Feed(string connection, string input, float left, float right)
    {
        var db = ToDb(Math.Max(left, right));
        var now = _time.GetUtcNow();
        List<Rule>? fire = null;
        lock (_gate)
        {
            _levels[input] = (db, now);
            foreach (var rule in _rules)
            {
                if (rule.Input.Length > 0 && !rule.Input.Equals(input, StringComparison.OrdinalIgnoreCase)) continue;
                var key = rule.Key + "#" + input;
                var (since, fired) = _state.GetValueOrDefault(key);
                if (!rule.Met(db)) { _state[key] = (null, false); continue; }   // crossed back: ready again
                since ??= now;
                if (!fired && (now - since.Value).TotalMilliseconds >= rule.HoldMs)
                {
                    fired = true;
                    (fire ??= new()).Add(rule);
                }
                _state[key] = (since, fired);
            }
        }
        Publish(now);
        if (fire is null) return;
        foreach (var rule in fire)
            _ = _bus.PublishAsync(new ShowEvent
            {
                Source = Source, Type = Type,
                Data = new Dictionary<string, object?>
                {
                    [RuleKey] = rule.Key,
                    ["audioInput"] = input,
                    ["audioLevel"] = db,
                    ["audioThreshold"] = rule.Level,
                    ["audioDirection"] = rule.Below ? "below" : "above",
                    ["obs.name"] = connection,
                },
            });
    }
}
