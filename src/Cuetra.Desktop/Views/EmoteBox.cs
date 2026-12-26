using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cuetra.Core.Chat;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The chat message box: you type plain text and each emote shows as its picture right in the box,
/// as it will in chat. Text is the plain draft (a picture counts as its emote's name), so sending,
/// history, :name and copy all work on words. The word you are still typing stays text until you
/// move past it, so typing "Kappa" into "KappaPride" never turns into a picture halfway.
/// </summary>
public sealed class EmoteBox : RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(EmoteBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((EmoteBox)d).Later()));

    /// <summary>The draft as words and emotes, from the view model (ChatLook.Parts).</summary>
    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(
        nameof(Parts), typeof(IReadOnlyList<ChatPart>), typeof(EmoteBox), new PropertyMetadata(null, (d, _) => ((EmoteBox)d).Later()));

    /// <summary>Where the cursor goes after the view model rewrites the text, in characters of Text. -1 does nothing.</summary>
    public static readonly DependencyProperty CaretAtProperty = DependencyProperty.Register(
        nameof(CaretAt), typeof(int), typeof(EmoteBox), new PropertyMetadata(-1, OnCaretAt));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public IReadOnlyList<ChatPart>? Parts { get => (IReadOnlyList<ChatPart>?)GetValue(PartsProperty); set => SetValue(PartsProperty, value); }
    public int CaretAt { get => (int)GetValue(CaretAtProperty); set => SetValue(CaretAtProperty, value); }

    /// <summary>Emote picture height, a bit taller than the text like in chat.</summary>
    public double EmoteHeight { get; set; } = 22;

    readonly Paragraph _line = new() { Margin = new Thickness(0) };
    bool _writing, _queued;

    public EmoteBox()
    {
        AcceptsReturn = false;
        AcceptsTab = false;
        IsDocumentEnabled = false;
        Document = new FlowDocument(_line) { PagePadding = new Thickness(0) };
        TextChanged += (_, _) => Typed();
        SelectionChanged += (_, _) => { if (!_writing && Selection.IsEmpty) Later(); };   // moving off a word draws it
        LostKeyboardFocus += (_, _) => Later();
        DataObject.AddPastingHandler(this, PastePlain);
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) => { CopySelection(); e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Cut, (_, e) => { CopySelection(); if (!IsReadOnly) Selection.Text = ""; e.Handled = true; }));
    }

    // ---- From the box to Text ----

    void Typed()
    {
        if (_writing) return;
        var text = Read();
        if (text != Text) Text = text;   // the view model works out Parts, which comes back to Later
        else Later();
    }

    /// <summary>The draft as plain text: words as typed, pictures as their emote names.</summary>
    string Read()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var block in Document.Blocks)
        {
            if (block is not Paragraph p) continue;
            if (sb.Length > 0) sb.Append(' ');   // a pasted line break becomes a space: chat is one line
            foreach (var inline in p.Inlines) sb.Append(TextOf(inline));
        }
        return sb.ToString();
    }

    static string TextOf(Inline inline) => inline switch
    {
        Run r => r.Text,
        InlineUIContainer { Tag: string code } => code,
        LineBreak => " ",
        Span s => string.Concat(s.Inlines.Select(TextOf)),
        _ => "",
    };

    // ---- From Text and Parts to the box ----

    void Later()
    {
        if (_queued) return;
        _queued = true;
        // After the current key press is done: changing the document inside TextChanged confuses undo and the caret.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, Draw);
    }

    /// <summary>What the box should hold: text runs and emote pictures. Null entries are words.</summary>
    List<(string Text, string? Url)> Wanted(int caret)
    {
        var text = Text ?? "";
        var parts = Parts;
        var list = new List<(string, string?)>();
        // Parts must spell the same text; while they catch up, show plain text.
        if (parts is null || string.Concat(parts.Select(p => p.Text)) != text)
        {
            if (text.Length > 0) list.Add((text, null));
            return list;
        }
        var at = 0;
        foreach (var p in parts)
        {
            var end = at + p.Text.Length;
            // The word you are typing (cursor right after it, nothing after) stays text for now.
            var typing = IsKeyboardFocused && caret == end && end == text.Length;
            if (p.IsEmote && !typing) list.Add((p.Text, p.ImageUrl));
            else if (list.Count > 0 && list[^1].Item2 is null) list[^1] = (list[^1].Item1 + p.Text, null);
            else list.Add((p.Text, null));
            at = end;
        }
        return list;
    }

    List<(string Text, string? Url)> Current()
    {
        var list = new List<(string, string?)>();
        if (Document.Blocks.Count != 1 || Document.Blocks.FirstBlock != _line) { list.Add(("\0", null)); return list; }   // something pasted a new paragraph in
        foreach (var inline in _line.Inlines)
        {
            if (inline is InlineUIContainer { Tag: string code, Child: FrameworkElement { Tag: string url } }) list.Add((code, url));
            else if (inline is Run r)
            {
                if (r.Text.Length == 0) continue;
                if (list.Count > 0 && list[^1].Item2 is null) list[^1] = (list[^1].Item1 + r.Text, null);
                else list.Add((r.Text, null));
            }
            else list.Add(("\0", null));
        }
        return list;
    }

    void Draw()
    {
        _queued = false;
        var caret = Offset(CaretPosition);
        var wanted = Wanted(caret);
        if (wanted.SequenceEqual(Current())) return;
        _writing = true;
        try
        {
            BeginChange();
            Document.Blocks.Clear();
            _line.Inlines.Clear();
            Document.Blocks.Add(_line);
            foreach (var (text, url) in wanted)
                _line.Inlines.Add(url is null ? new Run(text) : Picture(text, url));
            CaretPosition = PointerAt(Math.Min(caret, (Text ?? "").Length));
            EndChange();
        }
        finally { _writing = false; }
    }

    InlineUIContainer Picture(string code, string url)
    {
        var image = new Image { Height = EmoteHeight, Stretch = Stretch.Uniform, Margin = new Thickness(1, 0, 1, 0), Tag = url, ToolTip = code };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AnimatedImage.SetUrl(image, url);
        return new InlineUIContainer(image) { Tag = code, BaselineAlignment = BaselineAlignment.Center };
    }

    // ---- Cursor: positions in the box to characters of Text and back ----

    int Offset(TextPointer p)
    {
        var n = 0;
        foreach (var inline in _line.Inlines)
        {
            if (p.CompareTo(inline.ElementStart) <= 0) return n;
            var len = TextOf(inline).Length;
            if (inline is Run r && p.CompareTo(r.ContentEnd) <= 0) return n + Math.Clamp(r.ContentStart.GetOffsetToPosition(p), 0, len);
            n += len;
        }
        return n;
    }

    TextPointer PointerAt(int offset)
    {
        foreach (var inline in _line.Inlines)
        {
            var len = TextOf(inline).Length;
            if (inline is Run r && offset <= len) return r.ContentStart.GetPositionAtOffset(offset) ?? r.ContentEnd;
            if (inline is not Run && offset <= 0) return inline.ElementStart;
            if (inline is not Run && offset < len) return inline.ElementEnd;   // inside a picture: after it
            offset -= len;
        }
        return _line.ContentEnd;
    }

    static void OnCaretAt(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not EmoteBox box || e.NewValue is not int at || at < 0) return;
        box.Focus();
        // The text the view model just set is drawn first, then the cursor goes where it said.
        box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            box.Draw();
            box.CaretPosition = box.PointerAt(Math.Min(at, (box.Text ?? "").Length));
        });
    }

    // ---- Clipboard: always plain text ----

    void PastePlain(object sender, DataObjectPastingEventArgs e)
    {
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? e.DataObject.GetData(DataFormats.Text) as string;
        if (text is null) { e.CancelCommand(); return; }
        e.DataObject = new DataObject(DataFormats.UnicodeText, text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' '));
    }

    void CopySelection()
    {
        if (Selection.IsEmpty) return;
        var from = Offset(Selection.Start);
        var to = Offset(Selection.End);
        var text = Read();
        if (to > from && to <= text.Length) Clipboard.SetText(text[from..to]);
    }
}
