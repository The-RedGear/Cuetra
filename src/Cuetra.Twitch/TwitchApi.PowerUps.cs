using System.Text.Json;
using Cuetra.Core.Recipes;

namespace Cuetra.Twitch;

public sealed partial class TwitchApi
{
    const string MadeByCuetra = "Twitch only lets an app change a Custom Power-up that app made. A power-up you made on Twitch's own page has to be changed there. Make a new one with Create Custom Power-up if you want a recipe to turn it on, pause it or change it.";

    async Task<IReadOnlyDictionary<string, string>> PowerUpsAsync(string kind, Dictionary<string, string> a, string id, CancellationToken ct)
    {
        switch (kind)
        {
            case "twitch.power-up-get":
            {
                var all = await ListPowerUps(id, ct);
                if (!a.TryGetValue("powerUp", out var wanted) || wanted.Length == 0)
                {
                    var vars = new Dictionary<string, string>
                    {
                        ["powerUpCount"] = all.Count.ToString(),
                        ["powerUps"] = string.Join(", ", all.Select(p => Str(p, "title"))),
                    };
                    for (var i = 0; i < all.Count; i++) PutPowerUp(vars, all[i], i.ToString());
                    if (all.Count > 0) PutPowerUp(vars, all[0], "");
                    return vars;
                }
                return VarsOf(FindPowerUp(all, wanted, "Get Custom Power-up info"));
            }
            case "twitch.power-up-create":
            {
                var title = Title(a["title"], "Create Custom Power-up");
                var bits = Bits(a["bits"], "Create Custom Power-up");
                var body = new Dictionary<string, object> { ["title"] = title, ["bits"] = bits, ["is_enabled"] = a.GetValueOrDefault("enabled") != "off" };
                if (a.TryGetValue("prompt", out var prompt))
                {
                    if (prompt.Length > 200) throw new StepException($"Create Custom Power-up: Prompt can be 200 characters. This one is {prompt.Length}.");
                    body["prompt"] = prompt;
                }
                if (a.GetValueOrDefault("input") == "on")
                {
                    if (!a.TryGetValue("prompt", out var asked) || asked.Length == 0)
                        throw new StepException("Create Custom Power-up: Viewer types a message is on, so Prompt needs the words the viewer sees.");
                    body["is_user_input_required"] = true;
                }
                if (a.TryGetValue("color", out var color)) body["background_color"] = Color(color, "Create Custom Power-up");
                PutLimit(body, a, "maxPerStream", "is_max_per_stream_enabled", "max_per_stream", "Create Custom Power-up", "Max per stream", allowZero: false);
                PutLimit(body, a, "maxPerUser", "is_max_per_user_per_stream_enabled", "max_per_user_per_stream", "Create Custom Power-up", "Max per viewer this stream", allowZero: false);
                PutCooldown(body, a, "Create Custom Power-up", allowZero: false);
                var made = First(await Send(HttpMethod.Post, $"bits/custom_power_ups?broadcaster_id={id}", body, ct));
                if (Str(made, "id").Length == 0)
                    throw new StepException("Create Custom Power-up: Twitch did not make the power-up. Check that Custom Power-ups are available on this channel.");
                return VarsOf(made);
            }
            case "twitch.power-up-update":
            {
                var current = FindPowerUp(await ListPowerUps(id, ct), a["powerUp"], "Update Custom Power-up");
                var body = new Dictionary<string, object>();
                if (a.TryGetValue("title", out var title)) body["title"] = Title(title, "Update Custom Power-up");
                if (a.TryGetValue("bits", out var bits)) body["bits"] = Bits(bits, "Update Custom Power-up");
                if (a.TryGetValue("prompt", out var prompt))
                {
                    if (prompt.Length > 200) throw new StepException($"Update Custom Power-up: Prompt can be 200 characters. This one is {prompt.Length}.");
                    body["prompt"] = prompt;
                }
                if (a.TryGetValue("color", out var color)) body["background_color"] = Color(color, "Update Custom Power-up");
                if (a.GetValueOrDefault("input") is "on" or "off") body["is_user_input_required"] = a["input"] == "on";
                PutLimit(body, a, "maxPerStream", "is_max_per_stream_enabled", "max_per_stream", "Update Custom Power-up", "Max per stream", allowZero: true);
                PutLimit(body, a, "maxPerUser", "is_max_per_user_per_stream_enabled", "max_per_user_per_stream", "Update Custom Power-up", "Max per viewer this stream", allowZero: true);
                PutCooldown(body, a, "Update Custom Power-up", allowZero: true);
                if (body.Count == 0)
                    throw new StepException("Update Custom Power-up: every box is empty and Viewer types a message is on Keep, so nothing would change.");
                var updated = First(await Manage(HttpMethod.Patch, PowerUpPath(id, Str(current, "id")), body, "Update Custom Power-up", ct));
                return VarsOf(updated.ValueKind == JsonValueKind.Object ? updated : current);
            }
            case "twitch.power-up-enabled":
            {
                var current = FindPowerUp(await ListPowerUps(id, ct), a["powerUp"], "Set Custom Power-up enabled");
                var on = a["state"] switch
                {
                    "on" => true,
                    "off" => false,
                    _ => Flag(current, "is_enabled") != "true",
                };
                var updated = First(await Manage(HttpMethod.Patch, PowerUpPath(id, Str(current, "id")), new { is_enabled = on }, "Set Custom Power-up enabled", ct));
                return VarsOf(updated.ValueKind == JsonValueKind.Object ? updated : WithFlag(current, "is_enabled", on));
            }
            case "twitch.power-up-paused":
            {
                var current = FindPowerUp(await ListPowerUps(id, ct), a["powerUp"], "Set Custom Power-up paused");
                var paused = a["state"] switch
                {
                    "paused" => true,
                    "resumed" => false,
                    _ => Flag(current, "is_paused") != "true",
                };
                var updated = First(await Manage(HttpMethod.Patch, PowerUpPath(id, Str(current, "id")), new { is_paused = paused }, "Set Custom Power-up paused", ct));
                return VarsOf(updated.ValueKind == JsonValueKind.Object ? updated : WithFlag(current, "is_paused", paused));
            }
            case "twitch.power-up-delete":
            {
                var current = FindPowerUp(await ListPowerUps(id, ct), a["powerUp"], "Delete Custom Power-up");
                await Manage(HttpMethod.Delete, PowerUpPath(id, Str(current, "id")), null, "Delete Custom Power-up", ct);
                return new Dictionary<string, string> { ["powerUpId"] = Str(current, "id"), ["powerUpTitle"] = Str(current, "title") };
            }
            default:
                throw new StepException($"Custom Power-ups: Cuetra does not know the step {kind}.");
        }
    }

    static string PowerUpPath(string broadcaster, string powerUpId) =>
        $"bits/custom_power_ups?broadcaster_id={broadcaster}&id={Uri.EscapeDataString(powerUpId)}";

    async Task<List<JsonElement>> ListPowerUps(string id, CancellationToken ct)
    {
        var reply = await Send(HttpMethod.Get, $"bits/custom_power_ups?broadcaster_id={id}", null, ct);
        return Data(reply).ToList();
    }

    async Task<JsonElement> Manage(HttpMethod method, string path, object? body, string step, CancellationToken ct)
    {
        try { return await Send(method, path, body, ct); }
        catch (StepException ex) when (ex.Message.StartsWith("Twitch said this account may not", StringComparison.Ordinal))
        {
            throw new StepException($"{step}: {MadeByCuetra}");
        }
    }

    static JsonElement FindPowerUp(List<JsonElement> all, string wanted, string step)
    {
        wanted = wanted.Trim();
        var byId = all.Where(p => Str(p, "id").Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byId.Count == 1) return byId[0];
        var byTitle = all.Where(p => Str(p, "title").Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byTitle.Count == 1) return byTitle[0];
        if (byTitle.Count > 1)
            throw new StepException($"{step}: more than one Custom Power-up is named \"{wanted}\". Use the id instead.");
        var names = all.Count == 0 ? "This channel has none." : "On this channel: " + string.Join(", ", all.Select(p => Str(p, "title"))) + ".";
        throw new StepException($"{step}: Twitch has no Custom Power-up named \"{wanted}\". {names}");
    }

    static Dictionary<string, string> VarsOf(JsonElement power)
    {
        var vars = new Dictionary<string, string>();
        PutPowerUp(vars, power, "");
        return vars;
    }

    static void PutPowerUp(Dictionary<string, string> vars, JsonElement power, string suffix)
    {
        vars["powerUpId" + suffix] = Str(power, "id");
        vars["powerUpTitle" + suffix] = Str(power, "title");
        vars["powerUpPrompt" + suffix] = Str(power, "prompt");
        vars["powerUpBits" + suffix] = Str(power, "bits");
        vars["powerUpEnabled" + suffix] = Flag(power, "is_enabled");
        vars["powerUpPaused" + suffix] = Flag(power, "is_paused");
        vars["powerUpInputRequired" + suffix] = Flag(power, "is_user_input_required");
        vars["powerUpColor" + suffix] = Str(power, "background_color");
        vars["powerUpInStock" + suffix] = Flag(power, "is_in_stock");
        vars["powerUpRedeemed" + suffix] = Str(power, "redemptions_redeemed_current_stream");
        vars["powerUpMaxPerStream" + suffix] = Limit(power, "max_per_stream_setting", "max_per_stream");
        vars["powerUpMaxPerUser" + suffix] = Limit(power, "max_per_user_per_stream_setting", "max_per_user_per_stream");
        vars["powerUpCooldown" + suffix] = Limit(power, "global_cooldown_setting", "global_cooldown_seconds");
        vars["powerUpCooldownExpires" + suffix] = Str(power, "cooldown_expires_at");
    }

    static string Limit(JsonElement power, string setting, string key)
    {
        if (power.ValueKind != JsonValueKind.Object || !power.TryGetProperty(setting, out var block) || block.ValueKind != JsonValueKind.Object)
            return "";
        if (Flag(block, "is_enabled") != "true") return "";
        return Str(block, key);
    }

    static string Title(string title, string step)
    {
        if (title.Length is < 1 or > 45) throw new StepException($"{step}: Title must be 1 to 45 characters. This one is {title.Length}.");
        return title;
    }

    static long Bits(string raw, string step)
    {
        if (!long.TryParse(raw, out var bits) || bits is < 10 or > 10000)
            throw new StepException($"{step}: Bits must be from 10 to 10000, not \"{raw}\".");
        return bits;
    }

    static string Color(string color, string step)
    {
        if (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))
            throw new StepException($"{step}: Color must look like #9147FF, not \"{color}\".");
        return color;
    }

    static void PutLimit(Dictionary<string, object> body, Dictionary<string, string> a, string arg, string enabledKey, string valueKey, string step, string label, bool allowZero)
    {
        if (!a.TryGetValue(arg, out var raw)) return;
        if (!long.TryParse(raw, out var n) || n < 0 || (!allowZero && n == 0) || (!allowZero && n < 1))
            throw new StepException($"{step}: {label} must be {(allowZero ? "0 or more" : "1 or more")}, not \"{raw}\".");
        if (n == 0) body[enabledKey] = false;
        else { body[enabledKey] = true; body[valueKey] = n; }
    }

    static void PutCooldown(Dictionary<string, object> body, Dictionary<string, string> a, string step, bool allowZero)
    {
        if (!a.TryGetValue("cooldown", out var raw)) return;
        if (!long.TryParse(raw, out var n) || n < 0 || n > 604800 || (!allowZero && n == 0))
            throw new StepException($"{step}: Cooldown seconds must be {(allowZero ? "0 to 604800" : "1 to 604800")}, not \"{raw}\".");
        if (n == 0) body["is_global_cooldown_enabled"] = false;
        else { body["is_global_cooldown_enabled"] = true; body["global_cooldown_seconds"] = n; }
    }

    static JsonElement WithFlag(JsonElement power, string key, bool value)
    {
        // Used only if Twitch's update reply has no body. The fake always returns the power-up.
        var map = new Dictionary<string, object?>();
        if (power.ValueKind == JsonValueKind.Object)
            foreach (var prop in power.EnumerateObject())
                map[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => prop.Value.TryGetInt64(out var n) ? n : prop.Value.GetDouble(),
                    JsonValueKind.String => prop.Value.GetString(),
                    _ => null,
                };
        map[key] = value;
        return JsonSerializer.SerializeToElement(map);
    }
}
