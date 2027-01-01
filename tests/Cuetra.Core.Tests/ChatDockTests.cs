using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>The OBS dock, through the real overlay server, the way the dock page calls it.</summary>
public sealed class ChatDockTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ShowHost _host = null!;
    HttpClient _http = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _twitch = new FakeConnection("twitch");
        _host.Chat.Register(_twitch);
        _http = new HttpClient { BaseAddress = new Uri(_host.Overlay.Url) };
        _http.DefaultRequestHeaders.Add("X-Dock-Key", _host.Dock.Key);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _host.DisposeAsync();
        _data.Dispose();
    }

    async Task<JsonElement> Get(string path) => JsonDocument.Parse(await _http.GetStringAsync("dock/" + path)).RootElement;
    async Task<JsonElement> Post(string path, object body)
    {
        var r = await _http.PostAsJsonAsync("dock/" + path, body);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    void SaveRecipe(Recipe r) { _host.Store.Save(r); _host.ReloadRecipes(); }

    [Fact]
    public async Task The_dock_needs_its_key_and_refuses_other_pages()
    {
        // The page itself loads without the key (it holds nothing secret)...
        using var bare = new HttpClient { BaseAddress = new Uri(_host.Overlay.Url) };
        var page = await bare.GetAsync("dock?key=whatever");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Cuetra Chat", await page.Content.ReadAsStringAsync());
        Assert.False(page.Headers.Contains("Access-Control-Allow-Origin"));   // no other page may read the dock's answers
        Assert.Contains("frame-ancestors 'none'", string.Join(" ", page.Headers.GetValues("Content-Security-Policy")));

        // ...but nothing it does works without the right key.
        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.GetAsync("dock/state")).StatusCode);
        bare.DefaultRequestHeaders.Add("X-Dock-Key", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.PostAsJsonAsync("dock/send", new { text = "hi" })).StatusCode);
        Assert.Empty(_twitch.Sent);

        // A web page from somewhere else is refused even if it had the key.
        var other = new HttpRequestMessage(HttpMethod.Post, "dock/send") { Content = JsonContent.Create(new { text = "hi", platforms = new[] { "twitch" } }) };
        other.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(other)).StatusCode);
        Assert.Empty(_twitch.Sent);

        // New link: the old key stops working at once.
        var old = _host.Dock.Key;
        Assert.Contains("/dock?key=" + old, _host.Dock.Url);
        _host.Dock.NewLink();
        Assert.NotEqual(old, _host.Dock.Key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("dock/state")).StatusCode);
        Assert.True(_host.Secrets.Load(ChatDock.KeySecret) is { Length: > 20 });   // kept in SecretStore, not in a settings file
    }

    [Fact]
    public async Task Chat_comes_in_and_what_you_type_goes_out()
    {
        var state = await Get("state");
        var seq = state.GetProperty("seq").GetInt64();
        Assert.Equal("twitch", state.GetProperty("targets")[0].GetProperty("platform").GetString());

        _host.Look.SetPlatformEmotes("twitch", new[] { ("gearPog", "https://e/pog", true) });
        await _host.Chat.IngestAsync(Make.Chat("ava", "hello gearPog"));
        var feed = await Get($"feed?after={seq}");
        var line = feed.GetProperty("items").EnumerateArray().First(i => i.GetProperty("t").GetString() == "line").GetProperty("line");
        Assert.Equal("Ava", line.GetProperty("name").GetString());
        Assert.Contains(line.GetProperty("parts").EnumerateArray(), p => p.GetProperty("text").GetString() == "gearPog" && p.GetProperty("img").GetString() == "https://e/pog");

        // The message box shows emotes as pictures: the dock asks how a draft reads.
        var parts = await Post("parts", new { text = "nice gearPog", platforms = new[] { "twitch" } });
        Assert.Contains(parts.GetProperty("parts").EnumerateArray(), p => p.GetProperty("text").GetString() == "gearPog" && p.GetProperty("img").ValueKind == JsonValueKind.String);

        var sent = await Post("send", new { text = "hi chat", platforms = new[] { "twitch" }, asBot = false });
        Assert.True(sent.GetProperty("ok").GetBoolean());
        Assert.Contains(_twitch.Sent, s => s.Text == "hi chat");
        Assert.False(_twitch.LastOptions!.AsBot);

        var none = await Post("send", new { text = "nobody", platforms = Array.Empty<string>() });
        Assert.False(none.GetProperty("ok").GetBoolean());
        Assert.Contains("Pick at least one chat", none.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Quick_actions_run_on_the_line_you_hovered_and_can_be_made_in_the_dock()
    {
        SaveRecipe(new Recipe
        {
            Id = "read", Name = "Read message", Enabled = false,
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "TTS", Color = "#E5484D" } },
            Steps = { Make.Step("log", ("message", "read %user%: %message%")) },
        });
        SaveRecipe(new Recipe { Id = "combat", Name = "Combat", Steps = { Make.Step("log", ("message", "fight")) } });
        await _host.Chat.IngestAsync(Make.Chat("bo", "attack the dragon"));
        var state = await Get("state");
        var lineId = state.GetProperty("lines")[0].GetProperty("id").GetString();
        var tts = state.GetProperty("quick").GetProperty("message")[0];
        Assert.Equal("TTS", tts.GetProperty("label").GetString());
        Assert.True(tts.GetProperty("recipeOff").GetBoolean());   // its recipe is off, the button still shows and runs

        var ran = await Post("quick", new { key = tts.GetProperty("key").GetString(), where = QuickActions.Message, line = lineId });
        Assert.True(ran.GetProperty("ok").GetBoolean(), ran.ToString());
        await PresentationTests.Until(() => _host.Activity.Snapshot().Any(e => e.Message.Contains("attack the dragon") && e.Message.StartsWith("read ")));

        // Add a button to an existing recipe, collapsed into the menu, then change and remove it.
        var added = await Post("quick-edit", new { where = QuickActions.Message, op = "add", recipeId = "combat", title = "Fight", color = "#8B5CF6", collapse = true });
        Assert.True(added.GetProperty("ok").GetBoolean(), added.ToString());
        var fight = QuickActionEdits.Slots(_host.Runtime, QuickActions.Message).Single(s => s.Label == "Fight");
        Assert.True(fight.Collapse);
        var changed = await Post("quick-edit", new { where = QuickActions.Message, op = "change", key = fight.Key, title = "Duel", color = "#8B5CF6", platform = "twitch", collapse = false });
        Assert.True(changed.GetProperty("ok").GetBoolean(), changed.ToString());
        var duel = QuickActionEdits.Slots(_host.Runtime, QuickActions.Message).Single(s => s.RecipeId == "combat");
        Assert.Equal(("Duel", "twitch", false), (duel.Label, duel.Platform, duel.Collapse));
        Assert.True((await Post("quick-edit", new { where = QuickActions.Message, op = "remove", key = duel.Key })).GetProperty("ok").GetBoolean());
        Assert.DoesNotContain(QuickActionEdits.Slots(_host.Runtime, QuickActions.Message), s => s.RecipeId == "combat");

        // New recipe: made turned off, holding just the button.
        var made = await Post("quick-edit", new { where = QuickActions.Global, op = "new-recipe", title = "BRB scene" });
        Assert.True(made.GetProperty("ok").GetBoolean(), made.ToString());
        var brb = _host.Runtime.Find(made.GetProperty("recipeId").GetString()!)!;
        Assert.False(brb.Enabled);
        Assert.Equal("BRB scene", QuickActionEdits.Slots(_host.Runtime, QuickActions.Global).Single().Label);

        // Bad input is refused in words.
        var bad = await Post("quick-edit", new { where = QuickActions.Message, op = "add", recipeId = "combat", title = "x", color = "red" });
        Assert.Contains("#E5484D", bad.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Switches_in_Cuetra_decide_whether_the_dock_may_moderate_and_run_quick_actions()
    {
        SaveRecipe(new Recipe { Id = "so", Name = "Shoutout", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "SO" } }, Steps = { Make.Step("log", ("message", "so")) } });
        await _host.Chat.IngestAsync(Make.Chat("spammer", "buy followers"));
        var state = await Get("state");
        var lineId = state.GetProperty("lines")[0].GetProperty("id").GetString();
        var key = state.GetProperty("quick").GetProperty("message")[0].GetProperty("key").GetString();

        var s = _host.Look.Settings;
        s.DockModeration = false;
        s.DockQuickActions = false;
        _host.Look.Save(s);
        var mod = await Post("mod", new { action = "timeout", line = lineId, seconds = 600 });
        Assert.Contains("turned off", mod.GetProperty("error").GetString());
        var quick = await Post("quick", new { key, where = QuickActions.Message, line = lineId });
        Assert.Contains("turned off", quick.GetProperty("error").GetString());
        Assert.False((await Get("state")).GetProperty("allow").GetProperty("moderation").GetBoolean());
    }

    [Fact]
    public async Task Settings_changed_in_the_dock_are_the_Chat_windows_settings()
    {
        Assert.True((await Post("look", new { name = "newestFirst", value = true })).GetProperty("ok").GetBoolean());
        Assert.True((await Post("look", new { name = "textSize", value = 18 })).GetProperty("ok").GetBoolean());
        Assert.True((await Post("look", new { name = "timeStamps", value = "12h" })).GetProperty("ok").GetBoolean());
        var s = _host.Look.Settings;
        Assert.Equal((true, 18, "12h"), (s.NewestFirst, s.TextSize, s.TimeStamps));
        // Settings that only Cuetra itself changes are refused by name, as are the dock's own switches.
        Assert.Contains("can not change", (await Post("look", new { name = "dockModeration", value = true })).GetProperty("error").GetString());
        Assert.Contains("off, 24h or 12h", (await Post("look", new { name = "timeStamps", value = "<b>" })).GetProperty("error").GetString());
        // The dock hears that something changed and loads the state again.
        var feed = await Get("feed?after=0");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "state");
        Assert.True(_host.Dock.IsOpen);
    }

    [Fact]
    public async Task A_cleared_chat_and_a_deleted_message_each_show_the_way_the_dock_is_told()
    {
        Assert.True((await Post("look", new { name = "clearedLook", value = "dim" })).GetProperty("ok").GetBoolean());
        Assert.Contains("cross, dim or hide", (await Post("look", new { name = "deletedLook", value = "blink" })).GetProperty("error").GetString());
        Assert.Equal(("cross", "dim"), (_host.Look.Settings.DeletedLook, _host.Look.Settings.ClearedLook));
        var look = (await Get("state")).GetProperty("look");
        Assert.Equal(("cross", "dim"), (look.GetProperty("deletedLook").GetString(), look.GetProperty("clearedLook").GetString()));

        await _host.Chat.IngestAsync(Make.Chat("bo", "hello"));
        await _host.Bus.PublishAsync(new Cuetra.Core.Events.ShowEvent { Source = "twitch", Type = "moderation.chat-cleared" });
        var gone = (await Get("feed?after=0")).GetProperty("items").EnumerateArray().Where(i => i.GetProperty("t").GetString() == "gone").ToList();
        Assert.NotEmpty(gone);
        Assert.All(gone, g => Assert.True(g.GetProperty("cleared").GetBoolean()));
    }
}
