using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Events;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Quotes: added from chat, read back by number, at random or by words, deleted, and kept safe when the file is broken.</summary>
public class QuoteTests
{
    static async Task<(RunResult Result, string Log)> Run(ShowHost host, Dictionary<string, object?> vars, params Step[] steps)
    {
        host.Store.Save(new Recipe { Id = "q", Name = "Quotes", Steps = steps.ToList() });
        host.ReloadRecipes();
        var result = await host.Runtime.RunAsync("q", vars);
        return (result, string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }

    static Step Log(string text) => Make.Step("log", ("message", text));

    [Fact]
    public async Task Quotes_add_get_search_delete_and_survive_a_restart()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            foreach (var (text, game) in new[] { ("I meant to do that", "Celeste"), ("Chat, never let me speedrun again", "Celeste"), ("Where is the cheese", "Stardew") })
            {
                var (r, _) = await Run(host, new() { ["rawInput"] = text, ["game"] = game, ["userName"] = "Mia" }, Make.Step("quote.add"));
                Assert.True(r.Success, r.Error);
            }
            var (res, log) = await Run(host, new() { ["input0"] = "2" }, Make.Step("quote.get"), Log("G #%quoteId% %quote% [%quoteGame%] by %quoteBy% on %quoteDate% found=%quoteFound% of %quoteCount%"));
            Assert.True(res.Success, res.Error);
            Assert.Contains($"G #2 Chat, never let me speedrun again [Celeste] by Mia on {DateTime.Now:yyyy-MM-dd} found=", log);
            Assert.Contains("of 3", log);
            (res, log) = await Run(host, new() { ["input0"] = "cheese" }, Make.Step("quote.get"), Log("S #%quoteId%"));
            Assert.Contains("S #3", log);
            (res, log) = await Run(host, new() { ["input0"] = "99" }, Make.Step("quote.get"), Log("N [%quote%] %quoteFound%"));
            Assert.Contains("N [] False", log, StringComparison.OrdinalIgnoreCase);
            (res, log) = await Run(host, new() { ["input0"] = "#1" }, Make.Step("quote.delete"), Log("D %quoteDeleted% %quote% %quoteCount%"));
            Assert.Contains("D True I meant to do that 2", log, StringComparison.OrdinalIgnoreCase);
            (res, _) = await Run(host, new() { ["rawInput"] = "  " }, Make.Step("quote.add"));
            Assert.Contains("there is no text to save", res.Error);
            (res, _) = await Run(host, new() { ["input0"] = "abc" }, Make.Step("quote.delete"));
            Assert.Contains("is not a quote number", res.Error);
            // Simulated: nothing saved.
            host.Store.Save(new Recipe { Id = "sim", Name = "Sim", Steps = { Make.Step("quote.add", ("text", "test only")) } });
            host.ReloadRecipes();
            Assert.True((await host.Runtime.RunAsync("sim", simulated: true)).Success);
            Assert.Equal(2, host.Quotes.Count);
        }
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(new[] { 2, 3 }, again.Quotes.All.Select(q => q.Id));
            var (r, log) = await Run(again, new() { ["rawInput"] = "New one" }, Make.Step("quote.add"), Log("A #%quoteId%"));
            Assert.Contains("A #4", log);   // numbers never get reused
        }
    }

    [Fact]
    public async Task A_broken_quotes_file_is_never_overwritten()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Services);
        var file = Path.Combine(d.Paths.Services, "quotes.json");
        File.WriteAllText(file, "[ { \"id\": 1, \"text\": \"hello\" ");
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (r, log) = await Run(host, new() { ["rawInput"] = "new" }, Make.Step("quote.add"));
        Assert.False(r.Success);
        Assert.Contains("quotes.json could not be read", r.Error);
        Assert.Equal("[ { \"id\": 1, \"text\": \"hello\" ", File.ReadAllText(file));
    }

    [Fact]
    public async Task Adding_and_showing_a_quote_fire_their_triggers_without_looping()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Recipe On(string id, string type, params Step[] steps) => new() { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = type } }, Steps = steps.ToList() };
        host.Store.Save(On("added", "quotes.quote-added", Log("ADDED #%quoteId% %quote% by %quoteUser%")));
        // Getting a quote from a Quote Shown recipe must not set it off again.
        host.Store.Save(On("shown", "quotes.show-quote", Log("SHOWN #%quoteId%"), Make.Step("quote.get", ("which", "%quoteId%"))));
        host.ReloadRecipes();
        var (r, _) = await Run(host, new() { ["userName"] = "Mia" }, Make.Step("quote.add", ("text", "first!")), Make.Step("quote.get", ("which", "1")));
        Assert.True(r.Success, r.Error);
        for (var i = 0; i < 250 && !host.Activity.Snapshot().Any(e => e.Message.StartsWith("Done shown")); i++) await Task.Delay(20);
        await Task.Delay(300);   // time for a second Quote Shown run, if the guard failed
        await host.Runtime.DrainAsync();
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("ADDED #1 first! by Mia", log);
        Assert.Single(host.Activity.Snapshot(), e => e.Message == "SHOWN #1");
    }

    [Fact]
    public async Task Starter_commands_add_and_show_quotes_from_chat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        string Last() { lock (chat.Sent) return chat.Sent.Count == 0 ? "" : chat.Sent[^1].Text; }
        async Task Say(string login, string text, params string[] roles)
        {
            int before; lock (chat.Sent) before = chat.Sent.Count;
            await host.Chat.IngestAsync(Make.Chat(login, text, roles));
            await PresentationTests.Until(() => { lock (chat.Sent) return chat.Sent.Count > before; });
        }

        await Say("cy", "!addquote", Roles.Moderator);
        Assert.Contains("Type the quote after the command", Last());
        Assert.Equal(0, host.Quotes.Count);

        await Say("cy", "!addquote I never miss", Roles.Moderator);
        Assert.Equal("Added quote #1.", Last());
        Assert.Equal("Cy", host.Quotes.Get(1)!.AddedBy);

        // Viewers cannot add.
        await host.Chat.IngestAsync(Make.Chat("dex", "!addquote spam"));
        await Task.Delay(300);
        Assert.Equal(1, host.Quotes.Count);

        await Say("bo", "!quote 1");
        Assert.Equal($"Quote #1: \"I never miss\" ({DateTime.Now:yyyy-MM-dd})", Last());   // no game: no empty brackets
    }

    [Fact]
    public void Quotes_can_be_edited_keeping_their_number_and_who_added_them()
    {
        using var d = new TempUserData();
        var book = new Cuetra.Core.Tools.QuoteBook(d.Paths.Services, new Cuetra.Core.Activity.ActivityLog());
        var q = book.Add("I meant that", "Celeste", "Mia", "twitch", DateTimeOffset.Now, simulated: false);
        var changed = book.Update(q.Id, "  I meant to do that ", "");
        Assert.Equal("I meant to do that", changed.Text);
        Assert.Null(changed.Game);
        Assert.Equal("Mia", changed.AddedBy);
        Assert.Equal(q.AddedAt, changed.AddedAt);
        Assert.Throws<StepException>(() => book.Update(q.Id, " ", null));
        Assert.Throws<StepException>(() => book.Update(99, "x", null));
        var again = new Cuetra.Core.Tools.QuoteBook(d.Paths.Services, new Cuetra.Core.Activity.ActivityLog());
        Assert.Equal("I meant to do that", again.Get(1)!.Text);
    }

    [Fact]
    public async Task The_quotes_page_lists_finds_adds_edits_and_deletes()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new Cuetra.Presentation.QuotesPage(session, ui);
            Assert.True(page.HasNone);
            Assert.Contains("No quotes yet", page.EmptyText);

            page.Add.Execute(null);
            Assert.Contains("no text to save", page.Message);
            foreach (var (text, game) in new[] { ("I meant to do that", "Celeste"), ("Where is the cheese", "Stardew"), ("Chat, never again", "Celeste") })
            {
                page.NewText = text; page.NewGame = game;
                page.Add.Execute(null);
            }
            Assert.Equal("", page.NewText);
            Assert.Equal(new[] { "#3", "#2", "#1" }, page.Items.Select(r => r.Number));   // newest first
            Assert.Equal("3 quotes", page.Summary);

            page.Filter = "celeste";
            Assert.Equal(new[] { 3, 1 }, page.Items.Select(r => r.Id));
            Assert.Equal("2 of 3 quotes", page.Summary);
            page.Filter = "#2";
            Assert.Equal("Where is the cheese", page.Items.Single().Text);
            page.Filter = "nothing like this";
            Assert.True(page.HasNone);
            Assert.Equal("No quote has those words.", page.EmptyText);
            page.Filter = "";

            var cheese = page.Items.Single(r => r.Id == 2);
            ui.Answers.Enqueue(dlg => { var q = (Cuetra.Presentation.QuoteDialog)dlg; q.Text = ""; q.Ok.Execute(null); Assert.NotNull(q.Error); q.Text = "Where is the CHEESE"; q.Ok.Execute(null); });
            page.Edit.Execute(cheese);
            Assert.Equal("Where is the CHEESE", session.Host.Quotes.Get(2)!.Text);
            Assert.Equal("Where is the CHEESE", page.Items.Single(r => r.Id == 2).Text);

            page.Delete.Execute(page.Items.Single(r => r.Id == 1));   // cancelled: kept
            Assert.Equal(3, session.Host.Quotes.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.Delete.Execute(page.Items.Single(r => r.Id == 1));
            Assert.Equal(new[] { 2, 3 }, session.Host.Quotes.All.Select(q => q.Id));
            Assert.Equal("Deleted quote #1.", page.Message);
            Assert.NotNull(page.MenuFor(page.Items[0])!.Find("Delete..."));
        }
    }
}
