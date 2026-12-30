using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Presentation;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The window for CodeEditorDialog: AvalonEdit with Python or C# colors, autocomplete, the minimap, the side panel of
/// variables and helpers, and the Problems, Test, Settings and Editor tabs. Glue only: what the
/// buttons do lives in CodeEditorDialog.
/// </summary>
sealed class CodeEditorWindow : Window
{
    readonly CodeEditorDialog _vm;
    readonly TextEditor _editor;
    readonly ProblemLineRenderer _problemLine;
    readonly Minimap _minimap;
    readonly ColumnDefinition _sideColumn = new() { Width = new GridLength(250) };
    FrameworkElement _side = null!;
    CompletionWindow? _completion;

    public CodeEditorWindow(CodeEditorDialog vm)
    {
        _vm = vm;
        Title = vm.Title;
        Width = Math.Min(vm.Width, SystemParameters.WorkArea.Width - 60);
        Height = Math.Min(820, SystemParameters.WorkArea.Height - 60);
        // Sized to the screen it opens on, which may not be the main one.
        SourceInitialized += (_, _) =>
        {
            var area = ScreenArea.Of(Owner ?? this);
            Width = Math.Min(vm.Width, area.Width - 60);
            Height = Math.Min(820, area.Height - 60);
        };
        MinWidth = 760;
        MinHeight = 480;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "ContentBrush");
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(ForegroundProperty, "TextBrush");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/Pages.xaml", UriKind.Absolute) });
        DataContext = vm;

        _editor = new TextEditor
        {
            ShowLineNumbers = true,
            SyntaxHighlighting = CodeColors.Definition(vm.Highlighting, App.IsDark),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(6, 4, 0, 0),
            Text = vm.Code,
        };
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = 4;
        _editor.Options.HighlightCurrentLine = true;
        _editor.Options.EnableHyperlinks = false;
        _editor.Options.EnableEmailHyperlinks = false;
        _editor.SetResourceReference(Control.BackgroundProperty, "InputBrush");
        _editor.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _editor.SetResourceReference(TextEditor.LineNumbersForegroundProperty, "FaintBrush");
        _editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(App.IsDark ? Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x10, 0, 0, 0));
        _editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        _editor.TextArea.SelectionBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x6B, 0x4A));
        _editor.TextArea.SelectionForeground = null;
        _editor.TextArea.SelectionBorder = null;
        ApplyFont();

        _problemLine = new ProblemLineRenderer();
        _editor.TextArea.TextView.BackgroundRenderers.Add(_problemLine);
        _editor.TextChanged += (_, _) => _vm.Code = _editor.Text;
        _editor.TextArea.TextEntered += (_, e) => { if (_vm.Language == "Python") IndentAfterColon(e.Text); OfferCompletion(e.Text); };
        _editor.TextArea.TextEntering += (_, e) =>
        {
            // Typing anything but a word letter closes the list without inserting; Tab and Enter pick.
            if (_completion is not null && e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0]) && e.Text[0] != '_') _completion.Close();
        };
        _editor.TextArea.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control) { ShowCompletion(asked: true); e.Handled = true; }
        };

        _minimap = new Minimap(_editor) { Width = 110 };
        _minimap.SetBinding(VisibilityProperty, new Binding(nameof(CodeEditorDialog.ShowMinimap)) { Converter = new BooleanToVisibilityConverter() });

        // Code area | minimap | side panel
        var codeRow = new Grid();
        codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        codeRow.ColumnDefinitions.Add(_sideColumn);
        var codeBorder = Bordered(_editor, new Thickness(1, 1, 0, 1));
        Grid.SetColumn(codeBorder, 0);
        var mapBorder = Bordered(_minimap, new Thickness(0, 1, 1, 1));
        mapBorder.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        mapBorder.SetBinding(VisibilityProperty, new Binding(nameof(CodeEditorDialog.ShowMinimap)) { Converter = new BooleanToVisibilityConverter() });
        Grid.SetColumn(mapBorder, 1);
        codeBorder.SetBinding(Border.BorderThicknessProperty, new Binding(nameof(CodeEditorDialog.ShowMinimap)) { Converter = new BoolToThickness(new Thickness(1, 1, 0, 1), new Thickness(1)) });
        var side = _side = SidePanel();
        Grid.SetColumn(side, 2);
        ApplySidePanel();
        ApplyScrollBar();
        codeRow.Children.Add(codeBorder);
        codeRow.Children.Add(mapBorder);
        codeRow.Children.Add(side);

        var root = new DockPanel { Margin = new Thickness(16, 12, 16, 14) };
        var buttons = ButtonBar();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var tabs = BottomTabs();
        DockPanel.SetDock(tabs, Dock.Bottom);
        root.Children.Add(tabs);
        var headerText = new TextBlock { Text = "Recipe: " + vm.RecipeName + "    Language: " + vm.Language, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        headerText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var panelToggle = new Button { Command = vm.ToggleSidePanel, Padding = new Thickness(10, 2, 10, 2), MinHeight = 26, FontSize = 12, ToolTip = "Show or hide this recipe's variables and Cuetra's helpers" };
        panelToggle.SetBinding(ContentControl.ContentProperty, new Binding(nameof(CodeEditorDialog.SidePanelButton)));
        panelToggle.SetResourceReference(StyleProperty, "FlatButton");
        DockPanel.SetDock(panelToggle, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(panelToggle);
        header.Children.Add(headerText);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(codeRow);
        Content = root;

        vm.InsertRequested += InsertAtCursor;
        vm.CodeReplaced += ReplaceCode;
        vm.PropertyChanged += OnVmChanged;
        vm.CloseRequested += Close;
        Closed += (_, _) =>
        {
            vm.InsertRequested -= InsertAtCursor;
            vm.CodeReplaced -= ReplaceCode;
            vm.PropertyChanged -= OnVmChanged;
            vm.CloseRequested -= Close;
        };
        InputBindings.Add(new KeyBinding(vm.Save, Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.Test, Key.F5, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(vm.Format, Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this, App.IsDark);
        Loaded += (_, _) => { _editor.Focus(); _editor.TextArea.Caret.Offset = _editor.Document.TextLength; DialogMotion.Enter(root); };
        DialogMotion.ExitOnClose(this, root);
    }

    static Border Bordered(UIElement child, Thickness thickness)
    {
        var b = new Border { Child = child, BorderThickness = thickness };
        b.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return b;
    }

    void ApplyFont()
    {
        _editor.FontFamily = new FontFamily(_vm.EditorFont + ", Consolas, Courier New");
        _editor.FontSize = _vm.EditorFontSize;
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The code is checked on a background thread; the editor is only touched on its own.
        Dispatcher.BeginInvoke(() =>
        {
            switch (e.PropertyName)
            {
                case nameof(CodeEditorDialog.Problem):
                    _problemLine.Line = _vm.Problem?.Line;
                    _minimap.ProblemLine = _vm.Problem?.Line;
                    _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
                    break;
                case nameof(CodeEditorDialog.EditorFont) or nameof(CodeEditorDialog.EditorFontSize):
                    ApplyFont();
                    break;
                case nameof(CodeEditorDialog.ShowMinimap):
                    ApplyScrollBar();
                    break;
                case nameof(CodeEditorDialog.ShowSidePanel):
                    ApplySidePanel();
                    break;
            }
        });
    }

    /// <summary>The overview scrolls the code, so the editor's own scroll bar steps aside while it shows.</summary>
    void ApplyScrollBar() =>
        _editor.VerticalScrollBarVisibility = _vm.ShowMinimap ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;

    void ApplySidePanel()
    {
        _sideColumn.Width = _vm.ShowSidePanel ? new GridLength(250) : new GridLength(0);
        _side.Visibility = _vm.ShowSidePanel ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Format puts the tidied code in as one step, so Ctrl+Z brings the old code back.</summary>
    void ReplaceCode(string text) => Dispatcher.Invoke(() =>
    {
        if (_editor.Text == text) return;
        var line = _editor.TextArea.Caret.Line;
        _editor.Document.Replace(0, _editor.Document.TextLength, text);
        _editor.TextArea.Caret.Line = Math.Min(line, _editor.Document.LineCount);
    });

    void OfferCompletion(string typed)
    {
        if (_completion is not null || typed.Length != 1) return;
        var c = typed[0];
        if (char.IsLetterOrDigit(c) || c is '_' or '.' or '"' or '\'') ShowCompletion(asked: false);
    }

    void ShowCompletion(bool asked)
    {
        var result = _vm.Complete(_editor.Text, _editor.CaretOffset, asked);
        if (result is null) return;
        _completion?.Close();
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = result.Start,
            CloseWhenCaretAtBeginning = true,
            CloseAutomatically = true,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 320,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            BorderThickness = new Thickness(1),
        };
        window.SetResourceReference(BackgroundProperty, "MenuBrush");
        window.SetResourceReference(BorderBrushProperty, "LineBrush");
        window.CompletionList.ListBox.SetResourceReference(Control.BackgroundProperty, "MenuBrush");
        window.CompletionList.ListBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        window.CompletionList.ListBox.BorderThickness = new Thickness(0);
        foreach (var item in result.Items) window.CompletionList.CompletionData.Add(new CompletionData(item));
        // Filter by what is already typed of the word.
        var typedSoFar = _editor.Document.GetText(result.Start, _editor.CaretOffset - result.Start);
        if (typedSoFar.Length > 0) window.CompletionList.SelectItem(typedSoFar);
        else window.CompletionList.SelectedItem = window.CompletionList.CompletionData.FirstOrDefault();
        window.Closed += (_, _) => { if (_completion == window) _completion = null; };
        _completion = window;
        window.Show();
    }

    void InsertAtCursor(string text)
    {
        var caret = _editor.TextArea.Caret.Offset;
        _editor.Document.Insert(caret, text);
        _editor.Focus();
    }

    /// <summary>After a line that ends in ':' (if, for, def, try), the next line starts one level in.</summary>
    void IndentAfterColon(string typed)
    {
        if (typed != "\n" && typed != "\r\n") return;
        var line = _editor.Document.GetLineByOffset(_editor.CaretOffset);
        if (line.PreviousLine is not { } prev) return;
        var text = _editor.Document.GetText(prev).TrimEnd();
        var hash = text.IndexOf('#');
        if (hash >= 0 && !text[..hash].Contains('"') && !text[..hash].Contains('\'')) text = text[..hash].TrimEnd();
        if (text.EndsWith(':')) _editor.Document.Insert(_editor.CaretOffset, "    ");
    }

    void GoToLine(int line)
    {
        if (line < 1 || line > _editor.Document.LineCount) return;
        _editor.ScrollToLine(line);
        _editor.TextArea.Caret.Line = line;
        _editor.TextArea.Caret.Column = 1;
        _editor.Focus();
    }

    // ---- Side panel: variables and helpers to insert ----

    FrameworkElement SidePanel()
    {
        var stack = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        stack.Children.Add(Heading("This recipe's variables"));
        foreach (var s in _vm.Variables) stack.Children.Add(SnippetButton(s));
        stack.Children.Add(Heading("Cuetra"));
        foreach (var s in _vm.Helpers) stack.Children.Add(SnippetButton(s));
        var note = new TextBlock { Text = "Click one to put it in your code at the cursor.", TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "FaintBrush");
        stack.Children.Add(note);
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    static TextBlock Heading(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 6, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return t;
    }

    Button SnippetButton(CodeSnippet s)
    {
        var label = new TextBlock { Text = s.Label, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        var b = new Button
        {
            Content = label, Command = _vm.Insert, CommandParameter = s, ToolTip = s.Hint,
            HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 0, 4), MinHeight = 0, MaxWidth = 236,
        };
        b.SetResourceReference(StyleProperty, "FlatButton");
        b.SetResourceReference(Control.BackgroundProperty, "ChipBrush");
        return b;
    }

    // ---- Bottom: Log, References, Settings, Editor Settings (laid out like Streamer.bot's) ----

    FrameworkElement BottomTabs()
    {
        var panel = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Height = 190 };
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        strip.Children.Add(TabButton("Log", nameof(CodeEditorDialog.LogTab)));
        strip.Children.Add(TabButton("References", null));
        strip.Children.Add(TabButton("Settings", null));
        strip.Children.Add(TabButton("Editor Settings", null));
        DockPanel.SetDock(strip, Dock.Top);
        panel.Children.Add(strip);

        var body = new Grid();
        body.Children.Add(TabBody("Log", LogBody()));
        body.Children.Add(TabBody("References", ReferencesBody()));
        body.Children.Add(TabBody("Settings", SettingsBody()));
        body.Children.Add(TabBody("Editor Settings", EditorBody()));
        var border = new Border { Child = body, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 10, 12, 10) };
        border.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        border.SetResourceReference(Border.BackgroundProperty, "RowBrush");
        panel.Children.Add(border);
        return panel;
    }

    ToggleButton TabButton(string tab, string? headerPath)
    {
        var b = new RadioButton { GroupName = "codeTabs", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand };
        b.Template = TabTemplate();
        if (headerPath is null) b.Content = tab;
        else b.SetBinding(ContentControl.ContentProperty, new Binding(headerPath));
        b.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(CodeEditorDialog.Tab)) { Converter = new EqualsConverter(tab), Mode = BindingMode.OneWay });
        b.Click += (_, _) => _vm.Tab = tab;
        return b;
    }

    static ControlTemplate TabTemplate()
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var border = new FrameworkElementFactory(typeof(Border), "line");
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2));
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var text = new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(text);
        t.VisualTree = border;
        var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        on.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "line"));
        on.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        t.Triggers.Add(on);
        var off = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = false };
        off.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("MutedBrush")));
        t.Triggers.Add(off);
        return t;
    }

    static FrameworkElement TabBody(string tab, FrameworkElement content)
    {
        content.SetBinding(VisibilityProperty, new Binding(nameof(CodeEditorDialog.Tab)) { Converter = new EqualsConverter(tab, visibility: true) });
        return content;
    }

    TextBlock Muted(string? text = null, double size = 12.5)
    {
        var t = new TextBlock { Text = text ?? "", FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return t;
    }

    /// <summary>One place for what Check and Test found, like Streamer.bot's Compiling Log.</summary>
    FrameworkElement LogBody()
    {
        var stack = new StackPanel();
        var problem = new Button { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), Cursor = Cursors.Hand, ToolTip = "Go to this line", Margin = new Thickness(0, 0, 0, 4) };
        problem.SetResourceReference(StyleProperty, "LinkButton");
        var problemText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        problemText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        problemText.SetBinding(TextBlock.TextProperty, new Binding("Problem.Text"));
        problem.Content = problemText;
        problem.SetBinding(VisibilityProperty, new Binding(nameof(CodeEditorDialog.Problem)) { Converter = new NullToCollapsedConverter() });
        problem.Click += (_, _) => { if (_vm.Problem?.Line is { } n) GoToLine(n); };
        stack.Children.Add(problem);

        var summary = Muted();
        summary.SetBinding(TextBlock.TextProperty, new Binding(nameof(CodeEditorDialog.TestSummary)));
        stack.Children.Add(summary);
        var state = Muted(size: 12);
        state.SetBinding(TextBlock.TextProperty, new Binding(nameof(CodeEditorDialog.CheckState)));
        stack.Children.Add(state);

        var lines = new ItemsControl { Margin = new Thickness(0, 6, 0, 0) };
        lines.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(CodeEditorDialog.Output)));
        var line = new FrameworkElementFactory(typeof(TextBlock));
        line.SetBinding(TextBlock.TextProperty, new Binding());
        line.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        line.SetValue(TextBlock.FontSizeProperty, 12.5);
        line.SetValue(TextBlock.MarginProperty, new Thickness(0, 1, 0, 1));
        line.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        lines.ItemTemplate = new DataTemplate { VisualTree = line };
        stack.Children.Add(lines);
        if (string.IsNullOrEmpty(_vm.TestSummary))
            stack.Children.Add(Muted("Check (or just typing) finds mistakes without running anything. Test (F5) runs the code with sample values, and every Cuetra step it calls is simulated.", 12));
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    FrameworkElement ReferencesBody()
    {
        var stack = new StackPanel();
        foreach (var r in _vm.References)
        {
            var t = new TextBlock { Text = r, FontSize = 12.5, Margin = new Thickness(0, 1, 0, 1), TextWrapping = TextWrapping.Wrap };
            if (r.StartsWith("using ", StringComparison.Ordinal) || r.Contains(".exe", StringComparison.OrdinalIgnoreCase)) t.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            stack.Children.Add(t);
        }
        var note = Muted(_vm.ReferencesNote, 12);
        note.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(note);
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    FrameworkElement SettingsBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < 5; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Row(int row, string label, UIElement field)
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8) };
            Grid.SetRow(l, row);
            grid.Children.Add(l);
            if (field is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
        }

        var name = new TextBox { ToolTip = "Shown in the step list instead of the code" };
        name.SetBinding(TextBox.TextProperty, new Binding(nameof(CodeEditorDialog.Name)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        Row(0, "Name", name);
        var description = new TextBox();
        description.SetBinding(TextBox.TextProperty, new Binding(nameof(CodeEditorDialog.Description)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        Row(1, "Description", description);

        var flags = new StackPanel { Orientation = Orientation.Horizontal };
        var enabled = new CheckBox { Content = "Step is on", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
        enabled.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(CodeEditorDialog.Enabled)));
        flags.Children.Add(enabled);
        flags.Children.Add(new TextBlock { Text = "Stop after", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var timeout = new TextBox { Width = 70 };
        timeout.SetBinding(TextBox.TextProperty, new Binding(nameof(CodeEditorDialog.Timeout)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        flags.Children.Add(timeout);
        flags.Children.Add(new TextBlock { Text = "seconds (up to 600)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        Row(2, "", flags);
        if (_vm.HasReferenceBox)
        {
            var refs = new TextBox
            {
                AcceptsReturn = true, Height = 54, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                ToolTip = "Your own DLLs, one full path per line, like C:\\Scripts\\MyTools.dll. Newtonsoft.Json is always there.",
            };
            refs.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
            refs.SetBinding(TextBox.TextProperty, new Binding(nameof(CodeEditorDialog.ReferenceText)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Delay = 400 });
            Row(3, "DLLs", refs);
        }
        Row(4, "", Muted("Code is run as written: %variables% are not filled in. Read them from args, like args[\"user\"].", 12));
        return new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    FrameworkElement EditorBody()
    {
        var stack = new StackPanel();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        row.Children.Add(new TextBlock { Text = "Font Family", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var font = new ComboBox { Width = 200, ItemsSource = _vm.FontChoices };
        font.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(CodeEditorDialog.EditorFont)));
        row.Children.Add(font);
        row.Children.Add(new TextBlock { Text = "Font Size", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 8, 0) });
        var size = new ComboBox { Width = 80, ItemsSource = _vm.SizeChoices };
        size.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(CodeEditorDialog.EditorFontSize)));
        row.Children.Add(size);
        stack.Children.Add(row);
        var map = new CheckBox { Content = "Show the code overview on the right (click or drag it to move through long code)" };
        map.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(CodeEditorDialog.ShowMinimap)));
        stack.Children.Add(map);
        var side = new CheckBox { Content = "Show this recipe's variables and Cuetra's helpers on the right", Margin = new Thickness(0, 8, 0, 0) };
        side.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(CodeEditorDialog.ShowSidePanel)));
        stack.Children.Add(side);
        var keys = Muted("Ctrl+S saves, F5 tests, Ctrl+Space suggests, Ctrl+Shift+F formats, Ctrl+F finds, Ctrl+Z undoes. Tab indents with 4 spaces.", 12);
        keys.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(keys);
        return stack;
    }

    FrameworkElement ButtonBar()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new Button { Content = "Format Document", Command = _vm.Format, MinWidth = 80, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Tidy the indentation and spacing without changing what the code does. Ctrl+Z undoes it. (Ctrl+Shift+F)" });
        left.Children.Add(new Button { Content = "Check", Command = _vm.Check, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Look for mistakes without running the code" });
        left.Children.Add(new Button { Content = "Test", Command = _vm.Test, MinWidth = 80, ToolTip = "Run the code with sample values. Steps it calls are simulated. (F5)" });
        left.Children.Add(new Button { Content = "Edit in VS Code", Command = _vm.OpenFile, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "Saves, then opens this step's file from UserData/Scripts. When you save it there, the recipe gets the new code." });
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var status = Muted(size: 12);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(0, 0, 12, 0);
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(CodeEditorDialog.Status)));
        right.Children.Add(status);
        right.Children.Add(new Button { Content = "Save", Command = _vm.Save, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Save the code to the recipe and keep editing (Ctrl+S)" });
        var ok = new Button { Content = "Ok", Command = _vm.Ok, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Save and close" };
        ok.SetResourceReference(StyleProperty, "PrimaryButton");
        right.Children.Add(ok);
        right.Children.Add(new Button { Content = "Cancel", Command = _vm.Cancel, IsCancel = true, MinWidth = 90 });
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0), FontSize = 13 };
        error.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        error.SetBinding(TextBlock.TextProperty, new Binding(nameof(DialogViewModel.Error)));
        bar.Children.Add(error);
        return bar;
    }
}

/// <summary>Tints the line with a mistake on it.</summary>
sealed class ProblemLineRenderer : IBackgroundRenderer
{
    static readonly Brush Fill = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xF2, 0x69, 0x5C)));
    static readonly Pen Edge = new(Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0x69, 0x5C))), 2);

    public int? Line { get; set; }
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Line is not { } n || n < 1 || n > textView.Document.LineCount) return;
        var line = textView.Document.GetLineByNumber(n);
        foreach (var rect in BackgroundGeometryBuilder.GetRectsFromVisualSegment(textView, textView.GetOrConstructVisualLine(line), 0, 1000))
        {
            var r = new Rect(0, rect.Top, textView.ActualWidth, rect.Height);
            drawingContext.DrawRectangle(Fill, null, r);
            drawingContext.DrawLine(Edge, r.TopLeft, r.BottomLeft);
        }
    }

    static Brush Frozen(SolidColorBrush b) { b.Freeze(); return b; }
}

/// <summary>Python and C# colors that read well on Cuetra's dark and light themes.</summary>
static class CodeColors
{
    public static IHighlightingDefinition? Definition(string language, bool dark)
    {
        var def = HighlightingManager.Instance.GetDefinition(language);
        if (def is null) return null;
        foreach (var c in def.NamedHighlightingColors)
        {
            var color = c.Name switch
            {
                "Comment" or "Preprocessor" => dark ? "#7A8A6E" : "#6A7A5E",
                "String" or "Char" => dark ? "#5FD3A6" : "#1D7F5C",
                "NumberLiteral" or "Digits" => dark ? "#E8B26A" : "#A0620F",
                "MethodCall" or "FunctionCall" => dark ? "#F0C46C" : "#8A5A00",
                "ValueTypeKeywords" or "ReferenceTypeKeywords" or "TypeKeywords" => dark ? "#6CC4F0" : "#0E6E9E",
                "NullOrValueKeywords" or "TrueFalse" or "BuiltInStatements" or "NullStatement" or "BooleanLiteral" or "ThisOrBaseReference" => dark ? "#FF9C7A" : "#C2471F",
                "Punctuation" => null,
                _ when c.Name.Contains("Keyword") || c.Name.EndsWith("Statement") || c.Name.EndsWith("Statements") || c.Name is "Modifiers" or "Visibility" or "ParameterModifiers" or "GetSetAddRemove" or "ClassStatement" or "FunctionDefinition"
                    => dark ? "#A99BFF" : "#5B46D6",
                _ => null,
            };
            if (color is null) continue;
            c.Foreground = new SimpleHighlightingBrush((Color)ColorConverter.ConvertFromString(color));
            c.FontWeight = null;
        }
        return def;
    }
}

/// <summary>One autocomplete row: the word, and in grey what it is.</summary>
sealed class CompletionData(CompletionItem item) : ICompletionData
{
    public ImageSource? Image => null;
    public string Text => item.Text;
    public double Priority => 0;
    public object Description => item.Detail;

    public object Content
    {
        get
        {
            var panel = new DockPanel();
            var detail = new TextBlock { Text = item.Detail, FontSize = 11.5, Margin = new Thickness(12, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "FaintBrush");
            DockPanel.SetDock(detail, Dock.Right);
            panel.Children.Add(detail);
            panel.Children.Add(new TextBlock { Text = item.Text });
            return panel;
        }
    }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        textArea.Document.Replace(completionSegment, item.InsertText);
}

sealed class EqualsConverter(string value, bool visibility = false) : IValueConverter
{
    public object Convert(object? v, Type t, object? p, System.Globalization.CultureInfo c)
    {
        var same = string.Equals(v as string, value, StringComparison.Ordinal);
        return visibility ? (same ? Visibility.Visible : Visibility.Collapsed) : same;
    }

    public object ConvertBack(object v, Type t, object? p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}

sealed class BoolToThickness(Thickness whenTrue, Thickness whenFalse) : IValueConverter
{
    public object Convert(object? v, Type t, object? p, System.Globalization.CultureInfo c) => v is true ? whenTrue : whenFalse;
    public object ConvertBack(object v, Type t, object? p, System.Globalization.CultureInfo c) => Binding.DoNothing;
}
