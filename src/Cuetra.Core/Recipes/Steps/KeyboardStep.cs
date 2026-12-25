using System.Globalization;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>One key with the modifiers held for it, like Ctrl+Shift+F9. VirtualKey is the Windows key code.</summary>
public sealed record KeyChord(IReadOnlyList<int> Modifiers, int VirtualKey, string Text);

/// <summary>Where Press keys sends its keys. The desktop app sets Send; without it the step fails and says so.</summary>
public sealed class KeyboardControl
{
    /// <summary>Presses each chord in turn: modifiers down, key down, hold, key up, modifiers up, then the gap.</summary>
    public Func<IReadOnlyList<KeyChord>, TimeSpan, TimeSpan, CancellationToken, Task>? Send { get; set; }
}

/// <summary>keys.press: presses a key combination, or several in a row, in whatever window has focus.</summary>
public sealed class KeyboardStep(KeyboardControl? control) : IStepHandler
{
    public const string KindName = "keys.press";
    public const int MaxChords = 50, MaxHoldMs = 10000, MaxGapMs = 10000;
    public string Kind => KindName;
    public string Summary => "Press keys";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "keys");

    public static readonly StepInfo Info = new(KindName, "This PC", "Press keys",
        "Presses keys as if you typed them, in whatever window is in front, like F9 for a hotkey in another app or Ctrl+Shift+M. Several in a row: separate them with commas. Simulated runs press nothing.", new ArgSpec[]
        {
            new("keys", "Keys", ArgKind.Text, true, "Like Ctrl+Shift+F9, or F13, Enter. Modifiers: Ctrl, Alt, Shift, Win. Do not put viewer text here."),
            new("hold", "Hold each for (ms)", ArgKind.Number, Default: "50") { Min = 0, Max = MaxHoldMs },
            new("gap", "Pause between (ms)", ArgKind.Number, Default: "50") { Min = 0, Max = MaxGapMs },
        });

    static readonly Dictionary<string, int> Modifier = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["win"] = 0x5B, ["windows"] = 0x5B,
    };

    static readonly Dictionary<string, int> Named = BuildNames();

    static Dictionary<string, int> BuildNames()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20, ["escape"] = 0x1B, ["esc"] = 0x1B,
            ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
            ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
            ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27,
            ["printscreen"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14, ["numlock"] = 0x90, ["scrolllock"] = 0x91,
            ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["volumemute"] = 0xAD,
            ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["previoustrack"] = 0xB1, ["stopmedia"] = 0xB2,
            ["numpadadd"] = 0x6B, ["numpadsubtract"] = 0x6D, ["numpadmultiply"] = 0x6A, ["numpaddivide"] = 0x6F, ["numpaddecimal"] = 0x6E,
        };
        for (var c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (var c = '0'; c <= '9'; c++) { d[c.ToString()] = c; d["numpad" + c] = 0x60 + (c - '0'); }
        for (var i = 1; i <= 24; i++) d["F" + i] = 0x6F + i;
        return d;
    }

    /// <summary>Reads "Ctrl+Shift+F9, Enter" into chords, or says which part it does not know.</summary>
    public static IReadOnlyList<KeyChord> Parse(string text)
    {
        var chords = new List<KeyChord>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var names = part.Split('+', StringSplitOptions.TrimEntries);
            if (names.Any(n => n.Length == 0)) throw new StepException($"Press keys: \"{part}\" has an empty key. Write it like Ctrl+Shift+F9.");
            var mods = new List<int>();
            foreach (var m in names[..^1])
            {
                if (!Modifier.TryGetValue(m, out var vk)) throw new StepException($"Press keys: \"{m}\" in \"{part}\" is not Ctrl, Alt, Shift or Win.");
                if (!mods.Contains(vk)) mods.Add(vk);
            }
            var key = names[^1];
            if (!Named.TryGetValue(key, out var code))
                throw new StepException($"Press keys: Cuetra does not know the key \"{key}\". Use a letter, a number, F1 to F24, or a name like Enter, Space, Up, PageDown, PlayPause, VolumeUp.");
            chords.Add(new KeyChord(mods, code, part));
        }
        if (chords.Count == 0) throw new StepException("Press keys: no keys given. Write them like Ctrl+Shift+F9.");
        if (chords.Count > MaxChords) throw new StepException($"Press keys: {chords.Count} presses is more than {MaxChords} in one step.");
        return chords;
    }

    static int Ms(RunContext ctx, Step step, string key, int fallback, int max)
    {
        var text = ctx.OptionalArg(step, key)?.Trim();
        if (string.IsNullOrEmpty(text)) return fallback;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms < 0 || ms > max)
            throw new StepException($"Press keys: {key} must be a whole number of milliseconds from 0 to {max}, not \"{text}\".");
        return ms;
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var chords = Parse(ctx.RequireArg(step, "keys"));
        var hold = Ms(ctx, step, "hold", 50, MaxHoldMs);
        var gap = Ms(ctx, step, "gap", 50, MaxGapMs);
        var list = string.Join(", ", chords.Select(c => c.Text));
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would press {list} (simulated: nothing was pressed).");
            return StepOutcome.Continue;
        }
        var send = control?.Send ?? throw new StepException("Press keys works in the Cuetra desktop app on Windows. The headless runner cannot press keys.");
        await send(chords, TimeSpan.FromMilliseconds(hold), TimeSpan.FromMilliseconds(gap), ctx.CancellationToken).ConfigureAwait(false);
        ToolSteps.Say(ctx, $"Pressed {list}.");
        return StepOutcome.Continue;
    }
}
