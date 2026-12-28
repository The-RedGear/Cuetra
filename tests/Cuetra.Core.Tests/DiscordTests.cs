using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Connections > Discord and the Post to Discord step, against a local stand-in for Discord's webhook API.</summary>
public class DiscordTests
{
    const string Address = "https://discord.com/api/webhooks/123456/secret-token-abc";

    /// <summary>Takes webhook posts. Answers from <see cref="Answers"/> in order, then 204.</summary>
    sealed class FakeDiscord : HttpMessageHandler
    {
        public ConcurrentQueue<(string Url, JsonObject Body)> Posts { get; } = new();
        public Queue<(HttpStatusCode, string)> Answers { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Posts.Enqueue((request.RequestUri!.ToString(), JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject()));
            var (status, body) = Answers.Count > 0 ? Answers.Dequeue() : (HttpStatusCode.NoContent, "");
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    static (ShowHost Host, FakeDiscord Discord, FakeConnection Twitch) Start(TempUserData d)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = new FakeDiscord();
        host.Discord.Redirect(new HttpClient(fake));
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        return (host, fake, twitch);
    }

    [Fact]
    public async Task A_saved_webhook_keeps_its_address_secret_and_the_step_posts_through_it()
    {
        using var d = new TempUserData();
        var (host, discord, _) = Start(d);
        await using var _h = host;

        Assert.Throws<ArgumentException>(() => host.SaveWebhook(null, "Alerts", "https://example.com/hook"));
        Assert.Throws<ArgumentException>(() => host.SaveWebhook(null, "", Address));
        host.SaveWebhook(null, "Stream alerts", Address);

        // The address is only in SecretStore: not in Connections, not in Activity.
        foreach (var file in Directory.GetFiles(d.Paths.Connections))
            Assert.DoesNotContain("secret-token-abc", File.ReadAllText(file));
        Assert.Contains("Stream alerts", File.ReadAllText(Path.Combine(d.Paths.Connections, DiscordWebhooks.FileName)));

        host.Runtime.Load(new[]
        {
            Make.Command("raid", "!shout", Make.Step("discord.send", ("webhook", "stream alerts"), ("message", "@everyone %user% says %rawInput%"), ("username", "Cuetra bot"))),
        });
        await host.Chat.IngestAsync(Make.Chat("alice", "!shout we are live"));
        await host.Runtime.DrainAsync();

        var (url, body) = Assert.Single(discord.Posts);
        Assert.Equal(Address, url);
        Assert.Equal("@everyone Alice says we are live", body["content"]!.GetValue<string>());
        Assert.Equal("Cuetra bot", body["username"]!.GetValue<string>());
        Assert.Empty(body["allowed_mentions"]!["parse"]!.AsArray());   // the @everyone stays plain text
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("secret-token-abc"));
    }

    [Fact]
    public async Task Simulated_runs_post_nothing_and_Discord_problems_say_what_to_do()
    {
        using var d = new TempUserData();
        var (host, discord, _) = Start(d);
        await using var _h = host;
        host.SaveWebhook(null, "Alerts", Address);
        host.Runtime.Load(new[] { Make.Command("post", "!post", Make.Step("discord.send", ("webhook", "Alerts"), ("message", "hi"))) });

        await host.Chat.IngestAsync(Make.Chat("alice", "!post") with { Simulated = true });
        await host.Runtime.DrainAsync();
        Assert.Empty(discord.Posts);
        Assert.True(Make.HasActivity(host.Activity, "simulated: nothing was posted"));

        // Rate limited once with a short wait: it waits and posts.
        discord.Answers.Enqueue(((HttpStatusCode)429, """{ "retry_after": 0.05 }"""));
        await host.Discord.SendAsync("Alerts", "after a wait");
        Assert.Equal(2, discord.Posts.Count);

        // The webhook was deleted in Discord.
        discord.Answers.Enqueue((HttpStatusCode.NotFound, """{ "message": "Unknown Webhook", "code": 10015 }"""));
        await host.Chat.IngestAsync(Make.Chat("alice", "!post"));
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "no longer exists"));

        var none = await Assert.ThrowsAsync<InvalidOperationException>(() => host.Discord.SendAsync("Mod log", "x"));
        Assert.Contains("Saved ones: Alerts", none.Message);
        var tooLong = await Assert.ThrowsAsync<InvalidOperationException>(() => host.Discord.SendAsync("Alerts", new string('a', 2001)));
        Assert.Contains("at most 2000", tooLong.Message);
    }

    [Fact]
    public async Task The_Discord_page_adds_renames_and_deletes_webhooks_and_renames_follow_into_recipes()
    {
        using var d = new TempUserData();
        var (host, _, _) = Start(d);
        await using var _h = host;
        var page = new DiscordPage(host);
        Assert.True(page.HasNone);

        var add = new WebhookDialog(host, null) { Name = "Alerts" };
        add.Ok.Execute(null);
        Assert.False(add.Accepted);                       // no address pasted yet
        Assert.Contains("Paste the webhook address", add.Error);
        add.Secret = Address;
        add.Ok.Execute(null);
        Assert.True(add.Accepted);
        Assert.Equal(("Alerts", "Address saved, encrypted on this PC."), (Assert.Single(page.Webhooks).Name, page.Webhooks[0].Status));

        var r = new Recipe { Id = "live", Name = "Going live" };
        r.Steps.Add(Make.Step("discord.send", ("webhook", "Alerts"), ("message", "Live now")));
        host.Store.Save(r);
        host.ReloadRecipes();
        Assert.Equal("Used by 1 step", Assert.Single(page.Webhooks).UsedText);

        // Rename, keeping the saved address (left empty).
        var edit = new WebhookDialog(host, "Alerts") { Name = "Go live" };
        edit.Ok.Execute(null);
        Assert.True(edit.Accepted);
        host.ReloadRecipes();
        Assert.Equal("Go live", host.Runtime.Find("live")!.Steps[0].Arg("webhook"));
        await host.Discord.SendAsync("Go live", "still works");

        host.Discord.Delete("Go live");
        Assert.True(page.HasNone);
        Assert.Empty(Directory.GetFiles(d.Paths.Secrets).Where(f => Path.GetFileName(f).StartsWith("discord-webhook-")));
    }
}
