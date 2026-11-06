using Cuetra.Core.Hosting;
using Cuetra.Core.Timers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The desktop view models, driven without any UI.</summary>
public class PresentationTests
{
    internal sealed class FakeShell : IShellServices
    {
        public List<string> Opened { get; } = new();
        public List<Action> Tickers { get; } = new();
        public void Post(Action action) { lock (this) action(); }
        public void OpenFolder(string path) => Opened.Add(path);
        public void OpenUrl(string url) => Opened.Add(url);
        public void OpenFile(string path) => Opened.Add(path);
        public void CopyText(string text) => Clipboard = text;
        public IDisposable Every(TimeSpan interval, Action action) { Tickers.Add(action); return new Nothing(); }
        public List<string> Windows { get; } = new();
        public string? NextSavePath { get; set; }
        public string? NextOpenPath { get; set; }
        public string? Clipboard { get; set; }
        public void ShowWindow(PageViewModel page, string title, double width, double height) => Windows.Add(title);
        public string? PickOpenFile(string title, string filter) => NextOpenPath;
        public string? PickSaveFile(string title, string filter, string suggestedName) => NextSavePath;
        public string? ReadClipboardText() => Clipboard;
        public List<DialogViewModel> Dialogs { get; } = new();

        /// <summary>What the "user" does in the next dialogs, in order. Without one, the dialog is cancelled.</summary>
        public Queue<Action<DialogViewModel>> Answers { get; } = new();

        public void ShowDialog(DialogViewModel dialog)
        {
            Dialogs.Add(dialog);
            if (Answers.TryDequeue(out var answer)) answer(dialog);
            else dialog.Cancel.Execute(null);
        }
        sealed class Nothing : IDisposable { public void Dispose() { } }
    }

    internal static async Task Until(Func<bool> condition)
    {
        // Background work posts into collections while the test reads them; a read that collides is retried.
        bool Check() { try { return condition(); } catch (InvalidOperationException) { return false; } }
        for (var i = 0; i < 250 && !Check(); i++) await Task.Delay(20);
        Assert.True(Check(), "condition not met in time");
    }

    internal static async Task<(AppSession Session, ShellViewModel Shell, FakeShell Ui, TempUserData Data)> Open()
    {
        var d = new TempUserData();
        var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var ui = new FakeShell();
        await Task.Yield();
        return (session, new ShellViewModel(session, ui), ui, d);
    }

    [Fact]
    public async Task Sidebar_has_groups_with_hub_pages()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.Equal(new[] { "Home", "Recipes & Queues", "Commands", "Platforms", "Services", "Viewers" }, shell.Nav.Select(n => n.Title));
            var recipes = shell.Nav.Single(n => n.Title == "Recipes & Queues");
            Assert.Equal(new[] { "Recipes", "Queues", "Run History", "Simulate" }, recipes.Children.Select(c => c.Title));
            Assert.Equal(new[] { "Timers", "First Words", "Currencies", "Console" }, shell.Nav.Single(n => n.Title == "Services").Children.Select(c => c.Title));

            shell.Navigate.Execute(recipes);
            Assert.True(recipes.IsExpanded);
            var hub = Assert.IsType<HubViewModel>(shell.Current);
            Assert.Equal(4, hub.Items.Count);

            shell.Navigate.Execute(recipes); // clicking an open group folds it
            Assert.False(recipes.IsExpanded);

            var timers = shell.Nav.Single(n => n.Title == "Services").Children.Single(c => c.Title == "Timers");
            shell.Navigate.Execute(timers);
            Assert.IsType<TimersViewModel>(shell.Current);
            Assert.True(timers.IsSelected);
            Assert.True(shell.Nav.Single(n => n.Title == "Services").IsExpanded);
            Assert.False(shell.Nav[0].IsSelected);
        }
    }

    [Fact]
    public async Task Chat_and_activity_open_in_their_own_windows()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            shell.OpenChat.Execute(null);
            shell.OpenActivity.Execute(null);
            Assert.Equal(new[] { "Cuetra Chat", "Cuetra Activity" }, ui.Windows);
            Assert.Same(shell.Home, shell.Current); // the main window stays where it was

            shell.Chat.Simulate = true;
            shell.Chat.SimulateAs = "Viewer";
            shell.Chat.Draft = "!hello";
            shell.Chat.Send.Execute(null);

            await Until(() => shell.Chat.Messages.Any(m => m.IsSelf && m.Text == "Hi Viewer, welcome in!"));
            Assert.Equal("", shell.Chat.Draft);
            await Until(() => shell.Activity.Visible.Any(r => r.Headline.Contains("Done Say hello")));
            var done = shell.Activity.Visible.First(r => r.Headline.Contains("Done Say hello"));
            Assert.Equal("Recipe finished", done.Kind);
            Assert.Equal("Recipes", done.Group);
        }
    }

    [Fact]
    public async Task Sending_for_real_without_a_connection_explains_what_to_do()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            shell.Chat.Draft = "hello chat";
            shell.Chat.Send.Execute(null);
            await Until(() => shell.Chat.Error is not null);
            Assert.Contains("Not connected", shell.Chat.Error);
            Assert.Equal("hello chat", shell.Chat.Draft);
            Assert.Equal("Not connected", shell.ConnectionText);
        }
    }

    [Fact]
    public async Task Recipes_page_shows_triggers_and_step_outline()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            Assert.Equal("(8)", page.Count);
            page.Selected = page.Items.Single(r => r.Id == "hydrate");

            var trigger = Assert.Single(page.Triggers);
            Assert.Equal("Command", trigger.Kind);
            Assert.Equal("!hydrate", trigger.What);

            // Like Streamer.bot: the If / else holds a True result and a False result line, each with its steps.
            Assert.Equal(new[] { "points.spend", "if", "", "chat.send", "", "chat.send" }, page.Steps.Select(s => s.Kind));
            Assert.Equal(new[] { 0, 0, 1, 2, 1, 2 }, page.Steps.Select(s => s.Depth));
            Assert.Equal(("True result", "(1)"), (page.Steps[2].Title, page.Steps[2].CountText));
            Assert.Equal(("False result", "else"), (page.Steps[4].Title, page.Steps[4].Branch));

            // They fold like folders: the If / else folds both, a result line folds its own steps.
            page.Steps[4].Toggle.Execute(null);
            Assert.Equal(5, page.Steps.Count);
            Assert.True(page.Steps[4].IsCollapsed);
            page.Steps[1].Toggle.Execute(null);
            Assert.Equal(new[] { "points.spend", "if" }, page.Steps.Select(s => s.Kind));
            page.Steps[1].Toggle.Execute(null);
            Assert.Equal(5, page.Steps.Count);   // the False result stays folded

            page.Filter = "!coin";
            Assert.Equal("coins", Assert.Single(page.Items).Id);
        }
    }

    [Fact]
    public async Task Toggling_a_recipe_saves_it_and_the_runtime_respects_it()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            shell.Recipes.Items.Single(r => r.Id == "hello").Enabled = false;
            Assert.Contains("\"enabled\": false", File.ReadAllText(Path.Combine(d.Paths.Recipes, "chat-commands.json")));
            Assert.False(session.Host.Runtime.Find("hello")!.Enabled);

            await session.Host.SimulateChatAsync("Viewer", "!hello");
            await session.Host.Runtime.DrainAsync();
            Assert.DoesNotContain(session.Host.Chat.History, m => m.IsSelf);
        }
    }

    [Fact]
    public async Task Test_button_runs_the_selected_recipe_simulated()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            shell.Recipes.Selected = shell.Recipes.Items.Single(r => r.Id == "coins");
            shell.Recipes.Test.Execute(null);
            await Until(() => shell.Recipes.LastResult?.Contains("ran 2 step(s)") == true);
        }
    }

    [Fact]
    public async Task Run_history_and_queues_update_live()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var history = (RunHistoryViewModel)shell.Nav.Single(n => n.Title == "Recipes & Queues").Children.Single(c => c.Title == "Run History").Page;
            var queues = (QueuesViewModel)shell.Nav.Single(n => n.Title == "Recipes & Queues").Children.Single(c => c.Title == "Queues").Page;

            await session.Host.SimulateChatAsync("Viewer", "!hello");
            await session.Host.Runtime.DrainAsync();

            await Until(() => history.Items.Any(r => r.Name == "Say hello" && r.State == "Completed"));
            Assert.True(history.Items.First(r => r.Name == "Say hello").Simulated);
            Assert.Contains(queues.Items, q => q.Name == "alerts" && q.Mode == "Blocking");
            await Until(() => queues.Items.Single(q => q.Name == "default").Completed >= 1);
        }
    }

    [Fact]
    public async Task Commands_page_lists_every_command()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = (CommandsViewModel)shell.Nav.Single(n => n.Title == "Commands").Page;
            Assert.Equal(new[] { "!brb", "!coins", "!hello", "!hydrate", "!top" }, page.Items.Select(c => c.Command));
            Assert.Equal("!hi", page.Items.Single(c => c.Command == "!hello").Aliases);
            Assert.Equal("moderator", page.Items.Single(c => c.Command == "!brb").Roles);

            page.OpenRecipe.Execute(page.Items.Single(c => c.Command == "!top"));
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Equal("top", shell.Recipes.Selected!.Id);
        }
    }

    [Fact]
    public async Task Timers_page_adds_starts_and_shows_live_time()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Timers;
            Assert.Contains(page.Items, t => t.Id == "brb");

            page.NewName = "Hydrate";
            page.NewLength = "soon";
            page.Add.Execute(null);
            Assert.Contains("not a length", page.Error);

            page.NewLength = "10m";
            page.Add.Execute(null);
            Assert.Null(page.Error);
            var row = page.Items.Single(t => t.Name == "Hydrate");
            Assert.Equal("10:00", row.Display);
            Assert.Equal("Countdown", row.Mode);

            page.Start.Execute(row);
            row = page.Items.Single(t => t.Name == "Hydrate");
            Assert.True(row.IsRunning);
            await Task.Delay(1100);
            foreach (var tick in ui.Tickers) tick();
            Assert.Equal("9:59", row.Display);

            page.Delete.Execute(row);
            Assert.DoesNotContain(page.Items, t => t.Name == "Hydrate");
            Assert.Null(session.Host.Timers.Get("hydrate"));
        }
    }

    [Fact]
    public async Task Currencies_and_viewers()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var currencies = (CurrenciesViewModel)shell.Nav.Single(n => n.Title == "Services").Children.Single(c => c.Title == "Currencies").Page;
            currencies.NewId = "gems";
            currencies.Add.Execute(null);
            Assert.Contains(currencies.Items, c => c.Id == "gems" && c.Name == "gems" && c.PluralName == "gems");
            currencies.NewId = "gems";
            currencies.Add.Execute(null);
            Assert.Contains("already", currencies.Error);

            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "1"), "cogCoins", 40, "test", "alice");
            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "2"), "cogCoins", 90, "test", "bob");
            var viewers = (ViewersViewModel)shell.Nav.Single(n => n.Title == "Viewers").Children.Single(c => c.Title == "Viewers").Page;
            Assert.Equal(new[] { "bob", "alice" }, viewers.Items.Select(v => v.Name));
            Assert.Contains("gems", viewers.Currencies);
            viewers.Filter = "ali";
            Assert.Equal("alice", Assert.Single(viewers.Items).Name);
        }
    }

    [Fact]
    public async Task Settings_restores_missing_starter_recipes()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Make.RemoveRecipe(d.Paths, "hello");
            session.Host.ReloadRecipes();
            Assert.Null(session.Host.Runtime.Find("hello"));

            shell.Settings.RestoreStarter.Execute(null);
            Assert.Equal("Added 1 starter recipe(s).", shell.Settings.Message);
            Assert.NotNull(session.Host.Runtime.Find("hello"));

            shell.Settings.DarkMode = false;
            Assert.False(shell.IsDark);
        }
    }

    [Fact]
    public async Task Activity_filter_by_run_id()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            await session.Host.SimulateChatAsync("Viewer", "!hello");
            await session.Host.Runtime.DrainAsync();
            await Until(() => shell.Activity.Visible.Any(r => r.Headline.Contains("Run Say hello")));

            var row = shell.Activity.Visible.First(r => r.Headline.Contains("Run Say hello"));
            shell.Activity.ShowRun.Execute(row);
            Assert.All(shell.Activity.Visible, r => Assert.Equal(row.RunId, r.RunId));
            Assert.True(shell.Activity.Visible.Count >= 2);
        }
    }
}
