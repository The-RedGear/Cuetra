using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Rules for recipes with states (switch, cycle, hold, momentary): which states they have, what a
/// trigger's Does means, and which state comes next.
/// </summary>
public static class RecipeStates
{
    public const string On = "On", Off = "Off";
    public const string Flip = "flip", Next = "next", Previous = "previous", TurnOn = "on", TurnOff = "off";

    /// <summary>Router and Variants: pick the case or variant by its value. Any other Does names the one to run.</summary>
    public const string Route = "route";

    /// <summary>Timeline: start it from the top, or stop it before its next cue.</summary>
    public const string Start = "start", Stop = "stop";

    /// <summary>Deck: draw a card, or shuffle every card back in without drawing.</summary>
    public const string DrawCard = "draw", Reshuffle = "shuffle";

    /// <summary>Counter: add Count by, take it away, or go back to 0.</summary>
    public const string Add = "add", Subtract = "subtract", Reset = "reset";

    /// <summary>Counter: the goals in order, lowest first, without the every-change tabs.</summary>
    public static IReadOnlyList<(RecipeState Goal, int Index)> Goals(Recipe r) =>
        (r.States ?? new()).Select((s, i) => (s, i)).Where(x => x.s.At is not null).OrderBy(x => x.s.At).ThenBy(x => x.i).ToList();

    public static string Number(double n) => n.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The run variable that carries what a run should do, set by the trigger, Set state or Test.</summary>
    public const string DoVariable = "stateDo";

    /// <summary>True in a run started by a Test button: the state it names runs its steps even when the recipe is already there.</summary>
    public const string TestVariable = "testState";

    public static bool HasStates(Recipe r) => r.Type != RecipeType.Normal;

    /// <summary>Every top-level step: a normal recipe's steps, or the steps of all its states.</summary>
    public static IEnumerable<Step> TopSteps(Recipe r) => r.States is { Count: > 0 } s && r.Type != RecipeType.Normal ? r.Steps.Concat(s.SelectMany(x => x.Steps)) : r.Steps;

    /// <summary>Types whose states move along by name in order (next, back, go to).</summary>
    public static bool IsOrdered(RecipeType t) => t is RecipeType.Cycle or RecipeType.Stages;

    /// <summary>Types that remember which state they are in between runs, so triggers can be limited to some states.</summary>
    public static bool RemembersState(RecipeType t) => IsOnOff(t) || IsOrdered(t);

    /// <summary>The OnlyIn names of a trigger, or empty for any state.</summary>
    public static IReadOnlyList<string> OnlyIn(Trigger t) => string.IsNullOrWhiteSpace(t.OnlyIn)
        ? Array.Empty<string>()
        : t.OnlyIn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>What one state is called for this type, like stage or case.</summary>
    public static string Noun(RecipeType t) => t switch
    {
        RecipeType.Stages => "stage",
        RecipeType.Router => "case",
        RecipeType.Timeline => "cue",
        RecipeType.Deck => "card",
        RecipeType.Counter => "goal",
        RecipeType.Variants => "variant",
        _ => "state",
    };

    /// <summary>The longest a timeline cue can wait after the start: one hour.</summary>
    public const double MaxCueSeconds = 3600;

    /// <summary>Timeline: the cues in the order they run, by time, keeping list order for cues at the same time.</summary>
    public static IReadOnlyList<(RecipeState Cue, int Index)> CueOrder(Recipe r) =>
        (r.States ?? new()).Select((s, i) => (s, i)).OrderBy(x => x.s.At ?? 0).ThenBy(x => x.i).ToList();

    /// <summary>The fewest states a type can have.</summary>
    public static int MinStates(RecipeType t) => t is RecipeType.Router or RecipeType.Timeline or RecipeType.Counter or RecipeType.Variants ? 1 : 2;

    /// <summary>Router and Variants: the types that pick a tab by matching a value.</summary>
    public static bool PicksByValue(RecipeType t) => t is RecipeType.Router or RecipeType.Variants;

    /// <summary>The highest weight a deck card can have.</summary>
    public const int MaxWeight = 1000;

    /// <summary>Types whose states the streamer adds, names, moves and deletes (everything but the on/off kinds).</summary>
    public static bool CanAddStates(RecipeType t) => t != RecipeType.Normal && !IsOnOff(t);

    /// <summary>
    /// States that can be switched off: cases, variants (not Base), cards, cues and goals. Stages and
    /// cycles move through every state, and the on/off kinds always have both, so theirs cannot.
    /// </summary>
    public static bool CanTurnOff(RecipeType t, int index) =>
        t is RecipeType.Router or RecipeType.Deck or RecipeType.Timeline or RecipeType.Counter || (t == RecipeType.Variants && index > 0);

    public static bool IsOff(RecipeState s) => s.Off == true;

    /// <summary>Router: does this case take this value?</summary>
    public static bool Matches(RecipeState state, string value)
    {
        var items = (string.IsNullOrWhiteSpace(state.Match) ? state.Name : state.Match).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var v = value.Trim();
        foreach (var item in items)
        {
            if (item == "*") return true;
            if (item.Equals(v, StringComparison.OrdinalIgnoreCase)) return true;
            var dash = item.IndexOf('-', 1);
            if (dash > 0
                && double.TryParse(item[..dash], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo)
                && double.TryParse(item[(dash + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hi)
                && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
                && n >= Math.Min(lo, hi) && n <= Math.Max(lo, hi)) return true;
        }
        return false;
    }

    /// <summary>Switch, Hold and Momentary: On is state 1, Off is state 2.</summary>
    public static bool IsOnOff(RecipeType t) => t is RecipeType.Switch or RecipeType.Hold or RecipeType.Momentary;

    public static string Title(RecipeType t) => t switch
    {
        RecipeType.Switch => "Switch",
        RecipeType.Cycle => "Cycle",
        RecipeType.Hold => "Hold",
        RecipeType.Momentary => "Momentary",
        RecipeType.Stages => "Stages",
        RecipeType.Router => "Router",
        RecipeType.Timeline => "Timeline",
        RecipeType.Deck => "Deck",
        RecipeType.Counter => "Counter",
        RecipeType.Variants => "Variants",
        _ => "Normal",
    };

    public static string Describe(RecipeType t) => t switch
    {
        RecipeType.Switch => "On or off. Each side has its own steps. Triggers flip it, or always turn it on or off.",
        RecipeType.Cycle => "Steps through states in order, like scenes, each with its own steps. Triggers go next, back, or to one state.",
        RecipeType.Hold => "Turns on, then turns itself off after a set time, running the Off steps.",
        RecipeType.Momentary => "On while something is going on, like a hype train or an ad break. Its start trigger turns it on, the matching end trigger turns it off.",
        RecipeType.Counter => "A running number, like a sub goal or a death counter. Triggers add to it or take away; each goal tab runs when the count reaches it.",
        RecipeType.Deck => "A deck of cards, each with its own steps, like prizes, sounds or challenges. Each run draws one: shuffled with no repeats, or any card each time. Some cards can come up more often.",
        RecipeType.Timeline => "Cues at set times after it starts, like an intro: music at 0 s, the logo at 5 s, the scene at 12 s. A stop trigger ends it early.",
        RecipeType.Router => "One recipe, many cases. Each run looks at a value, like the reward name or what was typed after the command, and runs the case that matches.",
        RecipeType.Variants => "One list of steps, with variants that change some of their settings. Each run looks at a value, like the artist playing, and the first variant that matches swaps in its settings, like a different animation. Fix the steps once on Base and every variant keeps the fix.",
        RecipeType.Stages => "Named stages, like Intro, Game and Outro. A trigger can work only in some stages, and a stage can move on by itself after a while.",
        _ => "Runs its steps every time a trigger fires.",
    };

    /// <summary>
    /// Makes the states fit the type: On and Off for the on/off types, at least two for a cycle.
    /// Steps of a normal recipe move into the first state when it becomes one with states, and back again.
    /// </summary>
    public static void Normalize(Recipe r)
    {
        if (r.Type == RecipeType.Normal)
        {
            if (r.States is { Count: > 0 } && r.Steps.Count == 0) r.Steps = r.States[0].Steps;
            r.States = null;
            return;
        }
        var states = r.States ?? new List<RecipeState>();
        if (states.Count == 0) states.Add(new RecipeState { Steps = r.Steps });
        if (r.Steps.Count > 0 && !ReferenceEquals(states[0].Steps, r.Steps) && states[0].Steps.Count == 0) states[0].Steps = r.Steps;
        r.Steps = new List<Step>();
        if (IsOnOff(r.Type))
        {
            while (states.Count < 2) states.Add(new RecipeState());
            // A cycle turned into a switch keeps its first two states' steps.
            if (states.Count > 2) states.RemoveRange(2, states.Count - 2);
            states[0].Name = On;
            states[1].Name = Off;
        }
        else
        {
            while (states.Count < MinStates(r.Type)) states.Add(new RecipeState());
            for (var i = 0; i < states.Count; i++)
                if (string.IsNullOrWhiteSpace(states[i].Name))
                    states[i].Name = UniqueName(states, $"{char.ToUpperInvariant(Noun(r.Type)[0])}{Noun(r.Type)[1..]} {i + 1}");
        }
        for (var i = 0; i < states.Count; i++)
            if (states[i].Off != true || !CanTurnOff(r.Type, i)) states[i].Off = null;
        foreach (var s in states)
        {
            s.Steps ??= new List<Step>();
            if (r.Type != RecipeType.Stages) { s.AfterSeconds = null; s.Then = null; }
            if (!PicksByValue(r.Type)) s.Match = null;
            if (r.Type != RecipeType.Variants) { s.Changes = null; s.Watch = null; s.How = null; }
            if (r.Type is not (RecipeType.Timeline or RecipeType.Counter)) s.At = null;
            if (r.Type != RecipeType.Deck) s.Weight = null;
        }
        if (!RemembersState(r.Type)) foreach (var t in r.Triggers) t.OnlyIn = null;
        r.States = states;
        if (r.HoldSeconds < 1) r.HoldSeconds = 60;
        if (r.Type == RecipeType.Router && string.IsNullOrWhiteSpace(r.RouteOn)) r.RouteOn = "%input0%";
        if (r.Type == RecipeType.Variants)
        {
            // Base is always the first tab and holds the steps; it matches nothing and changes nothing.
            states[0].Name = RecipeVariants.Base;
            states[0].Match = null;
            states[0].Changes = null;
            states[0].Watch = null;
            states[0].How = null;
            // Each variant says what it looks at. Older files kept one value on the recipe.
            foreach (var v in states.Skip(1)) if (string.IsNullOrWhiteSpace(v.Watch)) v.Watch = RecipeVariants.WatchOf(r, v);
            if (r.Type == RecipeType.Variants) r.RouteOn = null;
            RecipeVariants.FixRepeatedIds(r);
        }
        if (r.Type == RecipeType.Counter && string.IsNullOrWhiteSpace(r.CountBy)) r.CountBy = "1";
    }

    static string UniqueName(List<RecipeState> states, string wanted)
    {
        var name = wanted;
        for (var n = 2; states.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{wanted} ({n})";
        return name;
    }

    /// <summary>Problems that stop the recipe from saving. Empty when it is fine.</summary>
    public static IEnumerable<string> Problems(Recipe r)
    {
        if (r.Type == RecipeType.Normal) yield break;
        if (r.States is not { } s || s.Count < MinStates(r.Type)) { yield return MinStates(r.Type) == 1 ? $"{Title(r.Type)} recipes need at least one case." : $"{Title(r.Type)} recipes need at least two states."; yield break; }
        if (IsOnOff(r.Type) && s.Count != 2) yield return $"{Title(r.Type)} recipes have exactly two states, On and Off.";
        foreach (var dup in s.GroupBy(x => x.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            yield return $"Two states are named \"{dup.Key}\". Each needs its own name.";
        if (s.Any(x => string.IsNullOrWhiteSpace(x.Name))) yield return "Every state needs a name.";
        if (r.Type == RecipeType.Hold && (r.HoldSeconds < 1 || r.HoldSeconds > 86400)) yield return "Hold time must be from 1 second to 24 hours.";
        if (r.Type == RecipeType.Counter)
            foreach (var st in s.Where(x => x.At is { } a && (double.IsNaN(a) || double.IsInfinity(a))))
                yield return $"{st.Name} has no goal number. Type one, or leave it empty to run on every change.";
        if (r.Type == RecipeType.Deck)
            foreach (var st in s.Where(x => x.Weight is < 1 or > MaxWeight))
                yield return $"{st.Name} has a weight of {st.Weight}. Use 1 to {MaxWeight}.";
        if (r.Type == RecipeType.Timeline)
            foreach (var st in s.Where(x => x.At is < 0 or > MaxCueSeconds || x.At is double.NaN))
                yield return $"{st.Name} runs at {st.At} seconds. Use 0 to {MaxCueSeconds:0} (one hour).";
        if (r.Type == RecipeType.Variants)
            foreach (var st in s.Skip(1))
            {
                if (st.Steps.Count > 0) yield return $"The variant {st.Name} has steps of its own. A variant only changes settings of the steps on Base: move these steps to Base, or delete them.";
                if (RecipeVariants.HowOf(st.How) is null) yield return $"The variant {st.Name} compares with \"{st.How}\". Use one of: {string.Join(", ", RecipeVariants.Hows)}.";
            }
        if (r.Type == RecipeType.Stages)
            foreach (var st in s)
            {
                if (st.AfterSeconds is { } after && (after < 1 || after > 86400)) yield return $"{st.Name} moves on after {after} seconds. Use 1 second to 24 hours.";
                if (!string.IsNullOrWhiteSpace(st.Then) && !s.Any(x => x.Name.Equals(st.Then.Trim(), StringComparison.OrdinalIgnoreCase)))
                    yield return $"{st.Name} moves on to \"{st.Then}\", but there is no stage with that name.";
            }
        foreach (var t in r.Triggers)
            foreach (var name in OnlyIn(t))
                if (!RemembersState(r.Type)) { yield return $"A trigger only works in \"{name}\", but a {Title(r.Type).ToLowerInvariant()} recipe has no state to be in."; break; }
                else if (!s.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) yield return $"A trigger only works in \"{name}\", but there is no state with that name.";
        foreach (var t in r.Triggers)
            if (!string.IsNullOrWhiteSpace(t.Does) && !IsKnownDoes(r, t.Does))
                yield return $"A trigger is set to \"{t.Does}\", which is not something a {Title(r.Type).ToLowerInvariant()} recipe can do.";
    }

    /// <summary>The usual Does for a trigger of this type.</summary>
    public static string DefaultDoes(RecipeType t) => t switch
    {
        RecipeType.Switch => Flip,
        RecipeType.Cycle or RecipeType.Stages => Next,
        RecipeType.Router or RecipeType.Variants => Route,
        RecipeType.Timeline => Start,
        RecipeType.Deck => DrawCard,
        RecipeType.Counter => Add,
        _ => TurnOn,
    };

    /// <summary>What triggers of this recipe can be set to do, as stored values with a label.</summary>
    public static IReadOnlyList<(string Value, string Label)> DoesChoices(Recipe r) => r.Type switch
    {
        RecipeType.Normal or RecipeType.Router or RecipeType.Variants => Array.Empty<(string, string)>(),
        RecipeType.Timeline => new[] { (Start, "Start"), (Stop, "Stop") },
        RecipeType.Deck => new[] { (DrawCard, "Draw a card"), (Reshuffle, "Shuffle the deck") },
        RecipeType.Counter => new[] { (Add, "Add"), (Subtract, "Take away"), (Reset, "Reset to 0") },
        RecipeType.Cycle or RecipeType.Stages => new[] { (Next, "Next"), (Previous, "Back") }.Concat((r.States ?? new()).Select(s => (s.Name, "Go to " + s.Name))).ToList(),
        _ => new[] { (Flip, "Flip"), (TurnOn, "Turn on"), (TurnOff, "Turn off") },
    };

    static bool IsKnownDoes(Recipe r, string does) => (PicksByValue(r.Type) && (does.Trim().Equals(Route, StringComparison.OrdinalIgnoreCase) || (r.States ?? new()).Any(s => s.Name.Equals(does.Trim(), StringComparison.OrdinalIgnoreCase)))) ||
        DoesChoices(r).Any(c => c.Value.Equals(does.Trim(), StringComparison.OrdinalIgnoreCase))
        || (IsOnOff(r.Type) && (does.Trim().Equals(On, StringComparison.OrdinalIgnoreCase) || does.Trim().Equals(Off, StringComparison.OrdinalIgnoreCase)))
        || (IsOrdered(r.Type) && does.Trim().Equals(Flip, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Which state a run moves to from the current one (-1 when none yet). Throws a readable error
    /// for something the recipe cannot do.
    /// </summary>
    public static int Target(Recipe r, int current, string? does)
    {
        var states = r.States!;
        var d = string.IsNullOrWhiteSpace(does) ? DefaultDoes(r.Type) : does.Trim();
        if (IsOnOff(r.Type))
        {
            var isOn = current == 0;
            return d.ToLowerInvariant() switch
            {
                Flip or Next or Previous => isOn ? 1 : 0,
                TurnOn => 0,
                TurnOff => 1,
                _ => Named(states, d, r),
            };
        }
        return d.ToLowerInvariant() switch
        {
            Next or Flip => current < 0 ? 0 : (current + 1) % states.Count,
            Previous => current <= 0 ? states.Count - 1 : current - 1,
            _ => Named(states, d, r),
        };
    }

    static int Named(List<RecipeState> states, string name, Recipe r)
    {
        var i = states.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : throw new StepException(IsOnOff(r.Type)
            ? $"{r.Name} can flip, turn on or turn off, not \"{name}\"."
            : $"{r.Name} has no state \"{name}\". Its states are {string.Join(", ", states.Select(s => s.Name))}.");
    }

    /// <summary>Where a trigger that starts something has a partner that ends it, like Hype Train Starts and Hype Train End.</summary>
    public static TriggerInfo? PartnerOf(TriggerInfo start)
    {
        if (start.Type is not { Length: > 0 } type) return null;
        (string From, string To)[] swaps =
        {
            ("-online", "-offline"), ("-begin", "-end"), (".start", ".end"), ("-started", "-stopped"), ("-on", "-off"),
            (".connected", ".disconnected"), ("-connected", "-disconnected"), ("started", "stopped"),
        };
        foreach (var (from, to) in swaps)
        {
            if (!type.EndsWith(from, StringComparison.OrdinalIgnoreCase)) continue;
            var end = type[..^from.Length] + to;
            if (Catalog.Triggers.FirstOrDefault(t => t.Source == start.Source && string.Equals(t.Type, end, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        }
        return null;
    }
}

/// <summary>
/// The state each recipe with states is in, saved in Services/recipe-states.json so it lasts after
/// a restart, with when a Hold recipe is due to turn itself off.
/// </summary>
public sealed class RecipeStateBook
{
    readonly string? _file;
    readonly object _gate = new();
    readonly Dictionary<string, Entry> _states;

    public sealed class Entry
    {
        public string State { get; set; } = "";
        public DateTimeOffset? HoldUntil { get; set; }

        /// <summary>Deck: the cards drawn since the last shuffle.</summary>
        public List<string>? Drawn { get; set; }

        /// <summary>Counter: the count.</summary>
        public double? Count { get; set; }
    }

    public RecipeStateBook(string? file = null)
    {
        _file = file;
        Dictionary<string, Entry>? loaded = null;
        if (file is not null && File.Exists(file))
        {
            try { loaded = AtomicFile.ReadJson<Dictionary<string, Entry>>(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { LoadError = ex.Message; }
        }
        _states = new Dictionary<string, Entry>(loaded ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Set when the saved states could not be read; every recipe then starts in its first state.</summary>
    public string? LoadError { get; }

    public event Action<string>? Changed;

    /// <summary>The state index, or -1 when it has none yet (an on/off recipe then counts as off).</summary>
    public int IndexOf(Recipe r)
    {
        string? name;
        lock (_gate) name = _states.GetValueOrDefault(r.Id)?.State;
        var states = r.States ?? new();
        var i = name is null ? -1 : states.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i < 0 && RecipeStates.IsOnOff(r.Type) ? 1 : i;
    }

    public string? NameOf(Recipe r) => IndexOf(r) is var i && i >= 0 && r.States is { } s && i < s.Count ? s[i].Name : null;

    /// <summary>When a Hold turns itself off, or a stage moves on by itself.</summary>
    public DateTimeOffset? HoldUntil(string recipeId) { lock (_gate) return _states.GetValueOrDefault(recipeId)?.HoldUntil; }

    /// <summary>Keeps the new state. Returns why saving it failed, or null when it was saved.</summary>
    public string? Set(string recipeId, string state, DateTimeOffset? holdUntil)
    {
        string? error;
        lock (_gate)
        {
            _states[recipeId] = new Entry { State = state, HoldUntil = holdUntil };
            error = Save();
        }
        try { Changed?.Invoke(recipeId); } catch { }
        return error;
    }

    /// <summary>Tells the Recipes page that something it shows about this recipe changed, like a timeline starting.</summary>
    public void Touch(string recipeId)
    {
        try { Changed?.Invoke(recipeId); } catch { }
    }

    /// <summary>Deck: the cards drawn since the last shuffle.</summary>
    public IReadOnlyList<string> Drawn(string recipeId) { lock (_gate) return _states.GetValueOrDefault(recipeId)?.Drawn?.ToList() ?? new List<string>(); }

    /// <summary>Deck: keeps the last card and what has been drawn. Returns why saving failed, or null.</summary>
    public string? SetDrawn(string recipeId, string last, List<string> drawn)
    {
        string? error;
        lock (_gate)
        {
            _states[recipeId] = new Entry { State = last, Drawn = drawn };
            error = Save();
        }
        Touch(recipeId);
        return error;
    }

    /// <summary>Counter: the count, 0 when it has none yet.</summary>
    public double Count(string recipeId) { lock (_gate) return _states.GetValueOrDefault(recipeId)?.Count ?? 0; }

    /// <summary>Counter: keeps the count. Returns why saving failed, or null.</summary>
    public string? SetCount(string recipeId, double count)
    {
        string? error;
        lock (_gate)
        {
            _states[recipeId] = new Entry { Count = count };
            error = Save();
        }
        Touch(recipeId);
        return error;
    }

    /// <summary>The name saved for a recipe, whatever kind it is, like a deck's last card.</summary>
    public string? Saved(string recipeId) { lock (_gate) return _states.GetValueOrDefault(recipeId)?.State is { Length: > 0 } s ? s : null; }

    public string? SetHoldUntil(string recipeId, DateTimeOffset? until)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(recipeId, out var e)) return null;
            e.HoldUntil = until;
            return Save();
        }
    }

    string? Save()
    {
        if (_file is null) return null;
        try { AtomicFile.WriteJson(_file, _states); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
