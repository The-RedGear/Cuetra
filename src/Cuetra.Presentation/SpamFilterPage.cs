using System.Collections.ObjectModel;
using Cuetra.Core.Events;
using Cuetra.Core.Moderation;

namespace Cuetra.Presentation;

/// <summary>How one kind of viewer is treated by the rule open on the Spam filter page.</summary>
public sealed class SpamAudienceRow : ObservableObject
{
    int _choice;
    readonly Action _changed;

    public SpamAudienceRow(string who, SpamAudience action, Action changed, bool isFixed = false, string? note = null)
    {
        Who = who;
        _choice = (int)action;
        _changed = changed;
        Fixed = isFixed;
        Note = note;
    }

    public string Who { get; }
    public bool Fixed { get; }
    public bool CanChange => !Fixed;
    public string? Note { get; }
    public static IReadOnlyList<string> Choices { get; } = new[] { "Catch", "Warn only", "Allow" };
    public int Choice { get => _choice; set { if (!Fixed && Set(ref _choice, value)) { Raise(nameof(Action)); _changed(); } } }
    public SpamAudience Action => (SpamAudience)_choice;
}

/// <summary>One rung of the strike ladder.</summary>
public sealed class SpamLadderRow : ObservableObject
{
    int _action;
    string _seconds, _say, _reason, _strike = "";
    readonly Action _changed;

    public SpamLadderRow(SpamStep step, Action changed)
    {
        _action = (int)step.Action;
        _seconds = step.Seconds.ToString();
        _say = step.Say ?? "";
        _reason = step.Reason ?? "";
        _changed = changed;
    }

    public static IReadOnlyList<string> Actions { get; } = new[] { "Remove the message", "Time out", "Ban", "Twitch warning" };
    public string Strike { get => _strike; set => Set(ref _strike, value); }
    public int ActionIndex { get => _action; set { if (Set(ref _action, value)) { Raise(nameof(ShowSeconds)); Raise(nameof(ShowReason)); _changed(); } } }
    public bool ShowSeconds => _action == (int)SpamAction.Timeout;
    public bool ShowReason => _action != (int)SpamAction.Delete;
    public string Seconds { get => _seconds; set { if (Set(ref _seconds, value)) _changed(); } }
    public string Say { get => _say; set { if (Set(ref _say, value)) _changed(); } }
    public string Reason { get => _reason; set { if (Set(ref _reason, value)) _changed(); } }

    public SpamStep ToStep(int fallbackSeconds = 600) => new()
    {
        Action = (SpamAction)_action,
        Seconds = int.TryParse(_seconds.Trim(), out var s) && s > 0 ? s : fallbackSeconds,
        Say = string.IsNullOrWhiteSpace(_say) ? null : _say.Trim(),
        Reason = string.IsNullOrWhiteSpace(_reason) ? null : _reason.Trim(),
    };
}

/// <summary>One spam rule in the list on the left, and everything the editor on the right shows for it.</summary>
public sealed class SpamRuleRow : ObservableObject
{
    readonly SpamRule _rule;
    readonly Action _changed;
    string _name, _words, _threshold, _window, _reset, _warn;
    bool _on;
    int _count, _use, _voiceAction;
    bool _closer;
    string _replacement;

    public SpamRuleRow(SpamRule rule, IEnumerable<string> customGroups, int count, Action changed, IReadOnlyList<string>? sounds = null)
    {
        BleepSounds = new[] { BleepTone }.Concat(sounds ?? Array.Empty<string>()).ToList();
        _bleepSound = rule.BleepSound is { Length: > 0 } bs ? bs : BleepTone;
        if (!BleepSounds.Contains(_bleepSound, StringComparer.OrdinalIgnoreCase)) BleepSounds = BleepSounds.Append(_bleepSound).ToList();
        _rule = rule;
        _changed = changed;
        _name = rule.Name;
        _on = rule.Enabled;
        _words = string.Join(Environment.NewLine, rule.Words);
        _threshold = rule.Threshold.ToString();
        _window = rule.WindowSeconds.ToString();
        _reset = rule.StrikeResetMinutes.ToString();
        _warn = rule.WarnText ?? "";
        _count = count;
        _use = (int)rule.Use;
        _voiceAction = rule.CanCutWords ? (int)rule.VoiceAction : 0;
        _closer = rule.CloserMatch;
        _replacement = rule.Replacement;

        SpamAudience Of(string who) => rule.Audience.FirstOrDefault(a => a.Who.Equals(who, StringComparison.OrdinalIgnoreCase))?.Action ?? SpamAudience.Catch;
        foreach (var who in new[] { SpamFilter.AudienceNotFollowing, SpamFilter.AudienceFollowers, "Subscribers", "VIPs" }.Concat(customGroups))
            Audience.Add(new SpamAudienceRow(who, Of(who), changed, note: who == SpamFilter.AudienceNotFollowing ? "Twitch is asked once per viewer" : null));
        // Kept rows for groups that were deleted since, so nothing is lost silently.
        foreach (var gone in rule.Audience.Where(a => !Audience.Any(r => r.Who.Equals(a.Who, StringComparison.OrdinalIgnoreCase))))
            Audience.Add(new SpamAudienceRow(gone.Who, gone.Action, changed, note: "This viewer group no longer exists"));
        Audience.Add(new SpamAudienceRow("Moderators", SpamAudience.Allow, changed, isFixed: true, note: "Always, for every rule"));

        foreach (var step in rule.Ladder.DefaultIfEmpty(new SpamStep())) Ladder.Add(new SpamLadderRow(step, changed));
        NumberSteps();
        AddStep = new RelayCommand(() => { Ladder.Add(new SpamLadderRow(new SpamStep { Action = SpamAction.Timeout }, changed)); NumberSteps(); changed(); }, () => Ladder.Count < 6);
        RemoveStep = new RelayCommand(p => { if (p is SpamLadderRow r && Ladder.Count > 1) { Ladder.Remove(r); NumberSteps(); changed(); } });
    }

    public string Id => _rule.Id;
    public SpamKind Kind => _rule.Kind;
    public string KindText => SpamPresets.KindName(Kind);
    public string Glyph => Kind switch
    {
        SpamKind.Links => Glyphs.Link,
        SpamKind.Caps => "\uE8D2",
        SpamKind.Repeat => Glyphs.Reload,
        SpamKind.PixelArt => "\uE80A",
        SpamKind.SwearWords => Glyphs.Chat,
        SpamKind.Emotes => "\uE76E",
        _ => Glyphs.Warning,
    };

    public string Name { get => _name; set { if (Set(ref _name, value)) _changed(); } }
    public bool On { get => _on; set { if (Set(ref _on, value)) _changed(); } }
    public int Count { get => _count; set { if (Set(ref _count, value)) Raise(nameof(CountText)); } }
    public string CountText => _count == 0 ? "" : _count.ToString();

    public bool ShowWords => Kind is SpamKind.Phrases or SpamKind.SwearWords or SpamKind.Links;
    public string WordsLabel => Kind switch
    {
        SpamKind.Links => "Sites that are always fine, one per line",
        SpamKind.Phrases => "Words and phrases to catch, one per line",
        _ => "Words to catch, one per line",
    };
    public string WordsHint => Kind switch
    {
        SpamKind.Links => "twitch.tv also allows clips.twitch.tv. Add a path to allow only that part: youtube.com/@mychannel.",
        _ when _closer => "Catches sh1t, f*ck and s h i t, and names like BigDick_99. End a word with * to catch longer words: fuck* catches fucking.",
        _ => "Catches sh1t, shiiit and s h i t too. End a word with * to catch longer words: fuck* catches fucking.",
    };
    public string Words { get => _words; set { if (Set(ref _words, value)) _changed(); } }
    public bool IsWordList => _rule.IsWordList;
    public bool CloserMatch { get => _closer; set { if (Set(ref _closer, value)) { Raise(nameof(WordsHint)); _changed(); } } }

    public bool ShowThreshold => Kind is SpamKind.Caps or SpamKind.PixelArt or SpamKind.Repeat or SpamKind.Emotes;
    public string ThresholdLabel => Kind switch
    {
        SpamKind.Caps => "Catch when this much of a message is capitals, percent (12 letters or more)",
        SpamKind.PixelArt => "Catch when this much of a message is Braille or block characters, percent",
        SpamKind.Repeat => "Catch the same message this many times",
        _ => "Catch one word or emote this many times in a message",
    };
    public string Threshold { get => _threshold; set { if (Set(ref _threshold, value)) _changed(); } }
    public bool ShowWindow => Kind == SpamKind.Repeat;
    public string Window { get => _window; set { if (Set(ref _window, value)) _changed(); } }

    public ObservableCollection<SpamAudienceRow> Audience { get; } = new();
    public ObservableCollection<SpamLadderRow> Ladder { get; } = new();
    public RelayCommand AddStep { get; }
    public RelayCommand RemoveStep { get; }
    public string ResetMinutes { get => _reset; set { if (Set(ref _reset, value)) _changed(); } }

    public static IReadOnlyList<string> UseChoices { get; } = new[] { "Chat", "Voice", "Both" };
    /// <summary>0 Chat, 1 Voice, 2 Both.</summary>
    public int UseIndex { get => _use; set { if (Set(ref _use, value)) { Raise(nameof(ForVoice)); Raise(nameof(ForChat)); Raise(nameof(ShowWarnText)); _changed(); } } }
    public bool ForVoice => _use != 0;
    public bool ForChat => _use != 1;
    /// <summary>Word rules can cut words out of speech; the rest can only skip it.</summary>
    public IReadOnlyList<string> VoiceChoices => _rule.CanCutWords ? new[] { "Leave out the words", "Bleep them", "Skip the message", "Say something else" } : new[] { "Skip the message" };
    public int VoiceActionIndex { get => _voiceAction; set { if (Set(ref _voiceAction, value)) { Raise(nameof(ShowBleepSound)); Raise(nameof(ShowReplacement)); _changed(); } } }
    public bool ShowReplacement => _rule.CanCutWords && _voiceAction == (int)SpamVoiceAction.Replace;
    public string Replacement { get => _replacement; set { if (Set(ref _replacement, value ?? "")) _changed(); } }

    const string BleepTone = "Bleep tone";
    string _bleepSound;
    /// <summary>The bleep tone, then your sounds from Voice > Sounds.</summary>
    public IReadOnlyList<string> BleepSounds { get; private set; }
    public string BleepSound { get => _bleepSound; set { if (value is not null && Set(ref _bleepSound, value)) _changed(); } }
    public bool ShowBleepSound => _rule.CanCutWords && _voiceAction == (int)SpamVoiceAction.Bleep;
    public string WarnText { get => _warn; set { if (Set(ref _warn, value)) _changed(); } }
    public bool ShowWarnText => ForChat && Audience.Any(a => a.Action == SpamAudience.Warn);

    internal void AudienceChanged() => Raise(nameof(ShowWarnText));

    void NumberSteps()
    {
        for (var i = 0; i < Ladder.Count; i++)
            Ladder[i].Strike = (i == Ladder.Count - 1 && i > 0 ? $"{Ordinal(i + 1)} and on" : Ordinal(i + 1)) + " strike";
        AddStep?.NotifyCanExecuteChanged();
    }

    static string Ordinal(int n) => n switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => n + "th" };

    static int Number(string text, int fallback) => int.TryParse(text.Trim(), out var n) && n > 0 ? n : fallback;

    public SpamRule ToRule() => new()
    {
        Id = _rule.Id,
        Name = string.IsNullOrWhiteSpace(_name) ? KindText : _name.Trim(),
        Kind = Kind,
        Enabled = _on,
        Words = _words.Split('\n').Select(w => w.Trim()).Where(w => w.Length > 0).ToList(),
        Threshold = Number(_threshold, _rule.Threshold),
        WindowSeconds = Number(_window, _rule.WindowSeconds),
        Audience = Audience.Where(a => !a.Fixed && a.Action != SpamAudience.Catch).Select(a => new SpamAudienceEntry { Who = a.Who, Action = a.Action }).ToList(),
        Ladder = Ladder.Select(l => l.ToStep()).ToList(),
        StrikeResetMinutes = Number(_reset, _rule.StrikeResetMinutes),
        WarnText = string.IsNullOrWhiteSpace(_warn) ? null : _warn.Trim(),
        Use = (SpamUse)Math.Clamp(_use, 0, 2),
        VoiceAction = _rule.CanCutWords ? (SpamVoiceAction)Math.Clamp(_voiceAction, 0, 3) : SpamVoiceAction.Skip,
        BleepSound = _bleepSound == BleepTone ? null : _bleepSound,
        Replacement = _replacement,
        CloserMatch = _closer,
    };
}

/// <summary>
/// The one list of rules behind Moderation > Spam filter and Moderation > Word filter, in the order they are
/// checked. Both pages show its rows and change them here, so neither can save over what the other did.
/// </summary>
public sealed class SpamRuleList
{
    readonly AppSession _s;
    bool _enabled, _loading;
    object? _unsavedOn;
    List<string> _groupNames = new();

    public SpamRuleList(AppSession s, IShellServices ui)
    {
        _s = s;
        s.Host.Spam.Changed += () => ui.Post(() => { foreach (var r in Rows) r.Count = _s.Host.Spam.Caught(r.Id); });
        // Viewers joining a group by its rules can happen any minute: only a new, renamed or deleted group changes these pages.
        s.Host.Groups.Changed += () => ui.Post(() => { if (!_groupNames.SequenceEqual(_s.Host.Groups.Custom.Select(g => g.Name))) Load(); });
        Load();
    }

    /// <summary>Every rule, on whichever page it shows.</summary>
    public List<SpamRuleRow> Rows { get; } = new();

    /// <summary>The switch for the whole filter: it covers the rules on both pages.</summary>
    public bool Enabled { get => _enabled; set { if (_enabled != value) { _enabled = value; Save(null); } } }

    /// <summary>The rows were read again, so every row is a new one.</summary>
    public event Action? Loaded;
    /// <summary>A rule or the switch changed, on either page.</summary>
    public event Action? Changed;

    /// <summary>Why the last save failed, or null.</summary>
    public string? Problem { get; private set; }
    /// <summary>True on the page whose change could not be saved, so the question before closing names it once.</summary>
    public bool IsUnsavedOn(object page) => ReferenceEquals(_unsavedOn, page);

    void Load()
    {
        _loading = true;
        var st = _s.Host.Spam.Settings;
        _enabled = st.Enabled;
        _groupNames = _s.Host.Groups.Custom.Select(g => g.Name).ToList();
        Rows.Clear();
        Rows.AddRange(st.Rules.Select(Row));
        _loading = false;
        Loaded?.Invoke();
    }

    public SpamRuleRow Row(SpamRule r)
    {
        SpamRuleRow? row = null;
        row = new SpamRuleRow(r, _groupNames, _s.Host.Spam.Caught(r.Id), () => { row?.AudienceChanged(); Save(null); }, _s.Host.Voices.Sounds.Select(x => x.Name).ToList());
        return row;
    }

    /// <summary>Always writes every rule. <paramref name="page"/> is the page being looked at, when it is known.</summary>
    public void Save(object? page)
    {
        if (_loading) return;
        try
        {
            _s.Host.Spam.Save(new SpamFilterSettings { Enabled = _enabled, Rules = Rows.Select(r => r.ToRule()).ToList() });
            Problem = null;
            _unsavedOn = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = $"Could not save the spam filter: {ex.Message}";
            _s.Host.Activity.Error("ui", Problem);
            _unsavedOn = page ?? _unsavedOn ?? Open;
        }
        Changed?.Invoke();
    }

    /// <summary>The page on screen last: a change to a row was made there.</summary>
    public object? Open { get; set; }
}

/// <summary>
/// Moderation > Spam filter. Rules on the left, the open rule on the right: what it catches, how each
/// kind of viewer is treated, the strike ladder, and a box to try a message as different viewers.
/// Every change saves straight away. The rules for swear words and slurs are on Word filter.
/// </summary>
public class SpamFilterViewModel : PageViewModel, IRowMenus, IListMenus, ISavesEdits, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly SpamRuleList _list;
    SpamRuleRow? _selected;
    string _tryText = "", _tryResult = "";
    int _tryAs;
    bool? _tryCaught;
    string? _message;

    public SpamFilterViewModel(AppSession s, IShellServices ui, SpamRuleList list)
    {
        _s = s;
        _ui = ui;
        _list = list;
        list.Open ??= this;
        list.Loaded += Load;
        list.Changed += Changed;
        Load();
    }

    /// <summary>The rules this page shows. The rest are on the other page.</summary>
    protected virtual bool Shows(SpamKind kind) => kind != SpamKind.SwearWords;

    public override void OnShown() => _list.Open = this;

    public override string Title => "Spam filter";
    /// <summary>Beside the switch for the whole filter.</summary>
    public virtual string SwitchText => "Spam filter";
    public string SwitchTip => "Turns every rule off or on, on Spam filter and on Word filter";
    /// <summary>Set by the shell, for the line that says where the swear words went. Null on Word filter.</summary>
    public RelayCommand? OpenWordFilter { get; set; }

    /// <summary>The right-click menu: turn the filter on or off, add a rule.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Check(SwitchText + " on", Enabled, () => Enabled = !Enabled),
        MenuEntry.Separator,
        MenuEntry.Sub("Add a rule", Glyphs.Add, ListMenu("spam.add")!.ToArray()),
    };
    public override string? Subtitle => "Catch spam before it reaches your recipes. Pick a rule, decide who it applies to, and what happens on each strike. Needs Twitch signed in as a moderator.";

    public bool Enabled { get => _list.Enabled; set => _list.Enabled = value; }
    public ObservableCollection<SpamRuleRow> Rules { get; } = new();
    public SpamRuleRow? Selected { get => _selected; set { if (Set(ref _selected, value)) { Raise(nameof(HasSelected)); Retest(); } } }
    public bool HasSelected => _selected is not null;
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public static IReadOnlyList<string> TryAsChoices { get; } = new[] { "Not following", "Follower", "Subscriber", "VIP" };
    public string TryText { get => _tryText; set { if (Set(ref _tryText, value)) Retest(); } }
    public int TryAs { get => _tryAs; set { if (Set(ref _tryAs, value)) Retest(); } }
    public string TryResult { get => _tryResult; private set => Set(ref _tryResult, value); }
    /// <summary>Null: nothing typed. True: caught. False: it gets through.</summary>
    public bool? TryCaught { get => _tryCaught; private set => Set(ref _tryCaught, value); }

    void Load()
    {
        var keep = _selected?.Id;
        Raise(nameof(Enabled));
        Rules.Clear();
        foreach (var r in _list.Rows.Where(r => Shows(r.Kind))) Rules.Add(r);
        Selected = Rules.FirstOrDefault(r => r.Id == keep) ?? Rules.FirstOrDefault();
    }

    void Changed()
    {
        Raise(nameof(Enabled));
        Message = _list.Problem;
        Raise(nameof(HasUnsavedEdits));
        Retest();
    }

    /// <summary>The filter saves every change; this is true only when that save failed.</summary>
    public bool HasUnsavedEdits => _list.IsUnsavedOn(this);

    public void SaveEdits() => _list.Save(this);

    void Retest()
    {
        RetestChat();
        // What a voice rule does to it, after what chat does.
        if (TryCaught is null || SpamFilter.ScreenSpeech(_list.Rows.Select(r => r.ToRule()), _tryText) is not { } heard) return;
        TryResult += heard.Pieces.Count == 0 ? " Not read aloud." : " Read aloud as: " + string.Join(" ", heard.Pieces.Select(p => p.Text));
    }

    void RetestChat()
    {
        if (string.IsNullOrWhiteSpace(_tryText)) { TryCaught = null; TryResult = "Type a message to see what the filter would do."; return; }
        var rules = _list.Rows.Select(r => r.ToRule()).ToList();   // the rules on both pages, in the order chat meets them
        if (rules.All(r => !r.Enabled)) { TryCaught = false; TryResult = "Every rule is off, so nothing is caught."; return; }
        var v = Verdict(_tryAs, rules);
        TryCaught = v is not null;
        if (v is null)
        {
            TryResult = Selected is { Kind: SpamKind.Repeat }
                ? "Gets through. Same message again needs several messages, so this box cannot show it."
                : "Gets through to your recipes.";
            return;
        }
        var what = v.Action == SpamAudience.Warn
            ? $"removed and warned, because {v.Because} are only warned"
            : $"strike 1, {SpamFilter.ActionText(v.Rule.Ladder.FirstOrDefault() ?? new SpamStep())}";
        var others = Enumerable.Range(0, TryAsChoices.Count).Where(i => i != _tryAs)
            .Select(i => (Who: TryAsChoices[i].ToLowerInvariant(), V: Verdict(i, rules)))
            .Where(o => o.V is null).Select(o => o.Who).ToList();
        TryResult = $"Caught by {v.Rule.Name} ({v.Match}): {what}."
            + (others.Count > 0 ? $" As a {string.Join(" or a ", others)} it would get through." : "");
    }

    SpamVerdict? Verdict(int asIndex, IReadOnlyList<SpamRule> rules)
    {
        var roles = asIndex switch { 2 => new[] { Roles.Subscriber }, 3 => new[] { Roles.Vip }, _ => Array.Empty<string>() };
        return _s.Host.Spam.Test(_tryText, new SpamTester(asIndex == 1, roles), rules);
    }

    void Add(SpamRule rule)
    {
        var row = _list.Row(rule);
        _list.Rows.Add(row);
        Rules.Add(row);
        SaveEdits();
        Selected = row;
        Message = $"Added {rule.Name}.";
    }

    void Delete(SpamRuleRow r)
    {
        var confirm = new ConfirmDialog($"Delete {r.Name}?", $"The spam filter stops checking for {r.Name}. You can add it again from Add rule.", "Delete rule");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        var at = Rules.IndexOf(r);
        _list.Rows.Remove(r);
        Rules.Remove(r);
        SaveEdits();
        Selected = Rules.Count == 0 ? null : Rules[Math.Min(at, Rules.Count - 1)];
        Message = $"Deleted {r.Name}.";
    }

    void Move(SpamRuleRow r, int by)
    {
        var at = Rules.IndexOf(r);
        var to = at + by;
        if (at < 0 || to < 0 || to >= Rules.Count) return;
        // Past its neighbour here, wherever that one is among the rules of both pages.
        var past = _list.Rows.IndexOf(Rules[to]);
        _list.Rows.Remove(r);
        _list.Rows.Insert(past, r);
        Rules.Move(at, to);
        SaveEdits();
    }

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "spam.add" or "spam.rules" => SpamPresets.Names.Where(n => Shows(SpamPresets.Make(n).Kind))
            .Select(n => MenuEntry.Do(n, () => Add(New(SpamPresets.Make(n))), Glyphs.Add))
            .Append(MenuEntry.Separator)
            .Append(MenuEntry.Sub("Empty rule", null, Enum.GetValues<SpamKind>().Where(Shows)
                .Select(k => MenuEntry.Do(SpamPresets.KindName(k), () => Add(New(new SpamRule { Name = SpamPresets.KindName(k), Kind = k, Threshold = DefaultThreshold(k), Ladder = { new SpamStep() } })))).ToArray()))
            .ToList(),
        _ => null,
    };

    /// <summary>A rule added by hand starts on the closer match. Rules already there keep how they match.</summary>
    static SpamRule New(SpamRule r) { r.CloserMatch = r.IsWordList; return r; }

    static int DefaultThreshold(SpamKind k) => k switch { SpamKind.Caps => 70, SpamKind.PixelArt => 30, SpamKind.Repeat => 3, SpamKind.Emotes => 10, _ => 0 };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        SpamRuleRow r => new[]
        {
            MenuEntry.Do(r.On ? "Turn off" : "Turn on", () => r.On = !r.On),
            MenuEntry.Do("Duplicate", () => { var copy = r.ToRule(); copy.Id = Guid.NewGuid().ToString("n")[..8]; copy.Name += " copy"; Add(copy); }, Glyphs.Copy),
            MenuEntry.Separator,
            MenuEntry.Do("Move up", () => Move(r, -1), "", Rules.IndexOf(r) > 0),
            MenuEntry.Do("Move down", () => Move(r, +1), "", Rules.IndexOf(r) < Rules.Count - 1),
            MenuEntry.Separator,
            MenuEntry.Do("Delete rule...", () => Delete(r), Glyphs.Delete),
        },
        _ => null,
    };
}

/// <summary>
/// Moderation > Word filter: the rules for swear words and slurs, for chat and for what is read aloud.
/// The same list of rules as Spam filter, so a word is only ever typed once.
/// </summary>
public sealed class WordFilterPage(AppSession s, IShellServices ui, SpamRuleList list) : SpamFilterViewModel(s, ui, list)
{
    protected override bool Shows(SpamKind kind) => kind == SpamKind.SwearWords;

    public override string Title => "Word filter";
    public override string SwitchText => "Spam and word filter";
    public override string? Subtitle => "Words you never want read aloud or left in chat. Pick a rule, type the words, and choose chat, voice or both. In chat it needs Twitch signed in as a moderator.";
}
