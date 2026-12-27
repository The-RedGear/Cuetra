using System.Text.Json;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;

namespace Cuetra.Twitch;

public sealed partial class TwitchApi
{
    public const string PowerUpsScope = "channel:manage:power_ups";
    public const string PowerUpsReadScope = "bits:read";

    async Task<IReadOnlyList<TwitchPowerUpInfo>> ITwitchPowerUps.ListAsync(CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: false).ConfigureAwait(false);
        var listed = await ListPowerUps(id, ct).ConfigureAwait(false);
        return listed.Select(ReadPowerUp).ToList();
    }

    async Task<TwitchPowerUpInfo> ITwitchPowerUps.CreateAsync(string title, long bits, string? prompt, bool enabled, bool asksForText, string? color, CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: true).ConfigureAwait(false);
        var body = new Dictionary<string, object> { ["title"] = Title(title, "Create Custom Power-up"), ["bits"] = Bits(bits.ToString(), "Create Custom Power-up"), ["is_enabled"] = enabled };
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            if (prompt.Length > 200) throw new StepException($"Create Custom Power-up: Prompt can be 200 characters. This one is {prompt.Length}.");
            body["prompt"] = prompt.Trim();
        }
        if (asksForText) body["is_user_input_required"] = true;
        if (!string.IsNullOrWhiteSpace(color)) body["background_color"] = Color(color.Trim(), "Create Custom Power-up");
        var made = First(await Send(HttpMethod.Post, $"bits/custom_power_ups?broadcaster_id={id}", body, ct).ConfigureAwait(false));
        if (Str(made, "id").Length == 0)
            throw new StepException("Twitch did not make the Custom Power-up. Check that Custom Power-ups are available on this channel.");
        return ReadPowerUp(made) with { Manageable = true };
    }

    async Task ITwitchPowerUps.UpdateAsync(string powerUpId, string title, long bits, string? prompt, bool asksForText, string? color, CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: true).ConfigureAwait(false);
        var body = new Dictionary<string, object>
        {
            ["title"] = Title(title, "Update Custom Power-up"),
            ["bits"] = Bits(bits.ToString(), "Update Custom Power-up"),
            ["prompt"] = prompt?.Trim() ?? "",
            ["is_user_input_required"] = asksForText,
        };
        if (!string.IsNullOrWhiteSpace(color)) body["background_color"] = Color(color.Trim(), "Update Custom Power-up");
        await Manage(HttpMethod.Patch, PowerUpPath(id, powerUpId), body, "Update Custom Power-up", ct).ConfigureAwait(false);
    }

    async Task ITwitchPowerUps.SetEnabledAsync(string powerUpId, bool enabled, CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: true).ConfigureAwait(false);
        await Manage(HttpMethod.Patch, PowerUpPath(id, powerUpId), new { is_enabled = enabled }, "Set Custom Power-up enabled", ct).ConfigureAwait(false);
    }

    async Task ITwitchPowerUps.SetPausedAsync(string powerUpId, bool paused, CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: true).ConfigureAwait(false);
        await Manage(HttpMethod.Patch, PowerUpPath(id, powerUpId), new { is_paused = paused }, "Set Custom Power-up paused", ct).ConfigureAwait(false);
    }

    async Task ITwitchPowerUps.DeleteAsync(string powerUpId, CancellationToken ct)
    {
        var id = await PowerUpsChannel(ct, manage: true).ConfigureAwait(false);
        await Manage(HttpMethod.Delete, PowerUpPath(id, powerUpId), null, "Delete Custom Power-up", ct).ConfigureAwait(false);
    }

    async Task<string> PowerUpsChannel(CancellationToken ct, bool manage)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        var scope = manage ? PowerUpsScope : PowerUpsReadScope;
        if (!me.Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Cuetra does not have Twitch's permission for Custom Power-ups yet ({scope}). Sign out and sign in again as the streamer on Connections > Twitch.");
        return Uri.EscapeDataString(me.UserId);
    }

    static TwitchPowerUpInfo ReadPowerUp(JsonElement power) => new(
        Str(power, "id"),
        Str(power, "title"),
        long.TryParse(Str(power, "bits"), out var bits) ? bits : 0,
        Str(power, "prompt") is { Length: > 0 } prompt ? prompt : null,
        Flag(power, "is_enabled") == "true",
        Flag(power, "is_paused") == "true",
        Flag(power, "is_user_input_required") == "true",
        Str(power, "background_color") is { Length: > 0 } color ? color : null,
        Manageable: false);
}
