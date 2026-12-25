using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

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
}
