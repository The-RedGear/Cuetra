using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>A dialog with a password box. The desktop hands what is typed to Secret, never to a binding.</summary>
public interface ISecretField
{
    string Secret { set; }
}

/// <summary>Paste a Claude or OpenAI API key: saved to SecretStore on Save, never shown again.</summary>
public sealed class AiKeyDialog(AiReplies replies, string service) : DialogViewModel, ISecretField
{
    bool IsOpenAi => service == AiService.ChatGpt;
    public override string Title => IsOpenAi ? "OpenAI API key" : "Claude API key";
    public string Label => Title;
    public string Secret { private get; set; } = "";
    public string Hint => replies.HasKeyFor(service)
        ? "A key is saved, encrypted on this PC. Paste a new one to replace it."
        : IsOpenAi
            ? "Make one at platform.openai.com under API keys. Answers are billed to that account, not to a ChatGPT Plus plan."
            : "Make one at console.anthropic.com under API keys. Replies are billed to that account.";

    protected override bool TryAccept()
    {
        var key = Secret.Trim();
        if (key.Length == 0) { Error = "Paste the key first."; return false; }
        if (IsOpenAi)
        {
            if (key.StartsWith("sk-ant-", StringComparison.Ordinal)) { Error = "That is a Claude key. Paste it under Claude instead."; return false; }
            if (!key.StartsWith("sk-", StringComparison.Ordinal)) { Error = "That does not look like an OpenAI API key. They start with sk-."; return false; }
            replies.SetOpenAiKey(key);
        }
        else
        {
            if (!key.StartsWith("sk-ant-", StringComparison.Ordinal)) { Error = "That does not look like a Claude API key. They start with sk-ant-."; return false; }
            replies.SetKey(key);
        }
        return true;
    }
}

/// <summary>One variable the personality window offers to insert.</summary>
public sealed record VariableChip(string Name, string Help)
{
    public string Token => $"%{Name}%";
}

/// <summary>
/// One saved personality, in a window with room to write: its name, a big editor, the variables it
/// can use, and Try it, which asks Claude once with sample values. A new name renames it everywhere.
/// </summary>
public sealed class PersonalityDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly AiReplies _replies;
    readonly string? _current;
    string _name;
    string _text;
    string _question = "What are you up to today?";
    string _tryAnswer = "";
    bool _trying;

    /// <summary><paramref name="current"/> is the personality to edit; null makes a new one, starting from <paramref name="startFrom"/>.</summary>
    public PersonalityDialog(ShowHost host, string? current = null, string? startFrom = null)
    {
        _host = host;
        _replies = host.Replies;
        var p = _replies.Settings.Find(current);
        _current = p?.Name;
        _name = p?.Name ?? NewName(startFrom);
        _text = p?.Text ?? (startFrom is null ? AiReplySettings.DefaultPersonalityText : _replies.Settings.Find(startFrom)?.Text ?? AiReplySettings.DefaultPersonalityText);
        var globals = host.Variables.Globals.Select(g => new VariableChip(g.Name, "Global variable, now: " + Short(g.Value)));
        Variables = Common.Concat(globals).ToList();
        TryIt = new AsyncCommand(TryAsync, ex => TryAnswer = "Could not try it: " + ex.Message, () => !_trying);
        Reset = new RelayCommand(() => Text = AiReplySettings.DefaultPersonalityText);
    }

    string NewName(string? copyOf)
    {
        var wanted = copyOf is null ? "New personality" : $"{copyOf} copy";
        if (_replies.Settings.Find(wanted) is null) return wanted;
        for (var i = 2; ; i++) if (_replies.Settings.Find($"{wanted} {i}") is null) return $"{wanted} {i}";
    }

    static readonly VariableChip[] Common =
    {
        new("user", "Who typed the command"),
        new("broadcaster", "You, the streamer"),
        new("rawInput", "What they typed after the command"),
        new("game", "The category you are streaming"),
        new("title", "Your stream title"),
        new("viewers", "Viewers right now"),
    };

    static string Short(string s) => s.Length > 30 ? s[..30] + "..." : s;

    public override string Title => _current is null ? "New personality" : "Edit personality";
    public override double Width => 860;
    public override string OkText => _current is null ? "Add personality" : "Save";

    public IReadOnlyList<VariableChip> Variables { get; }
    public AsyncCommand TryIt { get; }
    public RelayCommand Reset { get; }

    public string Name { get => _name; set => Set(ref _name, value); }

    public string Text
    {
        get => _text;
        set { if (Set(ref _text, value)) Raise(nameof(CountText)); }
    }

    public string CountText => $"{_text.Length:N0} characters";

    /// <summary>Who uses it, under the name box. Empty for a new one.</summary>
    public string UsedText
    {
        get
        {
            if (_current is null) return "AI steps pick it by name from their Personality setting.";
            var n = _host.PersonalityUses(_current);
            var used = n == 0 ? "No steps use it yet." : $"Used by {n} step{(n == 1 ? "" : "s")}. A new name changes in those steps too.";
            return _current.Equals(_replies.Settings.Default, StringComparison.OrdinalIgnoreCase) ? "Your default personality. " + used : used;
        }
    }

    public string Question { get => _question; set => Set(ref _question, value); }
    public string TryAnswer { get => _tryAnswer; private set => Set(ref _tryAnswer, value); }
    string Service => AiService.Label(_replies.Settings.Service);
    public bool CanTry => _replies.HasKeyFor(_replies.Settings.Service);
    public string TryHint => CanTry
        ? $"Asks {Service} once with %user% as Tester. It uses a few tokens from your {Service} account."
        : $"Add a {Service} API key on the AI assistants page to try it.";

    /// <summary>The personality with sample values, the way Try it sends it.</summary>
    internal string Sample() => _text
        .Replace("%user%", "Tester", StringComparison.OrdinalIgnoreCase)
        .Replace("%rawInput%", _question, StringComparison.OrdinalIgnoreCase);

    async Task TryAsync()
    {
        if (!CanTry) { TryAnswer = TryHint; return; }
        Error = null;
        _trying = true;
        TryIt.NotifyCanExecuteChanged();
        TryAnswer = $"Asking {Service}...";
        try
        {
            var answer = await _replies.AskAsync(Sample(), _question, _replies.Settings.Longest);
            TryAnswer = $"{answer.Text}   ({answer.Text.Length} characters, {answer.OutputTokens} tokens out)";
        }
        catch (AiReplyException ex) { TryAnswer = ex.Message; }
        finally { _trying = false; TryIt.NotifyCanExecuteChanged(); }
    }

    protected override bool TryAccept()
    {
        if (_replies.NameProblem(_name, _current) is { } problem) { Error = problem; return false; }
        if (string.IsNullOrWhiteSpace(_text)) { Error = "Write the personality first, or press Use the example."; return false; }
        try { _host.SavePersonality(_current, _name, _text); }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException) { Error = ex.Message; return false; }
        return true;
    }
}

/// <summary>An item in a list where the saved value and the words shown differ, like a model id and its name.</summary>
public sealed record ChoiceItem(string Id, string Label)
{
    public override string ToString() => Label;
}
