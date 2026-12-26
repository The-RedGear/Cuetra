namespace Cuetra.Presentation;

public enum NoticeKind { Ok, Info, Warn, Error }

/// <summary>
/// A short message at the top of a page: green when something worked, amber for a heads-up, red when
/// something went wrong. It can carry one button (like Add a voice) and closes with its X.
/// </summary>
public sealed class Notice : ObservableObject
{
    string? _text;
    NoticeKind _kind;
    string? _actionText;
    Action? _action;

    public Notice()
    {
        Dismiss = new RelayCommand(Clear);
        Act = new RelayCommand(() => _action?.Invoke());
    }

    public string? Text { get => _text; private set => Set(ref _text, value); }
    public NoticeKind Kind { get => _kind; private set => Set(ref _kind, value); }
    public bool Shown => _text is not null;
    public string? ActionText { get => _actionText; private set => Set(ref _actionText, value); }
    public bool HasAction => _actionText is not null;
    public RelayCommand Dismiss { get; }
    public RelayCommand Act { get; }

    public void Show(string? text, NoticeKind kind = NoticeKind.Ok, string? actionText = null, Action? action = null)
    {
        if (string.IsNullOrWhiteSpace(text)) { Clear(); return; }
        Kind = kind;
        _action = action;
        ActionText = action is null ? null : actionText;
        Text = text;
        Raise(nameof(Shown));
        Raise(nameof(HasAction));
    }

    public void Ok(string text, string? actionText = null, Action? action = null) => Show(text, NoticeKind.Ok, actionText, action);
    public void Info(string text) => Show(text, NoticeKind.Info);
    public void Warn(string text) => Show(text, NoticeKind.Warn);
    public void Error(string text) => Show(text, NoticeKind.Error);

    public void Clear()
    {
        Text = null;
        ActionText = null;
        _action = null;
        Raise(nameof(Shown));
        Raise(nameof(HasAction));
    }
}
