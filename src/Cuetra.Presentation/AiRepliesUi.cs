using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>A dialog with a password box. The desktop hands what is typed to Secret, never to a binding.</summary>
public interface ISecretField
{
    string Secret { set; }
}

/// <summary>Paste Claude API key: saved to SecretStore on Save, never shown again.</summary>
public sealed class ClaudeKeyDialog(AiReplies replies) : DialogViewModel, ISecretField
{
    public override string Title => "Claude API key";
    public string Secret { private get; set; } = "";
    public string Hint => replies.HasKey
        ? "A key is saved, encrypted on this PC. Paste a new one to replace it."
        : "Make one at console.anthropic.com under API keys. Replies are billed to that account.";

    protected override bool TryAccept()
    {
        var key = Secret.Trim();
        if (key.Length == 0) { Error = "Paste the key first."; return false; }
        if (!key.StartsWith("sk-ant-", StringComparison.Ordinal)) { Error = "That does not look like a Claude API key. They start with sk-ant-."; return false; }
        replies.SetKey(key);
        return true;
    }
}

/// <summary>One variable the personality window offers to insert.</summary>
public sealed record VariableChip(string Name, string Help)
{
    public string Token => $"%{Name}%";
}

/// <summary>
/// The default personality, in a window with room to write: a big editor, the variables it can use,
/// a Longest reply box of its own, and Try it, which asks Claude once with sample values.
/// </summary>
public sealed class PersonalityDialog : DialogViewModel
{
    readonly AiReplies _replies;
    string _text;
    string _longest;
    string _question = "What are you up to today?";
    string _tryAnswer = "";
    bool _trying;

    public PersonalityDialog(ShowHost host)
    {
        _replies = host.Replies;
        _text = _replies.Settings.Personality;
        _longest = _replies.Settings.Longest.ToString();
        var globals = host.Variables.Globals.Select(g => new VariableChip(g.Name, "Global variable, now: " + Short(g.Value)));
        Variables = Common.Concat(globals).ToList();
        TryIt = new AsyncCommand(TryAsync, ex => TryAnswer = "Could not try it: " + ex.Message, () => !_trying);
        Reset = new RelayCommand(() => Text = AiReplySettings.DefaultPersonalityText);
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

    public override string Title => "Default personality";
    public override double Width => 860;

    public IReadOnlyList<VariableChip> Variables { get; }
    public AsyncCommand TryIt { get; }
    public RelayCommand Reset { get; }

    public string Text
    {
        get => _text;
        set { if (Set(ref _text, value)) Raise(nameof(CountText)); }
    }

    public string CountText => $"{_text.Length:N0} characters";

    /// <summary>The character limit, separate from the write-up so it is easy to find. 50 to 500.</summary>
    public string Longest { get => _longest; set => Set(ref _longest, value); }

    public string Question { get => _question; set => Set(ref _question, value); }
    public string TryAnswer { get => _tryAnswer; private set => Set(ref _tryAnswer, value); }
    public bool CanTry => _replies.HasKey;
    public string TryHint => _replies.HasKey
        ? "Asks Claude once with %user% as Tester. It uses a few tokens from your Claude account."
        : "Add a Claude API key on the AI assistants page to try it.";

    bool ReadLongest(out int n)
    {
        if (int.TryParse(_longest, out n) && n is >= AiReplySettings.MinLongest and <= AiReplySettings.MaxLongest) return true;
        Error = $"Longest reply must be a number from {AiReplySettings.MinLongest} to {AiReplySettings.MaxLongest} characters.";
        return false;
    }

    /// <summary>The personality with sample values, the way Try it sends it.</summary>
    internal string Sample() => _text
        .Replace("%user%", "Tester", StringComparison.OrdinalIgnoreCase)
        .Replace("%rawInput%", _question, StringComparison.OrdinalIgnoreCase);

    async Task TryAsync()
    {
        if (!ReadLongest(out var longest)) return;
        if (!_replies.HasKey) { TryAnswer = TryHint; return; }
        Error = null;
        _trying = true;
        TryIt.NotifyCanExecuteChanged();
        TryAnswer = "Asking Claude...";
        try
        {
            var answer = await _replies.AskAsync(Sample(), _question, longest);
            TryAnswer = $"{answer.Text}   ({answer.Text.Length} characters, {answer.OutputTokens} tokens out)";
        }
        catch (AiReplyException ex) { TryAnswer = ex.Message; }
        finally { _trying = false; TryIt.NotifyCanExecuteChanged(); }
    }

    protected override bool TryAccept()
    {
        if (string.IsNullOrWhiteSpace(_text)) { Error = "Write a personality first, or press Reset to default."; return false; }
        if (!ReadLongest(out var longest)) return false;
        var s = _replies.Settings;
        _replies.Save(new AiReplySettings { Model = s.Model, Personality = _text.Trim(), Longest = longest });
        return true;
    }
}

/// <summary>An item in a list where the saved value and the words shown differ, like a model id and its name.</summary>
public sealed record ChoiceItem(string Id, string Label)
{
    public override string ToString() => Label;
}
