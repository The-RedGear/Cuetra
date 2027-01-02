using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Cuetra.exe --ui-audit folder: opens every page in the dark and light themes, at the normal and
/// the smallest window size, with its right-click menu, and checks every piece of text on screen:
/// contrast against what is really behind it (WCAG: 4.5 for text, 3 for large text and icons),
/// text drawn over other text, and text cut off without an ellipsis. It also holds every screen to
/// <see cref="DesignRules"/>: text on the type scale, click targets at least 20 px, a focus ring and
/// a name on every control, and one accent button per screen. Writes report.txt and a
/// screenshot per page, then quits. For whoever works on the UI: run it before calling a screen done.
/// </summary>
static class UiAudit
{
    sealed record Finding(string Kind, string Where, string Detail);

    /// <summary><paramref name="only"/>: check just the pages whose title contains it, for a one-page change.</summary>
    public static async Task RunAsync(MainWindow window, ShellViewModel shell, string folder, string? only = null)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var kinds = new SortedDictionary<string, int>();
        var (nodes, problem) = shell.AuditPages(only);
        // Runs unattended: a filter that matches nothing goes in the report and quits, never a dialog.
        if (problem is not null)
        {
            File.WriteAllText(Path.Combine(folder, "report.txt"), problem + Environment.NewLine);
            Application.Current.Shutdown(2);
            return;
        }
        shell.ActivityOpen = true;
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;   // the way Settings switches it: theme and accent colors together
            foreach (var (w, h) in new[] { (1440.0, 900.0), (window.MinWidth, window.MinHeight) })
            {
                window.WindowState = WindowState.Normal;
                (window.Width, window.Height) = (w, h);
                // The Activity bar closed: it shows the newest line on its own.
                shell.ActivityOpen = false;
                shell.Go(nodes[0]);
                await Settle();
                foreach (var f in Check(window, "closed").Distinct())
                {
                    report.AppendLine($"[{f.Kind}] {(dark ? "dark" : "light")} {w}x{h} Activity closed: {f.Where}\n    {f.Detail}");
                    total++;
                    kinds[f.Kind] = kinds.GetValueOrDefault(f.Kind) + 1;
                }
                if (w > 1000) Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} Activity closed.png"));
                shell.ActivityOpen = true;

                // The folded menu: a place's popup opens its pages on click, and the gap beside it keeps it open.
                if (w > 1000 && shell.ShownNav.FirstOrDefault(n => n.Unfolds) is { } placeNode)
                {
                    var menuWasOpen = shell.MenuOpen;
                    shell.MenuOpen = false;
                    await Settle();
                    var fly = Walk(window).OfType<Popup>().FirstOrDefault(p => p.Name == "Fly" && p.DataContext == placeNode);
                    if (fly is null) { report.AppendLine($"[FOLDED MENU] {(dark ? "dark" : "light")}: no popup for {placeNode.Title}"); total++; }
                    else
                    {
                        fly.IsOpen = true;
                        await Settle();
                        var target = placeNode.Tabs[1];
                        var row = fly.Child is null ? null : Walk(fly.Child).OfType<Button>().FirstOrDefault(b => b.DataContext == target);
                        var edge = fly.Child is FrameworkElement edgeHost ? VisualTreeHelper.HitTest(edgeHost, new Point(2, 20)) : null;
                        Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} Folded menu.png"));
                        if (fly.Child is FrameworkElement shown) SaveElement(shown, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{(dark ? "dark" : "light")} Folded menu popup.png"));
                        if (row?.Command is null) { report.AppendLine($"[FOLDED MENU] {(dark ? "dark" : "light")}: {target.Title} in the popup does nothing"); total++; }
                        else
                        {
                            row.Command.Execute(row.CommandParameter);   // what a click on the row runs
                            await Settle();
                            if (!target.IsSelected) { report.AppendLine($"[FOLDED MENU] {(dark ? "dark" : "light")}: clicking {target.Title} did not open it"); total++; }
                            else report.AppendLine($"[INFO] {(dark ? "dark" : "light")} folded menu: clicking {target.Title} in the {placeNode.Title} popup opened it");
                        }
                        if (edge is null) { report.AppendLine($"[FOLDED MENU] {(dark ? "dark" : "light")}: the gap beside the popup lets the mouse fall through, so it closes"); total++; }
                        fly.ClearValue(Popup.IsOpenProperty);
                    }
                    shell.MenuOpen = menuWasOpen;
                    shell.Go(nodes[0]);
                    await Settle();
                }

                foreach (var node in nodes)
                {
                    shell.Go(node);
                    await Settle();
                    var page = $"{(dark ? "dark" : "light")} {w}x{h} {node.Title}";
                    var found = Check(window, page);
                    found.AddRange(ClickText(window, page));
                    // The smallest window with the Activity bar closed gives the page a different height: check that too.
                    if (w < 1000)
                    {
                        shell.ActivityOpen = false;
                        await Settle();
                        found.AddRange(Check(window, page + " (Activity closed)"));
                        shell.ActivityOpen = true;
                        await Settle();
                    }
                    if (w > 1000) Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} {Safe(node.Title)}.png"));

                    // A page taller than the window: page down one screen at a time, so nothing below the fold is skipped.
                    var scrollers = Walk(window).OfType<ScrollViewer>()
                        .Where(v => v.IsVisible && v.ScrollableHeight > 0 && v.ActualHeight > 300 && v.TemplatedParent is not (ListBox or DataGrid or TextBox or ComboBox)).ToList();
                    for (var screen = 2; scrollers.Count > 0 && screen <= 12; screen++)
                    {
                        var moved = false;
                        foreach (var v in scrollers.Where(v => v.VerticalOffset < v.ScrollableHeight - 1))
                        {
                            v.ScrollToVerticalOffset(Math.Min(v.ScrollableHeight, v.VerticalOffset + v.ViewportHeight * 0.85));
                            moved = true;
                        }
                        if (!moved) break;
                        await Settle();
                        found.AddRange(Check(window, page + $" (screen {screen})"));
                        if (w > 1000) Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} {Safe(node.Title)} {screen}.png"));
                    }
                    if (scrollers.Count > 0)
                    {
                        foreach (var v in scrollers) v.ScrollToHome();
                        await Settle();
                    }

                    // Views the page opens inside itself, like a viewer's profile on the Leaderboard.
                    if (node.Page is IAuditViews views)
                    {
                        foreach (var (name, show) in views.AuditViews())
                        {
                            show();
                            await Settle();
                            found.AddRange(Check(window, page + $" ({name})"));
                            if (w > 1000) Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} {Safe(node.Title)} {Safe(name)}.png"));
                        }
                        views.EndAudit();
                        await Settle();
                    }

                    // The page's right-click menu, as it opens on empty space.
                    if (w > 1000 && node.Page is IPageMenu pm && pm.PageMenu() is { Count: > 0 } entries)
                    {
                        var menu = new ContextMenu { PlacementTarget = window, Placement = PlacementMode.Relative, HorizontalOffset = 300, VerticalOffset = 200 };
                        RowMenu.FillMenu(menu, entries);
                        menu.IsOpen = true;
                        await Settle();
                        found.AddRange(Check(menu, page + " (right-click menu)"));
                        menu.IsOpen = false;
                    }
                    foreach (var f in found.Distinct())
                    {
                        report.AppendLine($"[{f.Kind}] {page}: {f.Where}\n    {f.Detail}");
                        total++;
                        kinds[f.Kind] = kinds.GetValueOrDefault(f.Kind) + 1;
                    }
                }
            }
        }
        report.Insert(0, $"Cuetra UI audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {nodes.Count()} pages, dark and light, 1440x900 and the smallest window. {total} findings.\n"
            + (kinds.Count > 0 ? "By kind: " + string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")) + "\n" : "") + "\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// A click on text inside a TextBlock (a Run) lands on something that is not a Visual. Walks up from
    /// every Run the way right-click, double-click and drag do, so a walk that would throw is found here.
    /// </summary>
    static IEnumerable<Finding> ClickText(Window window, string page)
    {
        var found = new List<Finding>();
        foreach (var tb in Walk(window).OfType<TextBlock>().Where(t => t.IsVisible))
            foreach (var run in tb.Inlines.OfType<System.Windows.Documents.Run>())
            {
                try { RowMenu.Probe(run, window); }
                catch (Exception ex) { found.Add(new Finding("CLICK", $"text \"{tb.Text}\"", "Clicking this text would fail: " + ex.Message)); break; }
            }
        return found.Distinct();
    }

    /// <summary>
    /// Opens Edit recipe and each tab's Settings for every recipe with tabs, in both themes, saves a
    /// picture of each and checks it like a page. Nothing is saved: every dialog is closed with Cancel.
    /// </summary>
    public static async Task DialogsAsync(ShellViewModel shell, AppSession session, IShellServices ui, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var recipes = session.Host.Runtime.Recipes.Where(RecipeStates.HasStates).OrderBy(r => r.Name).ToList();
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            // Closing with unsaved edits: Save and quit, Quit without saving on the left, Cancel.
            {
                const string name = "Save before you quit";
                var ask = new DialogWindow(new UnsavedChangesDialog(new[] { "Twitch", "Spam Filter" })) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                ask.Show();
                await Settle();
                foreach (var f in Check(ask, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(ask, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                ask.Close();
            }
            // The rules of each of your viewer groups, with their preview.
            foreach (var group in session.Host.Groups.Custom)
            {
                var name = $"Rules for {group.Name}";
                var rules = new DialogWindow(new GroupRulesDialog(session.Host, group.Name)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                rules.Show();
                await Settle();
                foreach (var f in Check(rules, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(rules, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                rules.Close();
            }
            // A role group's settings and one of yours: a role group keeps its name.
            foreach (var group in new[] { "Moderators" }.Concat(session.Host.Groups.Custom.Take(1).Select(g => g.Name)))
            {
                var name = $"Group settings for {group}";
                var settings = new DialogWindow(new GroupSettingsDialog(session, ui, group)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                settings.Show();
                await Settle();
                foreach (var f in Check(settings, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(settings, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                settings.Close();
            }
            // A long step, the way the owner saw it: its description and hints wait behind ? icons.
            {
                const string name = "Edit step Speak text";
                var speak = new Step { Kind = "tts.speak" };
                speak.Args["text"] = "%rawinput%";
                var none = Array.Empty<string>();
                var speakDialog = new StepEditorDialog(Catalog.Step("tts.speak"), speak, new EditorChoices(none, none, none), session.Host.Steps, isNew: true, ui)
                    { Variables = new VariablesPanel(session.Host, session.Host.Runtime.Find("hello"), ui) };
                var step = new DialogWindow(speakDialog) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                step.Show();
                await Settle();
                foreach (var f in Check(step, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(step, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                var helps = Walk(step).OfType<ToggleButton>().Where(b => b.Tag is string { Length: > 0 }).ToList();
                report.AppendLine($"{theme} {name}: {helps.Count} ? buttons.");
                // The title's ? and the first field's ?, opened, each saved as its own picture.
                foreach (var (b, i) in helps.Take(2).Select((b, i) => (b, i)))
                {
                    b.IsChecked = true;
                    await Settle();
                    if (b.Template.FindName("Pop", b) is Popup { Child: FrameworkElement card })
                        SaveElement(card, Path.Combine(folder, $"{theme} {Safe(name)} help {i + 1}.png"));
                    b.IsChecked = false;
                }
                // The Variables panel slid out, searched the way a streamer would.
                speakDialog.Variables!.IsOpen = true;
                await Settle();
                foreach (var f in Check(step, name + " variables").Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name} variables: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(step, Path.Combine(folder, $"{theme} {Safe(name)} variables.png"));
                speakDialog.Variables.Search = "user";
                await Settle();
                SaveWhole(step, Path.Combine(folder, $"{theme} {Safe(name)} variables search.png"));
                step.Close();

                // The step search, one line a step.
                var recipesPage = shell.Recipes;
                recipesPage.Selected = recipesPage.Items.FirstOrDefault();
                recipesPage.StepSearch = "voice";
                var page = new Window { Width = 1280, Height = 820, Content = new ContentControl { Content = recipesPage }, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                page.SetResourceReference(Window.BackgroundProperty, "ContentBrush");
                page.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/Pages.xaml", UriKind.Absolute) });
                page.Show();
                await Settle();
                Save(page, Path.Combine(folder, $"{theme} Step search voice.png"));
                page.Close();
                recipesPage.StepSearch = "";
            }
            // The goal editor for each type, and for every goal there is.
            foreach (var (name, goal, type) in Enum.GetValues<Core.Goals.GoalType>().Select(t => ($"New goal {t}", (Core.Goals.GoalDefinition?)null, t))
                         .Concat(session.Host.Goals.All().Select(g => ($"{g.Name} Edit goal", (Core.Goals.GoalDefinition?)g.Definition, g.Definition.Type))))
            {
                var editor = new DialogWindow(new GoalEditorDialog(session.Host, goal, type, ui)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                editor.Show();
                await Settle();
                foreach (var f in Check(editor, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(editor, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                editor.Close();
            }
            foreach (var g in session.Host.Goals.All().Where(g => g.Definition.Type != Core.Goals.GoalType.Counter))
            {
                var name = $"{g.Name} Values";
                var values = new DialogWindow(new GoalValuesDialog(session.Host.Goals, g.Definition, counting: true)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                values.Show();
                await Settle();
                foreach (var f in Check(values, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(values, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                values.Close();
            }
            // Every reward's editor, and a new one, alongside the recipes with tabs.
            var units = recipes.Select(r => (Recipe: (Recipe?)r, Reward: (Core.Rewards.Reward?)null))
                .Concat(session.Host.Rewards.Rewards.Prepend(null).Select(w => (Recipe: (Recipe?)null, Reward: w))).ToList();
            foreach (var (recipe, reward) in units)
            {
                if (recipe is null)
                {
                    var name = reward is null ? "New reward" : $"{reward.Name} Edit reward";
                    var editor = new DialogWindow(new RewardEditorDialog(session.Host, reward, ui)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                    editor.Show();
                    await Settle();
                    foreach (var f in Check(editor, name).Distinct())
                    {
                        report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}");
                        total++;
                    }
                    SaveWhole(editor, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                    editor.Close();
                    continue;
                }
                var r = recipe;
                var dialogs = new List<(string Name, DialogViewModel Dialog)>
                {
                    ($"{r.Name} Edit recipe", new RecipeEditorDialog(r, Array.Empty<string>(), new[] { "default" }, session.Host.Store, session.Host.Icons, session.Host.Iconify, ui, session.Host.Rewards.TagsInUse())),
                };
                if (RecipeStates.CanAddStates(r.Type))
                    for (var i = 0; i < r.States!.Count; i++) dialogs.Add(($"{r.Name} tab {i + 1}", new StateSettingsDialog(r, i)));
                foreach (var (name, dialog) in dialogs)
                {
                    var w = new DialogWindow(dialog) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                    w.Show();
                    await Settle();
                    foreach (var f in Check(w, name).Distinct())
                    {
                        report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}");
                        total++;
                    }
                    SaveWhole(w, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                    w.Close();
                }
            }
        }
        report.Insert(0, $"Cuetra dialog audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {recipes.Count} recipes and {session.Host.Rewards.Rewards.Count + 1} reward editors, dark and light. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>A dialog as it is on screen, margins included: its content sits inside padding that Save would cut.</summary>
    /// <summary>One element as a picture, like a ? card that lives in a popup outside the window.</summary>
    static void SaveElement(FrameworkElement e, string path)
    {
        if (e.ActualWidth < 1) return;
        var dpi = VisualTreeHelper.GetDpi(e);
        var bmp = new RenderTargetBitmap((int)(e.ActualWidth * dpi.DpiScaleX), (int)(e.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(e);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }

    static void SaveWhole(Window window, string path)
    {
        if (window.Content is not FrameworkElement root || root.ActualWidth < 1) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var m = root.Margin;
        var size = new Size(root.ActualWidth + m.Left + m.Right, root.ActualHeight + m.Top + m.Bottom);
        var bmp = new RenderTargetBitmap((int)(size.Width * dpi.DpiScaleX), (int)(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(size));
            // Pin the brush to the window's own area: with the default, anything drawn past an edge (a popup,
            // a sliding panel) recenters the whole picture and the shot comes out shifted.
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight) },
                null, new Rect(m.Left, m.Top, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(picture);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }

    /// <summary>
    /// The Chat window with sample chat in it: badges, emotes, a first chat, a mention and events,
    /// in both themes, saved as pictures and checked like a page. The sample is shown, never sent.
    /// </summary>
    public static async Task ChatAsync(ShellViewModel shell, Cuetra.Core.Hosting.ShowHost host, string folder, bool typingOnly = false)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var chat = shell.Chat;
        Cuetra.Core.Events.Actor Who(string platform, string login, params string[] roles) =>
            new(platform, "id-" + login, login, char.ToUpperInvariant(login[0]) + login[1..], roles);
        var now = DateTimeOffset.Now;
        var lines = new[]
        {
            new Cuetra.Core.Chat.ChatMessage("a1", "twitch", "redgear", Who("twitch", "bo", "subscriber"), "that jump was clean Kappa", now, "#7FB4FF",
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("subscriber", "12", "Subscriber, 14 months") },
                Emotes: Cuetra.Core.Chat.ChatLook.ParseTwitchEmotes("25:20-24", "that jump was clean Kappa")),
            new Cuetra.Core.Chat.ChatMessage("a2", "youtube", "Stream", Who("youtube", "priya", "subscriber"), "hi from YouTube! first time here \U0001F640\U0001F44B\U0001F3FD \U0001F1EF\U0001F1F5", now, null,
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("member", Title: "Member"), new Cuetra.Core.Chat.ChatBadge("verified") }, FirstTime: true),
            new Cuetra.Core.Chat.ChatMessage("a3", "twitch", "redgear", Who("twitch", "cy_plays", "moderator", "vip"), "!so ava please, that raid was huge", now, "#4CC38A",
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("moderator"), new Cuetra.Core.Chat.ChatBadge("vip") }),
            new Cuetra.Core.Chat.ChatMessage("a4", "kick", "redgear", Who("kick", "dex_k", "og"), "@RedGear what keyboard is that? KEKW", now, "#53FC18",
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("og", Title: "OG") },
                Emotes: new[] { new Cuetra.Core.Chat.ChatEmote(32, 4, "KEKW", "https://files.kick.com/emotes/37226/fullsize") }),
            new Cuetra.Core.Chat.ChatMessage("a5", "twitch", "redgear", Who("twitch", "redgear", "broadcaster"), "thanks everyone, giveaway at 9 \u2764\uFE0F\U0001F389 \U0001F468\u200D\U0001F469\u200D\U0001F467 \u2B50", now, "#FF6B4A", IsSelf: true,
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("broadcaster") }),
        };
        var window = new PopoutWindow(chat, "Cuetra Chat", 460, 760);
        window.Show();
        foreach (var m in lines.Take(2)) await host.Chat.IngestAsync(m);
        await host.Bus.PublishAsync(new Cuetra.Core.Events.ShowEvent { Source = "twitch", Type = "resub", Actor = Who("twitch", "mia"), Text = "love the cozy streams",
            Data = new Dictionary<string, object?> { ["systemMessage"] = "Mia subscribed for 6 months" } });
        foreach (var m in lines.Skip(2).Take(2)) await host.Chat.IngestAsync(m);
        await host.Bus.PublishAsync(new Cuetra.Core.Events.ShowEvent { Source = "twitch", Type = "raid", Actor = Who("twitch", "ava"), Data = new Dictionary<string, object?> { ["viewers"] = 48 } });
        await host.Bus.PublishAsync(new Cuetra.Core.Events.ShowEvent { Source = "youtube", Type = "chat.super-chat", Actor = Who("youtube", "sam"), Text = "$5.00 for the snacks" });
        // A Twitch chat GIF, in the shape Twitch documents: its words are the message, the gifs tag says where.
        const string gifWords = "[Y A Y Yes GIF by Djemilah Birnie]";
        await host.Chat.IngestAsync(new Cuetra.Core.Chat.ChatMessage("a6", "twitch", "redgear", Who("twitch", "lena", "subscriber"), gifWords, now, "#C792EA",
            Badges: new[] { new Cuetra.Core.Chat.ChatBadge("subscriber", "3000", "Tier 3 subscriber") },
            Gifs: Cuetra.Core.Chat.ChatGifs.ParseTwitch("0-33|joSNxeswxuc74Juo8X|https://media4.giphy.com/media/joSNxeswxuc74Juo8X/giphy.gif", gifWords)));
        await host.Chat.IngestAsync(lines[4]);
        chat.Draft = "/ti";
        await Task.Delay(6000);   // emote and badge pictures come from the platforms' servers
        var total = 0;
        foreach (var dark in typingOnly ? Array.Empty<bool>() : new[] { true, false })
        {
            shell.IsDark = dark;
            await Settle();
            await Task.Delay(400);
            // Where every chat line sits now: showing hover buttons must not move or resize any of them.
            var rows = Walk(window).OfType<ListBoxItem>().Where(i => i.DataContext is ChatLine && i.IsVisible).ToList();
            Rect Spot(FrameworkElement e) => new(e.TranslatePoint(new Point(0, 0), window), new Size(e.ActualWidth, e.ActualHeight));
            var before = rows.Select(Spot).ToList();
            // Show the hover buttons on one message, as when the mouse is over it, so they get checked too.
            if (Walk(window).OfType<Border>().Where(b => b.Name == "Hover" && b.DataContext is ChatLine { Actions.Count: > 0 }).Skip(2).FirstOrDefault() is { } hover)
                hover.Visibility = Visibility.Visible;
            var cards = Walk(window).OfType<Border>().Where(b => b.Name == "CardHover").ToList();
            if (cards.FirstOrDefault(b => b.DataContext is ChatLine { IsEvent: true, Actions.Count: > 0 }) is { } card)
                card.Visibility = Visibility.Visible;
            else report.AppendLine($"[NOTE] {(dark ? "dark" : "light")} Chat: {cards.Count} event cards, none with hover actions to show.");
            await Settle();
            var moved = rows.Select((r, n) => (r, was: before[n], at: Spot(r)))
                .Where(x => Math.Abs(x.was.Top - x.at.Top) > 0.5 || Math.Abs(x.was.Height - x.at.Height) > 0.5).ToList();
            foreach (var (r, was, at) in moved)
            {
                report.AppendLine($"[SHIFT] {(dark ? "dark" : "light")} Chat: showing hover buttons moved \"{(r.DataContext as ChatLine)?.Text}\" from y {was.Top:0.#} h {was.Height:0.#} to y {at.Top:0.#} h {at.Height:0.#}.");
                total++;
            }
            if (moved.Count == 0) report.AppendLine($"{(dark ? "Dark" : "Light")} Chat: hover buttons on a message and an event moved none of the {rows.Count} lines.");
            foreach (var f in Check(window, dark ? "dark Chat" : "light Chat").Distinct())
            {
                report.AppendLine($"[{f.Kind}] {(dark ? "dark" : "light")} Chat: {f.Where}\n    {f.Detail}");
                total++;
            }
            SaveWhole(window, Path.Combine(folder, $"{(dark ? "dark" : "light")} Chat.png"));

            // The other states of the window: the :name list, the emote panel, settings inside it, the rail folded away.
            var theme = dark ? "dark" : "light";
            async Task Shot(string name)
            {
                await Settle();
                await Task.Delay(300);
                foreach (var f in Check(window, $"{theme} Chat {name}").Distinct())
                {
                    report.AppendLine($"[{f.Kind}] {theme} Chat {name}: {f.Where}\n    {f.Detail}");
                    total++;
                }
                SaveWhole(window, Path.Combine(folder, $"{theme} Chat {name}.png"));
            }
            // The header strip keeps one height whatever it shows, so the chat under it never jumps.
            var stripHeights = new List<(string What, double Height)>();
            void Measure(string what)
            {
                var strip = Walk(window).OfType<Border>().FirstOrDefault(b => b.IsVisible && HeaderWheel.GetEnabled(b));
                if (strip is not null) stripHeights.Add((what, Math.Round(strip.ActualHeight, 1)));
            }
            // The header strip: pages with arrows and dots, then a recipe's line over them.
            var look = host.Look.Settings;
            var oldPages = look.Header.Pages;
            look.Header.Pages = [new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Viewers },
                new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.TextKind, Text = "Giveaway at 9, type !enter" },
                new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Goal, GoalId = Cuetra.Core.Goals.HeaderGoals.SubGoalId }];
            host.Look.Save(look);
            await Shot("header pages");
            Measure("viewers page");
            chat.MoveHeader(1);
            await Shot("header text page");
            Measure("text page");
            chat.MoveHeader(1);
            await Settle();
            Measure("goal page");
            chat.MoveHeader(1);
            host.Header.TakeOver("Ava is raiding with 48 viewers!", TimeSpan.FromSeconds(30), "#9B7BFF", animation: Cuetra.Core.Chat.HeaderAnimations.None);
            await Shot("header takeover");
            Measure("a recipe's line");
            host.Header.ClearTakeovers();
            if (stripHeights.Select(h => h.Height).Distinct().Count() > 1)
            {
                report.AppendLine($"[HEADER JUMP] {theme} Chat: the header changes height between pages: {string.Join(", ", stripHeights.Select(h => $"{h.What} {h.Height}"))}");
                total++;
            }
            else report.AppendLine($"[INFO] {theme} chat header: one height, {string.Join(", ", stripHeights.Select(h => $"{h.What} {h.Height}"))}");
            // A reminder with an icon, a check mark and one more behind it.
            host.Header.TakeOver("Check the oven", null, "#F2C14E", animation: Cuetra.Core.Chat.HeaderAnimations.None, icon: "clock");
            host.Header.TakeOver("Stretch and drink water", null, animation: Cuetra.Core.Chat.HeaderAnimations.None, icon: "bell");
            await Shot("header reminder");
            host.Header.ClearTakeovers();
            // Live pages: a text page with an icon and a running timer.
            look = host.Look.Settings;
            look.Header.Pages = [new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.TextKind, Text = "Socials: @cuetra", Icon = "megaphone" },
                new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Timer, Jump = false }];
            host.Look.Save(look);
            host.Timers.Ensure("audit-cake", "Cake in oven", Cuetra.Core.Timers.TimerMode.Countdown, 600);
            host.Timers.Start("audit-cake");
            await Shot("header icon page");
            chat.MoveHeader(1);
            await Shot("header timer page");
            look = host.Look.Settings;
            look.Header.Pages = oldPages;
            host.Look.Save(look);

            var draft = chat.Draft;
            chat.Draft = ":k";
            chat.Draft = ":ke";
            await Shot("emote list");
            chat.Draft = "nice @";
            chat.Draft = "nice @p";
            await Shot("people list");
            // An emote in the draft shows as its picture inside the message box itself.
            // Kappa, learned from Bo's Twitch message above; the draft goes to Twitch.
            if (host.Look.Emotes().FirstOrDefault(e => e.Code == "Kappa") is { } emote)
            {
                chat.Draft = $"nice {emote.Code} clip";
                await Shot("draft emotes");
                var box = Walk(window).OfType<EmoteBox>().FirstOrDefault();
                var pictures = box?.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().SelectMany(p => p.Inlines).OfType<System.Windows.Documents.InlineUIContainer>().Count() ?? -1;
                report.AppendLine(pictures == 1 ? $"Message box: {emote.Code} shows as its picture inside the box." : $"[BROKEN] Message box: expected 1 emote picture in the box, found {pictures}.");
            }
            chat.Draft = "";
            chat.EmotePanelOpen = true;
            await Shot("emote panel");
            // Picking from the panel must feel instant, even with a big emote list like a 7TV channel has.
            if (host.Look.Emotes().FirstOrDefault(e => e.Code == "Kappa") is { } pic)
            {
                host.Look.SetPlatformEmotes("youtube", Enumerable.Range(0, 900).Select(i => ($"Audit{i}", pic.Url, i < 40)));
                chat.EmotePanelOpen = false;
                chat.EmotePanelOpen = true;
                await Settle();
                var picks = new List<double>();
                foreach (var code in new[] { "Audit5", "Audit300", "Audit5" })
                {
                    var hit = host.Look.Emotes().First(e => e.Code == code);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    chat.InsertEmote.Execute(hit);
                    var vm = clock.Elapsed.TotalMilliseconds;
                    await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    picks.Add(clock.Elapsed.TotalMilliseconds);
                    report.AppendLine($"    {code}: {vm:0} ms in the view model, {clock.Elapsed.TotalMilliseconds:0} ms until drawn");
                }
                var worst = picks.Max();   // the first pick also pays for first-time drawing
                report.AppendLine(worst < 100
                    ? $"Emote panel: picking an emote with 900 in the panel takes {string.Join(", ", picks.Select(ms => $"{ms:0} ms"))}."
                    : $"[SLOW] Emote panel: picking an emote with 900 in the panel takes {string.Join(", ", picks.Select(ms => $"{ms:0} ms"))}, over 100 ms.");
                if (worst >= 100) total++;
                host.Look.SetPlatformEmotes("youtube", Array.Empty<(string, string, bool)>());
                chat.Draft = "";
            }
            chat.EmotePanelOpen = false;
            // The message box with the keyboard in it: its glow, then the lift, then back to the saved style.
            var motion = host.Look.Settings;
            var savedMotion = motion.InputMotion;
            window.Activate();
            if (Walk(window).OfType<EmoteBox>().FirstOrDefault() is { } field) Keyboard.Focus(field);
            await Task.Delay(500);
            await Shot("box focused");
            motion.InputMotion = Core.Chat.ChatInputMotion.Lift;
            host.Look.Save(motion);
            await Task.Delay(500);
            await Shot("box lifted");
            motion.InputMotion = savedMotion;
            host.Look.Save(motion);
            Keyboard.ClearFocus();
            // The smallest the window goes: quick actions and the player buttons must still fit.
            var (w, h) = (window.Width, window.Height);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight + 200;
            await Shot("smallest");
            (window.Width, window.Height) = (w, h);
            // A chat bar quick action set to Collapse lives in the menu: its own icon and color must show there.
            var scratch = new Recipe
            {
                Id = "audit-collapsed", Name = "Hype train",
                Triggers = { new Cuetra.Core.Recipes.Trigger { Kind = TriggerKind.Event, Type = Cuetra.Core.Chat.QuickActions.Global, Name = "Hype train", Icon = "heart", Color = "#E0399F", Collapse = true } },
                Steps = { new Step { Kind = "log", Args = { ["message"] = "hype" } } },
            };
            host.Store.Save(scratch);
            host.ReloadRecipes();
            await Settle();
            if (Walk(window).OfType<System.Windows.Controls.Primitives.ButtonBase>().FirstOrDefault(b => RowMenu.GetDropDown(b) == "composer") is { } menuButton)
            {
                menuButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                await Task.Delay(400);
                var popup = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(x => x.RootVisual).OfType<FrameworkElement>()
                    .FirstOrDefault(r => r.IsVisible && Walk(r).OfType<ContextMenu>().Any());
                if (popup is not null)
                {
                    var menu = Walk(popup).OfType<ContextMenu>().First();
                    var line = Walk(menu).OfType<MenuItem>().FirstOrDefault(i => (i.Header as string) == "Hype train");
                    var drawn = line?.Icon is IconView { Icon: { Id: "heart" } };
                    report.AppendLine(drawn ? $"{theme} Chat menu: the collapsed quick action shows its own icon." : $"[BROKEN] {theme} Chat menu: the collapsed quick action does not show its own icon.");
                    if (!drawn) total++;
                    var dpi = VisualTreeHelper.GetDpi(menu);
                    var bmp = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(menu.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    bmp.Render(menu);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using (var f = File.Create(Path.Combine(folder, $"{theme} Chat menu.png"))) png.Save(f);
                    menu.IsOpen = false;
                }
                else report.AppendLine($"[NOTE] {theme} Chat menu: the menu did not open.");
            }
            host.Store.Delete(scratch);
            host.ReloadRecipes();
            chat.OpenSettingsHere.Execute(null);
            if (chat.SettingsPages.FirstOrDefault(p => p.Key == "general") is { } general) chat.SettingsPage = general;
            await Shot("settings");
            // The Message box card sits at the bottom of General.
            foreach (var sv in Walk(window).OfType<ScrollViewer>().Where(v => v.IsVisible)) sv.ScrollToEnd();
            await Shot("settings message box");
            if (chat.SettingsPages.FirstOrDefault(p => p.Key == "header") is { } headerPage)
            {
                // Every kind of row: a text page with an icon, a timer and the live pages with Jump.
                var withRows = host.Look.Settings;
                var keepPages = withRows.Header.Pages;
                withRows.Header.Pages = [new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.TextKind, Text = "Socials: @cuetra", Icon = "megaphone" },
                    new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Pinned },
                    new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Hype },
                    new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Timer },
                    new Cuetra.Core.Chat.HeaderPage { Kind = Cuetra.Core.Chat.HeaderPage.Viewers }];
                host.Look.Save(withRows);
                chat.SettingsPage = headerPage;
                await Settle();
                foreach (var sv in Walk(window).OfType<ScrollViewer>().Where(v => v.IsVisible)) sv.ScrollToHome();
                await Shot("settings header strip");
                foreach (var sv in Walk(window).OfType<ScrollViewer>().Where(v => v.IsVisible)) sv.ScrollToEnd();
                await Shot("settings header strip end");
                withRows = host.Look.Settings;
                withRows.Header.Pages = keepPages;
                host.Look.Save(withRows);
            }
            foreach (var sv in Walk(window).OfType<ScrollViewer>().Where(v => v.IsVisible)) sv.ScrollToHome();
            if (chat.Settings is { } cs && chat.SettingsPages.FirstOrDefault(p => p.Key == "quick") is { } quick)
            {
                chat.SettingsPage = quick;
                var place = cs.QuickPlaces.First(p => p.Where == Core.Chat.QuickActions.Message);
                place.Add.Execute(null);
                // Scratch data only: pick a recipe so the box shows a name, then take the button off again below.
                if (place.Recipes.FirstOrDefault() is { } first) { place.EditTitle = "Read message"; place.EditRecipe = first; }
                await Shot("quick actions");
                // The hover bar on the first message, opened by hand (the audit has no mouse), with that button in it.
                chat.CloseSettings.Execute(null);
                await Settle();
                if (Walk(window).OfType<FrameworkElement>().FirstOrDefault(x => x.Name == "Hover") is { } bar)
                {
                    bar.Visibility = Visibility.Visible;
                    await Shot("hover");
                    bar.Visibility = Visibility.Collapsed;   // the template's own starting value
                }
                chat.OpenSettingsHere.Execute(null);
                chat.SettingsPage = quick;
                place.Remove.Execute(null);
            }
            chat.CloseSettings.Execute(null);
            chat.Draft = draft;
        }
        // After both themes, because its extra sample lines would move the ones checked above.
        chat.Draft = "";
        foreach (var dark in typingOnly ? Array.Empty<bool>() : new[] { true, false })
        {
            shell.IsDark = dark;
            await Settle();
            total += await ViewerCardAsync(window, chat, host, dark ? "dark" : "light", folder, report);
        }
        // The typing and redraw checks below take a minute or more on a busy PC. Save what is known so far,
        // so a run that is stopped there still leaves a report; the end of the audit writes the full one.
        File.WriteAllText(Path.Combine(folder, "report.txt"), $"Cuetra Chat window audit, {DateTime.Now:yyyy-MM-dd HH:mm}. Not finished: it stopped before the typing, redraw and animated emote checks. {total} findings so far.\n\n" + report);
        // Typing must keep up with the keyboard with a full chat history (2000 lines) and a big emote list.
        // Judged on the work the window's thread does for each key (layout, drawing, bindings); the
        // time until the next frame shows depends on how busy the PC is, so it is reported only.
        {
            var kappa = host.Look.Emotes().FirstOrDefault(e => e.Code == "Kappa");
            if (kappa is not null) host.Look.SetPlatformEmotes("youtube", Enumerable.Range(0, 900).Select(i => ($"Audit{i}", kappa.Url, i < 40)));
            for (var i = host.Chat.History.Count; i < Cuetra.Core.Chat.ChatHub.KeptLines; i++)
            {
                var said = $"line {i} that was a clean jump Kappa lol";
                var at = said.IndexOf("Kappa", StringComparison.Ordinal);
                await host.Chat.IngestAsync(new Cuetra.Core.Chat.ChatMessage($"t{i}", "twitch", "redgear", Who("twitch", "viewer" + (i % 40)), said, now, "#7FB4FF",
                    Emotes: Cuetra.Core.Chat.ChatLook.ParseTwitchEmotes($"25:{at}-{at + 4}", said)));
            }
            chat.Draft = "";
            window.Activate();
            await Settle();
            if (Walk(window).OfType<EmoteBox>().FirstOrDefault() is { } typeBox)
            {
                Keyboard.Focus(typeBox);
                await Settle();
                const string message = "nice one Kappa that was so clean";
                var busy = 0.0;
                var started = new Dictionary<DispatcherOperation, long>();
                DispatcherHookEventHandler begin = (_, e) => started[e.Operation] = System.Diagnostics.Stopwatch.GetTimestamp();
                DispatcherHookEventHandler end = (_, e) => { if (started.Remove(e.Operation, out var t0)) busy += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds; };
                window.Dispatcher.Hooks.OperationStarted += begin;
                window.Dispatcher.Hooks.OperationCompleted += end;
                var work = new List<double>();
                var shown = new List<double>();
                var stuck = 0;
                foreach (var ch in message)
                {
                    var before = busy;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    typeBox.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, typeBox, ch.ToString())) { RoutedEvent = TextCompositionManager.TextInputEvent });
                    var input = clock.Elapsed.TotalMilliseconds;
                    // Waiting for the window to go idle can take seconds on a busy PC, so each key waits at most
                    // half a second. Without that cap 33 keys took over a minute and a stopped run left no report.
                    var idle = window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
                    if (await Task.WhenAny(idle, Task.Delay(500)) != idle) stuck++;
                    shown.Add(clock.Elapsed.TotalMilliseconds);
                    work.Add(input + busy - before);
                }
                window.Dispatcher.Hooks.OperationStarted -= begin;
                window.Dispatcher.Hooks.OperationCompleted -= end;
                work.Sort();
                shown.Sort();
                var typedOk = chat.Draft == message;
                var line = $"typing with {host.Chat.History.Count} chat lines and 900 extra emotes: {work[work.Count / 2]:0.0} ms of work a key, the slowest {work[^1]:0.0} ms (on screen after {shown[shown.Count / 2]:0} ms, the slowest {shown[^1]:0} ms{(stuck > 0 ? $", {stuck} keys not on screen within 500 ms" : "")}).";
                var slow = work[work.Count / 2] >= 8 || work[^1] >= 30;
                report.AppendLine(!typedOk ? $"[BROKEN] Message box: typed \"{message}\" but the draft is \"{chat.Draft}\"."
                    : slow ? "[SLOW] Message box: " + line + " Aim: under 8 ms, none over 30 ms." : "Message box: " + line);
                if (slow || !typedOk) total++;
            }
            // A changed emote or badge list (signing in, a reconnect) or a chat setting redraws every line.
            var redraw = System.Diagnostics.Stopwatch.StartNew();
            host.Look.SetPlatformEmotes("youtube", Array.Empty<(string, string, bool)>());
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var redrawMs = redraw.Elapsed.TotalMilliseconds;
            report.AppendLine(redrawMs < 500 ? $"Chat redraw: {host.Chat.History.Count} lines redrawn in {redrawMs:0} ms after an emote list changed."
                : $"[SLOW] Chat redraw: {host.Chat.History.Count} lines took {redrawMs:0} ms to redraw after an emote list changed, over 500 ms.");
            if (redrawMs >= 500) total++;
            chat.Draft = "";
        }
        report.AppendLine(await AnimatedEmoteCheck());
        report.Insert(0, $"Cuetra Chat window audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// The viewer card: opened by clicking a name in a message and in an event, then each tab at chat width,
    /// wide and at the smallest size. Twitch, YouTube and Kick are stand-ins here, so nothing is looked up or sent.
    /// </summary>
    static async Task<int> ViewerCardAsync(Window window, ChatViewModel chat, Cuetra.Core.Hosting.ShowHost host, string theme, string folder, StringBuilder report)
    {
        var total = 0;
        void Verdict(bool ok, string good, string bad)
        {
            report.AppendLine(ok ? $"{theme} viewer card: {good}" : $"[BROKEN] {theme} viewer card: {bad}");
            if (!ok) total++;
        }
        var real = (host.Twitch.Execute, host.YouTube.Execute, host.Kick.Execute);
        Task<IReadOnlyDictionary<string, string>> Answer(string kind, Dictionary<string, string> args, CancellationToken stop) => Task.FromResult<IReadOnlyDictionary<string, string>>(kind switch
        {
            "twitch.user-info" => new Dictionary<string, string>
            {
                ["targetUserName"] = args["user"], ["targetDescription"] = "Speedruns on weekends, cozy games the rest of the week. Always up for co-op.",
                ["targetCreatedAt"] = "2019-03-04T10:00:00Z", ["targetType"] = "affiliate", ["targetIsFollowing"] = "true", ["targetIsSubscribed"] = "true",
                ["targetSubscriptionTier"] = "1000", ["targetIsVip"] = "true", ["targetIsModerator"] = "false",
            },
            "twitch.follow-age" => new Dictionary<string, string> { ["followedAt"] = "2023-08-12T18:30:00Z" },
            _ => new Dictionary<string, string>(),
        });
        host.Twitch.Execute = host.YouTube.Execute = host.Kick.Execute = Answer;
        // Two buttons for viewers, one with a color of its own, so the row has something in it.
        var scratch = new[] { ("audit-hug", "Hug", "heart", "#E0399F"), ("audit-star", "Star of the day", "star", "") }.Select(x => new Recipe
        {
            Id = x.Item1, Name = x.Item2,
            Triggers = { new Cuetra.Core.Recipes.Trigger { Kind = TriggerKind.Event, Type = Cuetra.Core.Chat.QuickActions.Viewer, Name = x.Item2, Icon = x.Item3, Color = x.Item4 } },
            Steps = { new Step { Kind = "log", Args = { ["message"] = x.Item2 } } },
        }).ToList();
        foreach (var r in scratch) host.Store.Save(r);
        host.ReloadRecipes();
        var bo = new Cuetra.Core.Events.Actor("twitch", "id-bo", "bo", "Bo", new[] { "subscriber" });
        foreach (var (text, i) in new[] { "is the raid still on tonight?", "I can bring two friends if there is room for a full party, they are both new but they learn fast", "lol", "gg everyone" }.Select((t, i) => (t, i)))
            await host.Chat.IngestAsync(new Cuetra.Core.Chat.ChatMessage($"card-{theme}-{i}", "twitch", "redgear", bo, text, DateTimeOffset.Now, "#7FB4FF",
                Badges: new[] { new Cuetra.Core.Chat.ChatBadge("subscriber", "12", "Subscriber, 14 months") }));
        await Settle();

        // The real thing: what is under the mouse at the first letter of the name, and what a click there does.
        async Task<bool> ClickName(string who, bool onEvent)
        {
            var row = chat.Messages.LastOrDefault(l => l.IsEvent == onEvent && l.Viewer?.Login == who);
            var list = Walk(window).OfType<ListBox>().First(l => l.Name == "ChatList");
            if (row is null) { Verdict(false, "", $"no line from {who} to click."); return false; }
            list.ScrollIntoView(row);
            await Settle();
            var name = Walk(list).OfType<TextBlock>().Where(t => t.IsVisible).SelectMany(t => t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => (Block: t, Run: r)))
                .FirstOrDefault(x => ReferenceEquals(ChatInlines.GetOpens(x.Run), row));
            if (name.Run is null) { Verdict(false, "", $"the name of {who} is not clickable."); return false; }
            var letter = name.Run.ContentStart.GetPositionAtOffset(1)!.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward);
            var at = name.Block.TranslatePoint(new Point(letter.X - 2, letter.Y + letter.Height / 2), window);
            var hit = window.InputHitTest(at);
            Verdict(ReferenceEquals(hit, name.Run) && name.Run.Cursor == Cursors.Hand, $"the mouse over the name {name.Run.Text} is on the name, with the hand cursor.", $"the mouse over the name {name.Run.Text} is on {hit?.GetType().Name ?? "nothing"}.");
            (hit ?? name.Run).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
            await Settle();
            Verdict(chat.Card?.Login == who, $"clicking {name.Run.Text} in {(onEvent ? "an event" : "a message")} opens the card.", $"clicking {name.Run.Text} did not open the card.");
            return chat.Card is not null;
        }
        async Task Shot(string name)
        {
            await Settle();
            await Task.Delay(300);
            // Only the card: the chat behind it is dimmed and covered, and was checked on its own.
            var host = Walk(window).OfType<ContentControl>().First(c => c.Name == "ViewerCardHost");
            foreach (var f in Check(host, $"{theme} viewer card {name}").Distinct())
            {
                report.AppendLine($"[{f.Kind}] {theme} viewer card {name}: {f.Where}\n    {f.Detail}");
                total++;
            }
            SaveWhole(window, Path.Combine(folder, $"{theme} Viewer card {name}.png"));
        }

        var (w, h) = (window.Width, window.Height);
        if (await ClickName("mia", onEvent: true))
        {
            var dim = Walk(window).OfType<Border>().First(b => b.InputBindings.OfType<MouseBinding>().Any(m => m.Command == chat.CloseViewer));
            dim.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
            await Settle();
            Verdict(!chat.HasCard, "a click beside the card closes it.", "a click beside the card did not close it.");
            chat.CloseViewer.Execute(null);
        }
        if (await ClickName("bo", onEvent: false) && chat.Card is { } card)
        {
            foreach (var (size, width, height) in new[] { ("460", w, h), ("wide", 980.0, h), ("smallest", window.MinWidth, window.MinHeight + 200) })
            {
                (window.Width, window.Height) = (width, height);
                foreach (var tab in card.Tabs)
                {
                    card.Tab = tab;
                    await Shot($"{size} {tab}");
                }
                card.Tab = ViewerCard.MessagesTab;
            }
            (window.Width, window.Height) = (w, h);
            card.Timeouts.First(t => t.Seconds == 600).Run.Execute(null);
            await Shot("460 timed out");
            foreach (var f in ClickText(window, $"{theme} viewer card").Distinct())
            {
                report.AppendLine($"[{f.Kind}] {theme} viewer card: {f.Where}\n    {f.Detail}");
                total++;
            }
            var root = Walk(window).OfType<ContentControl>().First(c => c.Name == "ViewerCardHost");
            var inside = Keyboard.FocusedElement as DependencyObject;
            var focused = Walk(root).OfType<Border>().FirstOrDefault(b => b.Focusable);
            if (window.IsActive) Verdict(inside is not null && Walk(root).Contains(inside), "it has the keyboard, so Esc works right away.", "the keyboard is not on the card, so Esc would not reach it.");
            if (focused is not null && PresentationSource.FromVisual(focused) is { } source)
                focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            await Settle();
            Verdict(!chat.HasCard, "Esc closes it.", "Esc did not close it.");
            chat.CloseViewer.Execute(null);
        }
        // The other platforms offer less, and your own account nothing.
        foreach (var who in new[] { "priya", "dex_k", "redgear" })
        {
            if (chat.Messages.LastOrDefault(l => l.Viewer?.Login == who) is not { } line) { Verdict(false, "", $"no line from {who}."); continue; }
            chat.OpenViewer.Execute(line);
            chat.Card!.Tab = ViewerCard.DetailsTab;
            await Shot($"460 {line.Platform} {who}");
            chat.CloseViewer.Execute(null);
        }
        foreach (var r in scratch) host.Store.Delete(r);
        host.ReloadRecipes();
        (host.Twitch.Execute, host.YouTube.Execute, host.Kick.Execute) = real;
        return total;
    }

    /// <summary>
    /// The Trigger viewer window, with sample recipes added to the loaded ones (nothing is saved), folded,
    /// opened all the way and filtered, in both themes: checked like a page and saved as pictures.
    /// </summary>
    public static async Task TriggersAsync(ShellViewModel shell, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        static Cuetra.Core.Recipes.Trigger Ev(string source, string type, bool on = true, string? name = null) =>
            new() { Kind = Cuetra.Core.Recipes.TriggerKind.Event, Source = source, Type = type, Enabled = on, Name = name };
        static Cuetra.Core.Recipes.Recipe R(string id, string name, bool on, params Cuetra.Core.Recipes.Trigger[] t) => new() { Id = id, Name = name, Enabled = on, Triggers = t.ToList() };
        var samples = new[]
        {
            R("audit-raid", "Raid alert", true, Ev("twitch", "raid")),
            R("audit-shout", "Raid shoutout with a long name that has to trim", false, Ev("twitch", "raid")),
            R("audit-subs", "Sub thanks", true, Ev("twitch", "sub"), Ev("twitch", "resub", on: false)),
            R("audit-ban", "Ban button", true, Ev("cuetra", "chat.quick-viewer", name: "Ban")),
            R("audit-obs", "Scene sounds", true, Ev("obs", "connected")),
        };
        shell.Recipes.OpenTriggerViewer();
        var page = shell.Recipes.TriggerViewer!;
        page.Load(shell.Recipes.Items.Select(r => r.Recipe).Concat(samples));
        var window = Application.Current.Windows.OfType<PopoutWindow>().Single(w => w.Title == "Cuetra Trigger viewer");
        var total = 0;
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            foreach (var (name, setup) in new (string, Action)[]
            {
                ("folded", () => { page.Filter = ""; page.SetAllExpanded(false); }),
                ("open", () => page.SetAllExpanded(true)),
                ("filtered", () => page.Filter = "raid"),
                ("no match", () => page.Filter = "nothing like this"),
            })
            {
                setup();
                await Settle();
                await Task.Delay(300);
                foreach (var f in Check(window, $"{theme} Trigger viewer {name}").Distinct())
                {
                    report.AppendLine($"[{f.Kind}] {theme} Trigger viewer {name}: {f.Where}\n    {f.Detail}");
                    total++;
                }
                SaveWhole(window, Path.Combine(folder, $"{theme} Trigger viewer {name}.png"));
            }
        }
        report.Insert(0, $"Cuetra Trigger viewer audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// The Icon and color picker and the right-click line that opens it, in both themes: a recipe with
    /// no look, one with an icon and color, an icon search, and a category. Nothing is saved.
    /// </summary>
    public static async Task LooksAsync(ShellViewModel shell, AppSession session, IShellServices ui, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var host = session.Host;
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            var none = Array.Empty<string>();
            var cases = new (string Name, Func<DialogViewModel> Make)[]
            {
                ("Picker no look", () => new LookDialog("Icon and color: Hydrate", "Hydrate", null, null, "", host.Icons, host.Iconify, ui)),
                ("Picker star blue", () => new LookDialog("Icon and color: Hydrate", "Hydrate", "star", "#3BA7FF", "", host.Icons, host.Iconify, ui)),
                ("Picker search", () => new LookDialog("Icon and color: Hydrate", "Hydrate", "trophy", "#F2C14E", "", host.Icons, host.Iconify, ui) { IconSearch = "tro" }),
                ("Picker import", () => new LookDialog("Icon and color: Hydrate", "Hydrate", "heart", "#FF5FA2", "", host.Icons, host.Iconify, ui) { ShowImport = true }),
                ("Picker category", () => new LookDialog("Icon and color: Points", "Points", null, "#4CC38A", Glyphs.Category, host.Icons, host.Iconify, ui)),
                // Every editor's one Icon and color row at the top, and the color-only window it opens for Power-ups.
                ("Editor recipe", () => new RecipeEditorDialog(shell.Recipes.Items.First().Recipe, none, new[] { "default" }, host.Store, host.Icons, host.Iconify, ui, host.Rewards.TagsInUse()) { Icon = "star", Color = "#3BA7FF" }),
                ("Editor reward", () => new RewardEditorDialog(host, null, ui)),
                ("Editor goal", () => new GoalEditorDialog(host, null, Core.Goals.GoalType.Followers, ui)),
                ("Editor power-up", () => new PowerUpEditorDialog(host, null, ui) { Color = "#4CC38A" }),
                ("Editor voice", () => new VoiceEditorDialog(host, null, ui) { Name = "Bot" }),
                ("Add step menu", () => new MenuLayoutDialog(session.StepMenu, RecipesViewModel.AreaGlyph)),
                ("Picker power-up", () => new LookDialog(new PowerUpEditorDialog(host, null, ui) { Color = "#4CC38A" })),
                ("Editor step chat header", () => new StepEditorDialog(Core.Recipes.Catalog.Step("chat.header.show"),
                    new Core.Recipes.Step { Kind = "chat.header.show", Args = { ["text"] = "Make sure to watch %user%'s clip!", ["untilDone"] = "true", ["icon"] = "megaphone", ["color"] = "#EB0028" } },
                    new EditorChoices(none, none, none), host.Steps, isNew: false, ui) { Header = host.Header, Icons = host.Icons, Iconify = host.Iconify }),
            };
            foreach (var (name, make) in cases)
            {
                var w = new DialogWindow(make()) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                w.Show();
                await Settle();
                foreach (var f in Check(w, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(w, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                w.Close();
            }
            // The right-click menu of a recipe with no look, and of one with a look.
            foreach (var (name, icon, color) in new[] { ("Menu no look", (string?)null, (string?)null), ("Menu star blue", "star", "#3BA7FF") })
            {
                var recipe = shell.Recipes.Items.First();
                var (oldIcon, oldColor) = (recipe.Recipe.Icon, recipe.Recipe.Color);
                (recipe.Recipe.Icon, recipe.Recipe.Color) = (icon, color);
                var anchor = new Window { Width = 360, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                anchor.SetResourceReference(Window.BackgroundProperty, "ContentBrush");
                anchor.Show();
                var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative, HorizontalOffset = 20, VerticalOffset = 20 };
                RowMenu.FillMenu(menu, recipe.BuildMenu());
                menu.IsOpen = true;
                await Settle();
                await Task.Delay(300);
                SaveElement(menu, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                menu.IsOpen = false;
                anchor.Close();
                (recipe.Recipe.Icon, recipe.Recipe.Color) = (oldIcon, oldColor);
            }
            // Typing in a type-to-pick box: "quot" opens the list on the recipes that look like it.
            {
                var names = shell.Recipes.Items.Select(r => r.Name).ToList();
                var dlg = new StepEditorDialog(Core.Recipes.Catalog.Step("run"), new Core.Recipes.Step { Kind = "run" },
                    new EditorChoices(names, none, none), host.Steps, isNew: true, ui);
                var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                w.Show();
                await Settle();
                if (Walk(w).OfType<ComboBox>().FirstOrDefault(c => c.IsEditable && c.IsVisible) is { } combo
                    && combo.Template?.FindName("PART_EditableTextBox", combo) is TextBox box)
                {
                    w.Activate();
                    box.Focus();
                    Keyboard.Focus(box);
                    await Settle();
                    foreach (var typed in new[] { "q", "qu", "quo", "quot" }) { box.Text = typed; box.CaretIndex = typed.Length; await Settle(); }
                    await Task.Delay(300);
                    SaveWhole(w, Path.Combine(folder, $"{theme} Type to pick.png"));
                    if (Walk(combo).OfType<System.Windows.Controls.Primitives.Popup>().FirstOrDefault()?.Child is FrameworkElement list)
                        SaveElement(list, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} Type to pick list.png"));
                    report.AppendLine($"[INFO] {theme} type to pick: typed quot, list open {combo.IsDropDownOpen}, shows {string.Join(", ", combo.Items.OfType<string>())}, box says {combo.Text}");
                }
                w.Close();
            }
            // The Add step and Add trigger menus, with their groups and logos, and Integrations opened.
            shell.Recipes.Selected = shell.Recipes.Items.First();
            foreach (var (name, entries, open) in new[] { ("Menu add step", shell.Recipes.StepListMenu(), "OBS Studio"), ("Menu add trigger", shell.Recipes.TriggerListMenu(), "Integrations") })
            {
                var anchor = new Window { Width = 760, Height = 900, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                anchor.SetResourceReference(Window.BackgroundProperty, "ContentBrush");
                anchor.Show();
                var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative, HorizontalOffset = 20, VerticalOffset = 20 };
                RowMenu.FillMenu(menu, entries.First(m => m.Header == "Add").Children!);
                menu.IsOpen = true;
                await Settle();
                if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header as string) == open) is { } sub) sub.IsSubmenuOpen = true;
                await Settle();
                await Task.Delay(300);
                SaveElement(menu, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} {Safe(name)}.png"));
                if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header as string) == open) is { } openSub
                    && Walk(openSub).OfType<System.Windows.Controls.Primitives.Popup>().FirstOrDefault()?.Child is FrameworkElement child)
                    SaveElement(child, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} {Safe(name)} {Safe(open)}.png"));
                menu.IsOpen = false;
                anchor.Close();
            }
            // The arrow beside New: every kind of recipe, each with a ?, and the Switch ? pointed at.
            {
                var anchor = new Window { Width = 520, Height = 640, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                anchor.SetResourceReference(Window.BackgroundProperty, "ContentBrush");
                anchor.Show();
                var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative, HorizontalOffset = 20, VerticalOffset = 20 };
                RowMenu.FillMenu(menu, shell.Recipes.NewMenu());
                menu.IsOpen = true;
                await Settle();
                await Task.Delay(300);
                SaveElement(menu, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} Menu new.png"));
                var marks = Walk(menu).OfType<Border>().Where(b => b.ToolTip is TextBlock).ToList();
                report.AppendLine($"[INFO] {theme} New menu: {menu.Items.OfType<MenuItem>().Count()} lines, {marks.Count} with a ?");
                if (marks.Skip(1).FirstOrDefault() is { ToolTip: TextBlock tipText } switchMark)
                {
                    var tip = new ToolTip { Content = tipText.Text, PlacementTarget = switchMark, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, IsOpen = true };
                    await Settle();
                    await Task.Delay(300);
                    SaveElement(tip, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{theme} Menu new tip.png"));
                    tip.IsOpen = false;
                }
                menu.IsOpen = false;
                anchor.Close();
            }
        }
        report.Insert(0, $"Cuetra Icon and color audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Sounds and audio filters, in both themes: Edit sound with a folder opened to its sounds and a
    /// Filters section, the Add filter picker, a Play sound step from a folder, and Edit voice. Makes a
    /// folder of short tones and a Cave preset in the audit's own UserData. Every dialog is cancelled.
    /// </summary>
    public static async Task SoundsAsync(ShellViewModel shell, AppSession session, IShellServices ui, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var host = session.Host;
        var sounds = Path.Combine(host.Paths.Root, "audit-stingers");
        Directory.CreateDirectory(sounds);
        foreach (var n in new[] { "airhorn.wav", "bonk.wav", "crowd cheer.wav", "drum roll.wav" })
        {
            var frames = 2205;
            var pcm = new byte[frames * 2];
            for (var i = 0; i < frames; i++) { var v = (short)(Math.Sin(i * 0.12) * 8000); pcm[i * 2] = (byte)v; pcm[i * 2 + 1] = (byte)(v >> 8); }
            File.WriteAllBytes(Path.Combine(sounds, n), new Core.Voice.SpeechAudio(pcm, 22050, 1, 16).ToWav());
        }
        if (host.FilterPresets.Find("Cave") is null)
            host.FilterPresets.Save(new Core.Voice.AudioFilterPreset { Name = "Cave", Filters = [Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("reverb")!), Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("lowpass")!)] });
        var cave = host.FilterPresets.Find("Cave")!;

        async Task Shoot(string theme, string name, DialogViewModel dialog, Action<DialogViewModel>? after = null)
        {
            var w = new DialogWindow(dialog) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
            w.Show();
            await Settle();
            after?.Invoke(dialog);
            await Settle();
            await Task.Delay(250);
            foreach (var f in Check(w, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
            SaveWhole(w, Path.Combine(folder, $"{theme} {Safe(name)}.png"));
            // An open popup (the Add filter picker) is its own window: saved as its own picture.
            foreach (var (pop, i) in Walk(w).OfType<Popup>().Where(p => p.IsOpen && p.Child is FrameworkElement).Select((p, i) => (p, i)))
            {
                foreach (var f in Check(pop.Child, name + " popup").Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name} popup: {f.Where}\n    {f.Detail}"); total++; }
                SaveElement((FrameworkElement)pop.Child, Path.Combine(folder, $"{theme} {Safe(name)} popup {i + 1}.png"));
            }
            w.Close();
        }

        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            var sound = new Core.Voice.VoiceSound { Name = "Stinger", Files = [new Core.Voice.SoundFile { Path = sounds, Folder = true,
                Sounds = [new Core.Voice.FolderSound { File = "airhorn.wav", Weight = "3" }, new Core.Voice.FolderSound { File = "bonk.wav", Volume = "60", Weight = "0" }] }] };
            sound.Filters.Add(new Core.Voice.AudioFilter { Type = "pitch", Settings = { ["semitones"] = "-3 to 3" } });
            sound.Filters.Add(Core.Voice.AudioFilter.Preset(cave.Id));
            await Shoot(theme, "Edit sound folder and filters", new SoundEditorDialog(host, sound, ui), d =>
            {
                var e = (SoundEditorDialog)d;
                e.Files[0].Expanded = true;
                e.Filters.Rows[0].Expanded = true;
            });
            await Shoot(theme, "Add filter picker", new SoundEditorDialog(host, sound, ui), d => ((SoundEditorDialog)d).Filters.PickerOpen = true);

            var step = new Core.Recipes.Step { Kind = "sound.play", Args = { ["source"] = "a folder", ["folder"] = sounds,
                ["folderSounds"] = Core.Voice.FolderSounds.ToJson([new Core.Voice.FolderSound { File = "crowd cheer.wav", Volume = "%cheerVolume%", Weight = "2" }]),
                ["filters"] = Core.Voice.AudioFilter.ToJson([new Core.Voice.AudioFilter { Type = "echo", Settings = { ["delay"] = "300", ["repeats"] = "40", ["mix"] = "50" } }]) } };
            var none = Array.Empty<string>();
            await Shoot(theme, "Edit step Play sound folder", new StepEditorDialog(Core.Recipes.Catalog.Step("sound.play"), step, new EditorChoices(none, none, none), host.Steps, isNew: false, ui,
                presets: host.FilterPresets), d => ((StepEditorDialog)d).Fields.Single(f => f.Spec.Name == "filters").Filters!.Rows[0].Expanded = true);
            var header = new Core.Recipes.Step { Kind = "chat.header.show", Args = { ["text"] = "%user% is raiding with %viewers%!", ["seconds"] = "15", ["color"] = "#2EA8B0", ["icon"] = "bell" } };
            await Shoot(theme, "Edit step Show in chat header", new StepEditorDialog(Core.Recipes.Catalog.Step("chat.header.show"), header, new EditorChoices(none, none, none), host.Steps, isNew: false, ui) { Header = host.Header, Icons = host.Icons, Iconify = host.Iconify });
            foreach (var on in new[] { "source", "scene" })
            {
                var filter = new Core.Recipes.Step { Kind = "obs.filter", Args = { ["on"] = on, ["source"] = "Cam", ["scene"] = "Game", ["filter"] = "Blur", ["action"] = "toggle" } };
                await Shoot(theme, $"Edit step OBS filter on {on}", new StepEditorDialog(Core.Recipes.Catalog.Step("obs.filter"), filter, new EditorChoices(none, none, none), host.Steps, isNew: false, ui));
            }
            var empty = new Core.Recipes.Step { Kind = "sound.play" };
            await Shoot(theme, "Edit step Play sound no filters", new StepEditorDialog(Core.Recipes.Catalog.Step("sound.play"), empty, new EditorChoices(none, none, none), host.Steps, isNew: true, ui,
                presets: host.FilterPresets));
            await Shoot(theme, "Edit voice filters", new VoiceEditorDialog(host, null, ui), d =>
            {
                var v = (VoiceEditorDialog)d;
                v.Name = "Bot";
                v.Filters.Add(Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("robot")!));
                v.Filters.Add(Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("telephone")!));
                v.Filters.Rows[1].Expanded = false;
            });
        }
        report.Insert(0, $"Cuetra sounds and filters audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Cuetra updates in every state (checking, up to date, a new version, downloading, checking the
    /// download, ready, and both kinds of problem), plus the Update button as the download goes, in both
    /// themes. Each is checked like a page and saved as a picture. Nothing is downloaded.
    /// </summary>
    public static async Task UpdatesAsync(ShellViewModel shell, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var published = DateTimeOffset.Now.AddDays(-1);
        const string notes = "- Sound effects can go up to 200% volume.\n- The updates window has a new look.\n- Chat keeps its history after a restart.";
        UpdateSnapshot S(Cuetra.Core.Updates.UpdateState state, int progress = 0, bool canInstall = true, bool failedDownload = false, string message = "") =>
            new(state, progress, canInstall, failedDownload, "0.1.0-alpha.10", "alpha", "alpha", message,
                state is Cuetra.Core.Updates.UpdateState.UpToDate or Cuetra.Core.Updates.UpdateState.Checking ? null : "0.1.0-alpha.11",
                published, state == Cuetra.Core.Updates.UpdateState.Checking ? null : state == Cuetra.Core.Updates.UpdateState.UpToDate ? "0.1.0-alpha.10" : "0.1.0-alpha.11", notes);
        var cases = new (string Name, UpdateSnapshot Sample)[]
        {
            ("Checking", S(Cuetra.Core.Updates.UpdateState.Checking)),
            ("Up to date", S(Cuetra.Core.Updates.UpdateState.UpToDate, message: "Cuetra is up to date (v0.1.0-alpha.10, alpha).")),
            ("New version", S(Cuetra.Core.Updates.UpdateState.Available, message: "Cuetra v0.1.0-alpha.11 is ready to install.")),
            ("New version built from source", S(Cuetra.Core.Updates.UpdateState.Available, canInstall: false, message: "Cuetra v0.1.0-alpha.11 is out. This copy was built from source, so it updates by building again.")),
            ("Downloading 7", S(Cuetra.Core.Updates.UpdateState.Downloading, 7)),
            ("Downloading 58", S(Cuetra.Core.Updates.UpdateState.Downloading, 58)),
            ("Checking the download", S(Cuetra.Core.Updates.UpdateState.Downloading, 100)),
            ("Ready to restart", S(Cuetra.Core.Updates.UpdateState.Ready, 100, message: "Cuetra v0.1.0-alpha.11 is ready. Restart Cuetra to finish.")),
            ("Check failed", S(Cuetra.Core.Updates.UpdateState.Failed, message: "Cuetra could not reach GitHub. Check your internet connection and try again.")),
            ("Download failed", S(Cuetra.Core.Updates.UpdateState.Failed, 40, failedDownload: true, message: "The update file does not match the check GitHub lists for it, so Cuetra did not use it. Try again later.")),
        };
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            foreach (var (name, sample) in cases)
            {
                var w = new DialogWindow(UpdateDialog.Preview(sample)) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                w.Show();
                await Settle();
                foreach (var f in Check(w, name).Distinct()) { report.AppendLine($"[{f.Kind}] {theme} {name}: {f.Where}\n    {f.Detail}"); total++; }
                SaveWhole(w, Path.Combine(folder, $"{theme} Updates {Safe(name)}.png"));
                w.Close();
            }
            // The Update button as the download goes: its width must not change.
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var widths = new List<double>();
            var faces = new object[]
            {
                new { BadgeText = "Update to v0.1.0-alpha.11", ShowBadgeProgress = false, BadgeFraction = 0.0, BadgePercent = "0%" },
                new { BadgeText = "Updating", ShowBadgeProgress = true, BadgeFraction = 0.07, BadgePercent = "7%" },
                new { BadgeText = "Updating", ShowBadgeProgress = true, BadgeFraction = 0.58, BadgePercent = "58%" },
                new { BadgeText = "Updating", ShowBadgeProgress = true, BadgeFraction = 1.0, BadgePercent = "100%" },
                new { BadgeText = "Restart to update", ShowBadgeProgress = false, BadgeFraction = 1.0, BadgePercent = "100%" },
            };
            var buttons = new List<Button>();
            foreach (var face in faces)
            {
                var b = new Button { Content = face, Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 12, 0), FontSize = 13 };
                b.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                b.SetResourceReference(ContentControl.ContentTemplateProperty, "UpdateBadge");
                buttons.Add(b);
                row.Children.Add(b);
            }
            var bar = new Window { Content = new Border { Padding = new Thickness(16, 16, 4, 16), Child = row }, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterScreen, WindowStyle = WindowStyle.None };
            bar.SetResourceReference(Window.BackgroundProperty, "ChromeBrush");
            bar.Show();
            await Settle();
            foreach (var f in Check(bar, "Update button").Distinct()) { report.AppendLine($"[{f.Kind}] {theme} Update button: {f.Where}\n    {f.Detail}"); total++; }
            var downloading = buttons.Skip(1).Take(3).Select(b => Math.Round(b.ActualWidth, 1)).Distinct().ToList();
            if (downloading.Count != 1) { report.AppendLine($"[WIDTH] {theme} Update button: changes width while downloading ({string.Join(", ", downloading)})"); total++; }
            else report.AppendLine($"{theme} Update button: {downloading[0]} wide at 7%, 58% and 100%.");
            SaveWhole(bar, Path.Combine(folder, $"{theme} Update button.png"));
            bar.Close();
        }
        report.Insert(0, $"Cuetra updates audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {cases.Length} states, dark and light. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// The top bar's Connections menu, open, with sample statuses (nothing connects), in both themes:
    /// checked like a page and saved as pictures of the top bar and of the menu.
    /// </summary>
    public static async Task ConnectionsAsync(MainWindow window, ShellViewModel shell, AppSession session, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        shell.TwitchStatus.SetConnected("#theredgear, as RedGear and RedBot");
        shell.YouTube.Status.SetProblem("YouTube did not accept the sign-in. Open YouTube and sign in again.");
        shell.Kick.Status.SetLimited("Read only", "kick.com/redgear", "Read only: sign in on the Kick page to send.");
        var obs = session.Obs.AddConnection(new Cuetra.Core.Hosting.ConnectionProfile { Name = "OBS Studio", Port = 4455, AutoConnect = false }, null);
        obs.Connection.SetConnected("This PC, port 4455");
        session.Meld.AddConnection(new Cuetra.Core.Hosting.ConnectionProfile { Name = "Meld Studio", Port = 1, AutoConnect = false }, null);
        session.Ai.Summary.SetConnected("Waiting at http://127.0.0.1:7471/mcp");
        session.Host.Overlay.EventsAfter(0);   // as if a browser source were polling
        var total = 0;
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            shell.Connections.IsOpen = true;
            await Settle();
            await Task.Delay(400);
            var popup = (System.Windows.Controls.Primitives.Popup)window.FindName("ConnectionsPopup");
            var name = dark ? "dark" : "light";
            foreach (var f in Check(window, name + " top bar").Concat(popup.Child is Visual v ? Check(v, name + " Connections menu") : []).Distinct())
            {
                report.AppendLine($"[{f.Kind}] {name}: {f.Where}\n    {f.Detail}");
                total++;
            }
            SaveWhole(window, Path.Combine(folder, $"{name} window.png"));
            if (popup.Child is FrameworkElement menu) SaveElement(menu, dark ? "#1F1F22" : "#F7F5F6", Path.Combine(folder, $"{name} Connections menu.png"));
            shell.Connections.IsOpen = false;
        }
        report.Insert(0, $"Cuetra Connections menu audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Live with a busy sample show: 60 scenes and 40 inputs with moving levels, both themes, the full and
    /// the smallest window, and the mixer filtered and scrolled. Connects to nothing.
    /// </summary>
    public static async Task LiveAsync(MainWindow window, ShellViewModel shell, AppSession session, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var total = 0;
        var obs = session.Obs.AddConnection(new Cuetra.Core.Hosting.ConnectionProfile { Name = "Main", Port = 4455, AutoConnect = false }, null);
        LiveSample.Fill(obs);
        obs.Connection.SetConnected("This PC, port 4455");
        var frame = 0;
        var pulse = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => LiveSample.Pulse(obs, frame++), window.Dispatcher);
        pulse.Start();
        shell.ActivityOpen = false;
        shell.Go(shell.Find("Live"));
        var live = shell.Live;
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            foreach (var (w, h) in new[] { (1440.0, 900.0), (window.MinWidth, window.MinHeight) })
            {
                window.WindowState = WindowState.Normal;
                (window.Width, window.Height) = (w, h);
                foreach (var (view, setup) in new (string, Action)[]
                {
                    ("all", () => live.AudioFilter = "All"),
                    ("muted", () => live.AudioFilter = "Muted"),
                    ("scrolled", () =>
                    {
                        live.AudioFilter = "All";
                        foreach (var v in Walk(window).OfType<ScrollViewer>().Where(v => v.IsVisible && v.ScrollableHeight > 0)) v.ScrollToVerticalOffset(v.ScrollableHeight / 2);
                    }),
                })
                {
                    setup();
                    await Settle();
                    await Task.Delay(300);
                    var name = $"{(dark ? "dark" : "light")} {w}x{h} {view}";
                    foreach (var f in Check(window, name).Distinct())
                    {
                        report.AppendLine($"[{f.Kind}] {name}: {f.Where}\n    {f.Detail}");
                        total++;
                    }
                    Save(window, Path.Combine(folder, name + ".png"));
                }
                foreach (var v in Walk(window).OfType<ScrollViewer>()) v.ScrollToHome();
            }
        }
        pulse.Stop();
        var drawn = live.AudioItems.Count(r => r.OnScreen);
        report.Insert(0, $"Cuetra Live audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {total} findings. {drawn} of {live.AudioItems.Count} inputs on screen at the end.\n\n");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    static void SaveElement(FrameworkElement el, string back, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(el);
        var m = el.Margin;
        var size = new Size(el.ActualWidth + m.Left + m.Right, el.ActualHeight + m.Top + m.Bottom);
        var bmp = new RenderTargetBitmap((int)(size.Width * dpi.DpiScaleX), (int)(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            dc.DrawRectangle((Brush)new BrushConverter().ConvertFromString(back)!, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None }, null, new Rect(m.Left, m.Top, el.ActualWidth, el.ActualHeight));
        }
        bmp.Render(picture);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }

    /// <summary>
    /// The GIF player, checked on a two-frame GIF made here: both frames come back, in order, each
    /// with its delay. A line in the report; "[ANIMATION]" when it fails.
    /// </summary>
    static async Task<string> AnimatedEmoteCheck()
    {
        try
        {
            var enc = new System.Windows.Media.Imaging.GifBitmapEncoder();
            foreach (var c in new[] { System.Windows.Media.Colors.Red, System.Windows.Media.Colors.Blue })
            {
                var px = Enumerable.Repeat(new byte[] { c.B, c.G, c.R, 255 }, 16 * 16).SelectMany(b => b).ToArray();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(16, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 64)));
            }
            using var ms = new MemoryStream();
            enc.Save(ms);
            var anim = await AnimatedImage.UnpackAsync(ms.ToArray());   // on the unpacking thread, shown here
            if (anim is null || anim.KeyFrames.Count != 2) return $"[ANIMATION] A two-frame GIF gave {anim?.KeyFrames.Count ?? 0} frames.";
            var second = (System.Windows.Media.Imaging.BitmapSource)anim.KeyFrames[1].Value;
            var pixel = new byte[4];
            second.CopyPixels(new System.Windows.Int32Rect(8, 8, 1, 1), pixel, 4, 0);
            // A big animated emote, like many on BTTV and 7TV: 60 frames at 112 pixels.
            var big = new System.Windows.Media.Imaging.GifBitmapEncoder();
            for (var f = 0; f < 60; f++)
            {
                var px = new byte[112 * 112 * 4];
                for (var i = 0; i < px.Length; i += 4) { px[i] = (byte)(i / 4 % 112 * 2); px[i + 1] = (byte)(f * 4); px[i + 2] = (byte)(i / 448); px[i + 3] = 255; }
                big.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(112, 112, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 448)));
            }
            using var bigMs = new MemoryStream();
            big.Save(bigMs);
            var bigBytes = bigMs.ToArray();
            // The window's thread must stay free while it unpacks: count how long it went without a turn.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var unpacking = AnimatedImage.UnpackAsync(bigBytes);
            var longestGap = 0.0; var last = clock.Elapsed.TotalMilliseconds;
            while (!unpacking.IsCompleted)
            {
                await Dispatcher.Yield(DispatcherPriority.Input);
                var at = clock.Elapsed.TotalMilliseconds; longestGap = Math.Max(longestGap, at - last); last = at;
            }
            var bigAnim = await unpacking;
            var timing = $" Unpacking a 60-frame emote took {clock.Elapsed.TotalMilliseconds:0} ms ({bigAnim?.KeyFrames.Count ?? 0} frames); the window's thread was never held up more than {longestGap:0} ms.";
            return pixel[0] > 200 && pixel[2] < 50 ? $"Animated emotes: a two-frame GIF plays both frames over {anim.Duration.TimeSpan.TotalMilliseconds} ms." + timing
                : $"[ANIMATION] The second frame drew the wrong color (B{pixel[0]} R{pixel[2]}).";
        }
        catch (Exception ex) { return "[ANIMATION] " + ex.Message; }
    }

    static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
        }
    }

    static void Save(Window window, string path)
    {
        if (window.Content is not FrameworkElement root || root.ActualWidth < 1) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // The title bar and rail show the window's own background through the content, so paint it first;
        // without it they come out see-through (black in most viewers) instead of what is on screen.
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        bmp.Render(back);
        bmp.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        png.Save(f);
    }

    // ------------------------------------------------------------------ the checks

    sealed record Text(FrameworkElement El, string Value, Rect Box, bool Icon);

    static List<Finding> Check(Visual root, string page)
    {
        var findings = new List<Finding>();
        var texts = new List<Text>();
        var top = root is ContextMenu ? (Visual)root : root;
        var primaries = new List<string>();
        var offScale = new SortedDictionary<double, List<string>>();   // words off the type scale, by size: one line each
        var accent = (Application.Current?.TryFindResource("AccentBrush") as SolidColorBrush)?.Color;
        var controls = new List<(FrameworkElement El, Rect Box)>();
        foreach (var el in Walk(root).OfType<FrameworkElement>())
        {
            if (!el.IsVisible || el.ActualWidth < 1 || el.ActualHeight < 1) continue;
            if (el is ButtonBase or TextBox or ComboBox && el.IsHitTestVisible && Bounds(el, top, out var hit)) controls.Add((el, hit));
            // A sideways scroll bar under a row of choices or a form: things should wrap or shrink.
            // Tables and text boxes may scroll sideways; nothing else should.
            if (el is ScrollBar { Orientation: Orientation.Horizontal } bar && el.IsVisible && el.ActualHeight > 0
                && !Ancestors(bar).Any(a => a is DataGrid or TextBox or ICSharpCode.AvalonEdit.TextEditor))
            {
                findings.Add(new("SIDEWAYS SCROLL", Describe(bar, Ancestors(bar).OfType<FrameworkElement>().FirstOrDefault(a => a is ItemsControl or ScrollViewer)?.GetType().Name ?? "scroll bar"),
                    "a sideways scroll bar shows: the content is wider than its panel. Wrap it or let it shrink."));
                continue;
            }
            // A control sliced off by the panel or table cell it sits in (scrolling away does not count).
            if (el is ButtonBase or TextBox or ComboBox && el.Name != "PART_FillerColumnHeader" && el is not DataGridColumnHeader { Content: null or "" } && Sliced(el, top) is { } cut)
                findings.Add(new("CLIPPED", Describe(el, (el as ContentControl)?.Content as string ?? Label(el)), cut));
            // Click targets (docs/design/apple-hig): big enough to hit, shown when the keyboard is on
            // them, named for a screen reader, and only one in the accent color per screen.
            if (el is ButtonBase or ComboBox && IsTarget(el))
            {
                var name = (el as ContentControl)?.Content as string ?? Words(el) ?? Label(el);
                if (Bounds(el, top, out var whole) && whole.Width >= el.ActualWidth - 1 && whole.Height >= el.ActualHeight - 1)
                {
                    if (DesignRules.Target(el.ActualWidth, el.ActualHeight) is { } small)
                        findings.Add(new("SMALL TARGET", Describe(el, name), small));
                    if (el is Button { IsEnabled: true } b && accent is { } ac && Solid(b.Background, 1) is { A: 255 } bg
                        && (bg.R, bg.G, bg.B) == (ac.R, ac.G, ac.B) && !Faded(b))
                        primaries.Add(name);
                }
                if (el is Control { Focusable: true, IsTabStop: true, IsEnabled: true } c && !HasFocusCue(c))
                    findings.Add(new("NO FOCUS RING", Describe(el, name), "nothing shows when the keyboard is on it. Give it FocusVisualStyle=\"{StaticResource FocusRing}\" or a focus trigger."));
                if (Unnamed(el))
                    findings.Add(new("NO NAME", Describe(el, name), "it has no words, name or tooltip, so a screen reader cannot say what it is. Set AutomationProperties.Name."));
            }
            // Switches: the knob has to stand out from its track, on and off (WCAG: 3:1 for controls).
            if (el is System.Windows.Shapes.Ellipse { Name: "Knob" } knob)
            {
                // The track is the knob's sibling, drawn under it; the page shows through a clear track.
                // A switch that is on fades its colored track ("OnTrack") in over the outline.
                var tracks = (VisualTreeHelper.GetParent(knob) as Panel)?.Children.OfType<Border>().ToList();
                var trackBorder = tracks?.FirstOrDefault(b => b.Name == "OnTrack" && b.Opacity > 0.5) ?? tracks?.FirstOrDefault(b => b.Name == "Track");
                var under = trackBorder is not null && Solid(trackBorder.Background, 1) is { A: > 0 } tb ? tb : (Color?)null;
                var pageColor = Behind(knob);
                Color? trackColor = under is { } u && pageColor is { } pg ? Over(u, pg) : under ?? pageColor;
                if (Solid(knob.Fill, Opacity(knob)) is { } kc && trackColor is { } track)
                {
                    var ratio = Contrast(Over(kc, track), track);
                    var on = (knob.TemplatedParent as ToggleButton)?.IsChecked == true;
                    if (ratio < 3)
                        findings.Add(new("SWITCH", $"a switch that is {(on ? "on" : "off")} ({Describe(knob.TemplatedParent as FrameworkElement ?? knob, (knob.TemplatedParent as ContentControl)?.Content?.ToString() ?? "")})",
                            $"knob {Hex(kc)} on track {Hex(track)} is {ratio:0.00}:1, needs 3:1"));
                }
                continue;
            }
            string? value; Brush? fg; FontFamily family; double size; FontWeight weight;
            switch (el)
            {
                case TextBlock tb when !string.IsNullOrWhiteSpace(tb.Text):
                    (value, fg, family, size, weight) = (tb.Text, tb.Foreground, tb.FontFamily, tb.FontSize, tb.FontWeight); break;
                case TextBox tx when !string.IsNullOrWhiteSpace(tx.Text):
                    (value, fg, family, size, weight) = (tx.Text, tx.Foreground, tx.FontFamily, tx.FontSize, tx.FontWeight); break;
                default: continue;
            }
            var icon = IsIconFont(family);
            var where = Describe(el, value);
            // Words use the type scale, faded or not. Icons size to their button.
            if (!icon && DesignRules.TextSize(size) is not null)
            {
                var size2 = Math.Round(size, 2);
                if (!offScale.TryGetValue(size2, out var list)) offScale[size2] = list = new List<string>();
                list.Add((value.Length > 30 ? value[..30] + "..." : value).Replace("\n", " "));
            }
            if (!el.IsEnabled || Faded(el)) continue;          // turned-off controls are meant to look faded

            // Contrast against what is painted behind it.
            if (Solid(fg, Opacity(el)) is { } front && Behind(el) is { } back)
            {
                var ratio = Contrast(Over(front, back), back);
                var large = size >= 24 || (size >= 18.66 && weight.ToOpenTypeWeight() >= 600);
                var need = icon || large ? 3.0 : 4.5;
                if (ratio < need)
                    findings.Add(new(ratio < 3 ? "UNREADABLE" : "LOW CONTRAST", where, $"{ratio:0.00}:1, needs {need}:1. Text {Hex(front)} on {Hex(back)}"));
            }
            else if (fg is not SolidColorBrush) findings.Add(new("CHECK", where, "the text color is not a plain color, so it could not be checked"));

            if (!Bounds(el, top, out var box)) continue;
            // Cut off: one line, no ellipsis, wider than the room it has.
            if (el is TextBlock t && t.TextWrapping == TextWrapping.NoWrap && !icon)
            {
                var width = Measure(t);
                // Inside a Viewbox the box on screen is scaled; compare in the text's own size.
                var scale = Ancestors(t).OfType<Viewbox>().Any() && t.ActualWidth > 0 ? Math.Max(1, t.ActualWidth / Math.Max(1, box.Width)) : 1;
                var own = box.Width * scale;
                var room = Math.Min(t.ActualWidth, own);   // a cell or panel may clip it narrower than itself
                // With an ellipsis the text shortens itself to its own width; it is still cut when something
                // narrower (a cell, a panel) clips it, because then the ... never shows.
                var chopped = t.TextTrimming == TextTrimming.None ? width > room + 1.5 : t.ActualWidth > own + 1.5 && width > own + 1.5;
                if (chopped)
                    findings.Add(new("CUT OFF", where, $"needs {width:0} px, shows {room:0} px, with no ... to say there is more"));
                // Back to its size on screen, where it can overlap other things.
                box = new Rect(box.X + Align(t, width) / scale, box.Y, Math.Min(width, own) / scale, box.Height);
            }
            texts.Add(new Text(el, value, box, icon));
        }

        // Text drawn over other text or an icon.
        for (var i = 0; i < texts.Count; i++)
            for (var j = i + 1; j < texts.Count; j++)
            {
                var (a, b) = (texts[i], texts[j]);
                var overlap = Rect.Intersect(Inset(a.Box), Inset(b.Box));
                if (overlap.IsEmpty || overlap.Width * overlap.Height < 6) continue;
                if (IsAncestor(a.El, b.El) || IsAncestor(b.El, a.El)) continue;
                findings.Add(new("OVERLAP", Describe(a.El, a.Value), $"is drawn over {Describe(b.El, b.Value)}"));
            }
        // A control drawn over another, like a bar of buttons sliding over a button when the panel gets short.
        // Controls inside one another (a button in a list row) are fine.
        for (var i = 0; i < controls.Count; i++)
            for (var j = i + 1; j < controls.Count; j++)
            {
                var (a, b) = (controls[i], controls[j]);
                var overlap = Rect.Intersect(Inset(a.Box), Inset(b.Box));
                if (overlap.IsEmpty || overlap.Width < 3 || overlap.Height < 3) continue;
                if (IsAncestor(a.El, b.El) || IsAncestor(b.El, a.El)) continue;
                if (Within(a.Box, b.Box) || Within(b.Box, a.Box)) continue;   // a small button set inside a row on purpose, like a fold arrow
                if (a.El.TemplatedParent is Control owner && owner == b.El.TemplatedParent) continue;   // parts of one control, like a combo box's button
                findings.Add(new("OVERLAP", Describe(a.El, (a.El as ContentControl)?.Content as string ?? Label(a.El)), $"covers {Describe(b.El, (b.El as ContentControl)?.Content as string ?? Label(b.El))}"));
            }
        // An icon and its words inside one control (button, box, menu line, switch) share a middle line.
        foreach (var group in texts.GroupBy(t => Owner(t.El)).Where(g => g.Key is not null))
        {
            var line = group.Where(t => t.Box.Height < 34).OrderBy(t => t.Box.X).ToList();
            // A card (title over description beside an icon) centers on the whole block: not one line.
            var all = group.ToList();
            // A control scrolled half out of view shows only some of its words: judge it when it is all on screen.
            if (group.Key is FrameworkElement owner && Bounds(owner, top, out var shown) && shown.Height < owner.ActualHeight - 1) continue;
            if (all.Any(x => all.Any(y => x != y && x.Box.Left < y.Box.Right - 1 && y.Box.Left < x.Box.Right - 1))) continue;
            for (var i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                if (b.Box.X < a.Box.Right - 1) continue;           // stacked, not side by side
                var gap = Math.Abs((a.Box.Top + a.Box.Bottom) / 2 - (b.Box.Top + b.Box.Bottom) / 2);
                if (gap > 2.5)
                    findings.Add(new("MISALIGNED", Describe(a.El, a.Value), $"sits {gap:0.0} px off the middle of {Describe(b.El, b.Value)}"));
            }
        }
        foreach (var (px, words) in offScale)
        {
            var examples = string.Join(", ", words.Distinct().Take(5).Select(w => $"\"{w}\""));
            findings.Add(new(px < DesignRules.SmallestText ? "TINY TEXT" : "TEXT SIZE", $"{words.Count} {(words.Count == 1 ? "piece" : "pieces")} of text at {px:0.##} px",
                $"{DesignRules.TextSize(px)} For example {examples}."));
        }
        if (DesignRules.PrimaryButtons(primaries) is { } many)
            findings.Add(new("TWO PRIMARY", "accent buttons", many));
        return findings;
    }

    static bool IsIconFont(FontFamily family) =>
        family.Source.Contains("Segoe Fluent", StringComparison.OrdinalIgnoreCase) || family.Source.Contains("MDL2", StringComparison.OrdinalIgnoreCase);

    /// <summary>A control people click on its own. The parts inside a scroll bar, a drop-down, a slider or a tree's arrow belong to that control.</summary>
    static bool IsTarget(FrameworkElement el) =>
        el.Name != "PART_FillerColumnHeader"
        && el.TemplatedParent is not (ComboBox or ScrollBar or Slider or Expander or TreeViewItem or DatePicker)
        && !Ancestors(el).Any(a => a is ScrollBar);

    /// <summary>Something shows when the keyboard is on it: a focus style, or a trigger in its style or template.</summary>
    static bool HasFocusCue(Control c)
    {
        if (c.FocusVisualStyle is not null) return true;
        for (var s = c.Style; s is not null; s = s.BasedOn)
            if (FocusTrigger(s.Triggers)) return true;
        return c.Template is { } t && FocusTrigger(t.Triggers);

        static bool FocusTrigger(TriggerCollection triggers) => triggers.Any(t => t switch
        {
            System.Windows.Trigger tr => IsFocus(tr.Property),
            MultiTrigger mt => mt.Conditions.Any(x => IsFocus(x.Property)),
            _ => false,
        });
        static bool IsFocus(DependencyProperty? p) => p is not null && (p.Name.Contains("KeyboardFocus", StringComparison.Ordinal) || p.Name == "IsFocused");
    }

    /// <summary>The first words shown inside a control, for naming it in the report.</summary>
    static string? Words(FrameworkElement el) =>
        Walk(el).OfType<TextBlock>().FirstOrDefault(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text) && !IsIconFont(t.FontFamily))?.Text;

    /// <summary>No words, no accessible name, no label pointing at it and no tooltip: a screen reader has nothing to say.</summary>
    static bool Unnamed(FrameworkElement el)
    {
        if (!string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(el))) return false;
        if (System.Windows.Automation.AutomationProperties.GetLabeledBy(el) is not null || el.ToolTip is not null) return false;
        if (el is ComboBox || el is ContentControl { Content: string s } && s.Trim().Length > 0) return false;
        return !Walk(el).OfType<TextBlock>().Any(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text) && !IsIconFont(t.FontFamily));
    }

    static Control? Owner(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is TextBox or ButtonBase or ComboBox or MenuItem) return (Control)d;
            if (d is ListBoxItem or DataGridCell or ContentPresenter { Name: "PART_Content" }) return null;
        }
        return null;
    }

    /// <summary>Line boxes include space above and below the letters; only ink touching counts.</summary>
    static bool Within(Rect inner, Rect outer) => inner.Left >= outer.Left - 1 && inner.Right <= outer.Right + 1 && inner.Top >= outer.Top - 1 && inner.Bottom <= outer.Bottom + 1;

    static Rect Inset(Rect r) => new(r.X + 1, r.Y + r.Height * 0.2, Math.Max(0, r.Width - 2), Math.Max(0, r.Height * 0.6));

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            yield return d;
            if (d is not Visual and not System.Windows.Media.Media3D.Visual3D) continue;
            for (var i = VisualTreeHelper.GetChildrenCount(d) - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }

    static bool Faded(FrameworkElement el)
    {
        for (DependencyObject? d = el; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement u && u.Opacity < 0.4) return true;
        return false;
    }

    static double Opacity(FrameworkElement el)
    {
        var o = 1.0;
        for (DependencyObject? d = el; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement u) o *= u.Opacity;
        return o;
    }

    /// <summary>The color behind an element: the painted backgrounds above it in the tree, mixed down to the first solid one.</summary>
    static Color? Behind(FrameworkElement el)
    {
        var layers = new List<Color>();
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
        {
            var brush = d switch
            {
                Border b => b.Background,
                Panel p => p.Background,
                Window w => w.Background,
                Control c when d is Popup or ToolTip => c.Background,
                _ => null,
            };
            if (brush is null) continue;
            if (Solid(brush, 1) is not { } c2) return null;   // a picture or effect: cannot tell
            if (c2.A == 0) continue;
            layers.Add(c2);
            if (c2.A == 255) break;
        }
        if (layers.Count == 0) return null;
        var result = Color.FromRgb(layers[^1].R, layers[^1].G, layers[^1].B);
        for (var i = layers.Count - 2; i >= 0; i--) result = Over(layers[i], result);
        return result;
    }

    static Color? Solid(Brush? brush, double opacity)
    {
        switch (brush)
        {
            case SolidColorBrush s:
                var c = s.Color;
                return Color.FromArgb((byte)Math.Round(c.A * s.Opacity * opacity), c.R, c.G, c.B);
            case GradientBrush g when g.GradientStops.Count > 0:
                var (a, r, gr, b) = (g.GradientStops.Average(x => x.Color.A), g.GradientStops.Average(x => x.Color.R), g.GradientStops.Average(x => x.Color.G), g.GradientStops.Average(x => x.Color.B));
                return Color.FromArgb((byte)(a * g.Opacity * opacity), (byte)r, (byte)gr, (byte)b);
            default: return null;
        }
    }

    static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double Ch(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        var (x, y) = (L(a), L(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    static double Measure(TextBlock t)
    {
        var ft = new FormattedText(t.Text, System.Globalization.CultureInfo.CurrentUICulture, t.FlowDirection,
            new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, null,
            TextOptions.GetTextFormattingMode(t), VisualTreeHelper.GetDpi(t).PixelsPerDip);   // measured the way it is drawn, or whole-pixel text looks cut off
        return ft.WidthIncludingTrailingWhitespace + t.Padding.Left + t.Padding.Right;
    }

    static double Align(TextBlock t, double width) => t.TextAlignment switch
    {
        TextAlignment.Center => Math.Max(0, (t.ActualWidth - width) / 2),
        TextAlignment.Right => Math.Max(0, t.ActualWidth - width),
        _ => 0,
    };

    /// <summary>Where it is in the window, cut to what its scroll viewers actually show. False when none of it shows.</summary>
    static bool Bounds(FrameworkElement el, Visual top, out Rect box)
    {
        box = Rect.Empty;
        try
        {
            box = el.TransformToAncestor(top).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            // Cut to every clip on the way up: scroll views, ClipToBounds, and WPF's layout clip
            // (a panel too small for its content shows only its own slot).
            for (DependencyObject? d = el; d is Visual v && d != top; d = VisualTreeHelper.GetParent(d))
            {
                var toTop = v.TransformToAncestor(top);
                if (d is FrameworkElement fe && LayoutClip(fe) is { } layout)
                    box.Intersect(toTop.TransformBounds(layout.Bounds));
                if (d is ScrollContentPresenter || (d is UIElement { ClipToBounds: true }))
                    box.Intersect(toTop.TransformBounds(new Rect(0, 0, ((FrameworkElement)d).ActualWidth, ((FrameworkElement)d).ActualHeight)));
                if (VisualTreeHelper.GetClip(v) is { } clip)
                    box.Intersect(toTop.TransformBounds(clip.Bounds));
                if (box.IsEmpty) return false;
            }
            return !box.IsEmpty && box.Width > 1 && box.Height > 1;
        }
        catch (InvalidOperationException) { return false; }
    }

    static readonly System.Reflection.MethodInfo? LayoutClipMethod =
        typeof(FrameworkElement).GetMethod("GetLayoutClip", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, new[] { typeof(Size) });

    /// <summary>The clip WPF applies when an element is bigger than the room its panel gave it. Not public, so read by reflection: this is a test tool.</summary>
    static Geometry? LayoutClip(FrameworkElement fe)
    {
        var slot = LayoutInformation.GetLayoutSlot(fe);
        if (slot.IsEmpty || LayoutClipMethod is null) return null;
        try { return LayoutClipMethod.Invoke(fe, new object[] { slot.Size }) as Geometry; }
        catch { return null; }
    }

        /// <summary>What part of a control its parents cut off, not counting scroll views; null when it shows whole.</summary>
    static string? Sliced(FrameworkElement el, Visual top)
    {
        try
        {
            // Measure the control's inside: a switch can fit its cell while what it draws spills out and is cut.
            var inner = VisualTreeHelper.GetChildrenCount(el) > 0 && VisualTreeHelper.GetChild(el, 0) is FrameworkElement r && r.ActualWidth > 0 ? r : el;
            var full = inner.TransformToAncestor(top).TransformBounds(new Rect(0, 0, Math.Max(inner.ActualWidth, inner.DesiredSize.Width - inner.Margin.Left - inner.Margin.Right), inner.ActualHeight));
            var box = full;
            for (DependencyObject? d = inner; d is Visual v && d != top; d = VisualTreeHelper.GetParent(d))
            {
                if (d is ScrollContentPresenter or ScrollViewer or VirtualizingPanel) break;   // scrolled out of view is fine
                var toTop = v.TransformToAncestor(top);
                if (d is FrameworkElement fe && LayoutClip(fe) is { } layout) box.Intersect(toTop.TransformBounds(layout.Bounds));
                if (d is FrameworkElement { ClipToBounds: true } c) box.Intersect(toTop.TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight)));
                if (VisualTreeHelper.GetClip(v) is { } clip) box.Intersect(toTop.TransformBounds(clip.Bounds));
                // Wholly hidden, or only touching the edge: another check's business.
                if (box.IsEmpty || box.Width < 0.5 || box.Height < 0.5) return null;
            }
            var w = full.Width - box.Width;
            var h = full.Height - box.Height;
            return w > 1.5 || h > 1.5 ? $"{w:0} px of its width and {h:0} px of its height are cut off by what it sits in" : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    static IEnumerable<DependencyObject> Ancestors(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p is not null; p = VisualTreeHelper.GetParent(p)) yield return p;
    }

    static bool IsAncestor(DependencyObject a, DependencyObject b)
    {
        for (var d = VisualTreeHelper.GetParent(b); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d == a) return true;
        return false;
    }

    /// <summary>A control with no text of its own named by its accessible name or tooltip, so a report line says which one.</summary>
    static string Label(FrameworkElement el)
    {
        var name = System.Windows.Automation.AutomationProperties.GetName(el);
        if (!string.IsNullOrWhiteSpace(name)) return $"{el.GetType().Name}: {name}";
        if (el.ToolTip is string tip && tip.Length > 0) return $"{el.GetType().Name}: {tip}";
        if (el is TextBox { Tag: string hint } && hint.Length > 0) return $"{el.GetType().Name}: {hint}";
        return el.GetType().Name;
    }

    static string Describe(FrameworkElement el, string text)
    {
        var path = new List<string>();
        for (DependencyObject? d = el; d is not null && path.Count < 5; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement f && (f.Name.Length > 0 || f is Button or ListBoxItem or DataGridCell or MenuItem or TextBox or ComboBox or CheckBox))
                path.Add(f.Name.Length > 0 ? $"{f.GetType().Name}#{f.Name}" : f.GetType().Name);
        var clean = text.Length > 50 ? text[..50] + "..." : text;
        return $"\"{clean.Replace("\n", " ")}\" ({el.GetType().Name}{(path.Count > 0 ? " in " + string.Join(" < ", path) : "")})";
    }
}
