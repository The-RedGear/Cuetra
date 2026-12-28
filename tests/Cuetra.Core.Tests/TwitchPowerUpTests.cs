using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class TwitchPowerUpTests
{
    /// <summary>A small Helix that answers Custom Power-ups the way Twitch's public API does.</summary>
    sealed class FakePowerUps : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path, string Body)> Calls { get; } = new();
        readonly List<Dictionary<string, object?>> _items = new();
        int _next = 1;

        public FakePowerUps()
        {
            _items.Add(Power("pu-dash", "Flip", 100, madeHere: false));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Enqueue((request.Method.Method, path, body));
            if (!path.StartsWith("bits/custom_power_ups")) return Reply(HttpStatusCode.NotFound, """{"message":"not found"}""");
            if (request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, Json(new { data = _items }));
            if (request.Method == HttpMethod.Post)
            {
                var sent = JsonDocument.Parse(body).RootElement;
                var made = Power("pu-" + _next++, sent.GetProperty("title").GetString() ?? "", sent.GetProperty("bits").GetInt64(), madeHere: true);
                if (sent.TryGetProperty("prompt", out var prompt)) made["prompt"] = prompt.GetString();
                if (sent.TryGetProperty("is_enabled", out var on)) made["is_enabled"] = on.GetBoolean();
                if (sent.TryGetProperty("is_user_input_required", out var input)) made["is_user_input_required"] = input.GetBoolean();
                if (sent.TryGetProperty("background_color", out var color)) made["background_color"] = color.GetString();
                ApplyLimits(made, sent);
                _items.Add(made);
                return Reply(HttpStatusCode.OK, Json(new { data = new[] { made } }));
            }
            var id = Query(path, "id");
            var found = _items.FirstOrDefault(p => (string?)p["id"] == id);
            if (found is null) return Reply(HttpStatusCode.NotFound, """{"message":"not found"}""");
            if (found["madeHere"] is not true)
                return Reply(HttpStatusCode.Forbidden, """{"message":"only the creating application may update this"}""");
            if (request.Method == HttpMethod.Delete)
            {
                _items.Remove(found);
                return Reply(HttpStatusCode.NoContent, "");
            }
            if (request.Method == HttpMethod.Patch)
            {
                var sent = JsonDocument.Parse(body).RootElement;
                if (sent.TryGetProperty("title", out var title)) found["title"] = title.GetString();
                if (sent.TryGetProperty("bits", out var bits)) found["bits"] = bits.GetInt64();
                if (sent.TryGetProperty("prompt", out var prompt)) found["prompt"] = prompt.GetString();
                if (sent.TryGetProperty("is_enabled", out var on)) found["is_enabled"] = on.GetBoolean();
                if (sent.TryGetProperty("is_paused", out var paused)) found["is_paused"] = paused.GetBoolean();
                if (sent.TryGetProperty("is_user_input_required", out var input)) found["is_user_input_required"] = input.GetBoolean();
                if (sent.TryGetProperty("background_color", out var color)) found["background_color"] = color.GetString();
                ApplyLimits(found, sent);
                return Reply(HttpStatusCode.OK, Json(new { data = new[] { found } }));
            }
            return Reply(HttpStatusCode.BadRequest, """{"message":"bad"}""");
        }

        static void ApplyLimits(Dictionary<string, object?> power, JsonElement sent)
        {
            if (sent.TryGetProperty("is_max_per_stream_enabled", out var streamOn))
                power["max_per_stream_setting"] = new Dictionary<string, object?> { ["is_enabled"] = streamOn.GetBoolean(), ["max_per_stream"] = streamOn.GetBoolean() && sent.TryGetProperty("max_per_stream", out var n) ? n.GetInt64() : 0 };
            if (sent.TryGetProperty("is_max_per_user_per_stream_enabled", out var userOn))
                power["max_per_user_per_stream_setting"] = new Dictionary<string, object?> { ["is_enabled"] = userOn.GetBoolean(), ["max_per_user_per_stream"] = userOn.GetBoolean() && sent.TryGetProperty("max_per_user_per_stream", out var n) ? n.GetInt64() : 0 };
            if (sent.TryGetProperty("is_global_cooldown_enabled", out var coolOn))
                power["global_cooldown_setting"] = new Dictionary<string, object?> { ["is_enabled"] = coolOn.GetBoolean(), ["global_cooldown_seconds"] = coolOn.GetBoolean() && sent.TryGetProperty("global_cooldown_seconds", out var n) ? n.GetInt64() : 0 };
        }

        static Dictionary<string, object?> Power(string id, string title, long bits, bool madeHere) => new()
        {
            ["id"] = id,
            ["title"] = title,
            ["prompt"] = "",
            ["bits"] = bits,
            ["background_color"] = "#9147FF",
            ["is_enabled"] = true,
            ["is_user_input_required"] = false,
            ["is_paused"] = false,
            ["is_in_stock"] = true,
            ["redemptions_redeemed_current_stream"] = 2,
            ["cooldown_expires_at"] = null,
            ["max_per_stream_setting"] = new Dictionary<string, object?> { ["is_enabled"] = false, ["max_per_stream"] = 0 },
            ["max_per_user_per_stream_setting"] = new Dictionary<string, object?> { ["is_enabled"] = false, ["max_per_user_per_stream"] = 0 },
            ["global_cooldown_setting"] = new Dictionary<string, object?> { ["is_enabled"] = false, ["global_cooldown_seconds"] = 0 },
            ["madeHere"] = madeHere,
        };

        static string Query(string path, string key)
        {
            var q = path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "";
            foreach (var part in q.Split('&'))
            {
                var eq = part.IndexOf('=');
                if (eq > 0 && part[..eq] == key) return Uri.UnescapeDataString(part[(eq + 1)..]);
            }
            return "";
        }

        static string Json(object value) => JsonSerializer.Serialize(value);

        static HttpResponseMessage Reply(HttpStatusCode code, string json) =>
            new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static TwitchAccount Streamer(params string[] scopes) => new()
    {
        Login = "me", UserId = "999", AccessToken = "good",
        Scopes = scopes.Length > 0 ? scopes.ToList() : TwitchApi.Scopes.ToList(),
    };

    static async Task<RunResult> Run(ShowHost host, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "t", Name = "Power-up test", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("t");
    }

    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Power_up_steps_read_and_change_power_ups_Cuetra_made()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakePowerUps();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;

        var listed = await Run(host,
            new Step { Kind = "twitch.power-up-get" },
            new Step { Kind = "log", Args = { ["message"] = "list %powerUpCount% %powerUps% %powerUpTitle% %powerUpBits% %powerUpRedeemed%" } },
            new Step { Kind = "twitch.power-up-get", Args = { ["powerUp"] = "flip" } },
            new Step { Kind = "log", Args = { ["message"] = "one %powerUpId% %powerUpTitle% %powerUpEnabled% %powerUpPaused%" } });
        Assert.True(listed.Success, listed.Error);
        var log = Logged(host);
        Assert.Contains("list 1 Flip Flip 100 2", log);
        Assert.Contains("one pu-dash Flip true false", log);

        var made = await Run(host,
            new Step { Kind = "twitch.power-up-create", Args = { ["title"] = "Hydrate", ["bits"] = "50", ["prompt"] = "Drink water", ["enabled"] = "on", ["input"] = "on", ["color"] = "#00E5CB", ["maxPerStream"] = "5", ["maxPerUser"] = "1", ["cooldown"] = "60" } },
            new Step { Kind = "log", Args = { ["message"] = "made %powerUpId% %powerUpTitle% %powerUpBits% %powerUpMaxPerStream% %powerUpCooldown%" } },
            new Step { Kind = "twitch.power-up-update", Args = { ["powerUp"] = "Hydrate", ["title"] = "Hydrate now", ["bits"] = "75", ["maxPerStream"] = "0" } },
            new Step { Kind = "log", Args = { ["message"] = "updated %powerUpTitle% %powerUpBits% max %powerUpMaxPerStream%" } },
            new Step { Kind = "twitch.power-up-paused", Args = { ["powerUp"] = "Hydrate now", ["state"] = "paused" } },
            new Step { Kind = "log", Args = { ["message"] = "paused %powerUpPaused%" } },
            new Step { Kind = "twitch.power-up-enabled", Args = { ["powerUp"] = "Hydrate now", ["state"] = "toggle" } },
            new Step { Kind = "log", Args = { ["message"] = "enabled %powerUpEnabled%" } },
            new Step { Kind = "twitch.power-up-delete", Args = { ["powerUp"] = "Hydrate now" } },
            new Step { Kind = "twitch.power-up-get" },
            new Step { Kind = "log", Args = { ["message"] = "left %powerUpCount% %powerUps%" } });
        Assert.True(made.Success, made.Error);
        log = Logged(host);
        Assert.Contains("made pu-1 Hydrate 50 5 60", log);
        Assert.Contains("updated Hydrate now 75 max ", log);
        Assert.Contains("paused true", log);
        Assert.Contains("enabled false", log);
        Assert.Contains("left 1 Flip", log);

        var calls = helix.Calls.Select(c => $"{c.Method} {c.Path}").ToList();
        Assert.Contains("GET bits/custom_power_ups?broadcaster_id=999", calls);
        Assert.Contains(helix.Calls, c => c.Method == "POST" && c.Path == "bits/custom_power_ups?broadcaster_id=999" && c.Body.Contains("\"title\":\"Hydrate\"") && c.Body.Contains("\"bits\":50") && c.Body.Contains("\"is_user_input_required\":true") && c.Body.Contains("\"max_per_stream\":5") && c.Body.Contains("\"global_cooldown_seconds\":60"));
        Assert.Contains(helix.Calls, c => c.Method == "PATCH" && c.Path == "bits/custom_power_ups?broadcaster_id=999&id=pu-1" && c.Body.Contains("\"title\":\"Hydrate now\"") && c.Body.Contains("\"bits\":75") && c.Body.Contains("\"is_max_per_stream_enabled\":false"));
        Assert.Contains(helix.Calls, c => c.Method == "PATCH" && c.Body.Contains("\"is_paused\":true"));
        Assert.Contains(helix.Calls, c => c.Method == "PATCH" && c.Body.Contains("\"is_enabled\":false"));
        Assert.Contains("DELETE bits/custom_power_ups?broadcaster_id=999&id=pu-1", calls);

        var before = helix.Calls.Count;
        host.Runtime.Load([new Recipe { Id = "sim", Name = "Sim", Steps = { new Step { Kind = "twitch.power-up-create", Args = { ["title"] = "Nope", ["bits"] = "20" } } } }]);
        Assert.True((await host.Runtime.RunAsync("sim", simulated: true)).Success);
        Assert.Equal(before, helix.Calls.Count);

        Assert.Contains("Twitch has no Custom Power-up named \"missing\"", (await Run(host, new Step { Kind = "twitch.power-up-get", Args = { ["powerUp"] = "missing" } })).Error);
        Assert.Contains("Bits must be from 10 to 10000", (await Run(host, new Step { Kind = "twitch.power-up-create", Args = { ["title"] = "Tiny", ["bits"] = "5" } })).Error);
        Assert.Contains("nothing would change", (await Run(host, new Step { Kind = "twitch.power-up-update", Args = { ["powerUp"] = "Flip" } })).Error);
        Assert.Contains("Prompt needs the words", (await Run(host, new Step { Kind = "twitch.power-up-create", Args = { ["title"] = "Ask", ["bits"] = "20", ["input"] = "on" } })).Error);
        Assert.Contains("only lets an app change a Custom Power-up that app made", (await Run(host, new Step { Kind = "twitch.power-up-paused", Args = { ["powerUp"] = "Flip", ["state"] = "paused" } })).Error);

        account.Scopes.Remove("bits:read");
        Assert.Contains("bits:read", (await Run(host, new Step { Kind = "twitch.power-up-get" })).Error);
        account.Scopes.Add("bits:read");
        account.Scopes.Remove("channel:manage:power_ups");
        Assert.Contains("channel:manage:power_ups", (await Run(host, new Step { Kind = "twitch.power-up-create", Args = { ["title"] = "Nope", ["bits"] = "20" } })).Error);
    }

    [Fact]
    public async Task Power_up_rewards_page_lists_creates_and_refuses_ones_twitch_will_not_change()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakePowerUps();
        var account = Streamer();
        var api = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account));
        host.PowerUps.Twitch.Api = api;

        Assert.Contains("1 Custom Power-up", await host.PowerUps.RefreshAsync());
        Assert.Equal("Flip", Assert.Single(host.PowerUps.Listed).Title);

        var made = await host.PowerUps.CreateAsync("Hydrate", 50, "Drink water", true, false, "#00E5CB");
        Assert.Equal("Hydrate", made.Title);
        await host.PowerUps.SetPausedAsync(made.Id, true);
        Assert.True(host.PowerUps.Listed.Single(p => p.Id == made.Id).Paused);

        var refused = await Assert.ThrowsAsync<Cuetra.Core.Rewards.RewardException>(() => host.PowerUps.SetPausedAsync("pu-dash", true));
        Assert.Contains("only lets an app change a Custom Power-up that app made", refused.Message);

        var page = new Cuetra.Presentation.PowerUpRewardsPage(host);
        Assert.Contains(page.PowerUps, p => p.Name == "Hydrate");
    }

    [Fact]
    public async Task Power_up_editor_picks_a_color_with_the_same_picker_as_the_rest_of_Cuetra()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakePowerUps();
        var account = Streamer();
        var api = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account));
        host.PowerUps.Twitch.Api = api;
        await host.PowerUps.RefreshAsync();
        var made = await host.PowerUps.CreateAsync("Flip color", 100, null, true, false, "#F46B25");

        var ui = new PresentationTests.FakeShell();
        var dialog = new Cuetra.Presentation.PowerUpEditorDialog(host, made, ui);
        Assert.Equal("#F46B25", dialog.Color);
        Assert.Contains(dialog.ColorChoices, c => c.Name == "Orange");
        dialog.PickColor.Execute("#9147FF");
        dialog.Name = "Flip color";
        dialog.Bits = "100";
        dialog.Ok.Execute(null);
        Assert.True(dialog.Accepted);
        Assert.Equal("#9147FF", dialog.PickedColor);

        ui.Answers.Enqueue(d =>
        {
            var editor = Assert.IsType<Cuetra.Presentation.PowerUpEditorDialog>(d);
            editor.Name = "Hydrate";
            editor.Bits = "50";
            editor.PickColor.Execute("#F46B25");
            editor.Ok.Execute(null);
        });
        var page = new Cuetra.Presentation.PowerUpRewardsPage(host, ui);
        page.NewPowerUp.Execute(null);
        for (var i = 0; i < 50 && host.PowerUps.Listed.All(p => p.Title != "Hydrate"); i++) await Task.Delay(20);
        Assert.Equal("#F46B25", host.PowerUps.Listed.Single(p => p.Title == "Hydrate").Color);
    }
}
