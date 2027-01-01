using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>Where Try it takes its sample values from: a chat command, a chat message, or a trigger like Raid.</summary>
public sealed record TryItSource(string Title, Trigger Trigger)
{
    /// <summary>A chat command or message: the box for what the viewer typed shows.</summary>
    public bool TakesTyping => Trigger.Kind == TriggerKind.Command || Trigger.Kind == TriggerKind.Event && Trigger.Type == Core.Events.EventTypes.ChatMessage;
    public override string ToString() => Title;
}

/// <summary>
/// Help's Try it box: type text with %variables% and see what a run would turn it into, right away.
/// Values come from the same run Simulate would start (VariablePreview), so what you see here is what a
/// test run shows. Names Cuetra does not know are pointed out.
/// </summary>
public sealed class VariableTryIt : ObservableObject
{
    readonly RecipeRuntime _runtime;
    string _text;
    string _typed = "!hello Ava and friends";
    TryItSource _source;

    public VariableTryIt(RecipeRuntime runtime, string text, TriggerInfo? from = null)
    {
        _runtime = runtime;
        _text = text;
        var sources = new List<TryItSource>
        {
            new("A chat command", new Trigger { Kind = TriggerKind.Command, Command = "!hello" }),
            new("A chat message", new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = Core.Events.EventTypes.ChatMessage }),
        };
        if (from is { Kind: TriggerKind.Event } t && t.Type != Core.Events.EventTypes.ChatMessage) sources.Insert(0, new TryItSource($"{t.Title} ({t.Category})", t.Create()));
        Sources = sources;
        _source = sources[0];
        Update();
    }

    public IReadOnlyList<TryItSource> Sources { get; }
    public TryItSource Source { get => _source; set { if (value is not null && Set(ref _source, value)) { Raise(nameof(TakesTyping)); Update(); } } }
    public bool TakesTyping => _source.TakesTyping;

    /// <summary>The text to fill in, like Thanks %user% for %viewers% viewers.</summary>
    public string Text { get => _text; set { if (Set(ref _text, value ?? "")) Update(); } }

    /// <summary>What the sample viewer typed in chat, for a chat command or message.</summary>
    public string Typed { get => _typed; set { if (Set(ref _typed, value ?? "")) Update(); } }

    public string Result { get; private set; } = "";
    public bool HasResult => Result.Length > 0;
    /// <summary>Each variable the text used and the value it got.</summary>
    public IReadOnlyList<HelpLine> Used { get; private set; } = [];
    public bool HasUsed => Used.Count > 0;
    /// <summary>Names Cuetra does not know, said plainly, or null.</summary>
    public string? Unknown { get; private set; }

    void Update()
    {
        var typed = _source.Trigger.Kind == TriggerKind.Command ? CommandText() : _typed;
        var r = VariablePreview.Render(_runtime, _source.Trigger, _text, _source.TakesTyping ? typed : null);
        Result = r.Text;
        Used = r.Used.Select(u => new HelpLine(u.Name, u.Value.Length == 0 ? "empty" : u.Value)).ToList();
        Unknown = r.Unknown.Count == 0 ? null
            : $"Cuetra does not know {string.Join(", ", r.Unknown.Select(n => $"%{n}%"))}, so it stays as written. Check the spelling, or pick one with the variable button beside a step setting.";
        foreach (var name in new[] { nameof(Result), nameof(HasResult), nameof(Used), nameof(HasUsed), nameof(Unknown) }) Raise(name);
    }

    // The command trigger listens for !hello, so what the viewer typed is read as !hello and the words after it.
    string CommandText()
    {
        var t = _typed.Trim();
        var first = t.Split(' ', 2)[0];
        _source.Trigger.Command = first.StartsWith('!') && first.Length > 1 ? first : "!hello";
        return first.StartsWith('!') ? t : $"!hello {t}".Trim();
    }
}
