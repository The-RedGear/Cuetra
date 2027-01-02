using Cuetra.Core.Hosting;
using Cuetra.Core.Timers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The desktop view models, driven without any UI.</summary>
public class PresentationTests
{
    [Fact]
    public async Task Connections_menu_and_sidebar_share_the_OBS_session()
    {
        var (session, shell, _, d) = await Open();
        using (d) await using (session)
        {
            shell.OpenConnections.Execute(null);
            var hub = Assert.IsType<ConnectionsOverviewPage>(shell.Current);
            var meld = hub.Card("Meld Studio").Target;
            Assert.Contains(meld, shell.Nav.Single(n => n.Title == "Connections").Children);
            shell.Go(meld);
            Assert.Same(session.Meld, shell.Current);
            var obs = hub.Card("OBS Studio").Target;
            Assert.Contains(obs, shell.Nav.Single(n => n.Title == "Connections").Children);
            shell.Go(obs);
            Assert.Same(session.Obs, shell.Current);
            Assert.Same(shell.Settings.Obs, shell.Current);
        }
    }

    [Fact]
    public async Task Viewer_profile_round_trips_by_identity_from_both_actions()
    {
        var (session, _, ui, d) = await Open();
        using (d) await using (session)
        {
            var page = new LeaderboardPage(session, ui);
            var row = new ViewerRow(1, "sam", "twitch", "42", 0);
            session.Host.Variables.SetViewer(new("twitch", "42"), "sam", "color", "blue");
            ui.Answers.Enqueue(dialog =>
            {
                var profile = Assert.IsType<ViewerProfileDialog>(dialog);
                Assert.Contains("color: blue", profile.Details);
                profile.Notes = "local";
                profile.Fields = "Pet: dog\npet: cat";
                profile.Ok.Execute(null);
                Assert.NotNull(profile.Error);
                profile.Fields = "Pet: dog";
                profile.Ok.Execute(null);
                Assert.True(profile.Accepted);
            });
            ViewerProfilePage.Menu(session, ui, new("twitch", "42"), "sam", null).Single(m => m.Header == "Notes and fields").Command!.Execute(null);
            ViewerProfilePage.Menu(session, ui, new("twitch", "42"), "new", null).Single(m => m.Header == "Notes and fields").Command!.Execute(null);
            var saved = Assert.IsType<ViewerProfileDialog>(ui.Dialogs.Last());
            Assert.Equal("local", saved.Notes);
            Assert.Equal("Pet: dog", saved.Fields);
            Assert.Empty(new ViewerProfileDialog(session, row with { Platform = "other" }).Notes);
        }
    }

    internal sealed class FakeShell : IShellServices
    {
        public List<string> Opened { get; } = new();
        public List<Action> Tickers { get; } = new();
        /// <summary>
        /// Runs posted work one action at a time, in order, like the window's thread. When another thread is already
        /// in here, this waits a moment for it, so a page reloads before the test's next click the way it does in the
        /// real window. If that thread is still busy, the action waits in line and runs as soon as it is done, the way
        /// BeginInvoke returns at once. Waiting for good could hang a test: the caller may hold a service's lock
        /// (the credits, a quote book) that the action running in here needs.
        /// </summary>
        public void Post(Action action)
        {
            _posted.Enqueue(action);
            RunPosted(PostWaits);
        }
        static readonly TimeSpan PostWaits = TimeSpan.FromSeconds(2);
        readonly System.Collections.Concurrent.ConcurrentQueue<Action> _posted = new();
        void RunPosted(TimeSpan wait = default)
        {
            // The check after letting go catches an action posted while this thread was finishing.
            while (!_posted.IsEmpty && Monitor.TryEnter(this, wait))
            {
                try { while (_posted.TryDequeue(out var next)) next(); }
                finally { Monitor.Exit(this); }
                wait = default;
            }
        }
        /// <summary>
        /// Reads view model state the way the real window does: never while a posted action is halfway
        /// through rebuilding a list. Posted work runs on background threads here, so a test that reads
        /// a list without this can see it cleared and not yet filled again.
        /// </summary>
        public T Read<T>(Func<T> read)
        {
            try { lock (this) return read(); }
            finally { RunPosted(); }   // work posted while this read held the window
        }
        /// <summary>
        /// Clicks or types into a page the way the window does: on its thread, never halfway through a reload.
        /// A page ignores edits while it reloads, which in the real window can not overlap with a click.
        /// </summary>
        public void Do(Action act) => Read(() => { act(); return true; });
        public void OpenFolder(string path) => Opened.Add(path);
        public void OpenUrl(string url) => Opened.Add(url);
        public void OpenFile(string path) => Opened.Add(path);
        public void CopyText(string text) => Clipboard = text;
        public IDisposable Every(TimeSpan interval, Action action) { Tickers.Add(action); return new Nothing(); }
        public List<string> Windows { get; } = new();
        public string? NextSavePath { get; set; }
        public string? NextOpenPath { get; set; }
        public string? Clipboard { get; set; }
        /// <summary>The page each window opened with, in order.</summary>
        public List<PageViewModel> WindowPages { get; } = new();
        public void ShowWindow(PageViewModel page, string title, double width, double height) { Windows.Add(title); WindowPages.Add(page); }
        /// <summary>What runs when each window closes, by title, for tests that close one.</summary>
        public Dictionary<string, Action> Closers { get; } = new();
        public bool ShowWindow(PageViewModel page, string title, double width, double height, Action closed)
        {
            if (Closers.ContainsKey(title)) return false;
            Windows.Add(title);
            WindowPages.Add(page);
            Closers[title] = () => { Closers.Remove(title); closed(); };
            return true;
        }
        public string? PickOpenFile(string title, string filter) => NextOpenPath;
        public string? NextFolderPath { get; set; }
        public string? PickFolder(string title) => NextFolderPath;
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

        // Background work posts into collections while the test reads them; a read that collides is retried.
        // Up to 20 seconds by the clock: a full test run starts many hosts at once, and a busy PC can take
        // more than a few seconds. A passing test stops waiting as soon as the condition holds.
        // The answer that ended the wait is the one that counts: asking again after it held can land in the
        // middle of a list being rebuilt on another thread and fail a test that had already passed.
    internal static Task Until(Func<bool> condition) => Wait.Until(condition);

    [Fact]
    public async Task Until_passes_on_the_check_that_held_even_if_the_next_one_would_not()
    {
        // A list rebuilt on another thread can be right on one read and empty on the next.
        var reads = 0;
        await Until(() => ++reads == 3);
        Assert.Equal(3, reads);
        reads = 0;
        WaitHere(() => ++reads == 3);
        Assert.Equal(3, reads);
    }

    /// <summary>
    /// Until, for code that cannot await, like a FakeShell dialog answer. It only sleeps, so it never
    /// needs the test's own scheduler to come back to it (blocking on Until can wait on itself).
    /// </summary>
    internal static void WaitHere(Func<bool> condition)
    {
        bool Check() { try { return condition(); } catch (InvalidOperationException) { return false; } }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool met;
        while (!(met = Check()) && clock.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(20);
        Assert.True(met, "condition not met in time");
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
    public async Task Kick_page_reads_with_just_a_channel_and_checks_what_you_type()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var kick = shell.Kick;
            session.Kick.BuiltInApp = null;   // a build without Cuetra's Kick app
            Assert.Equal("Off", kick.Status.Headline);
            Assert.Contains(kick.PageMenu(), m => m.Header == "Sign in to send");
            Assert.False(kick.CanSignIn);   // no Kick app at all
            Assert.Contains("not set up in this build", kick.AccountDetail);
            session.Kick.BuiltInApp = new Cuetra.Core.Net.OAuthApp("cuetra-kick", "s", true);
            Assert.True(kick.CanSignIn);   // with Cuetra's app: just press Sign in
            Assert.False(kick.UsesOwnApp);
            session.Kick.BuiltInApp = null;
            Assert.Equal("http://localhost:53140/callback", kick.RedirectUri);
            kick.CopyRedirect.Execute(null);
            Assert.Equal("http://localhost:53140/callback", ui.Clipboard);

            kick.Chatroom = "abc";
            kick.SaveSettings.Execute(null);
            Assert.Contains("The chat room is a number", kick.Error);
            kick.Chatroom = "123456";
            kick.AutoConnect = false;
            kick.SaveSettings.Execute(null);
            Assert.Equal((123456L, false), (session.Kick.Settings.ChatroomId, session.Kick.Settings.AutoConnect));

            kick.ClientId = " kick-client ";
            kick.Secret = "shh";
            kick.SaveApp.Execute(null);
            Assert.True(kick.CanSignIn);
            Assert.True(kick.UsesOwnApp);
            Assert.Equal("kick-client", session.Kick.Settings.ClientId);
            Assert.True(kick.HasSecret);
            var file = File.ReadAllText(Path.Combine(session.Host.Paths.Connections, "kick.json"));
            Assert.DoesNotContain("shh", file);
            Assert.Equal(123456L, session.Kick.Settings.ChatroomId);   // saving the app keeps the other settings
        }
    }

    [Fact]
    public async Task Rail_has_its_places_and_remembers_the_page_you_had_open()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.Equal(new[] { "Home", "Live", "Modes", "Recipes", "Commands", "Timers", "Controls", "Viewers", "Activities", "Rewards", "Moderation", "Overlays", "Voice", "Connections", "Dev tools", "Modded" }, shell.Nav.Select(n => n.Title));
            Assert.Equal(new[] { "Settings" }, shell.BottomNav.Select(n => n.Title));
            var recipes = shell.Nav.Single(n => n.Title == "Recipes");
            Assert.Equal(new[] { "Recipes", "Run History", "Queues", "Watchers" }, recipes.Children.Select(c => c.Title));
            string[] Pages(string place) => shell.Nav.Concat(shell.BottomNav).Single(n => n.Title == place).Children.Select(c => c.Title).ToArray();
            Assert.Equal(new[] { "Commands", "Quotes" }, Pages("Commands"));
            Assert.Empty(Pages("Timers"));
            Assert.Equal(new[] { "Stream Deck", "MIDI", "Voice control" }, Pages("Controls"));
            Assert.Equal(new[] { "Leaderboard", "Viewer Groups", "Watch time", "First Words" }, Pages("Viewers"));
            Assert.Equal(new[] { "Goals", "Polls", "Predictions", "Request lists", "Ads" }, Pages("Activities"));
            Assert.Equal(new[] { "Rewards", "Scenes", "Power Up Rewards", "Redemptions", "Redeem in chat", "Currencies" }, Pages("Rewards"));
            Assert.IsType<RewardsModesPage>(shell.Find("Scenes").Page);
            Assert.IsType<StreamModesPage>(shell.Find("Modes").Page);
            Assert.Equal(new[] { "Modes", "Tags" }, Pages("Modes"));
            Assert.IsType<TagsPage>(shell.Find("Tags").Page);
            Assert.Equal(new[] { "Spam filter", "Word filter" }, Pages("Moderation"));
            Assert.Equal(new[] { "Canvas", "Widgets" }, Pages("Overlays"));
            Assert.Equal(new[] { "Twitch", "YouTube", "Kick", "OBS Studio", "Streamlabs Desktop", "Meld Studio", "StreamElements", "Streamlabs tips", "Discord", "Lumia and IFTTT", "VTube Studio", "Voice services", "AI services", "AI apps" }, Pages("Connections"));
            Assert.Equal(new[] { "Webhooks", "WebSocket server", "HTTP server", "UDP server", "Custom WebSockets", "Console" }, Pages("Dev tools"));
            Assert.Equal(new[] { "Settings", "Chat settings", "About" }, Pages("Settings"));
            Assert.Same(session.Streamlabs, shell.ConnectionsPlace.Children.Single(n => n.Title == "Streamlabs Desktop").Page);

            // Connections come in groups (tested in NavigationTests).
            shell.OpenConnections.Execute(null);
            var overview = Assert.IsType<ConnectionsOverviewPage>(shell.Current);
            Assert.Contains("Where you stream", overview.Groups[0].Text);
            shell.Navigate.Execute(shell.LiveNode);

            // Live is one page: no list next to the rail.
            Assert.Same(shell.Live, shell.Current);
            Assert.False(shell.HasPlacePages);

            // A place opens its first page and shows its pages next to the rail.
            shell.Navigate.Execute(recipes);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.True(shell.HasPlacePages);
            Assert.Same(recipes, shell.Place);
            Assert.True(recipes.IsSelected);
            Assert.True(recipes.Children[0].IsSelected);

            // Going to another page in it, leaving, and coming back lands on that page again.
            var timers = recipes.Children.Single(c => c.Title == "Run History");
            shell.Navigate.Execute(timers);
            Assert.IsType<RunHistoryViewModel>(shell.Current);
            Assert.True(timers.IsSelected);
            Assert.False(recipes.Children[0].IsSelected);
            shell.Navigate.Execute(shell.LiveNode);
            Assert.False(recipes.IsSelected);
            shell.Navigate.Execute(recipes);
            Assert.IsType<RunHistoryViewModel>(shell.Current);
            Assert.True(timers.IsSelected && recipes.IsSelected);
        }
    }

    [Fact]
    public async Task Ctrl_K_finds_pages_actions_and_recipes()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var search = shell.Search;
            search.Open();
            Assert.True(search.IsOpen);
            Assert.Equal("", search.Query);
            Assert.DoesNotContain(search.Results, i => i.Kind == "Recipe"); // an empty box shows places and actions, not every recipe
            Assert.DoesNotContain(search.Results, i => i.Title == "Simulate");
            Assert.Equal(0, search.SelectedIndex);

            search.Query = "run hist";
            Assert.Equal("Run History", search.Results[0].Title);
            search.RunSelected.Execute(null);
            Assert.False(search.IsOpen);
            Assert.IsType<RunHistoryViewModel>(shell.Current);
            Assert.True(shell.Nav.Single(n => n.Title == "Recipes").IsSelected);

            // Initials and letters in order both find things.
            search.Open();
            search.Query = "rh";
            Assert.Equal("Run History", search.Results[0].Title);

            // Recipes are found by name and open selected.
            var recipe = shell.Recipes.Items.First();
            search.Query = recipe.Name;
            var hit = search.Results.First(i => i.Kind == "Recipe");
            search.RunItem.Execute(hit);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Same(recipe, shell.Recipes.Selected);

            // Arrow keys wrap, nonsense says so.
            search.Open();
            search.Query = "settings";
            var count = search.Results.Count;
            search.Previous.Execute(null);
            Assert.Equal(count - 1, search.SelectedIndex);
            search.Next.Execute(null);
            Assert.Equal(0, search.SelectedIndex);
            search.Query = "zzqqxx";
            Assert.Empty(search.Results);
            Assert.Equal("Nothing matches \"zzqqxx\".", search.NoResults);
            search.Close.Execute(null);
            Assert.False(search.IsOpen);

            // Actions run from it.
            search.Open();
            search.Query = "show activity";
            search.RunSelected.Execute(null);
            Assert.True(shell.ActivityOpen);
        }
    }

    [Theory]
    [InlineData("Run History", "run", 0)]
    [InlineData("Run History", "hist", 1)]
    [InlineData("Run History", "un hi", 2)]
    [InlineData("Run History", "rh", 3)]
    [InlineData("Run History", "rnhy", 4)]
    [InlineData("Run History", "xyz", -1)]
    public void Search_ranks_start_then_word_then_anywhere_then_initials_then_letters(string title, string query, int score) =>
        Assert.Equal(score, CommandPalette.Score(title, query));

    [Fact]
    public void Live_needs_a_connected_app_that_is_streaming()
    {
        Assert.Null(ShellViewModel.LiveState([]));
        Assert.Null(ShellViewModel.LiveState([(ConnectionPhase.Problem, "Live")]));
        Assert.Equal("Offline", ShellViewModel.LiveState([(ConnectionPhase.Connected, "Off")]));
        Assert.Equal("Live", ShellViewModel.LiveState([(ConnectionPhase.Connected, "Off"), (ConnectionPhase.Connected, "Live")]));
    }

    [Fact]
    public async Task Connections_menu_lists_only_what_you_use_and_opens_its_page()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var menu = shell.Connections;
            Assert.True(menu.IsEmpty);   // nothing signed in or added: nothing listed
            Assert.Equal("None", menu.Count);
            Assert.Equal("idle", menu.Level);
            Assert.Equal("Nothing connected yet", menu.Summary);
            Assert.Null(shell.LiveText);

            session.Meld.AddConnection(new ConnectionProfile { Name = "Meld Studio", Port = 1, AutoConnect = false }, null);
            Assert.Equal(new[] { "Meld Studio" }, menu.Items.Select(i => i.Title));
            Assert.True(menu.Items[0].ShowGroup);
            Assert.Equal("Stream apps", menu.Items[0].Group);
            Assert.Equal("0 of 1", menu.Count);
            Assert.Equal("warn", menu.Level);
            Assert.Equal("Not connected right now", menu.Items[0].Line);

            menu.IsOpen = true;
            menu.Open.Execute(menu.Items[0]);
            Assert.False(menu.IsOpen);
            Assert.Same(session.Meld, shell.Current);
            Assert.Null(shell.LiveText); // added but not connected: Cuetra cannot know

            menu.OpenAll.Execute(null);
            Assert.Equal("Connections", shell.Current?.Title);
        }
    }

    [Fact]
    public async Task Refresh_reconnects_only_what_is_switched_on()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var menu = shell.Connections;
            await menu.Refresh.ExecuteAsync();
            Assert.Equal("Nothing to refresh yet", menu.Note);

            session.Meld.AddConnection(new ConnectionProfile { Name = "Meld Studio", Port = 1, AutoConnect = false }, null);
            Assert.Empty(await shell.RefreshConnectionsAsync());   // added but switched off: left alone

            session.Obs.AddConnection(new ConnectionProfile { Name = "OBS Studio", Port = 1, AutoConnect = true }, null);
            Assert.Equal(new[] { "OBS Studio" }, await shell.RefreshConnectionsAsync());
            Assert.Equal(new[] { "OBS Studio", "Meld Studio" }, menu.Items.Select(i => i.Title));
            Assert.True(menu.Items[0].ShowGroup);
            Assert.False(menu.Items[1].ShowGroup);   // one heading per group
            await menu.Refresh.ExecuteAsync();
            Assert.StartsWith("Refreshed at", menu.Note);
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.StartsWith("Refreshed OBS Studio"));
        }
    }

    [Fact]
    public async Task Chat_opens_in_its_own_window_and_activity_in_the_drawer()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            shell.OpenChat.Execute(null);
            shell.OpenActivity.Execute(null);
            Assert.Equal(new[] { "Cuetra Chat" }, ui.Windows); // Activity is the drawer now, not a window
            Assert.True(shell.ActivityOpen);
            Assert.Same(shell.Home, shell.Current); // the main window stays where it was

            shell.Chat.Simulate = true;
            shell.Chat.SimulateAs = "Viewer";
            shell.Chat.Draft = "!hello";
            shell.Chat.Send.Execute(null);

            await Until(() => shell.Chat.Messages.Any(m => m.IsSelf && m.Text == "Hi Viewer, welcome in!"));
            Assert.Equal("", shell.Chat.Draft);
            // Read the row inside Until: Activity may still be adding rows, and a read that collides is retried.
            FeedItem? done = null;
            await Until(() => (done = shell.Activity.Visible.FirstOrDefault(r => r.Headline.Contains("Done Say hello"))) is not null);
            Assert.Equal("Recipe finished", done!.Kind);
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
            Assert.Equal("(10)", page.Count);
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
    public async Task History_replays_simulations_and_confirms_live_runs_and_clear()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = (RunHistoryViewModel)shell.Nav.Single(n => n.Title == "Recipes").Children.Single(c => c.Title == "Run History").Page;
            var runtime = session.Host.Runtime;
            await session.Host.SimulateChatAsync("Viewer", "!hello");
            await runtime.DrainAsync();
            var first = runtime.History.Recent().First();
            void Replay() => page.MenuFor(page.Items.First())!.Single(m => m.Header == "Requeue").Command!.Execute(null);
            Replay();
            await runtime.DrainAsync();
            Assert.Empty(ui.Dialogs);
            Assert.True(page.Items.First().Simulated);
            Assert.Equal(first.User, page.Items.First().User);
            Assert.NotEqual(first.RunId, page.Items.First().RunId);
            await runtime.RunAsync(first.RecipeId);
            var live = page.Items.First();
            Replay();
            Assert.Single(ui.Dialogs);
            Assert.Equal(live, page.Items.First());
            ui.Answers.Enqueue(dialog => dialog.Ok.Execute(null));
            Replay();
            await runtime.DrainAsync();
            Assert.NotEqual(live.RunId, page.Items.First().RunId);
            Assert.False(page.Items.First().Simulated);
            page.ClearHistory.Execute(null);
            Assert.NotEmpty(page.Items);
            ui.Answers.Enqueue(dialog => dialog.Ok.Execute(null));
            page.ClearHistory.Execute(null);
            Assert.Empty(page.Items);
            Assert.Empty(runtime.History.Recent());
            Assert.False(runtime.History.Requeue(first.RunId));
        }
    }

    [Fact]
    public async Task Run_history_and_queues_update_live()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var history = (RunHistoryViewModel)shell.Nav.Single(n => n.Title == "Recipes").Children.Single(c => c.Title == "Run History").Page;
            var queues = (QueuesViewModel)shell.Find("Queues").Page;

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
            var page = (CommandsViewModel)shell.Find("Commands").Page;
            Assert.Equal(new[] { "!addquote", "!brb", "!coins", "!hello", "!hydrate", "!quote", "!top" }, page.Items.Select(c => c.Command));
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

            string? firstTry = null;
            ui.Answers.Enqueue(dlg =>
            {
                var editor = (TimerEditorDialog)dlg;
                editor.Name = "Hydrate";
                editor.Length = "soon";
                editor.Ok.Execute(null);
                firstTry = editor.Error;
                editor.Length = "10m";
                editor.Ok.Execute(null);
            });
            page.ListMenu("timers.new")!.Click("Countdown");
            Assert.Contains("not a length", firstTry);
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

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));          // asks first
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
            var currencies = (CurrenciesViewModel)shell.Find("Currencies").Page;
            currencies.NewId = "gems";
            currencies.Add.Execute(null);
            Assert.Contains(currencies.Items, c => c.Id == "gems" && c.Name == "gems" && c.PluralName == "gems");
            currencies.NewId = "gems";
            currencies.Add.Execute(null);
            Assert.Contains("already", currencies.Error);

            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "1"), "cogCoins", 40, "test", "alice");
            session.Host.Points.Add(new Core.Points.ViewerKey("twitch", "2"), "cogCoins", 90, "test", "bob");
            var viewers = (LeaderboardPage)shell.Find("Leaderboard").Page;
            viewers.OnShown();
            viewers.Sort = "balance:cogCoins";
            Assert.Equal(new[] { "bob", "alice" }, viewers.Items.Select(v => v.Name));
            Assert.Contains(viewers.CurrencyChoices, c => c.Value == "gems");
            viewers.Search = "ali";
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
