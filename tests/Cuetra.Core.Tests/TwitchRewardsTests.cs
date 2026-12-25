using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Rewards;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>The Rewards page against a local Helix that keeps Channel Point rewards the way Twitch does.</summary>
public class TwitchRewardsTests : IAsyncLifetime
{
    /// <summary>Custom rewards and redemptions, answered like Twitch's Channel Points API.</summary>
    sealed class FakeChannelPoints : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path, string Body)> Calls { get; } = new();
        public ConcurrentDictionary<string, JsonObject> Rewards { get; } = new();
        /// <summary>Rewards made on Twitch's own page: listed, but not manageable by this Client ID.</summary>
        public List<JsonObject> Others { get; } = new();
        int _next;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Enqueue((request.Method.Method, path, body));
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (query["broadcaster_id"] != "999") return Reply(HttpStatusCode.BadRequest, """{"message":"wrong broadcaster"}""");
            if (path.StartsWith("channel_points/custom_rewards/redemptions"))
                return Rewards.ContainsKey(query["reward_id"] ?? "") ? Reply(HttpStatusCode.OK, """{"data":[{}]}""") : Reply(HttpStatusCode.NotFound, """{"message":"Not Found"}""");
            if (!path.StartsWith("channel_points/custom_rewards")) return Reply(HttpStatusCode.NotFound, """{"message":"Not Found"}""");
            var id = query["id"];
            switch (request.Method.Method)
            {
                case "GET":
                    var list = Rewards.Values.Concat(query["only_manageable_rewards"] == "true" ? Enumerable.Empty<JsonObject>() : Others);
                    return Reply(HttpStatusCode.OK, new JsonObject { ["data"] = new JsonArray(list.Select(r => (JsonNode)r.DeepClone()).ToArray()) }.ToJsonString());
                case "POST":
                    var made = JsonNode.Parse(body)!.AsObject();
                    if (Rewards.Values.Any(r => (string?)r["title"] == (string?)made["title"]))
                        return Reply(HttpStatusCode.BadRequest, """{"message":"CREATE_CUSTOM_REWARD_DUPLICATE_REWARD"}""");
                    made["id"] = "tw" + Interlocked.Increment(ref _next);
                    made["is_paused"] = false;
                    Rewards[(string)made["id"]!] = made;
                    return Reply(HttpStatusCode.OK, new JsonObject { ["data"] = new JsonArray(made.DeepClone()) }.ToJsonString());
                case "PATCH":
                    if (id is null || !Rewards.TryGetValue(id, out var have)) return Reply(HttpStatusCode.NotFound, """{"message":"Not Found"}""");
                    foreach (var (k, v) in JsonNode.Parse(body)!.AsObject()) have[k] = v?.DeepClone();
                    return Reply(HttpStatusCode.OK, new JsonObject { ["data"] = new JsonArray(have.DeepClone()) }.ToJsonString());
                case "DELETE":
                    return id is not null && Rewards.TryRemove(id, out _) ? Reply(HttpStatusCode.NoContent, "") : Reply(HttpStatusCode.NotFound, """{"message":"Not Found"}""");
            }
            return Reply(HttpStatusCode.MethodNotAllowed, "");
        }

        static HttpResponseMessage Reply(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    readonly TempUserData _data = new();
    readonly FakeChannelPoints _twitch = new();
    ShowHost _host = null!;
    TwitchAccount _account = null!;
    RewardService Rewards => _host.Rewards;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _account = new TwitchAccount { Login = "me", UserId = "999", AccessToken = "good", Scopes = TwitchApi.Scopes.ToList() };
        _host.Rewards.Twitch.Api = new TwitchApi(new HttpClient(_twitch), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(_account));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    [Fact]
    public async Task Saving_makes_the_reward_on_twitch_with_every_setting()
    {
        var problem = await Rewards.SaveAsync(new Reward
        {
            Name = "Song request", Prompt = "Name a song", TwitchCost = 1000, AsksForText = true, CooldownSeconds = 60, MaxPerStream = 10, MaxPerViewer = 2, Color = "#9146ff", Paused = true,
        });
        Assert.Null(problem);

        var saved = Rewards.Rewards.Single();
        var onTwitch = _twitch.Rewards[saved.TwitchId!];
        Assert.Equal(("Song request", 1000, "Name a song"), ((string)onTwitch["title"]!, (int)onTwitch["cost"]!, (string)onTwitch["prompt"]!));
        Assert.True((bool)onTwitch["is_user_input_required"]!);
        Assert.Equal((true, 60), ((bool)onTwitch["is_global_cooldown_enabled"]!, (int)onTwitch["global_cooldown_seconds"]!));
        Assert.Equal((10, 2), ((int)onTwitch["max_per_stream"]!, (int)onTwitch["max_per_user_per_stream"]!));
        Assert.Equal("#9146FF", (string)onTwitch["background_color"]!);
        Assert.True((bool)onTwitch["is_paused"]!);
    }

    [Fact]
    public async Task Edits_reach_twitch_and_a_reward_deleted_on_twitch_is_made_again()
    {
        await Rewards.SaveAsync(new Reward { Name = "Hydrate", TwitchCost = 500 });
        var r = Rewards.Rewards.Single();
        r.TwitchCost = 750; r.Enabled = false;
        Assert.Null(await Rewards.SaveAsync(r));
        Assert.Equal((750, false), ((int)_twitch.Rewards[r.TwitchId!]["cost"]!, (bool)_twitch.Rewards[r.TwitchId!]["is_enabled"]!));

        _twitch.Rewards.Clear();
        Assert.Null(await Rewards.SaveAsync(Rewards.Rewards.Single()));
        var remade = Rewards.Rewards.Single();
        Assert.NotEqual(r.TwitchId, remade.TwitchId);
        Assert.True(_twitch.Rewards.ContainsKey(remade.TwitchId!));

        await Rewards.DeleteAsync(remade.Id);
        Assert.Empty(_twitch.Rewards);
    }

    [Fact]
    public async Task Sync_lists_rewards_made_on_twitch_as_react_only()
    {
        _twitch.Others.Add(new JsonObject { ["id"] = "own1", ["title"] = "Highlight my message", ["cost"] = 100, ["is_enabled"] = true, ["is_paused"] = false });
        await Rewards.SaveAsync(new Reward { Name = "Hydrate", TwitchCost = 500 });

        var line = await Rewards.SyncTwitchAsync();

        var own = Assert.Single(Rewards.TwitchOwn);
        Assert.Equal(("own1", "Highlight my message", false), (own.Id, own.Title, own.Manageable));
        Assert.Contains("1 reward from Cuetra, and 1 made on Twitch", line);
    }

    [Fact]
    public async Task Twitchs_own_reason_comes_through_when_it_refuses()
    {
        _twitch.Others.Clear();
        _twitch.Rewards["x"] = new JsonObject { ["id"] = "x", ["title"] = "Hydrate", ["cost"] = 1 };
        var problem = await Rewards.SaveAsync(new Reward { Name = "Hydrate", TwitchCost = 500 });
        Assert.Contains("Twitch refused it", problem);
        Assert.Contains("CREATE_CUSTOM_REWARD_DUPLICATE_REWARD", problem);
    }

    [Fact]
    public async Task Without_the_rewards_permission_it_says_to_sign_in_again()
    {
        _account.Scopes = TwitchApi.Scopes.Where(s => s != TwitchApi.RewardsScope).ToList();
        var problem = await Rewards.SaveAsync(new Reward { Name = "Hydrate", TwitchCost = 500 });
        Assert.Contains("Sign out and sign in again as the streamer", problem);
        Assert.Empty(_twitch.Calls);
    }

    [Fact]
    public async Task Done_and_refund_tell_twitch_the_redemption_status()
    {
        await Rewards.SaveAsync(new Reward { Name = "Hydrate", TwitchCost = 500 });
        var tid = Rewards.Rewards.Single().TwitchId!;
        foreach (var red in new[] { "red1", "red2" })
            await _host.Bus.PublishAsync(new ShowEvent
            {
                Source = "twitch", Type = "channel-reward.reward-redemption", Actor = Make.Viewer("ava"),
                Data = new Dictionary<string, object?> { ["rewardId"] = tid, ["redemptionId"] = red, ["rewardCost"] = 500, ["rewardStatus"] = "unfulfilled" },
            });

        await Rewards.DoneAsync("red1");
        await Rewards.RefundAsync("red2");

        var settled = _twitch.Calls.Where(c => c.Path.StartsWith("channel_points/custom_rewards/redemptions")).ToList();
        Assert.Equal(2, settled.Count);
        Assert.Contains($"reward_id={tid}&id=red1", settled[0].Path);
        Assert.Equal("FULFILLED", JsonDocument.Parse(settled[0].Body).RootElement.GetProperty("status").GetString());
        Assert.Equal("CANCELED", JsonDocument.Parse(settled[1].Body).RootElement.GetProperty("status").GetString());
        Assert.Empty(Rewards.Waiting);
    }

    [Fact]
    public void Signing_in_as_the_streamer_asks_for_the_rewards_permission()
    {
        Assert.Contains(TwitchApi.RewardsScope, TwitchIntegration.ScopesFor(TwitchRole.Streamer));
        Assert.DoesNotContain(TwitchApi.RewardsScope, TwitchIntegration.ScopesFor(TwitchRole.Bot));
    }
}
